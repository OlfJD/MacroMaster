using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MacroMaster.Core.Models;
using MacroMaster.UI.Editor;
using Xunit;

namespace MacroMaster.Tests;

/// <summary>What the editor says: how long a macro takes, "3 notches down" instead of -360, names for screen readers.</summary>
public class EditorTextTests
{
    private static MacroAction Wait(int ms) => new() { Type = ActionType.Delay, DelayMs = ms };
    private static MacroAction Repeat(int times) => new() { Type = ActionType.RepeatStart, RepeatCount = times };
    private static readonly MacroAction End = new() { Type = ActionType.RepeatEnd };

    private static double Ms(params MacroAction[] steps) => StepSummary.Estimate(steps).Ms;

    [Fact]
    public void Repeat_blocks_count_as_often_as_they_run()
    {
        Assert.Equal(100 + 3 * 50 + 10, Ms(Wait(100), Repeat(3), Wait(50), End, Wait(10)));
        Assert.Equal(2 * (5 + 4 * 10), Ms(Repeat(2), Wait(5), Repeat(4), Wait(10), End, End));
        // Like the engine: a start without its end repeats nothing, an end without a start is ignored
        Assert.Equal(60, Ms(Wait(10), Repeat(9), Wait(50)));
        Assert.Equal(60, Ms(Wait(10), End, Wait(50)));
    }

    [Fact]
    public void Holds_and_typed_letters_count_too()
    {
        Assert.Equal(25 + 20 + 5 * 6, Ms(
            new MacroAction { Type = ActionType.KeyTap, Key = "w", DelayMs = 25 },
            new MacroAction { Type = ActionType.MouseClick, DelayMs = 20 },
            new MacroAction { Type = ActionType.Text, TextContent = "gg wp" },
            new MacroAction { Type = ActionType.KeyDown, Key = "w", DelayMs = 999 })); // hold down: no wait of its own
    }

    [Fact]
    public void Huge_repeats_dont_overflow() =>
        Assert.True(Ms(Repeat(100000), Repeat(100000), Repeat(100000), Wait(int.MaxValue), End, End, End) > 1e20);

    [Theory]
    [InlineData(700, "1 step · takes about 700 ms")]
    [InlineData(1250, "1 step · takes about 1.25 s")]
    [InlineData(125_000, "1 step · takes about 2 min 5 s")]
    [InlineData(120_000, "1 step · takes about 2 min")]
    [InlineData(5_400_000, "1 step · takes about 1.5 h")]
    [InlineData(0, "1 step · takes no time")]
    public void The_line_under_Steps(int ms, string expected) => Assert.Equal(expected, StepSummary.Describe(new[] { Wait(ms) }));

    [Fact]
    public void Waiting_for_a_pixel_is_said_not_guessed()
    {
        var pixel = new MacroAction { Type = ActionType.WaitForPixel, DelayMs = 5000 };
        Assert.Equal("2 steps · takes about 50 ms, plus waiting for a pixel", StepSummary.Describe(new[] { Wait(50), pixel }));
        Assert.Equal("1 step · takes until the pixel shows up", StepSummary.Describe(new[] { pixel }));
    }

    [Fact]
    public void Scrolling_is_edited_as_direction_and_notches()
    {
        var a = new MacroAction { Type = ActionType.MouseScroll, MouseDelta = -360 };
        Assert.True(a.ScrollsDown);
        Assert.Equal("3", a.ScrollNotches);

        a.ScrollsDown = false;
        Assert.Equal(360, a.MouseDelta);
        a.ScrollNotches = "2";
        Assert.Equal(240, a.MouseDelta);

        // Fine-grained wheels; the dot must survive while "1.5" is being typed
        a.ScrollNotches = "1.";
        Assert.Equal("1.", a.ScrollNotches);
        a.ScrollNotches = "1,5";
        Assert.Equal(180, a.MouseDelta);
        a.MouseDelta = 30;
        Assert.Equal("0.25", a.ScrollNotches);

        foreach (var bad in new[] { "", "-1", "abc", "99999999" }) Assert.Throws<ArgumentException>(() => a.ScrollNotches = bad);
        Assert.Equal(30, a.MouseDelta); // a red field changes nothing
    }

