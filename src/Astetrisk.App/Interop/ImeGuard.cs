using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Astetrisk.App.Interop;

/// <summary>
/// 禁用游戏窗口的输入法（IME）。
///
/// 游戏用 A/D/W/S 这类字母键操作。开着中文输入法时，按键会先进组词框：
/// 轻则第一下没反应、手感发“卡”，重则 KeyUp 被吞掉，方块松开后还在滑。
/// 窗口里没有任何文本输入，所以直接把整个窗口的 IME 关联清掉。
/// </summary>
internal static class ImeGuard
{
    [DllImport("imm32.dll")]
    private static extern IntPtr ImmAssociateContext(IntPtr hWnd, IntPtr hImc);

    /// <summary>在窗口句柄创建之后调用（SourceInitialized）。</summary>
    public static void Disable(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        ImmAssociateContext(handle, IntPtr.Zero);
    }
}
