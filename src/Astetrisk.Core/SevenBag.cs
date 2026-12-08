namespace Astetrisk.Core;

/// <summary>
/// 7-Bag 随机器：每包七种方块各一个、随机打乱后依次吐出，队列快用完时补下一包。
/// 给定种子后完全确定，用于回放和测试。
/// </summary>
public sealed class SevenBag
{
    private static readonly PieceKind[] BagTemplate =
    {
        PieceKind.Z, PieceKind.S, PieceKind.O, PieceKind.T,
        PieceKind.J, PieceKind.L, PieceKind.I,
    };

    private Random _random;
    private readonly Queue<PieceKind> _queue = new();

    public SevenBag(int seed)
    {
        Seed = seed;
        _random = new Random(seed);
    }

    public int Seed { get; }

    /// <summary>已经吐出的方块数量。撤销时用它把包子序列重置回同一位置。</summary>
    public int Drawn { get; private set; }

    public PieceKind Next()
    {
        Ensure(1);
        Drawn++;
        return _queue.Dequeue();
    }

    /// <summary>把随机器倒回"已经吐出 drawn 个"的状态。种子固定，重放即可精确复现。</summary>
    public void RestoreTo(int drawn)
    {
        if (drawn < 0) drawn = 0;
        if (drawn == Drawn) return;

        _random = new Random(Seed);
        _queue.Clear();
        Drawn = 0;
        for (var i = 0; i < drawn; i++) Next();
    }

    public PieceKind[] Peek(int count)
    {
        Ensure(count);
        var result = new PieceKind[count];
        var i = 0;
        foreach (var kind in _queue)
        {
            if (i >= count) break;
            result[i++] = kind;
        }

        return result;
    }

    private void Ensure(int count)
    {
        while (_queue.Count < count)
        {
            var bag = (PieceKind[])BagTemplate.Clone();
            // Fisher-Yates，从后往前，保证每个排列等概率（Random.Shared.Next 的偏差可忽略）。
            for (var i = bag.Length - 1; i > 0; i--)
            {
                var j = _random.Next(i + 1);
                (bag[i], bag[j]) = (bag[j], bag[i]);
            }

            foreach (var kind in bag) _queue.Enqueue(kind);
        }
    }
}
