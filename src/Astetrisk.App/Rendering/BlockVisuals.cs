using System.Windows;
using System.Windows.Media;
using Astetrisk.Core;

namespace Astetrisk.App.Rendering;

/// <summary>一个方块格子的四条边。只有落在"整块外沿"的边才会被画出来。</summary>
[Flags]
public enum BlockEdges
{
    None = 0,
    Left = 1,
    Right = 2,
    Top = 4,
    Bottom = 8,
    All = Left | Right | Top | Bottom,
}



/// <summary>
/// 方块外观：色板取自 Catppuccin Mocha（https://catppuccin.com/palette），
/// 七种方块用同一套强调色，保证整体协调；描边是同色系压暗的版本，不用灰色。
///
/// 描边按"整块外轮廓"绘制：调用方传入该格哪几条边属于外沿，
/// 相邻同色块之间的公共边不画，避免两次描边叠加导致接缝处明显更深。
/// 纯平面、直角、无渐变，预生成冻结的 DrawingGroup 缓存复用。
/// </summary>
public static class BlockVisuals
{
    private static readonly Dictionary<PieceKind, Color> Fill = new()
    {
        [PieceKind.I] = Hex("#94e2d5"), // teal
        [PieceKind.O] = Hex("#f9e2af"), // yellow
        [PieceKind.T] = Hex("#cba6f7"), // mauve
        [PieceKind.S] = Hex("#a6e3a1"), // green
        [PieceKind.Z] = Hex("#f38ba8"), // red
        [PieceKind.J] = Hex("#89b4fa"), // blue
        [PieceKind.L] = Hex("#fab387"), // peach
    };

    private static readonly Dictionary<PieceKind, Color> Edge = Fill.ToDictionary(
        pair => pair.Key,
        pair => Darken(pair.Value, 0.26));

    /// <summary>垃圾行用的灰（Catppuccin surface2 + 压暗描边），和七种彩色方块区分开。</summary>
    private static readonly Color GarbageFill = Hex("#585b70");
    private static readonly Color GarbageEdge = Darken(Hex("#585b70"), 0.36);

    private readonly record struct Key(
        PieceKind Kind, int QuarterPixels, int ScaleKey, bool Ghost, BlockEdges Edges,
        bool Garbage = false, int Dim = 0);

    /// <summary>当前控件的 DPI 缩放。描边宽度按物理像素算，才能和网格线严丝合缝。</summary>
    private static double _pixelScale = 1;

    public static void SetPixelScale(double scale) => _pixelScale = scale > 0 ? scale : 1;

    private static readonly Dictionary<Key, DrawingGroup> FillCache = new();
    private static readonly Dictionary<Key, DrawingGroup> OutlineCache = new();

    /// <summary>
    /// 压暗档位：0..20（每档 5%）。分档是为了让 DrawingGroup 缓存不会按浮点数爆掉。
    /// </summary>
    private static int DimKey(double dim) =>
        (int)Math.Round(Math.Clamp(dim, 0, 1) * 20);

    /// <summary>整体压暗但保持色相：往黑色混合，不做灰度化。</summary>
    private static Color Dimmed(Color color, int dimKey)
    {
        if (dimKey <= 0) return color;
        var k = 1 - dimKey * 0.05;
        return Color.FromRgb(
            (byte)Math.Round(color.R * k),
            (byte)Math.Round(color.G * k),
            (byte)Math.Round(color.B * k));
    }

    /// <summary>是否在格与格之间也画线。由设置项 CELL LINES 控制。</summary>
    public static bool CellLines { get; set; }

    public static Color ColorOf(PieceKind kind) => Fill[kind];

    /// <summary>
    /// 算出某一格的哪几条边属于整块外轮廓：邻居不是同一块时才画。
    /// 公共边完全不画，所以接缝处不会出现两次描边叠加。
    /// </summary>
    public static BlockEdges Of(IReadOnlySet<(int X, int Y)> cells, int x, int y)
    {
        if (CellLines)
        {
            // 每格都画线：公共边统一交给"左/上"那格画右边和下边，每根线只画一次。
            var lined = BlockEdges.Right | BlockEdges.Bottom;
            if (!cells.Contains((x - 1, y))) lined |= BlockEdges.Left;
            if (!cells.Contains((x, y - 1))) lined |= BlockEdges.Top;
            return lined;
        }

        var edges = BlockEdges.None;
        if (!cells.Contains((x - 1, y))) edges |= BlockEdges.Left;
        if (!cells.Contains((x + 1, y))) edges |= BlockEdges.Right;
        if (!cells.Contains((x, y - 1))) edges |= BlockEdges.Top;
        if (!cells.Contains((x, y + 1))) edges |= BlockEdges.Bottom;
        return edges;
    }

