using Astetrisk.Core;

namespace Astetrisk.App;

/// <summary>把锁定结算翻译成界面上的动作文字。</summary>
public static class GameText
{
    public static string Describe(LockResult result)
    {
        var name = result.Spin switch
        {
            // T 的 Full 按角规则判定，保留经典叫法。
            SpinKind.Full => "T-SPIN" + LineWord(result.Lines),

            // 其余（T 的 Mini 与其它方块的 All-Spin）都带上自己的方块名。
            SpinKind.Mini => (result.Piece == PieceKind.T
                ? "T-SPIN MINI"
                : PieceLabel(result.Piece) + "-SPIN") + LineWord(result.Lines),

            _ => result.Lines switch
            {
                0 => string.Empty,
                1 => "SINGLE",
                2 => "DOUBLE",
                3 => "TRIPLE",
                _ => "QUAD",
            },
        };

        if (name.Length == 0) return string.Empty;

        var suffix = string.Empty;
        if (result.AllClear) suffix += "  ALL CLEAR";
        if (result.B2b > 1) suffix += $"  B2B x{result.B2b - 1}";
        // TETR.IO 的显示口径是"第几次连消"：第二次连续消行就写 2 COMBO。
        if (result.Combo > 0) suffix += $"  COMBO {result.Combo + 1}";
        return name + suffix;
    }

    /// <summary>
    /// Clutch 的文字分级，和 TETR.IO 的 cleartypes 表一致：
    /// 1 = CLUTCH，2..10 = DOUBLE / TRIPLE / QUAD / PENTA / HEXA / HEPTA / OCTA / ENNEA / DECA + CLUTCH，
    /// 11 起退化成 CLUTCH X11。
    /// </summary>
    public static string ClutchLabel(int count) => count switch
    {
        <= 1 => "CLUTCH",
        <= 10 => ClearTypeName(count) + " CLUTCH",
        _ => $"CLUTCH X{count}",
    };

    private static string ClearTypeName(int count) => count switch
    {
        2 => "DOUBLE",
        3 => "TRIPLE",
        4 => "QUAD",
        5 => "PENTA",
        6 => "HEXA",
        7 => "HEPTA",
        8 => "OCTA",
        9 => "ENNEA",
        10 => "DECA",
        _ => count.ToString(),
    };

    private static string LineWord(int lines) => lines switch
    {
        0 => string.Empty,
        1 => " SINGLE",
        2 => " DOUBLE",
        3 => " TRIPLE",
        _ => " QUAD",
    };

    private static string PieceLabel(PieceKind kind) => kind switch
    {
        PieceKind.I => "I",
        PieceKind.O => "O",
        PieceKind.T => "T",
        PieceKind.S => "S",
        PieceKind.Z => "Z",
        PieceKind.J => "J",
        _ => "L",
    };

    public static string FormatTime(double seconds)
    {
        if (seconds < 0) seconds = 0;
        var minutes = (int)(seconds / 60);
        var rest = seconds - minutes * 60;
        return $"{minutes}:{rest:00.000}";
    }
}
