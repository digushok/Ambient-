using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using AmbiHub.Core;

namespace AmbiHub.Controls;

/// <summary>Видимость по значению enum: ConverterParameter="Static,Effect" — видно при любом из значений.</summary>
public sealed class EnumVisibility : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var names = (parameter as string ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        bool match = value != null && names.Contains(value.ToString());
        return match ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Привязка RadioButton/ToggleButton к значению enum.</summary>
public sealed class EnumBool : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() == parameter as string;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string s ? Enum.Parse(targetType, s) : Binding.DoNothing;
}

public sealed class BoolVisibility : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InverseBool : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

public sealed class HexBrush : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var c = RgbF.FromHex(value as string);
        var b = new SolidColorBrush(Color.FromRgb((byte)c.R, (byte)c.G, (byte)c.B));
        b.Freeze();
        return b;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Число с форматированием: ConverterParameter="{0:0}%".</summary>
public sealed class Format : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Format(CultureInfo.InvariantCulture, parameter as string ?? "{0}", value);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Секунды сна ↔ позиция ползунка (шкала с фиксированными шагами).</summary>
public sealed class SleepSteps : IValueConverter
{
    public static readonly int[] Steps = { 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 0 };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int sec = value is int i ? i : 0;
        if (targetType == typeof(string) || parameter as string == "text") return Text(sec);
        int idx = Array.IndexOf(Steps, sec);
        if (idx < 0) idx = sec <= 0 ? Steps.Length - 1 : Array.FindIndex(Steps, s => s >= sec && s > 0);
        return (double)(idx < 0 ? Steps.Length - 2 : idx);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int idx = (int)Math.Round(value is double d ? d : 0);
        return Steps[Math.Clamp(idx, 0, Steps.Length - 1)];
    }

    public static string Text(int sec) => sec <= 0 ? "Никогда"
        : sec < 60 ? $"{sec} с"
        : sec % 60 == 0 ? $"{sec / 60} мин" : $"{sec / 60} мин {sec % 60} с";
}

/// <summary>int в настройках ↔ double? у NumberBox.</summary>
public sealed class IntNumber : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int i ? (double)i : Binding.DoNothing;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        double d when !double.IsNaN(d) => (int)Math.Round(d),
        _ => Binding.DoNothing,
    };
}
