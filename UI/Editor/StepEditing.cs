using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MacroMaster.Core.Models;
using Binding = System.Windows.Data.Binding;

namespace MacroMaster.UI.Editor;

/// <summary>A value/label pair for the small dropdowns inside each step row.</summary>
public sealed record Choice(object Value, string Label)
{
    // The dropdown's closed state renders the item itself, so it must read as its label
    public override string ToString() => Label;
}

/// <summary>Dropdown options for the inline step editors, worded for people rather than Win32.</summary>
public static class StepChoices
{
    public static List<Choice> KeyTypes { get; } = new()
    {
        new(ActionType.KeyTap, "Press"),
        new(ActionType.KeyDown, "Hold down"),
        new(ActionType.KeyUp, "Let go of"),
    };

    public static List<Choice> MouseTypes { get; } = new()
    {
        new(ActionType.MouseClick, "Click"),
        new(ActionType.MouseDown, "Hold down"),
        new(ActionType.MouseUp, "Let go of"),
        new(ActionType.MouseScroll, "Scroll"),
    };

    public static List<Choice> MouseButtons { get; } = new()
    {
        new(MouseButtonType.Left, "left button"),
        new(MouseButtonType.Right, "right button"),
        new(MouseButtonType.Middle, "middle button"),
        new(MouseButtonType.XButton1, "side button 4"),
        new(MouseButtonType.XButton2, "side button 5"),
    };

    // Values: MacroAction.ScrollsDown, MovesLeft and MovesUp
    public static List<Choice> ScrollDirections { get; } = new() { new(false, "up"), new(true, "down") };
    public static List<Choice> SidewaysDirections { get; } = new() { new(true, "left"), new(false, "right") };
    public static List<Choice> UpDownDirections { get; } = new() { new(true, "up"), new(false, "down") };

    /// <summary>Values are the command names <c>InputSimulator.SendMediaCommand</c> understands.</summary>
    public static List<Choice> MediaCommands { get; } = new()
    {
        new("PlayPause", "Play / pause"),
        new("Next", "Next track"),
        new("Prev", "Previous track"),
        new("Stop", "Stop"),
        new("VolumeUp", "Volume up"),
        new("VolumeDown", "Volume down"),
        new("Mute", "Mute"),
    };
}

/// <summary>Picks the inline editor for a step: key, mouse, wait, move, text or media key.</summary>
public sealed class StepTemplateSelector : DataTemplateSelector
{
    public DataTemplate? KeyTemplate { get; set; }
    public DataTemplate? MouseTemplate { get; set; }
    public DataTemplate? WaitTemplate { get; set; }
    public DataTemplate? MoveTemplate { get; set; }
    public DataTemplate? TextTemplate { get; set; }
    public DataTemplate? MediaTemplate { get; set; }
    public DataTemplate? MoveToTemplate { get; set; }
    public DataTemplate? PixelTemplate { get; set; }
    public DataTemplate? RepeatStartTemplate { get; set; }
    public DataTemplate? RepeatEndTemplate { get; set; }
    public DataTemplate? OtherTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => item is MacroAction a
        ? a.Type switch
        {
            ActionType.KeyTap or ActionType.KeyDown or ActionType.KeyUp => KeyTemplate,
            ActionType.MouseClick or ActionType.MouseDown or ActionType.MouseUp or ActionType.MouseScroll => MouseTemplate,
            ActionType.Delay => WaitTemplate,
            ActionType.MouseMoveRelative => MoveTemplate,
            ActionType.MouseMoveAbsolute => MoveToTemplate,
            ActionType.WaitForPixel => PixelTemplate,
            ActionType.RepeatStart => RepeatStartTemplate,
            ActionType.RepeatEnd => RepeatEndTemplate,
            ActionType.Text => TextTemplate,
            ActionType.Media => MediaTemplate,
            _ => OtherTemplate
        }
        : null;
}

/// <summary>Indents a step row by how many repeat blocks it is inside (keeps the 6 px gap below each row).</summary>
public sealed class DepthToMarginConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => new Thickness((value is int depth ? Math.Min(depth, 6) : 0) * 22, 0, 0, 6);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>"#RRGGBB" → a brush for the colour swatch of a "wait for pixel" step (transparent if not a colour).</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => MacroAction.TryParseColor(value as string, out int r, out int g, out int b)
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)r, (byte)g, (byte)b))
            : System.Windows.Media.Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Shows a key name as it appears on a keycap ("j" → "J"; empty → "Set key").</summary>
public sealed class KeyLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = (value as string)?.Trim();
        if (string.IsNullOrEmpty(key)) return "Set key";
        return key.Length == 1 ? key.ToUpperInvariant() : key;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
