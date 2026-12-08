namespace Astetrisk.Core;

/// <summary>
/// 对战攻击表。取值对齐 TETR.IO：
///
/// - 基础攻击：单 0 / 双 1 / 三 2 / 四 4；T-Spin 单 2 / 双 4 / 三 6；Mini 单 0 / 双 1
/// - All Clear：+5 行（Season 2 从 10 降下来的值）
/// - Combo 是**乘法**：base x (1 + 0.25 x combo)，朝 0 取整（TETRA LEAGUE 用 DOWN 舍入）；
///   基础攻击为 0 且 combo &gt;= 2 时改用 ln(1 + 1.25 x combo)
/// - B2B Charging：B2B 链生效期间每次攻击 +1 行（第一次困难消行不算"生效"）
/// - Garbage Special Bonus：四消或 Spin 清掉垃圾行时，额外固定 +1 行（不吃倍率）
/// - Opener Phase 不在这里处理，它是抵消侧的翻倍，由引擎负责
/// </summary>
public static class Attack
{
    /// <summary>All Clear 的攻击行数。</summary>
    public const int AllClearAttack = 5;

    /// <summary>清掉垃圾行时的固定奖励行数。</summary>
    public const int GarbageSpecialBonus = 1;

    /// <summary>Opener Phase 覆盖的方块数：前 14 个方块期间抵消翻倍。</summary>
    public const int OpenerPieces = 14;

    /// <summary>B2B 链达到几连开始蓄 Surge。</summary>
    public const int SurgeStartB2b = 4;

    /// <summary>基础攻击：只看这次消了几行、是不是 Spin。</summary>
    public static int Base(SpinKind spin, int lines)
    {
        if (lines < 0) return 0;

        return spin switch
        {
            // 全旋：单 2 / 双 4 / 三 6
            SpinKind.Full => lines switch
            {
                0 => 0,
                1 => 2,
                2 => 4,
                3 => 6,
                _ => 8,
            },
            // Mini：单 0 / 双 1
            SpinKind.Mini => lines switch
            {
                0 => 0,
                1 => 0,
                2 => 1,
                3 => 2,
                _ => 4,
            },
            // 普通消行：单 0 / 双 1 / 三 2 / 四 4
            _ => lines switch
            {
                0 => 0,
                1 => 0,
                2 => 1,
                3 => 2,
                _ => 4,
            },
        };
    }

    /// <summary>
    /// Combo Multiplier：TETR.IO 的特色，连击不是加固定的行，而是乘在攻击上，
    /// 所以"大攻击 + 连击"会爆发出很夸张的数字，而"单行连击"几乎不痛。
    /// </summary>
    public static int ApplyCombo(int baseAttack, int combo)
    {
        if (combo <= 0) return baseAttack;

        if (baseAttack > 0)
            return (int)Math.Floor(baseAttack * (1 + 0.25 * combo));

        // 基础攻击为 0 时用对数曲线，2 连以上才开始有输出。
        if (combo < 2) return 0;
        return (int)Math.Floor(Math.Log(1 + 1.25 * combo));
    }

    /// <summary>这次消行送给对手的行数（抵消之前，已含 Combo 倍率与 B2B 加成）。</summary>
    public static int For(LockResult result, int clearedGarbageLines)
    {
        if (result.Lines <= 0) return 0;

        var baseAttack = Base(result.Spin, result.Lines);
        if (result.AllClear) baseAttack += AllClearAttack;

        var total = ApplyCombo(baseAttack, result.Combo);

        // B2B Charging：链还在继续时每次攻击 +1（第一次困难消行不享受）。
        if (result.Difficult && result.B2b >= 2) total += 1;

        // Garbage Special Bonus：四消 / Spin 清掉了垃圾行，额外固定 +1。
        if (clearedGarbageLines > 0 && (result.Lines >= 4 || result.Spin != SpinKind.None))
            total += GarbageSpecialBonus;

        return Math.Max(0, total);
    }
}
