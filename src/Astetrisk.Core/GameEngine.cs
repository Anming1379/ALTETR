namespace Astetrisk.Core;

/// <summary>当前方块：种类 + 旋转态 + 包围盒左上角在场地中的位置（行号向下增长）。</summary>
public readonly record struct ActivePiece(PieceKind Kind, Rotation Rotation, int X, int Y)
{
    public ActivePiece Moved(int dx, int dy) => this with { X = X + dx, Y = Y + dy };
}

/// <summary>
/// 游戏引擎：纯逻辑、无 UI 依赖、完全确定。
/// 时间以毫秒整数推进（<see cref="Update"/>），输入以 <see cref="Press"/>/<see cref="Release"/> 立即生效，
/// 因此同一组 (种子, 输入序列, dt 序列) 必然得到同一结果，方便回放与测试。
/// </summary>
/// <summary>
/// 引擎的完整可恢复状态。Zen 撤销/重做用：场地 400 字节 + 队列 + 计分与计时。
/// </summary>
public sealed record GameSnapshot(
    byte[] Cells,
    int BagDrawn,
    PieceKind? Hold,
    bool HoldUsed,
    ActivePiece? Piece,
    int PieceId,
    PieceKind[] Next,
    int Score,
    int Lines,
    int Combo,
    int B2b,
    int PiecesPlaced,
    int ElapsedMs,
    int ClutchCount,
    LockResult? LastLock,
    PlayState State,
    int ReadyRemaining,
    int FallAcc,
    int LockResets,
    bool LastActionWasRotation,
    Kick LastKick,
    bool LeftHeld,
    bool RightHeld,
    bool SoftHeld);

public sealed class GameEngine
{
    private const int UndoLimit = 200;

    private readonly GameConfig _config;

    // 这几个是 Zen 侧栏要能"运行中直接改、立刻生效"的参数，
    // 所以从 config 复制一份到可写字段，读它们的地方都走字段。
    private int _gravityMs;
    private int _dasMs;
    private int _arrMs;
    private int _tapGuardMs;
    private int _lockDelayMs;
    private bool _autoLock;
    private int _sdf;
    private int _maxLockResets;
    private readonly Board _board = new();
    private readonly SevenBag _bag;
    private readonly List<PieceKind> _next = new();
    private readonly List<GameEvent> _events = new();
    private readonly HashSet<GameAction> _pendingPresses = new();
    private readonly List<GameSnapshot> _undoStack = new();
    private readonly List<GameSnapshot> _redoStack = new();

    // ---- 对战：垃圾行 ----
    private readonly GarbageQueue _garbage;

    /// <summary>
    /// 垃圾是一行一行滚进来的，这是每行之间的间隔（毫秒）。
    /// TETR.IO 用的是 garbageare = 5 帧，60fps 下约 83ms。
    /// </summary>
    public const int GarbageRollMs = 83;

    private int _rollRemaining;
    private int _rollTimer;
    private readonly Random _garbageRandom;

    /// <summary>B2B Charging 攒下来的 Surge 行数，链一断就一次性砸出去。</summary>
    private int _surge;

    /// <summary>
    /// 这一次锁定是否消了行。对战模式的 Clutch Clear 只在"消了行"之后才把
    /// 下一个方块顶到堆叠上方，否则生成位被占就是真的顶出。
    /// </summary>
    private bool _clutchEligible;

    // ---- 出块与持有 ----
    private PieceKind? _hold;
    private bool _holdUsed;
    private ActivePiece? _piece;
    private int _pieceId;

    // ---- 状态 ----
    private PlayState _state = PlayState.Ready;
    private int _readyRemaining;

    // ---- 统计 ----
    private int _score;
    private int _lines;
    private int _combo = -1;
    private int _b2b;
    private int _piecesPlaced;
    private int _elapsedMs;
    private int _clutchCount;
    private int _dropScore;   // 当前这一块靠下落赚到的分，撤销时要扣回去
    private LockResult? _lastLock;

    // ---- 输入 ----
    private bool _leftHeld;
    private bool _rightHeld;
    private bool _softHeld;
    private int _dir;
    private int _dasElapsed;
    private bool _arrRunning;
    private int _arrElapsed;

    // ---- 下落与锁定 ----
    private int _fallAcc;
    private int _lockElapsed;
    private bool _lockRunning;
    private int _lockResets;

    // ---- Spin 判定 ----
    private bool _lastActionWasRotation;
    private Kick _lastKick;

    public GameEngine(GameConfig config, int seed)
    {
        _config = config;
        _gravityMs = config.GravityMsPerCell;
        _dasMs = config.DasMs;
        _arrMs = config.ArrMs;
        _tapGuardMs = config.TapGuardMs;
        _lockDelayMs = config.LockDelayMs;
        _autoLock = config.AutoLock;
        _sdf = config.Sdf;
        _maxLockResets = config.MaxLockResets;
        Seed = seed;
        _bag = new SevenBag(seed);
        _garbage = new GarbageQueue(config.GarbageDelayPieces);
        _garbageRandom = new Random(seed * 31 + 7);
        Reset();
    }

    public GameConfig Config => _config;

    /// <summary>
    /// Zen 侧栏用：运行中直接改重力 / 手感 / 锁定延迟，立刻生效（不用重开局）。
    /// 传 null 的项保持不变。
    /// </summary>
    public void ApplyLiveTuning(
        int? gravityMsPerCell = null,
        int? dasMs = null,
        int? arrMs = null,
        int? tapGuardMs = null,
        int? lockDelayMs = null,
        int? sdf = null,
        int? maxLockResets = null,
        bool? autoLock = null)
    {
        if (autoLock is { } auto)
        {
            _autoLock = auto;
            if (!_autoLock) ResetLockTimer();
        }

        if (gravityMsPerCell is { } gravity) _gravityMs = Math.Max(0, gravity);
        if (dasMs is { } das) _dasMs = Math.Max(0, das);
        if (arrMs is { } arr) _arrMs = Math.Max(0, arr);
        if (tapGuardMs is { } guard) _tapGuardMs = Math.Max(0, guard);
        if (lockDelayMs is { } lockMs) _lockDelayMs = Math.Max(0, lockMs);
        if (sdf is { } soft) _sdf = Math.Max(0, soft);
        if (maxLockResets is { } resets) _maxLockResets = Math.Max(0, resets);
    }

