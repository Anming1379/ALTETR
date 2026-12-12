using Astetrisk.Core;
using Astetrisk.Core.Ai;

namespace Astetrisk.Tests;

internal static partial class Program
{
    // ---------------------------------------------------------------- 垃圾队列

    private static void TestGarbageQueueBasic()
    {
        var queue = new GarbageQueue(GarbageQueue.DefaultDelayPieces);

        Assert(queue.Pending == 0, "空队列应该没有待落垃圾");

        queue.Send(3);
        Assert(queue.Pending == 3, $"收到 3 行后待落应为 3，实际 {queue.Pending}");
        Assert(queue.PiecesRemaining == GarbageQueue.DefaultDelayPieces,
            $"刚收到时应该还要再放 {GarbageQueue.DefaultDelayPieces} 块");

        // 两个门槛：时间（TETR.IO 的 windup 2000ms）和方块数（2 块），都满足才落。
        Assert(queue.WaitRemaining == GarbageQueue.DefaultDelayMs,
            $"刚收到时应还剩 {GarbageQueue.DefaultDelayMs}ms");

        // 只放块、时间没到：还是不落。
        Assert(queue.OnPiecePlaced() == 0, "放到第 1 块还不该落下");
        Assert(queue.OnPiecePlaced() == 0, "时间没到，放到第 2 块也不该落下");
        Assert(queue.Pending == 3, "还没到时候，待落仍是 3 行");

        // 只走时间、方块数没到：也不落。
        Assert(queue.Update(GarbageQueue.DefaultDelayMs / 2) == 0, "时间只过一半，不该落下");
        Assert(queue.Update(GarbageQueue.DefaultDelayMs) == 3, "时间到了才落下 3 行");
        Assert(queue.Pending == 0, "落下之后队列应清空");
        Assert(!queue.IsDanger, "空队列不该是危险状态");

        // 队列空的时候再放块，什么都不该发生。
        Assert(queue.OnPiecePlaced() == 0, "空队列放块应返回 0");
    }

    private static void TestGarbageQueueLineClearDelay()
    {
        var queue = new GarbageQueue(GarbageQueue.DefaultDelayPieces);
        queue.Send(3);
        queue.Update(GarbageQueue.DefaultDelayMs); // 时间门槛先满足

        // 消行的那一块不推进垃圾：扣 1 块又补 1 块，仍然要等 2 块。
        Assert(queue.OnPiecePlaced(clearedLine: true) == 0, "消行的那一块不该让垃圾落下");
        Assert(queue.PiecesRemaining == GarbageQueue.DefaultDelayPieces,
            $"消行后仍要等 {GarbageQueue.DefaultDelayPieces} 块，实际 {queue.PiecesRemaining}");
        Assert(queue.Pending == 3, "没有攻击抵消时，待落垃圾行数不变");

        // 再放两块（都不消行）才落：比平时正好晚一块。
        Assert(queue.OnPiecePlaced() == 0, "消行后再放第 1 块还不落");
        Assert(queue.PiecesRemaining == 1, $"消行后第 1 块应剩 1 块，实际 {queue.PiecesRemaining}");
        Assert(queue.OnPiecePlaced() == 3, "第 2 块才落下 3 行");
        Assert(queue.Pending == 0, "落下后队列清空");

        // 普通垃圾被消行推迟后 PiecesTotal 也会 +1，不能被误判成 Windup。
        var normal = new GarbageQueue(GarbageQueue.DefaultDelayPieces);
        normal.Send(3);
        normal.Send(3);
        normal.OnPiecePlaced(clearedLine: true);
        Assert(!normal.IsWindup, "普通垃圾因消行加一块后不应被误判成 Windup");
    }

    private static void TestGarbageQueueCancel()
    {
        var queue = new GarbageQueue(GarbageQueue.DefaultDelayPieces);

        queue.Send(4);
        Assert(queue.Cancel(2) == 2, "应抵消 2 行");
        Assert(queue.Pending == 2, $"抵消后应剩 2 行，实际 {queue.Pending}");

        Assert(queue.Cancel(5) == 2, "抵消超过待落时只吃到 2 行");
        Assert(queue.Pending == 0, "全抵消后队列应清空");
        Assert(queue.Cancel(3) == 0, "空队列抵消应返回 0");
        Assert(queue.OnPiecePlaced() == 0, "抵消光了就不该再落下");
    }

    private static void TestGarbageQueueWindup()
    {
        var queue = new GarbageQueue(500);

        // 9 行触发 Windup：4 + 4 + 1，第一段等 3 块，之后每段等 2 块。
        queue.Send(9);
        Assert(queue.Pending == 9, $"Windup 只是拆段，总数仍是 9，实际 {queue.Pending}");
        Assert(queue.Segments.Length == 3, $"9 行应拆成 3 段，实际 {queue.Segments.Length} 段");
        Assert(string.Join(",", queue.Segments) == "4,4,1", $"分段应为 4,4,1，实际 {string.Join(",", queue.Segments)}");
        Assert(queue.PiecesRemaining == GarbageQueue.WindupFirstDelayPieces,
            $"第一段应该等 {GarbageQueue.WindupFirstDelayPieces} 块");
        Assert(queue.IsWindup, "9 行的第一段应该标记为 Windup");

        // 每一段都要同时满足：再等 N 块 + 时间到。
        Assert(queue.OnPiecePlaced() == 0, "第 1 块还不落");
        Assert(queue.OnPiecePlaced() == 0, "第 2 块还不落");
        Assert(queue.OnPiecePlaced() == 0, "时间没到，第 3 块也不落");
        Assert(queue.Update(GarbageQueue.DefaultDelayMs) == 4, "时间到了才落下第一段 4 行");

        Assert(queue.OnPiecePlaced() == 0, "第二段要再等 2 块");
        Assert(queue.OnPiecePlaced() == 0, "第二段还要等时间");
        Assert(queue.Update(GarbageQueue.DefaultDelayMs + GarbageQueue.WindupExtraDelayMs) == 4,
            "再放 2 块且时间到了才落下第二段 4 行");

        Assert(queue.OnPiecePlaced() == 0, "最后一段也要等 2 块");
        Assert(queue.OnPiecePlaced() == 0, "最后一段还要等时间");
        Assert(queue.Update(GarbageQueue.DefaultDelayMs + 2 * GarbageQueue.WindupExtraDelayMs) == 1,
            "最后落下剩余 1 行");
        Assert(queue.Pending == 0, "全部落完后队列应清空");
    }

