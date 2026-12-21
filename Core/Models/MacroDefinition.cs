using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace MacroMaster.Core.Models;

public enum ExecutionMode
{
    Once,           // Execute action sequence once
    Toggle,         // Start looping/holding when triggered; stop when triggered again
    HoldWhileDown,  // Run while trigger key is held down
    RepeatCount     // Repeat sequence N times
}

public class MacroDefinition : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Macro";
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "General"; // Gaming, Destiny 2, Minecraft, Utility
    
    // Status
    public bool IsEnabled { get; set; } = true;
    
    // Trigger
    public MacroTrigger Trigger { get; set; } = new();
    
    // Execution Mode
    public ExecutionMode Mode { get; set; } = ExecutionMode.Once;
    public int RepeatCount { get; set; } = 1;
    public int LoopDelayMs { get; set; } = 0; // Delay between loops if looping
    
    // Mode Arming (For multi-mode setups like Wellskate / Groundskate)
    public bool RequiresArming { get; set; } = false;
    public string ArmingKey { get; set; } = string.Empty; // e.g. "PgUp" or "PgDn"
    public string ArmingGroupName { get; set; } = string.Empty; // e.g. "Destiny Skate Modes"
    public string ArmingDisplayName { get; set; } = string.Empty; // e.g. "Wellskate (PgUp Mode)"
    public bool IsCurrentlyArmed { get; set; } = false;
    
    /// <summary>
    /// Show this macro on the mode indicator: a mode group's active mode is named there while its
    /// app is in front; a loop / while-held macro is named there while it runs. Old loop macros are
    /// switched off once on upgrade (MainWindow.MigrateData) so nothing new pops up unasked.
    /// </summary>
    public bool ShowOnIndicator { get; set; } = true;

    /// <summary>Whether <see cref="ShowOnIndicator"/> means anything for this macro (mode group or loop).</summary>
    [JsonIgnore]
    public bool CanShowOnIndicator => RequiresArming || Mode is ExecutionMode.Toggle or ExecutionMode.HoldWhileDown;

    // Game / Process Filtering
    public string ProcessFilter { get; set; } = "*"; // e.g. "destiny2.exe", "javaw.exe", "*" for global
    
    // Actions Sequence
    public ObservableCollection<MacroAction> Actions { get; set; } = new();

    // Source tracking
    public bool ImportedFromAhk { get; set; } = false;
    public string OriginalAhkScript { get; set; } = string.Empty;

    // Runtime tracking (not serialized)
    [JsonIgnore]
    public bool IsRunning { get; set; } = false;

    /// <summary>
    /// Why its hotkey does nothing although it is switched on (shown in the macro list), or "". Worked out by
    /// HotkeyCheck. The only property that notifies: it changes when another macro or a setting does.
    /// </summary>
    [JsonIgnore]
    public string Problem
    {
        get => _problem;
        set
        {
            if (_problem == value) return;
            _problem = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Problem)));
        }
    }
    private string _problem = string.Empty;
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The category every macro has until it's given one: says nothing, so the list doesn't show it.</summary>
    public const string DefaultCategory = "General";

    /// <summary>The category if it was chosen, otherwise "".</summary>
    [JsonIgnore]
    public string OwnCategory => string.IsNullOrWhiteSpace(Category) || Category == DefaultCategory ? string.Empty : Category;

    /// <summary>Has a hotkey, so it can actually be started. A macro saved without one is listed but never runs.</summary>
    [JsonIgnore]
    public bool HasHotkey => !string.IsNullOrWhiteSpace(Trigger?.PrimaryKey);

    /// <summary>Name of the mode group this macro belongs to, or "" when it doesn't switch modes. Used to group rows in the list.</summary>
    [JsonIgnore]
    public string ModeGroupKey => !RequiresArming ? string.Empty
                                : string.IsNullOrWhiteSpace(ArmingGroupName) ? DefaultModeGroupName
                                : ArmingGroupName.Trim();

    public const string DefaultModeGroupName = "Mode group";

    /// <summary>"Wellskate (PgUp Mode)" → "Wellskate". Falls back to the macro name.</summary>
    [JsonIgnore]
    public string ModeShortName
    {
        get
        {
            string s = ArmingDisplayName?.Trim() ?? string.Empty;
            int paren = s.IndexOf(" (", StringComparison.Ordinal);
            if (paren > 0 && s.EndsWith(')')) s = s[..paren];
            return string.IsNullOrWhiteSpace(s) ? Name : s;
        }
    }

    [JsonIgnore]
    public string StatusBadgeText
    {
        get
        {
            if (!IsEnabled) return "Disabled";
            if (IsRunning) return "Active";
            if (RequiresArming && IsCurrentlyArmed) return "Armed";
            return "Ready";
        }
    }
}
