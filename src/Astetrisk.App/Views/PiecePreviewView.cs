using System.Windows;
using System.Windows.Media;
using Astetrisk.Core;
using Astetrisk.App.Rendering;

namespace Astetrisk.App.Views;

/// <summary>方块预览（Hold / Next 用）：按包围盒居中绘制生成态形状。</summary>
public sealed class PiecePreviewView : FrameworkElement
{
    private PieceKind? _kind;

    public PieceKind? Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_kind is null) return;

        var shape = Pieces.Shape(_kind.Value, Rotation.Zero);
        var minX = shape.Min(c => c.X);
        var maxX = shape.Max(c => c.X);
        var minY = shape.Min(c => c.Y);
        var maxY = shape.Max(c => c.Y);

        var columns = maxX - minX + 1;
        var rows = maxY - minY + 1;

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;
        Rendering.BlockVisuals.SetPixelScale(scale);

        var cell = Math.Min(
            ActualWidth / (columns + 1.4),
            ActualHeight / (rows + 1.4));
        cell = Math.Floor(cell * scale) / scale;
        if (cell < 2) return;

        var originX = (ActualWidth - columns * cell) / 2 - minX * cell;
        var originY = (ActualHeight - rows * cell) / 2 - minY * cell;

        var set = new HashSet<(int X, int Y)>(shape);

        foreach (var (x, y) in shape)
            BlockVisuals.DrawFill(
                dc, _kind.Value, originX + x * cell, originY + y * cell, cell,
                BlockVisuals.Of(set, x, y));

        foreach (var (x, y) in shape)
            BlockVisuals.DrawOutline(
                dc, _kind.Value, originX + x * cell, originY + y * cell, cell, false,
                BlockVisuals.Of(set, x, y));
    }
}
