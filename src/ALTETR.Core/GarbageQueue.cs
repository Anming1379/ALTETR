namespace Altetr.Core;

/// <summary>
/// 垃圾队列。规则参考 TETR.IO 的 TETRA LEAGUE：
///
/// - 收到的攻击先"入账"，等一段时间才真的压到场地底部；
/// - 这段时间里自己消行发出的攻击会先抵消待落垃圾（这就是"防守"）；
/// - 单次收到的攻击 &gt;= 8 行时触发 Windup：拆成每段 4 行，先等 1 秒，
///   之后每段间隔 0.5 秒，最多拆 4 段，剩下的全塞进最后一段；
/// - 待落垃圾到 8 行以上算危险，界面会亮红色警告。
/// </summary>
public sealed class GarbageQueue
{
    /// <summary>普通攻击从收到到落下的延迟（毫秒）。</summary>
    public const int DefaultDelayMs = 500;

    /// <summary>触发 Windup 的单次攻击行数门槛。</summary>
    public const int WindupThreshold = 8;

    /// <summary>Windup 第一段的延迟（毫秒）。</summary>
    public const int WindupFirstDelayMs = 1000;

    /// <summary>Windup 之后每段之间的间隔（毫秒）。</summary>
    public const int WindupDelayMs = 500;

    /// <summary>Windup 最多拆几段。</summary>
    public const int WindupMaxSegments = 4;

    /// <summary>待落垃圾达到这个数量就算危险。</summary>
    public const int DangerThreshold = 8;

    /// <summary>一段待落垃圾：行数 + 轮到自己落下前的延迟。</summary>
    private sealed class Segment
    {
        public int Lines;
        public int DelayMs;
    }

    private readonly int _delayMs;
    private readonly List<Segment> _segments = new();

    /// <summary>还在 Windup 里（第一段还没开始掉）。</summary>
    public bool IsWindup => _segments.Count > 0 && _segments.Count > 1 && _segments[0].DelayMs > _delayMs;

    public GarbageQueue(int delayMs = DefaultDelayMs) => _delayMs = Math.Max(1, delayMs);

    /// <summary>还没落下的垃圾行数。</summary>
    public int Pending
    {
        get
        {
            var total = 0;
            foreach (var segment in _segments) total += segment.Lines;
            return total;
        }
    }

    public bool IsDanger => Pending >= DangerThreshold;

    /// <summary>队首那一段距离落下还剩多少毫秒。</summary>
    public int DelayRemainingMs => _segments.Count == 0 ? 0 : Math.Max(0, _segments[0].DelayMs);

    /// <summary>队首那一段的总延迟，用来算进度条。</summary>
    private int HeadDelayTotal => _segments.Count == 0
        ? 0
        : Math.Max(1, _segments[0].Lines >= WindupThreshold ? WindupFirstDelayMs : _delayMs);

    /// <summary>待落垃圾的倒计时进度：1 = 刚收到，0 = 马上落下。</summary>
    public double TimerFraction => _segments.Count == 0
        ? 0
        : Math.Clamp(_segments[0].DelayMs / (double)HeadDelayTotal, 0, 1);

    /// <summary>待落垃圾的分段（界面画警告条用），从先到后。</summary>
    public int[] Segments
    {
        get
        {
            var result = new int[_segments.Count];
            for (var i = 0; i < _segments.Count; i++) result[i] = _segments[i].Lines;
            return result;
        }
    }

    /// <summary>
    /// 收到攻击。<paramref name="lines"/> &gt;= 8 会触发 Windup 拆段。
    /// </summary>
    public void Send(int lines)
    {
        if (lines <= 0) return;

        if (lines < WindupThreshold)
        {
            var segment = new Segment { Lines = lines, DelayMs = _delayMs };
            _segments.Add(segment);
            return;
        }

        var remaining = lines;
        for (var i = 0; i < WindupMaxSegments && remaining > 0; i++)
        {
            var isLast = i == WindupMaxSegments - 1;
            var take = isLast ? remaining : Math.Min(4, remaining);
            _segments.Add(new Segment
            {
                Lines = take,
                DelayMs = i == 0 ? WindupFirstDelayMs : WindupDelayMs,
            });
            remaining -= take;
        }
    }

    /// <summary>
    /// 用自己这次消行发出的攻击抵消待落垃圾，返回实际抵消掉的行数（从最早的段开始吃）。
    /// </summary>
    public int Cancel(int attack)
    {
        if (attack <= 0 || _segments.Count == 0) return 0;

        var left = attack;
        var cancelled = 0;

        while (left > 0 && _segments.Count > 0)
        {
            var head = _segments[0];
            var take = Math.Min(left, head.Lines);
            head.Lines -= take;
            left -= take;
            cancelled += take;

            if (head.Lines == 0) _segments.RemoveAt(0);
        }

        return cancelled;
    }

    /// <summary>推进倒计时，返回这一帧该落下的行数（只会是队首那一段）。</summary>
    public int Update(int deltaMs)
    {
        if (_segments.Count == 0 || deltaMs <= 0) return 0;

        var head = _segments[0];
        head.DelayMs -= deltaMs;
        if (head.DelayMs > 0) return 0;

        // 时间多出来的部分带到下一段，掉帧也不会让垃圾整体变慢。
        var carry = -head.DelayMs;
        var dropped = head.Lines;
        _segments.RemoveAt(0);

        if (_segments.Count > 0) _segments[0].DelayMs -= carry;
        return dropped;
    }

    public void Clear() => _segments.Clear();

    /// <summary>
    /// 为一批垃圾生成每行的洞位置。行数少时是"整洁"垃圾（整批同一个洞），
    /// 8 行以上变成"脏"垃圾（逐行随机），和 TETR.IO 的 messiness 规则一致。
    /// </summary>
    public static int[] HolesFor(int lines, Random random)
    {
        var holes = new int[Math.Max(1, lines)];

        if (lines >= DangerThreshold)
        {
            for (var i = 0; i < holes.Length; i++) holes[i] = random.Next(Board.Width);
            return holes;
        }

        var column = random.Next(Board.Width);
        for (var i = 0; i < holes.Length; i++) holes[i] = column;
        return holes;
    }
}
