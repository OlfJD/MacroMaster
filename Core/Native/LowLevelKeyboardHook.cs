using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MacroMaster.Core.Native;

public class LowLevelKeyboardHook : IDisposable
{
    public delegate bool KeyEventHandler(int vkCode, bool isExtended);
    public event KeyEventHandler? OnKeyDown;
    public event KeyEventHandler? OnKeyUp;

    private IntPtr _hookId = IntPtr.Zero;
    private Win32Api.HookProc? _hookProc;
    // Physically held keys (injected events are ignored so our own SendInput can't corrupt chord state)
    private readonly HashSet<int> _pressedVkCodes = new();
    // Keys whose initial key-down a handler swallowed: their auto-repeats and key-up are swallowed too
    private readonly HashSet<int> _suppressedVkCodes = new();
    // Held keys a program sent an "up" for (e.g. a macro tapping W while the user holds W): Windows
    // counts them as up although the finger is still on them, see ForgetMissedReleases
    private readonly HashSet<int> _releasedByProgram = new();
    private readonly object _lock = new();
    private bool _failureLogged;

    /// <summary>Does Windows itself count this key as down right now? Tests swap in their own answer.</summary>
    internal Func<int, bool> IsDownForWindows = vk => (Win32Api.GetAsyncKeyState(vk) & 0x8000) != 0;

    public bool IsInstalled => _hookId != IntPtr.Zero;

    public IReadOnlySet<int> PressedKeys
    {
        get
        {
            lock (_lock)
            {
                return new HashSet<int>(_pressedVkCodes);
            }
        }
    }

    public void Install()
    {
        if (_hookId != IntPtr.Zero) return;

        _hookProc = HookCallback;
        IntPtr hMod = IntPtr.Zero;
        try
        {
            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            if (curModule?.ModuleName != null)
            {
                hMod = Win32Api.GetModuleHandle(curModule.ModuleName);
            }
        }
        catch { }

        if (hMod == IntPtr.Zero)
        {
            try
            {
                hMod = Win32Api.GetModuleHandle(null);
            }
            catch { }
        }

        _hookId = Win32Api.SetWindowsHookEx(
            Win32Api.WH_KEYBOARD_LL,
            _hookProc,
            hMod,
            0);
    }

    public void Uninstall()
    {
        if (_hookId != IntPtr.Zero)
        {
            Win32Api.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
            _hookProc = null;
        }

        ForgetHeldKeys();
    }

    /// <summary>Starts over with no key held, e.g. after the lock screen, which hides every release from the hook.</summary>
    public void ForgetHeldKeys()
    {
        lock (_lock)
        {
            _pressedVkCodes.Clear();
            _suppressedVkCodes.Clear();
            _releasedByProgram.Clear();
        }
    }

    /// <summary>
    /// Takes keys off the "held" list whose release the hook never saw. Windows doesn't call it on the
    /// lock screen, for a permission prompt or in an administrator window, so after Win+L the Win key
    /// counted as held, and every hotkey without Win did nothing until Win was tapped again.
    ///
    /// Only call it on the hook thread, before a new event is handled: only then does Windows' own key
    /// state include every earlier event. Left alone are keys Windows can't tell us about: those we
    /// swallowed (it never saw them go down) and those a program let go of while the user holds them.
    /// </summary>
    public void ForgetMissedReleases()
    {
        lock (_lock)
        {
            if (_pressedVkCodes.Count == 0) return;
            _pressedVkCodes.RemoveWhere(vk => !_suppressedVkCodes.Contains(vk) && !_releasedByProgram.Contains(vk) && !IsDownForWindows(vk));
        }
    }

