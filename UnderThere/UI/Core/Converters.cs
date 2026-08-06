using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace UnderThere.UI
{
    /// <summary>true =&gt; Visible, false =&gt; Collapsed.</summary>
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is true ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is Visibility.Visible;
    }

    /// <summary>Negates a bool.</summary>
    public sealed class InverseBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    }

    /// <summary>false =&gt; Visible, true =&gt; Collapsed.</summary>
    public sealed class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is true ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is not Visibility.Visible;
    }

    /// <summary>
    /// Two-way "is this the selected one?" for a group of radio buttons bound to a single enum
    /// property. Checking a button writes its ConverterParameter back to the property; unchecking
    /// writes nothing, because the other button's check is what carries the change.
    /// </summary>
    public sealed class EnumToBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value != null && parameter != null &&
            string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not true || parameter == null) return Binding.DoNothing;
            var enumType = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (!enumType.IsEnum) return Binding.DoNothing;
            return Enum.Parse(enumType, parameter.ToString()!, ignoreCase: true);
        }
    }

    /// <summary>
    /// Visible when the bound value equals the ConverterParameter. Used to show the pages that only
    /// matter for the currently selected Assignment Mode.
    /// </summary>
    public sealed class EqualityToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null || parameter == null) return Visibility.Collapsed;
            return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
