using Astetrisk.Core;

namespace Astetrisk.Tests;

/// <summary>
/// 控制台演示局：用一个很朴素的启发式 AI 把 40 Lines 打完，
/// 用来端到端验证引擎（而不是验证 AI 水平）。
/// </summary>
internal static class Demo
{
    public static int Run()
    {
        var config = new GameConfig
        {
            Mode = GameMode.FortyLines,
            RequiredLines = 40,
            GravityMsPerCell = 950,
            ReadyMs = 600,
        };

        var engine = new GameEngine(config, seed: 2024);
        Console.WriteLine("Astetrisk 40 Lines 演示（启发式 AI 自动游玩）");
        Console.WriteLine(new string('-', 46));

        var guard = 0;
        while (engine.State != PlayState.Finished && guard++ < 5000)
        {
            engine.Update(16);

            if (engine.State != PlayState.Playing || engine.CurrentPiece is null) continue;
            var piece = engine.CurrentPiece.Value;
            var plan = Plan(engine, piece);

            // 先旋转到位，再横移到目标列，最后硬降。
            var spinGuard = 0;
            while (engine.CurrentPiece!.Value.Rotation != (Rotation)plan.Rotation && spinGuard++ < 4)
                engine.Press(GameAction.RotateCW);

            var moveGuard = 0;
            while (engine.CurrentPiece!.Value.X < plan.X && moveGuard++ < 12)
                if (!engine.DebugMove(1)) break;
            while (engine.CurrentPiece!.Value.X > plan.X && moveGuard++ < 12)
                if (!engine.DebugMove(-1)) break;

            engine.Press(GameAction.HardDrop);

            var result = engine.LastLock;
            if (result is { Lines: > 0 })
            {
                Console.WriteLine(
                    $"  {engine.Lines,2}/40  {Describe(result)}  +{result.GainedScore}  " +
                    $"分数 {engine.Score}");
            }
        }

        Console.WriteLine(new string('-', 46));
        if (engine.State == PlayState.Finished && engine.Lines >= 40)
        {
            Console.WriteLine($"完成 40 行！用时 {engine.Seconds:F3} 秒，" +
                              $"{engine.PiecesPlaced} 块，{engine.Pps:F2} PPS，{engine.Score} 分");
            return 0;
        }

        Console.WriteLine($"未完成：{engine.Lines} 行，{engine.PiecesPlaced} 块，状态 {engine.State}");
        return 1;
    }

    // ---------------------------------------------------------------- 规划

    private readonly record struct Placement(int Rotation, int X);

    private static Placement Plan(GameEngine engine, ActivePiece piece)
    {
        var bestScore = double.MaxValue;
        var best = new Placement((int)piece.Rotation, piece.X);

        for (var rot = 0; rot < 4; rot++)
        {
            var shape = Pieces.Shape(piece.Kind, (Rotation)rot);
            var minX = shape.Min(c => c.X);
            var maxX = shape.Max(c => c.X);

            for (var x = -minX; x < Board.Width - maxX; x++)
            {
                if (!TryDrop(engine.Board, shape, x, out var board)) continue;
                var score = Evaluate(board);
                if (score >= bestScore) continue;

                bestScore = score;
                best = new Placement(rot, x);
            }
        }

        return best;
    }

    private static bool TryDrop(Board source, (int X, int Y)[] shape, int boxX, out Board result)
    {
        result = null!;
        var y = 0;
        if (!CanPlace(source, shape, boxX, y)) return false;

        while (CanPlace(source, shape, boxX, y + 1)) y++;

        result = new Board();
        for (var row = 0; row < Board.TotalRows; row++)
        for (var col = 0; col < Board.Width; col++)
            result[col, row] = source[col, row];

        foreach (var (dx, dy) in shape) result[boxX + dx, y + dy] = PieceKind.T;
        return true;
    }

    private static bool CanPlace(Board board, (int X, int Y)[] shape, int boxX, int boxY)
    {
        foreach (var (dx, dy) in shape)
            if (board.IsBlocked(boxX + dx, boxY + dy))
                return false;
        return true;
    }

    /// <summary>越小越好：堆高为主，挖洞重罚，表面起伏次要。</summary>
    private static double Evaluate(Board board)
    {
        var heights = new int[Board.Width];
        var holes = 0;

        for (var x = 0; x < Board.Width; x++)
        {
            var top = -1;
            for (var row = 0; row < Board.TotalRows; row++)
            {
                if (board[x, row] is null) continue;
                top = row;
                break;
            }

            if (top < 0) continue;
            heights[x] = Board.TotalRows - top;

            var seenBlock = false;
            for (var row = top; row < Board.TotalRows; row++)
            {
                if (board[x, row] is not null) seenBlock = true;
                else if (seenBlock) holes++;
            }
        }

        double total = 0;
        var maxHeight = 0;
        for (var x = 0; x < Board.Width; x++)
        {
            total += heights[x];
            maxHeight = Math.Max(maxHeight, heights[x]);
        }

        var bumpiness = 0;
        for (var x = 0; x < Board.Width - 1; x++) bumpiness += Math.Abs(heights[x] - heights[x + 1]);

        return total * 1.0 + holes * 24.0 + bumpiness * 2.0 + maxHeight * 1.5;
    }

    private static string Describe(LockResult result)
    {
        var name = result.Spin switch
        {
            SpinKind.Full => result.Lines switch
            {
                0 => "T-SPIN",
                1 => "T-SPIN SINGLE",
                2 => "T-SPIN DOUBLE",
                _ => "T-SPIN TRIPLE",
            },
            SpinKind.Mini => result.Lines switch
            {
                0 => "MINI SPIN",
                1 => "MINI SPIN SINGLE",
                2 => "MINI SPIN DOUBLE",
                _ => "MINI SPIN TRIPLE",
            },
            _ => result.Lines switch
            {
                1 => "SINGLE",
                2 => "DOUBLE",
                3 => "TRIPLE",
                _ => "QUAD",
            },
        };

        if (result.AllClear) name += " + ALL CLEAR";
        if (result.B2b > 1) name += $" (B2B x{result.B2b - 1})";
        if (result.Combo > 0) name += $" (COMBO {result.Combo})";
        return name;
    }
}