    /// <summary>
    /// Low-level hooks report modifiers as left/right specific codes (VK_LSHIFT 0xA0 ... VK_RMENU 0xA5),
    /// so the generic VK_SHIFT/VK_CONTROL/VK_MENU (and VK_LWIN for "Win") match either side.
    /// </summary>
    public bool IsKeyDown(int vkCode)
    {
        lock (_lock)
        {
            return vkCode switch
            {
                0x10 => _pressedVkCodes.Contains(0x10) || _pressedVkCodes.Contains(0xA0) || _pressedVkCodes.Contains(0xA1),
                0x11 => _pressedVkCodes.Contains(0x11) || _pressedVkCodes.Contains(0xA2) || _pressedVkCodes.Contains(0xA3),
                0x12 => _pressedVkCodes.Contains(0x12) || _pressedVkCodes.Contains(0xA4) || _pressedVkCodes.Contains(0xA5),
                0x5B => _pressedVkCodes.Contains(0x5B) || _pressedVkCodes.Contains(0x5C),
                _ => _pressedVkCodes.Contains(vkCode)
            };
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var kbd = Marshal.PtrToStructure<Win32Api.KBDLLHOOKSTRUCT>(lParam);
            int vkCode = (int)kbd.vkCode;
            bool isExtended = (kbd.flags & Win32Api.KEYEVENTF_EXTENDEDKEY) != 0;
            bool isInjected = IsProgramInput(vkCode, kbd.flags, kbd.dwExtraInfo);
            int msg = wParam.ToInt32();

            bool isDown = msg is Win32Api.WM_KEYDOWN or Win32Api.WM_SYSKEYDOWN;
            if ((isDown || msg is Win32Api.WM_KEYUP or Win32Api.WM_SYSKEYUP) && HandleEvent(vkCode, isDown, isInjected, isExtended))
            {
                return (IntPtr)1; // swallowed: no program sees it
            }
        }

        return Win32Api.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    /// <summary>
    /// Sent by a program rather than pressed by the user? The drivers of macro pads send their keys like
    /// any program does (the Huion Keydial through SendInput), so F13 to F24 count as pressed unless
    /// MacroMaster sent them: only such devices use these keys. Everything else a program sends is ignored,
    /// so that a macro can't trigger hotkeys or mix up which keys are held.
    /// </summary>
    internal static bool IsProgramInput(int vkCode, uint flags, UIntPtr extraInfo)
    {
        const uint LLKHF_INJECTED = 0x10;
        return (flags & LLKHF_INJECTED) != 0 && (!KeyHelper.IsSpareKey(vkCode) || extraInfo == InputSimulator.OwnKeyMark);
    }

    /// <summary>One key event. True = swallow it.</summary>
    internal bool HandleEvent(int vkCode, bool isDown, bool isInjected, bool isExtended = false)
    {
        if (isInjected)
        {
            lock (_lock)
            {
                if (isDown) _releasedByProgram.Remove(vkCode);
                else if (_pressedVkCodes.Contains(vkCode)) _releasedByProgram.Add(vkCode);
            }
            return false;
        }

        ForgetMissedReleases();

        if (isDown)
        {
            lock (_lock)
            {
                // Auto-repeat while the key is held: don't re-fire handlers (a held toggle hotkey
                // would flip on/off every repeat), but keep swallowing it if the first press was.
                bool isRepeat = !_pressedVkCodes.Add(vkCode);
                if (isRepeat)
                {
                    _releasedByProgram.Remove(vkCode); // this repeat makes Windows count it as down again
                    return _suppressedVkCodes.Contains(vkCode);
                }
            }

            if (!Call(OnKeyDown, vkCode, isExtended)) return false;
            lock (_lock) _suppressedVkCodes.Add(vkCode);
            return true;
        }

        bool wasSuppressed;
        lock (_lock)
        {
            _pressedVkCodes.Remove(vkCode);
            _releasedByProgram.Remove(vkCode);
            wasSuppressed = _suppressedVkCodes.Remove(vkCode);
        }
        // The app never saw the key-down of a swallowed key, so don't hand it an orphaned key-up either
        return Call(OnKeyUp, vkCode, isExtended) || wasSuppressed;
    }

    /// <summary>
    /// Runs a handler. An error in one must not get out of the hook: that ended the whole app, on the
    /// first key pressed. The key then simply reaches the app in front. Logged once, not per key press.
    /// </summary>
    private bool Call(KeyEventHandler? handler, int vkCode, bool isExtended)
    {
        try { return handler?.Invoke(vkCode, isExtended) ?? false; }
        catch (Exception ex)
        {
            if (!_failureLogged) AppLog.Error($"handling key 0x{vkCode:X2} failed", ex);
            _failureLogged = true;
            return false;
        }
    }

    public void Dispose()
    {
        Uninstall();
        GC.SuppressFinalize(this);
    }
}
