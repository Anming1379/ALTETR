using System.Windows;
using System.Windows.Media;
using Altetr.Core;

namespace Altetr.App.Views;

/// <summary>
/// 对战用的垃圾警告条（场地左边那一条竖轨）：待落的垃圾按"层"从下往上堆。
///
/// 画法照着游戏里的方块来，不做圆角/渐变：
///   - 轨道是凹槽：底色比面板深，左边一条暗线、右边一条亮线做出凹陷感
///   - 每一层垃圾 = 一块实心小砖，砖顶提亮 1px，砖与砖之间留 1px 缝
///   - 段与段之间再拉开 3px，一眼能看出"这是几批垃圾、每批几行"
///
/// 颜色语义（和 TETR.IO 一致）：
///   - 还不急（倒计时过半前）→ 半透明金
///   - 马上落地（倒计时过半）→ 实心红
///   - Windup（单次 8 行以上的大攻击）→ 整垛顶上压一条金线
///   - 危险线（TETR.IO 的 garbagecap = 8 行）→ 横着一条半透明红刻度
/// </summary>
public sealed class GarbageMeter : FrameworkElement
{
    /// <summary>危险刻度：待落垃圾到 8 行就顶到 TETR.IO 的 garbagecap。</summary>
    private const int CapLines = 8;

    /// <summary>
    /// 轨道里最多画多少层：和场地一样 20 行，于是垃圾条和场地的行高天然对齐，
    /// 第 8 行那条危险刻度也刚好落在场地第 8 行的高度上。
    /// </summary>
    private const int MaxLines = Board.VisibleRows;

    // 底色 / 凹槽
    private static readonly SolidColorBrush TrackBrush = Frozen(Color.FromRgb(0x15, 0x15, 0x1F));
    private static readonly SolidColorBrush TrackShadeBrush = Frozen(Color.FromRgb(0x0C, 0x0C, 0x14));
    private static readonly SolidColorBrush TrackLightBrush = Frozen(Color.FromRgb(0x2A, 0x2A, 0x3C));

    // 垃圾层
    private static readonly SolidColorBrush WaitingBrush = Frozen(Color.FromArgb(0xB8, 0xF9, 0xE2, 0xAF));
    private static readonly SolidColorBrush WaitingTopBrush = Frozen(Color.FromArgb(0xE6, 0xFA, 0xEC, 0xC8));
    private static readonly SolidColorBrush ActiveBrush = Frozen(Color.FromRgb(0xF3, 0x8B, 0xA8));
    private static readonly SolidColorBrush ActiveTopBrush = Frozen(Color.FromRgb(0xFF, 0xC4, 0xD3));
    private static readonly SolidColorBrush WindupBrush = Frozen(Color.FromRgb(0xF9, 0xE2, 0xAF));
    private static readonly SolidColorBrush SurfaceBrush = Frozen(Color.FromArgb(0xFF, 0xFA, 0xEC, 0xC8));
    private static readonly SolidColorBrush TickerBrush = Frozen(Color.FromArgb(0x9A, 0xF3, 0x8B, 0xA8));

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

        // 1) 凹槽：底色 + 左暗右亮两条 1px 边
        dc.DrawRectangle(TrackBrush, null, new Rect(0, 0, width, height));
        dc.DrawRectangle(TrackShadeBrush, null, new Rect(0, 0, 1, height));
        dc.DrawRectangle(TrackLightBrush, null, new Rect(width - 1, 0, 1, height));

        var engine = Engine;
        var segments = engine?.PendingGarbageSegments ?? System.Array.Empty<int>();

        // 2) 一层垃圾的格距：轨道里放得下 MaxLines 层
        const double pad = 2;
        var inner = height - pad * 2;
        if (inner <= 0) return;

        var slot = inner / MaxLines;
        var barHeight = System.Math.Max(2, slot - 1);

        var y = height - pad;
        var drawn = 0;

        if (segments.Length > 0)
        {
            var fraction = engine!.GarbageTimerFraction;
            var headActive = fraction <= 0.5;

            for (var i = 0; i < segments.Length && drawn < MaxLines; i++)
            {
                var lines = System.Math.Min(segments[i], MaxLines - drawn);
                for (var n = 0; n < lines; n++)
                {
                    y -= barHeight;
                    if (y < pad) break;

                    var isHead = i == 0;
                    var fill = isHead && headActive ? ActiveBrush : WaitingBrush;
                    var top = isHead && headActive ? ActiveTopBrush : WaitingTopBrush;

                    dc.DrawRectangle(fill, null, new Rect(1, y, width - 2, barHeight));
                    // 砖顶提亮 1px，和场地里的垃圾行一个质感
                    dc.DrawRectangle(top, null, new Rect(1, y, width - 2, 1));

                    y -= 1;
                    drawn++;
                }

                // 段与段之间再拉开一点，能数出"几批"
                if (i < segments.Length - 1) y -= 3;
                if (y < pad) break;
            }

            // 2.5) 整垛的顶面再压一条更亮的线，让"垃圾堆到哪了"一目了然
            var surfaceY = y;
            if (surfaceY > pad)
                dc.DrawRectangle(SurfaceBrush, null, new Rect(1, surfaceY, width - 2, 1));

            // 3) Windup：整垛顶上压一条金线
            if (engine.GarbageIsWindup && y > pad + 2)
            {
                dc.DrawRectangle(WindupBrush, null, new Rect(1, y - 3, width - 2, 2));
                dc.DrawRectangle(WindupBrush, null, new Rect(1, y - 3, 1, 3));
                dc.DrawRectangle(WindupBrush, null, new Rect(width - 2, y - 3, 1, 3));
            }
        }
        else
        {
            // 空的时候给个"底座"，让人看得出这是从下往上堆的
            dc.DrawRectangle(TrackLightBrush, null, new Rect(1, height - pad - 2, width - 2, 2));
        }

        // 4) 危险刻度：第 8 层的位置横着一条红线（TETR.IO 的 garbagecap 位置）
        var tickerY = height - pad - CapLines * slot;
        if (tickerY > pad)
            dc.DrawRectangle(TickerBrush, null, new Rect(0, System.Math.Round(tickerY), width, 1));
    }
}
