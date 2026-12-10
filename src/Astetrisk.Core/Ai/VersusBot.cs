using System;

namespace Astetrisk.Core.Ai;

/// <summary>
/// 对战 AI 的难度。影响两件事：**手速**（想多久、每次按键隔多久）和
/// **手滑概率**（偶尔不选最优落点，随便放一个能放下的位置）。
/// </summary>
public enum BotLevel
{
    Easy,
    Normal,
    Hard,
}

/// <summary>
/// 三档用的是**同一套评价函数**，差别只在手速和手滑概率。
/// 光靠手速拉差距的话，EASY 会慢到像根木桩、HARD 又会快到人类根本打不过，
/// 所以高难度不再一味提速，而是留一点点失误空间。
///
/// 决策方式：枚举"当前方块每种旋转态 x 每一列"的所有落点，拿场地副本试摆一次，
/// 用一套线性评价函数打分（落点高度、消掉自己几格、行/列接缝、空洞、井深），
/// 选分最高的落点。另外还会比较"先 Hold 换一手"能不能更好——能就换。
///
/// 所有操作都走 <see cref="GameEngine.Press"/>，和玩家受完全一样的规则约束
/// （踢墙、锁定延迟、垃圾行、顶出），不存在"AI 作弊"。
/// </summary>
public sealed class VersusBot
{
    // 评价函数权重。取自比较公认的线性特征组合（Yiyuan Lee 的那一套），
    // 比"高度 + 空洞 + 凹凸"三件套明显干净，能长期把高度压在很低的位置。
    private const double LandingHeightWeight = -4.500158825082766;
    private const double ErodedCellsWeight = 3.4181268101392694;
    private const double RowTransitionsWeight = -3.2178882868487753;
    private const double ColumnTransitionsWeight = -9.348695305445199;
    private const double HolesWeight = -7.899265427351652;
    private const double WellSumsWeight = -3.3855972247263626;

    /// <summary>Hold 换手要比当前这手好这么多分才值得换。</summary>
    private const double HoldThreshold = 6;

    private readonly GameEngine _engine;
    private readonly BotLevel _level;

    // ---- 当前计划 ----
    private int _plannedFor = -1;
    private bool _planned;
    private Rotation _targetRotation;
    private int _targetX;
    private ActivePiece? _lastSeen;
    private int _noProgress;

    /// <summary>下一次操作前的等待（毫秒）。</summary>
    private int _actionRemaining;

    private readonly Random _random;

    public VersusBot(GameEngine engine, BotLevel level, int seed = 0)
    {
        _engine = engine;
        _level = level;

        // 只有"手滑"用到随机；同一个 seed 跑出来的比赛一样，方便复现和测试。
        _random = new Random(seed == 0 ? 0x5EED : seed);
    }

    /// <summary>一共做过几次落点决策（测试用）。</summary>
    public int PlanCount { get; private set; }

    /// <summary>其中有多少次是"手滑"乱放的（测试/调参用）。</summary>
    public int Mistakes { get; private set; }

    /// <summary>上一次决策的目标（测试用）。</summary>
    public (Rotation Rotation, int X) LastPlan { get; private set; }

    /// <summary>开局到第一次按键等多久（会被重力上限压住，见下面的 Delay）。</summary>
    public int ThinkMs => _level switch
    {
        BotLevel.Easy => 570,
        BotLevel.Normal => 500,
        BotLevel.Hard => 350,
        _ => 500,
    };

    /// <summary>两次按键之间的间隔。</summary>
    public int ActionMs => _level switch
    {
        BotLevel.Easy => 120,
        BotLevel.Normal => 70,
        BotLevel.Hard => 40,
        _ => 70,
    };

    /// <summary>
    /// 手滑概率：这一手不用最优落点，随便挑一个能放下的位置。
    ///
    /// 单纯靠手速分难度的话，EASY 慢得像木桩、HARD 快到没法打；
    /// 加一点手滑，高难度才有破绽，低难度也不会傻站着。
    /// </summary>
    public double MistakeChance => _level switch
    {
        BotLevel.Easy => 0.10,
        BotLevel.Normal => 0.06,
        BotLevel.Hard => 0.02,
        _ => 0.08,
    };

    // 真实等待时间：再慢也不能慢过重力。否则方块在它还没想完／没走完的时候就掉下去锁住了，
    // 会出现"AI 把自己玩死"。重力越快，它就自动跟着快。
    private int ThinkDelay => Math.Max(40, Math.Min(ThinkMs, _engine.Config.GravityMsPerCell * 2));
    private int ActionDelay => Math.Max(14, Math.Min(ActionMs, _engine.Config.GravityMsPerCell / 2));

