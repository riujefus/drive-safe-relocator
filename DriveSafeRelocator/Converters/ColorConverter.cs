using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace DriveSafeRelocator.Converters;

/// <summary>
/// Converts color name strings ("Green", "Red", "Yellow", "Cyan", "Orange", "Gray")
/// to SolidColorBrush for binding status/space colors.
/// </summary>
public class ColorConverter : IValueConverter
{
    private static readonly Dictionary<string, Color> ColorMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Green"] = Color.FromRgb(0x7C, 0xFF, 0x7C),
        ["Red"] = Color.FromRgb(0xFF, 0x44, 0x44),
        ["Yellow"] = Color.FromRgb(0xFF, 0xD7, 0x00),
        ["Cyan"] = Color.FromRgb(0x00, 0xD1, 0xFF),
        ["Orange"] = Color.FromRgb(0xFF, 0x8C, 0x00),
        ["Gray"] = Color.FromRgb(0xAF, 0xAF, 0xAF),
        ["White"] = Color.FromRgb(0xFF, 0xFF, 0xFF),
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string colorName && ColorMap.TryGetValue(colorName, out var color))
        {
            return new SolidColorBrush(color);
        }

        return new SolidColorBrush(Color.FromRgb(0xAF, 0xAF, 0xAF));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

/// <summary>
/// Converts bool to Visibility. True = Visible, False = Collapsed.
/// </summary>
public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool b && b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is Visibility v && v == Visibility.Visible;
    }
}

/// <summary>
/// Inverts a boolean value.
/// </summary>
public class InvertBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool b ? !b : true;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool b ? !b : false;
    }
}