    public Board Board => _board;

    public int Seed { get; }

    public PlayState State => _state;

    /// <summary>开局倒计时还剩多少毫秒（非 Ready 状态为 0）。</summary>
    public int ReadyRemainingMs => _state == PlayState.Ready ? Math.Max(0, _readyRemaining) : 0;

    public ActivePiece? CurrentPiece => _piece;

    public PieceKind? HoldPiece => _hold;

    /// <summary>这一块还能不能用 Hold（每块一次，且配置里允许）。</summary>
    public bool CanHold => _config.AllowHold && !_holdUsed && _state == PlayState.Playing;

    public int Score => _score;

    public int Lines => _lines;

    /// <summary>40L 模式下是剩余行数，Zen 下为 0。</summary>
    public int LinesRemaining => _config.Mode == GameMode.FortyLines
        ? Math.Max(0, _config.RequiredLines - _lines)
        : 0;

    public int Combo => _combo;

    /// <summary>B2B 计数，界面显示用 <see cref="B2bDisplay"/>。</summary>
    public int B2b => _b2b;

    /// <summary>第一次困难消行不计入，所以显示值等于计数减一。</summary>
    public int B2bDisplay => Math.Max(0, _b2b - 1);

    public int PiecesPlaced => _piecesPlaced;

    public int ElapsedMs => _elapsedMs;

    public double Seconds => _elapsedMs / 1000.0;

    /// <summary>每秒方块数（PPS）。</summary>
    public double Pps => _elapsedMs > 0 ? _piecesPlaced / (_elapsedMs / 1000.0) : 0;

    public int ClutchCount => _clutchCount;

    /// <summary>
    /// 待落垃圾行数（界面用它画警告条）。
    /// 正在一行一行滚进来、但还没压到场地上的那部分也算在内 ——
    /// 它们同样能被抵消，所以必须一起显示。
    /// </summary>
    public int PendingGarbage => _garbage.Pending + _rollRemaining;

    /// <summary>垃圾多到危险了。</summary>
    public bool GarbageIsDanger => PendingGarbage >= GarbageQueue.DangerThreshold;

    /// <summary>B2B Charging 攒着的 Surge 行数。</summary>
    public int SurgeLines => _surge;

    /// <summary>待落垃圾的分段（界面画警告条用）。正在滚入的那批排在最前面。</summary>
    public int[] PendingGarbageSegments
    {
        get
        {
            var queued = _garbage.Segments;
            if (_rollRemaining <= 0) return queued;

            var result = new int[queued.Length + 1];
            result[0] = _rollRemaining;
            queued.CopyTo(result, 1);
            return result;
        }
    }

    /// <summary>待落垃圾的倒计时进度：1 = 刚收到，0 = 马上落下（正在滚入时直接算 0）。</summary>
    public double GarbageTimerFraction => _rollRemaining > 0 ? 0 : _garbage.TimerFraction;

    /// <summary>队首那批垃圾还要再放几块才会压下来。</summary>
    public int GarbagePiecesRemaining => _garbage.PiecesRemaining;

    /// <summary>还在 Windup 里（大攻击一段一段落）。</summary>
    public bool GarbageIsWindup => _garbage.IsWindup;

    /// <summary>前 14 个方块期间属于 Opener Phase，抵消翻倍。</summary>
    public bool InOpenerPhase => _piecesPlaced < Attack.OpenerPieces;

    public LockResult? LastLock => _lastLock;

    /// <summary>最后一次锁定时光块占的格子（界面用它定位 Spin 粒子）。</summary>
    public (int X, int Y)[] LastLockCells { get; private set; } = System.Array.Empty<(int X, int Y)>();

    /// <summary>
    /// 落地后锁定计时的进度（0 = 刚开始计时，1 = 该锁了）。没在计时就返回 0。
    /// 界面拿它做"越接近自动锁定，方块越暗"的提示；
    /// 玩家移动/旋转刷新锁定时间时，这个值会自动掉回 0。
    /// </summary>
    public double LockProgress
    {
        get
        {
            if (!_lockRunning || _lockDelayMs <= 0 || _piece is null) return 0;
            return Math.Clamp((double)_lockElapsed / _lockDelayMs, 0, 1);
        }
    }

    /// <summary>是否正在落地锁定计时（方块贴着地面但还没固定）。</summary>
    public bool IsLockPending => _lockRunning && _piece is not null;

    /// <summary>自动固定是否开启（Zen 可以关掉，只有硬降才固定）。</summary>
    public bool AutoLockEnabled => _autoLock;

    private void ResetLockTimer()
    {
        _lockRunning = false;
        _lockElapsed = 0;
    }

    /// <summary>
    /// 最近一次**成功旋转**当下的 Spin 判定（None 表示只是普通旋转）。
    /// 注意这和固定时的判定可能不同：半空中转进槽里、靠之后的软降落下去的，
    /// 旋转那一刻还不算 Spin，要到固定时才算。
    /// </summary>
    public SpinKind RotationSpin { get; private set; }

    /// <summary>成功旋转的累计次数（界面用来判断这一下到底转没转成）。</summary>
    public int RotationCount { get; private set; }

    /// <summary>预览队列（不含当前方块）。</summary>
    public bool CanUndo => _config.Mode == GameMode.Zen && _undoStack.Count > 0;

    public bool CanRedo => _config.Mode == GameMode.Zen && _redoStack.Count > 0;

    /// <summary>回到上一块落下之前。仅在 Zen 模式可用。</summary>
    public bool Undo()
    {
        if (!CanUndo) return false;
        _redoStack.Add(Capture());
        var snapshot = Pop(_undoStack);

        // 撤销要把方块挪回生成位（否则玩家不动它会在锁定延迟结束后又锁一次），
        // 但重做必须逐字节还原，不然"撤销 → 移动 → 重做"之后位置就错乱了。
        Apply(snapshot, respawnPiece: true);
        return true;
    }