    public void Update(int deltaMs)
    {
        if (deltaMs <= 0) return;

        if (_engine.State != PlayState.Playing)
        {
            _planned = false;
            _plannedFor = -1;
            return;
        }

        var piece = _engine.CurrentPiece;
        if (piece is null) return;

        // 换新方块了（或者刚才按了 Hold）就重新算一次落点。
        if (!_planned || _plannedFor != _engine.PiecesPlaced)
        {
            Plan();
            _actionRemaining = ThinkDelay;
            return;
        }

        _actionRemaining -= deltaMs;
        if (_actionRemaining > 0) return;

        _actionRemaining = ActionDelay;
        Act();
    }

    // ================================================================ 决策

    private void Plan()
    {
        var piece = _engine.CurrentPiece!.Value;
        var board = _engine.Board;

        var best = Best(board, piece.Kind);

        // 手滑：偶尔不选最优解，随便丢一个下去（真人也会看走眼）。
        if (MistakeChance > 0 && _random.NextDouble() < MistakeChance &&
            RandomPlacement(board, piece.Kind) is { } sloppy)
        {
            _targetRotation = sloppy.Rotation;
            _targetX = sloppy.X;
            _planned = true;
            _plannedFor = _engine.PiecesPlaced;
            _lastSeen = null;
            _noProgress = 0;
            PlanCount++;
            Mistakes++;
            LastPlan = (sloppy.Rotation, sloppy.X);
            return;
        }

        // 比较一下"先 Hold"：如果手里的/下一块明显更好，就换掉。
        if (_engine.CanHold)
        {
            var holdKind = _engine.HoldPiece ?? (_engine.NextQueue.Count > 0 ? _engine.NextQueue[0] : (PieceKind?)null);
            if (holdKind is { } kind)
            {
                var alternative = Best(board, kind);
                if (alternative.Score > best.Score + HoldThreshold)
                {
                    _engine.Press(GameAction.Hold);
                    _planned = false;   // 下一帧重新规划换来的那个方块
                    return;
                }
            }
        }

        _targetRotation = best.Rotation;
        _targetX = best.X;
        _planned = true;
        _plannedFor = _engine.PiecesPlaced;
        _lastSeen = null;
        _noProgress = 0;
        PlanCount++;
        LastPlan = (best.Rotation, best.X);
    }

    /// <summary>
    /// 随手挑一个放得下的落点（"手滑"用）。
    /// 随机试几个组合，挑不到就返回 null，让调用方用最优解。
    /// </summary>
    private (Rotation Rotation, int X)? RandomPlacement(Board board, PieceKind kind)
    {
        for (var attempt = 0; attempt < 24; attempt++)
        {
            var rotation = (Rotation)_random.Next(4);
            var x = _random.Next(-2, Board.Width);

            if (FindLanding(board, Pieces.Shape(kind, rotation), x) is null) continue;
            return (rotation, x);
        }

        return null;
    }

    /// <summary>枚举所有（旋转态, 列）组合，返回打分最高的那个。</summary>
    private static (Rotation Rotation, int X, double Score) Best(Board board, PieceKind kind)
    {
        var bestScore = double.NegativeInfinity;
        var bestRotation = Rotation.Zero;
        var bestX = Pieces.SpawnX(kind);

        for (var r = 0; r < 4; r++)
        {
            var rotation = (Rotation)r;
            var shape = Pieces.Shape(kind, rotation);

            // O 只有一种形状；I / S / Z 的 180 度和 0 度等价。少算几遍省时间。
            if (kind == PieceKind.O && r > 0) continue;
            if (kind is PieceKind.I or PieceKind.S or PieceKind.Z && r == 2) continue;

            for (var x = -2; x < Board.Width; x++)
            {
                var landing = FindLanding(board, shape, x);
                if (landing is null) continue;

                var score = Evaluate(board, kind, shape, x, landing.Value);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestRotation = rotation;
                    bestX = x;
                }
            }
        }

