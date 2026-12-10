using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Astetrisk.Core;
using Astetrisk.App.Rendering;

namespace Astetrisk.App.Views;

/// <summary>
/// 场地渲染：自绘 10x20 可见区、网格、已固定方块、幽灵块、当前方块与消行/锁定闪光。
/// 只在主循环里每帧调用 InvalidateVisual，绘制开销全部落在 DrawingContext 上。
/// </summary>
public sealed class BoardView : FrameworkElement
{
    private readonly List<RowFlash> _rowFlashes = new();
    private readonly List<CellFlash> _cellFlashes = new();
    private long _now;
    private long _pulseStart = -1;
    private bool _pulseBlink;
    private long _pulseDuration;
    private Color _pulseColor = Colors.White;

    private readonly record struct RowFlash(int TopRow, int BottomRow, long Start, long Duration);
    private readonly record struct CellFlash(int X, int Row, long Start, long Duration);

    private static readonly SolidColorBrush BoardBackground = Frozen(Color.FromRgb(0x18, 0x18, 0x25));
    private static readonly Color GridColor = Color.FromArgb(150, 0x31, 0x32, 0x44);
    private static readonly Color BorderColor = Color.FromArgb(0xFF, 0x45, 0x47, 0x5A);

    /// <summary>按物理像素宽度生成画笔（按颜色+宽度缓存，避免每帧新建）。</summary>
    private static readonly Dictionary<(Color, double), Pen> ThinPens = new();

    private static Pen ThinPen(Color color, double thickness)
    {
        if (ThinPens.TryGetValue((color, thickness), out var pen)) return pen;
        pen = FrozenPen(color, thickness);
        ThinPens[(color, thickness)] = pen;
        return pen;
    }
    private static readonly SolidColorBrush OffscreenHintBrush = Frozen(Color.FromArgb(70, 0x65, 0xDB, 0xC8));

    /// <summary>棋盘最大格宽（DIP）。窗口再大也不放大，四周留白，和 TETR.IO 的观感一致。</summary>
    public const double MaxCellSize = 32;

