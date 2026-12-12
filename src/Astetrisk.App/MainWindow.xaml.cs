using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Astetrisk.App.Audio;
using Astetrisk.App.Interop;
using Astetrisk.App.Storage;
using Astetrisk.App.Rendering;
using Astetrisk.App.Views;
using Astetrisk.Core;
using Astetrisk.Core.Ai;

namespace Astetrisk.App;

public partial class MainWindow : Window
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Action> _settingRefreshers = new();

    private PlayerSettings _settings;
    private PlayerRecords _records;

    /// <summary>代码里回填控件值时置位，避免 ValueChanged/Checked 又反过来写设置。</summary>
    private bool _settingsSync;

    /// <summary>当前键位：物理键 → 游戏动作。</summary>
    private readonly Dictionary<Key, GameAction> _keyByCode = new();

    /// <summary>正在等待玩家按键的动作（设置里改键时用）。</summary>
    private GameAction? _rebinding;

    /// <summary>设置页里哪几个分组是展开的（重建行时保持状态）。</summary>
    private readonly HashSet<string> _expandedSections = new();

    // ---- 对战 ----
    private VersusMatch? _match;
    private VersusBot? _bot;
    private BotLevel _botLevel = BotLevel.Normal;
    private readonly List<Border> _playerPips = new();
    private readonly List<Border> _aiPips = new();
    private PiecePreviewView[] _vsNextPreviews = Array.Empty<PiecePreviewView>();
    private long _vsHintHideAtMs;
    private long _vsActionHideAtMs;
    private long _vsAttackHideAtMs;
    private int _garbageEventCount;

    /// <summary>对手（AI）那边的音效音量：听得见但不抢戏。</summary>
    private const float AiSoundVolume = 0.5f;

    private GameEngine? _engine;
    private GameMode _mode = GameMode.FortyLines;

    private long _lastFrameMs;
    private long _hudAtMs;
    private long _actionHideAtMs;
    private long _actionShownAtMs;
    private double _actionEmphasis = 1.0;

    /// <summary>流星雨底噪：菜单亮、局内压暗，只在背景区可见（场地不透明）。</summary>
    private const double MeteorMenuLevel = 0.7;

    private const double MeteorGameLevel = 0.17;

    /// <summary>GitHub 地址（暂时是占位，等仓库建好换掉这里就行）。</summary>
    private const string AuthorSiteUrl = "https://anming.parallaxis.cn/";

    private const string GitHubUrl = "https://github.com/Anming1379/Astetrisk";

    private PiecePreviewView[] NextPreviews => _nextPreviews ??= new[] { Next1, Next2, Next3, Next4, Next5 };

    private PiecePreviewView[]? _nextPreviews;

    /// <summary>开局倒计时：三个数，每个 700ms。</summary>
    private const int CountdownStepMs = 700;

    private int _countdownShown;
    private long _escapeHeldAt = -1;
    private PieceKind? _soundPieceKind;
    private Rotation _soundRotation;
    private int _soundPieceX;
    private int _soundPiecesSeen;
    private long _hintHideAtMs;
    private long _hintShownAtMs;
    private bool _running;

    private readonly ScaleTransform _actionScale = new(1, 1);
    private readonly ScaleTransform _hintScale = new(1, 1);
    private readonly System.Windows.Media.Effects.DropShadowEffect _actionGlow = new()
    {
        BlurRadius = 2,
        ShadowDepth = 0,
        Opacity = 0.9,
    };

    public MainWindow()
    {
        InitializeComponent();
        CompositionTarget.Rendering += OnRendering;

        // 游戏里没有文本输入：关掉 IME，避免中文输入法吞掉 A/D/W/S 的按下/松开。
        InputMethod.SetIsInputMethodEnabled(this, false);

        // 标题栏跟随系统暗色主题、禁用 IME 都要等窗口句柄创建之后。
        SourceInitialized += (_, _) =>
        {
            DarkTitleBar.Apply(this);
            ImeGuard.Disable(this);
        };

        _settings = AppStorage.Load("settings.json", () => new PlayerSettings());

        // 旧版本的默认 ARR 是 33ms（现在是 30ms）：存档里正好是 33 的按新默认处理，
        // 不然老玩家会一直停在旧默认值上。
        if (_settings.ArrMs == 33) _settings.ArrMs = new PlayerSettings().ArrMs;

        // 锁定延迟 / 落地重置上限 / 预览数量属于手感基准，不开放调整：
        // 老存档里如果存过别的值，统一拉回标准值，所有人的判定完全一致。
        _settings.LockDelayMs = new PlayerSettings().LockDelayMs;
        _settings.MaxLockResets = new PlayerSettings().MaxLockResets;
        _settings.NextPreview = new PlayerSettings().NextPreview;
        _records = AppStorage.Load("records.json", () => new PlayerRecords());

        ActionText.RenderTransform = _actionScale;
        ActionText.RenderTransformOrigin = new Point(0.5, 0.5);
        _actionGlow.Color = ((SolidColorBrush)FindResource("AccentBrush")).Color;
        ActionText.Effect = _actionGlow;

        BigHint.RenderTransform = _hintScale;
        BigHint.RenderTransformOrigin = new Point(0.5, 0.5);

        // 标题现在是逐字容器，发光效果挂到外层容器上。
        ResultTitleBox.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = ((SolidColorBrush)FindResource("AccentBrush")).Color,
            BlurRadius = 26,
            ShadowDepth = 0,
            Opacity = 0.55,
        };

        InstallUiSounds();
        InstallZenEditing();
        SizeChanged += (_, _) => SyncVersusGeometry();
        ApplyDisplaySettings();
        ApplyKeyBindings();
        UpdateBestText();
        Meteors.SetLevel(MeteorMenuLevel, 900);
        Anim.FadeIn(MenuRoot, 260);
        PlayMenuIntro();
    }

    /// <summary>菜单元素错开上浮，营造"逐条刷出来"的层次。</summary>
    private void PlayMenuIntro()
    {
        ResetTitleHover();
        Anim.RiseIn(MenuTitle, 28, 480, 30);
        Anim.Breathe(MenuTitle, 0.9, 1.0, 4200, delayMs: 620);
        Anim.RiseIn(MenuSubtitle, 18, 400, 150);
        var buttons = MenuButtons.Children.OfType<FrameworkElement>().ToArray();
        for (var i = 0; i < buttons.Length; i++)
            Anim.SlideIn(buttons[i], 0, 20, 420, 230 + i * 70);
        Anim.RiseIn(BestText, 16, 380, 340);
        UpdateMenuHints();
        if (MenuHints.Visibility == Visibility.Visible) Anim.RiseIn(MenuHints, 14, 360, 420);
    }

    // ---------------------------------------------------------------- 自检接口

    internal void SimulateKey(Key key, bool down)
    {
        var source = PresentationSource.FromVisual(this);
        if (source is null) return;

        RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = down ? Keyboard.PreviewKeyDownEvent : Keyboard.PreviewKeyUpEvent,
        });
    }

    public double EngineSeconds => _engine?.Seconds ?? 0;

    public int EnginePieces => _engine?.PiecesPlaced ?? 0;

    public int EngineScore => _engine?.Score ?? 0;

    internal void OpenSettingsForSmoke() => ShowSettings();

    internal void OpenAboutForSmoke() => ShowAbout();

    internal void StartVersusForSmoke(BotLevel level) => StartVersus(level);

    internal void ShowVersusPickForSmoke() => ShowVersusPick();

    internal void OpenZenForSmoke() => ShowZenSidebar(true);

    /// <summary>自检用：把玩家直接顶出，看回合中场结算页。</summary>
    internal void LoseRoundForSmoke()
    {
        if (_match is null) return;

        var board = _match.Player.Board;
        for (var x = 3; x < 7; x++)
        {
            board[x, Astetrisk.Core.Board.VisibleTopRow] = PieceKind.T;
            board[x, Astetrisk.Core.Board.VisibleTopRow + 1] = PieceKind.T;
        }

        _match.Player.Press(GameAction.HardDrop);
    }

    /// <summary>自检用：让玩家真的消一次行，验证消行音效有没有触发。</summary>
    internal void ForcePlayerClearForSmoke(int rows)
    {
        if (_match is null) return;

        var engine = _match.Player;
        for (var row = Astetrisk.Core.Board.TotalRows - rows; row < Astetrisk.Core.Board.TotalRows; row++)
        for (var x = 0; x < Astetrisk.Core.Board.Width - 1; x++)
            engine.Board[x, row] = PieceKind.T;

        for (var row = Astetrisk.Core.Board.TotalRows - rows; row < Astetrisk.Core.Board.TotalRows; row++)
            engine.Board[Astetrisk.Core.Board.Width - 1, row] = PieceKind.I;

        // 手动把这一手当作"刚锁定的方块"，让引擎结算（会发出 Lock 事件）。
        engine.DebugPlace(PieceKind.I, Rotation.Zero, 0, 0);
        engine.DebugForceLock();
    }

    /// <summary>自检用：亮一下动作文字，看左栏那根下划线。</summary>
    internal void ShowVersusActionForSmoke(string text)
    {
        // 借一个假的四消结果，走和真实消行完全一样的显示路径。
        var now = _clock.ElapsedMilliseconds;
        ShowVersusActionText(
            new LockResult(PieceKind.T, 4, SpinKind.Full, false, 0, 0, 400, true, new[] { 36, 37, 38, 39 }),
            now);
        VsActionText.Text = text;
        VsActionBarScale.ScaleX = 1;
    }

    /// <summary>自检用：让 AI 那边的场地边框亮一下红（垃圾落地的效果）。</summary>
    internal void FlashGarbageForSmoke() =>
        VsAiBoard.Pulse(((SolidColorBrush)FindResource("DangerBrush")).Color, 4000);

    /// <summary>自检用：冻住时钟，方便截图。</summary>
    internal void FreezeForSmoke() => _running = false;

    /// <summary>自检用：截图前收掉失焦遮罩（自检窗口常被控制台抢焦点，否则整片发暗）。</summary>
    internal void ClearFocusOverlayForSmoke() => FocusOverlay.Visibility = Visibility.Collapsed;

    internal string SoundProbe()
    {
        var names = new[] { "move", "rotate", "spin", "soft", "hdrop", "hold", "lose",
            "clear_line", "clear_tetris", "clear_btb", "win", "countdown", "go", "garbage_rise" };
        var parts = names.Select(n => $"{n}={SoundPool.PlayCount(n)}");
        return "snd=" + string.Join(",", parts) +
               $" garbageEvents={_garbageEventCount} " +
               $"garbageLines={SoundPool.PlayCount("garbage_rise")} " +
               $"pulses={VsPlayerBoard.PulseAge}/{VsAiBoard.PulseAge}";
    }

    internal string EscapeProbe()
    {
        var work = SystemParameters.WorkArea;
        var cx = Left + Width / 2;
        var cy = Top + Height / 2;
        var dx = Math.Abs(cx - (work.Left + work.Width / 2));
        var dy = Math.Abs(cy - (work.Top + work.Height / 2));
        var centered = dx < 2 && dy < 2;

        return $"escapeHeld={_escapeHeldAt} running={_running} menu={MenuRoot.Visibility} " +
               $"pos={Left:0},{Top:0} size={Width:0}x{Height:0} centered={centered} offset={dx:0},{dy:0}";
    }

    /// <summary>自检用：给两边塞一点待落垃圾，看警告条画得对不对。</summary>
    internal void QueueGarbageForSmoke(int playerLines, int aiLines)
    {
        if (_match is null) return;

        _match.Player.ReceiveGarbage(playerLines);
        _match.Ai.ReceiveGarbage(aiLines);
        VsPlayerGarbage.InvalidateVisual();
        VsAiGarbage.InvalidateVisual();
    }

    /// <summary>自检用：把可见文本全部列出来，排查"这行字是谁画的"。</summary>
    internal string DumpVisibleText()
    {
        var found = new List<string>();
        var root = (DependencyObject)Content;

        void Walk(DependencyObject node)
        {
            if (node is TextBlock { IsVisible: true } text && !string.IsNullOrWhiteSpace(text.Text))
                found.Add($"{text.Name}:{text.Text}");
            if (node is FrameworkElement { Visibility: Visibility.Collapsed }) return;

            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) Walk(VisualTreeHelper.GetChild(node, i));
        }

        Walk(root);
        return string.Join(" | ", found);
    }

    /// <summary>自检用：把对战跑一节，让 AI 落子、确认对局真的在推进。</summary>
    internal void AdvanceVersusForSmoke(int milliseconds)
    {
        if (_match is null) return;

        var now = _clock.ElapsedMilliseconds;

        for (var i = 0; i < milliseconds; i++)
        {
            _match.Update(1);

            foreach (var matchEvent in _match.DrainEvents()) HandleMatchEvent(matchEvent, now);
            foreach (var gameEvent in _match.DrainPlayerEvents()) HandleVersusEvent(gameEvent, now, true);
            foreach (var gameEvent in _match.DrainAiEvents()) HandleVersusEvent(gameEvent, now, false);
        }

        UpdateVersusHud();
        UpdateWinPips();
        VsPlayerBoard.InvalidateVisual();
        VsAiBoard.InvalidateVisual();
    }

    /// <summary>自检用：用真实路径把整场比赛打到结束（让玩家连着吃垃圾顶出）。</summary>
    internal void FinishVersusForSmoke(bool playerLoses = true)
    {
        if (_match is null) return;

        var now = _clock.ElapsedMilliseconds;
        var loser = playerLoses ? _match.Player : _match.Ai;

        for (var guard = 0; guard < 40 && !_match.IsOver; guard++)
        {
            // 直接压垃圾：走队列的话要"再放两块"才会落，挂机的对手永远不会死。
            loser.DebugApplyGarbage(20);

            for (var t = 0; t < 3000 && _match.Phase == MatchPhase.Round; t++)
            {
                _match.Update(1);
                foreach (var e in _match.DrainEvents()) HandleMatchEvent(e, now);
                _match.DrainPlayerEvents();
                _match.DrainAiEvents();
            }

            for (var t = 0; t < VersusMatch.RoundOverDelayMs + 200 && _match.Phase == MatchPhase.RoundOver; t++)
            {
                _match.Update(1);
                foreach (var e in _match.DrainEvents()) HandleMatchEvent(e, now);
                _match.DrainPlayerEvents();
                _match.DrainAiEvents();
            }
        }

        UpdateVersusHud();
        UpdateWinPips();
        VsPlayerBoard.InvalidateVisual();
        VsAiBoard.InvalidateVisual();
    }

    internal string ScrimProbe() =>
        $"scrim={VsScrim.Opacity:0.00} layer={VsResultLayer.Visibility} " +
        $"panel={VsResultPanel.Visibility} title={VsResultTitleBox.Children.Count} " +
        $"size={VsScrim.ActualWidth:0}x{VsScrim.ActualHeight:0} " +
        $"layerSize={VsResultLayer.ActualWidth:0}x{VsResultLayer.ActualHeight:0} " +
        $"bg={(VsScrim.Background as SolidColorBrush)?.Color}";

    internal string VersusProbe() => _match is null
        ? "versus=none"
        : $"versus=round{_match.RoundNo} wins={_match.PlayerWins}:{_match.AiWins} " +
              $"pending={_match.Player.PendingGarbage}/{_match.Ai.PendingGarbage} " +
          $"ai={_botLevel}/{_match.Ai.PiecesPlaced}块/{_match.Ai.Lines}行 " +
          $"player={_match.Player.PiecesPlaced}块/{_match.Player.Lines}行 " +
          $"board={VsPlayerBoard.ActualWidth:0}x{VsPlayerBoard.ActualHeight:0} " +
          $"meter={VsPlayerGarbage.ActualWidth:0}x{VsPlayerGarbage.ActualHeight:0}" +
          $"@{VsPlayerGarbage.TranslatePoint(new Point(0, 0), this).Y:0}/" +
          $"{VsPlayerBoard.TranslatePoint(new Point(0, 0), this).Y:0} " +
          $"window={Width:0}x{Height:0} " +
          $"need={VersusGrid.DesiredSize.Width:0.#}x{VersusGrid.DesiredSize.Height:0.#} " +
          $"viewbox={VersusRoot.ActualWidth:0.#} [{VersusWidthProbe}] work={SystemParameters.WorkArea.Width:0.#}";

    /// <summary>自检用：模拟把鼠标移到标题上。</summary>
    internal void HoverTitleForSmoke()
    {
        OnTitleEnter(MenuTitle, new MouseEventArgs(Mouse.PrimaryDevice, 0));
        MenuTitleUnderline.Opacity = 1;   // 动画在无渲染的冒烟截图里不一定推进，直接落定
    }

    internal string TitleHoverProbe() =>
        $"hover=({((SolidColorBrush)MenuTitle.Foreground).Color})/({MenuTitleUnderline.Opacity})/{MenuSubtitle.Text}";

    /// <summary>自检用：直接进入某个动作的"按任意键"状态。</summary>
    internal void StartRebindForSmoke(GameAction action)
    {
        _rebinding = action;
        RefreshSettingsRows();
    }

    /// <summary>自检用：当前键位是不是自定义过（主菜单提示是否隐藏）。</summary>
    internal bool KeysCustomized => KeyBindings.IsCustomized(_settings);

    internal bool MenuHintVisible => MenuHints.Visibility == Visibility.Visible;

    internal string KeyNameFor(GameAction action) => KeyBindings.Describe(KeyBindings.Load(_settings)[action]);

    /// <summary>自检用：把设置里的第一个分组展开。</summary>
    internal void ExpandFirstSettingSection()
    {
        foreach (var wrapper in SettingsRows.Children.OfType<StackPanel>())
        {
            if (wrapper.Children.Count < 2 || wrapper.Children[1] is not StackPanel body) continue;
            body.Visibility = Visibility.Visible;
            break;
        }
    }

    internal void ForceFinishForSmoke() => Finish(cleared: true);

    public bool IsRunning => _running;

    /// <summary>自检用：报告窗口图标是否加载成功（标题栏 / 任务栏读的是这个）。</summary>
    public string IconProbe()
    {
        var icon = Icon as System.Windows.Media.Imaging.BitmapFrame;
        return icon is null ? "none" : $"{icon.PixelWidth}x{icon.PixelHeight}";
    }

    /// <summary>自检用：报告场地和左右侧栏的横向位置，用来验证布局没被撑开。</summary>
    public string LayoutProbe()
    {
        var board = Board.TranslatePoint(new Point(0, 0), this).X;
        var hold = HoldPreview.TranslatePoint(new Point(0, 0), this).X;
        var next = Next1.TranslatePoint(new Point(0, 0), this).X;
        return $"board={board:0.0} hold={hold:0.0} next={next:0.0} " +
               $"solo={Board.ActualWidth:0.#}x{Board.ActualHeight:0.#} [{Board.MeasureProbe}]";
    }

    /// <summary>自检用：把第一行（DAS）的滑条向右拨一格，验证 控件 → 设置 → 存档 的链路。</summary>
    internal void ClickFirstSettingPlus()
    {
        foreach (var wrapper in SettingsRows.Children.OfType<StackPanel>())
        {
            if (wrapper.Children.Count < 2 || wrapper.Children[1] is not StackPanel body) continue;

            foreach (var row in body.Children.OfType<Grid>())
            {
                if (row.Children.OfType<Slider>().FirstOrDefault() is not { } slider) continue;

                slider.Value = Math.Min(slider.Maximum, slider.Value + slider.TickFrequency);
                return;
            }
        }
    }

    // ---------------------------------------------------------------- 模式切换

    private void OnStartFortyLines(object sender, RoutedEventArgs e) => StartGame(GameMode.FortyLines);

    private void OnStartZen(object sender, RoutedEventArgs e) => StartGame(GameMode.Zen);

    private void OnSettings(object sender, RoutedEventArgs e) => ShowSettings();

    private void OnResultRetry(object sender, RoutedEventArgs e) => StartGame(_mode);

    private void OnResultMenu(object sender, RoutedEventArgs e) => ShowMenu();

    private void OnSettingsDone(object sender, RoutedEventArgs e) => ShowMenu();

    public void StartGame(GameMode mode)
    {
        _mode = mode;
        _match = null;
        _bot = null;
        VersusRoot.Visibility = Visibility.Collapsed;
        VersusPickRoot.Visibility = Visibility.Collapsed;
        VsPlayerBoard.Engine = null;
        VsAiBoard.Engine = null;

        var config = new GameConfig
        {
            Mode = mode,
            RequiredLines = mode == GameMode.FortyLines ? 40 : int.MaxValue,
            GravityMsPerCell = mode == GameMode.FortyLines
                ? _settings.FortyLinesGravityMs
                : ZenGravity.MsAt(_settings.ZenGravityPreset),
            LockDelayMs = _settings.LockDelayMs,
            MaxLockResets = _settings.MaxLockResets,
            // 自动固定只对 Zen 开放（40L / 对战必须按标准规则锁定）。
            AutoLock = mode != GameMode.Zen || _settings.AutoLock,
            DasMs = _settings.DasMs,
            ArrMs = _settings.ArrMs,
            TapGuardMs = _settings.TapGuardMs,
            Sdf = _settings.Sdf,
            NextPreview = _settings.NextPreview,
            ReadyMs = CountdownStepMs * 3,
            AllowHold = true,
            Clutch = true,
            GravityPreset = mode == GameMode.Zen
                ? ZenGravity.NameAt(_settings.ZenGravityPreset)
                : "Fixed",
        };

        _engine = new GameEngine(config, Environment.TickCount & 0x7FFFFFFF);
        Board.Engine = _engine;
        Board.ResetEffects();
        ApplyDisplaySettings();

        _running = true;
        _lastFrameMs = _clock.ElapsedMilliseconds;
        _hudAtMs = 0;
        _actionHideAtMs = 0;
        _hintHideAtMs = 0;
        _countdownShown = 0;
        _escapeHeldAt = -1;
        FocusOverlay.Visibility = Visibility.Collapsed;

        if (MenuRoot.Visibility == Visibility.Visible) Anim.FadeOut(MenuRoot, 140);
        if (SettingsRoot.Visibility == Visibility.Visible) Anim.FadeOut(SettingsRoot, 120);
        Anim.ZoomIn(GameRoot, 0.97, 260);
        Meteors.SetLevel(MeteorGameLevel);
        ResultPanel.Visibility = Visibility.Collapsed;
        SoloResultLayer.Visibility = Visibility.Collapsed;
        ZenPanel.Visibility = Visibility.Collapsed;
        ZenTab.Visibility = mode == GameMode.Zen ? Visibility.Visible : Visibility.Collapsed;
        Board.ZenEditing = mode == GameMode.Zen;
        Board.Cursor = mode == GameMode.Zen ? Cursors.Cross : Cursors.Arrow;
        Fx.Reset();

        ResultDim.BeginAnimation(UIElement.OpacityProperty, null);
        ResultDim.Opacity = 0;
        LinesLabel.Text = mode == GameMode.FortyLines ? "LINES" : "TOTAL";
        ActionPanel.Opacity = 0;
        BigHint.Opacity = 0;
        ActionText.Text = string.Empty;

        UpdateHud();

        // 侧栏错峰入场：HOLD 先冒头，NEXT 一条条跟上。
        Anim.RiseIn(HoldPreview, 10, 320, 40);
        for (var i = 0; i < NextPreviews.Length; i++)
            Anim.RiseIn(NextPreviews[i], 10, 320, 70 + i * 45);

        Board.InvalidateVisual();
        Focus();
    }

    // ================================================================ 对战

    private void OnVersus(object sender, RoutedEventArgs e) => ShowVersusPick();

    private void ShowVersusPick()
    {
        _running = false;
        MenuRoot.Visibility = Visibility.Collapsed;
        VersusPickRoot.Visibility = Visibility.Visible;
        Anim.FadeIn(VersusPickRoot, 160);
        Anim.RiseIn(DifficultyButtons, 14, 280);
        UpdateMenuHints();
    }

    private void OnVersusPickCancel(object sender, RoutedEventArgs e)
    {
        VersusPickRoot.Visibility = Visibility.Collapsed;
        ShowMenu();
    }

    private void OnStartVersusEasy(object sender, RoutedEventArgs e) => StartVersus(BotLevel.Easy);

    private void OnStartVersusNormal(object sender, RoutedEventArgs e) => StartVersus(BotLevel.Normal);

    private void OnStartVersusHard(object sender, RoutedEventArgs e) => StartVersus(BotLevel.Hard);

    private void OnVersusRetry(object sender, RoutedEventArgs e) => StartVersus(_botLevel);

    private void OnVersusMenu(object sender, RoutedEventArgs e) => ShowMenu();

    private GameConfig MakeVersusConfig() => new()
    {
        Mode = GameMode.Versus,
        RequiredLines = int.MaxValue,
        // 重力直接用单人 40L 的设置：两边手感完全一致，不会"换个模式像换了个游戏"。
        GravityMsPerCell = _settings.FortyLinesGravityMs,
        LockDelayMs = _settings.LockDelayMs,
        MaxLockResets = _settings.MaxLockResets,
        DasMs = _settings.DasMs,
        ArrMs = _settings.ArrMs,
        TapGuardMs = _settings.TapGuardMs,
        Sdf = _settings.Sdf,
        NextPreview = _settings.NextPreview,
        ReadyMs = CountdownStepMs * 3,
        AllowHold = true,
        // Clutch Clear：只有"刚消了行"才允许把下一个方块顶到堆叠上方，否则就是顶出。
        Clutch = true,
    };

    private void StartVersus(BotLevel level)
    {
        _mode = GameMode.Versus;
        _botLevel = level;

        var seed = Environment.TickCount & 0x7FFFFFFF;
        _match = new VersusMatch(MakeVersusConfig(), MakeVersusConfig(), seed);
        _bot = new VersusBot(_match.Ai, level, seed ^ 0x5F3759DF);
        _match.AiDriver = _bot.Update;

        _engine = _match.Player;

        Board.Engine = null;
        Board.ResetEffects();
        VsPlayerBoard.Engine = _match.Player;
        VsAiBoard.Engine = _match.Ai;
        VsPlayerBoard.ResetEffects();
        VsAiBoard.ResetEffects();
        VsPlayerFx.Reset();
        VsAiFx.Reset();

        VsPlayerGarbage.Engine = _match.Player;
        VsAiGarbage.Engine = _match.Ai;

        _vsNextPreviews = new[] { VsNext1, VsNext2, VsNext3, VsNext4, VsNext5 };

        _running = true;
        _lastFrameMs = _clock.ElapsedMilliseconds;
        _hudAtMs = 0;
        _actionHideAtMs = 0;
        _hintHideAtMs = 0;
        _vsHintHideAtMs = 0;
        _countdownShown = 0;
        _escapeHeldAt = -1;
        FocusOverlay.Visibility = Visibility.Collapsed;

        MenuRoot.Visibility = Visibility.Collapsed;
        SettingsRoot.Visibility = Visibility.Collapsed;
        VersusPickRoot.Visibility = Visibility.Collapsed;
        GameRoot.Visibility = Visibility.Collapsed;
        VsResultPanel.Visibility = Visibility.Collapsed;
        VsBigHint.Opacity = 0;
        VsAttackText.Opacity = 0;
        VsCenterPanel.Opacity = 1;
        ShowScrim(false);

        Meteors.SetLevel(MeteorGameLevel);

        VsDifficultyText.Text = level switch
        {
            BotLevel.Easy => "EASY",
            BotLevel.Normal => "NORMAL",
            _ => "HARD",
        };

        BuildWinPips();
        ApplyDisplaySettings();

        VersusRoot.Visibility = Visibility.Visible;
        SyncVersusGeometry();

        // 等这一轮布局跑完再量内容宽度 —— 刚切成可见时 ActualWidth 还是 0，
        // 直接量会把"窗口里非内容的那一圈"算少，窗口也就补不够。
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Loaded,
            new Action(EnsureVersusWidth));
        Anim.ZoomIn(VersusRoot, 0.97, 240);

        Anim.RiseIn(VsHoldPreview, 10, 300, 40);
        for (var i = 0; i < _vsNextPreviews.Length; i++)
            Anim.RiseIn(_vsNextPreviews[i], 10, 300, 80 + i * 45);

        UpdateVersusHud();
        VsPlayerBoard.InvalidateVisual();
        VsAiBoard.InvalidateVisual();
        Focus();
    }

    /// <summary>
    /// 对战的场地尺寸要和单人一致。
    ///
    /// 对战整块内容外面套了 Viewbox，它按"无限大"去量里面的东西，BoardView 就会直接顶到
    /// MaxCellSize（32 DIP），比单人（受窗口高度限制）胖一圈；Viewbox 又只会缩小不会放大，
    /// 于是对战永远是最胖的那个、还因为要给溢出区留位置而显得往下坐。
    ///
    /// 这里按单人同一套规则算出格子大小，直接给两块场地设死 Width/Height，
    /// 再给内层 Grid 加上下边距把溢出区的位置留出来 ——
    /// 两边场地一样大、都在窗口里垂直居中、标签也和网格顶部对齐。
    /// </summary>
    private void SyncVersusGeometry()
    {
        // 用**客户区**高度（ActualHeight 含标题栏），这样算出来的格子大小和单人完全一致：
        // 单人的 BoardView 也是拿客户区高度当约束的。
        var clientHeight = Content is FrameworkElement root && root.ActualHeight > 0
            ? root.ActualHeight
            : ActualHeight;

        var available = clientHeight - 40;                    // 上下各留 20 的呼吸空间（DIP）
        var rows = Astetrisk.Core.Board.VisibleRows + BoardView.MaxOverflowRows * 2;

        // 和 BoardView.MeasureOverride 一样按物理像素取整，两边的格子大小才会完全一致。
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;

        var cell = Math.Floor(Math.Min(BoardView.MaxCellSize, available / rows) * scale) / scale;
        if (cell <= 4) return;

        var fieldWidth = cell * Astetrisk.Core.Board.Width;
        var fieldHeight = cell * Astetrisk.Core.Board.VisibleRows;

        foreach (var board in new[] { VsPlayerBoard, VsAiBoard })
        {
            board.Width = fieldWidth;
            board.Height = fieldHeight;
        }

        var band = cell * BoardView.MaxOverflowRows;
        VersusGrid.Margin = new Thickness(0, band, 0, band);
    }

    /// <summary>
    /// 窗口太窄装不下两块场地时，把窗口**加宽**（上限是工作区的 98%）。
    ///
    /// 对战整块内容套着 Viewbox（只缩不放），装不下就会等比缩小 —— 场地也就跟着变小，
    /// 看起来和单人不一样大。这里按内容的自然宽度把窗口补够，场地就能保持单人那个尺寸。
    /// 高度不用动：格子大小本来就是按窗口高度算出来的，加宽不会改变它。
    /// </summary>
    /// <summary>自检用：最近一次"补窗口宽度"的输入。</summary>
    internal string VersusWidthProbe { get; private set; } = "none";

    private void EnsureVersusWidth()
    {
        if (!IsLoaded || VersusRoot.Child is not FrameworkElement content) return;

        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // 窗口宽度里有多少是"非内容"的（根布局留白 + Viewbox 自己的 margin）。
        // 直接量出来最准 —— 写死 28 会少算一圈，最后还是会被 Viewbox 缩小一点点。
        var overhead = VersusRoot.ActualWidth > 0
            ? Math.Max(0, Width - VersusRoot.ActualWidth)
            : 36;

        var need = content.DesiredSize.Width + overhead + 4;
        VersusWidthProbe = $"need={need:0.#} overhead={overhead:0.#} w={Width:0.#}";
        if (need <= 0 || need <= Width) return;

        var work = SystemParameters.WorkArea;
        var target = Math.Min(need, work.Width * 0.98);
        if (target <= Width + 4) return;

        Width = target;
        Left = work.Left + (work.Width - Width) / 2;
        if (Left < work.Left) Left = work.Left;
        if (Left + Width > work.Right) Left = Math.Max(work.Left, work.Right - Width);
        if (Top + Height > work.Bottom) Top = Math.Max(work.Top, work.Bottom - Height);
    }

    private void BuildWinPips()
    {
        _playerPips.Clear();
        _aiPips.Clear();
        PlayerWinPips.Children.Clear();
        AiWinPips.Children.Clear();

        for (var i = 0; i < VersusMatch.DefaultWinsNeeded; i++)
        {
            var playerPip = NewPip();
            _playerPips.Add(playerPip);
            PlayerWinPips.Children.Add(playerPip);

            var aiPip = NewPip();
            _aiPips.Add(aiPip);
            AiWinPips.Children.Add(aiPip);
        }

        TrimPipTail(_playerPips);
        TrimPipTail(_aiPips);
        UpdateWinPips();
    }

    /// <summary>比分格：横着的长方形，互相不留缝，连成一条整块。</summary>
    private Border NewPip() => new()
    {
        Width = 12,
        Height = 9,
        Margin = new Thickness(0),
        Background = (Brush)FindResource("PanelBorderBrush"),
    };

    /// <summary>无缝排列：所有格子都不留边距，拼成一整条。</summary>
    private static void TrimPipTail(IReadOnlyList<Border> pips)
    {
        foreach (var pip in pips) pip.Margin = new Thickness(0);
    }

    private void UpdateWinPips()
    {
        if (_match is null) return;

        var accent = (Brush)FindResource("AccentBrush");
        var danger = (Brush)FindResource("DangerBrush");
        var empty = (Brush)FindResource("PanelBorderBrush");

        for (var i = 0; i < _playerPips.Count; i++)
        {
            _playerPips[i].Background = i < _match.PlayerWins ? accent : empty;
            _aiPips[i].Background = i < _match.AiWins ? danger : empty;
        }
    }

    private void TickVersus(int deltaMs, long now)
    {
        var match = _match;
        if (match is null) return;

        for (var i = 0; i < deltaMs; i++) match.Update(1);

        foreach (var matchEvent in match.DrainEvents()) HandleMatchEvent(matchEvent, now);
        foreach (var gameEvent in match.DrainPlayerEvents()) HandleVersusEvent(gameEvent, now, true);
        foreach (var gameEvent in match.DrainAiEvents()) HandleVersusEvent(gameEvent, now, false);

        UpdateVsCountdown(now);
        UpdateVsHint(now);
        UpdateWinPips();
    }

    private void HandleMatchEvent(MatchEvent matchEvent, long now)
    {
        switch (matchEvent.Kind)
        {
            case MatchEventKind.RoundStart:
                VsResultPanel.Visibility = Visibility.Collapsed;
                VsRoundPanel.Visibility = Visibility.Collapsed;
                ShowScrim(false);
                VsRoundText.Text = $"ROUND {matchEvent.RoundNo}";
                VsCenterPanel.Opacity = 1;
                ShowVsHint("ROUND " + matchEvent.RoundNo, now, 900);
                break;

            case MatchEventKind.RoundEnd:
                UpdateWinPips();
                ShowRoundBreak(matchEvent);
                break;

            case MatchEventKind.MatchEnd:
                ShowVersusResult(matchEvent.Winner);
                break;
        }
    }

    /// <summary>
    /// 结算幕布：90% 黑先淡进来把画面压下去，文字再浮上来，沉浸感强一点。
    /// </summary>
    /// <summary>幕布的世代号：淡出动画的回调只在"还是最新那一次"时才真的收起。</summary>
    private int _scrimToken;

    private static bool _uiSoundsInstalled;

    /// <summary>自检用：最近一次旋转按下之后的判定结果。</summary>
    internal string LastRotationProbe = "none";

    /// <summary>这一手旋转时已经播过 spin 音效了，固定时不用再补一声。</summary>
    private bool _spinSoundPlayed;

    private void ShowScrim(bool show)
    {
        // 注意：这里不能直接用 Anim.FadeOut —— 它会把元素本身的 Visibility 设成 Collapsed，
        // 而且被替换掉的旧动画照样会触发 Completed，于是"上一轮的淡出"会把这一轮刚亮起来的
        // 幕布再次隐藏掉（结算页看不到压黑的根因）。
        var token = ++_scrimToken;

        if (show)
        {
            VsResultLayer.Visibility = Visibility.Visible;
            VsScrim.Visibility = Visibility.Visible;
            VsScrim.BeginAnimation(
                UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut,
                    },
                });
            return;
        }

        if (VsResultLayer.Visibility != Visibility.Visible) return;

        var fade = new System.Windows.Media.Animation.DoubleAnimation(
            1, 0, TimeSpan.FromMilliseconds(150));

        fade.Completed += (_, _) =>
        {
            if (token != _scrimToken) return;
            VsScrim.Visibility = Visibility.Collapsed;
            VsResultLayer.Visibility = Visibility.Collapsed;
        };

        VsScrim.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>
    /// 把标题拆成一个个独立的字母，逐字从下往上"排"出来（结算页用）。
    ///
    /// 每个字母外面套一个裁切框（ClipToBounds + 贴顶），字母自己从框底下滑上来，
    /// 露一条就往上走一条 —— 全程没有缩放、没有透明度闪烁，边缘永远是硬的。
    /// </summary>
    private List<TextBlock> SplashTitle(Panel host, string text, Brush brush, double fontSize,
        double startDelayMs, double staggerMs = 24)
    {
        host.Children.Clear();
        var letters = new List<TextBlock>();

        // 滑行距离给足一整个行高（比字高的部分会被裁切框吃掉），
        // 这样无论字体度量怎么变，起始状态都一定是"完全看不见"。
        var distance = fontSize * 1.5;

        foreach (var ch in text)
        {
            var letter = new TextBlock
            {
                Text = ch == ' ' ? "\u00A0" : ch.ToString(),
                FontFamily = AppFonts.Display,
                FontSize = fontSize,
                Foreground = brush,
            };

            var clip = new Border
            {
                ClipToBounds = true,
                Child = letter,
                VerticalAlignment = VerticalAlignment.Top,
            };

            host.Children.Add(clip);
            letters.Add(letter);
        }

        for (var i = 0; i < letters.Count; i++)
            Anim.MaskSlide(letters[i], startDelayMs + i * staggerMs, distance);

        return letters;
    }

    /// <summary>每回合打完的中场结算：停 1.8 秒，告诉玩家这局谁赢、比分多少。</summary>
    private void ShowRoundBreak(MatchEvent matchEvent)
    {
        if (_match is null) return;

        VsRoundPanelTitle.Text = $"ROUND {matchEvent.RoundNo}";
        var winnerText = matchEvent.Winner switch
        {
            1 => "YOU WIN",
            2 => "AI WINS",
            _ => "DRAW",
        };
        var winnerBrush = (Brush)FindResource(matchEvent.Winner == 1
            ? "AccentBrush"
            : matchEvent.Winner == 2 ? "DangerBrush" : "TextBrush");
        VsRoundPanelScore.Text = $"{_match.PlayerWins} : {_match.AiWins}";

        VsRoundPanel.Visibility = Visibility.Visible;
        VsCenterPanel.Opacity = 0;
        VsBigHint.Opacity = 0;

        VsRoundPanelRule.Fill = winnerBrush;

        ShowScrim(true);
        Anim.RiseIn(VsRoundPanelTitle, 10, 260, 140);
        Anim.GrowLine(VsRoundPanelRule, 150, 300);

        var letters = SplashTitle(VsRoundPanelWinnerBox, winnerText, winnerBrush, 56, 200);
        Anim.RiseIn(VsRoundPanelScore, 14, 340, 240 + letters.Count * 34 + 90);

        // 整场已经打完的话，声音交给最终结算页，别响两遍。
        if (!_match.IsOver)
            SoundPool.Play(matchEvent.Winner == 1 ? "win" : matchEvent.Winner == 2 ? "lose" : "countdown");
    }

    private void ShowVersusResult(int winner)
    {
        if (_match is null) return;

        VsResultPanel.Visibility = Visibility.Visible;
        VsRoundPanel.Visibility = Visibility.Collapsed;
        VsActionPanel.Opacity = 0;
        VsCenterPanel.Opacity = 0;
        VsBigHint.Opacity = 0;

        var titleBrush = (Brush)FindResource(winner == 1 ? "AccentBrush" : "DangerBrush");
        VsResultDetail.Text = $"{_match.PlayerWins} : {_match.AiWins} · {_botLevel.ToString().ToUpperInvariant()}";

        SoundPool.Play(winner == 1 ? "win" : "lose");

        VsResultRule.Fill = titleBrush;

        ShowScrim(true);
        Anim.RiseIn(VsResultTag, 10, 280, 140);
        Anim.GrowLine(VsResultRule, 160, 320);

        var letters = SplashTitle(VsResultTitleBox, winner == 1 ? "YOU WIN" : "AI WINS", titleBrush, 64, 220, 22);
        Anim.RiseIn(VsResultDetail, 14, 300, 220 + letters.Count * 22 + 90);
    }

    private void HandleVersusEvent(GameEvent gameEvent, long now, bool isPlayer)
    {
        var board = isPlayer ? VsPlayerBoard : VsAiBoard;
        var fx = isPlayer ? VsPlayerFx : VsAiFx;
        var volume = isPlayer ? 1f : AiSoundVolume;

        switch (gameEvent.Kind)
        {
            case GameEventKind.Started:
                // 两边引擎都会发 Started，只让玩家这边播一次，否则 GO 会响两下。
                if (!isPlayer) break;
                _countdownShown = 0;
                ShowVsHint("GO", now, 480);
                SoundPool.Play("go");
                break;

            case GameEventKind.Ready:
                _countdownShown = 0;
                break;

            case GameEventKind.Lock:
                if (gameEvent.Lock is not { } result) break;

                // 刚放下的那一块曝光闪一下（两边都要，AI 的操作也得看得见）。
                var lockedCells = (isPlayer ? _match.Player : _match.Ai).LastLockCells;
                if (lockedCells.Length > 0) board.FlashLocked(lockedCells);

                if (isPlayer) CascadeVersusPreviews();

                if (result.Lines > 0)
                {
                    board.FlashRows(result.ClearedRows, result.Lines >= 4 ? 240 : 190);
                    SoundPool.Play(
                        result.Spin != SpinKind.None || result.Lines >= 4 ? "clear_tetris" : "clear_line",
                        volume);
                    if (result.B2b > 1) SoundPool.Play("clear_btb", volume);

                    PlayVersusClearEffects(result, fx, board, isPlayer);

                    if (isPlayer)
                    {
                        ShowVersusActionText(result, now);
                        Anim.Pop(VsScoreText, 0.16, 180);
                        Anim.Pop(VsLinesText, 0.18, 180);
                    }
                }
                else
                {
                    if (result.Spin != SpinKind.None) SoundPool.Play("spin", volume);
                    if (isPlayer) ShowVersusActionText(result, now);
                }

                if (!isPlayer) SoundPool.Play("hdrop", volume * 0.8f);
                if (isPlayer) _spinSoundPlayed = false;

                break;

            case GameEventKind.Garbage:
                // 一批垃圾开始往上压：警告条重画 + 场地边缘闪一下红。
                // 音效不在这里，下面每一行单独播。
                (isPlayer ? VsPlayerGarbage : VsAiGarbage).InvalidateVisual();
                _garbageEventCount++;
                board.Pulse(((SolidColorBrush)FindResource("DangerBrush")).Color, 360);
                break;

            case GameEventKind.GarbageLine:
                // 每压上来一行响一下（素材本身就是一声短促的"嗒"，后面带静音尾巴）。
                SoundPool.Play("garbage_rise", volume * 0.8f);
                (isPlayer ? VsPlayerGarbage : VsAiGarbage).InvalidateVisual();
                break;

            case GameEventKind.Attack:
                // 打出去的伤害直接标在中间的比分下面。
                ShowVsAttack(gameEvent.Value, isPlayer, now, volume);
                break;
        }
    }

    /// <summary>对战的消行粒子：和单人共用 FxLayer，只是各挂各的场地。</summary>
    private void PlayVersusClearEffects(LockResult result, FxLayer fx, BoardView board, bool isPlayer)
    {
        var rows = result.ClearedRows
            .Select(row => row - Core.Board.VisibleTopRow)
            .Where(row => row >= 0 && row < Core.Board.VisibleRows)
            .ToArray();

        var accent = ((SolidColorBrush)FindResource("AccentBrush")).Color;
        var gold = ((SolidColorBrush)FindResource("GoldBrush")).Color;

        if (result.AllClear)
        {
            fx.Burst(FxKind.AllClear, rows, gold);
            board.Pulse(gold, 620);
        }
        else if (result.Lines >= 4)
        {
            fx.Burst(FxKind.Quad, rows, accent);
            board.Pulse(accent, 420);
        }

        if (result.Spin != SpinKind.None) BurstSpinAt(board, isPlayer ? _match!.Player : _match!.Ai, result, fx);
        if (result.B2b > 1) fx.Burst(FxKind.BigB2b, rows, accent);
        if (result.Combo >= 5) fx.Burst(FxKind.Combo, rows, accent);

        // 玩家自己的消行才提亮流星雨；AI 消行不提亮，免得画面一直闪。
        if (isPlayer) Meteors.Pulse(result.Lines >= 4 || result.Spin != SpinKind.None ? 1.0 : 0.42);
    }

    private void ShowVersusActionText(LockResult result, long now)
    {
        var text = GameText.Describe(result);
        if (text.Length == 0) return;

        VsActionText.Text = text;
        VsActionPanel.Opacity = 1;
        _vsActionHideAtMs = now + 900;
        Anim.Pop(VsActionText, 0.12, 170);

        VsActionBarScale.ScaleX = 0;
        VsActionBar.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        VsActionBarScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void CascadeVersusPreviews()
    {
        for (var i = 0; i < _vsNextPreviews.Length; i++)
            Anim.Pop(_vsNextPreviews[i], 0.10, 170, i * 28);
    }

    /// <summary>亮一下"这一手打出去 / 挨了多少行"，1 秒后淡出。</summary>
    private void ShowVsAttack(int lines, bool isPlayer, long now, float volume)
    {
        if (lines <= 0) return;

        VsAttackText.Text = isPlayer ? $"+{lines}" : $"-{lines}";
        VsAttackText.Foreground = (Brush)FindResource(isPlayer ? "AccentBrush" : "DangerBrush");
        VsAttackText.Opacity = 1;
        _vsAttackHideAtMs = now + 1000;

        Anim.RiseIn(VsAttackText, 8, 220);
        Anim.Pop(VsAttackText, 0.18, 200);
    }

    private void ShowVsHint(string text, long now, long durationMs)
    {
        VsBigHint.Text = text;
        VsBigHint.Opacity = 1;
        _vsHintHideAtMs = now + durationMs;

        // 大提示期间把中间的 VS 块淡掉，不然"3/2/1/GO"会和 VS 叠在一起。
        VsCenterPanel.Opacity = 0;
    }

    private void UpdateVsHint(long now)
    {
        if (VsBigHint.Opacity <= 0) return;

        var remaining = _vsHintHideAtMs - now;
        if (remaining <= 0)
        {
            VsBigHint.Opacity = 0;
            if (VsResultPanel.Visibility != Visibility.Visible) VsCenterPanel.Opacity = 1;
            return;
        }

        if (remaining < 180) VsBigHint.Opacity = remaining / 180.0;

        if (VsActionPanel.Opacity > 0)
        {
            if (VsAttackText.Opacity > 0)
        {
            var attackRemaining = _vsAttackHideAtMs - now;
            VsAttackText.Opacity = attackRemaining <= 0
                ? 0
                : Math.Min(1, attackRemaining / 260.0);
        }

        var actionRemaining = _vsActionHideAtMs - now;
            VsActionPanel.Opacity = actionRemaining <= 0 ? 0 : Math.Min(1, actionRemaining / 260.0);
        }
    }

    private void UpdateVsCountdown(long now)
    {
        if (_match is null) return;

        var player = _match.Player;
        if (player.State != PlayState.Ready) return;

        var step = (int)Math.Ceiling(player.ReadyRemainingMs / (double)CountdownStepMs);
        step = Math.Clamp(step, 1, 3);
        if (step == _countdownShown) return;

        _countdownShown = step;
        ShowVsHint(step.ToString(), now, CountdownStepMs + 60);
        SoundPool.Play("countdown");
    }

    private void UpdateVersusGarbageMeters(long now)
    {
        if (_match is null) return;

        VsPlayerGarbage.InvalidateVisual();
        VsAiGarbage.InvalidateVisual();
    }

    private void UpdateVersusHud()
    {
        if (_match is null) return;

        VsLinesText.Text = _match.Player.Lines.ToString();
        VsScoreText.Text = _match.Player.Score.ToString();
        VsAiLinesText.Text = _match.Ai.Lines.ToString();
        VsAiPpsText.Text = _match.Ai.Pps.ToString("0.00");
        VsPpsText.Text = _match.Player.Pps.ToString("0.00");
        VsPiecesText.Text = _match.Player.PiecesPlaced.ToString();

        UpdateStreakBadges(_match.Player, VsB2bText, VsComboText);
        UpdateStreakBadges(_match.Ai, VsAiB2bText, VsAiComboText);
        VsAiIncomingText.Text = _match.Ai.PendingGarbage.ToString();
        VsRoundText.Text = $"ROUND {_match.RoundNo}";

        var elapsed = TimeSpan.FromMilliseconds(_match.Player.ElapsedMs);
        VsTimeText.Text = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}.{elapsed.Milliseconds:000}";

        var player = _match.Player;
        VsHoldPreview.Kind = player.HoldPiece;
        var queue = player.NextQueue;
        for (var i = 0; i < _vsNextPreviews.Length; i++)
            _vsNextPreviews[i].Kind = i < queue.Count ? queue[i] : null;
    }

    /// <summary>重开当前模式（对战要带着难度一起重开）。</summary>
    private void RestartCurrent()
    {
        if (_mode == GameMode.Versus) StartVersus(_botLevel);
        else StartGame(_mode);
    }

    private void ShowMenu()
    {
        _running = false;
        _engine = null;
        Board.ZenEditing = false;
        Board.Cursor = Cursors.Arrow;
        _match = null;
        _bot = null;
        Board.Engine = null;
        Board.ResetEffects();
        VsPlayerBoard.Engine = null;
        VsAiBoard.Engine = null;
        VsPlayerBoard.ResetEffects();
        VsAiBoard.ResetEffects();
        GameRoot.Visibility = Visibility.Collapsed;
        VersusRoot.Visibility = Visibility.Collapsed;
        VersusPickRoot.Visibility = Visibility.Collapsed;
        SettingsRoot.Visibility = Visibility.Collapsed;
        AboutRoot.Visibility = Visibility.Collapsed;
        SoloResultLayer.Visibility = Visibility.Collapsed;
        ZenTab.Visibility = Visibility.Collapsed;
        ZenPanel.Visibility = Visibility.Collapsed;
        ShowScrim(false);
        Anim.FadeIn(MenuRoot, 180);
        Meteors.SetLevel(MeteorMenuLevel);
        PlayMenuIntro();
        UpdateBestText();
        Board.InvalidateVisual();
    }

    // ---------------------------------------------------------------- Zen 侧栏

    /// <summary>Zen 侧栏：展开/收起。只在对局中是 ZEN 模式时才给入口。</summary>
    private void ShowZenSidebar(bool show)
    {
        if (show && _mode != GameMode.Zen) return;

        if (show)
        {
            BuildZenRows();
            ZenPanel.Visibility = Visibility.Visible;
            ZenTab.Visibility = Visibility.Collapsed;
            Anim.SlideIn(ZenPanel, 24, 0, 220);
            return;
        }

        SaveZenSettings();
        ZenPanel.Visibility = Visibility.Collapsed;
        if (_mode == GameMode.Zen && GameRoot.Visibility == Visibility.Visible)
            ZenTab.Visibility = Visibility.Visible;
    }

    private void OnZenTabClick(object sender, RoutedEventArgs e) => ShowZenSidebar(true);

    private void OnZenCloseClick(object sender, RoutedEventArgs e) => ShowZenSidebar(false);

    /// <summary>侧栏里的面板：重力档位 + 手感 + 显示，改完立刻作用到正在跑的引擎。</summary>
    private void BuildZenRows()
    {
        ZenRows.Children.Clear();

        ZenChoice("GRAVITY", "下落速度", ZenGravity.Names,
            () => _settings.ZenGravityPreset,
            v =>
            {
                _settings.ZenGravityPreset = v;
                ApplyZenLive();
            });

        ZenSlider("DAS", "横移延迟", 0, 300, 5,
            () => _settings.DasMs, v => { _settings.DasMs = v; ApplyZenLive(); },
            v => v == 0 ? "0 MS" : $"{v} MS");

        ZenSlider("ARR", "横移连发", 0, 200, 5,
            () => _settings.ArrMs, v => { _settings.ArrMs = v; ApplyZenLive(); },
            v => v == 0 ? "INSTANT" : $"{v} MS");

        ZenSlider("TAP GUARD", "轻点保护", 0, 300, 10,
            () => _settings.TapGuardMs, v => { _settings.TapGuardMs = v; ApplyZenLive(); },
            v => v == 0 ? "OFF" : $"{v} MS");

        ZenSlider("SOFT DROP", "软降速度", 0, 60, 5,
            () => _settings.Sdf, v => { _settings.Sdf = v; ApplyZenLive(); },
            v => v == 0 ? "INFINITE" : $"{v}x");

        AddToggle(ZenRows, "AUTO LOCK", "自动固定", () => _settings.AutoLock,
            v => { _settings.AutoLock = v; ApplyZenLive(); });

        AddToggle(ZenRows, "GHOST", "幻影块", () => _settings.ShowGhost,
            v => { _settings.ShowGhost = v; ApplyZenLive(); });

        AddToggle(ZenRows, "GRID", "网格", () => _settings.ShowGrid,
            v => { _settings.ShowGrid = v; ApplyZenLive(); });

        AddToggle(ZenRows, "CELL LINES", "格子描边", () => _settings.ShowCellLines,
            v => { _settings.ShowCellLines = v; ApplyZenLive(); });
    }

    /// <summary>抽屉专用的窄版滑条：标题一行、滑条一整行（270px 宽塞得下）。</summary>
    private void ZenSlider(string title, string chinese, int min, int max, int step,
        Func<int> get, Action<int> set, Func<int, string> format)
    {
        var block = new StackPanel { Margin = new Thickness(0, 6, 0, 2) };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("SettingName") });
        label.Children.Add(new TextBlock
        {
            Text = chinese,
            Style = (Style)FindResource("SettingSubName"),
            FontFamily = AppFonts.Cjk,
        });
        head.Children.Add(label);

        var value = new TextBlock
        {
            Text = format(get()),
            Style = (Style)FindResource("SettingValue"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(value, 1);
        head.Children.Add(value);

        var slider = new Slider
        {
            Style = (Style)FindResource("SettingSlider"),
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            LargeChange = step,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Value = get(),
            Margin = new Thickness(2, 8, 2, 0),
        };

        slider.ValueChanged += (_, e) =>
        {
            var v = (int)Math.Round(e.NewValue);
            set(v);
            value.Text = format(v);
        };

        block.Children.Add(head);
        block.Children.Add(slider);
        ZenRows.Children.Add(block);
    }

    /// <summary>抽屉专用的档位选择：2x2 排开，不会顶出面板。</summary>
    private void ZenChoice(string title, string chinese, string[] options, Func<int> get, Action<int> set)
    {
        var block = new StackPanel { Margin = new Thickness(0, 6, 0, 4) };

        var label = new StackPanel();
        label.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("SettingName") });
        label.Children.Add(new TextBlock
        {
            Text = chinese,
            Style = (Style)FindResource("SettingSubName"),
            FontFamily = AppFonts.Cjk,
        });
        block.Children.Add(label);

        var group = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new List<RadioButton>();

        for (var i = 0; i < options.Length; i++)
        {
            var index = i;
            var button = new RadioButton
            {
                Content = options[i],
                Style = (Style)FindResource("SegmentOption"),
                GroupName = "zen-" + title,
                IsChecked = get() == index,
                Width = 108,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                FontSize = 10,
            };

            button.Checked += (_, _) =>
            {
                set(index);
                foreach (var other in buttons) other.IsChecked = other == button;
            };

            buttons.Add(button);
            group.Children.Add(button);
        }

        block.Children.Add(group);
        ZenRows.Children.Add(block);
    }

    /// <summary>把侧栏里的值立刻推给正在跑的 Zen 引擎（不用重开）。</summary>
    private void ApplyZenLive()
    {
        ApplyDisplaySettings();
        _engine?.ApplyLiveTuning(
            gravityMsPerCell: ZenGravity.MsAt(_settings.ZenGravityPreset),
            dasMs: _settings.DasMs,
            arrMs: _settings.ArrMs,
            tapGuardMs: _settings.TapGuardMs,
            lockDelayMs: _settings.LockDelayMs,
            sdf: _settings.Sdf,
            maxLockResets: _settings.MaxLockResets,
            autoLock: _settings.AutoLock);
        Board.InvalidateVisual();
    }

    /// <summary>拖动滑条不落盘，收起侧栏/离开对局时才存一次。</summary>
    private void SaveZenSettings() => AppStorage.Save("settings.json", _settings);

    // ---------------------------------------------------------------- 设置

    private void ShowSettings()
    {
        _running = false;
        if (MenuRoot.Visibility == Visibility.Visible) Anim.FadeOut(MenuRoot, 120);
        if (GameRoot.Visibility == Visibility.Visible) Anim.FadeOut(GameRoot, 120);
        Anim.ZoomIn(SettingsRoot, 0.985, 220);
        Meteors.SetLevel(MeteorMenuLevel * 0.85);
        BuildSettingsRows();
    }

    private void BuildSettingsRows()
    {
        SettingsRows.Children.Clear();
        _settingRefreshers.Clear();

        var handling = AddSection("HANDLING", "手感", "DAS / ARR / 轻点保护 / 软降");

        AddSlider(handling, "DAS", "横移延迟", 0, 300, 5,
            () => _settings.DasMs, v => _settings.DasMs = v,
            v => v == 0 ? "0 MS" : $"{v} MS");

        AddSlider(handling, "ARR", "横移连发间隔", 0, 200, 5,
            () => _settings.ArrMs, v => _settings.ArrMs = v,
            v => v == 0 ? "INSTANT" : $"{v} MS");

        AddSlider(handling, "TAP GUARD", "轻点保护", 0, 300, 10,
            () => _settings.TapGuardMs, v => _settings.TapGuardMs = v,
            v => v == 0 ? "OFF" : $"{v} MS",
            "首次横移连发不早于按下后这个时间；轻点只走一格，长按超过它才进入连发。0 = 关闭。");

        AddSlider(handling, "SOFT DROP", "软降速度", 0, 60, 5,
            () => _settings.Sdf, v => _settings.Sdf = v,
            v => v == 0 ? "INFINITE" : $"{v}x");

        var display = AddSection("DISPLAY", "显示", "幻影 / 网格");

        AddToggle(display, "GHOST PIECE", "幻影落点",
            () => _settings.ShowGhost, v => _settings.ShowGhost = v);

        AddToggle(display, "GRID", "网格线",
            () => _settings.ShowGrid, v => _settings.ShowGrid = v);

        AddToggle(display, "CELL LINES", "每格描边",
            () => _settings.ShowCellLines, v => _settings.ShowCellLines = v);

        var zen = AddSection("ZEN", "禅模式", "重力档位");

        AddChoice(zen, "GRAVITY", "重力档位", ZenGravity.Names,
            () => _settings.ZenGravityPreset, v => _settings.ZenGravityPreset = v);

        var controls = AddSection("CONTROLS", "按键", "点击右侧按键可重新绑定");

        foreach (var binding in KeyBindings.All) AddKeyRow(controls, binding);

        var resetKeys = new Button
        {
            Content = "恢复默认键位 / RESET KEYS",
            Style = (Style)FindResource("MenuButton"),
            Height = 32,
            FontSize = 11,
            Padding = new Thickness(16, 6, 16, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
            Cursor = Cursors.Hand,
        };
        resetKeys.Click += (_, _) =>
        {
            KeyBindings.ResetToDefaults(_settings);
            PersistSettings();
            ApplyKeyBindings();
            RefreshSettingsRows();
            UpdateMenuHints();
        };
        controls.Children.Add(resetKeys);
    }

    /// <summary>改完键位后重建设置行（同时保持各分组的展开状态）。</summary>
    private void RefreshSettingsRows()
    {
        BuildSettingsRows();
    }

    private void Rebind(GameAction action, Key key)
    {
        _rebinding = null;

        var effective = KeyBindings.Load(_settings);
        var oldKey = effective[action];

        // 一个键只能绑一个动作：撞上了就对调，别让玩家莫名其妙丢键。
        foreach (var other in effective.Where(pair => pair.Key != action && pair.Value == key).ToList())
            effective[other.Key] = oldKey;

        effective[action] = key;

        foreach (var (a, k) in effective) KeyBindings.Save(_settings, a, k);

        PersistSettings();
        ApplyKeyBindings();
        RefreshSettingsRows();
        UpdateMenuHints();
    }

    private void OnSettingsReset(object sender, RoutedEventArgs e)
    {
        _settings = new PlayerSettings();
        PersistSettings();
        ApplyKeyBindings();
        foreach (var refresh in _settingRefreshers) refresh();
        UpdateMenuHints();
    }

    private void PersistSettings()
    {
        AppStorage.Save("settings.json", _settings);
        ApplyDisplaySettings();
    }

    /// <summary>建一个可折叠分组，返回放内容的容器（默认收起，点标题才展开）。</summary>
    private StackPanel AddSection(string title, string chinese, string summary)
    {
        var wrapper = new StackPanel
        {
            Margin = new Thickness(0, SettingsRows.Children.Count == 0 ? 0 : 6, 0, 0),
        };

        var header = new Border
        {
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Padding = new Thickness(0, 8, 0, 8),
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 方块风格的 +/− 指示器
        var indicator = new Grid
        {
            Width = 12,
            Height = 12,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        indicator.Children.Add(new Border { Height = 1.5, Background = (Brush)FindResource("AccentBrush") });
        var vertical = new Border
        {
            Width = 1.5,
            Background = (Brush)FindResource("AccentBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        indicator.Children.Add(vertical);
        Grid.SetColumn(indicator, 0);

        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleLine.Children.Add(new TextBlock
        {
            Text = title,
            Style = (Style)FindResource("SectionTitle"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        titleLine.Children.Add(new TextBlock
        {
            Text = chinese,
            FontFamily = AppFonts.Cjk,
            FontSize = 11,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(titleLine, 1);

        var summaryText = new TextBlock
        {
            Text = summary,
            FontSize = 10,
            FontFamily = AppFonts.Cjk,
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(summaryText, 2);

        grid.Children.Add(indicator);
        grid.Children.Add(titleLine);
        grid.Children.Add(summaryText);
        header.Child = grid;

        var body = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };

        var expanded = _expandedSections.Contains(title);
        body.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        vertical.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        summaryText.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;

        header.MouseLeftButtonUp += (_, _) =>
        {
            var opening = body.Visibility != Visibility.Visible;
            body.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
            vertical.Visibility = opening ? Visibility.Collapsed : Visibility.Visible;
            summaryText.Visibility = opening ? Visibility.Collapsed : Visibility.Visible;

            if (opening)
            {
                _expandedSections.Add(title);
                Anim.RiseIn(body, 8, 200);
            }
            else
            {
                _expandedSections.Remove(title);
            }
        };

        wrapper.Children.Add(header);
        wrapper.Children.Add(body);
        SettingsRows.Children.Add(wrapper);
        Anim.RiseIn(wrapper, 8, 200, Math.Min(SettingsRows.Children.Count, 6) * 40);

        return body;
    }

    private Grid NewSettingRow(Panel parent)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 3), Height = 42 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });

        parent.Children.Add(row);
        return row;
    }

    private void AddRowLabel(Grid row, string title, string chinese)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            Style = (Style)FindResource("SettingName"),
        });
        stack.Children.Add(new TextBlock
        {
            Text = chinese,
            Style = (Style)FindResource("SettingSubName"),
            FontFamily = AppFonts.Cjk,
        });

        Grid.SetColumn(stack, 0);
        row.Children.Add(stack);
    }

    /// <summary>滑条型设置项：拖动即生效，右侧显示当前值。</summary>
    private void AddSlider(Panel parent, string title, string chinese, int min, int max, int step,
        Func<int> get, Action<int> set, Func<int, string> format, string? tooltip = null)
    {
        var row = NewSettingRow(parent);
        AddRowLabel(row, title, chinese);

        var slider = new Slider
        {
            Style = (Style)FindResource("SettingSlider"),
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            SmallChange = step,
            LargeChange = step,
            IsSnapToTickEnabled = true,
            Width = 210,
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Value = Math.Clamp(get(), min, max),
            ToolTip = tooltip,
        };
        Grid.SetColumn(slider, 1);

        var value = new TextBlock
        {
            Text = format(get()),
            Style = (Style)FindResource("SettingValue"),
        };
        Grid.SetColumn(value, 2);

        slider.ValueChanged += (_, e) =>
        {
            if (_settingsSync) return;

            var rounded = (int)Math.Round(e.NewValue);
            set(rounded);
            value.Text = format(rounded);
            PersistSettings();
        };

        _settingRefreshers.Add(() =>
        {
            _settingsSync = true;
            slider.Value = Math.Clamp(get(), min, max);
            _settingsSync = false;
            value.Text = format(get());
        });

        row.Children.Add(slider);
        row.Children.Add(value);
    }

    /// <summary>开关型设置项。</summary>
    private void AddToggle(Panel parent, string title, string chinese, Func<bool> get, Action<bool> set)
    {
        var row = NewSettingRow(parent);
        AddRowLabel(row, title, chinese);

        var toggle = new ToggleButton
        {
            Style = (Style)FindResource("SettingToggle"),
            IsChecked = get(),
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Grid.SetColumn(toggle, 1);

        var value = new TextBlock
        {
            Text = get() ? "ON" : "OFF",
            Style = (Style)FindResource("SettingValue"),
        };
        Grid.SetColumn(value, 2);

        void Sync()
        {
            if (_settingsSync) return;

            var on = toggle.IsChecked == true;
            set(on);
            value.Text = on ? "ON" : "OFF";
            PersistSettings();
        }

        toggle.Checked += (_, _) => Sync();
        toggle.Unchecked += (_, _) => Sync();

        _settingRefreshers.Add(() =>
        {
            _settingsSync = true;
            toggle.IsChecked = get();
            _settingsSync = false;
            value.Text = get() ? "ON" : "OFF";
        });

        row.Children.Add(toggle);
        row.Children.Add(value);
    }

    /// <summary>分段选择型设置项（禅模式重力档位）。</summary>
    private void AddChoice(Panel parent, string title, string chinese, string[] options,
        Func<int> get, Action<int> set)
    {
        var row = NewSettingRow(parent);
        AddRowLabel(row, title, chinese);

        var group = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Grid.SetColumn(group, 1);
        Grid.SetColumnSpan(group, 2);

        var buttons = new List<RadioButton>();
        for (var i = 0; i < options.Length; i++)
        {
            var index = i;
            var button = new RadioButton
            {
                Content = options[i],
                Style = (Style)FindResource("SegmentOption"),
                GroupName = "zen-gravity",
                IsChecked = get() == index,
            };

            button.Checked += (_, _) =>
            {
                if (_settingsSync) return;

                set(index);
                PersistSettings();
            };

            buttons.Add(button);
            group.Children.Add(button);
        }

        _settingRefreshers.Add(() =>
        {
            _settingsSync = true;
            for (var i = 0; i < buttons.Count; i++) buttons[i].IsChecked = get() == i;
            _settingsSync = false;
        });

        row.Children.Add(group);
    }

    /// <summary>键位行：右侧按钮点一下进入"按任意键"状态。</summary>
    private void AddKeyRow(Panel parent, KeyBindings.Binding binding)
    {
        var row = NewSettingRow(parent);
        AddRowLabel(row, binding.Title, binding.Chinese);

        var waiting = _rebinding == binding.Target;
        var current = KeyBindings.Load(_settings)[binding.Target];

        var button = new Button
        {
            Content = waiting ? "按任意键..." : KeyBindings.Describe(current),
            Style = (Style)FindResource("KeyButton"),
            Margin = new Thickness(0, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = !waiting,
        };
        Grid.SetColumn(button, 1);
        Grid.SetColumnSpan(button, 2);

        button.Click += (_, _) =>
        {
            _rebinding = binding.Target;
            RefreshSettingsRows();
            Focus();
        };

        row.Children.Add(button);
    }

    private void ApplyDisplaySettings()
    {
        Board.ShowGhost = _settings.ShowGhost;
        Board.ShowGrid = _settings.ShowGrid;
        VsPlayerBoard.ShowGhost = _settings.ShowGhost;
        VsPlayerBoard.ShowGrid = _settings.ShowGrid;
        VsAiBoard.ShowGhost = _settings.ShowGhost;
        VsAiBoard.ShowGrid = _settings.ShowGrid;
        BlockVisuals.CellLines = _settings.ShowCellLines;
        Board.InvalidateVisual();
        VsPlayerBoard.InvalidateVisual();
        VsAiBoard.InvalidateVisual();
    }

    /// <summary>默认键位的提示只在没改过键位时显示。</summary>
    private void UpdateMenuHints()
    {
        MenuHints.Visibility = KeyBindings.IsCustomized(_settings) ? Visibility.Collapsed : Visibility.Visible;
        MenuHintText.Text = "WASD移动，↑↓←→旋转，shift更换并储存方块，Esc退出";
    }

    // ---------------------------------------------------------------- 关于

    /// <summary>鼠标移到标题上时立刻告诉玩家"这个能点"：变色 + 下划线 + 副标题换词。</summary>
    private void OnTitleEnter(object sender, MouseEventArgs e)
    {
        Anim.Tint(MenuTitle, ((SolidColorBrush)FindResource("AccentBrush")).Color);
        Anim.FadeTo(MenuTitleUnderline, 1);
        MenuSubtitle.Text = "点击查看关于 / ABOUT";
    }

    private void ResetTitleHover()
    {
        MenuTitle.Foreground = (Brush)FindResource("TextBrush");
        MenuTitleUnderline.Opacity = 0;
        MenuSubtitle.Text = "OFFLINE TETRIS";
    }

    private void OnTitleLeave(object sender, MouseEventArgs e)
    {
        Anim.Tint(MenuTitle, ((SolidColorBrush)FindResource("TextBrush")).Color);
        Anim.FadeTo(MenuTitleUnderline, 0);
        MenuSubtitle.Text = "OFFLINE TETRIS";
    }

    private void OnTitleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowAbout();
    }

    private void ShowAbout()
    {
        _running = false;
        if (MenuRoot.Visibility == Visibility.Visible) Anim.FadeOut(MenuRoot, 120);
        if (SettingsRoot.Visibility == Visibility.Visible) Anim.FadeOut(SettingsRoot, 120);

        var version = typeof(MainWindow).Assembly.GetName().Version;
        AboutVersion.Text = $"版本 VERSION {version?.ToString(3) ?? "0.2.0"}";

        Anim.ZoomIn(AboutRoot, 0.985, 220);
        Meteors.SetLevel(MeteorMenuLevel * 0.85);
    }

    private void OnAboutClose(object sender, RoutedEventArgs e) => ShowMenu();

    private void OnGithubClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenUrl(GitHubUrl);
    }

    private void OnWebsiteClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenUrl(AuthorSiteUrl);
    }

    /// <summary>用系统默认浏览器打开链接；打不开就算了，不影响游戏。</summary>
    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 没有默认浏览器 / 被安全软件拦了，静默失败。
        }
    }

    private void UpdateBestText()
    {
        BestText.Text = _records.BestFortyLinesSeconds is { } best
            ? $"BEST  {GameText.FormatTime(best)}"
            : "BEST  --";
    }

    // ---------------------------------------------------------------- 主循环

    /// <summary>
    /// 给所有按钮挂上界面音效：鼠标掠过播 button-hover，真的按下播 button。
    /// 用类级事件处理器，新增按钮不用单独写事件就自动有声音。
    /// </summary>
    private static void InstallUiSounds()
    {
        if (_uiSoundsInstalled) return;
        _uiSoundsInstalled = true;

        EventManager.RegisterClassHandler(
            typeof(Button),
            UIElement.MouseEnterEvent,
            new MouseEventHandler((_, e) =>
            {
                if (e.OriginalSource is not Button { IsEnabled: true, IsVisible: true }) return;
                SoundPool.Play("ui_hover", 0.4f);
            }));

        EventManager.RegisterClassHandler(
            typeof(Button),
            System.Windows.Controls.Primitives.ButtonBase.ClickEvent,
            new RoutedEventHandler((_, e) =>
            {
                if (e.OriginalSource is not Button { IsEnabled: true, IsVisible: true }) return;
                SoundPool.Play("ui_click", 0.55f);
            }));
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = _clock.ElapsedMilliseconds;

        if (_engine is not null)
        {
            AdvanceEngine(now);

            if (_running && now - _hudAtMs >= 50)
            {
                _hudAtMs = now;
                UpdateHud();
            }

            // 对战有自己的倒计时（两个场地同时走），别让单人那套再响一次音效。
            if (_match is null) UpdateCountdown(now);
            UpdateEscapeHold(now);

            // 结束后仍然要推进特效，否则消行白光会永远停在场上。
            Board.Tick(now);
            Fx.Tick(now);

            if (_match is not null)
            {
                VsPlayerBoard.Tick(now);
                VsAiBoard.Tick(now);
                VsPlayerFx.Tick(now);
                VsAiFx.Tick(now);
                UpdateVersusGarbageMeters(now);
            }
        }

        Meteors.Tick(now);
        UpdateOverlayAnimations(now);
    }

    /// <summary>
    /// 把引擎推进到 <paramref name="now"/>。渲染帧和按键事件都走这里：
    /// 按键发生时先把"按下/松开之前"的时间结算完，再改输入状态，
    /// 这样 DAS/ARR 不会把按键前的那一帧也算进去，松手也不会多走一格。
    /// </summary>
    private void AdvanceEngine(long now)
    {
        if (_engine is null) return;

        var delta = now - _lastFrameMs;
        _lastFrameMs = now;

        if (delta < 0) delta = 0;
        if (delta > 50) delta = 50; // 卡顿后不要一次性追帧，避免时间跳跃
        if (!_running || delta == 0) return;

        if (_match is not null)
        {
            TickVersus((int)delta, now);
        }
        else
        {
            for (var i = 0; i < delta; i++) _engine.Update(1);
            foreach (var ev in _engine.DrainEvents()) HandleEvent(ev, now);
        }

        TrackMovementSound();
    }

    /// <summary>按住 ESC 满 1 秒回菜单。</summary>
    private void UpdateEscapeHold(long now)
    {
        if (_escapeHeldAt < 0) return;

        if (now - _escapeHeldAt >= 1000)
        {
            _escapeHeldAt = -1;
            ShowMenu();
        }
    }

    /// <summary>开局倒数：3、2、1 各占 700ms，显示 GO 的同时引擎正好开始。</summary>
    private void UpdateCountdown(long now)
    {
        if (_engine is null || _engine.State != PlayState.Ready) return;

        var step = (int)Math.Ceiling(_engine.ReadyRemainingMs / (double)CountdownStepMs);
        step = Math.Clamp(step, 1, 3);
        if (step == _countdownShown) return;

        _countdownShown = step;
        ShowHint(step.ToString(), now, CountdownStepMs + 60);
        SoundPool.Play("countdown");
    }

    /// <summary>动作文字与提示文字的缩放/淡出，全部按时间手算，保证与帧率无关。</summary>
    private void UpdateOverlayAnimations(long now)
    {
        if (_actionHideAtMs == 0 || now >= _actionHideAtMs)
        {
            ActionPanel.Opacity = 0;
        }
        else
        {
            ActionPanel.Opacity = Math.Min(1, (_actionHideAtMs - now) / 220.0);

            var age = now - _actionShownAtMs;
            var t = Anim.EaseOutBack(age / 220.0);
            var scale = (0.82 + 0.18 * t) * _actionEmphasis;
            _actionScale.ScaleX = _actionScale.ScaleY = scale;

            // 下划线从中间扫出。
            ActionBarScale.ScaleX = Anim.EaseOutCubic(age / 200.0);

            var glowAge = Math.Clamp(age / 420.0, 0, 1);
            _actionGlow.BlurRadius = 2 + 18 * (1 - glowAge);
        }

        if (_hintHideAtMs == 0 || now >= _hintHideAtMs)
        {
            BigHint.Opacity = 0;
        }
        else
        {
            BigHint.Opacity = Math.Min(1, (_hintHideAtMs - now) / 250.0);
            var t = Anim.EaseOutBack((now - _hintShownAtMs) / 240.0);
            _hintScale.ScaleX = _hintScale.ScaleY = 0.72 + 0.28 * t;
        }
    }

    private void HandleEvent(GameEvent ev, long now)
    {
        switch (ev.Kind)
        {
            case GameEventKind.Started:
                // GO 出现的同一瞬间正式开局（引擎已进入 Playing）。
                _countdownShown = 0;
                ShowHint("GO", now, 480);
                SoundPool.Play("go");
                break;

            case GameEventKind.Lock:
                if (ev.Lock is not { } result) break;

                if (_engine is { } lockEngine && lockEngine.LastLockCells.Length > 0)
                    Board.FlashLocked(lockEngine.LastLockCells);

                CascadeNextPreviews();

                if (result.Lines > 0)
                {
                    Board.FlashRows(result.ClearedRows, result.Lines >= 4 ? 240 : 190);
                    // 四消与特殊消行（Spin）都用 clear_tetris。
                    SoundPool.Play(result.Spin != SpinKind.None || result.Lines >= 4
                        ? "clear_tetris"
                        : "clear_line");

                    if (result.B2b > 1) SoundPool.Play("clear_btb");

                    PlayClearEffects(result);
                    // 普通消行只提亮一档；四消和特殊消行（Spin）直接拉满。
                    Meteors.Pulse(result.Lines >= 4 || result.Spin != SpinKind.None ? 1.0 : 0.42);

                    ShowActionText(result, now, 900);
                    Anim.Pop(ScoreText, 0.16, 180);
                    Anim.Pop(LinesText, 0.18, 180);
                }
                else if (result.Spin != SpinKind.None)
                {
                    // 没消行的 Spin 也要有反馈：音效 + 侧边文字。
                    // 旋转那一刻已经响过 spin 就不用再响（否则一次 Spin 两声）。
                    if (!_spinSoundPlayed) SoundPool.Play("spin");
                    ShowActionText(result, now, 700);
                }

                _spinSoundPlayed = false;

                break;

            case GameEventKind.Ready:
                _countdownShown = 0;
                break;

            case GameEventKind.TopOut:
                ShowHint(ev.Value > 0 ? GameText.ClutchLabel(ev.Value) : "RESET", now, 700);
                break;

            case GameEventKind.Finished:
                Finish(cleared: true);
                break;

            case GameEventKind.GameOver:
                SoundPool.Play("lose");
                Finish(cleared: false);
                break;
        }
    }

    /// <summary>每次出块时 NEXT 队列轻微级联弹跳，错开 28ms。</summary>
    private void CascadeNextPreviews()
    {
        var previews = new FrameworkElement[] { Next1, Next2, Next3, Next4, Next5 };
        for (var i = 0; i < previews.Length; i++)
            Anim.Pop(previews[i], 0.10, 170, i * 28);
    }

    /// <summary>把结算写成侧边栏的动作文字：全清金色、Spin 用方块自己的颜色、四消用强调色。</summary>
    private void ShowActionText(LockResult result, long now, long holdMs)
    {
        var text = GameText.Describe(result);
        if (text.Length == 0) return;

        ActionText.Text = text;
        ActionText.Foreground = result.AllClear
            ? (Brush)FindResource("GoldBrush")
            : result.Spin != SpinKind.None
                ? new SolidColorBrush(BlockVisuals.ColorOf(result.Piece))
                : result.Lines >= 4
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("TextBrush");

        _actionEmphasis = result.AllClear ? 1.35 : result.Lines >= 4 ? 1.28 : 1.0;
        ActionPanel.Opacity = 1;
        _actionShownAtMs = now;
        _actionHideAtMs = now + holdMs;
    }

    /// <summary>
    /// 把"最后锁定的那几格"换成 BoardView 里的像素坐标，Spin 粒子就炸在方块身上，
    /// 而不是场地正中间（那样看起来像凭空冒出来一朵）。
    /// </summary>
    private void BurstSpinAt(BoardView view, GameEngine engine, LockResult result, FxLayer fx)
    {
        var colour = BlockVisuals.ColorOf(result.Piece);
        var cells = engine.LastLockCells;

        if (cells.Length == 0 || view.ActualWidth <= 0 || view.ActualHeight <= 0)
        {
            fx.Burst(FxKind.Spin, System.Array.Empty<int>(), colour);
            return;
        }

        // 场地现在上方还多了 3 行"溢出区"，自己按 ActualHeight/20 算格子会算歪，
        // 所以直接问 BoardView 要格子映射。
        if (view.CellSize < 2)
        {
            fx.Burst(FxKind.Spin, System.Array.Empty<int>(), colour);
            return;
        }

        var sumX = 0.0;
        var sumY = 0.0;
        var counted = 0;
        foreach (var (x, row) in cells)
        {
            if (row < Astetrisk.Core.Board.VisibleTopRow - 3 ||
                row >= Astetrisk.Core.Board.TotalRows) continue;

            var center = view.CellCenter(x, row);
            sumX += center.X;
            sumY += center.Y;
            counted++;
        }

        if (counted == 0)
        {
            fx.Burst(FxKind.Spin, System.Array.Empty<int>(), colour);
            return;
        }

        // 消行越猛，粒子越夸张。
        var scale = 0.85 + Math.Min(3, result.Lines) * 0.12;
        fx.BurstSpin(sumX / counted, sumY / counted, colour, scale);
    }

    /// <summary>四消 / T-Spin / 全清 各自触发不同的粒子与边框脉冲。</summary>
    private void PlayClearEffects(LockResult result)
    {
        var rows = result.ClearedRows
            .Select(row => row - Core.Board.VisibleTopRow)
            .Where(row => row >= 0 && row < Core.Board.VisibleRows)
            .ToArray();

        var accent = ((SolidColorBrush)FindResource("AccentBrush")).Color;
        var gold = ((SolidColorBrush)FindResource("GoldBrush")).Color;

        if (result.AllClear)
        {
            Fx.Burst(FxKind.AllClear, rows, gold);
            Board.Pulse(gold, 620);
        }
        else if (result.Lines >= 4)
        {
            Fx.Burst(FxKind.Quad, rows, accent);
            Board.Pulse(accent, 420);
        }

        if (result.Spin != SpinKind.None && _engine is { } soloEngine) BurstSpinAt(Board, soloEngine, result, Fx);
        if (result.B2b > 1) Fx.Burst(FxKind.BigB2b, rows, accent);
        if (result.Combo >= 5) Fx.Burst(FxKind.Combo, rows, accent);
    }

    /// <summary>自检用：临时打开"每格描边"，截图对比用。</summary>
    public void SmokeCellLines(bool on)
    {
        _settings.ShowCellLines = on;
        ApplyDisplaySettings();
    }

    /// <summary>自检用：读取某个音效的播放次数。</summary>
    public int SoundPlayCount(string name) => SoundPool.PlayCount(name);

    /// <summary>
    /// Zen 手绘：左键拖动画单格垃圾、右键拖动擦方块。
    /// 整笔记一个撤销点（Ctrl+Z 一次撤掉一笔），收笔时把满行整行消掉。
    /// </summary>
    private void InstallZenEditing()
    {
        Board.ZenEditBegin += () => _engine?.ZenBeginEdit();

        Board.ZenEdit += (x, row, erase) =>
        {
            if (_engine is null) return;

            var changed = erase ? _engine.ZenErase(x, row) : _engine.ZenPaint(x, row);
            if (!changed) return;

            Board.InvalidateVisual();
        };

        Board.ZenEditEnd += () =>
        {
            if (_engine is null) return;

            var cleared = _engine.ZenFinishEdit();
            if (cleared > 0)
            {
                Board.FlashRows(_engine.LastZenClearedRows, cleared >= 4 ? 240 : 190);
                SoundPool.Play(cleared >= 4 ? "clear_tetris" : "clear_line");
                Meteors.Pulse(cleared >= 4 ? 1.0 : 0.42);
            }

            Board.InvalidateVisual();
            UpdateHud();
        };
    }

    /// <summary>
    /// 自检：把场地搭成 T-Spin Double 的槽，并把 T 摆在坑口上方，
    /// 接下来按一下旋转键就能转进槽里（用来验证旋转当下的 spin 判定/音效）。
    /// </summary>
    internal void SetupSpinForSmoke()
    {
        if (_engine is null) return;

        var board = _engine.Board;
        board[5, 37] = PieceKind.J;

        for (var x = 0; x < Astetrisk.Core.Board.Width; x++)
        {
            if (x != 4 && x != 5) board[x, 38] = PieceKind.J;
            if (x != 4) board[x, 39] = PieceKind.J;
        }

        _engine.DebugPlace(PieceKind.T, Rotation.Zero, 3, 37);
        Board.InvalidateVisual();
    }

    /// <summary>
    /// 自检：把场地堆到超出可见区（缓冲区里也有东西），验证"超出顶部的部分也要显示"。
    /// </summary>
    internal void PileAboveTopForSmoke()
    {
        if (_engine is null) return;

        var board = _engine.Board;

        // 可见区最上面那一行铺满一部分，再往上两行各铺几格（这几行在缓冲区里）
        for (var x = 0; x < 6; x++) board[x, Astetrisk.Core.Board.VisibleTopRow] = PieceKind.J;
        for (var x = 2; x < 8; x++) board[x, Astetrisk.Core.Board.VisibleTopRow - 1] = PieceKind.L;
        for (var x = 4; x < 7; x++) board[x, Astetrisk.Core.Board.VisibleTopRow - 2] = PieceKind.Z;

        // 再把当前方块摆到"一半在顶上"的位置
        _engine.DebugPlace(PieceKind.T, Rotation.Zero, 3, Astetrisk.Core.Board.VisibleTopRow - 1);

        Board.InvalidateVisual();
        VsPlayerBoard.InvalidateVisual();
        VsAiBoard.InvalidateVisual();
        UpdateHud();
    }

    /// <summary>自检：用手绘接口铺几行带洞的单格垃圾（看渲染和整行消除）。</summary>
    internal void PaintZenGarbageForSmoke()
    {
        if (_engine is null) return;

        var bottom = Astetrisk.Core.Board.TotalRows - 1;
        _engine.ZenBeginEdit();

        for (var i = 0; i < 3; i++)
        {
            var row = bottom - i;
            for (var x = 0; x < Astetrisk.Core.Board.Width; x++)
                if (x != 3 + i) _engine.ZenPaint(x, row);
        }

        // 再画几颗零散的单格，验证"单格垃圾"也能单独存在
        _engine.ZenPaint(1, bottom - 4);
        _engine.ZenPaint(6, bottom - 4);
        _engine.ZenPaint(4, bottom - 5);

        // 顺便验证擦除：画一排再擦一半，空行上不该残留垃圾高光线。
        for (var x = 0; x < Astetrisk.Core.Board.Width; x++) _engine.ZenPaint(x, bottom - 6);
        for (var x = 0; x < Astetrisk.Core.Board.Width; x += 2) _engine.ZenErase(x, bottom - 6);

        _engine.ZenFinishEdit();
        Board.InvalidateVisual();
        UpdateHud();
    }

    /// <summary>自检：把旋转当下的判定状态打出来。</summary>
    internal string SpinProbeForSmoke()
    {
        if (_engine is not { } engine) return "spin=none";

        var piece = engine.CurrentPiece;
        return $"spinRot={engine.RotationSpin} rotCount={engine.RotationCount} " +
               $"pending={engine.IsLockPending} progress={engine.LockProgress:0.00} " +
               $"piece={(piece is null ? "null" : $"{piece.Value.Kind}/{piece.Value.Rotation}/{piece.Value.X},{piece.Value.Y}")} " +
               $"lastRotation=[{LastRotationProbe}]";
    }

    /// <summary>自检：走一遍真实的按钮事件，验证 hover / click 两个界面音效。</summary>
    internal void HoverMenuItemForSmoke()
    {
        var hover = new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent };
        SettingsMenuButton.RaiseEvent(hover);

        var click = new RoutedEventArgs(
            System.Windows.Controls.Primitives.ButtonBase.ClickEvent, SettingsMenuButton);
        SettingsMenuButton.RaiseEvent(click);
    }

    public int LoadedSounds => SoundPool.LoadedCount;

    public int ReadyVoices => SoundPool.ReadyVoices;

    /// <summary>自检用：凭空放一次四消特效，便于截图确认粒子层工作正常。</summary>
    public void SmokeEffects()
    {
        UpdateLayout();   // 布局完成，粒子层才有尺寸
        Board.FlashRows(new[] { 24, 25, 26, 27 });

        var now = _clock.ElapsedMilliseconds;
        ActionText.Text = "TETRIS";
        ActionText.Foreground = (Brush)FindResource("AccentBrush");
        ActionPanel.Opacity = 1;
        _actionShownAtMs = now;
        _actionHideAtMs = now + 8000;
        _actionEmphasis = 1.28;

        var accent = ((SolidColorBrush)FindResource("AccentBrush")).Color;
        Fx.Burst(FxKind.Quad, new[] { 4, 5, 6, 7 }, accent);
        Board.Pulse(accent, 500);

        // Spin 粒子：炸在方块身上，截图里能看到一圈圈的环 + 火花。
        Fx.BurstSpin(
            Board.ActualWidth * 0.45,
            Board.ActualHeight * 0.72,
            BlockVisuals.ColorOf(PieceKind.T),
            1.15);
    }

    /// <summary>Zen 撤销 / 重做。抽出来是为了自检也能走同一条路径。</summary>
    public void TryHistoryJump(bool undo)
    {
        if (_engine is null) return;
        var changed = undo ? _engine.Undo() : _engine.Redo();
        if (changed) ApplyHistoryJump(undo ? "UNDO" : "REDO", _clock.ElapsedMilliseconds);
    }

    /// <summary>
    /// 长按移动时引擎自己按 ARR 逐格推进，键盘事件只来一次，
    /// 所以这里按"方块横坐标变化"逐格补音效。
    /// </summary>
    private void TrackMovementSound()
    {
        if (_engine is null) return;

        var piece = _engine.CurrentPiece;
        var placed = _engine.PiecesPlaced;

        if (piece is { } current
            && placed == _soundPiecesSeen
            && current.Kind == _soundPieceKind
            && current.Rotation == _soundRotation
            && current.X != _soundPieceX)
        {
            SoundPool.Play("move");
        }

        _soundPiecesSeen = placed;
        _soundPieceKind = piece?.Kind;
        _soundRotation = piece?.Rotation ?? Rotation.Zero;
        _soundPieceX = piece?.X ?? 0;
    }

    private void ApplyHistoryJump(string label, long now)
    {
        Fx.Reset();
        Board.ResetEffects();
        UpdateHud();
        Board.InvalidateVisual();

        // 提示走侧边栏，避免挡住场地。
        ActionText.Text = label;
        ActionText.Foreground = (Brush)FindResource("DimBrush");
        ActionPanel.Opacity = 1;
        _actionShownAtMs = now;
        _actionHideAtMs = now + 520;
        _actionEmphasis = 1.0;

        SoundPool.Play("rotate");
    }

    private void ShowHint(string text, long now, long durationMs)
    {
        // 对战用的是中间那根 VsBigHint，单人那根在对战里是隐藏的。
        if (_match is not null)
        {
            ShowVsHint(text, now, durationMs);
            return;
        }

        BigHint.Text = text;
        BigHint.Opacity = 1;
        _hintShownAtMs = now;
        _hintHideAtMs = now + durationMs;
    }

    private void Finish(bool cleared)
    {
        if (_engine is null) return;
        _running = false;
        Board.ZenEditing = false;

        // 立刻收掉动作文字并补一次 HUD，避免留下 39/40 这种旧数值。
        _actionHideAtMs = 0;
        ActionPanel.Opacity = 0;
        UpdateHud();

        var engine = _engine;
        var newRecord = false;

        if (cleared && _mode == GameMode.FortyLines)
        {
            newRecord = _records.BestFortyLinesSeconds is null
                        || engine.Seconds < _records.BestFortyLinesSeconds.Value;

            if (newRecord)
            {
                _records.BestFortyLinesSeconds = engine.Seconds;
                _records.BestFortyLinesPieces = engine.PiecesPlaced;
                AppStorage.Save("records.json", _records);
            }

            UpdateBestText();
        }

        ResultPanel.Visibility = Visibility.Collapsed;

        if (cleared)
        {
            var best = _records.BestFortyLinesSeconds ?? engine.Seconds;
            ResultDetail.Text =
                $"{GameText.FormatTime(engine.Seconds)}      " +
                $"{engine.PiecesPlaced} PIECES      " +
                $"{engine.Pps:0.00} PPS      " +
                (newRecord ? "NEW RECORD" : $"BEST {GameText.FormatTime(best)}");
            SoundPool.Play("win");
        }
        else
        {
            ResultDetail.Text = $"{engine.Lines} LINES      {engine.Score} POINTS";
        }

        // 让消行闪光先播完，再把结算面板浮上来；同时把画面压到 90% 黑。
        SoloResultLayer.Visibility = Visibility.Visible;
        ResultDim.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 0.9, TimeSpan.FromMilliseconds(320))
            {
                BeginTime = TimeSpan.FromMilliseconds(200),
            });

        ResultPanel.Visibility = Visibility.Visible;
        ResultPanel.Opacity = 1;
        ResultPanel.RenderTransform = Transform.Identity;

        // 标题逐字炸开：CLEAR 用强调色，GAME OVER 用警戒色。
        var titleText = cleared ? "CLEARED" : "GAME OVER";
        var titleBrush = (Brush)FindResource(cleared ? "AccentBrush" : "DangerBrush");
        var letters = SplashTitle(ResultTitleBox, titleText, titleBrush, 52, 200, 18);

        Anim.RiseIn(ResultDetail, 14, 300, 200 + letters.Count * 18 + 90);
        Anim.RiseIn(ResultHint, 10, 280, 200 + letters.Count * 18 + 170);
        Board.InvalidateVisual();
    }

    // ---------------------------------------------------------------- HUD

    private void UpdateHud()
    {
        if (_mode == GameMode.Versus && _match is not null)
        {
            UpdateVersusHud();
            return;
        }

        UpdateSoloHud();
    }

    /// <summary>
    /// B2B / COMBO 徽标：有链才出现，断了立刻消失。
    /// B2B 用 <see cref="GameEngine.B2bDisplay"/>（第二链才算 1），COMBO 同理。
    /// </summary>
    private static void UpdateStreakBadges(GameEngine engine, TextBlock b2b, TextBlock combo)
    {
        var b2bValue = engine.B2bDisplay;
        // 和动作文字一个口径：第 2 次连续消行才显示，数字是"第几次"。
        var comboValue = engine.Combo >= 1 ? engine.Combo + 1 : 0;

        if (b2bValue > 0)
        {
            var text = $"B2B ×{b2bValue}";
            if (b2b.Text != text)
            {
                b2b.Text = text;
                Anim.Pop(b2b, 0.14, 200);
            }
        }

        if (b2b.Visibility != (b2bValue > 0 ? Visibility.Visible : Visibility.Collapsed))
            b2b.Visibility = b2bValue > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (b2bValue <= 0 && b2b.Text.Length != 0) b2b.Text = string.Empty;

        if (comboValue > 0)
        {
            var text = $"COMBO ×{comboValue}";
            if (combo.Text != text)
            {
                combo.Text = text;
                Anim.Pop(combo, 0.14, 200);
            }
        }

        if (combo.Visibility != (comboValue > 0 ? Visibility.Visible : Visibility.Collapsed))
            combo.Visibility = comboValue > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (comboValue <= 0 && combo.Text.Length != 0) combo.Text = string.Empty;
    }

    private void UpdateSoloHud()
    {
        if (_engine is null) return;

        var score = _engine.Score.ToString();
        if (ScoreText.Text != score)
        {
            ScoreText.Text = score;
            Anim.Pop(ScoreText, 0.09, 130);
        }

        var lines = _mode == GameMode.FortyLines
            ? $"{_engine.Lines}/{_engine.Config.RequiredLines}"
            : _engine.Lines.ToString();
        if (LinesText.Text != lines)
        {
            LinesText.Text = lines;
            Anim.Pop(LinesText, 0.13, 170);
        }

        UpdateStreakBadges(_engine, B2bText, ComboText);

        TimeText.Text = GameText.FormatTime(_engine.Seconds);
        PpsText.Text = _engine.Pps.ToString("0.00");
        PiecesText.Text = _engine.PiecesPlaced.ToString();
        if (HoldPreview.Kind != _engine.HoldPiece)
        {
            HoldPreview.Kind = _engine.HoldPiece;
            Anim.Pop(HoldPreview, 0.12, 180);
        }

        var next = _engine.NextQueue;
        for (var i = 0; i < NextPreviews.Length; i++)
            NextPreviews[i].Kind = i < next.Count ? next[i] : null;
    }

    // ---------------------------------------------------------------- 输入

    /// <summary>把设置里的键位表翻成"物理键 → 动作"的查表。</summary>
    private void ApplyKeyBindings()
    {
        _keyByCode.Clear();
        foreach (var (action, key) in KeyBindings.Load(_settings)) _keyByCode[key] = action;
    }

    private GameAction? ActionForKey(Key key) => _keyByCode.TryGetValue(key, out var action) ? action : null;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 设置界面里正在等待改键：下一个按下的键就是新键位。
        if (_rebinding is { } rebinding)
        {
            e.Handled = true;
            if (e.IsRepeat) return;

            if (e.Key == Key.Escape)
            {
                _rebinding = null;
                RefreshSettingsRows();
                return;
            }

            Rebind(rebinding, e.Key);
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;

            // 关于界面按一下 ESC 就回菜单。
            if (AboutRoot.Visibility == Visibility.Visible)
            {
                ShowMenu();
                return;
            }

            // 长按 1 秒才退出，避免误触。
            if (!e.IsRepeat && _escapeHeldAt < 0 && _engine is not null)
            {
                _escapeHeldAt = _clock.ElapsedMilliseconds;
                ShowHint("HOLD ESC", _clock.ElapsedMilliseconds, 1000);
            }

            return;
        }

        // 设置界面只用鼠标操作。
        if (SettingsRoot.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            return;
        }

        // Zen 撤销 / 重做（Ctrl+Z / Ctrl+Y）。
        if (_running && _engine is not null && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (e.Key is Key.Z or Key.Y && !e.IsRepeat)
            {
                e.Handled = true;
                TryHistoryJump(e.Key == Key.Z);
                return;
            }
        }

        if (e.Key == Key.R && _engine is not null)
        {
            // 结束后按 R 就是"再来一局"。
            RestartCurrent();
            e.Handled = true;
            return;
        }

        if (!_running)
        {
            if (e.Key == Key.O)
            {
                ShowSettings();
                e.Handled = true;
            }

            return;
        }

        var action = ActionForKey(e.Key);
        if (action is null) return;

        e.Handled = true;
        if (e.IsRepeat) return; // DAS/ARR 由引擎自己算，忽略系统重复
        if (_engine is null) return;

        AdvanceEngine(_clock.ElapsedMilliseconds);

        var rotationsBefore = _engine.RotationCount;
        _engine.Press(action.Value);
        PlayActionSound(action.Value, _engine, rotated: _engine.RotationCount != rotationsBefore);
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _escapeHeldAt = -1;
            e.Handled = true;
            if (_engine is not null && _hintHideAtMs > _clock.ElapsedMilliseconds) _hintHideAtMs = 0;
            return;
        }

        var action = ActionForKey(e.Key);
        if (action is null) return;

        e.Handled = true;
        if (_engine is not null) AdvanceEngine(_clock.ElapsedMilliseconds);
        _engine?.Release(action.Value);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // 失焦时松开所有持续按键，避免回来时方块自己往墙上跑。
        if (_engine is null) return;

        _engine.Release(GameAction.MoveLeft);
        _engine.Release(GameAction.MoveRight);
        _engine.Release(GameAction.SoftDrop);

        if (_running) FocusOverlay.Visibility = Visibility.Visible;
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        // 输入法有时会在窗口重新获得焦点时又挂回来，激活时再清一次。
        ImeGuard.Disable(this);
        FocusOverlay.Visibility = Visibility.Collapsed;
    }

    private void PlayActionSound(GameAction action, GameEngine engine, bool rotated)
    {
        switch (action)
        {
            // 左右移动的音效不在这里播：长按时的 DAS/ARR 自动移动由帧循环逐格补，
            // 否则按住方向键只会响一声。
            case GameAction.MoveLeft:
            case GameAction.MoveRight:
                break;
            case GameAction.RotateCW:
            case GameAction.RotateCCW:
            case GameAction.Rotate180:
                // 转成功了才出声；转成功而且当场就算 Spin（TETR.IO 的角判定 + 踢墙例外）
                // 就放 spin，普通旋转才放 rotate。
                LastRotationProbe =
                    $"rotated={rotated} spin={engine.RotationSpin} " +
                    $"piece={(engine.CurrentPiece is { } cp ? $"{cp.Kind}/{cp.Rotation}/{cp.X},{cp.Y}" : "null")} " +
                    $"grounded={engine.IsLockPending}";

                if (!rotated) break;

                if (engine.RotationSpin != SpinKind.None)
                {
                    SoundPool.Play("spin");
                    _spinSoundPlayed = true;
                }
                else
                {
                    SoundPool.Play("rotate");
                    _spinSoundPlayed = false;
                }

                break;
            case GameAction.HardDrop:
                SoundPool.Play("hdrop");
                break;
            case GameAction.SoftDrop:
                SoundPool.Play("soft");
                break;
            case GameAction.Hold:
                SoundPool.Play("hold");
                break;
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        CompositionTarget.Rendering -= OnRendering;
    }
}