    private static void TestGarbageQueueWindupCap()
    {
        var queue = new GarbageQueue(GarbageQueue.DefaultDelayPieces);

        // 21 行：TETR.IO 是 4 段 x 4 行，超出的 5 行直接丢掉（单次攻击容量上限 16 行）
        queue.Send(21);
        Assert(string.Join(",", queue.Segments) == "4,4,4,4",
            $"21 行应拆成 4,4,4,4，实际 {string.Join(",", queue.Segments)}");
        Assert(queue.Pending == GarbageQueue.MaxAttackLines,
            $"单次攻击最多 {GarbageQueue.MaxAttackLines} 行，实际 {queue.Pending}");
    }

    private static void TestGarbageHoles()
    {
        var random = new Random(7);

        var clean = GarbageQueue.HolesFor(3, random);
        Assert(clean.All(h => h == clean[0]), "3 行以下的垃圾应该用同一个洞");
        Assert(clean[0] >= 0 && clean[0] < Board.Width, "洞的位置应在场地内");

        var messy = GarbageQueue.HolesFor(12, random);
        Assert(messy.Length == 12, "行数应与请求一致");
        Assert(messy.All(h => h >= 0 && h < Board.Width), "洞的位置都应在场地内");
    }

    // ---------------------------------------------------------------- 场地垃圾

    /// <summary>单消（攻击 0）：即使没抵消任何垃圾，也要把垃圾推迟一块。</summary>
    private static void TestVersusLineClearDelaysGarbage()
    {
        var engine = NewEngine(mode: GameMode.Versus);
        engine.ReceiveGarbage(3);
        Assert(engine.GarbagePiecesRemaining == GarbageQueue.DefaultDelayPieces,
            $"刚收到垃圾时应等 {GarbageQueue.DefaultDelayPieces} 块");

        var last = Board.TotalRows - 1;
        for (var x = 1; x < Board.Width; x++) engine.Board[x, last] = PieceKind.T;

        // O 补上最后一列，消掉 1 行；单消攻击是 0，不会抵消垃圾。
        engine.DebugPlace(PieceKind.O, Rotation.Zero, 0, last - 1);
        engine.DebugForceLock();

        Assert(engine.Lines == 1, $"应该消 1 行，实际 {engine.Lines} 行");
        Assert(engine.PendingGarbage == 3, $"单消不该抵消垃圾，待落应为 3，实际 {engine.PendingGarbage}");
        Assert(engine.GarbagePiecesRemaining == GarbageQueue.DefaultDelayPieces,
            $"消行的那一块不推进垃圾，仍应等 {GarbageQueue.DefaultDelayPieces} 块，实际 {engine.GarbagePiecesRemaining}");
    }

    /// <summary>双消（攻击 1，Opener 下抵消 2）：抵消后剩下的垃圾也要各推迟一块。</summary>
    private static void TestVersusLineClearDelaysRemainingGarbage()
    {
        var engine = NewEngine(mode: GameMode.Versus);
        engine.ReceiveGarbage(4);

        var last = Board.TotalRows - 1;
        for (var x = 2; x < Board.Width; x++)
        {
            engine.Board[x, last] = PieceKind.T;
            engine.Board[x, last - 1] = PieceKind.T;
        }

        // 上面留一块，避免这两行消完后触发 All Clear（All Clear 的 +5 攻击会把垃圾全抵消）。
        engine.Board[5, last - 3] = PieceKind.T;

        engine.DebugPlace(PieceKind.O, Rotation.Zero, 0, last - 1);
        engine.DebugForceLock();

        Assert(engine.Lines == 2, $"应该消 2 行，实际 {engine.Lines} 行");
        // 双消攻击 1，前 14 块是 Opener，抵消翻倍到 2 行：4 -> 2。
        Assert(engine.PendingGarbage == 2, $"Opener 双消应抵消 2 行，待落应为 2，实际 {engine.PendingGarbage}");
        Assert(engine.GarbagePiecesRemaining == GarbageQueue.DefaultDelayPieces,
            $"剩余垃圾也要因消行推迟一块，仍应等 {GarbageQueue.DefaultDelayPieces} 块，实际 {engine.GarbagePiecesRemaining}");
    }

