using System.Globalization;
using System.Windows.Data;

namespace PlayerPlus.App.Panels;

public sealed class SamePathConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [string a, string b] && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