    /// <summary>第一遍：铺填充。没有描边的那几条边会多铺半像素，消掉抗锯齿接缝。</summary>
    public static void DrawFill(
        DrawingContext dc, PieceKind kind, double x, double y, double size, BlockEdges edges,
        bool garbage = false, double dim = 0)
    {
        var dimKey = DimKey(dim);
        var key = new Key(
            kind, (int)Math.Round(size * 4), (int)Math.Round(_pixelScale * 100), false, edges, garbage, dimKey);
        if (!FillCache.TryGetValue(key, out var drawing))
        {
            drawing = CreateFill(key.QuarterPixels / 4.0, edges, Dimmed(garbage ? GarbageFill : Fill[kind], dimKey));
            FillCache[key] = drawing;
        }

        dc.PushTransform(new TranslateTransform(x, y));
        dc.DrawDrawing(drawing);
        dc.Pop();
    }

    /// <summary>第二遍：只画整块外沿的描边，必须等所有填充都铺完再画。</summary>
    public static void DrawOutline(
        DrawingContext dc,
        PieceKind kind,
        double x,
        double y,
        double size,
        bool ghost,
        BlockEdges edges,
        bool garbage = false,
        double dim = 0)
    {
        if (edges == BlockEdges.None) return;

        var dimKey = DimKey(dim);
        var key = new Key(
            kind, (int)Math.Round(size * 4), (int)Math.Round(_pixelScale * 100), ghost, edges, garbage, dimKey);
        if (!OutlineCache.TryGetValue(key, out var drawing))
        {
            drawing = CreateOutline(
                key.QuarterPixels / 4.0, ghost, edges,
                Dimmed(garbage ? GarbageFill : Fill[kind], dimKey),
                Dimmed(garbage ? GarbageEdge : Edge[kind], dimKey));
            OutlineCache[key] = drawing;
        }

        dc.PushTransform(new TranslateTransform(x, y));
        dc.DrawDrawing(drawing);
        dc.Pop();
    }

    private static DrawingGroup CreateFill(double size, BlockEdges edges, Color fill)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var body = new SolidColorBrush(fill);
            body.Freeze();

            // 没有描边的那几条边向外多铺半像素，和邻居重叠，消掉抗锯齿接缝。
            var left = edges.HasFlag(BlockEdges.Left) ? 0 : -0.5;
            var top = edges.HasFlag(BlockEdges.Top) ? 0 : -0.5;
            var right = edges.HasFlag(BlockEdges.Right) ? size : size + 0.5;
            var bottom = edges.HasFlag(BlockEdges.Bottom) ? size : size + 0.5;

            dc.DrawRectangle(body, null, new Rect(left, top, right - left, bottom - top));
        }

        group.Freeze();
        return group;
    }

    private static DrawingGroup CreateOutline(
        double size, bool ghost, BlockEdges edges, Color fill, Color edge)
    {
        var group = new DrawingGroup();

        using (var dc = group.Open())
        {
            // 1 个物理像素的线宽（DIP）。这样在任何缩放下都是清晰的 1px，且与网格线重合。
            var hair = 1.0 / _pixelScale;
            var thickness = ghost ? hair * 2 : hair;
            var color = ghost ? Color.FromArgb(150, fill.R, fill.G, fill.B) : edge;
            var pen = new Pen(new SolidColorBrush(color), thickness)
            {
                StartLineCap = PenLineCap.Square,
                EndLineCap = PenLineCap.Square,
            };
            pen.Freeze();

            // 每条边都画在"从边界开始的那一列物理像素"上：
            // 左边/上边在格子内侧，右边/下边落在边界另一侧的同一列像素，
            // 这样相邻两块的边线会完全重叠（不会错开一像素），也和网格线对齐。
            var near = hair / 2;
            var far = size + hair / 2;

            if (edges.HasFlag(BlockEdges.Top))
                dc.DrawLine(pen, new Point(near, near), new Point(far, near));

            if (edges.HasFlag(BlockEdges.Bottom))
                dc.DrawLine(pen, new Point(near, far), new Point(far, far));

            if (edges.HasFlag(BlockEdges.Left))
                dc.DrawLine(pen, new Point(near, near), new Point(near, far));

            if (edges.HasFlag(BlockEdges.Right))
                dc.DrawLine(pen, new Point(far, near), new Point(far, far));
        }

        // DrawingContext 关闭后才能冻结。
        group.Freeze();
        return group;
    }

    private static Color Hex(string hex)
    {
        var value = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>同色相压暗：保持色相不动，降低明度并略微提高饱和，得到自然的描边色。</summary>
    private static Color Darken(Color color, double amount)
    {
        var (h, s, l) = ToHsl(color);
        l = Math.Max(0.12, l - amount);
        s = Math.Min(1, s + amount * 0.6);
        return FromHsl(h, s, l);
    }

    private static (double H, double S, double L) ToHsl(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-6) return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (Math.Abs(max - r) < 1e-6) h = (g - b) / d + (g < b ? 6 : 0);
        else if (Math.Abs(max - g) < 1e-6) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;

        return (h / 6, s, l);
    }

    private static Color FromHsl(double h, double s, double l)
    {
        if (s <= 0)
        {
            var v = (byte)Math.Round(l * 255);
            return Color.FromRgb(v, v, v);
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;

        static double Channel(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }

        return Color.FromRgb(
            (byte)Math.Round(Channel(p, q, h + 1.0 / 3) * 255),
            (byte)Math.Round(Channel(p, q, h) * 255),
            (byte)Math.Round(Channel(p, q, h - 1.0 / 3) * 255));
    }
}
