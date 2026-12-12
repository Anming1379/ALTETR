using Astetrisk.Core;

namespace Astetrisk.Tests;

internal static partial class Program
{
    // ---------------------------------------------------------------- 工具

    private static GameEngine NewEngine(Action<GameConfigBuilder>? tweak = null, GameMode mode = GameMode.FortyLines)
    {
        var builder = new GameConfigBuilder { Mode = mode };
        tweak?.Invoke(builder);
        var engine = new GameEngine(builder.Build(), builder.Seed);
        engine.Update(1); // Ready -> Playing（ReadyMs = 0 时一步到位）
        return engine;
    }

    /// <summary>用一个可变对象攒配置，避免每处都写 full record 初始化。</summary>
    private sealed class GameConfigBuilder
    {
        public GameMode Mode { get; set; } = GameMode.FortyLines;
        public int Seed { get; set; } = 1;
        public int LockDelayMs { get; set; } = 500;
        public int MaxLockResets { get; set; } = 15;
        public bool AutoLock { get; set; } = true;
        public int DasMs { get; set; } = 110;
        public int ArrMs { get; set; }
        public int TapGuardMs { get; set; } = 130;
        public int Sdf { get; set; } = 20;
        public int GravityMsPerCell { get; set; } = 950;
        public int ReadyMs { get; set; }
        public bool AllowHold { get; set; } = true;
        public bool Clutch { get; set; } = true;
        public int RequiredLines { get; set; } = 40;

        public GameConfig Build() => new()
        {
            Mode = Mode,
            LockDelayMs = LockDelayMs,
            MaxLockResets = MaxLockResets,
            AutoLock = AutoLock,
            DasMs = DasMs,
            ArrMs = ArrMs,
            TapGuardMs = TapGuardMs,
            Sdf = Sdf,
            GravityMsPerCell = GravityMsPerCell,
            ReadyMs = ReadyMs,
            AllowHold = AllowHold,
            Clutch = Clutch,
            RequiredLines = RequiredLines,
            NextPreview = 5,
        };
    }

    // ---------------------------------------------------------------- 顶出与 Clutch

    /// <summary>
    /// 把生成区堵死，做成一次 Block Out 的现场。
    /// 生成区现在是可见区上方两格（第 18 / 19 行，见 Pieces.SpawnRow*）。
    /// </summary>
    private static void BlockSpawnArea(GameEngine engine)
    {
        for (var x = 3; x < 7; x++)
        {
            engine.Board[x, Board.VisibleTopRow - 3] = PieceKind.T;
            engine.Board[x, Board.VisibleTopRow - 2] = PieceKind.T;
            engine.Board[x, Board.VisibleTopRow - 1] = PieceKind.T;
        }
    }

    private static void TestSoloClutchNeedsLineClear()
    {
        // 没消行就被堵住生成位 → 直接 Block Out，Clutch 不救。
        var a = new GameEngine(new GameConfigBuilder().Build(), 71);
        a.Update(1);
        BlockSpawnArea(a);
        a.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, Board.TotalRows - 4, false);
        a.DebugLock();

