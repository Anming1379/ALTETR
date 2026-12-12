namespace Astetrisk.Core;

public enum GameMode
{
    FortyLines,
    Zen,

    /// <summary>对战：垃圾行互相压制，顶出即输掉这一局。</summary>
    Versus,
}

/// <summary>引擎状态。Ready 是开局倒计时，Finished 是 40L 完成或顶出死亡。</summary>
public enum PlayState
{
    Ready,
    Playing,
    Finished,
}

public enum GameAction
{
    MoveLeft,
    MoveRight,
    SoftDrop,
    HardDrop,
    RotateCW,
    RotateCCW,
    Rotate180,
    Hold,
}

/// <summary>Spin 判定结果。Full 是一般意义上的 T-Spin，Mini 是 Mini Spin（All-Mini+ 下非 T 方块只能是 Mini）。</summary>
public enum SpinKind
{
    None,
    Full,
    Mini,
}

public sealed class GameConfig
{
    public GameMode Mode { get; init; } = GameMode.FortyLines;

    public KickSet KickSet { get; init; } = KickTables.SrsPlus;

    /// <summary>触底后到自动锁定的时长（毫秒）。</summary>
    public int LockDelayMs { get; init; } = 500;

    /// <summary>锁定延迟最多被"移动/旋转"重置几次，达到上限立即锁定。0 表示不限制。</summary>
    public int MaxLockResets { get; init; } = 15;

    /// <summary>
    /// 自动固定。true = 贴地后按锁定延迟自动锁定（正常规则）；
    /// false = 贴地/软降都不锁，只有硬降才固定（Zen 摆盘用）。
    /// </summary>
    public bool AutoLock { get; init; } = true;

    public int DasMs { get; init; } = 100;

    /// <summary>自动重复间隔，0 = 瞬间贴墙。</summary>
    public int ArrMs { get; init; } = 30;

    /// <summary>
    /// 轻点保护：第一次横移连发不早于按下后多少毫秒。
    /// 130 = 默认 DAS 100 + ARR 30；0 = 关闭（DAS 设多低就多早连发）。
    /// </summary>
    public int TapGuardMs { get; init; } = 130;

    /// <summary>Soft Drop Factor：软降速度 = 重力速度 x SDF；0 表示 ∞（瞬间落底）。</summary>
    public int Sdf { get; init; }

    /// <summary>
    /// 重力：每下落一格所需毫秒。语义与 TETR.IO 一致：
    /// &gt; 1000 表示没有自动下落，0 表示瞬间到底（sonic drop）。
    /// </summary>
    public int GravityMsPerCell { get; init; } = 950;

    public int NextPreview { get; init; } = 5;

    public bool AllowHold { get; init; } = true;

    /// <summary>开局倒计时时长。</summary>
    public int ReadyMs { get; init; } = 600;

    /// <summary>40 Lines 的目标行数。</summary>
    public int RequiredLines { get; init; } = 40;

    /// <summary>Zen 的重力档位名称，仅用于界面展示与设置持久化。</summary>
    public string GravityPreset { get; init; } = "Relaxed";

    /// <summary>Clutch：生成位置被占时把方块向上顶，而不是直接顶出死亡。</summary>
    public bool Clutch { get; init; } = true;

    /// <summary>对战：收到垃圾到落下之间的延迟（毫秒）。</summary>
    public int GarbageDelayPieces { get; init; } = GarbageQueue.DefaultDelayPieces;
}

/// <summary>一次锁定后的结算结果，界面用它来显示 "T-SPIN DOUBLE" 之类的文字。</summary>
public sealed record LockResult(
    PieceKind Piece,
    int Lines,
    SpinKind Spin,
    bool AllClear,
    int Combo,
    int B2b,
    int GainedScore,
    bool Difficult,
    int[] ClearedRows);

public enum GameEventKind
{
    Ready,
    Started,
    Lock,
    TopOut,
    GameOver,
    Finished,

    /// <summary>对战：往对手那里送出 Value 行垃圾。</summary>
    Attack,

    /// <summary>对战：自己这边开始落下一批垃圾（批次开头报一次，界面用它亮红框/重画警告条）。</summary>
    Garbage,

    /// <summary>对战：又往上压了 1 行垃圾（每一行报一次，界面用它播"垃圾上升"的音效）。</summary>
    GarbageLine,
}

/// <summary>界面需要消费的一次性事件。用 DrainEvents 取走。</summary>
public readonly record struct GameEvent(GameEventKind Kind, LockResult? Lock = null, int Value = 0);
