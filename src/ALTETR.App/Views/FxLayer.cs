using System.Windows;
using System.Windows.Media;
using Altetr.Core;

namespace Altetr.App.Views;

public enum FxKind
{
    Quad,
    Spin,
    AllClear,
    BigB2b,
    Combo,
}

/// <summary>
/// 特殊消行的粒子特效层：纯 UI 粒子，不参与方块逻辑，也不给方块加任何动画。
/// 粒子按真实毫秒推进，因此掉帧时不会加速或变慢。
/// </summary>
public sealed class FxLayer : FrameworkElement
{
    private enum ParticleKind
    {
        Streak,
        Spark,
        Ring,
        Beam,
    }

    private struct Particle
    {
        public ParticleKind Kind;
        public double X;
        public double Y;
        public double Vx;
        public double Vy;
        public double Size;
        public double Thickness;
        public double Age;
        public double Life;
        public Color Color;
    }

    private readonly List<Particle> _particles = new();
    private readonly Random _random = new();

    private long _now;
    private long _lastTick;

    public FxLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void Reset()
    {
        _particles.Clear();
        InvalidateVisual();
    }

    public void Tick(long nowMs)
    {
        if (_particles.Count == 0)
        {
            _lastTick = nowMs;
            _now = nowMs;
            return;
        }

        var dt = Math.Clamp(nowMs - _lastTick, 0, 50) / 1000.0;
        _lastTick = nowMs;
        _now = nowMs;

        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Age += dt * 1000;
            if (p.Age >= p.Life)
            {
                _particles.RemoveAt(i);
                continue;
            }

            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            p.Vy += p.Kind == ParticleKind.Streak ? 260 * dt : 820 * dt;
            _particles[i] = p;
        }