    /// <summary>撤销的反向操作。</summary>
    public bool Redo()
    {
        if (!CanRedo) return false;
        _undoStack.Add(Capture());
        if (_undoStack.Count > UndoLimit) _undoStack.RemoveAt(0);
        var snapshot = Pop(_redoStack);
        Apply(snapshot, respawnPiece: false);
        return true;
    }

    private static GameSnapshot Pop(List<GameSnapshot> stack)
    {
        var snapshot = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return snapshot;
    }

    private GameSnapshot Capture() => new(
        _board.Snapshot(),
        _bag.Drawn,
        _hold,
        _holdUsed,
        _piece,
        _pieceId,
        _next.ToArray(),
        _score - _dropScore,
        _lines,
        _combo,
        _b2b,
        _piecesPlaced,
        _elapsedMs,
        _clutchCount,
        _lastLock,
        _state,
        _readyRemaining,
        _fallAcc,
        _lockResets,
        _lastActionWasRotation,
        _lastKick,
        _leftHeld,
        _rightHeld,
        _softHeld);

    private void Apply(GameSnapshot s, bool respawnPiece)
    {
        _board.Restore(s.Cells);
        _bag.RestoreTo(s.BagDrawn);

        _hold = s.Hold;
        _holdUsed = s.HoldUsed;

        if (s.Piece is { } restored)
        {
            if (!respawnPiece)
            {
                _piece = restored;
            }
            else
            {
                // 撤销后方块回到生成位重新开始，而不是停在刚才锁定的位置，
                // 否则玩家不动它就会在锁定延迟结束后再次锁上。
                var spawnX = Pieces.SpawnX(restored.Kind);
                var spawnY = Pieces.SpawnY(restored.Kind);
                _piece = Collides(restored.Kind, Rotation.Zero, spawnX, spawnY)
                    ? restored with { Rotation = Rotation.Zero }
                    : new ActivePiece(restored.Kind, Rotation.Zero, spawnX, spawnY);
            }
        }
        else
        {
            _piece = null;
        }

        _pieceId = s.PieceId;

        _next.Clear();
        _next.AddRange(s.Next);

        _score = s.Score;
        _dropScore = 0;
        _lines = s.Lines;
        _combo = s.Combo;
        _b2b = s.B2b;
        _piecesPlaced = s.PiecesPlaced;
        _elapsedMs = s.ElapsedMs;
        _clutchCount = s.ClutchCount;
        _lastLock = s.LastLock;

        _state = s.State;
        _readyRemaining = s.ReadyRemaining;

        _fallAcc = s.FallAcc;
        _lockResets = s.LockResets;
        // 回到落块前的那一刻，但锁定计时必须重新开始，否则会立刻二次锁定。
        _lockElapsed = 0;
        _lockRunning = false;
        _lastActionWasRotation = false;
        _lastKick = default;

        _leftHeld = s.LeftHeld;
        _rightHeld = s.RightHeld;
        _softHeld = s.SoftHeld;
        _dir = 0;
        _dasElapsed = 0;
        _arrRunning = false;
        _arrElapsed = 0;
    }

    public IReadOnlyList<PieceKind> NextQueue
    {
        get
        {
            EnsureQueue();
            return _next.Take(_config.NextPreview).ToArray();
        }
    }

    /// <summary>当前方块占据的绝对格子。</summary>
    public (int X, int Y)[] CurrentCells
    {
        get
        {
            if (_piece is null) return Array.Empty<(int, int)>();
            var p = _piece.Value;
            var shape = Pieces.Shape(p.Kind, p.Rotation);
            var cells = new (int X, int Y)[shape.Length];
            for (var i = 0; i < shape.Length; i++) cells[i] = (p.X + shape[i].X, p.Y + shape[i].Y);
            return cells;
        }
    }

    /// <summary>幽灵块（硬降落点）的绝对格子。</summary>
    public (int X, int Y)[] GhostCells
    {
        get
        {
            if (_piece is null) return Array.Empty<(int, int)>();
            var p = _piece.Value;
            var drop = 0;
            while (!Collides(p.Kind, p.Rotation, p.X, p.Y + drop + 1)) drop++;

            var shape = Pieces.Shape(p.Kind, p.Rotation);
            var cells = new (int X, int Y)[shape.Length];
            for (var i = 0; i < shape.Length; i++) cells[i] = (p.X + shape[i].X, p.Y + shape[i].Y + drop);
            return cells;
        }
    }

    // ================================================================ 生命周期

    public void Reset()
    {
        _board.Clear();
        _next.Clear();
        EnsureQueue();

        _hold = null;
        _holdUsed = false;
        _piece = null;
        _pieceId++;

        _state = PlayState.Ready;
        _readyRemaining = _config.ReadyMs;
        _events.Clear();
        _rollRemaining = 0;
        _rollTimer = 0;

        _score = 0;
        _lines = 0;
        _combo = -1;
        _b2b = 0;
        _piecesPlaced = 0;
        _elapsedMs = 0;
        _clutchCount = 0;
        _lastLock = null;

        _leftHeld = _rightHeld = _softHeld = false;
        _dir = 0;
        _dasElapsed = 0;
        _arrRunning = false;
        _arrElapsed = 0;
        _fallAcc = 0;
        _lockResets = 0;
        _lastActionWasRotation = false;
        _lastKick = default;

        _undoStack.Clear();
        _redoStack.Clear();
        _pendingPresses.Clear();
        _garbage.Clear();
        _surge = 0;
        _clutchEligible = false;

        SpawnNext();
        Emit(GameEventKind.Ready);
    }

