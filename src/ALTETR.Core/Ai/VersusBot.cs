using System;

namespace Altetr.Core.Ai;

/// <summary>对战 AI 的难度。</summary>
public enum BotLevel
{
    Easy,
    Normal,
    Hard,
}

/// <summary>
/// 对战 AI。做法是"枚举 + 打分"，而不是搜树：
///
/// 1. 当前方块每种旋转态 x 每个可能落点，都拿场地副本试摆一次；
/// 2. 摆完消行、清行，用启发式给盘面打分（总高度、空洞、凹凸、消行数）；
/// 3. 选分最高的落点，然后把"转到哪个方向、走到哪一列、硬降"拆成按键，
///    按难度设定的节奏一个一个按出去。
///
/// 所有操作都走 <see cref="GameEngine.Press"/>，所以受和玩家完全一样的规则约束
/// （踢墙、锁定延迟、垃圾行、顶出），不存在"AI 作弊"。
/// </summary>
public sealed class VersusBot
{
    private readonly GameEngine _engine;
    private readonly BotLevel _level;
    private readonly Random _random;

    /// <summary>启发式权重（Dellacherie 那一套的常用取值）。</summary>
    private const double AggregateHeightWeight = -0.510066;
    private const double LinesWeight = 0.760666;
    private const double HolesWeight = -0.35663;
    private const double BumpinessWeight = -0.184483;
    private const double MaxHeightWeight = -0.35;

    // ---- 当前计划 ----
    private int _plannedFor = -1;
    private bool _planned;
    private Rotation _targetRotation;
    private int _targetX;
    private int _turnAttempts;

    /// <summary>下一次操作前的等待（毫秒）。</summary>
    private int _actionRemaining;

    public VersusBot(GameEngine engine, BotLevel level, int seed)
    {
        _engine = engine;
        _level = level;
        _random = new Random(seed);
    }

    /// <summary>一共做过几次落点决策（测试用）。</summary>
    public int PlanCount { get; private set; }

    /// <summary>上一次决策的目标（测试用）。</summary>
    public (Rotation Rotation, int X) LastPlan { get; private set; }

    /// <summary>思考时长：开局到第一次按键等多久。</summary>
    public int ThinkMs => _level switch
    {
        BotLevel.Easy => 420,
        BotLevel.Normal => 200,
        BotLevel.Hard => 80,
        _ => 200,
    };

    /// <summary>两次按键之间的间隔。</summary>
    public int ActionMs => _level switch
    {
        BotLevel.Easy => 130,
        BotLevel.Normal => 70,
        BotLevel.Hard => 28,
        _ => 70,
    };

    /// <summary>走错落点的概率。</summary>
    public double MistakeChance => _level switch
    {
        BotLevel.Easy => 0.35,
        BotLevel.Normal => 0.12,
        BotLevel.Hard => 0.02,
        _ => 0.12,
    };

    public void Update(int deltaMs)
    {
        if (deltaMs <= 0) return;

        if (_engine.State != PlayState.Playing)
        {
            _planned = false;
            _plannedFor = -1;
            return;
        }

        if (_engine.CurrentPiece is null) return;

        // 换新方块了就重新算一次落点。
        if (!_planned || _plannedFor != _engine.PiecesPlaced)
        {
            Plan();
            _actionRemaining = ThinkMs;
            return;
        }

        _actionRemaining -= deltaMs;
        if (_actionRemaining > 0) return;

        _actionRemaining = ActionMs;
        Act();
    }

    // ================================================================ 决策

    private void Plan()
    {
        var piece = _engine.CurrentPiece!.Value;
        var (rotation, x) = Search(_engine.Board, piece.Kind);

        // 难度越高越不犯错；犯错就是把目标列挪一点，落得歪歪扭扭。
        if (_random.NextDouble() < MistakeChance)
            x = Math.Clamp(x + _random.Next(-2, 3), 0, Board.Width - 1);

        _targetRotation = rotation;
        _targetX = x;
        _planned = true;
        _plannedFor = _engine.PiecesPlaced;
        _turnAttempts = 0;
        PlanCount++;
        LastPlan = (rotation, x);
    }

