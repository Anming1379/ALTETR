namespace Astetrisk.Core;

/// <summary>
/// 垃圾队列。规则参考 TETR.IO 的 TETRA LEAGUE：
///
/// - 收到的攻击先"入账"，**再放几块方块之后**才真的压到场地底部
///   （延迟是按"方块个数"算的，不是按毫秒——这样不管手快手慢，
///   都是"我还能再摆 N 块"的节奏，和 TETR.IO 的手感一致）；
/// - 这段时间里自己消行发出的攻击会先抵消待落垃圾（这就是"防守"）；
/// - 单次收到的攻击 &gt;= 8 行时触发 Windup：拆成每段 4 行，第一段等 3 块、
///   之后每段等 2 块，最多拆 4 段，剩下的全塞进最后一段；
/// - 待落垃圾到 8 行以上算危险，界面会亮红色警告。
/// </summary>
public sealed class GarbageQueue
{
    /// <summary>普通攻击从收到到落下，要再放几块方块。</summary>
    public const int DefaultDelayPieces = 2;

    /// <summary>触发 Windup 的单次攻击行数门槛。</summary>
    public const int WindupThreshold = 8;

    /// <summary>Windup 第一段要再放几块。</summary>
    public const int WindupFirstDelayPieces = 3;

    /// <summary>Windup 之后每段之间隔几块。</summary>
    public const int WindupDelayPieces = 2;

    /// <summary>Windup 最多拆几段。</summary>
    public const int WindupMaxSegments = 4;

    /// <summary>Windup 每段的行数（TETR.IO 是 16 行拆成 4 段 x 4）。</summary>
    public const int WindupChunkLines = 4;

    /// <summary>单次攻击的容量上限 = 段数 x 每段行数（超出的部分直接丢掉，和 TETR.IO 一致）。</summary>
    public const int MaxAttackLines = WindupMaxSegments * WindupChunkLines;

    /// <summary>待落垃圾达到这个数量就算危险。</summary>
    public const int DangerThreshold = 8;

    /// <summary>一段待落垃圾：行数 + 轮到自己落下前还要放几块。</summary>
    private sealed class Segment
    {
        public int Lines;
        public int Pieces;
        public int PiecesTotal;
    }

    private readonly int _delayPieces;
    private readonly List<Segment> _segments = new();

    /// <summary>还在 Windup 里（第一段比普通延迟更靠后）。</summary>
    public bool IsWindup => _segments.Count > 1 && _segments[0].PiecesTotal > _delayPieces;

    public GarbageQueue(int delayPieces = DefaultDelayPieces) =>
        _delayPieces = Math.Max(1, delayPieces);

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

    /// <summary>队首那一段还要再放几块才会落下。</summary>
    public int PiecesRemaining => _segments.Count == 0 ? 0 : Math.Max(0, _segments[0].Pieces);

    /// <summary>待落垃圾的进度：1 = 刚收到，0 = 再放一块就落下。</summary>
    public double TimerFraction => _segments.Count == 0
        ? 0
        : Math.Clamp(_segments[0].Pieces / (double)Math.Max(1, _segments[0].PiecesTotal), 0, 1);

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
            _segments.Add(new Segment
            {
                Lines = lines,
                Pieces = _delayPieces,
                PiecesTotal = _delayPieces,
            });
            return;
        }

        var remaining = lines;
        for (var i = 0; i < WindupMaxSegments && remaining > 0; i++)
        {
            var isLast = i == WindupMaxSegments - 1;
            // 和 TETR.IO 一样：一批最多拆 4 段、每段 4 行，超过 16 行的部分丢掉。
            var take = Math.Min(WindupChunkLines, remaining);
            var pieces = i == 0 ? WindupFirstDelayPieces : WindupDelayPieces;
            _segments.Add(new Segment
            {
                Lines = take,
                Pieces = pieces,
                PiecesTotal = pieces,
            });
            remaining -= take;
            if (isLast) remaining = 0;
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

    /// <summary>
    /// 玩家放下了一块方块，推进一次延迟计数。
    /// 返回这次该压下来的行数（只会是队首那一段，0 表示还没到时候）。
    /// </summary>
    public int OnPiecePlaced()
    {
        if (_segments.Count == 0) return 0;

        var head = _segments[0];
        head.Pieces--;
        if (head.Pieces > 0) return 0;

        var dropped = head.Lines;
        _segments.RemoveAt(0);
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
