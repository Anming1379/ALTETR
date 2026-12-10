using System.Globalization;
using System.Windows.Data;

namespace Astetrisk.App;

/// <summary>
/// 把一个长度按比例缩放，给 XAML 里做"按场地的行数换算高度"用。
///
/// 场景：对战里的垃圾槽要和**场地**一样高，而不是和 BoardView 控件一样高 ——
/// 控件上面还留着几行溢出区（放方块从场外落进来的那几行），
/// 直接绑 ActualHeight 槽就会比网格高一截。
/// </summary>
public sealed class RatioConverter : IValueConverter
{
    /// <summary>乘上去的比例。</summary>
    public double Ratio { get; set; } = 1;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double length ? length * Ratio : 0d;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException("RatioConverter 只用于单向绑定");
}
