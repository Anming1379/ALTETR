namespace Astetrisk.Core;

/// <summary>
/// 方块的四个旋转态形状，以及生成位置的包围盒偏移。
/// 形状用字符串掩码描述：'/' 分隔行，'1' 为方块格，坐标原点在包围盒左上角，行号向下增长。
/// 掩码直接取自 teti 的 pieces.js（SRS 标准形状）。
/// </summary>
public static class Pieces
{
    public const int SpawnColumnJlstz = 3;
    public const int SpawnColumnO = 4;
    public const int SpawnColumnI = 3;

    /// <summary>
    /// 方块生成时包围盒左上角所在的行。
    ///
    /// 生成位放在可见区**上方两格**（可见区最上面一行是 `Board.VisibleTopRow` = 20）：
    /// 玩家的格子落在 18 / 19，也就是整个方块先出现在场地上方，
    /// 再跟着重力落进场地（TETR.IO 也是从场外落进来的）。
    /// I 的掩码第一行是空的，所以它的包围盒要再往上一行。
    /// </summary>
    public const int SpawnRowJlstz = Board.VisibleTopRow - 3;
    public const int SpawnRowO = Board.VisibleTopRow - 3;
    public const int SpawnRowI = Board.VisibleTopRow - 4;

    private static readonly string[][] Masks =
    {
        // Z
        new[] { "110/011/000", "001/011/010", "000/110/011", "010/110/100" },
        // S
        new[] { "011/110/000", "010/011/001", "000/011/110", "100/110/010" },
        // O
        new[] { "11/11", "11/11", "11/11", "11/11" },
        // T
        new[] { "010/111/000", "010/011/010", "000/111/010", "010/110/010" },
        // J
        new[] { "100/111/000", "011/010/010", "000/111/001", "010/010/110" },
        // L
        new[] { "001/111/000", "010/010/011", "000/111/100", "110/010/010" },
        // I
        new[] { "0000/1111/0000/0000", "0010/0010/0010/0010", "0000/0000/1111/0000", "0100/0100/0100/0100" },
    };

    /// <summary>形状缓存：Shapes[方块][旋转态] = 相对包围盒左上角的格子坐标。</summary>
    public static readonly (int X, int Y)[][][] Shapes = BuildShapes();

    public static (int X, int Y)[] Shape(PieceKind kind, Rotation rotation) =>
        Shapes[(int)kind][(int)rotation];

    public static int SpawnX(PieceKind kind) => kind switch
    {
        PieceKind.O => SpawnColumnO,
        PieceKind.I => SpawnColumnI,
        _ => SpawnColumnJlstz,
    };

    public static int SpawnY(PieceKind kind) => kind switch
    {
        PieceKind.O => SpawnRowO,
        PieceKind.I => SpawnRowI,
        _ => SpawnRowJlstz,
    };

    /// <summary>把形状掩码展开成方块内的半格坐标（x, y）。</summary>
    public static (int X, int Y)[] ParseMask(string mask)
    {
        var rows = mask.Split('/');
        var cells = new List<(int, int)>(4);
        for (var y = 0; y < rows.Length; y++)
        {
            for (var x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] == '1') cells.Add((x, y));
            }
        }

        if (cells.Count != 4)
            throw new ArgumentException($"方块掩码必须恰好包含 4 个格子: {mask}");

        return cells.ToArray();
    }

    private static (int X, int Y)[][][] BuildShapes()
    {
        var result = new (int X, int Y)[Masks.Length][][];
        for (var kind = 0; kind < Masks.Length; kind++)
        {
            var rotations = new (int X, int Y)[4][];
            for (var r = 0; r < 4; r++) rotations[r] = ParseMask(Masks[kind][r]);
            result[kind] = rotations;
        }

        return result;
    }
}
