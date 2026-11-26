using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WinIsland.Settings
{
    public partial class App : Application
    {
    }

    /// <summary>Binds a RadioButton to a string/enum-like setting: checked when value == parameter.</summary>
    public sealed class EqualsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b && b ? parameter?.ToString() : Binding.DoNothing;
    }
}
