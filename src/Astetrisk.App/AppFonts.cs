using System.IO;
using System.Windows.Media;

namespace Astetrisk.App;

/// <summary>
/// 字体以内置资源之外的"松散文件"方式随程序输出（见 csproj 的 Content/Link），
/// 用 baseUri 方式加载，这样 assets 里的字体更新后无需重新嵌入资源。
/// </summary>
public static class AppFonts
{
    private static readonly Uri FontDirectory = new(
        Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar,
        UriKind.Absolute);

    public static FontFamily Ui { get; } = new(FontDirectory, "./#Archivo");

    public static FontFamily Display { get; } = new(FontDirectory, "./#Archivo Expanded");

    public static FontFamily Icons { get; } = new(FontDirectory, "./#Material Symbols Sharp");

    /// <summary>中文字体：Archivo 没有汉字，设置界面的中文用系统雅黑。</summary>
    public static FontFamily Cjk { get; } = new("Microsoft YaHei UI");

    /// <summary>自检用：列出 WPF 在该目录里实际能看到的字体家族。</summary>
    public static string[] EnumerateFamilies()
    {
        try
        {
            return Fonts.GetFontFamilies(FontDirectory.LocalPath)
                .Select(f => f.Source)
                .ToArray();
        }
        catch (Exception ex)
        {
            return new[] { $"error: {ex.Message}" };
        }
    }
}
