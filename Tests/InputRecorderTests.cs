using MacroMaster.Core.Engine;
using MacroMaster.Core.Models;
using Xunit;

namespace MacroMaster.Tests;

/// <summary>"Record": inputs become steps in the order they happened, also when they overlap.</summary>
public class InputRecorderTests
{
    private const int W = 'W', Space = 0x20;
    private readonly List<MacroAction> _steps = new();
    private readonly InputRecorder _recorder;

    public InputRecorderTests() => _recorder = new InputRecorder(_steps);

    private string Steps => string.Join(", ", _steps.Select(s => s.DisplayText));

    [Fact]
    public void One_after_the_other_each_is_a_single_step()
    {
        _recorder.KeyDown(W, "W", 3000); // the time before the first input isn't recorded
        _recorder.KeyUp(W, "W", 3080);
        _recorder.MouseDown(MouseButtonType.Left, 3200);
        _recorder.MouseUp(MouseButtonType.Left, 3230);

        Assert.Equal("Key Tap: W (Hold 80ms), Wait: 120 ms, Mouse Click: Left (Hold 30ms)", Steps);
    }

    [Fact]
    public void Holding_one_key_while_tapping_another_keeps_the_order()
    {
        // Came out as "Space, then W"
        _recorder.KeyDown(W, "W", 0);
        for (int t = 250; t < 500; t += 30) _recorder.KeyDown(W, "W", t); // auto-repeat
        _recorder.KeyDown(Space, "Space", 500);
        _recorder.KeyUp(Space, "Space", 560);
        _recorder.KeyUp(W, "W", 1000);

        Assert.Equal("Key Down: W, Wait: 500 ms, Key Tap: SPACE (Hold 60ms), Wait: 440 ms, Key Up: W", Steps);
    }

    [Fact]
    public void Keys_still_held_at_the_end_are_let_go_of()
    {
        _recorder.KeyDown(W, "W", 0);
        _recorder.MouseDown(MouseButtonType.Right, 100);
        _recorder.Finish(400);

        Assert.Equal("Key Down: W, Wait: 100 ms, Mouse Click: Right (Hold 300ms), Key Up: W", Steps);
    }

    [Fact]
    public void A_release_without_its_press_is_not_recorded()
    {
        _recorder.KeyUp(0x0D, "Enter", 5); // Enter pressed the Record button
        Assert.Empty(_steps);

        _recorder.KeyDown(W, "W", 100);
        _steps.Clear(); // the user deleted the step while recording
        _recorder.KeyUp(W, "W", 200);
        Assert.Empty(_steps);
    }
}