    private static void TestBoardAddGarbage()
    {
        var board = new Board();

        // 先堆两行，确认垃圾是"顶上去"而不是覆盖。
        for (var x = 0; x < Board.Width; x++) board[x, Board.TotalRows - 1] = PieceKind.T;
        for (var x = 0; x < Board.Width; x++) board[x, Board.TotalRows - 2] = PieceKind.T;

        board.AddGarbage(2, new[] { 3, 3 });

        Assert(board[3, Board.TotalRows - 2] is null, "第一行垃圾的洞应该在 x=3");
        Assert(board[3, Board.TotalRows - 1] is null, "第二行垃圾的洞也应在 x=3");
        Assert(board[0, Board.TotalRows - 1] is not null, "垃圾行其它格子应该被填满");
        Assert(board.IsGarbage(0, Board.TotalRows - 1), "垃圾格应被标记");
        Assert(!board.IsGarbage(3, Board.TotalRows - 1), "洞不算垃圾格");
        Assert(board[0, Board.TotalRows - 3] == PieceKind.T, "原来的两行应被顶上去");
        Assert(board[0, Board.TotalRows - 4] == PieceKind.T, "原来的两行都应上移");

        // 快照要带上垃圾标记（撤销时才能正确还原）。
        var snapshot = board.Snapshot();
        var restored = new Board();
        restored.Restore(snapshot);
        Assert(restored.IsGarbage(0, Board.TotalRows - 1), "快照应保留垃圾标记");
        Assert(!restored.IsGarbage(3, Board.TotalRows - 1), "快照应保留空洞");
        Assert(restored[0, Board.TotalRows - 3] == PieceKind.T, "快照应保留原来的方块");
    }

    // ---------------------------------------------------------------- 攻击表

    private static LockResult MakeLock(int lines, SpinKind spin = SpinKind.None, bool allClear = false,
        int combo = 0, int b2b = 0, bool difficult = false) =>
        new(PieceKind.T, lines, spin, allClear, combo, b2b, 0, difficult, Array.Empty<int>());

    private static void TestAttackTable()
    {
        Assert(Attack.Base(SpinKind.None, 1) == 0, "单消不送行");
        Assert(Attack.Base(SpinKind.None, 2) == 1, "双消送 1 行");
        Assert(Attack.Base(SpinKind.None, 3) == 2, "三消送 2 行");
        Assert(Attack.Base(SpinKind.None, 4) == 4, "四消送 4 行");
        Assert(Attack.Base(SpinKind.Full, 1) == 2, "T-Spin 单消送 2 行");
        Assert(Attack.Base(SpinKind.Full, 2) == 4, "T-Spin 双消送 4 行");
        Assert(Attack.Base(SpinKind.Full, 3) == 6, "T-Spin 三消送 6 行");
        Assert(Attack.Base(SpinKind.Mini, 1) == 0, "Mini 单消不送行");
        Assert(Attack.Base(SpinKind.Mini, 2) == 1, "Mini 双消送 1 行");
    }

    private static void TestAttackComboMultiplier()
    {
        // Combo 是乘法：base x (1 + 0.25 x combo)，朝 0 取整。
        Assert(Attack.ApplyCombo(1, 0) == 1, "0 连击不放大");
        Assert(Attack.ApplyCombo(1, 1) == 1, $"1 连击的双消 1 x 1.25 = 1.25 取整 1，实际 {Attack.ApplyCombo(1, 1)}");
        Assert(Attack.ApplyCombo(1, 2) == 1, "2 连击的双消 1 x 1.5 = 1.5 取整 1");
        Assert(Attack.ApplyCombo(4, 2) == 6, $"2 连击的四消 4 x 1.5 = 6，实际 {Attack.ApplyCombo(4, 2)}");
        Assert(Attack.ApplyCombo(4, 4) == 8, "4 连击的四消 4 x 2 = 8");

        // 基础攻击为 0 时走对数曲线，2 连击以上才开始有输出。
        Assert(Attack.ApplyCombo(0, 0) == 0, "0 连击的单消不送行");
        Assert(Attack.ApplyCombo(0, 1) == 0, "1 连击也还不送行");
        Assert(Attack.ApplyCombo(0, 2) == 1, $"2 连击时 ln(1 + 2.5) ≈ 1.25 取整 1，实际 {Attack.ApplyCombo(0, 2)}");
    }

    private static void TestAttackAllClear()
    {
        var single = MakeLock(1, allClear: true);
        Assert(Attack.For(single, 0) == Attack.AllClearAttack, $"All Clear 应送 {Attack.AllClearAttack} 行，实际 {Attack.For(single, 0)}");
        Assert(Attack.AllClearAttack == 5, "All Clear 的攻击应是 5 行（Season 2 的值）");
    }

    private static void TestAttackB2bAndGarbageBonus()
    {
        // B2B Charging：链生效期间每次攻击 +1。
        var quadFirst = MakeLock(4, b2b: 1, difficult: true);
        Assert(Attack.For(quadFirst, 0) == 4, $"第一次四消不加成，应为 4，实际 {Attack.For(quadFirst, 0)}");

        var quadSecond = MakeLock(4, b2b: 2, difficult: true);
        Assert(Attack.For(quadSecond, 0) == 5, $"连着的四消应 +1，应为 5，实际 {Attack.For(quadSecond, 0)}");

        // Garbage Special Bonus：四消 / Spin 清掉垃圾行，额外 +1（不吃 Combo 倍率）。
        var quadClearingGarbage = MakeLock(4, b2b: 1, difficult: true);
        Assert(Attack.For(quadClearingGarbage, 1) == 5, "四消清掉垃圾行应 +1");

        var doubleClearingGarbage = MakeLock(2);
        Assert(Attack.For(doubleClearingGarbage, 1) == 1, "普通双消清垃圾不加成");
    }

    // ---------------------------------------------------------------- 引擎对战

    private static GameConfig VersusConfig(int readyMs = 0) => new()
    {
        Mode = GameMode.Versus,
        ReadyMs = readyMs,
        GravityMsPerCell = 100_000,
        Clutch = false,
    };