    private static readonly Typeface WatermarkTypeface =
        new(AppFonts.Display, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <summary>垃圾垛顶面的提亮线（Overlay0，和垃圾填充形成对比）。</summary>
    private static readonly SolidColorBrush GarbageCapBrush = Frozen(Color.FromArgb(220, 0x7F, 0x84, 0x9C));

    /// <summary>垃圾每一行内侧的高光，让一层层看得出来。</summary>
    private static readonly SolidColorBrush GarbageShadeBrush = Frozen(Color.FromArgb(70, 0xBA, 0xC2, 0xDE));

    private static readonly SolidColorBrush WatermarkBrush = Frozen(Color.FromArgb(18, 0xCD, 0xD6, 0xF4));

    /// <summary>Zen 手绘：这一格能不能动（由外面根据模式/是否在对局中控制）。</summary>
    public bool ZenEditing { get; set; }

    /// <summary>Zen 手绘：一笔开始（整笔记一个撤销点）。</summary>
    public event Action? ZenEditBegin;

    /// <summary>Zen 手绘：涂到某一格（x, row, erase）。</summary>
    public event Action<int, int, bool>? ZenEdit;

    /// <summary>Zen 手绘：一笔结束（这时候才整行消除）。</summary>
    public event Action? ZenEditEnd;

    private double _cell = 1;
    private double _originX;
    private double _originY;
    private bool _painting;
    private bool _erasing;
    private (int X, int Y)? _lastPainted;

    /// <summary>
    /// 场地顶边以上最多还能画几行"溢出"的方块（堆叠/方块超出可见区时）。
    /// 这些行画在场地矩形之外（控件上方），所以不能把控件裁到自己的边界。
    /// </summary>
    public const int MaxOverflowRows = 4;

    /// <summary>场地高度占控件高度的比例（控件上面还留了 MaxOverflowRows 行给溢出区）。</summary>
    public static readonly double FieldRatio =
        Board.VisibleRows / (double)(Board.VisibleRows + MaxOverflowRows);

    public BoardView()
    {
        // 溢出的行画在场地矩形上方（控件外面），裁到控件边界就看不见了。
        ClipToBounds = false;
        Cursor = Cursors.Arrow;
    }

    /// <summary>自检用：最近一次 Measure 的输入和一个算出来的格子大小。</summary>
    public string MeasureProbe { get; private set; } = "none";

    /// <summary>当前格子的边长（DIP）。渲染过一次之后才有意义。</summary>
    public double CellSize => _cell;

    /// <summary>场地某一格的中心点（控件坐标），粒子层定位用。</summary>
    public Point CellCenter(int x, int row) =>
        new(_originX + (x + 0.5) * _cell, _originY + (row - Board.VisibleTopRow + 0.5) * _cell);

    /// <summary>把控件坐标换算成场地格坐标（含可见区偏移）。</summary>
    private bool TryCellAt(Point point, out int x, out int row)
    {
        x = row = 0;
        if (_cell <= 0) return false;

        var cx = (int)Math.Floor((point.X - _originX) / _cell);
        var cy = (int)Math.Floor((point.Y - _originY) / _cell);
        if (cx < 0 || cx >= Board.Width || cy < 0 || cy >= Board.VisibleRows) return false;

        x = cx;
        row = cy + Board.VisibleTopRow;
        return true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        StartPaint(e.GetPosition(this), erase: false);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        StartPaint(e.GetPosition(this), erase: true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        // 鼠标左键/右键都按着的时候都能画（拖出控件外再拖回来也不会断）。
        if (!_painting || !ZenEditing) return;
        PaintTo(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_erasing) StopPaint();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (_erasing) StopPaint();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        StopPaint();
    }

    private void StartPaint(Point point, bool erase)
    {
        if (!ZenEditing) return;
        if (!TryCellAt(point, out var x, out var row)) return;

        _painting = true;
        _erasing = erase;
        _lastPainted = null;

        CaptureMouse();
        ZenEditBegin?.Invoke();
        PaintCell(x, row);
    }

    /// <summary>把从上一格到这一格之间经过的格子都补上，快速拖动不会漏格。</summary>
    private void PaintTo(Point point)
    {
        if (!TryCellAt(point, out var x, out var row)) return;

        if (_lastPainted is { } last)
        {
            var steps = Math.Max(Math.Abs(x - last.X), Math.Abs(row - last.Y));
            for (var i = 1; i <= steps; i++)
            {
                var ix = (int)Math.Round(last.X + (x - last.X) * (double)i / steps);
                var iy = (int)Math.Round(last.Y + (row - last.Y) * (double)i / steps);
                PaintCell(ix, iy);
            }

            return;
        }

        PaintCell(x, row);
    }

    private void PaintCell(int x, int row)
    {
        if (_lastPainted is { } last && last.X == x && last.Y == row) return;

        _lastPainted = (x, row);
        ZenEdit?.Invoke(x, row, _erasing);
    }

    private void StopPaint()
    {
        if (!_painting) return;

        _painting = false;
        _erasing = false;
        _lastPainted = null;

        if (IsMouseCaptured) ReleaseMouseCapture();
        ZenEditEnd?.Invoke();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;

        // 算格子大小时按「20 + 上下各 3 行」预留：上方那 3 行放溢出区，
        // 下方那 3 行只是让场地在窗口里保持垂直居中（不然会被溢出区顶得偏下）。
        var reservedRows = Board.VisibleRows + MaxOverflowRows * 2;

        // 父级高度无限 = 外面套了 Viewbox（对战），整体会被等比缩放。
        // 这种情况把溢出区算进控件自己的高度，缩放时才会给它留地方，不会被窗口顶边切掉；
        // 有确定高度时（单人）控件只占场地 20 行，溢出区画到控件外面，场地保持居中。
        var reserveBand = double.IsInfinity(availableSize.Height);
        var layoutRows = reserveBand ? Board.VisibleRows + MaxOverflowRows : Board.VisibleRows;

        var maxWidth = double.IsInfinity(availableSize.Width) ? MaxCellSize * Board.Width : availableSize.Width;
        var maxHeight = double.IsInfinity(availableSize.Height) ? MaxCellSize * reservedRows : availableSize.Height;

        var cellPixels = Math.Floor(Math.Min(
            Math.Min(maxWidth * scale / Board.Width, maxHeight * scale / reservedRows),
            MaxCellSize * scale));
        if (cellPixels < 8) cellPixels = 8;

        BlockVisuals.SetPixelScale(scale);

        var cell = cellPixels / scale;
        MeasureProbe = $"avail={availableSize.Width:0.#}x{availableSize.Height:0.#} " +
                       $"scale={scale:0.##} rows={reservedRows} layout={layoutRows} cell={cell:0.##}";
        return new Size(cell * Board.Width, cell * layoutRows);
    }

    public GameEngine? Engine { get; set; }

    public bool ShowGhost { get; set; } = true;

    public bool ShowGrid { get; set; } = true;

    public void Tick(long nowMs)
    {
        _now = nowMs;
        _rowFlashes.RemoveAll(f => nowMs - f.Start > f.Duration);
        _cellFlashes.RemoveAll(f => nowMs - f.Start > f.Duration);
        InvalidateVisual();
    }

    /// <summary>自检用：边框闪光的剩余时间（-1 = 没在闪）。</summary>
    public long PulseAge => _pulseStart < 0 ? -1 : _now - _pulseStart;

    public void ResetEffects()
    {
        _rowFlashes.Clear();
        _cellFlashes.Clear();
        _pulseStart = -1;
        InvalidateVisual();
    }

    /// <summary>边框脉冲：四消 / 全清时给场地边缘来一下，方块本身不动。</summary>
    public void Pulse(Color color, double milliseconds = 420, bool blink = false)
    {
        _pulseStart = _now;
        _pulseDuration = (long)milliseconds;
        _pulseColor = color;
        _pulseBlink = blink;
        InvalidateVisual();
    }

    public void FlashRows(IEnumerable<int> rows, long durationMs = 170)
    {
        // 多行同时消时合成一整块闪，而不是每行各闪一条。
        var list = rows.ToList();
        if (list.Count == 0) return;

        _rowFlashes.Add(new RowFlash(list.Min(), list.Max(), _now, durationMs));
    }

    public void FlashCells(IEnumerable<(int X, int Y)> cells)
    {
        foreach (var (x, y) in cells)
            _cellFlashes.Add(new CellFlash(x, y, _now, 90));
    }

    /// <summary>
    /// 方块刚落地固定：整块"曝光"闪一下（白闪 120ms，先满再迅速收掉）。
    /// 用的是已固定的格子坐标，所以闪的就是刚放下去的那一块。
    /// </summary>
    public void FlashLocked(IEnumerable<(int X, int Y)> cells)
    {
        foreach (var (x, y) in cells)
            _cellFlashes.Add(new CellFlash(x, y, _now, LockFlashMs));
    }

    /// <summary>落地曝光的时长（前 25% 保持高亮，后面急收）。</summary>
    public const long LockFlashMs = 150;

    private static double EaseOutCubic(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var inverse = 1 - t;
        return 1 - inverse * inverse * inverse;
    }

    /// <summary>棋盘格哪几条边属于整块外轮廓：邻居是别的方块或空着时才算外沿。</summary>
    /// <summary>
    /// 同一"块"的判定：颜色相同，且都（不）是垃圾。
    /// <paramref name="vertical"/> 为 true 时，垃圾格算"不同块"——
    /// 这样垃圾垛的每一行之间都会留一条缝，一眼能数出压了几行；
    /// 同一行内部仍然合并，不会变成一堆小方格。
    /// </summary>
    private static bool SameBlock(Board board, int x, int row, PieceKind kind, bool garbage, bool vertical)
    {
        if (board[x, row] != kind) return false;
        if (board.IsGarbageBlock(x, row) != garbage) return false;
        return !(vertical && garbage);
    }

    private static BlockEdges BoardEdges(Board board, int x, int row, PieceKind kind, bool garbage)
    {
        if (BlockVisuals.CellLines)
        {
            var lined = BlockEdges.Right | BlockEdges.Bottom;
            if (x == 0 || board[x - 1, row] is null) lined |= BlockEdges.Left;
            if (row == 0 || board[x, row - 1] is null) lined |= BlockEdges.Top;
            return lined;
        }

        var edges = BlockEdges.None;
        if (x == 0 || !SameBlock(board, x - 1, row, kind, garbage, vertical: false)) edges |= BlockEdges.Left;
        if (x == Board.Width - 1 || !SameBlock(board, x + 1, row, kind, garbage, vertical: false)) edges |= BlockEdges.Right;
        if (row == 0 || !SameBlock(board, x, row - 1, kind, garbage, vertical: true)) edges |= BlockEdges.Top;
        if (row == Board.TotalRows - 1 || !SameBlock(board, x, row + 1, kind, garbage, vertical: true)) edges |= BlockEdges.Bottom;
        return edges;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;

        var cellPixels = Math.Floor(Math.Min(
            ActualWidth * scale / Board.Width,
            ActualHeight * scale / Board.VisibleRows));
        if (cellPixels < 4) return;

        BlockVisuals.SetPixelScale(scale);

        var cell = cellPixels / scale;
        var boardWidth = cell * Board.Width;
        var boardHeight = cell * Board.VisibleRows;

        var originX = Math.Round((ActualWidth - boardWidth) / 2 * scale) / scale;

        // 场地靠控件**底部**放：控件上方剩下的高度就是溢出区。
        // 单人模式控件高度就等于场地（溢出区画到控件外面），所以这里算出来是 0。
        var originY = Math.Round((ActualHeight - boardHeight) * scale) / scale;

        _cell = cell;
        _originX = originX;
        _originY = originY;

        var boardRect = new Rect(originX, originY, boardWidth, boardHeight);
        dc.DrawRectangle(BoardBackground, null, boardRect);

        // 网格线：偏移半个物理像素，保证落在整像素上、和方块描边完全重合。
        var hair = 1.0 / scale;

        // 场地边框紧接着画：方块/垃圾/闪光都压在它上面。
        // 以前边框放在最后一个画，露在场地上方的方块会被顶边那条线切成两半。
        dc.DrawRectangle(null, ThinPen(BorderColor, hair), boardRect);
        if (ShowGrid)
        {
            var half = hair / 2;
            for (var x = 1; x < Board.Width; x++)
            {
                var px = originX + x * cell;
                dc.DrawLine(ThinPen(GridColor, hair), new Point(px + half, originY), new Point(px + half, originY + boardHeight));
            }

            for (var row = 1; row < Board.VisibleRows; row++)
            {
                var py = originY + row * cell;
                dc.DrawLine(ThinPen(GridColor, hair), new Point(originX, py + half), new Point(originX + boardWidth, py + half));
            }
        }

        var engine = Engine;
        if (engine is null)
        {
            dc.DrawRectangle(null, ThinPen(BorderColor, hair), boardRect);
            return;
        }

        var board = engine.Board;

        var activeKind = engine.CurrentPiece?.Kind;
        var activeCells = activeKind is null ? Array.Empty<(int X, int Y)>() : engine.CurrentCells;
        var activeSet = new HashSet<(int X, int Y)>(activeCells);

        // 落地锁定计时：方块贴地后随着剩余时间一点点变暗，玩家一眼就能看出"要锁了"。
        // 移动/旋转会刷新锁定时间，进度掉回 0，暗色也就跟着退回去。
        // 最暗只压到 38%，再暗就分不清是什么方块了。
        var lockDim = 0.38 * engine.LockProgress;

        // 0) 超出顶边的部分：往上画到场地上方（最多 MaxOverflowRows 行）。
        //    生成缓冲区里其实一直有格子，但以前 screenRow < 0 直接跳过，看起来像方块凭空消失。
        DrawOverflow(dc, board, originX, originY, cell, activeKind, activeCells, activeSet, lockDim);

        // 背景水位数字（40 Lines 显示剩余行数），和 TETR.IO 一样垫在场地后面。
        if (engine.Config.Mode == GameMode.FortyLines)
        {
            var watermark = new FormattedText(
                engine.LinesRemaining.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                WatermarkTypeface,
                cell * 4.6,
                WatermarkBrush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);

            dc.DrawText(watermark, new Point(
                originX + (boardWidth - watermark.Width) / 2,
                originY + (boardHeight - watermark.Height) / 2));
        }

        // 方块分两遍画：先铺所有填充，再统一画外沿描边。
        // 否则相邻格的填充会盖掉前一格刚画好的描边，接缝处出现缺口。

        // 1) 已固定的方块：填充
        for (var row = 0; row < Board.VisibleRows; row++)
        {
            var boardRow = row + Board.VisibleTopRow;
            var py = originY + row * cell;
            for (var x = 0; x < Board.Width; x++)
            {
                var kind = board[x, boardRow];
                if (kind is null) continue;
                var garbage = board.IsGarbageBlock(x, boardRow);
                var edges = BoardEdges(board, x, boardRow, kind.Value, garbage);
                BlockVisuals.DrawFill(dc, kind.Value, originX + x * cell, py, cell, edges, garbage);
            }
        }


        // 2) 当前方块：填充
        if (activeKind is not null)
        {
            foreach (var (x, row) in activeCells)
            {
                var screenRow = row - Board.VisibleTopRow;
                if (screenRow < 0 || screenRow >= Board.VisibleRows) continue;
                BlockVisuals.DrawFill(
                    dc, activeKind.Value, originX + x * cell, originY + screenRow * cell, cell,
                    BlockVisuals.Of(activeSet, x, row), dim: lockDim);
            }
        }

        // 3) 已固定的方块：描边
        for (var row = 0; row < Board.VisibleRows; row++)
        {
            var boardRow = row + Board.VisibleTopRow;
            var py = originY + row * cell;
            for (var x = 0; x < Board.Width; x++)
            {
                var kind = board[x, boardRow];
                if (kind is null) continue;
                var garbage = board.IsGarbageBlock(x, boardRow);
                var edges = BoardEdges(board, x, boardRow, kind.Value, garbage);
                BlockVisuals.DrawOutline(dc, kind.Value, originX + x * cell, py, cell, false, edges, garbage);
            }
        }

        // 3.5) 垃圾行的质感：每一行都做成一块"砖"——
        //      行首提亮 1px、行尾压暗 1px，横着连成一条，竖着能数清有几层；
        //      整垛垃圾的顶面再提一条更亮的线，一眼就知道垃圾从哪行开始。
        for (var row = 0; row < Board.VisibleRows; row++)
        {
            DrawGarbageShading(dc, board, row + Board.VisibleTopRow, originX, originY + row * cell, cell);
        }

        // 4) 幽灵块：只有描边
        if (activeKind is not null && ShowGhost)
        {
            foreach (var (x, row) in engine.GhostCells)
            {
                var screenRow = row - Board.VisibleTopRow;
                if (screenRow < 0 || screenRow >= Board.VisibleRows) continue;
                BlockVisuals.DrawOutline(
                    dc, activeKind.Value, originX + x * cell, originY + screenRow * cell, cell, true,
                    BlockVisuals.Of(new HashSet<(int X, int Y)>(engine.GhostCells), x, row));
            }
        }

        // 5) 当前方块：描边
        if (activeKind is not null)
        {
            foreach (var (x, row) in activeCells)
            {
                var screenRow = row - Board.VisibleTopRow;
                if (screenRow < 0 || screenRow >= Board.VisibleRows) continue;
                BlockVisuals.DrawOutline(
                    dc, activeKind.Value, originX + x * cell, originY + screenRow * cell, cell, false,
                    BlockVisuals.Of(activeSet, x, row), dim: lockDim);
            }
        }

        // 锁定闪光（落地曝光）。
        //
        // 同一次落下的所有格子合成一个几何一次性填色：分开画的话，相邻格子的矩形
        // 会互相重叠（要盖住描边就必须多铺），重叠处 alpha 叠加，格缝会显出一条
        // 更亮的线，看起来像裂开。合并成一个几何就只有一层。
        foreach (var group in _cellFlashes.GroupBy(flash => (flash.Start, flash.Duration)))
        {
            var progress = Math.Clamp(
                (double)(_now - group.Key.Start) / group.Key.Duration, 0, 1);

            // 前 25% 保持高位（"喀"地一下整块提亮），后面三次方急收，
            // 尾巴干干净净，不会留一片灰。峰值不拉满 255：整块纯白会像挖了一个洞。
            var exposure = progress < 0.25
                ? 1
                : Math.Pow(1 - (progress - 0.25) / 0.75, 3);
            var alpha = (byte)Math.Clamp(Math.Round(226 * exposure), 0, 255);
            if (alpha == 0) continue;

            var geometry = new GeometryGroup { FillRule = FillRule.Nonzero };
            var added = false;

            foreach (var flash in group)
            {
                var screenRow = flash.Row - Board.VisibleTopRow;
                if (screenRow < 0 || screenRow >= Board.VisibleRows) continue;

                // 描边是跨格子边界画的（中心线两边各半个笔宽），所以闪白要往外多铺一点，
                // 连描边一起吃掉，否则格子缝里会留一圈原色。
                var bleed = 1.0;
                var left = Math.Max(originX, originX + flash.X * cell - bleed);
                var top = Math.Max(originY, originY + screenRow * cell - bleed);
                var right = Math.Min(originX + boardWidth, originX + (flash.X + 1) * cell + bleed);
                var bottom = Math.Min(originY + boardHeight, originY + (screenRow + 1) * cell + bleed);
                if (right <= left || bottom <= top) continue;

                geometry.Children.Add(new RectangleGeometry(new Rect(left, top, right - left, bottom - top)));
                added = true;
            }

            if (!added) continue;

            dc.DrawGeometry(Frozen(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)), null, geometry);
        }

        // 消行闪光（整行白色擦除）。
        foreach (var flash in _rowFlashes)
        {
            var top = Math.Max(flash.TopRow, Board.VisibleTopRow) - Board.VisibleTopRow;
            var bottom = Math.Min(flash.BottomRow, Board.TotalRows - 1) - Board.VisibleTopRow;
            if (bottom < 0 || top >= Board.VisibleRows) continue;

            var progress = (double)(_now - flash.Start) / flash.Duration;
            // 缓出：前 40% 就掉掉七成亮度，剩下慢慢褪干净。
            var fade = 1 - Math.Clamp(progress, 0, 1);
            var alpha = (byte)Math.Clamp(238 * fade * fade * fade, 0, 255);
            dc.DrawRectangle(
                Frozen(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)),
                null,
                new Rect(originX, originY + top * cell, boardWidth, (bottom - top + 1) * cell));
        }

        if (_pulseStart >= 0)
        {
            var age = _now - _pulseStart;
            if (age > _pulseDuration)
            {
                _pulseStart = -1;
            }
            else
            {
                var progress = (double)age / _pulseDuration;

                // blink = 闪两下（垃圾压下来用这个，比单次淡出更容易被注意到）。
                var curve = _pulseBlink
                    ? Math.Abs(Math.Cos(progress * Math.PI * 2)) * (1 - progress * 0.55)
                    : 1 - progress;

                var alpha = (byte)Math.Clamp(255 * curve, 0, 255);
                const double thickness = 3;
                var pen = new Pen(
                    new SolidColorBrush(Color.FromArgb(alpha, _pulseColor.R, _pulseColor.G, _pulseColor.B)),
                    thickness);
                pen.Freeze();

                // 描边是以路径为中心向两边各画一半的，所以矩形要往内缩半个笔宽，
                // 否则整圈都会画到控件外面被裁掉（以前就是这么"看不见"的）。
                dc.DrawRectangle(
                    null,
                    pen,
                    new Rect(
                        originX + thickness / 2,
                        originY + thickness / 2,
                        boardWidth - thickness,
                        boardHeight - thickness));
            }
        }
    }

