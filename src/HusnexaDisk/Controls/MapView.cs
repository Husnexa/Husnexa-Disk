using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Map;

namespace HusnexaDisk.Controls;

/// <summary>
/// The coloured map. Tiles are painted into one bitmap (tens of thousands are normal); titles and the
/// two outlines are drawn on top, so moving the mouse does not repaint the tiles.
/// </summary>
public sealed class MapView : FrameworkElement
{
    private readonly DrawingVisual _picture = new(), _marks = new(), _label = new();
    private List<Tile> _tiles = [];
    private DiskNode? _root, _hover, _selected;
    private FileKind? _only;

    public event Action<DiskNode?>? Hovered;
    public event Action<DiskNode>? Chosen;
    public event Action<DiskNode>? Opened;

    public MapView()
    {
        AddVisualChild(_picture);
        AddVisualChild(_marks);
        AddVisualChild(_label);
        ClipToBounds = true;
        FlowDirection = FlowDirection.LeftToRight;
        AutomationProperties.SetName(this, Words.T("Map of the disk. The folder list beside it shows the same content."));
        Look.Changed += Paint;
        Unloaded += (_, _) => Look.Changed -= Paint;
        Loaded += (_, _) => { Look.Changed -= Paint; Look.Changed += Paint; };
    }

    public DiskNode? Root { get => _root; set { _root = value; _hover = null; Rebuild(); } }

    /// <summary>Shows one kind of file in full colour and fades the others.</summary>
    public FileKind? Only { get => _only; set { _only = value; Paint(); } }

    public DiskNode? Selected { get => _selected; set { _selected = value; Mark(); } }

