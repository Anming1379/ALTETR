namespace Astetrisk.Core;

/// <summary>
/// 场地。10 x 40，行号 0 在最上（缓冲区），20..39 是可看到的 20 行。
/// 格子用 <see cref="PieceKind"/> 存颜色来源，0 表示空。
/// </summary>
public sealed class Board
{
    public const int Width = 10;
    public const int TotalRows = 40;
    public const int VisibleRows = 20;
    public const int VisibleTopRow = TotalRows - VisibleRows; // 20
    public const int BufferRows = TotalRows - VisibleRows; // 20

    private readonly PieceKind?[] _cells = new PieceKind?[Width * TotalRows];

    /// <summary>
    /// 垃圾行标记。垃圾也是"已占用"的格子，但渲染要用灰色，所以单独记一份，
    /// 不去污染 <see cref="PieceKind"/>（那个枚举还兼着七种方块的下标，加值会牵动一堆表）。
    /// </summary>
    private readonly bool[] _garbage = new bool[Width * TotalRows];

    /// <summary>垃圾格占用的方块种类。颜色由 IsGarbage 决定，这里只要"非空"。</summary>
    private const PieceKind GarbageCell = PieceKind.I;

    public static int Index(int x, int row) => row * Width + x;

    public PieceKind? this[int x, int row]
    {
        get => _cells[Index(x, row)];

        // 清空格子时必须连"这是垃圾"的标记一起清掉，否则会出现
        // "格子空了但还标着垃圾"的残留 —— 渲染时那条垃圾高光线会横在空行上（白线）。
        set
        {
            var index = Index(x, row);
            _cells[index] = value;
            if (value is null) _garbage[index] = false;
        }
    }

    public bool IsInside(int x, int row) => x >= 0 && x < Width && row >= 0 && row < TotalRows;

    /// <summary>这一格是不是垃圾行塞进来的。</summary>
    public bool IsGarbage(int x, int row) => _garbage[Index(x, row)];

    /// <summary>自检用：把某个格子标记成垃圾。</summary>
    public void MarkGarbage(int x, int row) => _garbage[Index(x, row)] = true;

    /// <summary>把一格彻底清掉（格子 + 垃圾标记）。</summary>
    public void Erase(int x, int row) => this[x, row] = null;

    /// <summary>这一格是不是"真的有方块、而且是垃圾"（垃圾标记残留不算）。</summary>
    public bool IsGarbageBlock(int x, int row) => IsGarbage(x, row) && _cells[Index(x, row)] is not null;

    /// <summary>格子在场地外或已被占据，视为不可放置。</summary>
    public bool IsBlocked(int x, int row) =>
        !IsInside(x, row) || _cells[Index(x, row)] is not null;

    /// <summary>把一组（已加上位置的）格子写进场地。调用方需先确认可放置。</summary>
    public void Fill(ReadOnlySpan<(int X, int Y)> cells, PieceKind kind)
    {
        foreach (var (x, y) in cells) _cells[Index(x, y)] = kind;
    }

    public bool IsEmpty
    {
        get
        {
            foreach (var cell in _cells)
                if (cell is not null) return false;
            return true;
        }
    }

    /// <summary>找出所有填满的行，按行号升序返回。</summary>
    public List<int> FindFullRows()
    {
        var rows = new List<int>(4);
        for (var row = 0; row < TotalRows; row++)
        {
            var full = true;
            for (var x = 0; x < Width; x++)
            {
                if (_cells[Index(x, row)] is null)
                {
                    full = false;
                    break;
                }
            }

            if (full) rows.Add(row);
        }

        return rows;
    }

