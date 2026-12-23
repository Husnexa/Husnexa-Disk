namespace HusnexaDisk.Core.Map;

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>One rectangle of the map. Folders come before their content, so later tiles lie on top.</summary>
public readonly record struct Tile(DiskNode Node, Box Box, int Depth, bool HasTitle);

/// <summary>Squarified treemap (Bruls, Huizing, van Wijk): area = bytes on disk, shapes as square as possible.</summary>
public static class Treemap
{
    public const double TitleHeight = 18;
    private const double MinSide = 2.5;
    private const int MaxDepth = 200;

    public static List<Tile> Layout(DiskNode root, double width, double height)
    {
        var tiles = new List<Tile>();
        if (width >= MinSide && height >= MinSide) Place(root, new Box(0, 0, width, height), 0, tiles);
        return tiles;
    }

    private static void Place(DiskNode node, Box box, int depth, List<Tile> tiles)
    {
        bool title = depth > 0 && node.IsFolder && node.Children.Length > 0 && box.Width >= 64 && box.Height >= 44;
        tiles.Add(new Tile(node, box, depth, title));
        if (!node.IsFolder || node.Allocated <= 0 || depth >= MaxDepth) return;

        double edge = depth == 0 ? 0 : box.Width > 24 && box.Height > 24 ? 2 : box.Width > 8 && box.Height > 8 ? 1 : 0;
        double top = title ? TitleHeight : edge;
        var inner = new Box(box.X + edge, box.Y + top, box.Width - 2 * edge, box.Height - top - edge);
        if (inner.Width < MinSide || inner.Height < MinSide) return;
        Squarify(node, inner, depth + 1, tiles);
    }

    private static void Squarify(DiskNode folder, Box box, int depth, List<Tile> tiles)
    {
        var items = folder.Children; // already largest first
        double scale = box.Width * box.Height / folder.Allocated;
        int i = 0;
        while (i < items.Length && items[i].Allocated > 0)
        {
            double side = Math.Min(box.Width, box.Height);
            if (side < MinSide) return;
            double first = items[i].Allocated * scale, sum = first, worst = Worst(first, first, sum, side);
            int end = i + 1;
            while (end < items.Length && items[end].Allocated > 0)
            {
                double area = items[end].Allocated * scale, next = Worst(first, area, sum + area, side);
                if (next > worst) break;
                worst = next;
                sum += area;
                end++;
            }

            bool column = box.Width >= box.Height;
            double thick = Math.Min(sum / side, column ? box.Width : box.Height), at = column ? box.Y : box.X;
            if (thick < 1) return; // everything after this is smaller than a pixel
            for (; i < end; i++)
            {
                double length = items[i].Allocated * scale / thick;
                var tile = column ? new Box(box.X, at, thick, length) : new Box(at, box.Y, length, thick);
                at += length;
                if (tile.Width >= 1 && tile.Height >= 1) Place(items[i], tile, depth, tiles);
            }
            box = column
                ? new Box(box.X + thick, box.Y, box.Width - thick, box.Height)
                : new Box(box.X, box.Y + thick, box.Width, box.Height - thick);
        }
    }

    private static double Worst(double largest, double smallest, double sum, double side)
    {
        double s2 = sum * sum, w2 = side * side;
        return Math.Max(w2 * largest / s2, s2 / (w2 * smallest));
    }
}