    private static void TestVersusReceivesGarbage()
    {
        var engine = new GameEngine(VersusConfig(), 1);
        engine.Update(1);

        Assert(engine.PendingGarbage == 0, "开局不该有待落垃圾");

        engine.ReceiveGarbage(3);
        Assert(engine.PendingGarbage == 3, $"收到 3 行后待落应为 3，实际 {engine.PendingGarbage}");
        Assert(engine.GarbageIsDanger == false, "3 行还不算危险");

        // 时间再久也不会自己落下来——延迟是按方块个数算的。
        engine.Update(5000);
        Assert(engine.PendingGarbage == 3, "光等时间不该压垃圾");

        // 放够 DefaultDelayPieces 块才会落。
        for (var i = 1; i < GarbageQueue.DefaultDelayPieces; i++)
        {
            LockBottomPiece(engine);
            Assert(engine.PendingGarbage == 3, "放得还不够，不该压垃圾");
        }

        LockBottomPiece(engine);
        Assert(engine.PendingGarbage == 3, "刚触发滚入时，3 行还挂在待落里（第一行要等一个间隔）");

        engine.Update(GameEngine.GarbageRollMs * 4);
        Assert(engine.PendingGarbage == 0, "滚完之后应该全部压上垃圾");
        Assert(engine.Board.IsGarbage(0, Board.TotalRows - 1) || engine.Board.IsGarbage(1, Board.TotalRows - 1),
            "垃圾行应该带着垃圾标记压进来");

        var events = engine.DrainEvents();
        Assert(events.Any(e => e.Kind == GameEventKind.Garbage && e.Value == 3),
            "应发出 Garbage 事件并带上行数");
    }

    private static void TestVersusGarbageLiftsPiece()
    {
        var engine = new GameEngine(VersusConfig(), 2);
        engine.Update(1);

        for (var x = 0; x < Board.Width; x++) engine.Board[x, Board.TotalRows - 1] = PieceKind.T;
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 3, 30, false);
        var before = engine.CurrentPiece!.Value.Y;

        engine.ReceiveGarbage(2);
        engine.DebugApplyGarbage(2);