    public void Update(int deltaMs)
    {
        if (deltaMs <= 0) return;

        if (_state == PlayState.Ready)
        {
            _readyRemaining -= deltaMs;
            if (_readyRemaining > 0) return;

            // 倒计时里多出来的时间还给正式计时，避免开局损失几毫秒。
            var carry = -_readyRemaining;
            _state = PlayState.Playing;
            Emit(GameEventKind.Started);

            // 倒计时里一直按住的方向键，在开局这一帧补上。
            if (_pendingPresses.Count > 0)
            {
                foreach (var pending in _pendingPresses.ToArray()) Press(pending);
                _pendingPresses.Clear();
            }
            Update(carry);
            return;
        }

        if (_state != PlayState.Playing) return;

        _elapsedMs += deltaMs;

        UpdateHorizontal(deltaMs);
        UpdateFall(deltaMs);
        UpdateLock(deltaMs);

        // 垃圾放在最后压：同一毫秒里"正好要落地"和"正好消行"撞上时，
        // 先让这一手的消行去抵消，别让垃圾抢在前头落地。
        if (_state != PlayState.Playing) return;

        // 到点（时间 + 方块数都满足）就开滚；滚入过程本身也是逐行来的。
        if (_config.Mode == GameMode.Versus)
        {
            var arrived = _garbage.Update(deltaMs);
            if (arrived > 0) StartGarbageRoll(arrived);
        }

        UpdateGarbageRoll(deltaMs);
    }

    /// <summary>
    /// 垃圾不是一次整块砸下来的：TETR.IO 默认会让它**一行一行滚进来**
    /// （房间设置里那个"All garbage lines enter at once"是加速选项）。
    /// </summary>
    private void UpdateGarbageRoll(int deltaMs)
    {
        if (_config.Mode != GameMode.Versus || _rollRemaining <= 0) return;

        _rollTimer -= deltaMs;
        while (_rollTimer <= 0 && _rollRemaining > 0 && _state == PlayState.Playing)
        {
            _rollRemaining--;
            _rollTimer += GarbageRollMs;
            ApplyGarbage(1, emitEvent: false);

            // 每一行单独报一次：垃圾是一行一行压上来的，音效也跟着一行一下。
            Emit(GameEventKind.GarbageLine, value: 1);
        }
    }

    /// <summary>开始把一批垃圾一行一行压下来；整批只在开头报一次事件（音效/红框）。</summary>
    private void StartGarbageRoll(int lines)
    {
        if (lines <= 0) return;

        Emit(GameEventKind.Garbage, value: lines);
        _rollRemaining = lines;
        // 第一行也等一个间隔：TETR.IO 是 garbageare = 5 帧，压下来之前还来得及抵消。
        _rollTimer = GarbageRollMs;
    }

    /// <summary>对手送来垃圾行。先入队，延迟到了才真的压下来。</summary>
    public void ReceiveGarbage(int lines) => _garbage.Send(lines);

    // ================================================================ Zen 手绘
    // 只能在 Zen 里用：左键铺单格垃圾、右键擦掉，顺便当个摆盘/练习工具。

    /// <summary>Zen 手绘用的"画笔格"：判定能不能在这一格落笔。</summary>
    private bool CanPaint(int x, int row)
    {
        if (_config.Mode != GameMode.Zen || _state != PlayState.Playing) return false;
        if (!_board.IsInside(x, row)) return false;
        if (row < Board.VisibleTopRow) return false;   // 缓冲区不给画，看不见

        // 当前方块占着的格子跳过：不然会和活动方块重叠，转起来会莫名其妙卡住。
        if (_piece is { } piece)
        {
            var shape = Pieces.Shape(piece.Kind, piece.Rotation);
            foreach (var (sx, sy) in shape)
                if (piece.X + sx == x && piece.Y + sy == row) return false;
        }

        return true;
    }

    /// <summary>开始一笔手绘：整笔只记一个撤销点，Ctrl+Z 一次撤掉一笔。</summary>
    public void ZenBeginEdit() => RecordUndo();

    /// <summary>在某格铺一块单格垃圾。返回是否真的改了。</summary>
    public bool ZenPaint(int x, int row)
    {
        if (!CanPaint(x, row)) return false;
        if (_board[x, row] is not null) return false;

        _board[x, row] = PieceKind.I;
        _board.MarkGarbage(x, row);
        return true;
    }

    /// <summary>擦掉某一格。返回是否真的改了。</summary>
    public bool ZenErase(int x, int row)
    {
        if (!CanPaint(x, row)) return false;
        if (_board[x, row] is null) return false;

        _board.Erase(x, row);
        return true;
    }

    /// <summary>
    /// 一笔画完收尾：满行整行消掉（和 TETR.IO 的 Zen 一样，画满就消）。
    /// 返回消掉的行数，界面拿它放消行特效。
    /// </summary>
    public int ZenFinishEdit()
    {
        LastZenClearedRows = Array.Empty<int>();
        if (_config.Mode != GameMode.Zen || _state != PlayState.Playing) return 0;

        var rows = _board.FindFullRows();
        if (rows.Count == 0) return 0;

        _board.ClearRows(rows);
        LastZenClearedRows = rows.ToArray();
        return rows.Count;
    }

    /// <summary>上一次手绘收尾消掉的行（界面放特效用）。</summary>
    public int[] LastZenClearedRows { get; private set; } = Array.Empty<int>();

    /// <summary>取走并清空待处理事件。</summary>
    public GameEvent[] DrainEvents()
    {
        if (_events.Count == 0) return Array.Empty<GameEvent>();
        var result = _events.ToArray();
        _events.Clear();
        return result;
    }

    // ================================================================ 输入

    public void Press(GameAction action)
    {
        // 倒计时期间按住的移动键先记下来，开局那一帧再生效，
        // 这样"看到 GO 之前就按住方向键"不会白按。
        if (_state == PlayState.Ready)
        {
            if (action is GameAction.MoveLeft or GameAction.MoveRight or GameAction.SoftDrop)
                _pendingPresses.Add(action);
            return;
        }

        if (_state != PlayState.Playing || _piece is null) return;

        switch (action)
        {
            case GameAction.MoveLeft:
                _leftHeld = true;
                StartHorizontal(-1);
                break;
            case GameAction.MoveRight:
                _rightHeld = true;
                StartHorizontal(1);
                break;
            case GameAction.SoftDrop:
                _softHeld = true;
                if (StepDown(scored: true)) _fallAcc = 0;
                break;
            case GameAction.HardDrop:
                HardDrop();
                break;
            case GameAction.RotateCW:
                RotateTo(_piece.Value.Rotation.CW());
                break;
            case GameAction.RotateCCW:
                RotateTo(_piece.Value.Rotation.CCW());
                break;
            case GameAction.Rotate180:
                RotateTo(_piece.Value.Rotation.Flip180());
                break;
            case GameAction.Hold:
                SwapHold();
                break;
        }
    }

