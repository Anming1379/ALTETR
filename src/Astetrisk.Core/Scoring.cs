namespace Astetrisk.Core;

/// <summary>计分表（40 Lines 与 Zen 共用，分数不受等级影响）。</summary>
public static class Scoring
{
    public const int AllClear = 3500;
    public const int ComboUnit = 50;
    public const int HardDropPerCell = 2;
    public const int SoftDropPerCell = 1;

    /// <summary>消行基础分。spin 为 None 时是普通消行，Mini 是 Mini Spin。</summary>
    public static int Base(SpinKind spin, int lines)
    {
        if (lines < 0) return 0;
        return spin switch
        {
            SpinKind.Full => lines switch
            {
                0 => 400,
                1 => 800,
                2 => 1200,
                3 => 1600,
                _ => 2600,
            },
            SpinKind.Mini => lines switch
            {
                0 => 100,
                1 => 200,
                2 => 400,
                3 => 800,
                _ => 1600,
            },
            _ => lines switch
            {
                0 => 0,
                1 => 100,
                2 => 300,
                3 => 500,
                _ => 800,
            },
        };
    }

    /// <summary>
    /// 是否属于"困难消行"（B2B 链的判定条件）：
    /// Quad 及以上，或任意 Spin 且至少消 1 行。
    /// </summary>
    public static bool IsDifficult(SpinKind spin, int lines) =>
        lines >= 4 || (spin != SpinKind.None && lines >= 1);

    /// <summary>B2B 加成倍率：×1.5，向下取整。</summary>
    public static int ApplyB2b(int score) => score * 3 / 2;
}