        Assert(engine.CurrentPiece is not null, "垃圾压上来不该让方块消失");
        Assert(engine.CurrentPiece!.Value.Y == before - 2,
            $"当前方块应跟着上移 2 行，{before} -> {engine.CurrentPiece.Value.Y}");
    }

    /// <summary>在场地左下角锁一块 T，用来推进"垃圾延迟"的方块计数。</summary>
    private static void LockBottomPiece(GameEngine engine)
    {
        engine.DebugPlace(PieceKind.T, Rotation.Zero, 0, Board.TotalRows - 2);
        engine.DebugForceLock();
    }

    /// <summary>铺一条"只差 x=9 一列就满"的四行井，并在上面留一个孤块避免判成 All Clear。</summary>
    private static void SetupQuadWell(GameEngine engine)
    {
        for (var row = Board.TotalRows - 4; row < Board.TotalRows; row++)
        for (var x = 0; x < Board.Width - 1; x++)
            engine.Board[x, row] = PieceKind.T;

        engine.Board[4, Board.TotalRows - 8] = PieceKind.T;
    }

    /// <summary>用竖 I 填进那条井并锁定。</summary>
    private static void DropVerticalI(GameEngine engine)
    {
        engine.DebugSetPiece(PieceKind.I, Rotation.R, Board.Width - 3, 0, false);
        while (engine.DebugStepDown())
        {
        }

        engine.DebugLock();
    }

    private static void TestVersusSendsAttack()
    {
        var engine = new GameEngine(VersusConfig(), 3);
        engine.Update(1);

        // 填满底部 4 行，只留 x=0 一列，然后用 I 竖着插下去消四行。
        SetupQuadWell(engine);
        DropVerticalI(engine);

        var attack = engine.DrainEvents().FirstOrDefault(e => e.Kind == GameEventKind.Attack);
        Assert(attack.Kind == GameEventKind.Attack, "四消应该发出 Attack 事件");
        Assert(attack.Value == 4, $"四消应送 4 行，实际 {attack.Value}");
    }

    private static void TestVersusCancelsFirst()
    {
        var engine = new GameEngine(VersusConfig(), 4);
        engine.Update(1);

        engine.DebugSkipOpener();
        engine.ReceiveGarbage(10);
        Assert(engine.PendingGarbage == 10, "先收到 10 行垃圾");

        SetupQuadWell(engine);
        DropVerticalI(engine);

        var events = engine.DrainEvents();
        Assert(!events.Any(e => e.Kind == GameEventKind.Attack), "攻击被完全抵消时不该送给对手");
        Assert(engine.PendingGarbage == 6, $"10 - 4 应剩 6 行待落，实际 {engine.PendingGarbage}");
    }

    private static void TestVersusOpenerPhaseDoublesCancel()
    {
        var engine = new GameEngine(VersusConfig(), 5);
        engine.Update(1);

        Assert(engine.InOpenerPhase, "开局应该处在 Opener Phase");

        engine.ReceiveGarbage(10);

        SetupQuadWell(engine);
        DropVerticalI(engine);

        // 4 行攻击在 Opener Phase 里按 8 行抵消：10 - 8 = 2
        Assert(engine.PendingGarbage == 2, $"Opener Phase 抵消翻倍，应剩 2 行，实际 {engine.PendingGarbage}");
    }

    private static void TestVersusGarbageTopOut()
    {
        var engine = new GameEngine(VersusConfig(), 6);
        engine.Update(1);

        // 堆到只剩最上面两行，再吃一大口垃圾。
        for (var row = Board.VisibleTopRow + 1; row < Board.TotalRows; row++)
        for (var x = 1; x < Board.Width; x++)
            engine.Board[x, row] = PieceKind.T;

        engine.ReceiveGarbage(20);
        engine.DebugApplyGarbage(20);

        var events = engine.DrainEvents();
        Assert(events.Any(e => e.Kind == GameEventKind.GameOver), "被垃圾压到顶部应该判定顶出");
        Assert(engine.State == PlayState.Finished, "顶出后引擎应结束");
    }

    private static void TestVersusSurgeCharge()
    {
        var engine = new GameEngine(VersusConfig(), 7);
        engine.Update(1);

        // 连着做 4 次四消，B2B 到 4 连开始蓄 Surge。
        for (var round = 0; round < 4; round++)
        {
            SetupQuadWell(engine);
            DropVerticalI(engine);
            engine.DrainEvents();
        }

        Assert(engine.B2bDisplay >= 3, $"4 次连续四消后 B2B 显示应 >= 3，实际 {engine.B2bDisplay}");
        Assert(engine.SurgeLines >= 4, $"B2B 到 4 连应开始蓄 Surge（>= 4 行），实际 {engine.SurgeLines}");
    }

    // ---------------------------------------------------------------- 顶出判定

    private static void TestVersusLockOutDoesNotKill()
    {
        var engine = new GameEngine(VersusConfig(), 41);
        engine.Update(1);

        // 把方块锁在可见区之上（第 15/16 行），但避开生成区（3~6 列）。
        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 0, 15, false);
        engine.DebugLock();

        var events = engine.DrainEvents();
        Assert(!events.Any(e => e.Kind == GameEventKind.GameOver),
            "对战里「锁在可见区之上」不该判死（TETR.IO 默认关闭 Lock Out）");
        Assert(engine.State == PlayState.Playing, "锁在可见区之上之后应该还能继续玩");
        Assert(engine.CurrentPiece is not null, "应该正常生成下一个方块");
    }

    private static void TestGarbageFlagsFollowClearRows()
    {
        // 回归：消行时垃圾标记没跟着格子一起下移的话，
        // 玩家自己放的方块会被染成垃圾色（灰色），垃圾反而变成彩色。
        var engine = new GameEngine(VersusConfig(), 61);
        engine.Update(1);

        // 第 39 行整行都是垃圾；第 37 行是一排普通方块（留空 8、9 两列）。
        for (var x = 0; x < Board.Width; x++)
        {
            engine.Board[x, 39] = PieceKind.I;
            engine.Board.MarkGarbage(x, 39);
        }

        for (var x = 0; x < Board.Width - 2; x++)
            engine.Board[x, 37] = PieceKind.T;

        Assert(engine.Board.IsGarbage(0, 39), "第 39 行应该是垃圾");
        Assert(!engine.Board.IsGarbage(0, 37), "第 37 行不该是垃圾");

        // 竖 I 补在最右一列，正好补满第 39 行 -> 只清这一行。
        engine.DebugPlace(PieceKind.I, Rotation.R, Board.Width - 3, 36);
        engine.DebugForceLock();
        engine.DrainEvents();

        // 清掉一行之后，原来的第 37 行（普通方块）落到第 38 行，必须还是"普通"。
        Assert(engine.Board[0, 38] is not null, "第 37 行应该落到了第 38 行");
        Assert(!engine.Board.IsGarbage(0, 38), "普通方块落下来之后不能变成垃圾色");
        Assert(engine.Board[0, 39] is null, "空行落下来还应该是空的");
    }

    private static int CountGarbageRows(GameEngine engine)
    {
        var rows = 0;
        for (var row = 0; row < Board.TotalRows; row++)
        {
            for (var x = 0; x < Board.Width; x++)
            {
                if (!engine.Board.IsGarbage(x, row)) continue;
                rows++;
                break;
            }
        }

        return rows;
    }

    private static void TestVersusGarbageRollsInOneByOne()
    {
        // TETR.IO 默认是一行一行滚进来的，不是整块砸下来。
        var engine = new GameEngine(VersusConfig(), 62);
        engine.Update(1);

        engine.ReceiveGarbage(6);
        LockBottomPiece(engine);
        LockBottomPiece(engine);

        Assert(CountGarbageRows(engine) == 0, "方块数到了但时间没到，还没落");
        engine.DebugAdvanceGarbageTimer(GarbageQueue.DefaultDelayMs);

        Assert(CountGarbageRows(engine) == 0, "触发的那一刻还没落，要等一个间隔");
        Assert(engine.PendingGarbage == 6, $"正在滚入的 6 行也要算进待落里，实际 {engine.PendingGarbage}");

        engine.Update(GameEngine.GarbageRollMs + 1);
        Assert(CountGarbageRows(engine) == 1, $"一个间隔之后滚进 1 行，实际 {CountGarbageRows(engine)}");
        Assert(engine.PendingGarbage == 5, $"还剩 5 行在滚，实际 {engine.PendingGarbage}");

        engine.Update(GameEngine.GarbageRollMs * 10);
        Assert(CountGarbageRows(engine) == 6, $"滚完之后应该 6 行都在，实际 {CountGarbageRows(engine)}");
        Assert(engine.PendingGarbage == 0, "滚完就不该还有待落");

        // 事件：整批一次 Garbage（亮红框/重画警告条），每一行各一次 GarbageLine（出音效）。
        var events = engine.DrainEvents();
        var batches = events.Count(e => e.Kind == GameEventKind.Garbage);
        var lines = events.Count(e => e.Kind == GameEventKind.GarbageLine);
        Assert(batches == 1, $"整批只该报 1 次 Garbage，实际 {batches}");
        Assert(lines == 6, $"压了 6 行就该报 6 次 GarbageLine，实际 {lines}");
    }

    /// <summary>
    /// 手再快也不能让垃圾立刻压下来：延迟主要是**按时间**算的（TETR.IO 的 windup 2000ms），
    /// 方块数只是附加门槛。回归用例：以前只按方块数算，5 PPS 下两块就是 400ms，
    /// 根本来不及反打抵消。
    /// </summary>
    private static void TestGarbageWaitsForTimeEvenIfPiecesAreFast()
    {
        var engine = new GameEngine(VersusConfig(), 66);
        engine.Update(1);

        engine.ReceiveGarbage(5);

        // 连放 6 块（远超 2 块的门槛），但几乎不花时间。
        for (var i = 0; i < 6; i++)
        {
            LockBottomPiece(engine);
            engine.Update(1);
        }

        Assert(CountGarbageRows(engine) == 0, "方块数早就够了，但时间没到就不该压下来");
        Assert(engine.PendingGarbage == 5, $"5 行应该还挂在待落里，实际 {engine.PendingGarbage}");

        // 时间走到一半还是不该落。
        engine.DebugAdvanceGarbageTimer(GarbageQueue.DefaultDelayMs / 2);
        Assert(CountGarbageRows(engine) == 0, "时间只过一半，仍然不该压下来");

        // 走完剩下的一半就开始滚，而且照样逐行进。
        engine.DebugAdvanceGarbageTimer(GarbageQueue.DefaultDelayMs / 2);
        Assert(CountGarbageRows(engine) == 0, "到点那一刻也是先等一个滚入间隔");
        engine.Update(GameEngine.GarbageRollMs * 20);
        Assert(CountGarbageRows(engine) == 5, $"滚完应该压上 5 行，实际 {CountGarbageRows(engine)}");
    }

    private static void TestGarbageRollCanBeCancelled()
    {
        // 垃圾已经开始一行一行滚进来、还没压到场地上的部分，同样要能被抵消。
        var engine = new GameEngine(VersusConfig(), 64);
        engine.Update(1);

        engine.ReceiveGarbage(6);
        LockBottomPiece(engine);
        LockBottomPiece(engine);
        engine.DebugAdvanceGarbageTimer(GarbageQueue.DefaultDelayMs);

        engine.Update(GameEngine.GarbageRollMs + 1);
        Assert(CountGarbageRows(engine) == 1, "先滚进 1 行");
        Assert(engine.PendingGarbage == 5, $"还剩 5 行，实际 {engine.PendingGarbage}");

        var cancelled = engine.CancelGarbage(3);
        Assert(cancelled == 3, $"应该能抵消 3 行，实际 {cancelled}");
        Assert(engine.PendingGarbage == 2, $"抵消后还剩 2 行，实际 {engine.PendingGarbage}");

        engine.Update(GameEngine.GarbageRollMs * 6);
        Assert(CountGarbageRows(engine) == 3, $"只该再落 2 行，总共 3 行，实际 {CountGarbageRows(engine)}");
        Assert(engine.PendingGarbage == 0, "不该有剩");
    }

    private static void TestQuadCancelsRollingGarbage()
    {
        // 端到端：垃圾刚开始滚，这时打四消，剩下的滚入行要被吃干净。
        var engine = new GameEngine(VersusConfig(), 65);
        engine.Update(1);
        engine.DebugSkipOpener();

        engine.ReceiveGarbage(6);
        LockBottomPiece(engine);
        LockBottomPiece(engine);
        engine.DebugAdvanceGarbageTimer(GarbageQueue.DefaultDelayMs);
        engine.Update(GameEngine.GarbageRollMs + 1);   // 已经压了 1 行，剩 5 行在滚
        Assert(engine.PendingGarbage == 5, $"应剩 5 行，实际 {engine.PendingGarbage}");

        // 铺 4 行留一条竖井，竖直 I 补满 → 四消（攻击 4）
        var bottom = Board.TotalRows - 1;
        for (var row = bottom - 3; row <= bottom; row++)
        for (var x = 0; x < Board.Width; x++)
            engine.Board[x, row] = PieceKind.T;

        for (var row = bottom - 3; row <= bottom; row++)
            engine.Board[Board.Width - 1, row] = null;

        engine.DebugPlace(PieceKind.I, Rotation.R, Board.Width - 3, bottom - 3);
        engine.DebugForceLock();

        var events = engine.DrainEvents();
        Assert(events.Any(e => e.Kind == GameEventKind.Attack || e.Kind == GameEventKind.Lock),
            "四消应该产生攻击");
        Assert(engine.PendingGarbage == 0, $"四消应把滚入的 5 行吃掉，实际还剩 {engine.PendingGarbage}");

        engine.Update(GameEngine.GarbageRollMs * 6);
        Assert(engine.PendingGarbage == 0, "不该再有垃圾落下来");
    }

    private static void TestSingleLineComboDealsDamage()
    {
        // TETR.IO 的 Multiplier 连击：base x (1 + 0.25x)；base 为 0 时改用 ln(1 + 1.25x)，
        // 而且要 2 连以上才生效。所以"单消连击"到第 3 次才开始有 1 行输出。
        var engine = new GameEngine(VersusConfig(), 63);
        engine.Update(1);
        engine.DebugSkipOpener();

        var attacks = new List<int>();
        var combos = new List<int>();

        for (var round = 0; round < 7; round++)
        {
            var row = Board.TotalRows - 1 - round;
            for (var x = 0; x < Board.Width; x++) engine.Board[x, row] = PieceKind.T;
            engine.Board[Board.Width - 1, row] = null;
            engine.Board[0, Board.TotalRows - 12] = PieceKind.T; // 留个孤块，避免全清

            engine.DebugPlace(PieceKind.I, Rotation.R, Board.Width - 3, row - 3);
            engine.DebugForceLock();

            var events = engine.DrainEvents();
            var lockEvent = events.First(e => e.Kind == GameEventKind.Lock);
            var attack = events.FirstOrDefault(e => e.Kind == GameEventKind.Attack);

            Assert(lockEvent.Lock!.Lines == 1, $"这一手应该是单消，实际 {lockEvent.Lock.Lines} 行");
            combos.Add(lockEvent.Lock.Combo);
            attacks.Add(attack.Value);
        }

        Assert(string.Join(",", combos) == "0,1,2,3,4,5,6", $"连击数应逐次 +1，实际 {string.Join(",", combos)}");
        Assert(string.Join(",", attacks) == "0,0,1,1,1,1,2",
            $"单消连击的伤害应符合 ln(1+1.25x)，实际 {string.Join(",", attacks)}");
    }

    private static void TestVersusEventsSurviveAFrame()
    {
        // 回归：引擎是 1ms 一步、界面一帧取一次事件。
        // 如果比赛流程每步都清空事件列表，一帧里只有最后一步的事件能活着出去，
        // 表现就是"消行没声音、AI 那边几乎没有音效"。
        var match = new VersusMatch(VersusConfig(), VersusConfig(), 7);

        for (var i = 0; i < 4; i++) match.Update(1);

        for (var row = Board.TotalRows - 4; row < Board.TotalRows; row++)
        for (var x = 0; x < Board.Width - 1; x++)
            match.Player.Board[x, row] = PieceKind.T;

        match.Player.DebugPlace(PieceKind.I, Rotation.R, Board.Width - 3, Board.TotalRows - 4);
        match.Player.DebugForceLock();

        // 模拟一整个渲染帧（16ms）后才去取事件。
        match.Update(16);

        var events = match.DrainPlayerEvents();
        var lockEvent = events.FirstOrDefault(e => e.Kind == GameEventKind.Lock);

        Assert(lockEvent.Lock is not null, $"一帧之后必须还能取到锁定事件，实际拿到 {events.Length} 个事件");
        Assert(lockEvent.Lock!.Lines == 4, $"应该是四消，实际 {lockEvent.Lock.Lines} 行");
        Assert(events.Any(e => e.Kind == GameEventKind.Attack),
            "四消之后应该还有一条把垃圾送给对手的攻击事件");
    }

    private static void TestVersusBlockOutKills()
    {
        var engine = new GameEngine(VersusConfig(), 42);
        engine.Update(1);

        // 把生成区堵死（3~6 列，可见区上方两格 = 第 18/19 行），并且这一手不消行。
        for (var x = 3; x < 7; x++)
        {
            engine.Board[x, Board.VisibleTopRow - 3] = PieceKind.T;
            engine.Board[x, Board.VisibleTopRow - 2] = PieceKind.T;
            engine.Board[x, Board.VisibleTopRow - 1] = PieceKind.T;
        }

        engine.DebugSetPiece(PieceKind.T, Rotation.Zero, 0, 15, false);
        engine.DebugLock();

        var events = engine.DrainEvents();
        Assert(events.Any(e => e.Kind == GameEventKind.GameOver), "生成位被占且没消行应该判死");
        Assert(engine.State == PlayState.Finished, "顶出后引擎应结束");
    }

    private static void TestVersusClutchAfterLineClear()
    {
        var engine = new GameEngine(VersusConfig(), 43);
        engine.Update(1);

        // 铺 4 行，只差最右一列；同时把生成区（3~6 列）堵死。
        for (var row = Board.TotalRows - 4; row < Board.TotalRows; row++)
        for (var x = 0; x < Board.Width - 1; x++)
            engine.Board[x, row] = PieceKind.T;

        for (var x = 3; x < 7; x++)
        {
            engine.Board[x, Board.VisibleTopRow] = PieceKind.T;
            engine.Board[x, Board.VisibleTopRow + 1] = PieceKind.T;
        }

        DropVerticalI(engine);

        var events = engine.DrainEvents();
        Assert(!events.Any(e => e.Kind == GameEventKind.GameOver),
            "消了行之后生成位被占应触发 Clutch Clear，而不是立刻判死");
        Assert(engine.State == PlayState.Playing, "Clutch Clear 之后应继续对局");
    }

    // ---------------------------------------------------------------- 对战流程

    private static void TestVersusMatchRounds()
    {
        var match = new VersusMatch(VersusConfig(), VersusConfig(), 11, winsNeeded: 2);
        match.Update(1);

        Assert(match.RoundNo == 1, "开局是第一局");
        Assert(match.Phase == MatchPhase.Round, "开局应在对局中");

        // 让玩家那边直接顶出，AI 赢下这一局。
        ForceTopOut(match.Player);
        match.Update(16);

        Assert(match.AiWins == 1, $"AI 应赢下 1 局，实际 {match.AiWins}");
        Assert(match.Phase == MatchPhase.RoundOver, "这一局应进入结算");
        Assert(match.LastRoundWinner == 2, "上一局赢家应是 AI");

        match.Update(VersusMatch.RoundOverDelayMs + 16);
        Assert(match.RoundNo == 2, $"应进入第 2 局，实际第 {match.RoundNo} 局");

        ForceTopOut(match.Player);
        match.Update(16);
        Assert(match.AiWins == 2, "AI 应赢下第 2 局");

        match.Update(VersusMatch.RoundOverDelayMs + 16);
        Assert(match.IsOver, "赢够 2 局比赛应结束");
        Assert(match.MatchWinner == 2, "整场赢家应是 AI");
    }

    private static void ForceTopOut(GameEngine engine)
    {
        for (var row = Board.VisibleTopRow; row < Board.TotalRows; row++)
        for (var x = 1; x < Board.Width; x++)
            engine.Board[x, row] = PieceKind.T;

        // 摆一个放不下的方块，锁定后即顶出。
        engine.DebugSetPiece(PieceKind.O, Rotation.Zero, 4, Board.VisibleTopRow - 2, false);
        engine.DebugLock();
    }

    // ---------------------------------------------------------------- AI

    /// <summary>手滑率要真的生效：EASY 打一段时间应该记录到若干次失误。</summary>
    private static void TestBotMistakesHappen()
    {
        var engine = new GameEngine(VersusConfig(), 77);
        var bot = new VersusBot(engine, BotLevel.Easy, 9);
        engine.Update(1);

        for (var i = 0; i < 60_000; i++)
        {
            bot.Update(1);
            engine.Update(1);
            engine.DrainEvents();
            if (engine.State == PlayState.Finished) break;
        }

        Assert(bot.Mistakes > 0, $"EASY 打 60 秒应该手滑过几次，实际 {bot.Mistakes}");
        Assert(bot.Mistakes < bot.PlanCount, "不可能每一手都手滑");
    }

    private static void TestBotPlaysWithinRules()
    {
        foreach (var level in new[] { BotLevel.Easy, BotLevel.Normal, BotLevel.Hard })
        {
            var engine = new GameEngine(VersusConfig(), 21);
            var bot = new VersusBot(engine, level, 3);

            engine.Update(1);

            // 跑 30 秒：AI 应该一直在正常出块、落块，不会卡死也不会崩。
            for (var i = 0; i < 30_000; i += 1)
            {
                bot.Update(1);
                engine.Update(1);
                engine.DrainEvents();
                if (engine.State == PlayState.Finished) break;
            }

            // EASY 现在慢到 0.35 PPS（30 秒约 10 块），门槛按最慢那档给。
            Assert(bot.PlanCount >= 8, $"{level} 的 AI 应该至少规划过 8 个方块，实际 {bot.PlanCount}");
            Assert(engine.PiecesPlaced >= 8, $"{level} 的 AI 应该放下不少方块，实际 {engine.PiecesPlaced}");
            Assert(engine.PiecesPlaced > 0 && engine.PiecesPlaced < 400, "方块数应在合理范围");
        }
    }

    private static void TestBotClearsLines()
    {
        var engine = new GameEngine(VersusConfig(), 22);
        var bot = new VersusBot(engine, BotLevel.Hard, 4);
        engine.Update(1);

        for (var i = 0; i < 90_000; i++)
        {
            bot.Update(1);
            engine.Update(1);
            engine.DrainEvents();
            if (engine.State == PlayState.Finished) break;
        }

        Assert(engine.Lines > 0, $"Hard 的 AI 打了 90 秒至少该消掉几行，实际 {engine.Lines} 行");
    }

    private static void TestBotLevelsAreOrderedByStrength()
    {
        // 三档用的是同一套评价函数，差别在手速 + 手滑概率：
        // 同样时间里快的放得多、消得多，手滑次数少。
        static (int Pieces, int Lines, int Plans) Run(BotLevel level)
        {
            var engine = new GameEngine(VersusConfig(), 31);
            var bot = new VersusBot(engine, level);
            engine.Update(1);

            for (var i = 0; i < 60_000; i++)
            {
                bot.Update(1);
                engine.Update(1);
                engine.DrainEvents();
                if (engine.State == PlayState.Finished) break;
            }

            return (engine.PiecesPlaced, engine.Lines, bot.PlanCount);
        }

        var easy = Run(BotLevel.Easy);
        var normal = Run(BotLevel.Normal);
        var hard = Run(BotLevel.Hard);

        Assert(hard.Pieces > normal.Pieces, $"Hard 应该比 Normal 放得多（{hard.Pieces} vs {normal.Pieces}）");
        Assert(normal.Pieces > easy.Pieces, $"Normal 应该比 Easy 放得多（{normal.Pieces} vs {easy.Pieces}）");
        Assert(hard.Lines > easy.Lines, $"Hard 应该比 Easy 消得多（{hard.Lines} vs {easy.Lines}）");

        // 三档都不能一上来就自己把自己玩死。
        Assert(easy.Plans > 10 && hard.Plans > 50, "AI 应该一直在正常规划落点");

        // 手滑概率单调递减：EASY 最容易看走眼，HARD 基本不失误。
        Assert(new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Easy).MistakeChance >
               new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Normal).MistakeChance,
            "EASY 的手滑概率应该比 NORMAL 高");
        Assert(new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Normal).MistakeChance >
               new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Hard).MistakeChance,
            "NORMAL 的手滑概率应该比 HARD 高");

        // 手速单调递减（想得越久越慢）。
        Assert(new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Easy).ThinkMs >
               new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Normal).ThinkMs,
            "EASY 应该想得比 NORMAL 久");
        Assert(new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Normal).ThinkMs >
               new VersusBot(new GameEngine(VersusConfig(), 1), BotLevel.Hard).ThinkMs,
            "NORMAL 应该想得比 HARD 久");
    }
}
