using System.Windows.Input;
using Astetrisk.Core;

namespace Astetrisk.App.Storage;

/// <summary>
/// 可自定义的键位表。设置里存的是"动作名 → Key 枚举名"，读不出来就用默认值，
/// 所以加新动作、改默认键都不会让老存档炸掉。
/// </summary>
public static class KeyBindings
{
    public sealed record Binding(string Action, string Title, string Chinese, GameAction Target, Key Default);

    /// <summary>顺序就是设置界面的显示顺序。</summary>
    public static readonly Binding[] All =
    {
        new("MoveLeft", "MOVE LEFT", "左移", GameAction.MoveLeft, Key.A),
        new("MoveRight", "MOVE RIGHT", "右移", GameAction.MoveRight, Key.D),
        new("SoftDrop", "SOFT DROP", "软降", GameAction.SoftDrop, Key.W),
        new("HardDrop", "HARD DROP", "硬降", GameAction.HardDrop, Key.S),
        new("RotateCCW", "ROTATE CCW", "逆时针旋转", GameAction.RotateCCW, Key.Left),
        new("RotateCW", "ROTATE CW", "顺时针旋转", GameAction.RotateCW, Key.Right),
        new("Rotate180", "ROTATE 180", "旋转 180°", GameAction.Rotate180, Key.Up),
        new("Hold", "HOLD", "暂存方块", GameAction.Hold, Key.LeftShift),
    };

    public static Dictionary<GameAction, Key> Defaults()
    {
        var map = new Dictionary<GameAction, Key>();
        foreach (var binding in All) map[binding.Target] = binding.Default;
        return map;
    }

    public static Dictionary<GameAction, Key> Load(PlayerSettings settings)
    {
        var map = Defaults();

        foreach (var binding in All)
        {
            if (!settings.Keys.TryGetValue(binding.Action, out var name)) continue;
            if (Enum.TryParse<Key>(name, out var key)) map[binding.Target] = key;
        }

        return map;
    }

    public static void Save(PlayerSettings settings, GameAction action, Key key)
    {
        var binding = All.FirstOrDefault(b => b.Target == action);
        if (binding is null) return;

        settings.Keys[binding.Action] = key.ToString();
    }

    /// <summary>只要有一项和默认不同，就算自定义过（主菜单的固定提示就要藏起来）。</summary>
    public static bool IsCustomized(PlayerSettings settings)
    {
        foreach (var binding in All)
        {
            if (!settings.Keys.TryGetValue(binding.Action, out var name)) continue;
            if (!Enum.TryParse<Key>(name, out var key) || key != binding.Default) return true;
        }

        return false;
    }

    public static void ResetToDefaults(PlayerSettings settings) => settings.Keys.Clear();

    /// <summary>给界面显示用的键名。</summary>
    public static string Describe(Key key) => key switch
    {
        Key.LeftShift => "L-SHIFT",
        Key.RightShift => "R-SHIFT",
        Key.LeftCtrl => "L-CTRL",
        Key.RightCtrl => "R-CTRL",
        Key.LeftAlt => "L-ALT",
        Key.RightAlt => "R-ALT",
        Key.Space => "SPACE",
        Key.Up => "↑",
        Key.Down => "↓",
        Key.Left => "←",
        Key.Right => "→",
        Key.Enter => "ENTER",
        Key.Back => "BACKSPACE",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemSemicolon => ";",
        Key.OemQuestion => "/",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.OemQuotes => "'",
        Key.OemPipe => "\\",
        Key.OemTilde => "`",
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "NUM" + (key - Key.NumPad0),
        _ => key.ToString().ToUpperInvariant(),
    };
}
