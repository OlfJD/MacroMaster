using MacroMaster.Core.Engine;
using MacroMaster.Core.Models;
using MacroMaster.Core.Native;
using Xunit;
using static MacroMaster.Tests.EngineHarness;

namespace MacroMaster.Tests;

/// <summary>
/// The hooks' idea of which keys are held (events are fed in directly, no hook is installed), including
/// releases Windows never reported: lock screen, permission prompt, administrator window.
/// </summary>
public class HookKeyStateTests
{
    private const int Win = 0x5B;

    private readonly HashSet<int> _windows = new(); // what Windows itself counts as down
    private readonly List<int> _handled = new();
    private readonly LowLevelKeyboardHook _hook = new();

    public HookKeyStateTests()
    {
        _hook.IsDownForWindows = _windows.Contains;
        _hook.OnKeyDown += (vk, _) => { _handled.Add(vk); return vk == F6; }; // F6 is a hotkey: swallowed
    }

    /// <summary>A physical event. As in Windows, its own key state follows after the hook, unless it was swallowed.</summary>
    private bool Key(int vk, bool down)
    {
        bool swallowed = _hook.HandleEvent(vk, down, isInjected: false);
        if (!swallowed) { if (down) _windows.Add(vk); else _windows.Remove(vk); }
        return swallowed;
    }

    private void Injected(int vk, bool down)
    {
        _hook.HandleEvent(vk, down, isInjected: true);
        if (down) _windows.Add(vk); else _windows.Remove(vk);
    }

    [Fact]
    public void A_key_let_go_of_on_the_lock_screen_does_not_count_as_held_afterwards()
    {
        Key(Win, true);
        Key(L, true);
        _windows.Clear(); // both let go of on the lock screen: no hook event

        Key(F6, true);
        Assert.False(_hook.IsKeyDown(Win));
        Assert.False(_hook.IsKeyDown(L));

        // And its next press is a new press, not auto-repeat
        _handled.Clear();
        Key(L, true);
        Assert.Equal(new[] { L }, _handled);
    }

    [Fact]
    public void Held_keys_stay_held_and_auto_repeat_is_not_a_new_press()
    {
        Key(Shift, true);
        Key(L, true);
        for (int i = 0; i < 5; i++) Key(L, true);

        Assert.True(_hook.IsKeyDown(0x10));
        Assert.Equal(new[] { Shift, L }, _handled);
    }

    [Fact]
    public void A_swallowed_hotkey_stays_held_although_Windows_never_saw_it()
    {
        Assert.True(Key(F6, true));
        for (int i = 0; i < 5; i++) Assert.True(Key(F6, true)); // its repeats are swallowed, not handled again
        Key(L, true);

        Assert.True(_hook.IsKeyDown(F6));
        Assert.Equal(new[] { F6, L }, _handled);
        Assert.True(Key(F6, false));
        Assert.False(_hook.IsKeyDown(F6));
    }

    [Fact]
    public void A_key_the_user_holds_while_a_macro_taps_it_stays_held()
    {
        Key('W', true);
        Injected('W', true);
        Injected('W', false); // for Windows W is up now, the finger is still on it

        Key(L, true);
        Assert.True(_hook.IsKeyDown('W'));

        _handled.Clear();
        Key('W', true); // auto-repeat goes on
        Assert.Empty(_handled);
    }

    [Theory]
    [InlineData(0x7C, 0x10, 0, false)]  // F13 from a macro pad's driver: the user pressed it
    [InlineData(0x87, 0x90, 0, false)]  // F24, let go of
    [InlineData(0x7C, 0x00, 0, false)]  // F13 from a keyboard that has one
    [InlineData(0x7B, 0x10, 0, true)]   // F12 from a program
    [InlineData('L', 0x10, 0, true)]
    [InlineData('L', 0x00, 0, false)]
    [InlineData(0x7C, 0x10, 0x1234, false)]
    public void Only_F13_to_F24_count_when_another_program_sends_them(int vk, uint flags, uint extraInfo, bool ignored)
        => Assert.Equal(ignored, LowLevelKeyboardHook.IsProgramInput(vk, flags, extraInfo));

