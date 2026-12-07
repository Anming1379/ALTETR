using System.Windows;
using System.Windows.Media;
using Altetr.Core;

namespace Altetr.App.Views;

/// <summary>
/// 对战用的垃圾警告条：把待落的垃圾按段画成一摞小方块，从下往上堆。
///
/// 三个状态（和 TETR.IO 一致）：
///   - 刚收到（倒计时还早）→ 半透明黄
///   - 快落下（倒计时过半）→ 实心红
///   - 排在前面的后续段次     → 半透明黄
/// Windup（单次 8 行以上的大攻击）在顶部画一条金线。
/// </summary>
public sealed class GarbageMeter : FrameworkElement
{
    private static readonly SolidColorBrush TrackBrush = Frozen(Color.FromRgb(0x1E, 0x1E, 0x2E));
    private static readonly SolidColorBrush TrackBorderBrush = Frozen(Color.FromRgb(0x31, 0x32, 0x44));
    private static readonly SolidColorBrush DangerBrush = Frozen(Color.FromRgb(0xF3, 0x8B, 0xA8));
    private static readonly SolidColorBrush WaitingBrush = Frozen(Color.FromArgb(0x8C, 0xF9, 0xE2, 0xAF));
    private static readonly SolidColorBrush ActiveBrush = Frozen(Color.FromRgb(0xF3, 0x8B, 0xA8));
    private static readonly SolidColorBrush WindupBrush = Frozen(Color.FromRgb(0xF9, 0xE2, 0xAF));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public GameEngine? Engine { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        // 轨道：平时也要看得见，否则玩家根本不知道这里有个警告条。
        var trackPen = new Pen(TrackBorderBrush, 1);
        trackPen.Freeze();
        dc.DrawRectangle(TrackBrush, trackPen, new Rect(0.5, 0.5, width - 1, height - 1));

        var engine = Engine;
        if (engine is null) return;

        var segments = engine.PendingGarbageSegments;

        if (segments.Length == 0)
        {
            // 空的时候在底部留一个"底座"，让人一眼看出这是从下往上堆的。
            dc.DrawRectangle(TrackBorderBrush, null, new Rect(0, height - 2, width, 2));
            return;
        }

        const double gap = 2;
        var blockHeight = Math.Max(3.0, Math.Min(8.0, (height - gap * 24) / 24.0));
        var fraction = engine.GarbageTimerFraction;

        // 第一段：倒计时过半就从"半透明黄"变成"实心红"，表示马上就要落了。
        var headBrush = fraction <= 0.5 ? ActiveBrush : WaitingBrush;

        var y = height - 2;

        for (var i = 0; i < segments.Length; i++)
        {
            var count = Math.Min(segments[i], 20);
            for (var n = 0; n < count; n++)
            {
                y -= blockHeight;
                if (y < 1) break;

                dc.DrawRectangle(i == 0 ? headBrush : WaitingBrush, null, new Rect(1, y, width - 2, blockHeight));
                y -= gap;
                if (y < 1) break;
            }

            if (y < 1) break;
        }

        // Windup：顶上一条金线，表示"这是个大攻击，会一段一段落"。
        if (engine.GarbageIsWindup)
            dc.DrawRectangle(WindupBrush, null, new Rect(1, 2, width - 2, 3));

        // 危险：整条套一圈红边。
        if (engine.GarbageIsDanger)
        {
            var pen = new Pen(DangerBrush, 2);
            pen.Freeze();
            dc.DrawRectangle(null, pen, new Rect(1, 1, width - 2, height - 2));
        }
    }
}
