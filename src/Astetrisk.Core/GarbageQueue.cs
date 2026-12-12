namespace Astetrisk.Core;

/// <summary>
/// 垃圾队列。规则参考 TETR.IO 的 TETRA LEAGUE：
///
/// - 收到的攻击先"入账"，等**时间**到了、而且**又放了几块方块**之后才真的压到底部。
///   时间这一条是照着 TETR.IO 客户端抄的：攻击到达后有 120 帧（2000ms）的 windup，
///   之后每多一段再等 60+30n 帧。只按"方块个数"算的话，手快的人 5 PPS 下 2 块
///   就只有 400ms，根本来不及反打抵消——这就是"垃圾来得太快"的原因；
/// - 这段时间里自己消行发出的攻击会先抵消待落垃圾（这就是"防守"）；
/// - 单次收到的攻击 &gt;= 8 行时触发 Windup：拆成每段 4 行，第一段等 3 块、
///   之后每段等 2 块，最多拆 4 段，剩下的全塞进最后一段；
/// - 待落垃圾到 8 行以上算危险，界面会亮红色警告。
/// </summary>
public sealed class GarbageQueue
{
    /// <summary>普通攻击从收到到落下，要再放几块方块（和时间门槛同时满足才落）。</summary>
    public const int DefaultDelayPieces = 2;

    /// <summary>普通攻击从收到到落下要等多久：TETR.IO 的 windup 是 120 帧 ≈ 2000ms。</summary>
    public const int DefaultDelayMs = 2000;

    /// <summary>Windup 多拆一段就再多等多久（TETR.IO 是 60+30n 帧，取 1000ms 一档）。</summary>
    public const int WindupExtraDelayMs = 1000;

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

    /// <summary>一段待落垃圾：行数 + 还要放几块 + 还要等多少毫秒。</summary>
    private sealed class Segment
    {
        public int Lines;
        public int Pieces;
        public int PiecesTotal;
        public int WaitMs;
        public int WaitTotalMs;

        /// <summary>这一段是不是 Windup（单次 8 行以上）拆出来的第一批。</summary>
        public bool Windup;
    }

    private readonly int _delayPieces;
    private readonly List<Segment> _segments = new();

    /// <summary>还在 Windup 里（队首是单次 8 行以上拆出来的第一批）。</summary>
    public bool IsWindup => _segments.Count > 0 && _segments[0].Windup;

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

    /// <summary>队首那一段还要再等多少毫秒才会落下。</summary>
    public int WaitRemaining => _segments.Count == 0 ? 0 : Math.Max(0, _segments[0].WaitMs);

    /// <summary>
    /// 待落垃圾的进度：1 = 刚收到，0 = 就要落下。
    /// 时间和方块数两个门槛都要满足，所以取**更慢的那个**，进度条才不会提前见底。
    /// </summary>
    public double TimerFraction
    {
        get
        {
            if (_segments.Count == 0) return 0;

            var head = _segments[0];
            var time = head.WaitMs / (double)Math.Max(1, head.WaitTotalMs);
            var pieces = head.Pieces / (double)Math.Max(1, head.PiecesTotal);
            return Math.Clamp(Math.Max(time, pieces), 0, 1);
        }
    }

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
                WaitMs = DefaultDelayMs,
                WaitTotalMs = DefaultDelayMs,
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
            var wait = DefaultDelayMs + i * WindupExtraDelayMs;
            _segments.Add(new Segment
            {
                Lines = take,
                Pieces = pieces,
                PiecesTotal = pieces,
                WaitMs = wait,
                WaitTotalMs = wait,
                Windup = i == 0,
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
    /// 推进延迟计时。返回这次该压下来的行数（只会是队首那一段，0 表示还没到时候）。
    /// 时间和方块数两个门槛都满足了才会落。
    /// </summary>
    public int Update(int dtMs)
    {
        if (dtMs <= 0 || _segments.Count == 0) return 0;

        var head = _segments[0];
        head.WaitMs = Math.Max(0, head.WaitMs - dtMs);
        return TryDrop();
    }

    /// <summary>
    /// 玩家放下了一块方块，推进一次方块计数。
    /// <paramref name="clearedLine"/> = 这块方块完成了一次消行：
    /// 即使这次消行的攻击没有抵消任何垃圾，所有待落垃圾也各推迟一块
    /// （消行的那一块不计入垃圾倒计时）。
    /// 返回这次该压下来的行数（只会是队首那一段，0 表示还没到时候）。
    /// </summary>
    public int OnPiecePlaced(bool clearedLine = false)
    {
        if (_segments.Count == 0) return 0;

        var head = _segments[0];
        head.Pieces = Math.Max(0, head.Pieces - 1);
        if (clearedLine) PostponeOneTurn();
        return TryDrop();
    }

    /// <summary>
    /// 消行防守：每段待落垃圾的方块数门槛都 +1，等于让垃圾多等一块。
    /// 放在"这块方块扣掉一次计数"之后执行，所以消行的那一块本身不推进垃圾。
    /// </summary>
    private void PostponeOneTurn()
    {
        foreach (var segment in _segments)
        {
            segment.Pieces++;
            segment.PiecesTotal++;
        }
    }

    /// <summary>两个门槛（时间 + 方块数）都过了才放行队首那一段。</summary>
    private int TryDrop()
    {
        if (_segments.Count == 0) return 0;

        var head = _segments[0];
        if (head.WaitMs > 0 || head.Pieces > 0) return 0;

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
