using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Astetrisk.App.Views;

/// <summary>
/// 背景流星雨。所有流星都朝同一个方向（左上 → 右下）匀速划过，纯白色，
/// 靠"远近三层"的速度、长度、粗细、亮度差异做出视差，不做随机角度也不做横向漂移。
///
/// 位置由窗口主循环按真实毫秒推进，绘制节流到 30fps，掉帧也不会变速。
/// </summary>
public sealed class MeteorLayer : FrameworkElement
{
    /// <summary>统一下落方向：水平位移 = 垂直位移 × 这个系数。</summary>
    private const double Slant = 0.34;

    /// <summary>流星颜色：淡紫蓝，比纯白柔和。</summary>
    private static readonly Color Tint = Color.FromRgb(0xBD, 0xC6, 0xE2);

    /// <summary>远 / 中 / 近三层：速度、长度、粗细、亮度都不一样，越近越快越亮。</summary>
    private static readonly double[] LayerSpeeds = { 95, 175, 300 };
    private static readonly (double Min, double Max)[] LayerLengths = { (70.0, 120.0), (110.0, 180.0), (150.0, 250.0) };
    private static readonly double[] LayerThickness = { 1.0, 1.4, 2.0 };
    private static readonly byte[] LayerBrightness = { 152, 208, 255 };

    private sealed class Meteor
    {
        public double X;
        public double Y;
        public double Speed;
        public double Length;
        public double Thickness;
        public Brush Head = Brushes.Transparent;
        public Brush Mid = Brushes.Transparent;
        public Brush Tail = Brushes.Transparent;
    }

    private readonly List<Meteor> _meteors = new();
    private readonly Random _random = new(20240607);

    private double _width;
    private double _height;
    private long _lastTickMs = -1;
    private long _lastRenderMs = -1;
    private double _baseLevel = 0.62;

    public MeteorLayer()
    {
        IsHitTestVisible = false;
        Opacity = 0;
    }

    /// <summary>基础透明度：菜单亮一点，局内压暗。</summary>
    public void SetLevel(double level, double milliseconds = 420)
    {
        _baseLevel = level;
        BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(level, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    /// <summary>消行时把亮度顶到 target（0~1）再落回基础值。</summary>
    public void Pulse(double target, double milliseconds = 760)
    {
        var animation = new DoubleAnimationUsingKeyFrames();

        // 0ms 直接顶到目标亮度，然后缓出落回基础值。
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(
            Math.Clamp(Math.Max(target, _baseLevel), 0, 1),
            KeyTime.FromTimeSpan(TimeSpan.Zero)));

        animation.KeyFrames.Add(new EasingDoubleKeyFrame(
            _baseLevel,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

        BeginAnimation(OpacityProperty, animation);
    }

    /// <summary>由窗口主循环推进，单位毫秒。</summary>
    public void Tick(long now)
    {
        if (Visibility != Visibility.Visible) return;

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        if (Math.Abs(width - _width) > 1 || Math.Abs(height - _height) > 1) Rebuild(width, height);

        var delta = _lastTickMs < 0 ? 0 : Math.Clamp(now - _lastTickMs, 0, 100);
        _lastTickMs = now;

        if (delta > 0)
        {
            var seconds = delta / 1000.0;
            foreach (var meteor in _meteors)
            {
                var step = meteor.Speed * seconds;
                meteor.Y += step;
                meteor.X += step * Slant;

                if (meteor.Y - meteor.Length > height || meteor.X - meteor.Length > width + 40)
                    Respawn(meteor, spawnOnScreen: false);
            }
        }

        // 30fps 足够，省一点 CPU。
        if (now - _lastRenderMs < 33) return;
        _lastRenderMs = now;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualHeight <= 0) return;

        foreach (var meteor in _meteors)
        {
            var headLength = meteor.Length * 0.16;
            var midLength = meteor.Length * 0.32;
            var tailLength = meteor.Length - headLength - midLength;

            var x = meteor.X;
            var y = meteor.Y;

            DrawSegment(dc, meteor.Head, meteor.Thickness, x, y, headLength);
            x -= headLength * Slant;
            y -= headLength;

            DrawSegment(dc, meteor.Mid, meteor.Thickness, x, y, midLength);
            x -= midLength * Slant;
            y -= midLength;

            DrawSegment(dc, meteor.Tail, meteor.Thickness, x, y, tailLength);
        }
    }

    private static void DrawSegment(
        DrawingContext dc, Brush brush, double thickness, double x, double y, double length)
    {
        if (length <= 0.5) return;

        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        pen.Freeze();
        dc.DrawLine(pen, new Point(x, y), new Point(x - length * Slant, y - length));
    }

    private void Rebuild(double width, double height)
    {
        _width = width;
        _height = height;

        var target = (int)Math.Clamp(width * height / 26000.0, 12, 36);
        while (_meteors.Count < target) _meteors.Add(new Meteor());
        while (_meteors.Count > target) _meteors.RemoveAt(_meteors.Count - 1);

        foreach (var meteor in _meteors) Respawn(meteor, spawnOnScreen: true);
    }

    private void Respawn(Meteor meteor, bool spawnOnScreen)
    {
        // 远层多、近层少，画面才不会一边重一边轻。
        var roll = _random.NextDouble();
        var layer = roll < 0.45 ? 0 : roll < 0.78 ? 1 : 2;

        var length = LayerLengths[layer].Min
                     + _random.NextDouble() * (LayerLengths[layer].Max - LayerLengths[layer].Min);

        meteor.Length = length;
        meteor.Speed = LayerSpeeds[layer] * (0.9 + _random.NextDouble() * 0.2);
        meteor.Thickness = LayerThickness[layer];

        // 起点铺满整行；因为统一朝右下走，左边要多留一点余量给"还没落进来"的那部分。
        meteor.X = _random.NextDouble() * (_width + length * Slant * 2) - length * Slant;
        meteor.Y = spawnOnScreen
            ? _random.NextDouble() * _height
            : -length - _random.NextDouble() * _height * 0.6;

        var brightness = LayerBrightness[layer];
        meteor.Head = Tinted((byte)brightness);
        meteor.Mid = Tinted((byte)Math.Min(255, brightness * 0.55));
        meteor.Tail = Tinted((byte)Math.Min(255, brightness * 0.22));
    }

    private static Brush Tinted(byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, Tint.R, Tint.G, Tint.B));
        brush.Freeze();
        return brush;
    }
}