    public void Release(GameAction action)
    {
        _pendingPresses.Remove(action);

        switch (action)
        {
            case GameAction.MoveLeft:
                _leftHeld = false;
                if (_dir < 0) OnHorizontalReleased();
                break;
            case GameAction.MoveRight:
                _rightHeld = false;
                if (_dir > 0) OnHorizontalReleased();
                break;
            case GameAction.SoftDrop:
                _softHeld = false;
                break;
        }
    }

    private void StartHorizontal(int direction)
    {
        _dir = direction;
        _dasElapsed = 0;
        _arrRunning = false;
        _arrElapsed = 0;
        MoveOnce(direction);
    }

    private void OnHorizontalReleased()
    {
        if (_leftHeld && !_rightHeld)
        {
            _dir = -1;
            _dasElapsed = 0;
            _arrRunning = false;
            _arrElapsed = 0;
            MoveOnce(-1);
            return;
        }

        if (_rightHeld && !_leftHeld)
        {
            _dir = 1;
            _dasElapsed = 0;
            _arrRunning = false;
            _arrElapsed = 0;
            MoveOnce(1);
            return;
        }

        _dir = 0;
        _arrRunning = false;
    }

    private void UpdateHorizontal(int dt)
    {
        if (_dir == 0 || _piece is null) return;

        if (!_arrRunning)
        {
            _dasElapsed += dt;

            // 轻点保护：DAS 再短，第一次连发也不能早于 _tapGuardMs（0 = 关闭）。
            // 用 arrMs 反推"开始连发"的时点，保证首次连发正好落在下限上，
            // 这样默认的 DAS 100 + ARR 30 一点都不会变慢。
            var armAt = _tapGuardMs <= 0
                ? _dasMs
                : Math.Max(_dasMs, _tapGuardMs - Math.Max(0, _arrMs));
            if (_dasElapsed < armAt) return;

            _arrRunning = true;
            _arrElapsed = 0;
            if (_arrMs <= 0)
            {
                while (MoveOnce(_dir))
                {
                    // ARR = 0：一次推到墙边（或锁定）。
                }
            }

            return;
        }

        if (_arrMs <= 0) return;

        _arrElapsed += dt;
        while (_arrElapsed >= _arrMs)
        {
            _arrElapsed -= _arrMs;
            if (!MoveOnce(_dir)) break;
        }
    }

    private void UpdateFall(int dt)
    {
        if (_piece is null) return;

        var gravity = _gravityMs;
        var gravityDisabled = gravity > 1000;
        if (gravityDisabled && !_softHeld) return;

        // 软降用 SDF 换算出的高速，正常下落用重力本身（0 = sonic）。
        var speed = _softHeld ? SoftDropMs() : gravity;
        if (speed <= 0)
        {
            // sonic drop：直接落到底。SDF = ∞ 时按格计软降分。
            while (StepDown(scored: _softHeld))
            {
            }

            return;
        }

        _fallAcc += dt;
        while (_fallAcc >= speed)
        {
            _fallAcc -= speed;
            if (!StepDown(scored: _softHeld)) break;
        }
    }

    /// <summary>
    /// 软降每格耗时：重力 ÷ SDF。
    /// SDF ≤ 0 表示 ∞（瞬间落底）；重力本身是 sonic 时也返回 0。
    /// </summary>
    private int SoftDropMs()
    {
        var gravity = _gravityMs;
        if (_sdf <= 0) return 0;
        if (gravity > 1000) return 50;
        if (gravity <= 0) return 0;
        return Math.Max(1, gravity / _sdf);
    }

    private void UpdateLock(int dt)
    {
        if (_piece is null) return;

        // 关掉自动固定：贴地/软降都不锁，必须硬降才固定。
        if (!_autoLock)
        {
            ResetLockTimer();
            return;
        }

        if (!IsGrounded())
        {
            _lockRunning = false;
            _lockElapsed = 0;
            return;
        }

        if (!_lockRunning)
        {
            _lockRunning = true;
            _lockElapsed = 0;
        }

        _lockElapsed += dt;
        if (_lockElapsed >= _lockDelayMs) LockPiece();
    }

    // ================================================================ 移动与旋转

    private bool Collides(PieceKind kind, Rotation rotation, int x, int y)
    {
        foreach (var (cx, cy) in Pieces.Shape(kind, rotation))
            if (_board.IsBlocked(x + cx, y + cy))
                return true;
        return false;
    }

    private bool IsGrounded()
    {
        if (_piece is null) return false;
        var p = _piece.Value;
        return Collides(p.Kind, p.Rotation, p.X, p.Y + 1);
    }

    /// <summary>水平移动一格。返回 false 表示没动（撞墙）或移动导致锁定。</summary>
    private bool MoveOnce(int dx)
    {
        if (_piece is null) return false;
        var p = _piece.Value;
        if (Collides(p.Kind, p.Rotation, p.X + dx, p.Y)) return false;

        var id = _pieceId;
        _piece = p.Moved(dx, 0);
        _lastActionWasRotation = false;
        AfterSuccessfulTransform();
        return _pieceId == id;
    }

    /// <summary>下落一格。返回 false 表示已经到底或因此锁定。</summary>
    private bool StepDown(bool scored)
    {
        if (_piece is null) return false;
        var p = _piece.Value;
        if (Collides(p.Kind, p.Rotation, p.X, p.Y + 1)) return false;

        var id = _pieceId;
        _piece = p.Moved(0, 1);
        // 重力与软降不算"玩家动作"：旋转标记要留着，否则旋转后自然下落进槽的
        // T-Spin / 全旋都不成立（横向移动仍然会清掉）。
        if (scored)
        {
            _score += Scoring.SoftDropPerCell;
            _dropScore += Scoring.SoftDropPerCell;
        }
        AfterSuccessfulTransform();
        return _pieceId == id;
    }

