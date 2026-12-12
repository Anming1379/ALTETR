using System.IO;
using System.Text.Json;

namespace Astetrisk.App.Storage;

/// <summary>
/// 玩家设置。只放"影响手感与显示"的项，改动后下一局生效。
/// </summary>
public sealed class PlayerSettings
{
    public int DasMs { get; set; } = 100;

    public int ArrMs { get; set; } = 30;

    /// <summary>轻点保护：第一次横移连发不早于按下后多少毫秒；0 = 关闭。</summary>
    public int TapGuardMs { get; set; } = 130;

    /// <summary>0 表示 ∞（瞬间软降到底）。</summary>
    public int Sdf { get; set; }

    public int LockDelayMs { get; set; } = 500;

    public int MaxLockResets { get; set; } = 15;

    public int NextPreview { get; set; } = 5;

    /// <summary>Zen 的自动固定。关掉后贴地/软降都不锁，必须硬降才固定。</summary>
    public bool AutoLock { get; set; } = true;

    public bool ShowGhost { get; set; } = true;

    public bool ShowGrid { get; set; } = true;

    /// <summary>true = 每格都描边（格子间有线）；false = 只画整块外轮廓。</summary>
    public bool ShowCellLines { get; set; }

    /// <summary>Zen 重力档位：0 = Relaxed，1 = Engaging，2 = Spicy，3 = Off（不自动下落）。</summary>
    public int ZenGravityPreset { get; set; }

    /// <summary>40 Lines 的固定重力（毫秒/格），跟 teti 的 950 一致。</summary>
    public int FortyLinesGravityMs { get; set; } = 950;

    /// <summary>自定义键位：动作名 → Key 枚举名。空 = 全部用默认键位。</summary>
    public Dictionary<string, string> Keys { get; set; } = new();
}

public static class ZenGravity
{
    public static readonly string[] Names = { "RELAXED", "ENGAGING", "SPICY", "OFF" };

    /// <summary>毫秒/格。数值越小下落越快；最后一个 100000 表示关掉自动下落。</summary>
    public static readonly int[] Values = { 950, 400, 60, 100_000 };

    /// <summary>引擎里重力大于 1000 即视为"不自动下落"，软降照常可用。</summary>
    public const int Disabled = 100_000;

    public static int MsAt(int preset) => Values[Math.Clamp(preset, 0, Values.Length - 1)];

    public static string NameAt(int preset) => Names[Math.Clamp(preset, 0, Names.Length - 1)];

    public static bool IsOff(int preset) => MsAt(preset) >= Disabled;
}

/// <summary>本地存档：设置与个人最佳成绩。放在 %LOCALAPPDATA%\Astetrisk。</summary>
public static class AppStorage
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    /// <summary>
    /// 存档目录：便携版（exe 旁边有 portable.flag）写到程序自己的 data 子目录，
    /// 普通安装版写到 %LOCALAPPDATA%\Astetrisk。
    /// </summary>
    public static string DirectoryPath { get; } = ResolveDirectory();

    public static bool IsPortable { get; } = DirectoryPath.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase);

    private static string ResolveDirectory()
    {
        // 自检/截图用的进程绝不碰玩家存档：它们会模拟按键、改键位、写记录。
        // （之前 --smoke-keys 把左移绑成了 Q，装完游戏就成了 QDWS。）
        if (IsSmokeRun())
            return Path.Combine(Path.GetTempPath(), "Astetrisk-smoke");

        try
        {
            var baseDirectory = AppContext.BaseDirectory;
            if (File.Exists(Path.Combine(baseDirectory, "portable.flag")))
                return Path.Combine(baseDirectory, "data");
        }
        catch
        {
            // 拿不到程序目录就退回常规位置。
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Astetrisk");
    }

    private static bool IsSmokeRun()
    {
        foreach (var arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith("--smoke", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static T Load<T>(string fileName, Func<T> fallback) where T : class
    {
        try
        {
            var path = Path.Combine(DirectoryPath, fileName);
            if (!File.Exists(path)) return fallback();
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<T>(json, Options) ?? fallback();
        }
        catch
        {
            // 存档损坏不应该让游戏起不来。
            return fallback();
        }
    }

    public static void Save<T>(string fileName, T value)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var path = Path.Combine(DirectoryPath, fileName);
            File.WriteAllText(path, JsonSerializer.Serialize(value, Options));
        }
        catch
        {
            // 写盘失败同样不影响游戏。
        }
    }
}

/// <summary>个人最佳成绩。</summary>
public sealed class PlayerRecords
{
    public double? BestFortyLinesSeconds { get; set; }

    public int BestFortyLinesPieces { get; set; }

    public int BestFortyLinesPps { get; set; }
}