    [Fact]
    public void Moving_is_edited_as_distance_and_direction()
    {
        var a = new MacroAction { Type = ActionType.MouseMoveRelative, MoveX = 40, MoveY = -15 };
        Assert.Equal((40, false, 15, true), (a.DistanceX, a.MovesLeft, a.DistanceY, a.MovesUp));

        a.MovesLeft = true;
        a.MovesUp = false;
        Assert.Equal((-40, 15), (a.MoveX, a.MoveY));

        // The direction holds while the amount passes through 0
        a.DistanceX = 0;
        Assert.True(a.MovesLeft);
        a.DistanceX = 25;
        Assert.Equal(-25, a.MoveX);
        Assert.ThrowsAny<ArgumentException>(() => a.DistanceY = -1);

        a.MoveX = int.MinValue; // from a file
        Assert.Equal(int.MaxValue, a.DistanceX);
    }

    [Fact]
    public void The_wording_helpers_are_not_saved()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(new MacroAction { MouseDelta = -120, MoveX = -5 });
        foreach (var name in new[] { "ScrollsDown", "ScrollNotches", "MovesLeft", "MovesUp", "DistanceX", "DistanceY" }) Assert.DoesNotContain(name, json);
        var back = System.Text.Json.JsonSerializer.Deserialize<MacroAction>(json)!;
        Assert.Equal((-120, -5, true, true), (back.MouseDelta, back.MoveX, back.ScrollsDown, back.MovesLeft));
    }

    private static readonly string Root = FindRoot();

    private static string FindRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here))!;

    public static IEnumerable<object[]> Pages() =>
        Directory.GetFiles(Path.Combine(Root, "UI"), "*.xaml", SearchOption.AllDirectories)
                 .Append(Path.Combine(Root, "MainWindow.xaml"))
                 .Where(f => !f.Contains("Themes"))
                 .Select(f => new object[] { Path.GetRelativePath(Root, f) });

    [Theory]
    [MemberData(nameof(Pages))]
    public void Every_control_has_a_name_for_screen_readers(string page)
    {
        var wanted = new[] { "TextBox", "ComboBox", "CheckBox", "RadioButton", "Button", "ToggleButton" };
        var unnamed = XDocument.Load(Path.Combine(Root, page), LoadOptions.SetLineInfo).Descendants()
            .Where(e => wanted.Contains(e.Name.LocalName) && e.Attribute("AutomationProperties.Name") == null)
            .Where(e => e.Attribute("Content") == null) // a plain text button is read as its text
            .Select(e => $"{e.Name.LocalName} in line {((System.Xml.IXmlLineInfo)e).LineNumber}");
        Assert.Empty(unnamed);
    }

    [Fact]
    public void Small_grey_text_is_readable_on_every_surface()
    {
        string theme = File.ReadAllText(Path.Combine(Root, "UI", "Themes", "DarkTheme.xaml"));
        double Light(string key)
        {
            string hex = Regex.Match(theme, $"<Color x:Key=\"{key}\">#([0-9A-Fa-f]{{6}})</Color>").Groups[1].Value;
            Assert.Equal(6, hex.Length);
            double Part(int i)
            {
                double c = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0;
                return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Part(0) + 0.7152 * Part(2) + 0.0722 * Part(4);
        }

        foreach (var surface in new[] { "BgColor", "SidebarColor", "SurfaceColor", "RaisedColor", "HoverColor", "AccentSubtleColor" })
        {
            double ratio = (Light("TextMutedColor") + 0.05) / (Light(surface) + 0.05);
            Assert.True(ratio >= 4.5, $"{surface}: {ratio:0.00}");
        }
    }
}