    [Fact]
    public void Keys_MacroMaster_sends_never_count()
    {
        foreach (ushort vk in new ushort[] { 0x7C, 0x80, 0x87, 'L', 0x7B })
            Assert.True(LowLevelKeyboardHook.IsProgramInput(vk, 0x10, InputSimulator.KeyEvent(vk, isKeyUp: false).dwExtraInfo));
        Assert.Equal(UIntPtr.Zero, InputSimulator.KeyEvent('L', isKeyUp: false).dwExtraInfo); // sent as before
    }

    [Fact]
    public void An_error_while_handling_a_key_does_not_get_out_of_the_hook()
    {
        _hook.OnKeyUp += (_, _) => throw new InvalidOperationException("boom");
        Key(L, true);
        Assert.False(Key(L, false)); // Windows would end the whole app
        Assert.False(_hook.IsKeyDown(L));
    }

    [Fact]
    public void Mouse_buttons_are_tracked_but_never_their_own_extra_key()
    {
        var mouse = new LowLevelMouseHook();
        var duringPress = new List<bool>();
        mouse.OnMouseEvent += (b, down) => { if (down) duringPress.Add(mouse.IsButtonDown(b)); return false; };

        mouse.HandleEvent(MouseButtonType.XButton1, true);
        Assert.Equal(new[] { false }, duringPress);
        Assert.True(mouse.IsButtonDown(MouseButtonType.XButton1));
        mouse.HandleEvent(MouseButtonType.XButton1, false);
        Assert.False(mouse.IsButtonDown(MouseButtonType.XButton1));
    }

    [Fact]
    public void A_mouse_button_works_as_an_extra_key()
    {
        var m = Macro("M", "F6", actions: Type("a"));
        m.Trigger.ChordKeys.Add("XButton1");
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), m));

        Assert.False(h.Tap(F6));
        h.Press(0x05); // the harness keeps mouse buttons with the keys
        Assert.True(h.Tap(F6));
    }
}

/// <summary>Several macros at once, and stopping while other keys are held.</summary>
public class SeveralMacrosTests
{
    private static MacroAction KeyDown(string key) => new() { Type = ActionType.KeyDown, Key = key };
    private static MacroDefinition Clicker(string key = "l") => Macro("Clicker", key, ExecutionMode.Toggle, actions: new[] { Type("c"), Wait(10) });

    [Theory]
    [InlineData("hotkey")]
    [InlineData("switch")]
    [InlineData("other profile")]
    public void Stopping_one_macro_leaves_what_another_one_holds(string how)
    {
        // "Hold left click" went on, still shown as running, but with its button let go of
        var hold = Macro("Hold click", "F6", ExecutionMode.Toggle, actions: MouseDown());
        var clicker = Clicker();
        using var h = new EngineHarness(Profile("A", Array.Empty<string>(), hold), Profile("B", Array.Empty<string>(), clicker));
        h.Tap(F6);
        h.Tap(L);
        Assert.True(WaitFor(() => h.Sim.Count("mouse down Left") == 1 && h.Sim.Count("char c") >= 2));

        if (how == "hotkey") h.Tap(L);
        else if (how == "switch") h.Engine.StopMacro(clicker);
        else h.Engine.SetProfileOn(h.Engine.Profiles[1], false);
        Thread.Sleep(100);

        Assert.False(clicker.IsRunning);
        Assert.True(hold.IsRunning);
        Assert.Equal(0, h.Sim.Count("mouse up Left"));

        h.Tap(F6);
        Assert.True(WaitFor(() => h.Sim.Count("mouse up Left") == 1));
    }