    private bool RotateTo(Rotation target)
    {
        if (_piece is null) return false;
        var p = _piece.Value;
        if (p.Rotation == target) return false;

        var kicks = _config.KickSet.Get(p.Kind, p.Rotation, target);
        if (kicks.Length == 0) return false;

        var id = _pieceId;
        foreach (var kick in kicks)
        {
            var nx = p.X + kick.Dx;
            var ny = p.Y + kick.Dy;
            if (Collides(p.Kind, target, nx, ny)) continue;

            _piece = new ActivePiece(p.Kind, target, nx, ny);
            _lastActionWasRotation = true;
            _lastKick = kick;

            // TETR.IO 是在**旋转的那一刻**就判断这一下算不算 Spin 的
            // （IsTSpin 里先看能不能往下掉，再看角、再看踢了几格）。
            // 所以这里当场判一次，界面才能在旋转的音效上就分出 spin / rotate，
            // 而不是等方块固定了才知道。
            RotationSpin = DetectSpin(_piece.Value, CurrentCells);
            RotationCount++;

            AfterSuccessfulTransform();
            return _pieceId == id;
        }

        return false;
    }

    /// <summary>移动或旋转成功后的公共处理：刷新锁定延迟与重置计数。</summary>
    private void AfterSuccessfulTransform()
    {
        if (_piece is null) return;

        if (!IsGrounded())
        {
            _lockRunning = false;
            _lockElapsed = 0;
            return;
        }

        _lockRunning = true;
        _lockElapsed = 0;
        _lockResets++;

        // 关掉自动固定时，"重置次数用完就锁"这条也不该生效，否则摆盘的人会被莫名其妙锁住。
        if (_autoLock && _maxLockResets > 0 && _lockResets >= _maxLockResets) LockPiece();
    }

    private void HardDrop()
    {
        if (_piece is null) return;

        var cells = 0;
        while (StepDown(scored: false)) cells++;

        // 硬降一格都没下（方块已经贴底）时不算"移动"，旋转标记要留着，
        // 否则「转进槽里再按硬降」这种最常见的 Spin 打法全部判不出来。
        if (cells > 0) _lastActionWasRotation = false;

        _score += cells * Scoring.HardDropPerCell;
        _dropScore += cells * Scoring.HardDropPerCell;
        LockPiece();
    }

    private void SwapHold()
    {
        if (_piece is null || !_config.AllowHold || _holdUsed) return;

        var current = _piece.Value.Kind;
        var incoming = _hold;
        _hold = current;
        _holdUsed = true;

        _piece = null;
        ResetPieceMotion();
        SpawnNext(incoming);
    }

    private void ResetPieceMotion()
    {
        _dropScore = 0;
        _fallAcc = 0;
        _lockElapsed = 0;
        _lockRunning = false;
        _lockResets = 0;
    }

    // ================================================================ 锁定与结算

    private void LockPiece()
    {
        if (_piece is null) return;

        RecordUndo();

        var piece = _piece.Value;
        var cells = CurrentCells;
        var spin = DetectSpin(piece, cells);
        LastLockCells = cells;

        _board.Fill(cells, piece.Kind);
        _piece = null;
        _pieceId++;

        var fullRows = _board.FindFullRows();
        var lines = fullRows.Count;

        // 统计这次消掉的行里有几行是垃圾（Garbage Special Bonus 用）。
        var clearedGarbageRows = 0;
        foreach (var row in fullRows)
        for (var x = 0; x < Board.Width; x++)
        {
            if (!_board.IsGarbage(x, row)) continue;
            clearedGarbageRows++;
            break;
        }

        if (lines > 0) _board.ClearRows(fullRows);
        var allClear = _board.IsEmpty;
        _clutchEligible = lines > 0;

        var (gained, result) = ResolveScore(piece.Kind, spin, lines, allClear, fullRows);
        _score += gained;
        _lines += lines;
        _piecesPlaced++;
        _lastLock = result;

        Emit(GameEventKind.Lock, result);

        if (_config.Mode == GameMode.Versus) ResolveAttack(result, clearedGarbageRows);

        // 40L：达到目标行数即结束，不再生成新块。
        if (_config.Mode == GameMode.FortyLines && _lines >= _config.RequiredLines)
        {
            _state = PlayState.Finished;
            Emit(GameEventKind.Finished, result);
            return;
        }

        // 锁定位置整个在可见区之上算 Lock Out。
        // 对战模式不判死（TETR.IO 默认关闭 Lock Out，只认生成位被占的 Block Out）。
        // 单人也一样：TETR.IO 的 Lock Out 只要"这一手消了行"就能被 Clutch 救回来。
        if (cells.All(c => c.Y < Board.VisibleTopRow))
        {
            if (_config.Mode == GameMode.Zen)
            {
                HandleBlockOut();
                return;
            }

            if (_config.Mode != GameMode.Versus && _config.Clutch && _clutchEligible)
            {
                _clutchCount++;
                Emit(GameEventKind.TopOut, value: _clutchCount);
            }
            else if (_config.Mode != GameMode.Versus)
            {
                _state = PlayState.Finished;
                Emit(GameEventKind.GameOver, result);
                return;
            }
        }

        _holdUsed = false;
        _lastActionWasRotation = false;
        _lockResets = 0;
        SpawnNext();

        // 垃圾延迟要**时间 + 方块数**两个门槛都满足（时间那条照着 TETR.IO 的 windup），
        // 这一块放完才轮到它计数；放在 SpawnNext 之后压，新生成的那块才会跟着一起被顶上去。
        if (_config.Mode == GameMode.Versus && _state == PlayState.Playing)
        {
            // 消行防守：只要这一手消了行，即使攻击为 0 / 已被完全抵消，
            // 所有待落垃圾也各推迟一块（见 GarbageQueue.OnPiecePlaced）。
            var incoming = _garbage.OnPiecePlaced(clearedLine: result.Lines > 0);
            if (incoming > 0) StartGarbageRoll(incoming);
        }
    }

