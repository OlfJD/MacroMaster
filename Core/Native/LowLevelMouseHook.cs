using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MacroMaster.Core.Models;

namespace MacroMaster.Core.Native;

public class LowLevelMouseHook : IDisposable
{
    public delegate bool MouseEventHandler(MouseButtonType button, bool isDown);
    public event MouseEventHandler? OnMouseEvent;

    private const uint LLMHF_INJECTED = 0x01;

    private IntPtr _hookId = IntPtr.Zero;
    private Win32Api.HookProc? _hookProc;
    // Buttons whose press a handler swallowed; the matching release is swallowed too.
    // Only touched on the hook thread, so no locking needed.
    private readonly HashSet<MouseButtonType> _suppressedButtons = new();
    // Physically held buttons, for hotkeys that need one held as an extra key ("Mouse 4 + F6")
    private readonly ConcurrentDictionary<MouseButtonType, byte> _pressedButtons = new();
    private bool _failureLogged;

    public bool IsInstalled => _hookId != IntPtr.Zero;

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

        _hookId = Win32Api.SetWindowsHookEx(
            Win32Api.WH_MOUSE_LL,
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
        _suppressedButtons.Clear();
        _pressedButtons.Clear();
    }

    /// <summary>Is this mouse button physically held?</summary>
    public bool IsButtonDown(MouseButtonType button) => _pressedButtons.ContainsKey(button);

    /// <summary>Starts over with no button held (see <see cref="LowLevelKeyboardHook.ForgetHeldKeys"/>).</summary>
    public void ForgetHeldButtons() => _pressedButtons.Clear();

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && OnMouseEvent != null)
        {
            int msg = wParam.ToInt32();

            MouseButtonType? button = null;
            bool isDown = false;

            switch (msg)
            {
                case Win32Api.WM_LBUTTONDOWN:
                    button = MouseButtonType.Left;
                    isDown = true;
                    break;
                case Win32Api.WM_LBUTTONUP:
                    button = MouseButtonType.Left;
                    isDown = false;
                    break;
                case Win32Api.WM_RBUTTONDOWN:
                    button = MouseButtonType.Right;
                    isDown = true;
                    break;
                case Win32Api.WM_RBUTTONUP:
                    button = MouseButtonType.Right;
                    isDown = false;
                    break;
                case Win32Api.WM_MBUTTONDOWN:
                    button = MouseButtonType.Middle;
                    isDown = true;
                    break;
                case Win32Api.WM_MBUTTONUP:
                    button = MouseButtonType.Middle;
                    isDown = false;
                    break;
                case Win32Api.WM_XBUTTONDOWN:
                case Win32Api.WM_XBUTTONUP:
                    var data = Marshal.PtrToStructure<Win32Api.MSLLHOOKSTRUCT>(lParam);
                    button = (data.mouseData >> 16) == Win32Api.XBUTTON1 ? MouseButtonType.XButton1 : MouseButtonType.XButton2;
                    isDown = msg == Win32Api.WM_XBUTTONDOWN;
                    break;
            }

            // Mouse moves (by far the most frequent event) fall straight through without marshaling
            if (button.HasValue)
            {
                var mouse = Marshal.PtrToStructure<Win32Api.MSLLHOOKSTRUCT>(lParam);

                // Ignore our own synthesized clicks (auto clicker, macro actions) so they can't
                // re-trigger mouse-bound macros recursively
                if ((mouse.flags & LLMHF_INJECTED) == 0)
                {
                    if (HandleEvent(button.Value, isDown)) return (IntPtr)1;
                }
            }
        }

        return Win32Api.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    /// <summary>One physical button event. True = swallow it.</summary>
    internal bool HandleEvent(MouseButtonType button, bool isDown)
    {
        if (!isDown) _pressedButtons.TryRemove(button, out _);

        bool handled = false;
        try { handled = OnMouseEvent?.Invoke(button, isDown) ?? false; }
        catch (Exception ex)
        {
            // Must not get out of the hook, see LowLevelKeyboardHook.Call
            if (!_failureLogged) AppLog.Error($"handling mouse button {button} failed", ex);
            _failureLogged = true;
        }

        if (!isDown) return _suppressedButtons.Remove(button) || handled;

        // Held from here on, i.e. after its own press was handled: a button isn't its own extra key.
        // (Older AutoHotkey imports say "Left Click + Left Click", which would take over every click.)
        _pressedButtons[button] = 0;
        if (handled) _suppressedButtons.Add(button);
        else _suppressedButtons.Remove(button); // left over when its release was never seen
        return handled;
    }

    public void Dispose()
    {
        Uninstall();
        GC.SuppressFinalize(this);
    }
}