    [Fact]
    public void A_key_two_macros_hold_is_let_go_of_by_the_last_one()
    {
        var a = Macro("A", "F6", ExecutionMode.Toggle, actions: KeyDown("W"));
        var b = Macro("B", "l", ExecutionMode.Toggle, actions: KeyDown("W"));
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), a, b));
        h.Tap(F6);
        h.Tap(L);
        Assert.True(WaitFor(() => h.Sim.Count("key down W") == 2));

        h.Tap(F6);
        Thread.Sleep(80);
        Assert.Equal(0, h.Sim.Count("key up W"));

        h.Tap(L);
        Assert.True(WaitFor(() => h.Sim.Count("key up W") == 1));
    }

    [Fact]
    public void The_engine_switch_still_releases_everything()
    {
        var a = Macro("A", "F6", ExecutionMode.Toggle, actions: KeyDown("W"));
        var b = Macro("B", "l", ExecutionMode.Toggle, actions: MouseDown());
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), a, b));
        h.Tap(F6);
        h.Tap(L);
        Assert.True(WaitFor(() => h.Sim.Count("key down W") == 1 && h.Sim.Count("mouse down Left") == 1));

        h.Tap(F12);

        Assert.True(WaitFor(() => h.Sim.Count("key up W") == 1 && h.Sim.Count("mouse up Left") == 1));
        Assert.False(h.Engine.IsAnyMacroRunning);
    }

    [Fact]
    public void A_loop_stops_on_its_hotkey_while_Shift_is_held()
    {
        var clicker = Clicker();
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), clicker));
        h.Press(Shift);
        Assert.False(h.Tap(L)); // starting still wants exactly L
        Assert.False(clicker.IsRunning);

        h.Release(Shift);
        h.Tap(L);
        Assert.True(clicker.IsRunning);

        h.Press(Shift); // sprinting
        Assert.True(h.Tap(L));
        Assert.False(clicker.IsRunning);
    }

    [Fact]
    public void Another_macro_on_Shift_plus_the_same_key_still_gets_it()
    {
        var clicker = Clicker();
        var other = Macro("Other", "l", actions: Type("o"));
        other.Trigger.RequireShift = true;
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), clicker, other));
        h.Tap(L);

        h.Press(Shift);
        h.Tap(L);

        Assert.True(WaitFor(() => h.Sim.Count("char o") == 1));
        Assert.True(clicker.IsRunning);
    }

    [Fact]
    public void A_repeat_run_counts_as_running_so_no_update_cuts_it_off()
    {
        var slow = Macro("Slow", "l", ExecutionMode.RepeatCount, actions: new[] { Type("a"), Wait(20) });
        slow.RepeatCount = 5;
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), slow));
        Assert.False(h.Engine.IsAnyMacroRunning);
        h.Tap(L);
        Assert.True(h.Engine.IsAnyMacroRunning);
        Assert.True(WaitFor(() => h.Sim.Count("char a") == 5 && !h.Engine.IsAnyMacroRunning));
    }

    [Fact]
    public void A_release_Windows_refused_is_sent_once_it_takes_input_again()
    {
        // Stopped during a permission prompt: W used to stay held for good
        var walk = Macro("Walk", "F6", ExecutionMode.Toggle, actions: KeyDown("W"));
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), walk));
        h.Tap(F6);
        Assert.True(WaitFor(() => h.Sim.Count("key down W") == 1));

        h.Sim.RefuseInput = true;
        h.Engine.StopMacro(walk);
        Thread.Sleep(50);
        h.Engine.WatchdogTick();
        Assert.Equal(0, h.Sim.Count("key up W"));

        h.Sim.RefuseInput = false;
        h.Engine.WatchdogTick();
        h.Engine.WatchdogTick();
        Assert.Equal(1, h.Sim.Count("key up W"));
    }

    [Fact]
    public void Locking_the_PC_ends_while_held_macros()
    {
        var held = Macro("Held", "F6", ExecutionMode.HoldWhileDown, actions: new[] { Type("c"), Wait(10) });
        var loop = Clicker();
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), held, loop));
        h.Press(F6);
        h.Tap(L);
        Assert.True(held.IsRunning && loop.IsRunning);

        h.Engine.ForgetHeldKeys(); // F6 is let go of on the lock screen

        Assert.False(held.IsRunning);
        Assert.True(loop.IsRunning);
    }

    [Fact]
    public void Runs_do_not_leave_a_Windows_timer_open()
    {
        var m = Macro("Once", "l", actions: Wait(3));
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), m));
        int Play(int times)
        {
            for (int i = 0; i < times; i++) { h.Tap(L); Assert.True(WaitFor(() => !h.Engine.IsAnyMacroRunning)); }
            Thread.Sleep(100);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            return p.HandleCount;
        }
        int before = Play(20);
        Assert.InRange(Play(200) - before, int.MinValue, 100); // was one per run
    }

    [Theory]
    [InlineData("F12", "the engine on / off key")]
    [InlineData("f9", "the quick-open key")]
    [InlineData("F6", null)]
    [InlineData("", null)]
    public void Keys_MacroMaster_uses_itself_are_known(string key, string? use)
        => Assert.Equal(use, MacroEngine.ReservedFor(key, new AppSettings { QuickOpenKey = "F9" }));
}
