using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Winqz;

public sealed class InverseBoolToVisConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class NullToVisConverter : IValueConverter
{
    // Visible when the value is not null. Pass "invert" to flip.
    public object Convert(object? value, Type t, object? p, CultureInfo c)
    {
        var visible = value is not null;
        if (p as string == "invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class ZeroToVisConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is int i && i == 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class NonZeroToVisConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is int i && i != 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Two-way radio binding: checked when value.ToString() == parameter.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) => string.Equals(value?.ToString(), p?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object value, Type t, object p, CultureInfo c)
    {
        if (value is not true) return Binding.DoNothing;
        if (t == typeof(int) && int.TryParse(p?.ToString(), out var i)) return i;
        if (t == typeof(double) && double.TryParse(p?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d)) return d;
        return p?.ToString() ?? Binding.DoNothing;
    }
}

/// <summary>Visible when the string is empty (for placeholder text).</summary>
public sealed class EmptyToVisConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class EqualsToVisConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) =>
        string.Equals(value?.ToString(), p?.ToString(), StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