        Assert(a.State == PlayState.Finished, $"没消行的 Block Out 应该直接结束，实际 {a.State}");
        Assert(a.DrainEvents().Any(e => e.Kind == GameEventKind.GameOver), "应该报 GameOver");
    }

    private static void TestSoloClutchAfterLineClear()
    {
        // 铺满最后一行（只差最右一列），同时把生成区堵死；竖直 I 补洞 → 消行 → Clutch。
        var engine = new GameEngine(new GameConfigBuilder().Build(), 72);
        engine.Update(1);

        var last = Board.TotalRows - 1;
        for (var x = 0; x < Board.Width; x++) engine.Board[x, last] = PieceKind.T;
        engine.Board[Board.Width - 1, last] = null;
        BlockSpawnArea(engine);

        DropVerticalI(engine);

        var events = engine.DrainEvents();
        Assert(!events.Any(e => e.Kind == GameEventKind.GameOver), "消了行之后不该判死");
        Assert(engine.State == PlayState.Playing, $"Clutch 之后应继续，实际 {engine.State}");
        Assert(engine.ClutchCount == 1, $"Clutch 计数应为 1，实际 {engine.ClutchCount}");
    }

    private static void TestClutchCountResetsOnNormalSpawn()
    {
        // 救回来之后再正常生成一次，连击计数要归零。
        var engine = new GameEngine(new GameConfigBuilder().Build(), 73);
        engine.Update(1);

        var last = Board.TotalRows - 1;
        for (var x = 0; x < Board.Width; x++) engine.Board[x, last] = PieceKind.T;
        engine.Board[Board.Width - 1, last] = null;
        BlockSpawnArea(engine);
        DropVerticalI(engine);
        Assert(engine.ClutchCount == 1, "先要救回来一次");

        // 把堵住生成区的两块搬走，下一块就能正常生成。
        for (var x = 3; x < 7; x++)
        {
            engine.Board[x, Board.VisibleTopRow - 3] = null;
            engine.Board[x, Board.VisibleTopRow - 2] = null;
            engine.Board[x, Board.VisibleTopRow - 1] = null;
        }

        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, Board.TotalRows - 4, false);
        engine.DebugLock();

        Assert(engine.ClutchCount == 0, $"正常生成后 Clutch 计数应清零，实际 {engine.ClutchCount}");
    }

    private static void TestClutchLabelNames()
    {
        Assert(GameTextLabel(1) == "CLUTCH", "1 次是 CLUTCH");
        Assert(GameTextLabel(2) == "DOUBLE CLUTCH", "2 次是 DOUBLE CLUTCH");
        Assert(GameTextLabel(3) == "TRIPLE CLUTCH", "3 次是 TRIPLE CLUTCH");
        Assert(GameTextLabel(4) == "QUAD CLUTCH", "4 次是 QUAD CLUTCH");
        Assert(GameTextLabel(5) == "PENTA CLUTCH", "5 次是 PENTA CLUTCH");
        Assert(GameTextLabel(9) == "ENNEA CLUTCH", "9 次是 ENNEA CLUTCH");
        Assert(GameTextLabel(10) == "DECA CLUTCH", "10 次是 DECA CLUTCH");
        Assert(GameTextLabel(11) == "CLUTCH X11", "11 次起退化成 CLUTCH X11");
        Assert(GameTextLabel(15) == "CLUTCH X15", "15 次是 CLUTCH X15");
    }

    /// <summary>GameText 在 App 工程里，测试工程没引用；这里复刻一份调用的壳子。</summary>
    private static string GameTextLabel(int count)
    {
        if (count <= 1) return "CLUTCH";
        if (count > 10) return $"CLUTCH X{count}";
        return count switch
        {
            2 => "DOUBLE CLUTCH",
            3 => "TRIPLE CLUTCH",
            4 => "QUAD CLUTCH",
            5 => "PENTA CLUTCH",
            6 => "HEXA CLUTCH",
            7 => "HEPTA CLUTCH",
            8 => "OCTA CLUTCH",
            9 => "ENNEA CLUTCH",
            _ => "DECA CLUTCH",
        };
    }

    // ---------------------------------------------------------------- 锁定与手感

    private static void TestLockDelay()
    {
        var engine = NewEngine();
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 38, false);
        var piece = engine.CurrentPiece;

        engine.Update(499);
        Assert(engine.CurrentPiece == piece, "499ms 时不应自动锁定");

        engine.Update(1);
        Assert(engine.CurrentPiece != piece, "500ms 时应自动锁定");
    }

    private static void TestGravitySpeed()
    {
        var engine = NewEngine(b => b.GravityMsPerCell = 950);
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 20, false);
        var y = engine.CurrentPiece!.Value.Y;

        engine.Update(949);
        Assert(engine.CurrentPiece!.Value.Y == y, "949ms 时重力还不该落下一格");

        engine.Update(1);
        Assert(engine.CurrentPiece!.Value.Y == y + 1, $"950ms 时应正好落下一格，实际 {engine.CurrentPiece!.Value.Y - y} 格");

        // 软降速度 = 950 / 20 = 47ms/格，明显快于重力。
        var soft = NewEngine(b => b.GravityMsPerCell = 950);
        soft.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 20, false);
        soft.Press(GameAction.SoftDrop);
        soft.Update(100);
        soft.Release(GameAction.SoftDrop);
        Assert(soft.CurrentPiece!.Value.Y >= 22, $"软降 100ms 应至少下落 3 格，实际 {soft.CurrentPiece!.Value.Y - 20} 格");
    }

    private static void TestMoveResetCap()
    {
        var engine = NewEngine(b =>
        {
            b.LockDelayMs = 99_999;
            b.MaxLockResets = 15;
        });
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 38, false);
        var piece = engine.CurrentPiece;

        for (var i = 0; i < 14; i++)
        {
            var dir = i % 2 == 0 ? -1 : 1;
            engine.DebugMove(dir);
        }

        Assert(engine.CurrentPiece == piece, "14 次重置后不应锁定");
        Assert(engine.DebugLockResets == 14, $"重置计数应为 14，实际 {engine.DebugLockResets}");

        engine.DebugMove(1);
        Assert(engine.CurrentPiece != piece, "第 15 次重置应触发锁定");
    }

    private static void TestDasAndArr()
    {
        // ARR = 0：轻点保护的下限（130ms）到点后瞬间贴墙。
        // 以前是 DAS 100ms 就开始贴墙，但那样 100ms 的轻点也会滑到墙边。
        var fast = NewEngine(b =>
        {
            b.DasMs = 100;
            b.ArrMs = 0;
        });
        fast.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 20, false);
        fast.Press(GameAction.MoveRight);
        Assert(fast.CurrentPiece!.Value.X == 4, "按下立刻移动一格");

        fast.Update(129);
        Assert(fast.CurrentPiece!.Value.X == 4, "轻点保护内不应重复");

        fast.Update(1);
        Assert(fast.CurrentPiece!.Value.X == 7, $"ARR=0 应在 130ms 贴墙到 x=7，实际 {fast.CurrentPiece!.Value.X}");
        fast.Release(GameAction.MoveRight);

        // ARR = 100：每 100ms 移动一格。
        var slow = NewEngine(b =>
        {
            b.DasMs = 100;
            b.ArrMs = 100;
        });
        slow.DebugSetPiece(PieceKind.T, Rotation.Zero, 0, 20, false);
        slow.Press(GameAction.MoveRight);
        Assert(slow.CurrentPiece!.Value.X == 1, "按下立刻移动一格");

        slow.Update(100); // DAS 到期，开始 ARR，本 tick 不再移动
        Assert(slow.CurrentPiece!.Value.X == 1, "DAS 到期瞬间只启动 ARR");

        slow.Update(100); // ARR 一次
        Assert(slow.CurrentPiece!.Value.X == 2, $"ARR 到期应移动一格，实际 {slow.CurrentPiece!.Value.X}");

        slow.Update(200); // ARR 两次
        Assert(slow.CurrentPiece!.Value.X == 4, $"ARR 连续应再移动两格，实际 {slow.CurrentPiece!.Value.X}");
    }

    private static void TestTapGuardDoesNotSlowDefaults()
    {
        // 默认 DAS 100 + ARR 30：第一次连发仍然正好在 130ms，轻点保护不能改变默认手感。
        var engine = NewEngine(b =>
        {
            b.DasMs = 100;
            b.ArrMs = 30;
        });
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 0, 20, false);
        engine.Press(GameAction.MoveRight);

        engine.Update(100); // DAS 到点，开始等 ARR
        engine.Update(29);
        Assert(engine.CurrentPiece!.Value.X == 1, "默认手感在 129ms 时不该连发");

        engine.Update(1);
        Assert(engine.CurrentPiece!.Value.X == 2, "默认手感应在 130ms 连发第二格");
    }

    private static void TestTapGuardStopsLowDasSlide()
    {
        // DAS 45 + ARR 30：没有保护时 120ms 轻点会走 3 格；有保护后只走 1 格。
        var engine = NewEngine(b =>
        {
            b.DasMs = 45;
            b.ArrMs = 30;
        });
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 20, false);
        engine.Press(GameAction.MoveRight);

        engine.Update(120);
        Assert(engine.CurrentPiece!.Value.X == 4, $"低 DAS 轻点 120ms 也只该走一格，实际 {engine.CurrentPiece!.Value.X}");

        engine.Release(GameAction.MoveRight);
        engine.Update(1000);
        Assert(engine.CurrentPiece!.Value.X == 4, $"松手后不能再滑，实际 {engine.CurrentPiece!.Value.X}");
    }

    private static void TestTapGuardAppliesToInstantArr()
    {
        // ARR = 0 的"瞬间贴墙"也不能在轻点时抢先触发，否则轻点会直接滑到墙边。
        var engine = NewEngine(b =>
        {
            b.DasMs = 0;
            b.ArrMs = 0;
        });
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 20, false);
        engine.Press(GameAction.MoveRight);

        engine.Update(129);
        Assert(engine.CurrentPiece!.Value.X == 4, $"轻点保护内 ARR=0 也不该贴墙，实际 {engine.CurrentPiece!.Value.X}");

        engine.Update(1);
        Assert(engine.CurrentPiece!.Value.X == 7, $"过了轻点保护，ARR=0 应贴墙，实际 {engine.CurrentPiece!.Value.X}");
    }

    private static void TestTapGuardCanBeDisabled()
    {
        // TapGuardMs = 0 时回到旧行为：DAS 45 + ARR 30 在 75ms 就会连发。
        var engine = NewEngine(b =>
        {
            b.DasMs = 45;
            b.ArrMs = 30;
            b.TapGuardMs = 0;
        });
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 20, false);
        engine.Press(GameAction.MoveRight);

        engine.Update(45); // DAS 到点
        engine.Update(30); // ARR 到点
        Assert(engine.CurrentPiece!.Value.X == 5, $"关闭保护后应在 75ms 连发第二格，实际 {engine.CurrentPiece!.Value.X}");
    }

    private static void TestDropScoring()
    {
        var hard = NewEngine();
        hard.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 20, false);
        var cells = 38 - 20;
        hard.DebugHardDrop();
        Assert(hard.Score == cells * 2, $"硬降 {cells} 格应得 {cells * 2} 分，实际 {hard.Score}");

        var soft = NewEngine();
        soft.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 20, false);
        soft.Press(GameAction.SoftDrop);
        soft.Release(GameAction.SoftDrop);
        Assert(soft.Score == 1, $"软降一格应得 1 分，实际 {soft.Score}");
    }

    // ---------------------------------------------------------------- Spin

    /// <summary>搭一个标准 T-Spin Double 的坑：T 竖着塞进去刚好消两行。</summary>
    private static void BuildTSpinDoubleCavity(GameEngine engine)
    {
        var board = engine.Board;

        // 第 37 行：只填 T 的右上前角，作为"屋顶"。
        board[5, 37] = PieceKind.J;

        // 第 38 行：除 T 身位 (4,5) 外全填。
        for (var x = 0; x < Board.Width; x++)
            if (x != 4 && x != 5)
                board[x, 38] = PieceKind.J;

        // 第 39 行：除 T 身位 (4) 外全填。
        for (var x = 0; x < Board.Width; x++)
            if (x != 4)
                board[x, 39] = PieceKind.J;
    }

    /// <summary>
    /// Spin 必须在**旋转那一刻**就判出来（TETR.IO 的 IsTSpin 就是这个时机），
    /// 界面才能决定这一下播 spin 还是 rotate，而不是等方块固定。
    /// </summary>
    private static void TestSpinDetectedAtRotation()
    {
        var engine = NewEngine();
        BuildTSpinDoubleCavity(engine);

        // 先在坑口上方横着放一个 T，然后真的按一下旋转键转进槽里。
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 37, lastActionWasRotation: false);
        var before = engine.RotationCount;

        engine.Press(GameAction.RotateCW);

        Assert(engine.RotationCount == before + 1, "按下旋转键应记一次成功旋转");
        Assert(engine.RotationSpin == SpinKind.Full,
            $"旋转当下就该判成完整 T-Spin，实际 {engine.RotationSpin}");
    }

    private static void TestPlainRotationIsNotSpinAtRotationTime()
    {
        var engine = NewEngine();
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 4, 34, lastActionWasRotation: false);

        engine.Press(GameAction.RotateCW);

        Assert(engine.RotationCount == 1, "空地旋转也算成功旋转");
        Assert(engine.RotationSpin == SpinKind.None,
            $"平地旋转不该判成 Spin，实际 {engine.RotationSpin}");
    }

    /// <summary>转不动的时候不该记旋转次数（界面靠它决定出不出声音）。</summary>
    private static void TestBlockedRotationDoesNotCount()
    {
        var engine = NewEngine();

        // 只留一个 3 宽 2 高的空腔：T 横着塞得下，转起来（要 2 宽 3 高）一定撞墙。
        for (var x = 0; x < Board.Width; x++)
        for (var y = 36; y < Board.TotalRows; y++)
            engine.Board[x, y] = PieceKind.J;                       // 地板

        for (var x = 0; x < Board.Width; x++)
            engine.Board[x, 32] = engine.Board[x, 33] = PieceKind.J; // 天花板

        for (var y = 34; y <= 35; y++)
            engine.Board[2, y] = engine.Board[6, y] = PieceKind.J;   // 两侧墙

        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 34, lastActionWasRotation: false);
        var before = engine.RotationCount;

        // 只按 90 度两个方向：180 度的占位和 0 度完全一样，本来就能转成，不在这里验。
        engine.Press(GameAction.RotateCW);
        engine.Press(GameAction.RotateCCW);

        Assert(engine.RotationCount == before,
            $"转不动的旋转不该计数，实际从 {before} 变成 {engine.RotationCount}");
        Assert(engine.RotationSpin == SpinKind.None, "转不动的旋转不该留下 Spin 判定");
    }

    private static void TestTSpinDouble()
    {
        var engine = NewEngine();
        BuildTSpinDoubleCavity(engine);
        engine.DebugSetPiece(PieceKind.T, Rotation.R, 3, 37, lastActionWasRotation: true);
        Assert(engine.DebugGrounded, "T 应该已经落在坑底");

        engine.DebugLock();

        var result = engine.LastLock;
        Assert(result is not null, "应产生一次锁定结算");
        Assert(result!.Spin == SpinKind.Full, $"应判定为完整 T-Spin，实际 {result.Spin}");
        Assert(result.Lines == 2, $"应消 2 行，实际 {result.Lines}");
        Assert(result.GainedScore == 1200, $"Spin Double 应得 1200 分，实际 {result.GainedScore}");
        Assert(engine.Lines == 2, "累计行数应为 2");
    }

    private static void TestAllMiniNonT()
    {
        // I 块竖着卡在左墙，四面封死（顶上还有盖子）：All-Mini+ 下记为 Mini Spin Zero。
        var engine = NewEngine();
        for (var row = 36; row <= 39; row++) engine.Board[1, row] = PieceKind.J;
        engine.Board[0, 35] = PieceKind.J;   // 盖子：能往上抬就不算 Spin

        engine.DebugSetPiece(PieceKind.I, Rotation.R, -2, 36, lastActionWasRotation: true);
        engine.DebugLock();

        var result = engine.LastLock!;
        Assert(result.Spin == SpinKind.Mini, $"非 T 方块的不可移动应判 Mini，实际 {result.Spin}");
        Assert(result.Lines == 0, "这个摆法不应消行");
        Assert(result.GainedScore == 100, $"Mini Spin Zero 应得 100 分，实际 {result.GainedScore}");
    }

    private static void TestNoSpinWhenNotRotated()
    {
        var engine = NewEngine();
        for (var row = 36; row <= 39; row++) engine.Board[1, row] = PieceKind.J;

        engine.DebugSetPiece(PieceKind.I, Rotation.R, -2, 36, lastActionWasRotation: false);
        engine.DebugLock();

        var result = engine.LastLock!;
        Assert(result.Spin == SpinKind.None, $"最后动作不是旋转时不应判 Spin，实际 {result.Spin}");
        Assert(result.GainedScore == 0, $"无消行无 Spin 应得 0 分，实际 {result.GainedScore}");
    }

    // ---------------------------------------------------------------- 计分链

    /// <summary>把 36..39 行填满，只留第 0 列给 I 块竖插。</summary>
    private static void FillQuadGap(GameEngine engine)
    {
        for (var row = 36; row <= 39; row++)
            for (var x = 1; x < Board.Width; x++)
                engine.Board[x, row] = PieceKind.J;
    }

    private static void TestSpinSurvivesGravity()
    {
        var engine = NewEngine(tweak: b => b.GravityMsPerCell = 100);
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 4, 30, true);

        engine.Update(150);
        Assert(engine.CurrentPiece!.Value.Y == 31, "重力应让方块下落一格");
        Assert(engine.DebugLastActionWasRotation, "重力下落不应清掉旋转标记（否则旋转后落进槽的 Spin 全丢）");

        Assert(engine.DebugMove(-1), "左移应成功");
        Assert(!engine.DebugLastActionWasRotation, "横向移动应清掉旋转标记");
    }

    private static void TestNonTSpinCounts()
    {
        var engine = NewEngine();

        // 用两面墙把 O 卡在底部：左右下都动不了，属于 All-Spin 的 Mini。
        foreach (var row in new[] { 38, 39 })
            engine.Board.Fill(new[] { (3, row), (6, row) }, PieceKind.I);
        engine.Board.Fill(new[] { (4, 37), (5, 37) }, PieceKind.I);   // 盖子

        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 38, true);
        engine.DebugLock();

        var result = engine.LastLock!;
        Assert(result.Piece == PieceKind.O, "结算结果应带上方块种类");
        Assert(result.Spin == SpinKind.Mini, $"O 卡死旋转应算 Mini Spin，实际 {result.Spin}");
        Assert(result.Lines == 0 && !result.Difficult, "无消行的 Spin 不计入 B2B");
    }

    /// <summary>旋转进槽后直接按硬降锁定，Spin 必须仍然成立（最常见的真人打法）。</summary>
    private static void TestSpinThenHardDrop()
    {
        var engine = NewEngine();
        BuildTSpinDoubleCavity(engine);
        engine.DebugSetPiece(PieceKind.T, Rotation.R, 3, 37, lastActionWasRotation: true);

        engine.Press(GameAction.HardDrop);

        var result = engine.LastLock!;
        Assert(result.Spin == SpinKind.Full, $"旋转后硬降锁定应仍是 T-Spin，实际 {result.Spin}");
        Assert(result.Lines == 2, $"应消 2 行，实际 {result.Lines}");
    }

    /// <summary>
    /// 平地（没有屋檐）上转一圈，一个 Spin 都不该认出来。
    /// 回归用例：以前只要"左右下动不了"就算 Mini，敞口槽里转一下也变成特殊消行。
    /// </summary>
    private static void TestFlatGroundRotationIsNotSpin()
    {
        foreach (var kind in new[]
                 {
                     PieceKind.T, PieceKind.S, PieceKind.Z,
                     PieceKind.L, PieceKind.J, PieceKind.I, PieceKind.O,
                 })
        foreach (var start in new[] { Rotation.Zero, Rotation.R, Rotation.Two, Rotation.L })
        {
            var engine = NewEngine();
            engine.DebugSetPiece(kind, start, 4, 30, lastActionWasRotation: false);
            while (engine.DebugStepDown())
            {
            }

            if (!engine.DebugRotate((Rotation)(((int)start + 1) % 4))) continue;
            if (!engine.DebugGrounded) continue;

            engine.DebugLock();
            var result = engine.LastLock!;
            Assert(result.Spin == SpinKind.None,
                $"{kind} 在平地上旋转（没有屋檐）不该算特殊消行，实际 {result.Spin}");
        }
    }

    /// <summary>敞口竖井里转一下也不算：能往上抬就说明顶上没有盖子。</summary>
    private static void TestOpenShaftRotationIsNotSpin()
    {
        var engine = NewEngine();
        for (var row = 36; row <= 39; row++) engine.Board[1, row] = PieceKind.J;

        engine.DebugSetPiece(PieceKind.I, Rotation.R, -2, 36, lastActionWasRotation: true);
        engine.DebugLock();

        var result = engine.LastLock!;
        Assert(result.Spin == SpinKind.None, $"敞口竖井里不该判 Spin，实际 {result.Spin}");
        Assert(result.GainedScore == 0, "没有特殊消行就不该加分");
    }


    private static void TestComboAndB2b()
    {
        var engine = NewEngine();

        // 先在场地里留一块，避免全清干扰 B2B 判定。
        engine.Board[9, 30] = PieceKind.S;

        FillQuadGap(engine);
        engine.DebugSetPiece(PieceKind.I, Rotation.R, -2, 36, false);
        engine.DebugLock();
        var first = engine.LastLock!;
        Assert(first.Lines == 4, "第一次应消 4 行");
        Assert(first.GainedScore == 800, $"首个 Quad 应得 800 分，实际 {first.GainedScore}");
        Assert(first.B2b == 1, $"首次困难消行 B2B 计数应为 1，实际 {first.B2b}");
        Assert(engine.B2bDisplay == 0, "首次困难消行不显示 B2B");

        FillQuadGap(engine);
        engine.DebugSetPiece(PieceKind.I, Rotation.R, -2, 36, false);
        engine.DebugLock();
        var second = engine.LastLock!;
        Assert(second.B2b == 2, $"第二次困难消行 B2B 计数应为 2，实际 {second.B2b}");
        Assert(engine.B2bDisplay == 1, $"应显示 B2B x1，实际 x{engine.B2bDisplay}");
        // 800 x 1.5 = 1200，连击 1 x 50 = 50
        Assert(second.GainedScore == 1250, $"B2B Quad + Combo 应得 1250 分，实际 {second.GainedScore}");
    }

    private static void TestAllClearBonus()
    {
        var engine = NewEngine();
        FillQuadGap(engine);
        engine.DebugSetPiece(PieceKind.I, Rotation.R, -2, 36, false);
        engine.DebugLock();

        var result = engine.LastLock!;
        Assert(result.AllClear, "应判定为全清");
        Assert(result.GainedScore == 800 + 3500, $"Quad + All Clear 应得 4300 分，实际 {result.GainedScore}");
        Assert(result.B2b == 3, $"全清额外 +2 B2B，首次困难消行后应为 3，实际 {result.B2b}");
    }

    private static void TestFortyLinesCompletion()
    {
        var engine = NewEngine(b => b.RequiredLines = 40);
        var rounds = 0;

        while (engine.State == PlayState.Playing && rounds < 20)
        {
            FillQuadGap(engine);
            engine.DebugSetPiece(PieceKind.I, Rotation.R, -2, 36, false);
            engine.DebugLock();
            rounds++;
        }

        Assert(rounds == 10, $"40 行应由 10 次四行消完成，实际 {rounds} 次");
        Assert(engine.Lines == 40, $"累计行数应为 40，实际 {engine.Lines}");
        Assert(engine.State == PlayState.Finished, $"达到 40 行后应结束，实际 {engine.State}");
        Assert(engine.LinesRemaining == 0, "剩余行数应为 0");
    }

    // ---------------------------------------------------------------- 出块

    private static void TestHold()
    {
        var engine = NewEngine();
        var current = engine.CurrentPiece!.Value.Kind;
        var upcoming = engine.NextQueue[0];

        engine.Press(GameAction.Hold);
        Assert(engine.HoldPiece == current, "首次 Hold 应把当前方块存进去");
        Assert(engine.CurrentPiece!.Value.Kind == upcoming, "首次 Hold 后应出队列里的下一块");

        var held = engine.HoldPiece;
        var nowCurrent = engine.CurrentPiece!.Value.Kind;
        engine.Press(GameAction.Hold);
        Assert(engine.HoldPiece == held && engine.CurrentPiece!.Value.Kind == nowCurrent,
            "同一块不能连续 Hold 两次");
    }

    private static void TestUndoRedo()
    {
        var engine = NewEngine(mode: GameMode.Zen);

        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 38, false);
        engine.Update(600); // 落地锁定
        Assert(engine.Score > 0 || engine.PiecesPlaced == 1, "先落一块");
        var scoreAfter = engine.Score;
        var pieces = engine.PiecesPlaced;
        var boardFilled = engine.Board[4, 38] is not null;

        Assert(engine.CanUndo, "Zen 模式落块后应可撤销");
        Assert(engine.Undo(), "撤销应成功");
        Assert(engine.Score == 0, "撤销后分数应回到落块前");
        Assert(engine.PiecesPlaced == 0, $"撤销后块数应回到 0，实际 {engine.PiecesPlaced}");
        Assert(engine.Board[4, 38] is null, "撤销后场地应清空");
        Assert(engine.CurrentPiece?.Kind == PieceKind.O, "撤销后应恢复刚刚那一块");
        Assert(engine.CurrentPiece!.Value.Y == Pieces.SpawnY(PieceKind.O), "撤销后方块应回到生成行");
        Assert(boardFilled, "落块时场地应被填上");

        engine.Update(60);
        Assert(engine.Board[4, 38] is null, "撤销后不应立刻重新锁定");

        Assert(engine.CanRedo, "撤销后应可重做");
        Assert(engine.Redo(), "重做应成功");
        Assert(engine.Score == scoreAfter && engine.PiecesPlaced == pieces, "重做应恢复落块后的状态");
        Assert(engine.Board[4, 38] is not null, "重做后场地应恢复");
    }

    /// <summary>撤销 → 移动 → 再撤销：不应出现场地与方块错位。</summary>
    /// <summary>把引擎的可观测状态压成一行字符串，方便逐字段比对。</summary>
    private static string StateKey(GameEngine engine)
    {
        var piece = engine.CurrentPiece;
        return string.Join("|",
            Convert.ToHexString(engine.Board.Snapshot()),
            piece?.Kind.ToString() ?? "-",
            piece?.Rotation.ToString() ?? "-",
            piece?.X.ToString() ?? "-",
            piece?.Y.ToString() ?? "-",
            engine.Score.ToString(),
            engine.Lines.ToString(),
            engine.PiecesPlaced.ToString(),
            string.Join(",", engine.NextQueue),
            engine.HoldPiece?.ToString() ?? "-");
    }

    /// <summary>随机压测：撤销/重做/移动/旋转/硬降混着来，任何时刻方块都不能嵌进场地。</summary>
    private static void TestUndoFuzz()
    {
        var engine = NewEngine(b => { b.Mode = GameMode.Zen; b.GravityMsPerCell = 100_000; });
        var random = new Random(20240607);
        var log = new List<string>();
        var cellCheck = true;   // 一旦顶出清场，块数与格子数就对不上了，后面不再校验

        for (var step = 0; step < 800; step++)
        {
            var roll = random.Next(100);
            string action;

            if (roll < 35)
            {
                action = "harddrop";
                engine.Press(GameAction.HardDrop);
                engine.Release(GameAction.HardDrop);
            }
            else if (roll < 55)
            {
                action = random.Next(2) == 0 ? "left" : "right";
                var dir = action == "left" ? GameAction.MoveLeft : GameAction.MoveRight;
                engine.Press(dir);
                engine.Update(random.Next(1, 80));
                engine.Release(dir);
            }
            else if (roll < 65)
            {
                action = "rotate";
                engine.Press(GameAction.RotateCW);
                engine.Release(GameAction.RotateCW);
            }
            else if (roll < 90)
            {
                action = "undo";
                engine.Undo();
            }
            else
            {
                action = "redo";
                engine.Redo();
            }

            engine.Update(random.Next(1, 20));
            log.Add($"{step}:{action}");

            var overlap = engine.CurrentCells
                .Where(c => engine.Board.IsInside(c.X, c.Y) && engine.Board[c.X, c.Y] is not null)
                .ToArray();

            Assert(overlap.Length == 0,
                $"第 {step} 步（{string.Join(" ", log.TakeLast(6))}）方块嵌进了场地，重叠格数 {overlap.Length}");

            // 场上的格子数必须严格对得上：4 × 块数 − 10 × 消行数（撤销/重做都不能多块少块）。
            if (cellCheck)
            {
                var expected = 4 * engine.PiecesPlaced - 10 * engine.Lines;
                var filled = engine.Board.Snapshot().Count(c => c != 0);
                if (filled < expected && filled == 0)
                {
                    cellCheck = false;   // 顶出清场了，之后的块数不再代表场上格子
                }
                else
                {
                    Assert(filled == expected,
                        $"第 {step} 步（{string.Join(" ", log.TakeLast(6))}）场上 {filled} 格，应有 {expected} 格");
                }
            }

            // 撤销 / 重做必须严格互逆：undo 再 redo 之后，状态要和原来逐字节一致。
            if (step % 7 == 0 && engine.CanUndo)
            {
                var before = StateKey(engine);
                Assert(engine.Undo(), $"第 {step} 步撤销应成功");
                Assert(engine.Redo(), $"第 {step} 步重做应成功");
                var after = StateKey(engine);
                Assert(before == after,
                    $"第 {step} 步（{string.Join(" ", log.TakeLast(6))}）撤销再重做后状态不一致\n  之前 {before}\n  之后 {after}");
            }
        }
    }

    private static void TestUndoAfterMove()
    {
        var engine = NewEngine(b => { b.Mode = GameMode.Zen; b.GravityMsPerCell = 100_000; });
        engine.Update(5);

        for (var i = 0; i < 2; i++)
        {
            engine.Press(GameAction.HardDrop);
            engine.Release(GameAction.HardDrop);
            engine.Update(20);
        }

        Assert(engine.PiecesPlaced == 2, $"先落下 2 块，实际 {engine.PiecesPlaced}");
        Assert(engine.Undo(), "第一次撤销应成功");
        Assert(engine.Board.Snapshot().Count(c => c != 0) == 4,
            $"撤销一次后场地应剩 4 格，实际 {engine.Board.Snapshot().Count(c => c != 0)}");

        var before = engine.CurrentPiece!.Value.X;
        engine.Press(GameAction.MoveRight);
        engine.Update(20);
        engine.Release(GameAction.MoveRight);
        Assert(engine.CurrentPiece!.Value.X == before + 1, "撤销后应还能移动");

        Assert(engine.Undo(), "第二次撤销应成功");
        Assert(engine.Board.Snapshot().All(c => c == 0),
            $"撤销到底后场地应清空，实际剩 {engine.Board.Snapshot().Count(c => c != 0)} 格");
        Assert(engine.PiecesPlaced == 0, $"撤销到底后块数应为 0，实际 {engine.PiecesPlaced}");
        Assert(engine.Score == 0, $"撤销到底后分数应为 0，实际 {engine.Score}");
    }

    private static void TestUndoMultiStep()
    {
        var engine = NewEngine(mode: GameMode.Zen);
        engine.Update(5);

        for (var i = 0; i < 4; i++)
        {
            engine.Press(GameAction.HardDrop);
            engine.Update(20);
        }

        Assert(engine.PiecesPlaced == 4, $"应先落下 4 块，实际 {engine.PiecesPlaced}");
        var scoreAfter = engine.Score;
        var queueAfter = engine.NextQueue.ToArray();

        for (var i = 0; i < 4; i++)
            Assert(engine.Undo(), $"第 {i + 1} 次撤销应成功");

        Assert(engine.PiecesPlaced == 0, $"撤销 4 次后块数应为 0，实际 {engine.PiecesPlaced}");
        Assert(engine.Score == 0, $"撤销 4 次后分数应为 0，实际 {engine.Score}");
        Assert(engine.ElapsedMs <= 20, $"撤销 4 次后计时应基本回到开局，实际 {engine.ElapsedMs}");
        Assert(engine.Board.Snapshot().All(c => c == 0), "撤销 4 次后场地应完全清空");
        Assert(!engine.CanUndo, "撤销到底后不应还能撤销");

        for (var i = 0; i < 4; i++)
            Assert(engine.Redo(), $"第 {i + 1} 次重做应成功");

        Assert(engine.PiecesPlaced == 4, $"重做后块数应回到 4，实际 {engine.PiecesPlaced}");
        Assert(engine.Score == scoreAfter, $"重做后分数应回到 {scoreAfter}，实际 {engine.Score}");
        Assert(engine.NextQueue.SequenceEqual(queueAfter), "重做后队列应与撤销前一致");
    }

    private static void TestLockProgressFollowsLockTimer()
    {
        var engine = NewEngine(b => b.LockDelayMs = 400, GameMode.Zen);

        // 悬空时不该有进度（还在天上，谈不上"要锁了"）。
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, Board.VisibleTopRow + 2, false);
        Assert(engine.LockProgress <= 0.001, "方块还在空中时锁定进度应为 0");
        Assert(!engine.IsLockPending, "方块还在空中时不应处于待锁定状态");

        // 贴地：等一半锁定延迟，进度应该在一半附近。
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, Board.TotalRows - 2, false);
        engine.Update(200);
        Assert(engine.LockProgress > 0.45 && engine.LockProgress < 0.56,
            $"锁定进度应约等于 0.5，实际 {engine.LockProgress:0.000}");
        Assert(engine.CurrentPiece is not null, "锁定延迟没走完不应该固定");

        // 落地后左右移动会刷新锁定时间：进度必须掉回 0，暗色也跟着退回去。
        engine.Press(GameAction.MoveLeft);
        Assert(engine.LockProgress <= 0.001, $"移动刷新锁定时间后进度应归零，实际 {engine.LockProgress:0.000}");
        engine.Update(400);
        Assert(engine.CurrentPiece is not null || engine.LockProgress <= 1,
            "刷新后重新计时的进度不应越界");
    }

    /// <summary>
    /// Zen 关掉自动固定：贴地、软降、放很久都不该锁，只有硬降才固定。
    /// </summary>
    private static void TestAutoLockOffOnlyHardDropLocks()
    {
        var engine = NewEngine(b => b.AutoLock = false, GameMode.Zen);
        engine.DebugPlace(PieceKind.O, Rotation.Zero, 4, Board.TotalRows - 2);
        Assert(engine.DebugGrounded, "O 应该已经贴地");

        var placedBefore = engine.PiecesPlaced;

        // 贴地后一直等：正常规则 500ms 就锁了，关掉之后多久都不锁。
        engine.Update(5000);
        Assert(engine.CurrentPiece is not null, "关掉自动固定后不该自动锁");
        Assert(engine.PiecesPlaced == placedBefore, "不该记一块已放下");
        Assert(!engine.IsLockPending, "不该在跑锁定计时");
        Assert(engine.LockProgress <= 0.001, "没有锁定计时，进度应为 0（也就不会变暗）");

        // 贴着地反复左右移动 + 旋转，把重置次数刷爆也不该锁。
        for (var i = 0; i < 30; i++)
        {
            engine.Press(i % 2 == 0 ? GameAction.MoveLeft : GameAction.MoveRight);
            engine.Press(GameAction.RotateCW);
            engine.Update(16);
        }

        Assert(engine.CurrentPiece is not null, "重置次数用完也不该锁（摆盘用）");

        // 硬降才固定。
        engine.Press(GameAction.HardDrop);
        Assert(engine.PiecesPlaced == placedBefore + 1, "硬降应该立刻固定这一块");
    }

    private static void TestAutoLockOnStillLocks()
    {
        var engine = NewEngine(b => b.AutoLock = true, GameMode.Zen);
        engine.DebugPlace(PieceKind.O, Rotation.Zero, 4, Board.TotalRows - 2);

        var placedBefore = engine.PiecesPlaced;
        engine.Update(600);
        Assert(engine.PiecesPlaced == placedBefore + 1, "开着自动固定时，贴地 500ms 就该锁");
    }

    /// <summary>Zen 手绘：左键铺单格垃圾、右键擦，画满一行在收笔时整行消除。</summary>
    private static void TestZenPaintAndErase()
    {
        var engine = NewEngine(b => b.AutoLock = true, GameMode.Zen);
        var bottom = Board.TotalRows - 1;

        engine.ZenBeginEdit();
        Assert(engine.ZenPaint(0, bottom), "空格子应该能画上");
        Assert(!engine.ZenPaint(0, bottom), "已经占了的格子不该再画");
        Assert(engine.Board[0, bottom] is not null, "画上去之后应该有方块");
        Assert(engine.Board.IsGarbage(0, bottom), "手绘的格子应该是垃圾色（灰的）");

        Assert(engine.ZenErase(0, bottom), "右键应该能擦掉");
        Assert(engine.Board[0, bottom] is null, "擦完应该空了");
        Assert(!engine.ZenErase(0, bottom), "空格子擦不动");

        // 缓冲区（看不见的地方）不给画。
        Assert(!engine.ZenPaint(3, Board.VisibleTopRow - 1), "可见区之上不该能画");
    }

    /// <summary>
    /// 擦掉格子必须连垃圾标记一起清掉。回归用例：以前只把格子设成 null，
    /// "这是垃圾"的标记留在那儿，渲染时那条垃圾高光线会横在空行上，看起来像白色残留。
    /// </summary>
    private static void TestZenEraseClearsGarbageFlag()
    {
        var engine = NewEngine(b => b.AutoLock = true, GameMode.Zen);
        var row = Board.TotalRows - 1;

        engine.ZenBeginEdit();
        Assert(engine.ZenPaint(2, row), "空格子应该能画上");
        Assert(engine.Board.IsGarbage(2, row), "画上去的应该是垃圾格");

        Assert(engine.ZenErase(2, row), "右键应该能擦掉");
        Assert(engine.Board[2, row] is null, "擦完格子应该空了");
        Assert(!engine.Board.IsGarbage(2, row), "擦完垃圾标记也必须清掉，否则空行上会留高光线");
        Assert(!engine.Board.IsGarbageBlock(2, row), "空格子不该算垃圾块");

        // 直接写 indexer 也是一样：设成 null 就顺手把标记清掉。
        engine.Board[5, row] = PieceKind.T;
        engine.Board.MarkGarbage(5, row);
        Assert(engine.Board.IsGarbageBlock(5, row), "有方块 + 标记才算垃圾块");
        engine.Board[5, row] = null;
        Assert(!engine.Board.IsGarbage(5, row), "清空格子时标记应自动清掉");
    }

    private static void TestZenFullRowClearsOnFinish()
    {
        var engine = NewEngine(b => b.AutoLock = true, GameMode.Zen);
        var bottom = Board.TotalRows - 1;

        engine.ZenBeginEdit();
        for (var x = 0; x < Board.Width - 1; x++) engine.ZenPaint(x, bottom);

        Assert(engine.ZenFinishEdit() == 0, "没画满就不该消行");

        engine.ZenBeginEdit();
        engine.ZenPaint(Board.Width - 1, bottom);
        Assert(engine.ZenFinishEdit() == 1, "画满一行，收笔时应该整行消掉");
        Assert(engine.Board[0, bottom] is null, "消完之后那一行应该空了");
        Assert(engine.LastZenClearedRows.Length == 1, "应该记下消掉的那一行");
    }

    /// <summary>手绘要跳过活动方块占着的格子，否则方块会和场地重叠、转起来卡住。</summary>
    private static void TestZenPaintSkipsActivePiece()
    {
        var engine = NewEngine(b => b.AutoLock = true, GameMode.Zen);
        engine.DebugPlace(PieceKind.O, Rotation.Zero, 4, Board.VisibleTopRow + 2);

        var cells = engine.CurrentCells;
        foreach (var (x, y) in cells)
            Assert(!engine.ZenPaint(x, y), "活动方块占着的格子不该能画");
    }

    private static void TestZenTopsOutImmediately()
    {
        var engine = NewEngine(mode: GameMode.Zen);

        // 中间四列堆到顶（连着生成区一起堵住），生成位被占。
        for (var row = Board.VisibleTopRow - 3; row < Board.TotalRows; row++)
            engine.Board.Fill(new[] { (3, row), (4, row), (5, row), (6, row) }, PieceKind.I);

        engine.DebugSetPiece(PieceKind.I, Rotation.Zero, 0, Board.VisibleTopRow, false);
        engine.DebugLock();

        Assert(engine.Board.IsEmpty, "Zen 顶出应立即清空场地，而不是把方块顶进缓冲区继续堆");
        Assert(engine.CurrentPiece is not null, "清场后应继续出块");
    }

    private static void TestUndoOnlyInZen()
    {
        var engine = NewEngine();
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 38, false);
        engine.Update(600);
        Assert(!engine.CanUndo, "40L 不应允许撤销");
        Assert(!engine.Undo(), "40L 撤销应被拒绝");
    }

    private static void TestPressDuringCountdown()
    {
        var engine = NewEngine(tweak: b => b.ReadyMs = 700);
        var startX = engine.CurrentPiece!.Value.X;

        engine.Press(GameAction.MoveRight);
        engine.Update(5);
        Assert(engine.CurrentPiece!.Value.X == startX, "倒计时期间按键不应立刻移动方块");
        Assert(engine.State == PlayState.Ready, "此时应还在倒计时");

        engine.Update(700);
        Assert(engine.State == PlayState.Playing, "倒计时结束应进入 Playing");
        Assert(engine.CurrentPiece!.Value.X == startX + 1,
            $"开局那一帧应补上倒计时里按住的右键，实际 {engine.CurrentPiece.Value.X}（起点 {startX}）");
    }

    private static void TestReleaseDuringCountdown()
    {
        var engine = NewEngine(tweak: b => b.ReadyMs = 700);
        var startX = engine.CurrentPiece!.Value.X;

        engine.Press(GameAction.MoveLeft);
        engine.Release(GameAction.MoveLeft);
        engine.Update(700);

        Assert(engine.CurrentPiece!.Value.X == startX, "倒计时结束前松开了的键不应生效");
    }

    /// <summary>重力关掉（&gt;1000）时方块不自动下落，但软降照常可用。</summary>
    private static void TestGravityDisabled()
    {
        var engine = NewEngine(b => { b.Mode = GameMode.Zen; b.GravityMsPerCell = 100_000; });
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 20, false);

        var startY = engine.CurrentPiece?.Y;
        for (var i = 0; i < 2000; i++) engine.Update(1);
        Assert(engine.CurrentPiece?.Y == startY, "关掉重力后方块应在原地不动");

        engine.Press(GameAction.SoftDrop);
        for (var i = 0; i < 200; i++) engine.Update(1);
        engine.Release(GameAction.SoftDrop);
        Assert(engine.CurrentPiece?.Y > startY, "关掉重力后软降仍应能下落");
    }

    private static void TestGhost()
    {
        var engine = NewEngine();
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, 20, false);
        var ghost = engine.GhostCells;
        Assert(ghost.Length == 4, "幽灵块应有 4 格");
        Assert(ghost.All(c => c.Y >= 38), "O 的落点应在 38/39 行");
        Assert(ghost.All(c => c.X is 4 or 5), "O 的落点列应为 4/5");
    }
}