    /// <summary>
    /// 把这次消行发出的攻击先抵消待落垃圾，剩下的送到对手那里。
    /// 顺带处理 B2B Charging 的蓄力与释放。
    /// </summary>
    private void ResolveAttack(LockResult result, int clearedGarbageRows)
    {
        var attack = Attack.For(result, clearedGarbageRows);

        if (result.Difficult)
        {
            // B2B 到 4 连开始蓄 Surge，等级越高攒得越多。
            if (result.B2b >= Attack.SurgeStartB2b) _surge = Math.Max(_surge, result.B2b);
        }
        else if (result.Lines > 0 && _surge > 0)
        {
            // 链断了：攒的全砸出去。
            attack += _surge;
            _surge = 0;
        }

        if (attack <= 0) return;

        // Opener Phase：前 14 个方块期间抵消翻倍。
        var cancelPower = InOpenerPhase ? attack * 2 : attack;
        var cancelled = CancelGarbage(cancelPower);

        var sent = attack - Math.Min(cancelled, attack);
        if (sent > 0) Emit(GameEventKind.Attack, result, sent);
    }

    /// <summary>
    /// 用攻击抵消待落垃圾，返回实际吃掉的量。
    ///
    /// 先吃队列里的（还没开始落），再吃"正在一行一行滚进来、但还没压到场地上的"这部分 ——
    /// 后者以前吃不到，于是出现"垃圾刚开始落的瞬间消行也抵消不掉"的 bug。
    /// 已经压到场地上的行没法退回去，所以不在抵消范围内。
    /// </summary>
    public int CancelGarbage(int attack)
    {
        if (attack <= 0) return 0;

        var cancelled = _garbage.Cancel(attack);
        var left = attack - cancelled;

        if (left > 0 && _rollRemaining > 0)
        {
            var take = Math.Min(left, _rollRemaining);
            _rollRemaining -= take;
            cancelled += take;
        }

        return cancelled;
    }

    /// <summary>垃圾真的压下来：整垛上移，当前方块跟着上移；顶不上去就判负。</summary>
    private void ApplyGarbage(int lines) => ApplyGarbage(lines, emitEvent: true);

    private void ApplyGarbage(int lines, bool emitEvent)
    {
        if (lines <= 0) return;

        _board.AddGarbage(lines, GarbageQueue.HolesFor(lines, _garbageRandom));

        if (_piece is { } piece)
        {
            var lifted = piece.Moved(0, -lines);
            if (lifted.Y < 0 || Collides(piece.Kind, piece.Rotation, lifted.X, lifted.Y))
            {
                _piece = null;
                _pieceId++;
                _state = PlayState.Finished;
                if (emitEvent) Emit(GameEventKind.Garbage, value: lines);
                Emit(GameEventKind.GameOver);
                return;
            }

            _piece = lifted;
        }

        if (emitEvent) Emit(GameEventKind.Garbage, value: lines);
    }

    private void RecordUndo()
    {
        if (_config.Mode != GameMode.Zen) return;

        _undoStack.Add(Capture());
        if (_undoStack.Count > UndoLimit) _undoStack.RemoveAt(0);
        _redoStack.Clear();
    }

    private (int Gained, LockResult Result) ResolveScore(PieceKind kind, SpinKind spin, int lines, bool allClear, List<int> clearedRows)
    {
        var difficult = Scoring.IsDifficult(spin, lines);

        var gained = Scoring.Base(spin, lines);
        if (difficult && _b2b > 0) gained = Scoring.ApplyB2b(gained);
        if (allClear) gained += Scoring.AllClear;

        if (lines > 0)
        {
            _combo++;
            if (_combo > 0) gained += _combo * Scoring.ComboUnit;
        }
        else
        {
            _combo = -1;
        }

        if (difficult) _b2b++;
        else if (lines > 0) _b2b = 0;
        if (allClear) _b2b += 2;

        var result = new LockResult(kind, lines, spin, allClear, _combo, _b2b, gained, difficult, clearedRows.ToArray());
        return (gained, result);
    }

    /// <summary>
    /// All-Mini+ 判定：先按三角落规则给 T 块判 Full / Mini，
    /// 三角落不成立时退回"不可移动检测"，非 T 方块只能拿到 Mini。
    /// </summary>
    private SpinKind DetectSpin(ActivePiece piece, (int X, int Y)[] cells)
    {
        if (!_lastActionWasRotation) return SpinKind.None;

        // TETR.IO 的角判定有个前提：这一块必须**已经压住**（不能往下掉了）。
        // 还能继续掉就说明是在半空中转出来的，哪怕撞巧有 3 个角被占，
        // 那也只是"转了一下"，没有屋檐就不是 T-Spin。
        if (piece.Kind == PieceKind.T && !CanShift(cells, 0, 1))
        {
            var (front, back) = TSpinCorners(piece);
            var frontCount = front.Count(c => _board.IsBlocked(c.X, c.Y));
            var backCount = back.Count(c => _board.IsBlocked(c.X, c.Y));

            if (frontCount == 2 && backCount >= 1) return SpinKind.Full;

            if (frontCount >= 1 && backCount == 2)
            {
                // 特殊踢墙 (|dx| = 1, dy = 2) 视为完整 T-Spin（对表 TETR.IO 的例外）。
                if (Math.Abs(_lastKick.Dx) == 1 && _lastKick.Dy == 2) return SpinKind.Full;
                return SpinKind.Mini;
            }
        }

        return IsImmobile(cells) ? SpinKind.Mini : SpinKind.None;
    }

    /// <summary>
    /// 不可移动检测：上、下、左、右**四个方向**都不能动。
    ///
    /// 上面那一条是关键 —— 能往上抬就说明顶上没有盖子（没有屋檐），
    /// 这种"在敞口槽里转一下"不该算特殊消行（TETR.IO 的 all-mini 也是这么判的）。
    /// </summary>
    private bool IsImmobile((int X, int Y)[] cells)
    {
        return !CanShift(cells, -1, 0)
               && !CanShift(cells, 1, 0)
               && !CanShift(cells, 0, -1)
               && !CanShift(cells, 0, 1);
    }