    /// <summary>
    /// 画场地顶边以上露出来的部分（最多 <see cref="MaxOverflowRows"/> 行）。
    /// 坐标是往上算的：第 i 行的顶边在 originY - i * cell。
    /// </summary>
    private void DrawOverflow(
        DrawingContext dc,
        Board board,
        double originX,
        double originY,
        double cell,
        PieceKind? activeKind,
        (int X, int Y)[] activeCells,
        HashSet<(int X, int Y)> activeSet,
        double lockDim)
    {
        var rows = OverflowRowCount(board, activeCells);
        if (rows == 0) return;

        // 填充
        for (var i = rows; i >= 1; i--)
        {
            var boardRow = Board.VisibleTopRow - i;
            var py = originY - i * cell;

            for (var x = 0; x < Board.Width; x++)
            {
                if (board[x, boardRow] is not { } kind) continue;

                var garbage = board.IsGarbageBlock(x, boardRow);
                BlockVisuals.DrawFill(
                    dc, kind, originX + x * cell, py, cell,
                    BoardEdges(board, x, boardRow, kind, garbage), garbage);
            }

            if (activeKind is null) continue;

            foreach (var (x, row) in activeCells)
            {
                if (row != boardRow) continue;

                BlockVisuals.DrawFill(
                    dc, activeKind.Value, originX + x * cell, py, cell,
                    BlockVisuals.Of(activeSet, x, row), dim: lockDim);
            }
        }

        // 描边（必须等上面那轮填充全部铺完）
        for (var i = rows; i >= 1; i--)
        {
            var boardRow = Board.VisibleTopRow - i;
            var py = originY - i * cell;

            for (var x = 0; x < Board.Width; x++)
            {
                if (board[x, boardRow] is not { } kind) continue;

                var garbage = board.IsGarbageBlock(x, boardRow);
                BlockVisuals.DrawOutline(
                    dc, kind, originX + x * cell, py, cell, false,
                    BoardEdges(board, x, boardRow, kind, garbage), garbage);
            }

            DrawGarbageShading(dc, board, boardRow, originX, py, cell);

            if (activeKind is null) continue;

            foreach (var (x, row) in activeCells)
            {
                if (row != boardRow) continue;

                BlockVisuals.DrawOutline(
                    dc, activeKind.Value, originX + x * cell, py, cell, false,
                    BlockVisuals.Of(activeSet, x, row), dim: lockDim);
            }
        }
    }

