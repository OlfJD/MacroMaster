using MacroMaster.Core.Engine;
using MacroMaster.Core.Models;
using MacroMaster.Core.Parsers;
using Xunit;

namespace MacroMaster.Tests;

/// <summary>The warnings in the macro list: switched on, but the hotkey does nothing or something else.</summary>
public class HotkeyCheckTests
{
    private readonly AppSettings _settings = new() { EngineToggleKey = "F12", QuickOpenKey = "F11" };

    private static MacroDefinition Macro(string name, string key, string app = "*", string? group = null) => new()
    {
        Name = name,
        Trigger = new MacroTrigger { PrimaryKey = key },
        ProcessFilter = app,
        RequiresArming = group != null,
        ArmingGroupName = group ?? string.Empty
    };

    private static MacroProfile Profile(string name, string[] apps, params MacroDefinition[] macros)
    {
        var p = new MacroProfile { Name = name, TargetProcesses = apps.ToList() };
        foreach (var m in macros) p.Macros.Add(m);
        return p;
    }

    private string? ProblemOf(MacroDefinition m, params MacroProfile[] profiles) =>
        HotkeyCheck.Problems(profiles, _settings).GetValueOrDefault(m);

    [Theory]
    [InlineData("F6")]
    [InlineData("Mouse 4")]
    [InlineData("Middle Click")]
    [InlineData("ä")]
    public void A_normal_hotkey_is_fine(string key)
    {
        var m = Macro("A", key);
        Assert.Null(ProblemOf(m, Profile("P", new[] { "*" }, m)));
    }

    [Fact]
    public void No_hotkey_or_an_unknown_key_is_reported()
    {
        var none = Macro("A", "");
        var unknown = Macro("B", "NoSuchKey");
        var p = Profile("P", new[] { "*" }, none, unknown);
        Assert.Contains("No hotkey", ProblemOf(none, p));
        Assert.Contains("NoSuchKey", ProblemOf(unknown, p)); // and not "same hotkey as A": both have no key code
    }

    [Fact]
    public void A_key_MacroMaster_uses_itself_is_reported_also_as_part_of_a_combination()
    {
        var engine = Macro("A", "f12");
        var chord = Macro("B", "L");
        chord.Trigger.ChordKeys.Add("F11");
        var p = Profile("P", new[] { "*" }, engine, chord);
        Assert.Equal("F12 is the engine on / off key, so this never runs", ProblemOf(engine, p));
        Assert.Equal("F11 is the quick-open key, so this never runs", ProblemOf(chord, p));
    }

    [Fact]
    public void Two_macros_on_one_hotkey_are_both_reported_until_one_is_switched_off()
    {
        var a = Macro("Walk", "F6");
        var b = Macro("Skate", "f6");
        var p = Profile("P", new[] { "*" }, a, b);
        Assert.Equal("Same hotkey as “Skate”: only one of them runs", ProblemOf(a, p));
        Assert.Equal("Same hotkey as “Walk”: only one of them runs", ProblemOf(b, p));

        b.IsEnabled = false;
        Assert.Null(ProblemOf(a, p));
        Assert.Null(ProblemOf(b, p)); // switched off on purpose: nothing to warn about
    }

    [Fact]
    public void Modifiers_and_extra_keys_make_it_another_hotkey()
    {
        var a = Macro("A", "F6");
        var b = Macro("B", "F6");
        b.Trigger.RequireCtrl = true;
        var c = Macro("C", "F6");
        c.Trigger.ChordKeys.Add("J");
        Assert.Empty(HotkeyCheck.Problems(new[] { Profile("P", new[] { "*" }, a, b, c) }, _settings));
    }

    [Fact]
    public void Modes_of_one_group_share_their_hotkey_on_purpose()
    {
        var a = Macro("Well", "F6", group: "Skate");
        var b = Macro("Ground", "F6", group: "Skate");
        var other = Macro("Other group", "F6", group: "Jump");
        Assert.Null(ProblemOf(a, Profile("P", new[] { "*" }, a, b)));
        Assert.Contains("Other group", ProblemOf(a, Profile("P", new[] { "*" }, a, b, other)));
    }

    [Fact]
    public void Another_profile_counts_only_while_both_are_on()
    {
        var a = Macro("A", "F6");
        var b = Macro("B", "F6");
        var one = Profile("One", new[] { "*" }, a);
        var two = Profile("Two", Array.Empty<string>(), b);
        Assert.Equal("Same hotkey as “B” in Two: only one of them runs", ProblemOf(a, one, two));

        two.IsOn = false;
        Assert.Null(ProblemOf(a, one, two));
        Assert.Null(ProblemOf(b, one, two));
    }

    [Fact]
    public void Two_games_can_use_the_same_hotkey()
    {
        var a = Macro("A", "F6");
        var b = Macro("B", "F6");
        Assert.Null(ProblemOf(a, Profile("One", new[] { "destiny2.exe" }, a), Profile("Two", new[] { "javaw.exe" }, b)));
        Assert.NotNull(ProblemOf(a, Profile("One", new[] { "destiny2.exe" }, a), Profile("Two", new[] { "Destiny2" }, b)));

        var here = Macro("C", "F7", "destiny2.exe");
        var there = Macro("D", "F7", "javaw.exe");
        var everywhere = Macro("E", "F7");
        Assert.Null(ProblemOf(here, Profile("P", new[] { "*" }, here, there)));
        Assert.Contains("“E”", ProblemOf(here, Profile("P", new[] { "*" }, here, there, everywhere)));
    }

    [Fact]
    public void A_macro_for_an_app_its_profile_never_runs_in_is_reported()
    {
        var m = Macro("A", "F6", "javaw.exe");
        Assert.Equal("Only for javaw.exe, but this profile only works in destiny2.exe", ProblemOf(m, Profile("P", new[] { "destiny2.exe" }, m)));
        Assert.Null(ProblemOf(m, Profile("P", new[] { "destiny2.exe", "javaw.exe" }, m)));
    }

    [Fact]
    public void A_changed_problem_reaches_the_row_and_is_never_saved()
    {
        var m = Macro("A", "F6");
        var seen = new List<string?>();
        m.PropertyChanged += (_, e) => seen.Add(e.PropertyName);
        m.Problem = "Same hotkey";
        m.Problem = "Same hotkey";
        Assert.Equal(new[] { nameof(MacroDefinition.Problem) }, seen);

        string json = System.Text.Json.JsonSerializer.Serialize(m);
        Assert.DoesNotContain("Same hotkey", json);
        Assert.DoesNotContain(nameof(MacroDefinition.OwnCategory), json);
        Assert.DoesNotContain(nameof(MacroProfile.AppsText), System.Text.Json.JsonSerializer.Serialize(new MacroProfile()));
    }

    [Fact]
    public void Profile_apps_as_text()
    {
        Assert.Equal("", Profile("P", new[] { "*" }).AppsText);
        Assert.Equal("", Profile("P", Array.Empty<string>()).AppsText);
        Assert.Equal("a.exe, b.exe", Profile("P", new[] { "a.exe", "b.exe" }).AppsText);
    }
}