        InvalidateVisual();
    }

    /// <summary>
    /// displayRows 是可见区的行号（0..19）。缺少上下文时传空即可，粒子会固定在场地中央生成。
    /// </summary>
    public void Burst(FxKind kind, IReadOnlyList<int> displayRows, Color accent)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        switch (kind)
        {
            case FxKind.Quad:
            {
                // 整个被消区域作为"一整块"爆发：一条贯穿全场的光带 + 白色核心 + 扩散环，
                // 不做逐行的横线，避免多行消除时出现一排条纹。
                var cellHeight = height / Board.VisibleRows;
                var top = displayRows.Count > 0 ? displayRows.Min() : Board.VisibleRows / 2;
                var bottom = displayRows.Count > 0 ? displayRows.Max() : Board.VisibleRows / 2 + 3;

                var yTop = top * cellHeight;
                var yBottom = (bottom + 1) * cellHeight;
                var middle = (yTop + yBottom) / 2;
                var span = Math.Max(cellHeight, yBottom - yTop);

                AddBeam(width, middle, accent, 420, Math.Clamp(span * 0.45, 8, 52));
                AddBeam(width, middle, Colors.White, 280, 2);
                AddRing(width / 2, middle, accent, 260, 380);

                for (var i = 0; i < 26; i++)
                    AddStreak(width, yTop, yBottom, i % 3 == 0 ? accent : Colors.White);

                break;
            }

            case FxKind.Spin:
                AddRing(width / 2, height / 2, accent, 170, 300);
                AddRing(width / 2, height / 2, Colors.White, 120, 420);
                for (var i = 0; i < 18; i++) AddSpark(width / 2, height / 2, accent);
                break;

            case FxKind.AllClear:
                // 全场金色：从两侧向中间扫，加一圈大扩散。
                for (var i = 0; i < 26; i++)
                {
                    var p = new Particle
                    {
                        Kind = ParticleKind.Spark,
                        X = _random.NextDouble() * width,
                        Y = -10 - _random.NextDouble() * height * 0.4,
                        Vx = (_random.NextDouble() - 0.5) * 160,
                        Vy = 120 + _random.NextDouble() * 220,
                        Size = 3 + _random.NextDouble() * 4,
                        Age = 0,
                        Life = 900 + _random.NextDouble() * 500,
                        Color = i % 3 == 0 ? accent : Colors.White,
                    };
                    _particles.Add(p);
                }

                AddRing(width / 2, height / 2, accent, 320, 620);
                break;

            case FxKind.BigB2b:
                for (var i = 0; i < 10; i++)
                    AddStreak(width, height * 0.2, height * 0.8, accent);
                break;

            case FxKind.Combo:
                AddRing(width / 2, height / 2, accent, 140, 260);
                break;
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_particles.Count == 0) return;

        foreach (var p in _particles)
        {
            var life = Math.Clamp(1 - p.Age / p.Life, 0, 1);
            // 缓出：起手最亮，前几帧就掉掉大半亮度，剩下一条长尾巴慢慢收。
            var drop = p.Kind == ParticleKind.Beam ? Math.Pow(life, 1.9) : Math.Pow(life, 2.8);
            var alpha = (byte)Math.Clamp(255 * drop * (p.Thickness > 4 ? 0.55 : 1.0), 0, 255);
            if (alpha == 0) continue;

            switch (p.Kind)
            {
                case ParticleKind.Streak:
                {
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, p.Color.R, p.Color.G, p.Color.B)), 3);
                    pen.Freeze();
                    dc.DrawLine(pen, new Point(p.X, p.Y), new Point(p.X, p.Y - p.Size));
                    break;
                }

                case ParticleKind.Spark:
                {
                    var brush = new SolidColorBrush(Color.FromArgb(alpha, p.Color.R, p.Color.G, p.Color.B));
                    brush.Freeze();
                    dc.DrawRectangle(brush, null, new Rect(p.X, p.Y, p.Size, p.Size));
                    break;
                }

                case ParticleKind.Beam:
                {
                    var progress = p.Age / p.Life;
                    var half = p.Size * EaseOut(progress);
                    var brush = new SolidColorBrush(Color.FromArgb(alpha, p.Color.R, p.Color.G, p.Color.B));
                    brush.Freeze();
                    var thickness = Math.Max(1, p.Thickness);
                    dc.DrawRectangle(brush, null, new Rect(p.X - half, p.Y - thickness / 2, half * 2, thickness));
                    break;
                }

                case ParticleKind.Ring:
                {
                    var progress = p.Age / p.Life;
                    var radius = 8 + (p.Size - 8) * EaseOut(progress);
                    var pen = new Pen(
                        new SolidColorBrush(Color.FromArgb((byte)(alpha * 0.7), p.Color.R, p.Color.G, p.Color.B)),
                        2);
                    pen.Freeze();
                    dc.DrawEllipse(null, pen, new Point(p.X, p.Y), radius, radius);
                    break;
                }
            }
        }
    }

    private void AddBeam(double width, double y, Color color, double life, double thickness)
    {
        _particles.Add(new Particle
        {
            Kind = ParticleKind.Beam,
            X = width / 2,
            Y = y,
            Size = width / 2,
            Thickness = thickness,
            Age = 0,
            Life = life,
            Color = color,
        });
    }

    private void AddStreak(double width, double yFrom, double yTo, Color color)
    {
        _particles.Add(new Particle
        {
            Kind = ParticleKind.Streak,
            X = _random.NextDouble() * width,
            Y = yFrom + _random.NextDouble() * Math.Max(1, yTo - yFrom),
            Vx = (_random.NextDouble() - 0.5) * 220,
            Vy = -260 - _random.NextDouble() * 240,
            Size = 22 + _random.NextDouble() * 34,
            Age = 0,
            Life = 300 + _random.NextDouble() * 220,
            Color = color,
        });
    }

    private void AddSpark(double originX, double originY, Color color)
    {
        var angle = _random.NextDouble() * Math.PI * 2;
        var speed = 120 + _random.NextDouble() * 260;
        _particles.Add(new Particle
        {
            Kind = ParticleKind.Spark,
            X = originX,
            Y = originY,
            Vx = Math.Cos(angle) * speed,
            Vy = Math.Sin(angle) * speed - 80,
            Size = 2 + _random.NextDouble() * 3,
            Age = 0,
            Life = 320 + _random.NextDouble() * 260,
            Color = color,
        });
    }

    private void AddRing(double x, double y, Color color, double size, double life)
    {
        _particles.Add(new Particle
        {
            Kind = ParticleKind.Ring,
            X = x,
            Y = y,
            Size = size,
            Age = 0,
            Life = life,
            Color = color,
        });
    }

    /// <summary>四次缓出：起手极快、收尾很慢，光带张开和扩散环都用它。</summary>
    private static double EaseOut(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var inverse = 1 - t;
        return 1 - inverse * inverse * inverse * inverse;
    }
}