    /// <summary>顶边以上有多少行是有东西的（只数最上面那一行，中间空的行不画）。</summary>
    private static int OverflowRowCount(Board board, (int X, int Y)[] activeCells)
    {
        var rows = 0;

        for (var i = 1; i <= MaxOverflowRows; i++)
        {
            var boardRow = Board.VisibleTopRow - i;
            if (boardRow < 0) break;

            var hasBlock = false;

            for (var x = 0; x < Board.Width; x++)
            {
                if (board[x, boardRow] is null) continue;
                hasBlock = true;
                break;
            }

            if (!hasBlock)
            {
                foreach (var (_, row) in activeCells)
                {
                    if (row != boardRow) continue;
                    hasBlock = true;
                    break;
                }
            }

            if (hasBlock) rows = i;
        }

        return rows;
    }

    /// <summary>
    /// 垃圾行的质感：每一行做成一块"砖"——行首提亮 1px、行尾压暗 1px，横着连成一条，
    /// 竖着能数清有几层；整垛垃圾的顶面再提一条更亮的线，一眼就知道垃圾从哪行开始。
    /// </summary>
    private static void DrawGarbageShading(
        DrawingContext dc, Board board, int boardRow, double originX, double py, double cell)
    {
        var x = 0;

        while (x < Board.Width)
        {
            if (!board.IsGarbageBlock(x, boardRow))
            {
                x++;
                continue;
            }

            var runStart = x;
            while (x < Board.Width && board.IsGarbageBlock(x, boardRow)) x++;
            var runWidth = (x - runStart) * cell;

            dc.DrawRectangle(
                GarbageShadeBrush,
                null,
                new Rect(originX + runStart * cell + 1, py + 1, Math.Max(1, runWidth - 2), 1));

            if (boardRow == 0 || !board.IsGarbageBlock(runStart, boardRow - 1) || !board.IsGarbageBlock(x - 1, boardRow - 1))
            {
                dc.DrawRectangle(
                    GarbageCapBrush,
                    null,
                    new Rect(originX + runStart * cell, py, runWidth, 1));
            }
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color color, double thickness)
    {
        var pen = new Pen(Frozen(color), thickness);
        pen.Freeze();
        return pen;
    }
}