    /// <summary>枚举所有（旋转态, 列）组合，返回打分最高的那个。</summary>
    private (Rotation Rotation, int X) Search(Board board, PieceKind kind)
    {
        var bestScore = double.NegativeInfinity;
        var bestRotation = Rotation.Zero;
        var bestX = Pieces.SpawnX(kind);

        for (var r = 0; r < 4; r++)
        {
            var rotation = (Rotation)r;
            var shape = Pieces.Shape(kind, rotation);

            // O 只有一种形状，别重复算四遍。
            if (kind == PieceKind.O && r > 0) continue;
            // I / S / Z 的 180 度旋转和 0 度等价，跳过省时间。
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

        return (bestRotation, bestX);
    }

    /// <summary>从顶部往下找到落点；放不下返回 null。</summary>
    private static int? FindLanding(Board board, (int X, int Y)[] shape, int x)
    {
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

    private static double Evaluate(Board board, PieceKind kind, (int X, int Y)[] shape, int x, int y)
    {
        var copy = board.Clone();

        var cells = new (int X, int Y)[shape.Length];
        for (var i = 0; i < shape.Length; i++) cells[i] = (x + shape[i].X, y + shape[i].Y);
        copy.Fill(cells, kind);

        var rows = copy.FindFullRows();
        var lines = rows.Count;
        if (lines > 0) copy.ClearRows(rows);

        var (aggregate, holes, bumpiness, maxHeight) = Analyze(copy);

        return AggregateHeightWeight * aggregate
               + LinesWeight * lines
               + HolesWeight * holes
               + BumpinessWeight * bumpiness
               + MaxHeightWeight * Math.Max(0, maxHeight - Board.VisibleRows + 4);
    }

    /// <summary>统计盘面：总高度、空洞数、相邻列高度差、最高柱。</summary>
    private static (int Aggregate, int Holes, int Bumpiness, int MaxHeight) Analyze(Board board)
    {
        var heights = new int[Board.Width];
        var holes = 0;
        var maxHeight = 0;

        for (var x = 0; x < Board.Width; x++)
        {
            var top = Board.TotalRows;
            for (var row = 0; row < Board.TotalRows; row++)
            {
                if (board.IsBlocked(x, row))
                {
                    top = row;
                    break;
                }
            }

            heights[x] = Board.TotalRows - top;
            if (heights[x] > maxHeight) maxHeight = heights[x];

            for (var row = top + 1; row < Board.TotalRows; row++)
                if (!board.IsBlocked(x, row))
                    holes++;
        }

        var aggregate = 0;
        foreach (var h in heights) aggregate += h;

        var bumpiness = 0;
        for (var x = 0; x < Board.Width - 1; x++)
            bumpiness += Math.Abs(heights[x] - heights[x + 1]);

        return (aggregate, holes, bumpiness, maxHeight);
    }

    // ================================================================ 执行

    private void Act()
    {
        var piece = _engine.CurrentPiece;
        if (piece is null) return;

        var current = piece.Value;

        if (current.Rotation != _targetRotation)
        {
            // 先顺时针；转不动就换逆时针；都转不动就硬降收工，别卡死。
            var before = current.Rotation;
            _engine.Press(GameAction.RotateCW);
            if (_engine.CurrentPiece?.Rotation == before)
            {
                _engine.Press(GameAction.RotateCCW);
                if (_engine.CurrentPiece?.Rotation == before)
                {
                    _engine.Press(GameAction.HardDrop);
                    Finish();
                    return;
                }
            }

            _turnAttempts++;
            if (_turnAttempts > 8)
            {
                _engine.Press(GameAction.HardDrop);
                Finish();
            }

            return;
        }

        if (current.X < _targetX)
        {
            _engine.Press(GameAction.MoveRight);
            return;
        }

        if (current.X > _targetX)
        {
            _engine.Press(GameAction.MoveLeft);
            return;
        }

        _engine.Press(GameAction.HardDrop);
        Finish();
    }

    private void Finish()
    {
        _planned = false;
        _plannedFor = _engine.PiecesPlaced;
    }
}
