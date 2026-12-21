using MacroMaster.Core.Models;
using MacroMaster.Core.Parsers;
using Xunit;

namespace MacroMaster.Tests;

/// <summary>Dropping an .ahk script on the window: the common AutoHotkey v1 and v2 forms come through as steps.</summary>
public class AhkImportTests
{
    private static string Steps(MacroDefinition m) => string.Join(", ", m.Actions.Select(a => a.DisplayText));

    [Fact]
    public void Version_2_blocks_with_braced_keys_are_read_completely()
    {
        var macros = AhkScriptParser.ParseAhkContent("""
            F7::
            {
                Send "{q down}"
                Sleep 30
                Send "{q up}"
                Send "{v}"
            }
            """, "Test");

        var m = Assert.Single(macros);
        Assert.Equal("F7", m.Trigger.PrimaryKey);
        Assert.Equal("Key Down: Q, Wait: 30 ms, Key Up: Q, Key Tap: V (Hold 50ms)", Steps(m));
    }

    [Fact]
    public void Version_1_hotkeys_with_commas_and_return_are_read()
    {
        var macros = AhkScriptParser.ParseAhkContent("""
            $F8::
            Send, {Esc}
            Sleep, 50
            Click
            return
            """, "Test");

        var m = Assert.Single(macros);
        Assert.Equal("F8", m.Trigger.PrimaryKey);
        Assert.Equal("Key Tap: ESC (Hold 50ms), Wait: 50 ms, Mouse Click: Left (Hold 50ms)", Steps(m));
    }

    [Fact]
    public void Several_keys_in_one_send_become_several_steps()
    {
        var m = Assert.Single(AhkScriptParser.ParseAhkContent("""F9::Send "{v}{Esc}" """, "Test"));
        Assert.Equal("Key Tap: V (Hold 50ms), Key Tap: ESC (Hold 50ms)", Steps(m));
    }

    [Fact]
    public void Modifiers_repeats_text_and_comments_in_a_send()
    {
        var m = Assert.Single(AhkScriptParser.ParseAhkContent("""
            ^+F10::
            {
                Send "^c"            ; copy
                Send "{Tab 2}"
                SendText "gg wp"
            }
            """, "Test"));

        Assert.True(m.Trigger.RequireCtrl);
        Assert.True(m.Trigger.RequireShift);
        Assert.Equal("Key Down: CTRL, Key Tap: C (Hold 50ms), Key Up: CTRL, Key Tap: TAB (Hold 50ms), Key Tap: TAB (Hold 50ms), Type: \"gg wp\"", Steps(m));
    }

    [Fact]
    public void A_two_key_combination_becomes_a_chord()
    {
        var m = Assert.Single(AhkScriptParser.ParseAhkContent("""a & b::Send "{x}" """, "Test"));
        Assert.Equal("b", m.Trigger.PrimaryKey);
        Assert.Equal(new[] { "a" }, m.Trigger.ChordKeys);
    }

    [Theory]
    [InlineData("while GetKeyState(\"XButton1\", \"P\")\n{\nClick\nSleep 50\n}")]
    [InlineData("Loop\n{\nif !GetKeyState(\"XButton1\", \"P\")\nbreak\nClick\nSleep 50\n}")]
    [InlineData("Loop\n{\nGetKeyState, state, XButton1, P\nif state = U\nbreak\nClick\nSleep 50\n}")]
    public void A_loop_while_its_own_hotkey_is_held_becomes_while_held(string body)
    {
        // Became a "once" macro that also needed its own button as an extra key: it never ran
        var m = Assert.Single(AhkScriptParser.ParseAhkContent($"~XButton1::\n{body}\nreturn", "Test"));
        Assert.Equal(ExecutionMode.HoldWhileDown, m.Mode);
        Assert.Empty(m.Trigger.ChordKeys);
        Assert.True(m.IsEnabled);
        Assert.Equal("Mouse Click: Left (Hold 50ms), Wait: 50 ms", Steps(m));
    }

    [Fact]
    public void A_left_click_hotkey_comes_in_switched_off()
    {
        // Live at once it would take over every click on the PC, drag and drop included
        var m = Assert.Single(AhkScriptParser.ParseAhkContent("~LButton::\nwhile GetKeyState(\"LButton\", \"P\")\n{\nClick\nSleep 50\n}\nreturn", "Test"));
        Assert.False(m.IsEnabled);
        Assert.Contains("switched off", m.Description);
    }

    [Fact]
    public void Extra_keys_go_to_the_hotkeys_they_belong_to()
    {
        var macros = AhkScriptParser.ParseAhkContent("""
            #HotIf GetKeyState("XButton2", "P") && !GetKeyState("Shift", "P")
            F7::Send "{a}"
            #HotIf Ready()
            F8::Send "{b}"
            #HotIf
            F9::Send "{c}"
            Ready() {
                return GetKeyState("ö", "P")
            }
            """, "Test");
        Assert.Equal(new[] { "F7: XButton2", "F8: ö", "F9: " }, macros.Select(m => $"{m.Trigger.PrimaryKey}: {string.Join("+", m.Trigger.ChordKeys)}"));
    }

    [Theory]
    [InlineData("LControl", 0x11)]
    [InlineData("RControl", 0x11)]
    [InlineData("NumpadEnter", 0x0D)]
    [InlineData("NumpadAdd", 0x6B)]
    [InlineData("NumpadDot", 0x6E)]
    [InlineData("BS", 0x08)]
    [InlineData("AppsKey", 0x5D)]
    [InlineData("Browser_Back", 0xA6)]
    [InlineData("vk41", 0x41)]
    [InlineData("vk41sc01E", 0x41)]
    public void AutoHotkeys_key_names_are_known(string name, int vk)
        => Assert.Equal(vk, Core.Native.KeyHelper.NormalizeToVk(name));

    [Fact]
    public void Numbers_that_are_too_big_do_not_end_the_import()
        => Assert.Single(AhkScriptParser.ParseAhkContent("F7::\nDllCall(\"mouse_event\", 1, 99999999999, 5)\nSleep 99999999999\nreturn", "Test"));

    [Fact]
    public void Skate_mode_scripts_keep_braced_keys_inside_their_modes()
    {
        var macros = AhkScriptParser.ParseAhkContent("""
            #HotIf WinActive("ahk_exe destiny2.exe") && GetKeyState("ä", "P") && GetKeyState("ö", "P")
            l::
            {
                if (currentMacro == 1) {
                    Send "{j down}"
                    Sleep 20
                    Send "{j up}"
                }
                else if (currentMacro == 2) {
                    Click "Right Down"
                    Sleep 40
                    Click "Right Up"
                }
            }
            #HotIf
            PgUp::currentMacro := 2
            PgDn::currentMacro := 1
            """, "Rocket");

        var ground = Assert.Single(macros, x => x.ArmingKey == "PgDn");
        var well = Assert.Single(macros, x => x.ArmingKey == "PgUp");
        Assert.Equal("l", ground.Trigger.PrimaryKey);
        Assert.Equal(new[] { "ä", "ö" }, ground.Trigger.ChordKeys);
        Assert.Equal("destiny2.exe", ground.ProcessFilter);
        Assert.Equal("Key Down: J, Wait: 20 ms, Key Up: J", Steps(ground));
        Assert.Equal("Mouse Down: Right, Wait: 40 ms, Mouse Up: Right", Steps(well));
    }
}
