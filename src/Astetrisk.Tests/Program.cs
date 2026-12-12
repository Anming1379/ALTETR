using Astetrisk.Core;

namespace Astetrisk.Tests;

/// <summary>
/// 控制台断言 harness：零第三方依赖，dotnet run 即跑。
/// </summary>
internal static partial class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args.Contains("demo")) return Demo.Run();
        if (args.Contains("botbench")) return BotBench.Run();

        Section("踢墙表结构");
        TestKickTableShape();
        TestKickTableOrdering();

        Section("SRS / SRS+ 差异");
        TestSrsPlusJlstzMatchesSrs();
        TestSrsPlusISymmetry();

        Section("方块形状");
        TestPieceShapes();

        Section("7-Bag");
        TestSevenBagBalance();
        TestSevenBagDeterminism();

        Section("场地");
        TestBoardClearRows();
        TestBoardMultiRowClear();
        TestBoardSnapshots();

        Section("引擎：锁定与手感");
        TestLockDelay();
        TestSoloClutchNeedsLineClear();
        TestSoloClutchAfterLineClear();
        TestClutchCountResetsOnNormalSpawn();
        TestClutchLabelNames();
        TestGravitySpeed();
        TestMoveResetCap();
        TestDasAndArr();
        TestTapGuardDoesNotSlowDefaults();
        TestTapGuardStopsLowDasSlide();
        TestTapGuardAppliesToInstantArr();
        TestTapGuardCanBeDisabled();
        TestDropScoring();

        Section("引擎：Spin 判定");
        TestTSpinDouble();
        TestSpinDetectedAtRotation();
        TestPlainRotationIsNotSpinAtRotationTime();
        TestBlockedRotationDoesNotCount();
        TestAllMiniNonT();
        TestNoSpinWhenNotRotated();
        TestSpinSurvivesGravity();
        TestNonTSpinCounts();
        TestFlatGroundRotationIsNotSpin();
        TestOpenShaftRotationIsNotSpin();
        TestSpinThenHardDrop();

        Section("引擎：计分链");
        TestComboAndB2b();
        TestAllClearBonus();
        TestFortyLinesCompletion();

        Section("引擎：出块");
        TestHold();
        TestGhost();

        Section("引擎：无重力");
        TestGravityDisabled();

        Section("引擎：开局倒计时输入");
        TestPressDuringCountdown();
        TestReleaseDuringCountdown();

        Section("对战：垃圾队列");
        TestGarbageQueueBasic();
        TestGarbageQueueLineClearDelay();
        TestGarbageQueueCancel();
        TestGarbageQueueWindup();
        TestGarbageQueueWindupCap();
        TestGarbageHoles();

        Section("对战：场地垃圾");
        TestBoardAddGarbage();

        Section("对战：攻击表");
        TestAttackTable();
        TestAttackComboMultiplier();
        TestAttackAllClear();
        TestAttackB2bAndGarbageBonus();

        Section("对战：引擎");
        TestVersusReceivesGarbage();
        TestVersusGarbageLiftsPiece();
        TestVersusLineClearDelaysGarbage();
        TestVersusLineClearDelaysRemainingGarbage();
        TestVersusSendsAttack();
        TestVersusCancelsFirst();
        TestVersusOpenerPhaseDoublesCancel();
        TestVersusGarbageTopOut();
        TestVersusSurgeCharge();

        Section("对战：顶出判定");
        TestGarbageFlagsFollowClearRows();
        TestVersusGarbageRollsInOneByOne();
        TestGarbageWaitsForTimeEvenIfPiecesAreFast();
        TestGarbageRollCanBeCancelled();
        TestQuadCancelsRollingGarbage();
        TestSingleLineComboDealsDamage();
        TestVersusEventsSurviveAFrame();
        TestVersusLockOutDoesNotKill();
        TestVersusBlockOutKills();
        TestVersusClutchAfterLineClear();

        Section("对战：比赛流程");
        TestVersusMatchRounds();

        Section("对战：AI");
        TestBotPlaysWithinRules();
        TestBotClearsLines();
        TestBotLevelsAreOrderedByStrength();
        TestBotMistakesHappen();

        Section("引擎：Zen 撤销");
        TestUndoRedo();
        TestUndoOnlyInZen();
        TestUndoMultiStep();
        TestUndoAfterMove();
        TestUndoFuzz();
        TestZenTopsOutImmediately();
        TestLockProgressFollowsLockTimer();
        TestAutoLockOffOnlyHardDropLocks();
        TestAutoLockOnStillLocks();
        TestZenPaintAndErase();
        TestZenFullRowClearsOnFinish();
        TestZenEraseClearsGarbageFlag();
        TestZenPaintSkipsActivePiece();

        FlushSection();
        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"全部通过：{_passed} 项"
            : $"通过 {_passed} 项，失败 {_failed} 项");

        return _failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- 踢墙表

    private static void TestKickTableShape()
    {
        foreach (var set in KickTables.All)
        {
            foreach (var kind in new[] { PieceKind.T, PieceKind.I, PieceKind.O })
            {
                for (var from = 0; from < 4; from++)
                {
                    for (var to = 0; to < 4; to++)
                    {
                        var kicks = set.Get(kind, (Rotation)from, (Rotation)to);
                        var label = $"{set.Name} {kind} {from}->{to}";

                        if (from == to)
                        {
                            Assert(kicks.Length == 0, $"{label} 自转应为空表");
                            continue;
                        }

                        // 标准 SRS 没有 I 块的 180 度踢墙表，允许为空。
                        var allowsEmpty = set == KickTables.Srs
                                          && kind == PieceKind.I
                                          && from % 2 == to % 2;
                        if (allowsEmpty)
                        {
                            Assert(kicks.Length == 0 || kicks[0] == new Kick(0, 0), $"{label} 可空，或从 (0,0) 开始");
                            continue;
                        }

                        Assert(kicks.Length > 0, $"{label} 不应为空");
                        Assert(kicks.Length > 0 && kicks[0] == new Kick(0, 0), $"{label} 第一次尝试必须是 (0,0)");
                    }
                }
            }
        }
    }

    private static void TestKickTableOrdering()
    {
        // SRS+ 的 J/L/S/T/Z 0->R 官方顺序：(-1,0) 的优先级高于 (1,0)。
        var jlstz = KickTables.SrsPlus.Get(PieceKind.T, Rotation.Zero, Rotation.R);
        Assert(jlstz.Length == 5, "SRS+ T 0->R 应尝试 5 次");
        Assert(jlstz[1] == new Kick(-1, 0), "SRS+ T 0->R 第二次尝试应为 (-1,0)");

        // SRS+ I 块 0->R 首选项是 +x（左表镜像到右侧的结果）。
        var i = KickTables.SrsPlus.Get(PieceKind.I, Rotation.Zero, Rotation.R);
        Assert(i.Length == 5, "SRS+ I 0->R 应尝试 5 次");
        Assert(i[1] == new Kick(1, 0), "SRS+ I 0->R 第二次尝试应为 (1,0)");

        // SRS 的 I 块首选项是 -x。
        var srsI = KickTables.Srs.Get(PieceKind.I, Rotation.Zero, Rotation.R);
        Assert(srsI[1] == new Kick(-2, 0), "SRS I 0->R 第二次尝试应为 (-2,0)");
    }

    private static void TestSrsPlusJlstzMatchesSrs()
    {
        foreach (var kind in new[] { PieceKind.Z, PieceKind.S, PieceKind.T, PieceKind.J, PieceKind.L })
        {
            for (var from = 0; from < 4; from++)
            {
                for (var to = 0; to < 4; to++)
                {
                    var a = KickTables.Srs.Get(kind, (Rotation)from, (Rotation)to);
                    var b = KickTables.SrsPlus.Get(kind, (Rotation)from, (Rotation)to);
                    Assert(a.SequenceEqual(b), $"SRS 与 SRS+ 的 {kind} {from}->{to} 应完全一致");
                }
            }
        }
    }

    private static void TestSrsPlusISymmetry()
    {
        // SRS+ 的 I 表关于 y 轴对称：0->R 与 0->L 的 dx 互为相反数、dy 相同。
        var right = KickTables.SrsPlus.Get(PieceKind.I, Rotation.Zero, Rotation.R);
        var left = KickTables.SrsPlus.Get(PieceKind.I, Rotation.Zero, Rotation.L);
        Assert(right.Length == left.Length, "SRS+ I 0->R 与 0->L 尝试次数应相同");

        for (var n = 0; n < right.Length; n++)
        {
            var mirrored = new Kick(-right[n].Dx, right[n].Dy);
            Assert(left[n] == mirrored,
                $"SRS+ I 0->L 第 {n + 1} 次尝试应为 0->R 的镜像，实际 {left[n]} vs {mirrored}");
        }
    }

    // ---------------------------------------------------------------- 形状

    private static void TestPieceShapes()
    {
        foreach (PieceKind kind in Enum.GetValues<PieceKind>())
        {
            for (var r = 0; r < 4; r++)
            {
                var cells = Pieces.Shape(kind, (Rotation)r);
                Assert(cells.Length == 4, $"{kind} 旋转 {r} 应有 4 格");
                Assert(cells.Distinct().Count() == 4, $"{kind} 旋转 {r} 存在重复格");

                foreach (var (x, y) in cells)
                    Assert(x >= 0 && y >= 0, $"{kind} 旋转 {r} 出现负坐标");
            }
        }

        // 生成位置：所有方块一开始都在可见区**上方三格**（17 / 18），再落进场地。
        foreach (var kind in new[] { PieceKind.J, PieceKind.L, PieceKind.S, PieceKind.T, PieceKind.Z, PieceKind.O })
        {
            var rows = Pieces.Shape(kind, Rotation.Zero).Select(c => c.Y + Pieces.SpawnY(kind)).Distinct().ToArray();
            Assert(rows.SequenceEqual(new[] { 17, 18 }), $"{kind} 生成行应为 17/18，实际 {string.Join(",", rows)}");
        }

        var iRow = Pieces.Shape(PieceKind.I, Rotation.Zero).Select(c => c.Y + Pieces.SpawnY(PieceKind.I)).Distinct().ToArray();
        Assert(iRow.SequenceEqual(new[] { 17 }), $"I 生成行应为 17，实际 {string.Join(",", iRow)}");

        // 整个方块都在可见区之上（最下面一行最多贴到顶边上面那一行）。
        foreach (var kind in Enum.GetValues<PieceKind>())
        {
            var rows = Pieces.Shape(kind, Rotation.Zero)
                .Select(c => c.Y + Pieces.SpawnY(kind))
                .Distinct()
                .ToArray();

            Assert(rows.All(r => r < Board.VisibleTopRow),
                $"{kind} 生成时应该完全在可见区上方，实际占用 {string.Join(",", rows)}");
            Assert(rows.Max() >= Board.VisibleTopRow - 3 && rows.Max() <= Board.VisibleTopRow - 1,
                $"{kind} 生成时应该紧贴可见区顶边之上（18 或 19 行），实际最下面是第 {rows.Max()} 行");
        }
    }

    // ---------------------------------------------------------------- 7-Bag

    private static void TestSevenBagBalance()
    {
        var bag = new SevenBag(12345);
        var counts = new Dictionary<PieceKind, int>();
        const int total = 7000;

        for (var i = 0; i < total; i++)
        {
            var kind = bag.Next();
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
        }

        foreach (var kind in Enum.GetValues<PieceKind>())
            Assert(counts.GetValueOrDefault(kind) == total / 7, $"{kind} 出现次数应为 {total / 7}");

        // 每一包内必须七种各一。
        var second = new SevenBag(999);
        for (var pack = 0; pack < 20; pack++)
        {
            var set = new HashSet<PieceKind>();
            for (var i = 0; i < 7; i++) set.Add(second.Next());
            Assert(set.Count == 7, $"第 {pack + 1} 包不足七种");
        }
    }

    private static void TestSevenBagDeterminism()
    {
        var a = new SevenBag(42);
        var b = new SevenBag(42);
        for (var i = 0; i < 100; i++) Assert(a.Next() == b.Next(), "同种子的 7-Bag 序列应一致");
    }

    // ---------------------------------------------------------------- 场地

    private static void TestBoardClearRows()
    {
        var board = new Board();
        for (var x = 0; x < Board.Width; x++) board[x, 39] = PieceKind.T; // 最底一行填满
        for (var x = 0; x < 5; x++) board[x, 38] = PieceKind.L;           // 倒数第二行左半

        var full = board.FindFullRows();
        Assert(full.Count == 1 && full[0] == 39, "应只找到第 39 行");

        board.ClearRows(full);
        Assert(board[0, 39] == PieceKind.L, "消行后上方内容应整体下移一行");
        Assert(board[5, 39] is null, "右半应空出来");
        Assert(board.FindFullRows().Count == 0, "消行后不应还有满行");
    }

    private static void TestBoardMultiRowClear()
    {
        var board = new Board();
        for (var row = 36; row <= 39; row++)
            for (var x = 0; x < Board.Width; x++)
                board[x, row] = PieceKind.T;

        var full = board.FindFullRows();
        Assert(full.Count == 4, $"应找到 4 个满行，实际 {full.Count}");

        board.ClearRows(full);
        Assert(board.IsEmpty, "连续四行消完后场地应全空");
        Assert(board.FindFullRows().Count == 0, "不应残留满行");
    }

    private static void TestBoardSnapshots()
    {
        var board = new Board();
        board[0, 30] = PieceKind.I;
        board[9, 39] = PieceKind.O;

        var snapshot = board.Snapshot();
        board.Clear();
        Assert(board.IsEmpty, "清空后场地应为空");
        board.Restore(snapshot);

        Assert(board[0, 30] == PieceKind.I, "快照恢复 I");
        Assert(board[9, 39] == PieceKind.O, "快照恢复 O");
    }

    // ---------------------------------------------------------------- 工具

    private static void Section(string name)
    {
        FlushSection();
        _section = name;
        _sectionStart = _passed + _failed;
    }

    private static void FlushSection()
    {
        if (_section is null) return;
        var count = _passed + _failed - _sectionStart;
        Console.WriteLine($"  {_section,-16} {count} 项");
    }

    private static string? _section;
    private static int _sectionStart;

    private static void Assert(bool condition, string message)
    {
        if (condition)
        {
            _passed++;
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL {message}");
        }
    }
}
