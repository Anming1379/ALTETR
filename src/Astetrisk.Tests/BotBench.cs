using System.Diagnostics;
using Astetrisk.Core;
using Astetrisk.Core.Ai;

namespace Astetrisk.Tests;

/// <summary>
/// AI 强度基准：让三个难度各打一段时间，打印方块数 / 消行数 / 是否顶出。
/// 用法：dotnet run --project src/Astetrisk.Tests -- botbench
/// </summary>
internal static class BotBench
{
    public static int Run(int seconds = 180)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine($"AI 基准（每档跑 {seconds} 秒模拟时间，无垃圾行）");
        Console.WriteLine();

        foreach (var level in new[] { BotLevel.Easy, BotLevel.Normal, BotLevel.Hard })
        {
            var config = new GameConfig
            {
                Mode = GameMode.Versus,
                ReadyMs = 0,
                GravityMsPerCell = 950,
                Clutch = true,
            };

            var engine = new GameEngine(config, 12345);
            var bot = new VersusBot(engine, level);
            engine.Update(1);

            var stopwatch = Stopwatch.StartNew();
            var elapsed = 0L;
            var total = seconds * 1000;

            while (elapsed < total && engine.State == PlayState.Playing)
            {
                bot.Update(1);
                engine.Update(1);
                engine.DrainEvents();
                elapsed++;
            }

            stopwatch.Stop();

            var pps = engine.Seconds > 0 ? engine.PiecesPlaced / engine.Seconds : 0;
            Console.WriteLine(
                $"{level,-7} 方块 {engine.PiecesPlaced,4}  " +
                $"消行 {engine.Lines,4}  " +
                $"PPS {pps:0.00}  " +
                $"状态 {(engine.State == PlayState.Playing ? "存活" : "顶出")}  " +
                $"实耗 {stopwatch.Elapsed.TotalSeconds:0.00}s");
        }

        // 拆解一下：重力关掉时 Easy 为什么会卡住
        return 0;
    }
}
