namespace Altetr.Core;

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

    public static int Index(int x, int row) => row * Width + x;

    public PieceKind? this[int x, int row]
    {
        get => _cells[Index(x, row)];
        set => _cells[Index(x, row)] = value;
    }

    public bool IsInside(int x, int row) => x >= 0 && x < Width && row >= 0 && row < TotalRows;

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
            if (dest != src) Array.Copy(_cells, Index(0, src), _cells, Index(0, dest), Width);
            dest--;
        }

        for (; dest >= 0; dest--)
        for (var x = 0; x < Width; x++)
            _cells[Index(x, dest)] = null;

        return rows.Count;
    }

    public void Clear()
    {
        Array.Clear(_cells);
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
        for (var r = TotalRows - rows; r < TotalRows; r++)
        for (var x = 0; x < Width; x++)
            _cells[Index(x, r)] = null;
    }

    public byte[] Snapshot() => _cells.Select(c => (byte)(c is null ? 0 : (int)c.Value + 1)).ToArray();

    public void Restore(byte[] snapshot)
    {
        if (snapshot.Length != _cells.Length) throw new ArgumentException("快照长度不匹配");
        for (var i = 0; i < _cells.Length; i++)
            _cells[i] = snapshot[i] == 0 ? null : (PieceKind)(snapshot[i] - 1);
    }
}
