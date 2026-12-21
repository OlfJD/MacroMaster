using MacroMaster.Core.Models;

namespace MacroMaster.Core.Engine;

/// <summary>
/// Turns recorded key and mouse button events into macro steps, in the order they happened.
///
/// A press that is let go of before anything else happens becomes one step ("Press W, hold 80 ms").
/// If something else happens in between, the press and the release stay two steps ("Hold down W …
/// Let go of W") around it. Every input used to be written down as one step when it was let go of, so
/// holding W while tapping Space came out as Space first and then W, one after the other.
///
/// Times are milliseconds since the recording started. Not thread-safe: call it on the UI thread.
/// </summary>
internal sealed class InputRecorder(IList<MacroAction> steps)
{
    /// <summary>Gaps shorter than this aren't worth a "Wait" step.</summary>
    private const int MinGapMs = 10;

    private sealed record Held(MacroAction Down, long At);
    private readonly Dictionary<(bool IsMouse, int Code), Held> _held = new();
    private long _lastEvent;

    public void KeyDown(int vk, string key, long at) => Down((false, vk), new MacroAction { Type = ActionType.KeyDown, Key = key }, at);
    public void KeyUp(int vk, string key, long at) => Up((false, vk), new MacroAction { Type = ActionType.KeyUp, Key = key }, at);
    public void MouseDown(MouseButtonType button, long at) => Down((true, (int)button), new MacroAction { Type = ActionType.MouseDown, MouseButton = button }, at);
    public void MouseUp(MouseButtonType button, long at) => Up((true, (int)button), new MacroAction { Type = ActionType.MouseUp, MouseButton = button }, at);

    private void Down((bool, int) input, MacroAction down, long at)
    {
        if (_held.ContainsKey(input)) return; // auto-repeat of a held key
        // The gap before the very first input is just "time to switch to the game", not part of the macro
        if (steps.Count > 0) AddGap(at);
        steps.Add(down);
        _held[input] = new Held(down, at);
        _lastEvent = at;
    }

    private void Up((bool, int) input, MacroAction up, long at)
    {
        // Pressed before the recording started or on MacroMaster's own window, or its step was deleted meanwhile
        if (!_held.Remove(input, out var held) || !steps.Contains(held.Down)) return;

        if (steps[^1] == held.Down)
        {
            // Nothing in between: one "press" / "click" step
            held.Down.DelayMs = (int)Math.Clamp(at - held.At, 10, 5000);
            held.Down.Type = up.Type == ActionType.KeyUp ? ActionType.KeyTap : ActionType.MouseClick;
        }
        else
        {
            AddGap(at);
            steps.Add(up);
        }
        _lastEvent = at;
    }

    private void AddGap(long at)
    {
        if (at - _lastEvent >= MinGapMs) steps.Add(new MacroAction { Type = ActionType.Delay, DelayMs = (int)Math.Min(int.MaxValue, at - _lastEvent) });
    }

    /// <summary>The recording ends: lets go of whatever is still held, the last pressed first.</summary>
    public void Finish(long at)
    {
        foreach (var (input, held) in _held.OrderByDescending(h => h.Value.At).ToList())
        {
            Up(input, held.Down.Type == ActionType.KeyDown
                ? new MacroAction { Type = ActionType.KeyUp, Key = held.Down.Key }
                : new MacroAction { Type = ActionType.MouseUp, MouseButton = held.Down.MouseButton }, at);
        }
    }
}
