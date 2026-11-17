using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using StarvingDisk.Models;
using Color = System.Windows.Media.Color;

namespace StarvingDisk.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not Visibility.Visible;
}

public sealed class CategoryToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not FileCategory cat)
            return new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));

        // Paleta legible sobre fondo azul oscuro premium
        return new SolidColorBrush(cat switch
        {
            FileCategory.Installers => Color.FromRgb(0xF8, 0x71, 0x71),
            FileCategory.Documents => Color.FromRgb(0x3B, 0xA3, 0xFF),
            FileCategory.Images => Color.FromRgb(0xC0, 0x84, 0xFC),
            FileCategory.Media => Color.FromRgb(0xF4, 0x72, 0xB6),
            FileCategory.Archives => Color.FromRgb(0xFB, 0xBF, 0x24),
            FileCategory.Duplicates => Color.FromRgb(0xFB, 0x92, 0x3C),
            FileCategory.Junk => Color.FromRgb(0x94, 0xA3, 0xB8),
            FileCategory.Large => Color.FromRgb(0x2D, 0xD4, 0xBF),
            FileCategory.Old => Color.FromRgb(0xA8, 0xA2, 0x9E),
            _ => Color.FromRgb(0x8F, 0xB0, 0xD4)
        });
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class SafeToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true
            ? new SolidColorBrush(Color.FromRgb(0x04, 0x78, 0x57)) // success premium
            : new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)); // revisión / no seguro

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ByteSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is long l)
            return Services.ClassificationService.FormatBytes(l);
        if (value is int i)
            return Services.ClassificationService.FormatBytes(i);
        return "0 B";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            var hex = value as string;
            if (string.IsNullOrWhiteSpace(hex))
                return new SolidColorBrush(Color.FromRgb(0x3B, 0xA3, 0xFF));
            if (!hex.StartsWith('#'))
                hex = "#" + hex;
            var color = (Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)!;
            return new SolidColorBrush(color);
        }
        catch
        {
            return new SolidColorBrush(Color.FromRgb(0x3B, 0xA3, 0xFF));
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class EqualityToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var match = string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);
        return match ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class EqualityToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}

