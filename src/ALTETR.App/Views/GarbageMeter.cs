using System.Windows;
using System.Windows.Media;
using Altetr.Core;

namespace Altetr.App.Views;

/// <summary>
/// 对战用的垃圾警告条：把待落的垃圾按段画成一摞小方块。
/// 最下面那一段（马上就要落下的）用实心红，后面几段用半透明红，
/// Windup 期间整条会闪一下，提醒"这一口很大，赶紧抵消"。
/// </summary>
public sealed class GarbageMeter : FrameworkElement
{
    private static readonly SolidColorBrush ActiveBrush = Frozen(Color.FromRgb(0xF3, 0x8B, 0xA8));
    private static readonly SolidColorBrush WaitingBrush = Frozen(Color.FromArgb(0x66, 0xF3, 0x8B, 0xA8));
    private static readonly SolidColorBrush WindupBrush = Frozen(Color.FromRgb(0xF9, 0xE2, 0xAF));
    private static readonly SolidColorBrush TrackBrush = Frozen(Color.FromArgb(0x2A, 0xCD, 0xD6, 0xF4));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public GameEngine? Engine { get; set; }

    /// <summary>倒计时进度用 0..1，由主循环每帧喂进来（控件自己不去读时钟）。</summary>
    public double TimerFraction { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        // 轨道
        dc.DrawRectangle(TrackBrush, null, new Rect(0, 0, width, height));

        var engine = Engine;
        if (engine is null) return;

        var segments = engine.PendingGarbageSegments;
        if (segments.Length == 0) return;

        const double gap = 2;
        var blockWidth = width;
        var lineHeight = Math.Max(3.0, Math.Min(9.0, (height - gap * 12) / 20.0));

        // 从底部往上堆：先到的在下面、更"要命"，越靠上越远。
        var y = height;

        for (var i = 0; i < segments.Length; i++)
        {
            var count = Math.Min(segments[i], 20);
            for (var n = 0; n < count; n++)
            {
                y -= lineHeight;
                if (y < 0) return;

                var brush = i == 0 ? ActiveBrush : WaitingBrush;
                dc.DrawRectangle(brush, null, new Rect(0, y, blockWidth, lineHeight));
                y -= gap;
                if (y < 0) return;
            }
        }

        // Windup：顶上画一条金色提示，表示"大攻击在排队"。
        if (engine.GarbageIsWindup)
            dc.DrawRectangle(WindupBrush, null, new Rect(0, 0, blockWidth, 3));
    }
}
