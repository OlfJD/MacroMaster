using MacroMaster.Core.Models;
using MacroMaster.Core.Native;

namespace MacroMaster.Core.Engine;

/// <summary>
/// Finds macros that are switched on but whose hotkey does nothing (or something else): no hotkey, a key
/// MacroMaster uses itself, or the hotkey of another macro. The macro list and the editor both ask here.
/// </summary>
public static class HotkeyCheck
{
    /// <summary>Two triggers with the same signature react to the same key press. "" = no (known) key.</summary>
    public static string Signature(MacroTrigger t)
    {
        int primary = KeyHelper.NormalizeToVk(t.PrimaryKey);
        if (primary == 0) return string.Empty;
        var chords = t.ChordKeys.Select(KeyHelper.NormalizeToVk).Where(v => v != 0).OrderBy(v => v);
        return $"{primary}|{t.RequireCtrl}{t.RequireShift}{t.RequireAlt}{t.RequireWin}|{string.Join(",", chords)}";
    }

    /// <summary>
    /// The part of this hotkey that MacroMaster handles itself before any macro, and what it is
    /// ("the quick-open key"); null if there is none. A quick-open combination only counts if pressing
    /// this hotkey presses all of it.
    /// </summary>
    public static (string Keys, string Use)? Reserved(MacroTrigger t, AppSettings settings)
    {
        foreach (string key in t.ChordKeys.Prepend(t.PrimaryKey))
        {
            if (MacroEngine.ReservedFor(key, settings) is { } use) return (key.ToUpperInvariant(), use);
        }

        if (KeyCombo.Parse(settings.QuickOpenKey) is not { Keys.Count: > 1 } quickOpen) return null;
        var pressed = t.ChordKeys.Prepend(t.PrimaryKey).Select(KeyHelper.NormalizeToVk).Where(vk => vk != 0).ToHashSet();
        if (t.RequireCtrl) pressed.Add(0x11);
        if (t.RequireShift) pressed.Add(0x10);
        if (t.RequireAlt) pressed.Add(0x12);
        if (t.RequireWin) pressed.Add(0x5B);
        return pressed.Any(vk => quickOpen.IsCompletedBy(vk, pressed.Contains)) ? (quickOpen.Text, "the quick-open key") : null;
    }

    /// <summary>Why this macro can never start, however often its hotkey is pressed; null if it can.</summary>
    public static string? WhyNever(MacroDefinition m, MacroProfile profile, AppSettings settings)
    {
        if (!m.HasHotkey) return "No hotkey yet, so nothing can start it";
        if (Signature(m.Trigger).Length == 0) return $"MacroMaster doesn't know the key “{m.Trigger.PrimaryKey}”, so nothing can start it";
        if (Reserved(m.Trigger, settings) is { } reserved)
            return $"{reserved.Keys} is {reserved.Use}, so this never runs";
        if (AppsOf(profile, m.ProcessFilter) is { Count: 0 })
            return $"Only for {m.ProcessFilter.Trim()}, but this profile only works in {profile.AppsText}";
        return null;
    }

    /// <summary>The first of <paramref name="others"/> that would answer to the same key press in the same app.</summary>
    public static (MacroDefinition Macro, MacroProfile Profile)? ClashOf(
        MacroDefinition m, MacroProfile? profile, IEnumerable<(MacroDefinition Macro, MacroProfile Profile)> others)
    {
        string mine = Signature(m.Trigger);
        if (mine.Length == 0) return null;
        var apps = AppsOf(profile, m.ProcessFilter);

        foreach (var o in others)
        {
            if (o.Macro == m || !o.Macro.IsEnabled || Signature(o.Macro.Trigger) != mine) continue;
            // Modes of one group share their hotkey on purpose: only the active one reacts
            if (m.RequiresArming && o.Macro.RequiresArming && m.ModeGroupKey == o.Macro.ModeGroupKey && (profile == null || o.Profile == profile)) continue;
            if (CanMeet(apps, AppsOf(o.Profile, o.Macro.ProcessFilter))) return o;
        }
        return null;
    }

    /// <summary>What to warn about in the macro list, for every macro that is switched on and has a problem.</summary>
    public static Dictionary<MacroDefinition, string> Problems(IEnumerable<MacroProfile> profiles, AppSettings settings)
    {
        var problems = new Dictionary<MacroDefinition, string>();
        var able = new List<(MacroDefinition Macro, MacroProfile Profile)>();
        foreach (var p in profiles)
        {
            foreach (var m in p.Macros.Where(m => m.IsEnabled))
            {
                if (WhyNever(m, p, settings) is { } never) problems[m] = never;
                else able.Add((m, p));
            }
        }

        foreach (var sameKey in able.GroupBy(x => Signature(x.Macro.Trigger)).Where(g => g.Skip(1).Any()))
        {
            foreach (var (m, p) in sameKey)
            {
                // Another profile only gets in the way while both are switched on
                var rivals = sameKey.Where(o => o.Profile == p || (o.Profile.IsOn && p.IsOn));
                if (ClashOf(m, p, rivals) is not { } clash) continue;
                string where = clash.Profile == p ? "" : $" in {clash.Profile.Name}";
                problems[m] = $"Same hotkey as “{clash.Macro.Name}”{where}: only one of them runs";
            }
        }
        return problems;
    }

    /// <summary>Apps a macro can run in: null = every app, empty = none (its own app isn't one of the profile's).</summary>
    private static HashSet<string>? AppsOf(MacroProfile? profile, string? filter)
    {
        HashSet<string>? apps = profile == null || profile.TargetProcesses.Count == 0 || profile.TargetProcesses.Any(IsAnyApp)
            ? null : profile.TargetProcesses.Select(AppName).ToHashSet();
        if (IsAnyApp(filter)) return apps;

        string own = AppName(filter!);
        return apps == null || apps.Contains(own) ? new HashSet<string> { own } : new HashSet<string>();
    }

    private static bool CanMeet(HashSet<string>? a, HashSet<string>? b) =>
        a == null ? b is not { Count: 0 } : b == null ? a.Count > 0 : a.Overlaps(b);

    // Both the way ProcessWatcher.IsProcessActive reads a filter
    private static bool IsAnyApp(string? filter) => string.IsNullOrWhiteSpace(filter) || filter == "*";

    private static string AppName(string filter)
    {
        string name = filter.Trim().ToLowerInvariant();
        return name.EndsWith(".exe") ? name[..^4] : name;
    }
}
