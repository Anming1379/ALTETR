namespace Astetrisk.Core;

/// <summary>七种方块。枚举顺序与 TETR.IO 的 7-Bag 无关，仅作标识。</summary>
public enum PieceKind
{
    Z,
    S,
    O,
    T,
    J,
    L,
    I,
}

/// <summary>旋转态。0 = 生成态，R = 顺时针一次，Two = 两次，L = 逆时针一次。</summary>
public enum Rotation
{
    Zero = 0,
    R = 1,
    Two = 2,
    L = 3,
}

public static class RotationExtensions
{
    public static Rotation CW(this Rotation r) => (Rotation)(((int)r + 1) & 3);

    public static Rotation CCW(this Rotation r) => (Rotation)(((int)r + 3) & 3);

    public static Rotation Flip180(this Rotation r) => (Rotation)(((int)r + 2) & 3);
}

/// <summary>
/// 一次踢墙尝试的位移。
/// 坐标约定：x 向右为正，y 向下为正（与场地行号增长方向一致），即 teti 的原始表值可直接使用。
/// </summary>
public readonly record struct Kick(int Dx, int Dy);

/// <summary>
/// 一套旋转系统（踢墙表）。每个方块分三类表：J/L/S/T/Z 共用、I 专用、O 专用。
/// 表内第一项固定是 (0,0)，即"原地旋转"，按顺序尝试第一个不碰撞的位移。
/// </summary>
public sealed class KickSet
{
    private readonly Kick[][] _jlstz;
    private readonly Kick[][] _i;
    private readonly Kick[][] _o;

    public KickSet(string name, Kick[][] jlstz, Kick[][] i, Kick[][] o)
    {
        if (jlstz.Length != 16 || i.Length != 16 || o.Length != 16)
            throw new ArgumentException("踢墙表必须包含 4x4 = 16 个 from/to 组合");

        Name = name;
        _jlstz = jlstz;
        _i = i;
        _o = o;
    }

    public string Name { get; }

    public static int Index(Rotation from, Rotation to) => (int)from * 4 + (int)to;

    public Kick[] Get(PieceKind kind, Rotation from, Rotation to) => kind switch
    {
        PieceKind.I => _i[Index(from, to)],
        PieceKind.O => _o[Index(from, to)],
        _ => _jlstz[Index(from, to)],
    };

    public override string ToString() => Name;
}