        return (bestRotation, bestX, bestScore);
    }

    /// <summary>从顶部往下找到落点；放不下返回 null。</summary>
    private static int? FindLanding(Board board, (int X, int Y)[] shape, int x)
    {
        // 方块是从缓冲区的顶部落下来的：先从 y=0 试，再一路往下摸。
        var y = 0;
        if (!Fits(board, shape, x, y)) return null;

        while (Fits(board, shape, x, y + 1)) y++;
        return y;
    }

    private static bool Fits(Board board, (int X, int Y)[] shape, int x, int y)
    {
        foreach (var (cx, cy) in shape)
            if (board.IsBlocked(x + cx, y + cy))
                return false;

        return true;
    }

    private readonly record struct Features(
        double LandingHeight,
        int ErodedCells,
        int RowTransitions,
        int ColumnTransitions,
        int Holes,
        int WellSums)
    {
        public double Score =>
            LandingHeightWeight * LandingHeight
            + ErodedCellsWeight * ErodedCells
            + RowTransitionsWeight * RowTransitions
            + ColumnTransitionsWeight * ColumnTransitions
            + HolesWeight * Holes
            + WellSumsWeight * WellSums;
    }

    private static double Evaluate(Board board, PieceKind kind, (int X, int Y)[] shape, int x, int y)
    {
        var copy = board.Clone();

        var cells = new (int X, int Y)[shape.Length];
        var lowest = 0;
        for (var i = 0; i < shape.Length; i++)
        {
            cells[i] = (x + shape[i].X, y + shape[i].Y);
            if (cells[i].Y > lowest) lowest = cells[i].Y;
        }

        copy.Fill(cells, kind);

        var clearedRows = copy.FindFullRows();
        var eroded = 0;

        if (clearedRows.Count > 0)
        {
            foreach (var (_, cy) in cells)
                if (clearedRows.Contains(cy))
                    eroded++;

            copy.ClearRows(clearedRows);
        }

        // 落点高度：方块最低那一格离地板有多高。
        var landingHeight = Board.TotalRows - lowest;

        var (rowTransitions, columnTransitions, holes, wellSums) = Analyze(copy);

        var features = new Features(
            landingHeight,
            eroded * clearedRows.Count,
            rowTransitions,
            columnTransitions,
            holes,
            wellSums);

        return features.Score;
    }

    /// <summary>统计盘面的四个"接缝/空洞"特征。</summary>
    private static (int RowTransitions, int ColumnTransitions, int Holes, int WellSums) Analyze(Board board)
    {
        var rowTransitions = 0;
        var columnTransitions = 0;
        var holes = 0;
        var wellSums = 0;

        // 行接缝：每行从左到右，填充/空的切换次数（两侧边框当作填充）。
        for (var row = 0; row < Board.TotalRows; row++)
        {
            var previous = true;
            for (var x = 0; x < Board.Width; x++)
            {
                var filled = board.IsBlocked(x, row);
                if (filled != previous) rowTransitions++;
                previous = filled;
            }

            if (!previous) rowTransitions++;
        }

        // 列接缝 + 空洞 + 井深。
        for (var x = 0; x < Board.Width; x++)
        {
            var previous = false;
            var seenBlock = false;
            var wellDepth = 0;

            for (var row = 0; row < Board.TotalRows; row++)
            {
                var filled = board.IsBlocked(x, row);

                if (filled)
                {
                    if (!previous) columnTransitions++;
                    seenBlock = true;
                }
                else if (seenBlock)
                {
                    holes++;
                }

                // 井：两边都有方块托着的连续空洞，越深扣越多。
                if (!filled
                    && (x == 0 || board.IsBlocked(x - 1, row))
                    && (x == Board.Width - 1 || board.IsBlocked(x + 1, row)))
                {
                    wellDepth++;
                    wellSums += wellDepth;
                }
                else
                {
                    wellDepth = 0;
                }

                previous = filled;
            }

            if (previous) columnTransitions++;
        }

        return (rowTransitions, columnTransitions, holes, wellSums);
    }

    // ================================================================ 执行

    private void Act()
    {
        var piece = _engine.CurrentPiece;
        if (piece is null) return;

        var current = piece.Value;

        // 连续几次操作都没让方块动一下，就别磨了，直接砸下去。
        if (current == _lastSeen)
        {
            _noProgress++;
            if (_noProgress >= 4)
            {
                Tap(GameAction.HardDrop);
                Finish();
                return;
            }
        }
        else
        {
            _noProgress = 0;
        }

        _lastSeen = current;

        if (current.Rotation != _targetRotation)
        {
            // 转身算一个动作：朝近的方向一口气转到位（真人也是抖一下就转好了）。
            var steps = ((int)_targetRotation - (int)current.Rotation + 4) % 4;
            var action = steps <= 2 ? GameAction.RotateCW : GameAction.RotateCCW;
            var tries = steps <= 2 ? steps : 4 - steps;

            for (var i = 0; i < tries; i++)
            {
                var before = _engine.CurrentPiece?.Rotation ?? current.Rotation;
                Tap(action);

                // 踢墙也转不动的话，换个方向再来一次。
                if (_engine.CurrentPiece?.Rotation == before)
                {
                    Tap(action == GameAction.RotateCW ? GameAction.RotateCCW : GameAction.RotateCW);
                    break;
                }
            }

            if (_engine.CurrentPiece?.Rotation != _targetRotation)
            {
                // 实在转不过去就直接砸下去，别卡在半空。
                Tap(GameAction.HardDrop);
                Finish();
            }

            return;
        }

        if (current.X != _targetX)
        {
            Tap(current.X < _targetX ? GameAction.MoveRight : GameAction.MoveLeft);
            return;
        }

        Tap(GameAction.HardDrop);
        Finish();
    }

    /// <summary>
    /// 轻点一下：按下再松开。
    /// 只调用 <c>Press</c> 不松开的话，引擎会认为方向键一直按着，
    /// DAS 计时器每次都被重置，方块就一格都走不动了（AI 会原地卡死）。
    /// </summary>
    private void Tap(GameAction action)
    {
        _engine.Press(action);
        _engine.Release(action);
    }

    private void Finish()
    {
        _planned = false;
        _plannedFor = _engine.PiecesPlaced;
    }
}
