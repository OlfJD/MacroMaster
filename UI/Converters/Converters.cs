using System.Globalization;
using System.Windows;
using System.Windows.Data;
using MacroMaster.Core.Models;
using Binding = System.Windows.Data.Binding;

namespace MacroMaster.UI.Converters;

/// <summary>"Ctrl + Shift + F6" → ["Ctrl", "Shift", "F6"] so each part renders as a keycap.</summary>
public sealed class TriggerKeysConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value as string;
        if (string.IsNullOrWhiteSpace(text) || text == "None") return new[] { "—" };
        return text.Split(" + ", StringSplitOptions.RemoveEmptyEntries);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ModeLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not MacroDefinition m) return string.Empty;
        return m.Mode switch
        {
            ExecutionMode.Once => "Once",
            ExecutionMode.Toggle => "Loop",
            ExecutionMode.HoldWhileDown => "While held",
            ExecutionMode.RepeatCount => $"Repeat ×{Math.Max(1, m.RepeatCount)}",
            _ => m.Mode.ToString()
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>3 → "3 steps", 1 → "1 step".</summary>
public sealed class StepCountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int n ? (n == 1 ? "1 step" : $"{n} steps") : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>1 → "1 macro", 3 → "3 macros" (profile tiles in the sidebar).</summary>
public sealed class MacroCountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int n ? (n == 1 ? "1 macro" : $"{n} macros") : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ModeIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is ExecutionMode mode
            ? mode switch
            {
                ExecutionMode.Toggle => "repeat",
                ExecutionMode.RepeatCount => "repeat",
                ExecutionMode.HoldWhileDown => "mouse",
                _ => "play"
            }
            : "play";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ProcessLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var s = value as string;
        return string.IsNullOrWhiteSpace(s) || s.Trim() == "*" ? "All apps" : s.Trim();
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Collapsed when the process filter is global ("*"), visible otherwise.</summary>
public sealed class IsGlobalProcessConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var s = value as string;
        return string.IsNullOrWhiteSpace(s) || s.Trim() == "*" ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>"destiny2.exe" → " · destiny2.exe", "" → "": the optional end of a line.</summary>
public sealed class DotPrefixConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string { Length: > 0 } s ? $" · {s}" : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// The line under a macro's name is "category · app · description", each of them optional. Parameter: "app" or
/// "description" = is something before it, so it needs a dot; "line" = is there anything to show at all.
/// </summary>
public sealed class DetailLineConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not MacroDefinition m) return Visibility.Collapsed;
        bool category = m.OwnCategory.Length > 0;
        bool app = !string.IsNullOrWhiteSpace(m.ProcessFilter) && m.ProcessFilter.Trim() != "*";
        bool shown = parameter switch
        {
            "app" => category,
            "description" => category || app,
            _ => category || app || !string.IsNullOrWhiteSpace(m.Description)
        };
        return shown ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class IndexPlusOneConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int i ? (i + 1).ToString(culture) : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
