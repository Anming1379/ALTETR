using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Astetrisk.App;

/// <summary>界面动画小工具：淡入淡出、上浮入场、缩放、数值弹跳。只作用于 UI，不动方块。</summary>
public static class Anim
{
    public static void FadeIn(UIElement element, double milliseconds = 180)
    {
        element.Visibility = Visibility.Visible;
        element.Opacity = 1;
        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    public static void FadeOut(UIElement element, double milliseconds = 140, Action? completed = null)
    {
        var animation = new DoubleAnimation(0, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };

        animation.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
            element.Visibility = Visibility.Collapsed;
            completed?.Invoke();
        };

        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    /// <summary>淡入 + 上浮，用于分阶段出场的文字和面板。</summary>
    public static void RiseIn(FrameworkElement element, double offset = 14, double milliseconds = 260, double delayMs = 0)
    {
        var transform = new TranslateTransform(0, offset);
        element.RenderTransform = transform;
        element.Visibility = Visibility.Visible;
        element.Opacity = 1;

        var begin = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { BeginTime = begin, EasingFunction = ease });

        transform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(offset, 0, duration) { BeginTime = begin, EasingFunction = ease });
    }

    /// <summary>
    /// 逐字炸开入场：每个字从下方弹上来、带回弹，适合结算页的标题。
    /// 调用方负责把文字拆成一个个独立的 TextBlock。
    /// </summary>
    /// <summary>很硬的缓出：前 20% 就把大部分位移走完，剩下"啪"一下刹住，没有回弹。</summary>
    private static IEasingFunction HardEase() => new QuinticEase { EasingMode = EasingMode.EaseOut };

    /// <summary>
    /// 逐字炸开的入场：字号从大一点点压回正常、位置从下方猛地上来、不透明度线性"啪"一下到位。
    /// 全程不回弹 —— 回弹（BackEase）看着软绵绵的，这里要的是干脆。
    /// </summary>
    public static void Splash(FrameworkElement element, double delayMs = 0, double from = 10, double milliseconds = 125)
    {
        var translate = new TranslateTransform(0, from);
        var scale = new ScaleTransform(1.14, 1.14);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);
        element.RenderTransform = group;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.Visibility = Visibility.Visible;
        element.Opacity = 1;

        var begin = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(milliseconds);

        // 不透明度：线性、只用一半时长，字几乎是一瞬间出现的（"砍"进来的感觉）。
        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds * 0.45))
            {
                BeginTime = begin,
            });

        translate.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(from, 0, duration) { BeginTime = begin, EasingFunction = HardEase() });

        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1.14, 1, duration) { BeginTime = begin, EasingFunction = HardEase() });
        scale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1.14, 1, duration) { BeginTime = begin, EasingFunction = HardEase() });
    }

    public static void GrowLine(FrameworkElement element, double milliseconds = 150, double delayMs = 0)
    {
        var scale = new ScaleTransform(0, 1);
        element.RenderTransform = scale;
        element.RenderTransformOrigin = new Point(0.5, 0.5);

        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds))
            {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
                EasingFunction = HardEase(),
            });
    }

    /// <summary>带方向的滑入 + 淡入，用于菜单按钮这类需要"从侧面飞进来"的元素。</summary>
    public static void SlideIn(FrameworkElement element, double fromX, double fromY, double milliseconds = 420, double delayMs = 0)
    {
        var transform = new TranslateTransform(fromX, fromY);
        element.RenderTransform = transform;
        element.Visibility = Visibility.Visible;
        element.Opacity = 1;

        var begin = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { BeginTime = begin, EasingFunction = ease });

        transform.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(fromX, 0, duration) { BeginTime = begin, EasingFunction = ease });

        transform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(fromY, 0, duration) { BeginTime = begin, EasingFunction = ease });
    }

    /// <summary>由小放大进入，用于整块界面切换。</summary>
    public static void ZoomIn(FrameworkElement element, double from = 0.96, double milliseconds = 260, double delayMs = 0)
    {
        var scale = new ScaleTransform(from, from);
        element.RenderTransform = scale;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.Visibility = Visibility.Visible;
        element.Opacity = 1;

        var begin = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { BeginTime = begin, EasingFunction = ease });

        var grow = new DoubleAnimation(from, 1, duration) { BeginTime = begin, EasingFunction = ease };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    /// <summary>数值变化时"顶一下"。AutoReverse 会自动回到 1。</summary>
    public static void Pop(FrameworkElement element, double amount = 0.16, double milliseconds = 150, double delayMs = 0)
    {
        if (element.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(1, 1);
            element.RenderTransform = scale;
        }

        element.RenderTransformOrigin = new Point(0.5, 0.5);

        var animation = new DoubleAnimation(1, 1 + amount, TimeSpan.FromMilliseconds(milliseconds / 2))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            AutoReverse = true,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    /// <summary>极慢的明暗呼吸，用于标题这类长时间停留的元素。</summary>
    public static void Breathe(UIElement element, double from = 0.86, double to = 1.0, double periodMs = 3600, double delayMs = 0)
    {
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(periodMs / 2))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };

        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    /// <summary>淡到指定不透明度（160ms 缓出，用于悬停提示这类小反馈）。</summary>
    public static void FadeTo(UIElement element, double to, double milliseconds = 160)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };

        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    /// <summary>文字颜色渐变，悬停高亮用（不会被冻结的画刷直接改写颜色）。</summary>
    public static void Tint(TextBlock text, Color to, double milliseconds = 160)
    {
        if (text.Foreground is not SolidColorBrush { IsFrozen: false } brush)
        {
            brush = new SolidColorBrush(text.Foreground is SolidColorBrush current ? current.Color : Colors.White);
            text.Foreground = brush;
        }

        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(to, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    /// <summary>超调缓出：末尾会冲过头再回来，适合动作文字。</summary>
    public static double EaseOutBack(double t)
    {
        t = Math.Clamp(t, 0, 1);
        const double c1 = 2.2;
        const double c3 = c1 + 1;
        var p = t - 1;
        return 1 + c3 * p * p * p + c1 * p * p;
    }

    public static double EaseOutCubic(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var inverse = 1 - t;
        return 1 - inverse * inverse * inverse;
    }
}
