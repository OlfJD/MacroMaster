using System.Collections.Concurrent;

namespace MacroMaster.Core.Native;

/// <summary>
/// One key, or several that are held down together ("Ö + Ä + Ü + L", "Ctrl + M"). Used for the
/// quick-open key. Saved and typed as text; <see cref="Parse"/> reads it.
/// </summary>
public sealed class KeyCombo
{
    private static readonly int[] AllModifiers = { 0x11, 0x10, 0x12, 0x5B }; // Ctrl, Shift, Alt, Win: the order they are shown in

    /// <summary>Keys typed without anything in between ("öäül") may be this many: longer is a word or a typo.</summary>
    private const int MaxKeysInARow = 4;

    // Asked on every key press inside the low-level hook, so each text is read only once
    private static readonly ConcurrentDictionary<string, KeyCombo?> _cache = new();

    private readonly int[] _keys;
    private readonly bool _exactModifiers;

    private KeyCombo(IEnumerable<int> keys)
    {
        _keys = keys.OrderBy(Rank).ToArray();
        _exactModifiers = _keys.Length > 1 && _keys.Any(k => KeyHelper.ModifierGroup(k) != 0);
        Text = string.Join(" + ", _keys.Select(k => KeyHelper.VkToString((uint)k)));

        static int Rank(int vk) => Array.IndexOf(AllModifiers, KeyHelper.ModifierGroup(vk)) is >= 0 and var i ? i : AllModifiers.Length;
    }

    /// <summary>Virtual keys, modifiers first.</summary>
    public IReadOnlyList<int> Keys => _keys;

    /// <summary>The way it is shown and saved. <see cref="Parse"/> understands it again.</summary>
    public string Text { get; }

    /// <summary>Reads a key or a combination. Null if it is empty or not understood.</summary>
    public static KeyCombo? Parse(string? text)
    {
        text = text?.Trim() ?? string.Empty;
        return text.Length == 0 ? null : _cache.GetOrAdd(text, Read);
    }

    /// <summary>The combination behind keys that were just pressed together (Capture). Null if there are none.</summary>
    public static KeyCombo? FromPressed(IReadOnlyCollection<int> keys)
    {
        // In a combination either Ctrl will do. Alone it stays the side that was pressed, as it always was.
        var distinct = keys.Count > 1
            ? keys.Select(k => KeyHelper.ModifierGroup(k) is not 0 and var generic ? generic : k).Distinct().ToList()
            : keys.ToList();
        return distinct.Count == 0 ? null : new KeyCombo(distinct);
    }

    private static KeyCombo? Read(string text)
    {
        // The whole text first: "F9", "Page Down", and "Num+" or "+", which are keys themselves
        int single = KeyHelper.NormalizeToVk(text);
        if (single != 0) return new KeyCombo(new[] { single });

        var keys = Split(text).Select(KeyHelper.NormalizeToVk).ToList();
        return keys.Count < 2 || keys.Contains(0) || keys.Distinct().Count() < keys.Count ? null : new KeyCombo(keys);
    }

    private static IEnumerable<string> Split(string text)
    {
        // " + " before "+", so that "Ctrl + Num+" keeps the plus that belongs to the key
        if (text.Contains(" + ")) return text.Split(" + ");
        if (text.Contains('+')) return text.Split('+');
        if (text.Contains(',')) return text.Split(',');
        if (text.Contains(' ')) return text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return text.Length <= MaxKeysInARow && text.All(char.IsLetterOrDigit) ? text.Select(c => c.ToString()) : Array.Empty<string>();
    }

    /// <summary>
    /// <paramref name="vk"/> goes down: is the combination complete with it? The order doesn't matter,
    /// nobody presses four keys in the same one every time. With Ctrl, Shift, Alt or Win in it, the
    /// others have to be up (Ctrl+Shift+S is another shortcut than Ctrl+S); without any they don't
    /// count, so it still works while sprinting with Shift.
    /// </summary>
    public bool IsCompletedBy(int vk, Func<int, bool> isDown)
    {
        if (!Array.Exists(_keys, k => KeyHelper.KeyMatches(vk, k))) return false;
        foreach (int k in _keys)
        {
            if (!KeyHelper.KeyMatches(vk, k) && !isDown(k)) return false;
        }
        if (!_exactModifiers) return true;

        foreach (int modifier in AllModifiers)
        {
            if (isDown(modifier) && !Array.Exists(_keys, k => KeyHelper.ModifierGroup(k) == modifier)) return false;
        }
        return true;
    }
}