    public void Rebuild()
    {
        _tiles = _root is null || ActualWidth < 4 || ActualHeight < 4 ? [] : Treemap.Layout(_root, ActualWidth, ActualHeight);
        Paint();
    }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index == 0 ? _picture : index == 1 ? _marks : _label;
    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); Rebuild(); }
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    /// <summary>Pixels of the screen for one unit of this map, also when the page is shown larger.</summary>
    private double Sharpness
    {
        get
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            for (DependencyObject? up = this; up is not null; up = VisualTreeHelper.GetParent(up))
                if (up is FrameworkElement { LayoutTransform: ScaleTransform larger }) scale *= larger.ScaleX;
            return scale;
        }
    }

    private unsafe void Paint()
    {
        Label(null, default);
        using var draw = _picture.RenderOpen();
        if (_tiles.Count == 0) { Mark(); return; }
        double scale = Sharpness;
        int width = Math.Max(1, (int)Math.Ceiling(ActualWidth * scale)), height = Math.Max(1, (int)Math.Ceiling(ActualHeight * scale));

        var folder = Theme("Panel");
        var folderEdge = Theme("Line");
        var fade = Theme("Track");
        var colors = Enum.GetValues<FileKind>().Select(k => _only is null || _only == k ? Look.KindColor(k) : fade).ToArray();

        var bitmap = new WriteableBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Bgr32, null);
        bitmap.Lock();
        uint* pixels = (uint*)bitmap.BackBuffer;
        int stride = bitmap.BackBufferStride / 4;
        foreach (var t in _tiles)
        {
            int x0 = (int)Math.Round(t.Box.X * scale), y0 = (int)Math.Round(t.Box.Y * scale);
            int x1 = Math.Min(width, (int)Math.Round(t.Box.Right * scale)), y1 = Math.Min(height, (int)Math.Round(t.Box.Bottom * scale));
            if (x1 <= x0 || y1 <= y0) continue;
            if (t.Node.IsFolder)
            {
                // Files too small for a tile of their own stay visible as the grey ground of their folder.
                uint edge = Pack(folderEdge, 1), fill = Pack(folder, 1), rest = Pack(fade, 1);
                int titleEnd = t.HasTitle ? y0 + (int)Math.Round(Treemap.TitleHeight * scale) : y0;
                for (int y = y0; y < y1; y++)
                    new Span<uint>(pixels + y * stride + x0, x1 - x0).Fill(y == y0 || y == y1 - 1 ? edge : y < titleEnd ? fill : rest);
                for (int y = y0; y < y1; y++) pixels[y * stride + x0] = pixels[y * stride + x1 - 1] = edge;
                continue;
            }
            var c = colors[(int)FileKinds.Of(t.Node.Name)];
            // One pixel of gap, and a soft fall of light from the top left, so that neighbours stay apart.
            int gapX = x1 - x0 > 2 ? 1 : 0, gapY = y1 - y0 > 2 ? 1 : 0;
            double w = x1 - x0, h = y1 - y0;
            for (int y = y0; y < y1 - gapY; y++)
            {
                uint left = Pack(c, 1.08 - 0.20 * (y - y0) / h), right = Pack(c, 0.94 - 0.20 * (y - y0) / h);
                int middle = x0 + (int)(w / 2);
                uint* row = pixels + y * stride;
                if (w < 12) { new Span<uint>(row + x0, x1 - gapX - x0).Fill(left); continue; }
                for (int x = x0; x < x1 - gapX; x++) row[x] = Mix(left, right, (x - x0) * 256 / (int)w);
            }
        }
        bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        bitmap.Unlock();
        bitmap.Freeze();
        draw.DrawImage(bitmap, new Rect(0, 0, width / scale, height / scale));

        var face = new Typeface("Segoe UI");
        var bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var text = new SolidColorBrush(Theme("Text"));
        var quiet = new SolidColorBrush(Theme("Text2"));
        var ink = new SolidColorBrush(Color.FromRgb(8, 13, 24));
        void Write(string s, Typeface f, Brush brush, double x, double y, double room)
        {
            var line = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, 11, brush, scale)
            { MaxTextWidth = room, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            draw.DrawText(line, new Point(x, y));
        }
        foreach (var t in _tiles)
        {
            if (t.HasTitle)
            {
                bool roomForSize = t.Box.Width > 170;
                Write(t.Node.Name, bold, text, t.Box.X + 5, t.Box.Y + 1.5, t.Box.Width - (roomForSize ? 78 : 10));
                if (roomForSize) Write(Core.Format.Bytes(t.Node.Allocated), face, quiet, t.Box.Right - 62, t.Box.Y + 1.5, 58);
            }
            else if (!t.Node.IsFolder && t.Box is { Width: > 76, Height: > 40 } && (_only is null || _only == FileKinds.Of(t.Node.Name)))
            {
                Write(t.Node.Name, bold, ink, t.Box.X + 6, t.Box.Y + 5, t.Box.Width - 12);
                Write(Core.Format.Bytes(t.Node.Allocated), face, ink, t.Box.X + 6, t.Box.Y + 20, t.Box.Width - 12);
            }
        }
        Mark();
    }

    private void Mark()
    {
        using var draw = _marks.RenderOpen();
        void Outline(DiskNode? node, double thickness)
        {
            if (node is null || ReferenceEquals(node, _root)) return;
            // A tile too small to be drawn is shown by the nearest folder that is.
            for (DiskNode? n = node; n is not null && !ReferenceEquals(n, _root); n = n.Parent)
            {
                int i = _tiles.FindIndex(t => ReferenceEquals(t.Node, n));
                if (i < 0) continue;
                var b = _tiles[i].Box;
                var r = new Rect(b.X, b.Y, Math.Max(b.Width, 3), Math.Max(b.Height, 3));
                draw.DrawRectangle(null, new Pen(Brushes.Black, thickness + 2), r);
                draw.DrawRectangle(null, new Pen(Brushes.White, thickness), r);
                return;
            }
        }
        Outline(_hover, 1);
        Outline(_selected, 2);
    }

    /// <summary>Name, size and share beside the mouse, so that the eyes can stay on the map.</summary>
    private void Label(DiskNode? node, Point at)
    {
        using var draw = _label.RenderOpen();
        if (node is null || _root is null || ReferenceEquals(node, _root)) return;
        double scale = Sharpness;
        FormattedText Line(string s, FontWeight weight, string color) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), 12, new SolidColorBrush(Theme(color)), scale)
            { MaxTextWidth = Math.Max(60, Math.Min(340, ActualWidth - 24)), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        double share = _root.Allocated > 0 ? 100.0 * node.Allocated / _root.Allocated : 0;
        var name = Line(node.Name, FontWeights.SemiBold, "Text");
        var size = Line(Core.Format.Bytes(node.Allocated) + "   " + (share is > 0 and < 0.1 ? "< 0.1" : share.ToString("0.#")) + " %", FontWeights.Normal, "Text2");
        var box = new Size(Math.Max(name.Width, size.Width) + 20, name.Height + size.Height + 14);
        double x = at.X + 16 + box.Width > ActualWidth ? at.X - 10 - box.Width : at.X + 16, y = at.Y + 18 + box.Height > ActualHeight ? at.Y - 8 - box.Height : at.Y + 18;
        x = Math.Max(2, x);
        y = Math.Max(2, y);
        draw.DrawRoundedRectangle(new SolidColorBrush(Theme("Panel")), new Pen(new SolidColorBrush(Theme("Text3")), 1), new Rect(new Point(x, y), box), 4, 4);
        draw.DrawText(name, new Point(x + 10, y + 6));
        draw.DrawText(size, new Point(x + 10, y + 7 + name.Height));
    }

    /// <summary>For the sample pictures: as if the mouse were in the middle of this tile.</summary>
    internal void ShowLabel(DiskNode node)
    {
        if (_tiles.Find(t => ReferenceEquals(t.Node, node)) is { Node: not null } t) Label(node, new Point(t.Box.X + t.Box.Width / 2, t.Box.Y + t.Box.Height / 2));
    }

    private DiskNode? At(Point p)
    {
        for (int i = _tiles.Count - 1; i >= 0; i--)
            if (_tiles[i].Box.Contains(p.X, p.Y)) return _tiles[i].Node;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        var node = At(at);
        Label(node, at);
        if (ReferenceEquals(node, _hover)) return;
        _hover = node;
        Mark();
        Hovered?.Invoke(node);
    }

    protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; Mark(); Label(null, default); Hovered?.Invoke(null); }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (At(e.GetPosition(this)) is not { } node || _root is null || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            // Go one level down, into the folder that holds the tile.
            var inside = node;
            while (inside.Parent is { } p && !ReferenceEquals(p, _root)) inside = p;
            if (inside.IsFolder && !ReferenceEquals(inside, _root)) Opened?.Invoke(inside);
        }
        else if (!ReferenceEquals(node, _root)) Chosen?.Invoke(node);
        e.Handled = true;
    }

    private static Color Theme(string key) => ((SolidColorBrush)Application.Current.Resources[key]).Color;

    private static uint Pack(Color c, double light)
    {
        uint P(byte v) => (uint)Math.Clamp(v * light, 0, 255);
        return P(c.R) << 16 | P(c.G) << 8 | P(c.B);
    }

    private static uint Mix(uint a, uint b, int part)
    {
        uint q = (uint)part, p = 256 - q;
        return ((a & 0xFF00FF) * p + (b & 0xFF00FF) * q >> 8 & 0xFF00FF) | ((a & 0xFF00) * p + (b & 0xFF00) * q >> 8 & 0xFF00);
    }
}
