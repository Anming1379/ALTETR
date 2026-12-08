using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Astetrisk.App.Interop;

/// <summary>
/// 让系统标题栏跟随应用的深色主题。
/// Windows 10 2004+ / Windows 11 支持 DWMWA_USE_IMMERSIVE_DARK_MODE（属性 20，老版本是 19）；
/// Windows 11 还能顺便指定标题栏底色、文字色和边框色，让它和界面完全同色。
/// </summary>
internal static class DarkTitleBar
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        var dark = 1;
        if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref dark, sizeof(int));

        // COLORREF 是 0x00BBGGRR，不是 #RRGGBB。
        SetColor(handle, DwmwaCaptionColor, 0x11111b);
        SetColor(handle, DwmwaBorderColor, 0x45475a);
        SetColor(handle, DwmwaTextColor, 0xcdd6f4);
    }

    private static void SetColor(IntPtr handle, int attribute, int rgb)
    {
        var bgr = (rgb & 0xFF0000) >> 16 | (rgb & 0x00FF00) | (rgb & 0x0000FF) << 16;
        DwmSetWindowAttribute(handle, attribute, ref bgr, sizeof(int));
    }
}
