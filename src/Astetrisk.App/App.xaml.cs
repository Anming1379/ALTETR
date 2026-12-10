using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Astetrisk.App.Audio;
using Astetrisk.Core;

namespace Astetrisk.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        SoundPool.Preload();

        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        // 进程内渲染自检：本机截图不可靠，直接用 RenderTargetBitmap 回验界面。
        if (e.Args.Contains("--smoke")) RunSmoke(window, "game");
        else if (e.Args.Contains("--smoke-menu")) RunSmoke(window, "menu");
        else if (e.Args.Contains("--smoke-menu-early")) RunSmoke(window, "menu-early");
        else if (e.Args.Contains("--smoke-fx")) RunSmoke(window, "fx");
        else if (e.Args.Contains("--smoke-undo")) RunSmoke(window, "undo");
        else if (e.Args.Contains("--smoke-hold")) RunSmoke(window, "hold");
        else if (e.Args.Contains("--smoke-cells")) RunSmoke(window, "cells");
        else if (e.Args.Contains("--smoke-countdown")) RunSmoke(window, "countdown");
        else if (e.Args.Contains("--smoke-esc")) RunSmoke(window, "esc");
        else if (e.Args.Contains("--smoke-about")) RunSmoke(window, "about");
        else if (e.Args.Contains("--smoke-keys")) RunSmoke(window, "keys");
        else if (e.Args.Contains("--smoke-hover")) RunSmoke(window, "hover");
        else if (e.Args.Contains("--smoke-spin-sound")) RunSmoke(window, "spin-sound");
        else if (e.Args.Contains("--smoke-spin-sound-plain")) RunSmoke(window, "spin-sound-plain");
        else if (e.Args.Contains("--smoke-ui-sound")) RunSmoke(window, "ui-sound");
        else if (e.Args.Contains("--smoke-spawn")) RunSmoke(window, "spawn");
        else if (e.Args.Contains("--smoke-overflow")) RunSmoke(window, "overflow");
        else if (e.Args.Contains("--smoke-overflow-versus")) RunSmoke(window, "overflow-versus");
        else if (e.Args.Contains("--smoke-zen-edit")) RunSmoke(window, "zen-edit");
        else if (e.Args.Contains("--smoke-lock")) RunSmoke(window, "lock");
        else if (e.Args.Contains("--smoke-lock-flash")) RunSmoke(window, "lock-flash");
        else if (e.Args.Contains("--smoke-zen")) RunSmoke(window, "zen");
        else if (e.Args.Contains("--smoke-zen-open")) RunSmoke(window, "zen-open");
        else if (e.Args.Contains("--smoke-versus")) RunSmoke(window, "versus");
        else if (e.Args.Contains("--smoke-versus-end-early")) RunSmoke(window, "versus-end-early");
        else if (e.Args.Contains("--smoke-versus-end")) RunSmoke(window, "versus-end");
        else if (e.Args.Contains("--smoke-versus-pick")) RunSmoke(window, "versus-pick");
        else if (e.Args.Contains("--smoke-versus-esc")) RunSmoke(window, "versus-esc");
        else if (e.Args.Contains("--smoke-versus-round")) RunSmoke(window, "versus-round");
        else if (e.Args.Contains("--smoke-versus-win")) RunSmoke(window, "versus-win");
        else if (e.Args.Contains("--smoke-settings")) RunSmoke(window, "settings");
        else if (e.Args.Contains("--smoke-finish")) RunSmoke(window, "finish");
    }

    private async void RunSmoke(MainWindow window, string mode)
    {
        switch (mode)
        {
            case "game":
                window.StartGame(GameMode.FortyLines);
                // 先等过 600ms 的开局倒计时，再注入一次硬降按键，
                // 这样自检覆盖 键盘 -> 输入映射 -> 引擎 -> 渲染 的完整链路。
                await Task.Delay(2350);
                window.SimulateKey(System.Windows.Input.Key.S, down: true);
                window.SimulateKey(System.Windows.Input.Key.S, down: false);
                await Task.Delay(350);
                break;

            case "finish":
                window.StartGame(GameMode.FortyLines);
                await Task.Delay(800);

                // 1) 先强制结算，验证结束后 R 能重开。
                window.ForceFinishForSmoke();
                await Task.Delay(600);
                window.SimulateKey(System.Windows.Input.Key.R, down: true);
                window.SimulateKey(System.Windows.Input.Key.R, down: false);
                await Task.Delay(300);

                // 2) 再结算一次，让截图停在结算面板上。
                window.ForceFinishForSmoke();
                await Task.Delay(700);
                break;

            case "settings":
                window.OpenSettingsForSmoke();
                await Task.Delay(400);
                window.ExpandFirstSettingSection();
                window.ClickFirstSettingPlus();   // DAS 110 -> 115，顺便验证存档
                await Task.Delay(250);
                break;

            case "fx":
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);         // 等倒计时结束、场景稳定
                window.Dispatcher.Invoke(() => window.SmokeEffects());
                await Task.Delay(70);
                break;

            case "spawn":
                // 刚开局（还没落下来）：方块应该出现在可见区**上方两格**。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2350);
                break;

            case "overflow":
                // 堆到顶上，看超出可见区的部分有没有画出来。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                window.PileAboveTopForSmoke();
                await Task.Delay(250);
                break;

            case "overflow-versus":
                // 对战里也要能看到超出顶部的部分（场地外面是 Viewbox，验证不会被裁掉）。
                await Task.Delay(600);
                window.StartVersusForSmoke(Astetrisk.Core.Ai.BotLevel.Normal);
                await Task.Delay(900);
                window.AdvanceVersusForSmoke(300);
                window.PileAboveTopForSmoke();
                await Task.Delay(300);
                break;

            case "zen-edit":
                // 手绘几行垃圾，看渲染（灰块 + 每行一个洞）。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                window.PaintZenGarbageForSmoke();
                await Task.Delay(250);
                break;

            case "lock":
                // 软降到地面后停在锁定计时中途，验证"越接近锁定越暗"。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                window.SimulateKey(System.Windows.Input.Key.W, down: true);
                await Task.Delay(30);
                window.SimulateKey(System.Windows.Input.Key.W, down: false);
                await Task.Delay(300);
                break;

            case "lock-flash":
                // 硬降刚落地的那一瞬间，验证曝光闪。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                window.SimulateKey(System.Windows.Input.Key.S, down: true);
                window.SimulateKey(System.Windows.Input.Key.S, down: false);
                await Task.Delay(35);
                break;

            case "undo":
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);         // 过 3-2-1 倒计时
                window.SimulateKey(System.Windows.Input.Key.S, down: true);
                window.SimulateKey(System.Windows.Input.Key.S, down: false);
                await Task.Delay(300);
                window.TryHistoryJump(undo: true);
                await Task.Delay(220);
                break;

            case "versus":
                await Task.Delay(700);
                window.StartVersusForSmoke(Astetrisk.Core.Ai.BotLevel.Normal);
                await Task.Delay(1200);
                // 塞点垃圾再跑：这样跑完 AI 那边会真的被压上垃圾（能验到红框 + 音效）
                window.QueueGarbageForSmoke(5, 11);
                // 跳过倒计时，让两边真的开始落子，截图才看得出对战在跑
                window.AdvanceVersusForSmoke(6000);
                window.ForcePlayerClearForSmoke(4);
                window.AdvanceVersusForSmoke(60);
                window.ShowVersusActionForSmoke("B2B TETRIS");
                // 模拟玩家操作，验证对战中"移动 / 旋转 / 硬降"的音效真的会响
                for (var i = 0; i < 3; i++)
                {
                    window.SimulateKey(System.Windows.Input.Key.D, down: true);
                    await Task.Delay(40);
                    window.SimulateKey(System.Windows.Input.Key.D, down: false);
                    await Task.Delay(40);
                }

                window.SimulateKey(System.Windows.Input.Key.Up, down: true);
                await Task.Delay(40);
                window.SimulateKey(System.Windows.Input.Key.Up, down: false);
                await Task.Delay(120);
                window.SimulateKey(System.Windows.Input.Key.S, down: true);
                await Task.Delay(60);
                window.SimulateKey(System.Windows.Input.Key.S, down: false);
                await Task.Delay(200);

                // 最后再打一次四消：截图里要能看到中间亮起的 "+伤害" 和敌方场地的红框
                window.ForcePlayerClearForSmoke(4);
                window.AdvanceVersusForSmoke(80);
                window.FlashGarbageForSmoke();
                window.FreezeForSmoke();
                await Task.Delay(400);
                break;

            case "versus-win":
                await Task.Delay(600);
                window.StartVersusForSmoke(Astetrisk.Core.Ai.BotLevel.Easy);
                await Task.Delay(600);
                window.FinishVersusForSmoke(playerLoses: false);
                await Task.Delay(700);
                break;

            case "versus-round":
                await Task.Delay(500);
                window.StartVersusForSmoke(Astetrisk.Core.Ai.BotLevel.Normal);
                window.AdvanceVersusForSmoke(2600);   // 跳过开局倒计时
                window.LoseRoundForSmoke();
                window.AdvanceVersusForSmoke(500);    // 回合结束，中场结算页出现
                window.FreezeForSmoke();
                await Task.Delay(600);
                break;

            case "versus-esc":
                await Task.Delay(500);
                window.StartVersusForSmoke(Astetrisk.Core.Ai.BotLevel.Normal);
                await Task.Delay(800);
                window.SimulateKey(System.Windows.Input.Key.Escape, down: true);
                await Task.Delay(300);
                window.FreezeForSmoke();   // 停在这一刻，截图里能看到 HOLD ESC
                window.SimulateKey(System.Windows.Input.Key.Escape, down: false);
                await Task.Delay(300);
                break;

            case "versus-pick":
                await Task.Delay(800);
                window.ShowVersusPickForSmoke();
                await Task.Delay(600);
                break;

            case "versus-end-early":
                await Task.Delay(600);
                window.StartVersusForSmoke(Astetrisk.Core.Ai.BotLevel.Hard);
                await Task.Delay(600);
                window.FinishVersusForSmoke();
                await Task.Delay(340);      // 排字动画进行到一半
                break;

            case "versus-end":
                await Task.Delay(600);
                window.StartVersusForSmoke(Astetrisk.Core.Ai.BotLevel.Hard);
                await Task.Delay(600);
                window.FinishVersusForSmoke();
                await Task.Delay(1500);
                break;

            case "zen":
                window.StartGame(Astetrisk.Core.GameMode.Zen);
                await Task.Delay(1400);
                break;

            case "zen-open":
                window.StartGame(Astetrisk.Core.GameMode.Zen);
                await Task.Delay(1400);
                window.OpenZenForSmoke();
                await Task.Delay(500);
                break;

            case "hover":
                await Task.Delay(900);
                window.HoverTitleForSmoke();
                await Task.Delay(400);
                break;

            case "spin-sound":
                // 转进 T-Spin 槽：应该只响 spin，不响 rotate；固定之后也不该补第二声。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                window.SetupSpinForSmoke();
                // 顺时针旋转是 →（↑ 是 180°）。放好就立刻转，别给锁定计时留时间。
                window.SimulateKey(System.Windows.Input.Key.Right, down: true);
                window.SimulateKey(System.Windows.Input.Key.Right, down: false);
                await Task.Delay(750);          // 等它自然锁定，验证不会重复响
                break;

            case "spin-sound-plain":
                // 空地上转一下：应该只响 rotate。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                window.SimulateKey(System.Windows.Input.Key.Right, down: true);
                window.SimulateKey(System.Windows.Input.Key.Right, down: false);
                await Task.Delay(220);
                break;

            case "ui-sound":
                // 真的把鼠标移到一个菜单按钮上并点一下，验证 button-hover / button 两个音效。
                await Task.Delay(900);
                window.HoverMenuItemForSmoke();
                await Task.Delay(450);
                break;

            case "keys":
                window.OpenSettingsForSmoke();
                await Task.Delay(300);
                window.StartRebindForSmoke(GameAction.MoveLeft);
                await Task.Delay(200);
                window.SimulateKey(System.Windows.Input.Key.Q, down: true);
                window.SimulateKey(System.Windows.Input.Key.Q, down: false);
                await Task.Delay(300);
                break;

            case "about":
                await Task.Delay(700);
                window.OpenAboutForSmoke();
                await Task.Delay(600);
                break;

            case "esc":
                // 按住 ESC 时提示文字很长，验证左右侧栏不会被挤动。
                window.StartGame(GameMode.FortyLines);
                await Task.Delay(2300);
                window.SimulateKey(System.Windows.Input.Key.Escape, down: true);
                await Task.Delay(350);
                break;

            case "countdown":
                // 倒计时中途截一帧，确认显示的是数字。
                window.StartGame(GameMode.FortyLines);
                await Task.Delay(420);
                break;

            case "cells":
                // 堆几块再打开"每格描边"，用于对比两种描边模式。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                for (var i = 0; i < 6; i++)
                {
                    window.SimulateKey(System.Windows.Input.Key.S, down: true);
                    window.SimulateKey(System.Windows.Input.Key.S, down: false);
                    await Task.Delay(90);
                }

                window.SmokeCellLines(true);
                await Task.Delay(150);
                break;

            case "hold":
                // 验证 DAS/ARR 长按移动：按住 D 一段时间，检查移动音效是否是每格一次。
                window.StartGame(GameMode.Zen);
                await Task.Delay(2300);
                SoundPool.ResetCounters();
                window.SimulateKey(System.Windows.Input.Key.D, down: true);
                await Task.Delay(600);
                window.SimulateKey(System.Windows.Input.Key.D, down: false);
                await Task.Delay(120);
                break;

            case "menu-early":
                await Task.Delay(240);    // 菜单入场动画中途，用于验证动画确实在跑
                break;

            default:
                await Task.Delay(1000);   // 等菜单的错开入场播完
                break;
        }

        try
        {
            // 自检窗口常被控制台抢走焦点，"OUT OF FOCUS" 那层遮罩会把整张图压暗，
            // 截图前先收掉，保证取样/看图看到的是真实颜色。
            window.ClearFocusOverlayForSmoke();

            var output = Path.Combine(Path.GetTempPath(), $"astetrisk-smoke-{mode}.png");
            var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
            var content = (FrameworkElement)window.Content;
            var width = Math.Max(1, (int)Math.Round(content.ActualWidth * scale));
            var height = Math.Max(1, (int)Math.Round(content.ActualHeight * scale));

            var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(content);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(output)) encoder.Save(stream);

            File.WriteAllText(
                Path.Combine(Path.GetTempPath(), $"astetrisk-smoke-{mode}.txt"),
                $"png={output}\nsize={width}x{height}\nscale={scale}\n" +
                $"fonts={string.Join(" | ", AppFonts.EnumerateFamilies())}\n" +
                $"engineTime={window.EngineSeconds:0.000}s\npieces={window.EnginePieces}\n" +
                $"score={window.EngineScore}\n" +
                $"running={window.IsRunning}\n" +
                $"moveSounds={window.SoundPlayCount("move")}\n" +
                $"uiHover={window.SoundPlayCount("ui_hover")} uiClick={window.SoundPlayCount("ui_click")}\n" +
                $"spinSounds={window.SoundPlayCount("spin")} rotateSounds={window.SoundPlayCount("rotate")}\n" +
                $"{window.SpinProbeForSmoke()}\n" +
                $"sounds={window.LoadedSounds}\n" +
                $"soundVoices={window.ReadyVoices}\n" +
                $"countdownSounds={window.SoundPlayCount("countdown")}\n" +
                $"goSounds={window.SoundPlayCount("go")}\n" +
                $"layout={window.LayoutProbe()}\n" +
                $"storage={Astetrisk.App.Storage.AppStorage.DirectoryPath}\n" +
                $"icon={window.IconProbe()}\n" +
                $"keys={window.KeyNameFor(GameAction.MoveLeft)}/{window.KeyNameFor(GameAction.HardDrop)}\n" +
                $"keysCustom={window.KeysCustomized}\n" +
                $"menuHint={window.MenuHintVisible}\n" +
                $"{window.TitleHoverProbe()}\n" +
                $"{window.VersusProbe()}\n" +
                $"{window.ScrimProbe()}\n" +
                $"{window.EscapeProbe()}\n" +
                $"{window.SoundProbe()}\n" +
                $"texts={window.DumpVisibleText()}\n");

            Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(
                Path.Combine(Path.GetTempPath(), $"astetrisk-smoke-{mode}.txt"),
                $"error={ex}");
            Shutdown(1);
        }
    }
}
