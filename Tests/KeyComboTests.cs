using MacroMaster.Core.Engine;
using MacroMaster.Core.Models;
using MacroMaster.Core.Native;
using Xunit;
using static MacroMaster.Tests.EngineHarness;

namespace MacroMaster.Tests;

/// <summary>The quick-open key can be several keys held together, e.g. Ö + Ä + Ü + L.</summary>
public class KeyComboTests
{
    private const int Oe = 0xC0, Ae = 0xDE, Ue = 0xBA, M = 'M', F9 = 0x78;

    [Theory]
    [InlineData("öäül", "Ö + Ä + Ü + L")]
    [InlineData("ÖÄÜL", "Ö + Ä + Ü + L")]
    [InlineData("Ö+Ä+Ü+L", "Ö + Ä + Ü + L")]
    [InlineData(" ö  ä ü l ", "Ö + Ä + Ü + L")]
    [InlineData("ö, ä", "Ö + Ä")]
    [InlineData("l, m", "L + M")]
    [InlineData("12", "1 + 2")]
    [InlineData("ctrl+m", "Ctrl + M")]
    [InlineData("M + Shift + Ctrl", "Ctrl + Shift + M")]
    [InlineData("Ctrl + Page Down", "Ctrl + PgDn")]
    [InlineData("Ctrl + Num+", "Ctrl + Num+")]
    [InlineData("f9", "F9")]
    [InlineData("page down", "PgDn")]
    [InlineData("Num+", "Num+")]
    [InlineData("+", "+")]
    [InlineData("LeftCtrl", "LeftCtrl")]
    public void Typed_text_is_understood_and_reads_back_the_same(string typed, string shown)
    {
        var combo = KeyCombo.Parse(typed);
        Assert.Equal(shown, combo?.Text);
        Assert.Equal(combo!.Keys, KeyCombo.Parse(combo.Text)!.Keys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    [InlineData("öö")]
    [InlineData("L + L")]
    [InlineData("Ctrl + ")]
    [InlineData("L++")]
    [InlineData("Ctrl + NoSuchKey")]
    [InlineData("qwert")] // a word, not five keys
    [InlineData("ö!?")]
    public void Anything_else_is_not(string? typed) => Assert.Null(KeyCombo.Parse(typed));

    [Fact]
    public void Capture_takes_either_side_of_a_modifier_but_keeps_the_side_of_a_single_key()
    {
        Assert.Equal("Ctrl + M", KeyCombo.FromPressed(new[] { M, 0xA3 })!.Text);
        Assert.Equal(new[] { 0xA3 }, KeyCombo.FromPressed(new[] { 0xA3 })!.Keys);
        Assert.Equal("Ö + Ä + Ü + L", KeyCombo.FromPressed(new[] { Oe, Ae, Ue, L })!.Text);
        Assert.Null(KeyCombo.FromPressed(Array.Empty<int>()));
    }

    private static (EngineHarness H, Func<int> Opened) WithQuickOpen(string key, params MacroProfile[] profiles)
    {
        var h = new EngineHarness(profiles);
        h.Settings.QuickOpenKey = key;
        int opened = 0;
        h.Engine.OnQuickOpenRequested += () => opened++;
        return (h, () => opened);
    }

    [Theory]
    [InlineData(Oe, Ae, Ue, L)]
    [InlineData(L, Ue, Ae, Oe)]
    [InlineData(Ae, L, Oe, Ue)]
    public void Opens_once_all_keys_are_down_in_any_order(int a, int b, int c, int d)
    {
        var (h, opened) = WithQuickOpen("Ö + Ä + Ü + L");
        using (h)
        {
            Assert.False(h.Press(a));
            Assert.False(h.Press(b));
            Assert.False(h.Press(c));
            Assert.Equal(0, opened());
            Assert.True(h.Press(d)); // the last key is swallowed, like a macro's hotkey
            Assert.Equal(1, opened());

            h.Release(d);
            Assert.True(h.Press(d)); // the others still held: again
            Assert.Equal(2, opened());
        }
    }

    [Fact]
    public void One_key_missing_or_let_go_does_nothing()
    {
        var (h, opened) = WithQuickOpen("Ö + Ä + Ü + L");
        using (h)
        {
            h.Press(Oe); h.Press(Ae); h.Press(Ue);
            h.Release(Ae);
            Assert.False(h.Press(L));
            Assert.False(h.Tap(F6));
            Assert.Equal(0, opened());
        }
    }

    [Fact]
    public void Works_while_the_engine_is_off_and_while_sprinting()
    {
        var (h, opened) = WithQuickOpen("Ö + L");
        using (h)
        {
            h.Engine.SetMasterEngineEnabled(false);
            h.Press(Shift); h.Press(Oe); h.Press(L);
            Assert.Equal(1, opened());
        }
    }

    [Fact]
    public void With_a_modifier_in_it_the_other_modifiers_have_to_be_up()
    {
        var (h, opened) = WithQuickOpen("Ctrl + M");
        using (h)
        {
            h.Press(Ctrl); h.Press(Shift);
            Assert.False(h.Tap(M)); // Ctrl+Shift+M belongs to the app in front
            Assert.Equal(0, opened());
            h.Release(Shift);
            Assert.True(h.Tap(M));
            Assert.Equal(1, opened());
        }
    }

    [Fact]
    public void A_single_key_works_as_before()
    {
        var (h, opened) = WithQuickOpen("F9");
        using (h)
        {
            Assert.True(h.Tap(F9));
            h.Press(Ctrl);
            Assert.True(h.Tap(F9));
            Assert.Equal(2, opened());
        }
    }

    [Fact]
    public void A_macro_on_one_of_the_keys_still_runs_and_the_combination_goes_first()
    {
        var p = Profile("P", new[] { "*" }, Macro("A", "L", actions: Type("ran")));
        var (h, opened) = WithQuickOpen("Ö + Ä + Ü + L", p);
        using (h)
        {
            h.Tap(L);
            Assert.True(WaitFor(() => h.Sim.Count("char r") == 1 && !h.Engine.IsAnyMacroRunning));

            h.Press(Oe); h.Press(Ae); h.Press(Ue); h.Press(L);
            Assert.Equal(1, opened());
            Thread.Sleep(80);
            Assert.Equal(1, h.Sim.Count("char r"));
        }
    }

    [Theory]
    [InlineData("Ö + Ä + Ü + L", "L", "", null)]
    [InlineData("Ö + Ä + Ü + L", "L", "ä,ö", null)]
    [InlineData("Ö + Ä + Ü + L", "L", "ä,ö,ü", "Ö + Ä + Ü + L is the quick-open key, so this never runs")]
    [InlineData("Ö + Ä + Ü + L", "ü", "l,ä,ö,F6", "Ö + Ä + Ü + L is the quick-open key, so this never runs")]
    [InlineData("Ctrl + M", "M", "", null)]
    [InlineData("Ctrl + M", "M", "Ctrl", "Ctrl + M is the quick-open key, so this never runs")]
    [InlineData("Ctrl + M", "M", "Ctrl,Shift", null)]
    [InlineData("F9", "L", "F9", "F9 is the quick-open key, so this never runs")]
    public void Only_a_hotkey_that_presses_all_of_it_is_reported(string quickOpen, string key, string extra, string? problem)
    {
        var m = Macro("A", key);
        foreach (string k in extra.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (k == "Ctrl") m.Trigger.RequireCtrl = true;
            else if (k == "Shift") m.Trigger.RequireShift = true;
            else m.Trigger.ChordKeys.Add(k);
        }
        var p = Profile("P", new[] { "*" }, m);
        Assert.Equal(problem, HotkeyCheck.Problems(new[] { p }, new AppSettings { QuickOpenKey = quickOpen }).GetValueOrDefault(m));
    }
}
