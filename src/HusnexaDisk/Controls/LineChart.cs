using System.Windows;
using System.Windows.Media;

namespace HusnexaDisk.Controls;

/// <summary>The last minute of one or two values. Newest on the right in every language.</summary>
public sealed class LineChart : FrameworkElement
{
    private const int Points = 60;
    private readonly List<double> _first = [], _second = [];

    /// <summary>Top of the scale; 0 fits the scale to the values.</summary>
    public double Maximum { get; set; }
    /// <summary>Smallest top of a fitted scale, so that noise does not look like a load.</summary>
    public double SmallestTop { get; set; } = 1;
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(nameof(Line), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public static readonly DependencyProperty GridProperty = DependencyProperty.Register(nameof(Grid), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Grid { get => (Brush)GetValue(GridProperty); set => SetValue(GridProperty, value); }

    public LineChart() { FlowDirection = FlowDirection.LeftToRight; ClipToBounds = true; }

    public void Push(double first, double? second = null)
    {
        Keep(_first, first);
        if (second is { } s) Keep(_second, s);
        InvalidateVisual();
        static void Keep(List<double> list, double v) { list.Add(Math.Max(0, v)); if (list.Count > Points) list.RemoveAt(0); }
    }

    public void Clear() { _first.Clear(); _second.Clear(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 20 || h < 10) return;
        var grid = new Pen(Grid, 1);
        foreach (double part in new[] { 0.5, h - 0.5, Math.Round(h / 2) + 0.5 }) d.DrawLine(grid, new Point(0, part), new Point(w, part));

        double top = Maximum > 0 ? Maximum : Math.Max(SmallestTop, _first.Concat(_second).DefaultIfEmpty(0).Max() * 1.1);
        Draw(_first, new Pen(Line, 1.8) { LineJoin = PenLineJoin.Round }, true);
        Draw(_second, new Pen(Line, 1.4) { LineJoin = PenLineJoin.Round, DashStyle = new DashStyle([3, 2], 0) }, false);

        void Draw(List<double> values, Pen pen, bool fill)
        {
            if (values.Count < 2) return;
            Point At(int i) => new(w - (values.Count - 1 - i) * w / (Points - 1), h - 1 - Math.Min(1, values[i] / top) * (h - 3));
            if (fill)
            {
                var area = new StreamGeometry();
                using (var g = area.Open())
                {
                    g.BeginFigure(new Point(At(0).X, h), true, true);
                    for (int i = 0; i < values.Count; i++) g.LineTo(At(i), false, false);
                    g.LineTo(new Point(w, h), false, false);
                }
                d.PushOpacity(0.16);
                d.DrawGeometry(Line, null, area);
                d.Pop();
            }
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(At(0), false, false);
                for (int i = 1; i < values.Count; i++) g.LineTo(At(i), true, true);
            }
            d.DrawGeometry(null, pen, line);
        }
    }
}
