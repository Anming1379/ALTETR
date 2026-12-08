namespace Astetrisk.Core;

public enum MatchPhase
{
    /// <summary>正在进行某一局。</summary>
    Round,

    /// <summary>这一局刚结束，等一会儿开下一局。</summary>
    RoundOver,

    /// <summary>整场比赛结束。</summary>
    MatchOver,
}

public enum MatchEventKind
{
    RoundStart,
    RoundEnd,
    MatchEnd,
}

/// <summary>Winner：0 = 平局/无，1 = 玩家，2 = AI。</summary>
public readonly record struct MatchEvent(MatchEventKind Kind, int Winner, int RoundNo);

/// <summary>
/// 一场 1v1 对战：两个引擎 + 局分。先赢 <see cref="WinsNeeded"/> 局的一方赢下整场。
/// 垃圾行通过引擎的 Attack / Garbage 事件在这里互相转发。
/// </summary>
public sealed class VersusMatch
{
    /// <summary>先赢几局算赢下整场。</summary>
    public const int DefaultWinsNeeded = 7;

    /// <summary>一局结束到下一局开始的间隔（毫秒）。</summary>
    public const int RoundOverDelayMs = 1800;

    private readonly GameConfig _playerConfig;
    private readonly GameConfig _aiConfig;
    private readonly int _baseSeed;
    private readonly List<MatchEvent> _events = new();

    /// <summary>本帧两个引擎产生的事件（已经转发完垃圾，留给界面放音效 / 特效）。</summary>
    private readonly List<GameEvent> _playerEvents = new();
    private readonly List<GameEvent> _aiEvents = new();

    private int _roundOverRemaining;

    public VersusMatch(GameConfig playerConfig, GameConfig aiConfig, int seed, int winsNeeded = DefaultWinsNeeded)
    {
        _playerConfig = playerConfig;
        _aiConfig = aiConfig;
        _baseSeed = seed;
        WinsNeeded = Math.Max(1, winsNeeded);

        Player = new GameEngine(playerConfig, SeedFor(1));
        Ai = new GameEngine(aiConfig, SeedFor(2));
        RoundNo = 1;
        Phase = MatchPhase.Round;

        Emit(MatchEventKind.RoundStart, 0, RoundNo);
    }

    /// <summary>可选的对战 AI，由外部注入（测试里可以不给）。</summary>
    public Action<int>? AiDriver { get; set; }

    public GameEngine Player { get; }
    public GameEngine Ai { get; }

    public int PlayerWins { get; private set; }
    public int AiWins { get; private set; }
    public int WinsNeeded { get; }
    public int RoundNo { get; private set; }
    public MatchPhase Phase { get; private set; }

    /// <summary>上一局赢家：0 = 没结束或平局，1 = 玩家，2 = AI。</summary>
    public int LastRoundWinner { get; private set; }

    /// <summary>整场赢家：0 = 还没结束，1 = 玩家，2 = AI。</summary>
    public int MatchWinner { get; private set; }

    public bool IsOver => Phase == MatchPhase.MatchOver;

    private int SeedFor(int side) => unchecked(_baseSeed * 7919 + RoundNo * 104729 + side * 31);

    public void Update(int deltaMs)
    {
        if (deltaMs <= 0) return;

        switch (Phase)
        {
            case MatchPhase.Round:
                UpdateRound(deltaMs);
                break;

            case MatchPhase.RoundOver:
                _roundOverRemaining -= deltaMs;
                if (_roundOverRemaining > 0) return;

                if (PlayerWins >= WinsNeeded || AiWins >= WinsNeeded)
                {
                    MatchWinner = PlayerWins >= WinsNeeded ? 1 : 2;
                    Phase = MatchPhase.MatchOver;
                    Emit(MatchEventKind.MatchEnd, MatchWinner, RoundNo);
                    return;
                }

                StartNextRound();
                break;
        }
    }

    private void UpdateRound(int deltaMs)
    {
        AiDriver?.Invoke(deltaMs);

        Player.Update(deltaMs);
        Ai.Update(deltaMs);

        // 把两边的事件取出来：攻击互相转发，GameOver 判定这一局的胜负。
        // 注意：这里**不能**每帧清空。界面是一个渲染帧一次把所有事件取走，
        // 而引擎是 1ms 一步；如果每步都清，一帧里只有最后一次 Update 的事件能活下来，
        // 音效 / 特效就会大面积丢失（表现就是"消行没声音、AI 那边几乎没有音"）。
        var playerOver = RouteEvents(Player, Ai, _playerEvents);
        var aiOver = RouteEvents(Ai, Player, _aiEvents);

        if (!playerOver && !aiOver) return;

        // 同一帧都顶出算平局，这一局重打。
        LastRoundWinner = playerOver && aiOver ? 0 : playerOver ? 2 : 1;

        if (LastRoundWinner == 1) PlayerWins++;
        if (LastRoundWinner == 2) AiWins++;

        Phase = MatchPhase.RoundOver;
        _roundOverRemaining = RoundOverDelayMs;
        Emit(MatchEventKind.RoundEnd, LastRoundWinner, RoundNo);
    }

    /// <summary>取走某个引擎的事件并把攻击转给对手，返回它是否已经顶出。</summary>
    private static bool RouteEvents(GameEngine source, GameEngine target, List<GameEvent> sink)
    {
        var over = false;

        foreach (var gameEvent in source.DrainEvents())
        {
            sink.Add(gameEvent);

            switch (gameEvent.Kind)
            {
                case GameEventKind.Attack:
                    target.ReceiveGarbage(gameEvent.Value);
                    break;

                case GameEventKind.GameOver:
                case GameEventKind.Finished:
                    over = true;
                    break;
            }
        }

        return over;
    }

    /// <summary>取走玩家这一帧的事件（给界面放音效 / 特效）。</summary>
    public GameEvent[] DrainPlayerEvents()
    {
        if (_playerEvents.Count == 0) return Array.Empty<GameEvent>();
        var result = _playerEvents.ToArray();
        _playerEvents.Clear();
        return result;
    }

    /// <summary>取走 AI 这一帧的事件。</summary>
    public GameEvent[] DrainAiEvents()
    {
        if (_aiEvents.Count == 0) return Array.Empty<GameEvent>();
        var result = _aiEvents.ToArray();
        _aiEvents.Clear();
        return result;
    }

    private void StartNextRound()
    {
        // 上一回合没被界面取走的事件在这里丢掉，避免跨回合堆积。
        _playerEvents.Clear();
        _aiEvents.Clear();

        RoundNo++;
        Player.Reset();
        Ai.Reset();
        Phase = MatchPhase.Round;
        LastRoundWinner = 0;
        Emit(MatchEventKind.RoundStart, 0, RoundNo);
    }

    public MatchEvent[] DrainEvents()
    {
        if (_events.Count == 0) return Array.Empty<MatchEvent>();
        var result = _events.ToArray();
        _events.Clear();
        return result;
    }

    private void Emit(MatchEventKind kind, int winner, int round) =>
        _events.Add(new MatchEvent(kind, winner, round));
}