    /// <summary>整块往某个方向平移是否可行：所有目标格都必须可放。</summary>
    private bool CanShift((int X, int Y)[] cells, int dx, int dy)
    {
        foreach (var (x, y) in cells)
            if (_board.IsBlocked(x + dx, y + dy))
                return false;
        return true;
    }

    /// <summary>T 块的四个包围盒角，按旋转态分成"朝向前方的两个"和"后方的两个"。</summary>
    private static ((int X, int Y)[] Front, (int X, int Y)[] Back) TSpinCorners(ActivePiece p)
    {
        var tl = (p.X, p.Y);
        var tr = (p.X + 2, p.Y);
        var bl = (p.X, p.Y + 2);
        var br = (p.X + 2, p.Y + 2);

        return p.Rotation switch
        {
            Rotation.Zero => (new[] { tl, tr }, new[] { bl, br }),
            Rotation.R => (new[] { tr, br }, new[] { tl, bl }),
            Rotation.Two => (new[] { bl, br }, new[] { tl, tr }),
            _ => (new[] { tl, bl }, new[] { tr, br }),
        };
    }

    // ================================================================ 出块

    private void SpawnNext(PieceKind? forced = null)
    {
        var kind = forced ?? TakeFromQueue();
        var rotation = Rotation.Zero;
        var x = Pieces.SpawnX(kind);
        var y = Pieces.SpawnY(kind);

        if (Collides(kind, rotation, x, y))
        {
            // Zen 没有 Clutch：生成位被占就算顶出，直接清场重来。
            if (_config.Mode == GameMode.Zen)
            {
                HandleBlockOut();
                return;
            }

            if (!TryClutchSpawn(kind, rotation, x, ref y))
            {
                HandleBlockOut();
                return;
            }

            _clutchCount++;
            Emit(GameEventKind.TopOut, value: _clutchCount);
        }
        else
        {
            // 正常生成 = Clutch 连击中断（TETR.IO 也是在这里清零）。
            _clutchCount = 0;
        }

        _piece = new ActivePiece(kind, rotation, x, y);
        _pieceId++;

        ResetPieceMotion();
        _lastActionWasRotation = false;
        _lastKick = default;

        // 无重力（sonic）模式下生成即到底，避免方块停在半空。
        if (_gravityMs == 0)
        {
            while (StepDown(scored: false))
            {
            }
        }
    }

    /// <summary>Clutch：生成位置被占时，把方块向上顶，找一个不碰撞的生成行。</summary>
    private bool TryClutchSpawn(PieceKind kind, Rotation rotation, int x, ref int y)
    {
        if (!_config.Clutch) return false;

        // TETR.IO：Clutch Clear 只在上一手消了行时才生效（不限模式）。
        if (!_clutchEligible) return false;

        for (var lift = 1; lift <= Board.BufferRows; lift++)
        {
            var candidate = y - lift;
            if (candidate < 0) break;
            if (Collides(kind, rotation, x, candidate)) continue;

            y = candidate;
            return true;
        }

        return false;
    }

    private void HandleBlockOut()
    {
        _piece = null;
        _pieceId++;

        if (_config.Mode == GameMode.Zen)
        {
            // Zen 永不结束：清空场地，保留分数与等级。
            _board.Clear();
            Emit(GameEventKind.TopOut, value: 0);
            SpawnNext();
            return;
        }

        _state = PlayState.Finished;
        Emit(GameEventKind.GameOver);
    }

    private PieceKind TakeFromQueue()
    {
        EnsureQueue();
        var kind = _next[0];
        _next.RemoveAt(0);
        EnsureQueue();
        return kind;
    }

    private void EnsureQueue()
    {
        while (_next.Count < _config.NextPreview + 1) _next.Add(_bag.Next());
    }

    private void Emit(GameEventKind kind, LockResult? result = null, int value = 0) =>
        _events.Add(new GameEvent(kind, result, value));

    // ================================================================ 测试钩子
    // 仅用于控制台断言：直接摆方块、移动、锁定，绕开输入层。

    /// <summary>自检用：把当前方块摆到指定位置（不触发踢墙/碰撞检查）。</summary>
    public void DebugPlace(PieceKind kind, Rotation rotation, int x, int y) =>
        DebugSetPiece(kind, rotation, x, y, false);

    /// <summary>自检用：立刻锁定当前方块，走完整的消行 / 事件结算。</summary>
    public void DebugForceLock() => LockPiece();

    /// <summary>自检用：直接压一批垃圾下来（跳过队列延迟，一次性压完）。</summary>
    public void DebugApplyGarbage(int lines) => ApplyGarbage(lines);

    internal void DebugSetPiece(PieceKind kind, Rotation rotation, int x, int y, bool lastActionWasRotation)
    {
        _piece = new ActivePiece(kind, rotation, x, y);
        _pieceId++;
        _lastActionWasRotation = lastActionWasRotation;
        _lastKick = default;
        ResetPieceMotion();
    }

    internal bool DebugMove(int dx) => MoveOnce(dx);

    internal bool DebugStepDown() => StepDown(scored: false);

    internal bool DebugRotate(Rotation target) => RotateTo(target);

    /// <summary>自检：只推进垃圾延迟计时（不跑重力等其它系统），返回这次落下的行数。</summary>
    internal int DebugAdvanceGarbageTimer(int ms)
    {
        var arrived = _garbage.Update(ms);
        if (arrived > 0) StartGarbageRoll(arrived);
        return arrived;
    }

    internal void DebugHardDrop() => HardDrop();

    internal void DebugLock() => LockPiece();

    internal int DebugLockResets => _lockResets;

    internal bool DebugGrounded => IsGrounded();

    internal bool DebugLastActionWasRotation
    {
        get => _lastActionWasRotation;
        set => _lastActionWasRotation = value;
    }

    internal int DebugPiecesPlaced => _piecesPlaced;

    /// <summary>跳过 Opener Phase（测试里用，免得每个用例都要先摆 14 个方块）。</summary>
    internal void DebugSkipOpener() => _piecesPlaced = Attack.OpenerPieces;
}