    /// <summary>
    /// 删除指定行，上方的所有行整体下移，顶部补空行。返回删除的行数。
    /// 采用自底向上的紧凑化写法，连续多行一起消也不会串行搬错。
    /// </summary>
    public int ClearRows(List<int> rows)
    {
        if (rows.Count == 0) return 0;

        var cleared = new HashSet<int>(rows);
        var dest = TotalRows - 1;

        for (var src = TotalRows - 1; src >= 0; src--)
        {
            if (cleared.Contains(src)) continue;

            if (dest != src)
            {
                Array.Copy(_cells, Index(0, src), _cells, Index(0, dest), Width);
                // 垃圾标记必须跟着格子一起下移，否则消完行之后整场的"哪些格是垃圾"
                // 就和实际格子对不上了（玩家自己放的方块会染成垃圾色）。
                Array.Copy(_garbage, Index(0, src), _garbage, Index(0, dest), Width);
            }

            dest--;
        }

        for (; dest >= 0; dest--)
        for (var x = 0; x < Width; x++)
        {
            _cells[Index(x, dest)] = null;
            _garbage[Index(x, dest)] = false;
        }

        return rows.Count;
    }

    public void Clear()
    {
        Array.Clear(_cells);
        Array.Clear(_garbage);
    }

    /// <summary>深拷贝，AI 算落点用（拿副本试摆，不动真场地）。</summary>
    public Board Clone()
    {
        var copy = new Board();
        Array.Copy(_cells, copy._cells, _cells.Length);
        Array.Copy(_garbage, copy._garbage, _garbage.Length);
        return copy;
    }

    /// <summary>
    /// 在底部插入 <paramref name="count"/> 行垃圾，整垛上移。
    /// 每行的洞位置由 <paramref name="holes"/> 给出（调用方保证长度 &gt;= count），
    /// 洞的位置会贯穿新插入的这几行，不影响已存在的行。
    /// </summary>
    public void AddGarbage(int count, ReadOnlySpan<int> holes)
    {
        if (count <= 0) return;
        if (count >= TotalRows)
        {
            Clear();
            count = TotalRows;
        }
        else
        {
            ShiftUp(count);
        }

        for (var i = 0; i < count; i++)
        {
            var row = TotalRows - count + i;
            var hole = Math.Clamp(i < holes.Length ? holes[i] : 0, 0, Width - 1);

            for (var x = 0; x < Width; x++)
            {
                if (x == hole) continue;
                _cells[Index(x, row)] = GarbageCell;
                _garbage[Index(x, row)] = true;
            }
        }
    }

    /// <summary>把整个场地向上顶若干行，顶部超出的部分丢弃（Zen 的顶出处理用）。</summary>
    public void ShiftUp(int rows)
    {
        if (rows <= 0) return;
        if (rows >= TotalRows)
        {
            Clear();
            return;
        }

        Array.Copy(_cells, Index(0, rows), _cells, Index(0, 0), Width * (TotalRows - rows));
        Array.Copy(_garbage, Index(0, rows), _garbage, Index(0, 0), Width * (TotalRows - rows));

        for (var r = TotalRows - rows; r < TotalRows; r++)
        for (var x = 0; x < Width; x++)
        {
            _cells[Index(x, r)] = null;
            _garbage[Index(x, r)] = false;
        }
    }

    /// <summary>快照 = 400 格颜色 + 400 格垃圾标记，共 800 字节。</summary>
    public byte[] Snapshot()
    {
        var bytes = new byte[_cells.Length * 2];
        for (var i = 0; i < _cells.Length; i++)
        {
            bytes[i] = _cells[i] is null ? (byte)0 : (byte)((int)_cells[i]!.Value + 1);
            bytes[_cells.Length + i] = _garbage[i] ? (byte)1 : (byte)0;
        }

        return bytes;
    }

    public void Restore(byte[] snapshot)
    {
        if (snapshot.Length != _cells.Length * 2) throw new ArgumentException("快照长度不匹配");

        for (var i = 0; i < _cells.Length; i++)
        {
            _cells[i] = snapshot[i] == 0 ? null : (PieceKind)(snapshot[i] - 1);
            _garbage[i] = snapshot[_cells.Length + i] != 0;
        }
    }
}
