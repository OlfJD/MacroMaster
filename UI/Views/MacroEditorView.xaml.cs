using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MacroMaster.Core.Engine;
using MacroMaster.Core.Models;
using MacroMaster.Core.Native;
using MacroMaster.UI.Editor;
using MacroMaster.UI.Windows;
using Brush = System.Windows.Media.Brush;

namespace MacroMaster.UI.Views;

/// <summary>
/// Create / edit a macro in three numbered parts: 1 Hotkey, 2 How often, 3 Steps
/// (+ collapsed "More options"). Steps are edited inline in their rows.
/// Shown as a page inside the main window (see MainWindow.OpenEditor); raises
/// <see cref="Finished"/> when the user saves or goes back.
/// </summary>
public partial class MacroEditorView : System.Windows.Controls.UserControl
{
    public MacroDefinition Macro { get; private set; }

    /// <summary>True = saved (read <see cref="Macro"/>), false = cancelled.</summary>
    public event Action<bool>? Finished;

    private Window? _hostWindow;
    public ObservableCollection<MacroAction> Actions { get; } = new();

    /// <summary>Every other macro (with its profile), for hotkey-conflict warnings.</summary>
    private readonly List<(MacroDefinition Macro, MacroProfile Profile)> _others;

    /// <summary>Profile the macro lives in (mode groups are per profile).</summary>
    private readonly MacroProfile? _profile;

    /// <summary>For the keys MacroMaster uses itself (engine on / off, quick open): a macro on one never runs.</summary>
    private readonly AppSettings _settings;

    private string _armingKey = string.Empty; // the mode-group switch key

    // Switch-key capture
    private bool _capturingArmKey;
    private LowLevelKeyboardHook? _armHook;

    // Hotkey being edited (written to Macro.Trigger on save)
    private string _primaryKey = string.Empty;
    private List<string> _chordKeys = new();
    private bool _ctrl, _shift, _alt, _win;

    // Hotkey capture
    private bool _capturingHotkey;
    private LowLevelKeyboardHook? _hkKeyboard;
    private LowLevelMouseHook? _hkMouse;
    private readonly List<int> _hkHeld = new();     // keys currently down, in press order
    private readonly List<int> _hkPeak = new();     // every key that was down during this combination
    private int _hkLastNonModifier;

    // Step key capture
    private MacroAction? _stepCapture;
    private LowLevelKeyboardHook? _stepHook;

    // Recording
    private bool _isRecording;
    private Stopwatch? _recordStopwatch;
    private InputRecorder? _recorder;
    private LowLevelKeyboardHook? _recordKeyboardHook;
    private LowLevelMouseHook? _recordMouseHook;

    public MacroEditorView(MacroDefinition? existingMacro = null,
                           IEnumerable<(MacroDefinition Macro, MacroProfile Profile)>? allMacros = null,
                           MacroProfile? profile = null,
                           AppSettings? settings = null,
                           string newName = "")
    {
        _settings = settings ?? new AppSettings();
        InitializeComponent();

        Macro = existingMacro != null ? CloneMacro(existingMacro) : new MacroDefinition { Name = newName, Category = string.Empty };
        _profile = profile;
        _others = (allMacros ?? Enumerable.Empty<(MacroDefinition, MacroProfile)>())
            .Where(x => x.Macro.Id != Macro.Id).ToList();

        TxtCaption.Text = existingMacro != null ? "Edit macro" : "New macro";

        foreach (var a in Macro.Actions) Actions.Add(a);
        ActionsList.ItemsSource = Actions;
        foreach (var a in Actions) a.PropertyChanged += Action_PropertyChanged;
        Actions.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) foreach (MacroAction a in e.NewItems) a.PropertyChanged += Action_PropertyChanged;
            if (e.OldItems != null) foreach (MacroAction a in e.OldItems) a.PropertyChanged -= Action_PropertyChanged;
            UpdateDepths();
            UpdateSummary();
        };
        UpdateDepths();

        LoadMacroData();
        UpdateSummary();

        TxtName.TextChanged += (_, _) => UpdateFooter();
        RadioHold.Checked += (_, _) => UpdateFooter();
        RadioHold.Unchecked += (_, _) => UpdateFooter();
        RadioRepeat.Checked += (_, _) => UpdateFooter();
        RadioRepeat.Unchecked += (_, _) => UpdateFooter();
        TxtRepeatCount.TextChanged += (_, _) => UpdateFooter();
        // A step field that isn't a number turns red and the step keeps its last good value, which Save
        // used to store without a word. Check again whenever a step field changes.
        ActionsList.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new System.Windows.Controls.TextChangedEventHandler((_, _) =>
                Dispatcher.BeginInvoke(UpdateFooter, System.Windows.Threading.DispatcherPriority.Input)));
        foreach (var r in new[] { RadioOnce, RadioRepeat, RadioLoop, RadioHold }) r.Checked += (_, _) => UpdateIndicatorOption();
        UpdateIndicatorOption();
        _loadedState = CurrentState();

        Loaded += (_, _) =>
        {
            // Stop listening for keys when the user switches away mid-capture
            _hostWindow = Window.GetWindow(this);
            if (_hostWindow != null)
            {
                _hostWindow.Deactivated += HostWindow_Deactivated;
                _hostWindow.KeyDown += HostWindow_KeyDown;
                _hostWindow.PreviewKeyUp += HostWindow_PreviewKeyUp;
            }
            if (existingMacro == null && newName.Length == 0) TxtName.Focus();
        };
        Unloaded += (_, _) =>
        {
            if (_hostWindow != null)
            {
                _hostWindow.Deactivated -= HostWindow_Deactivated;
                _hostWindow.KeyDown -= HostWindow_KeyDown;
                _hostWindow.PreviewKeyUp -= HostWindow_PreviewKeyUp;
            }
            _hostWindow = null;
            StopEverything(); // never leave a keyboard / mouse hook behind
        };
    }

    private void HostWindow_Deactivated(object? sender, EventArgs e)
    {
        StopHotkeyCapture();
        StopStepKeyCapture();
        StopArmKeyCapture();
    }

    #region Esc and Ctrl+S

    // When Esc last cancelled a capture. Windows repeats a held key, and Windows never saw the first press
    // (the hook kept it), so the repeats look like new ones: they must not close the page as well.
    private long _escSpentAt = -EscRepeatMs;
    private const int EscRepeatMs = 1000; // the longest delay Windows can be set to before a key repeats

    /// <summary>Esc = back, Ctrl+S = save. Bubbling, so an open list or menu gets its Esc first.</summary>
    private void HostWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Listening for a key, or recording: every key belongs to the macro
        if (_isRecording || _capturingHotkey || _capturingArmKey || _stepCapture != null || _pickStep != null || _dragStep != null) return;

        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            bool spent = Environment.TickCount64 - _escSpentAt < EscRepeatMs;
            if (spent) _escSpentAt = Environment.TickCount64;
            else if (!e.IsRepeat) Leave();
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat) Save();
        }
    }

    private void HostWindow_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) _escSpentAt = -EscRepeatMs;
    }

    #endregion

    #region Load / save

    private void LoadMacroData()
    {
        TxtName.Text = Macro.Name;
        TxtDescription.Text = Macro.Description;
        TxtCategory.Text = Macro.OwnCategory;
        AppBox.App = Macro.ProcessFilter;

        _primaryKey = Macro.Trigger.PrimaryKey;
        _chordKeys = new List<string>(Macro.Trigger.ChordKeys);
        _ctrl = Macro.Trigger.RequireCtrl;
        _shift = Macro.Trigger.RequireShift;
        _alt = Macro.Trigger.RequireAlt;
        _win = Macro.Trigger.RequireWin;

        RadioOnce.IsChecked = Macro.Mode == ExecutionMode.Once;
        RadioRepeat.IsChecked = Macro.Mode == ExecutionMode.RepeatCount;
        RadioLoop.IsChecked = Macro.Mode == ExecutionMode.Toggle;
        RadioHold.IsChecked = Macro.Mode == ExecutionMode.HoldWhileDown;
        TxtRepeatCount.Text = Math.Max(2, Macro.RepeatCount).ToString();

        ChkRequiresArming.IsChecked = Macro.RequiresArming;
        ChkShowOnIndicator.IsChecked = Macro.ShowOnIndicator; // true for a new macro
        _armingKey = Macro.ArmingKey;
        TxtArmingName.Text = Macro.RequiresArming ? Macro.ModeShortName : string.Empty;
        TxtArmingGroup.Text = Macro.ArmingGroupName;
        ArmingConfigPanel.Visibility = Macro.RequiresArming ? Visibility.Visible : Visibility.Collapsed;
        ShowArmKey();
        UpdateGroupInfo();

        // Open "More options" straight away if this macro actually uses any of them
        MoreToggle.IsChecked = Macro.RequiresArming || !string.IsNullOrWhiteSpace(Macro.Description) ||
                               AppBox.App.Length > 0 || !string.IsNullOrWhiteSpace(TxtCategory.Text);

        ShowHotkey();
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        StopEverything();
        UpdateFooter(); // the button is disabled while something is missing or invalid; check the latest state
        if (!BtnSave.IsEnabled) return;

        Macro.Name = !string.IsNullOrWhiteSpace(TxtName.Text) ? TxtName.Text.Trim()
                   : !string.IsNullOrEmpty(_primaryKey) ? $"{BuildTrigger().DisplayString} macro"
                   : "Untitled macro";
        Macro.Description = TxtDescription.Text.Trim();
        Macro.Category = string.IsNullOrWhiteSpace(TxtCategory.Text) ? MacroDefinition.DefaultCategory : TxtCategory.Text.Trim();
        Macro.ProcessFilter = AppBox.App.Length == 0 ? "*" : AppBox.App;

        Macro.Trigger = BuildTrigger();

        Macro.Mode = RadioLoop.IsChecked == true ? ExecutionMode.Toggle
                   : RadioHold.IsChecked == true ? ExecutionMode.HoldWhileDown
                   : RadioRepeat.IsChecked == true ? ExecutionMode.RepeatCount
                   : ExecutionMode.Once;
        if (int.TryParse(TxtRepeatCount.Text, out int rep)) Macro.RepeatCount = Math.Clamp(rep, 1, 10000);

        Macro.RequiresArming = ChkRequiresArming.IsChecked == true;
        Macro.ShowOnIndicator = ChkShowOnIndicator.IsChecked == true;
        Macro.ArmingKey = _armingKey;
        Macro.ArmingDisplayName = string.IsNullOrWhiteSpace(TxtArmingName.Text) ? Macro.Name : TxtArmingName.Text.Trim();
        Macro.ArmingGroupName = TxtArmingGroup.Text.Trim();
        // Exactly one mode per group is active: keep the group's current one, or take over if there is none
        Macro.IsCurrentlyArmed = Macro.RequiresArming && !GroupMembers().Any(m => m.IsCurrentlyArmed);

        Macro.Actions = new ObservableCollection<MacroAction>(Actions);

        Finished?.Invoke(true);
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => Leave();

    private void Leave()
    {
        StopEverything();
        if (HasUnsavedChanges && Window.GetWindow(this) is { } owner &&
            !ConfirmDialog.Show(owner, "Discard your changes?",
                                "You've changed this macro. If you go back now, those changes are lost.",
                                "Discard", "Keep editing", danger: true))
        {
            return;
        }
        Finished?.Invoke(false);
    }

    private void StopEverything()
    {
        StopRecording();
        StopHotkeyCapture();
        StopStepKeyCapture();
        StopArmKeyCapture();
        StopPick();
        EndStepDrag();
    }

    #endregion

    #region Unsaved changes

    /// <summary>Everything the user can edit, flattened to one string; compared against the value at load.</summary>
    private string _loadedState = string.Empty;

    private string CurrentState() => string.Join("\u001F",
        TxtName.Text, TxtDescription.Text, TxtCategory.Text, AppBox.App,
        _primaryKey, string.Join(",", _chordKeys), _ctrl, _shift, _alt, _win,
        RadioOnce.IsChecked, RadioRepeat.IsChecked, RadioLoop.IsChecked, RadioHold.IsChecked, TxtRepeatCount.Text,
        ChkRequiresArming.IsChecked, _armingKey, TxtArmingName.Text, TxtArmingGroup.Text, ChkShowOnIndicator.IsChecked,
        string.Join(";", Actions.Select(a =>
            $"{a.Type}|{a.Key}|{a.MouseButton}|{a.MouseDelta}|{a.MoveX}|{a.MoveY}|{a.DelayMs}|{a.RandomJitterMs}|{a.TextContent}|{a.MediaCommand}|{a.RepeatCount}")));

    /// <summary>True once anything differs from what was loaded (a blank new macro counts as unchanged).</summary>
    public bool HasUnsavedChanges => CurrentState() != _loadedState;

    #endregion

    #region 1 · Hotkey

    private MacroTrigger BuildTrigger() => new()
    {
        PrimaryKey = _primaryKey,
        ChordKeys = new List<string>(_chordKeys),
        RequireCtrl = _ctrl,
        RequireShift = _shift,
        RequireAlt = _alt,
        RequireWin = _win,
        Type = Macro.Trigger.Type
    };

    private void ShowHotkey(IEnumerable<string>? liveKeys = null)
    {
        var caps = liveKeys?.ToList() ??
                   (string.IsNullOrEmpty(_primaryKey) ? new List<string>() : BuildTrigger().DisplayString.Split(" + ").ToList());

        HotkeyCaps.ItemsSource = caps;
        bool empty = caps.Count == 0;
        HotkeyPrompt.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        HotkeyPrompt.Text = _capturingHotkey ? "Press your hotkey now…  (Esc to cancel)" : "Click here, then press your hotkey";
        HotkeyPrompt.Foreground = Res(_capturingHotkey ? "AccentTextBrush" : "TextMutedBrush");
        HotkeyBox.BorderBrush = Res(_capturingHotkey ? "AccentBrush" : "BorderStrongBrush");
        AutomationProperties.SetName(HotkeyBox, _capturingHotkey ? "Press your hotkey now" : empty ? "Hotkey: none" : $"Hotkey: {string.Join(" + ", caps)}");
        BtnClearHotkey.Visibility = !_capturingHotkey && !string.IsNullOrEmpty(_primaryKey) ? Visibility.Visible : Visibility.Collapsed;

        UpdateConflict();
        UpdateGroupInfo();
        UpdateFooter();
    }

    private void HotkeyBox_Click(object sender, RoutedEventArgs e)
    {
        if (_capturingHotkey) { StopHotkeyCapture(); return; }
        StopStepKeyCapture();
        StartHotkeyCapture();
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        _primaryKey = string.Empty;
        _chordKeys.Clear();
        _ctrl = _shift = _alt = _win = false;
        ShowHotkey();
    }

    private static bool IsModifier(int vk) => vk is 0x10 or 0x11 or 0x12 or (>= 0xA0 and <= 0xA5) or 0x5B or 0x5C;

    private static string KeyName(int vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => "Shift",
        0x11 or 0xA2 or 0xA3 => "Ctrl",
        0x12 or 0xA4 or 0xA5 => "Alt",
        0x5B or 0x5C => "Win",
        _ => KeyHelper.VkToString((uint)vk)
    };

    private void StartHotkeyCapture()
    {
        _capturingHotkey = true;
        _hkHeld.Clear();
        _hkPeak.Clear();
        _hkLastNonModifier = 0;
        ShowHotkey(Enumerable.Empty<string>());

        // Low-level hooks so every key works (F-keys, Alt combos, Ä/Ö...) and nothing reaches other apps
        _hkKeyboard = new LowLevelKeyboardHook();
        _hkKeyboard.OnKeyDown += (vk, _) =>
        {
            if (!_capturingHotkey) return false;
            if (vk == 0x1B && _hkHeld.Count == 0)
            {
                _escSpentAt = Environment.TickCount64;
                Dispatcher.BeginInvoke(StopHotkeyCapture);
                return true;
            }
            if (!_hkHeld.Contains(vk)) _hkHeld.Add(vk);
            if (!_hkPeak.Contains(vk)) _hkPeak.Add(vk);
            if (!IsModifier(vk)) _hkLastNonModifier = vk;

            var live = _hkHeld.Select(KeyName).Distinct().ToList();
            Dispatcher.BeginInvoke(() => ShowHotkey(live));
            return true;
        };
        _hkKeyboard.OnKeyUp += (vk, _) =>
        {
            if (!_capturingHotkey) return false;
            _hkHeld.Remove(vk);
            if (_hkPeak.Count > 0)
            {
                // The combination is complete as soon as the first key is let go
                var peak = _hkPeak.ToList();
                int primary = _hkLastNonModifier != 0 ? _hkLastNonModifier : vk;
                Dispatcher.BeginInvoke(() => FinishHotkeyCapture(primary, peak, null));
            }
            return true;
        };
        _hkKeyboard.Install();

        _hkMouse = new LowLevelMouseHook();
        _hkMouse.OnMouseEvent += (btn, isDown) =>
        {
            if (!_capturingHotkey || !isDown) return false;
            // A plain left click means "never mind" (binding left click would hijack every click)
            if (btn == MouseButtonType.Left)
            {
                Dispatcher.BeginInvoke(StopHotkeyCapture);
                return false;
            }
            var held = _hkHeld.ToList();
            Dispatcher.BeginInvoke(() => FinishHotkeyCapture(0, held, btn));
            return true;
        };
        _hkMouse.Install();
    }

    private void FinishHotkeyCapture(int primaryVk, List<int> keys, MouseButtonType? mouse)
    {
        if (!_capturingHotkey) return;

        _ctrl = keys.Any(k => k is 0x11 or 0xA2 or 0xA3);
        _shift = keys.Any(k => k is 0x10 or 0xA0 or 0xA1);
        _alt = keys.Any(k => k is 0x12 or 0xA4 or 0xA5);
        _win = keys.Any(k => k is 0x5B or 0x5C);

        if (mouse.HasValue)
        {
            _primaryKey = mouse.Value switch
            {
                MouseButtonType.Right => "Right Click",
                MouseButtonType.Middle => "Middle Click",
                MouseButtonType.XButton1 => "Mouse 4",
                MouseButtonType.XButton2 => "Mouse 5",
                _ => "Left Click"
            };
            _chordKeys = keys.Where(k => !IsModifier(k)).Select(KeyName).Distinct().ToList();
        }
        else
        {
            _primaryKey = KeyName(primaryVk);
            // A lone modifier as the hotkey isn't also a "required modifier"
            if (IsModifier(primaryVk))
            {
                if (_primaryKey == "Ctrl") _ctrl = false;
                if (_primaryKey == "Shift") _shift = false;
                if (_primaryKey == "Alt") _alt = false;
                if (_primaryKey == "Win") _win = false;
            }
            _chordKeys = keys.Where(k => k != primaryVk && !IsModifier(k)).Select(KeyName).Distinct().ToList();
        }

        StopHotkeyCapture();
    }

    private void StopHotkeyCapture()
    {
        if (_hkKeyboard == null && _hkMouse == null && !_capturingHotkey) return;
        _capturingHotkey = false;
        _hkKeyboard?.Dispose();
        _hkKeyboard = null;
        _hkMouse?.Dispose();
        _hkMouse = null;
        ShowHotkey();
    }

    /// <summary>
    /// A key MacroMaster uses itself, or the same hotkey as another enabled macro? (Mode-switching
    /// macros may share on purpose.)
    /// </summary>
    private void UpdateConflict()
    {
        if (string.IsNullOrEmpty(_primaryKey) || _capturingHotkey)
        {
            ConflictBox.Visibility = Visibility.Collapsed;
            return;
        }

        var trigger = BuildTrigger();
        if (HotkeyCheck.Reserved(trigger, _settings) is { } reserved)
        {
            ConflictText.Text = $"{reserved.Keys} is {reserved.Use}, which always goes first: this macro would never run. " +
                                "Pick another hotkey, or change that key in Settings.";
            ConflictBox.Visibility = Visibility.Visible;
            return;
        }

        // The macro as it is being edited, as far as the check needs it
        var edited = new MacroDefinition
        {
            Trigger = trigger,
            RequiresArming = ChkRequiresArming.IsChecked == true,
            ArmingGroupName = TxtArmingGroup.Text,
            ProcessFilter = AppBox.App
        };
        if (HotkeyCheck.ClashOf(edited, _profile, _others) is not { } clash)
        {
            ConflictBox.Visibility = Visibility.Collapsed;
            return;
        }

        ConflictText.Text = $"“{clash.Macro.Name}” in {clash.Profile.Name}{(clash.Profile.IsOn ? "" : " (off)")} already uses this hotkey. " +
                            "If both are on, only one of them will run.";
        ConflictBox.Visibility = Visibility.Visible;
    }

    private void AppBox_AppChanged(object? sender, EventArgs e) => UpdateConflict(); // two apps can share a hotkey

    #endregion

    #region 2 · Steps

    private void Action_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MacroAction.DelayMs) or nameof(MacroAction.RandomJitterMs) or nameof(MacroAction.Type) or nameof(MacroAction.Key) or nameof(MacroAction.TextContent) or nameof(MacroAction.RepeatCount))
            UpdateSummary();
        if (e.PropertyName == nameof(MacroAction.Type)) UpdateDepths();

        // Switching a mouse step to "Scroll" with no amount yet: start at one notch
        if (e.PropertyName == nameof(MacroAction.Type) && sender is MacroAction { Type: ActionType.MouseScroll, MouseDelta: 0 } a)
            a.MouseDelta = 120;
    }

    private void UpdateSummary()
    {
        int count = Actions.Count;
        StepsEmptyState.Visibility = count == 0 && !_isRecording ? Visibility.Visible : Visibility.Collapsed;

        TxtTimelineSummary.Text = count == 0 ? "What it does, top to bottom." : StepSummary.Describe(Actions);
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        string hint;
        bool warn = false;
        if (Actions.Count == 0)
        {
            hint = "Add at least one step to save.";
        }
        else if (Actions.Any(a => a.Type is ActionType.KeyTap or ActionType.KeyDown or ActionType.KeyUp && string.IsNullOrWhiteSpace(a.Key)))
        {
            hint = "A key step has no key yet — click its “Set key” button.";
            warn = true;
        }
        else if (HasInvalidStepField())
        {
            hint = "A step has a field marked red — type a number there, without a minus sign.";
            warn = true;
        }
        else if (Actions.Any(a => a.DelayMs < 0 || a.RandomJitterMs < 0))
        {
            hint = "A wait or hold time is below 0 ms.";
            warn = true;
        }
        else if (RadioRepeat.IsChecked == true && !(int.TryParse(TxtRepeatCount.Text.Trim(), out int times) && times >= 1))
        {
            hint = "“Repeat … times” needs a whole number of 1 or more.";
            warn = true;
        }
        else if (Actions.Any(a => a.Type == ActionType.Text && string.IsNullOrEmpty(a.TextContent)))
        {
            hint = "A “Type” step has no text yet.";
            warn = true;
        }
        else if (Actions.Any(a => a.Type == ActionType.WaitForPixel && !MacroAction.TryParseColor(a.TextContent, out _, out _, out _)))
        {
            hint = "A “Wait for pixel” step has no colour yet — use its “Pick” button or type one like #FFCC00.";
            warn = true;
        }
        else if (!RepeatsAreBalanced())
        {
            hint = "A repeat block is missing its start or its “End of repeat” row.";
            warn = true;
        }
        else if (RadioHold.IsChecked == true && string.IsNullOrEmpty(_primaryKey))
        {
            hint = "“While held” needs a hotkey to hold — set one under 1.";
            warn = true;
        }
        else if (ChkRequiresArming.IsChecked == true && string.IsNullOrEmpty(_armingKey))
        {
            hint = "This macro is in a mode group but has no switch key yet — set one under More options.";
            warn = true;
        }
        else if (string.IsNullOrEmpty(_primaryKey))
        {
            hint = "No hotkey yet — the macro can't be started until it has one.";
        }
        else
        {
            hint = string.Empty;
        }

        TxtFooterHint.Text = hint;
        TxtFooterHint.Foreground = Res(warn ? "WarningBrush" : "TextMutedBrush");
        FooterIcon.Foreground = TxtFooterHint.Foreground;
        FooterIcon.Visibility = string.IsNullOrEmpty(hint) ? Visibility.Collapsed : Visibility.Visible;
        BtnSave.IsEnabled = Actions.Count > 0 && !warn;
    }

    /// <summary>A step's number field shows red: what's typed there isn't a number (the step still has its last good value).</summary>
    private bool HasInvalidStepField()
    {
        return Descendants(ActionsList).OfType<System.Windows.Controls.TextBox>().Any(System.Windows.Controls.Validation.GetHasError);

        static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }
    }

    private void AddStep(MacroAction action)
    {
        Actions.Add(action);
        ActionsList.UpdateLayout();
        if (ActionsList.ItemContainerGenerator.ContainerFromItem(action) is FrameworkElement row)
            row.BringIntoView();
    }

    private void AddKeyTap_Click(object sender, RoutedEventArgs e)
    {
        var action = new MacroAction { Type = ActionType.KeyTap, Key = string.Empty, DelayMs = 25 };
        AddStep(action);
        StartStepKeyCapture(action); // ask for the key right away instead of inventing one
    }

    private void AddMouseClick_Click(object sender, RoutedEventArgs e)
        => AddStep(new MacroAction { Type = ActionType.MouseClick, MouseButton = MouseButtonType.Left, DelayMs = 20 });

    private void AddDelay_Click(object sender, RoutedEventArgs e)
        => AddStep(new MacroAction { Type = ActionType.Delay, DelayMs = 50 });

    private void AddMouseMove_Click(object sender, RoutedEventArgs e)
        => AddStep(new MacroAction { Type = ActionType.MouseMoveRelative, MoveX = 0, MoveY = 10 });

    private void AddText_Click(object sender, RoutedEventArgs e)
        => AddStep(new MacroAction { Type = ActionType.Text, TextContent = string.Empty });

    private void AddMedia_Click(object sender, RoutedEventArgs e)
        => AddStep(new MacroAction { Type = ActionType.Media, MediaCommand = "PlayPause" });

    private void AddMoveTo_Click(object sender, RoutedEventArgs e)
        => AddStep(new MacroAction { Type = ActionType.MouseMoveAbsolute, MoveX = 0, MoveY = 0 });

    private void AddPixel_Click(object sender, RoutedEventArgs e)
        => AddStep(new MacroAction { Type = ActionType.WaitForPixel, MoveX = 0, MoveY = 0, TextContent = string.Empty, DelayMs = 5000 });

    /// <summary>A repeat block is two rows: put the steps to repeat between them (drag rows in or out).</summary>
    private void AddRepeat_Click(object sender, RoutedEventArgs e)
    {
        Actions.Add(new MacroAction { Type = ActionType.RepeatStart, RepeatCount = 3 });
        AddStep(new MacroAction { Type = ActionType.RepeatEnd });
    }

    /// <summary>Indent every step by the number of repeat blocks around it.</summary>
    private void UpdateDepths()
    {
        int depth = 0;
        foreach (var a in Actions)
        {
            if (a.Type == ActionType.RepeatEnd) depth = Math.Max(0, depth - 1);
            a.Depth = depth;
            if (a.Type == ActionType.RepeatStart) depth++;
        }
    }

    /// <summary>Every "Repeat" row has its "End of repeat" row after it, and the other way round.</summary>
    private bool RepeatsAreBalanced()
    {
        int open = 0;
        foreach (var a in Actions)
        {
            if (a.Type == ActionType.RepeatStart) open++;
            else if (a.Type == ActionType.RepeatEnd && --open < 0) return false;
        }
        return open == 0;
    }

    #region Pick a spot on the screen (move-to and pixel steps)

    private MacroAction? _pickStep;
    private LowLevelMouseHook? _pickMouse;
    private LowLevelKeyboardHook? _pickKeyboard;

    private void StepPick_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } action) return;
        if (_pickStep == action) { StopPick(); return; }

        StopHotkeyCapture();
        StopStepKeyCapture();
        StopPick();
        _pickStep = action;
        action.IsCapturingKey = true;

        // Hooks, not window events: the spot is usually in another window (the game). Unlike key
        // capture this must survive switching windows, so HostWindow_Deactivated leaves it alone.
        _pickMouse = new LowLevelMouseHook();
        _pickMouse.OnMouseEvent += (button, isDown) =>
        {
            if (_pickStep == null || !isDown) return false;
            if (button == MouseButtonType.Left && GetCursorPos(out POINT p))
            {
                int color = InputSimulator.ReadScreenPixel(p.X, p.Y);
                Dispatcher.BeginInvoke(() => FinishPick(p.X, p.Y, color));
            }
            else
            {
                Dispatcher.BeginInvoke(StopPick); // any other button: never mind
            }
            return true; // the click was for us; don't press whatever is under it
        };
        _pickMouse.Install();

        _pickKeyboard = new LowLevelKeyboardHook();
        _pickKeyboard.OnKeyDown += (vk, _) =>
        {
            if (_pickStep == null || vk != 0x1B) return false;
            _escSpentAt = Environment.TickCount64;
            Dispatcher.BeginInvoke(StopPick);
            return true;
        };
        _pickKeyboard.Install();
    }

    private void FinishPick(int x, int y, int color)
    {
        if (_pickStep is { } step)
        {
            step.MoveX = x;
            step.MoveY = y;
            if (step.Type == ActionType.WaitForPixel && color >= 0) step.TextContent = $"#{color:X6}";
        }
        StopPick();
        UpdateFooter();
    }

    private void StopPick()
    {
        if (_pickStep != null) _pickStep.IsCapturingKey = false;
        _pickStep = null;
        _pickMouse?.Dispose();
        _pickMouse = null;
        _pickKeyboard?.Dispose();
        _pickKeyboard = null;
    }

    #endregion

    /// <summary>The "More" toolbar button opens its menu on a normal left click.</summary>
    private void MoreSteps_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    #region Drag a step to a new position

    // The mouse is captured by the list, not by the row's handle: moving a step re-creates its row,
    // and a captured element that leaves the tree would end the drag after one position.
    private MacroAction? _dragStep;

    private void StepGrip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (StepOf(sender) is not { } action) return;
        StopStepKeyCapture();
        _dragStep = action;
        action.IsDragging = true;
        ActionsList.CaptureMouse();
        e.Handled = true;
    }

    private void ActionsList_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragStep == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndStepDrag(); return; }

        int from = Actions.IndexOf(_dragStep);
        if (from < 0) { EndStepDrag(); return; }

        // Take the place of whichever row the pointer is over
        double y = e.GetPosition(ActionsList).Y;
        for (int i = 0; i < Actions.Count; i++)
        {
            if (ActionsList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row || row.ActualHeight <= 0) continue;
            double top = row.TranslatePoint(new System.Windows.Point(0, 0), ActionsList).Y;
            if (y < top || y >= top + row.ActualHeight) continue;

            if (i != from)
            {
                Actions.Move(from, i);
                RenumberSteps();
            }
            break;
        }
    }

    private void ActionsList_MouseUp(object sender, MouseButtonEventArgs e) => EndStepDrag();

    private void ActionsList_LostCapture(object sender, System.Windows.Input.MouseEventArgs e) => EndStepDrag();

    private void EndStepDrag()
    {
        if (_dragStep == null) return;
        _dragStep.IsDragging = false;
        _dragStep = null;
        if (ActionsList.IsMouseCaptured) ActionsList.ReleaseMouseCapture();
    }

    #endregion

    // Starters
    private void TemplateAutoClicker_Click(object sender, RoutedEventArgs e)
    {
        Actions.Add(new MacroAction { Type = ActionType.MouseClick, MouseButton = MouseButtonType.Left, DelayMs = 15 });
        Actions.Add(new MacroAction { Type = ActionType.Delay, DelayMs = 50 });
        RadioLoop.IsChecked = true;
        if (string.IsNullOrWhiteSpace(TxtName.Text)) TxtName.Text = "Auto clicker";
    }

    private void TemplateKeySpam_Click(object sender, RoutedEventArgs e)
    {
        var key = new MacroAction { Type = ActionType.KeyTap, Key = string.Empty, DelayMs = 25 };
        Actions.Add(key);
        Actions.Add(new MacroAction { Type = ActionType.Delay, DelayMs = 50 });
        RadioLoop.IsChecked = true;
        if (string.IsNullOrWhiteSpace(TxtName.Text)) TxtName.Text = "Key spam";
        StartStepKeyCapture(key);
    }

    private static MacroAction? StepOf(object sender) => (sender as FrameworkElement)?.DataContext as MacroAction;

    private void StepKey_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } action) return;
        if (_stepCapture == action) { StopStepKeyCapture(); return; }
        StartStepKeyCapture(action);
    }

    private void StartStepKeyCapture(MacroAction action)
    {
        StopStepKeyCapture();
        StopHotkeyCapture();
        _stepCapture = action;
        action.IsCapturingKey = true;

        _stepHook = new LowLevelKeyboardHook();
        _stepHook.OnKeyDown += (vk, _) =>
        {
            if (_stepCapture == null) return false;
            if (vk == 0x1B) _escSpentAt = Environment.TickCount64;
            string name = KeyName(vk);
            Dispatcher.BeginInvoke(() =>
            {
                if (_stepCapture != null) _stepCapture.Key = name;
                StopStepKeyCapture();
            });
            return true;
        };
        _stepHook.OnKeyUp += (_, _) => _stepCapture != null;
        _stepHook.Install();
    }

    private void StopStepKeyCapture()
    {
        if (_stepCapture != null) _stepCapture.IsCapturingKey = false;
        _stepCapture = null;
        _stepHook?.Dispose();
        _stepHook = null;
    }

    private void RenumberSteps() // AlternationIndex doesn't follow Move()
    {
        UpdateDepths();
        ActionsList.Items.Refresh();
    }

    private void StepMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } a) return;
        int i = Actions.IndexOf(a);
        if (i > 0) { Actions.Move(i, i - 1); RenumberSteps(); }
    }

    private void StepMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } a) return;
        int i = Actions.IndexOf(a);
        if (i >= 0 && i < Actions.Count - 1) { Actions.Move(i, i + 1); RenumberSteps(); }
    }

    private void StepDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } a) return;
        Actions.Insert(Actions.IndexOf(a) + 1, CloneAction(a));
        RenumberSteps();
    }

    private void StepDelete_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } a) return;
        if (_stepCapture == a) StopStepKeyCapture();
        if (_pickStep == a) StopPick();
        Actions.Remove(a);
        RenumberSteps();
    }

    #endregion

    #region 3 · How often / more options

    private void TxtRepeatCount_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => RadioRepeat.IsChecked = true;

    /// <summary>
    /// "Show on the mode indicator" only means something for a mode group (shows the active mode) or a
    /// loop / while-held macro (shows that it runs); a one-off run is over before you could read it.
    /// </summary>
    private void UpdateIndicatorOption()
    {
        if (IndicatorOption == null || ChkRequiresArming == null) return; // during InitializeComponent
        bool group = ChkRequiresArming.IsChecked == true;
        bool loop = RadioLoop.IsChecked == true || RadioHold.IsChecked == true;
        IndicatorOption.Visibility = group || loop ? Visibility.Visible : Visibility.Collapsed;
        IndicatorHint.Text = group
            ? "Names this mode on screen while it's the active one and its app is in front."
            : "Names this macro on screen while it runs, so you can see it's on.";
    }

    private void MoreToggle_Changed(object sender, RoutedEventArgs e)
    {
        bool open = MoreToggle.IsChecked == true;
        MorePanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open || !IsLoaded) return;
        // It opens below the visible part of the column, which looked like nothing had happened: scroll to it
        UpdateLayout();
        MoreToggle.BringIntoView(new Rect(0, 0, MoreToggle.ActualWidth, MoreToggle.ActualHeight + MorePanel.Margin.Top + MorePanel.ActualHeight));
    }

    private void ChkRequiresArming_Checked(object sender, RoutedEventArgs e)
    {
        bool on = ChkRequiresArming.IsChecked == true;
        ArmingConfigPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateIndicatorOption();
        if (!IsLoaded) return;
        if (on && string.IsNullOrWhiteSpace(TxtArmingName.Text) && !string.IsNullOrWhiteSpace(TxtName.Text))
            TxtArmingName.Text = TxtName.Text.Trim();
        UpdateConflict();
        UpdateGroupInfo();
        UpdateFooter();
    }

    #endregion

    #region Mode group

    /// <summary>Group name as currently typed, normalised the way the engine compares it.</summary>
    private string CurrentGroupKey => string.IsNullOrWhiteSpace(TxtArmingGroup.Text)
        ? MacroDefinition.DefaultModeGroupName : TxtArmingGroup.Text.Trim();

    /// <summary>Other macros in the same profile that are in the group being edited.</summary>
    private List<MacroDefinition> GroupMembers()
    {
        string key = CurrentGroupKey;
        return SameProfileOthers().Where(m => m.RequiresArming && m.ModeGroupKey == key).ToList();
    }

    private IEnumerable<MacroDefinition> SameProfileOthers() =>
        _profile != null
            ? _others.Where(o => o.Profile == _profile).Select(o => o.Macro)
            : _others.Select(o => o.Macro);

    private void TxtArmingGroup_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        UpdateGroupInfo();
        if (IsLoaded) UpdateConflict();
    }

    /// <summary>Existing group names as quick picks + who else is in the chosen group.</summary>
    private void UpdateGroupInfo()
    {
        if (!IsInitialized) return;

        // Quick picks: groups that already exist in this profile
        GroupSuggestions.Children.Clear();
        var existing = SameProfileOthers().Where(m => m.RequiresArming).Select(m => m.ModeGroupKey).Distinct()
                                          .Where(g => g != CurrentGroupKey).ToList();
        foreach (var name in existing)
        {
            var chip = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("SecondaryButton"),
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                FontSize = 12,
                Margin = new Thickness(0, 0, 6, 6),
                Content = $"+ Join “{name}”",
                ToolTip = "Put this macro in that group"
            };
            chip.Click += (_, _) => TxtArmingGroup.Text = name == MacroDefinition.DefaultModeGroupName ? string.Empty : name;
            GroupSuggestions.Children.Add(chip);
        }
        GroupSuggestions.Visibility = existing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Members of the chosen group
        var members = GroupMembers();
        if (members.Count == 0)
        {
            GroupMembersText.Text = "No other macros in this group yet. Give the other modes the same group name.";
        }
        else
        {
            string list = string.Join(", ", members.Select(m =>
                string.IsNullOrWhiteSpace(m.ArmingKey) ? m.ModeShortName : $"{m.ModeShortName} ({m.ArmingKey})"));
            string text = $"Switches with: {list}.";

            string mine = HotkeyCheck.Signature(BuildTrigger());
            var differs = members.Where(m => mine.Length > 0 && HotkeyCheck.Signature(m.Trigger) != mine).ToList();
            if (differs.Count > 0)
                text += $" Heads up: {(differs.Count == 1 ? "it uses" : "they use")} a different hotkey ({differs[0].Trigger.DisplayString}), so they won't actually share one.";
            GroupMembersText.Text = text;
        }
        if (MacroEngine.ReservedFor(_armingKey, _settings) is { } use)
            GroupMembersText.Text += $" Heads up: {_armingKey.ToUpperInvariant()} is {use}, so it can't switch to this macro. Pick another switch key.";
        GroupMembersBox.Visibility = Visibility.Visible;
    }

    private void ShowArmKey()
    {
        ArmKeyText.Text = _capturingArmKey ? "Press a key…"
                        : string.IsNullOrEmpty(_armingKey) ? "Set key"
                        : _armingKey.ToUpperInvariant();
        AutomationProperties.SetName(ArmKeyBtn, $"Switch key: {ArmKeyText.Text}");
        ArmKeyText.Foreground = Res(_capturingArmKey ? "AccentTextBrush"
                                  : string.IsNullOrEmpty(_armingKey) ? "WarningBrush" : "TextPrimaryBrush");
    }

    private void ArmKey_Click(object sender, RoutedEventArgs e)
    {
        if (_capturingArmKey) { StopArmKeyCapture(); return; }
        StopHotkeyCapture();
        StopStepKeyCapture();

        _capturingArmKey = true;
        ShowArmKey();
        _armHook = new LowLevelKeyboardHook();
        _armHook.OnKeyDown += (vk, _) =>
        {
            if (!_capturingArmKey) return false;
            if (vk == 0x1B) _escSpentAt = Environment.TickCount64;
            string name = KeyName(vk);
            Dispatcher.BeginInvoke(() =>
            {
                if (vk != 0x1B) _armingKey = name; // Esc cancels
                StopArmKeyCapture();
                UpdateGroupInfo();
                UpdateFooter();
            });
            return true;
        };
        _armHook.OnKeyUp += (_, _) => _capturingArmKey;
        _armHook.Install();
    }

    private void StopArmKeyCapture()
    {
        _capturingArmKey = false;
        _armHook?.Dispose();
        _armHook = null;
        if (IsInitialized) ShowArmKey();
    }

    #endregion

    #region Recording

    private void BtnRecord_Click(object sender, RoutedEventArgs e)
    {
        if (!_isRecording) StartRecording();
        else StopRecording();
    }

    private void StartRecording()
    {
        StopHotkeyCapture();
        StopStepKeyCapture();

        _isRecording = true;
        RecordText.Text = "Stop"; // no wider than "Record": the row has no room to spare in a small window
        AutomationProperties.SetName(BtnRecord, "Stop recording");
        RecordIcon.IconKey = "square";
        BtnRecord.Background = Res("DangerSubtleBrush");
        BtnRecord.BorderBrush = Res("DangerBrush");
        RecordingBanner.Visibility = Visibility.Visible;
        UpdateSummary();

        var recorder = _recorder = new InputRecorder(Actions);
        var clock = _recordStopwatch = Stopwatch.StartNew();

        // Timed here, written down afterwards (in this order): the hook has to return quickly
        void Later(Action<InputRecorder, long> note)
        {
            long at = clock.ElapsedMilliseconds;
            Dispatcher.BeginInvoke(() =>
            {
                if (_recorder != recorder) return; // stopped meanwhile
                note(recorder, at);
            });
        }

        _recordKeyboardHook = new LowLevelKeyboardHook();
        _recordKeyboardHook.OnKeyDown += (vk, _) =>
        {
            if (_isRecording) Later((r, at) => r.KeyDown(vk, KeyName(vk), at));
            return false;
        };
        _recordKeyboardHook.OnKeyUp += (vk, _) =>
        {
            if (_isRecording) Later((r, at) => r.KeyUp(vk, KeyName(vk), at));
            return false;
        };
        _recordKeyboardHook.Install();

        _recordMouseHook = new LowLevelMouseHook();
        _recordMouseHook.OnMouseEvent += (btn, isDown) =>
        {
            if (!_isRecording) return false;
            // Clicks on this window (e.g. "Stop recording") are not part of the macro. A release always
            // counts: the recorder ignores it unless it saw the press.
            if (!isDown) Later((r, at) => r.MouseUp(btn, at));
            else if (!IsCursorOverThisWindow()) Later((r, at) => r.MouseDown(btn, at));
            return false;
        };
        _recordMouseHook.Install();
    }

    private void StopRecording()
    {
        if (!_isRecording) return;
        _isRecording = false;
        RecordText.Text = "Record";
        AutomationProperties.SetName(BtnRecord, "Record");
        RecordIcon.IconKey = "circle-dot";
        BtnRecord.ClearValue(BackgroundProperty);
        BtnRecord.ClearValue(BorderBrushProperty);
        RecordingBanner.Visibility = Visibility.Collapsed;

        _recordKeyboardHook?.Dispose();
        _recordKeyboardHook = null;
        _recordMouseHook?.Dispose();
        _recordMouseHook = null;

        // Lets go of keys and buttons that were still held down
        _recorder?.Finish(_recordStopwatch?.ElapsedMilliseconds ?? 0);
        _recorder = null;
        _recordStopwatch = null;
        UpdateSummary();
    }

    private bool IsCursorOverThisWindow()
    {
        if (Window.GetWindow(this) is not { } window) return false;
        var hwnd = new WindowInteropHelper(window).Handle;
        return GetCursorPos(out POINT p) && GetWindowRect(hwnd, out RECT r) &&
               p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);

    #endregion

    private Brush Res(string key) => (Brush)FindResource(key);

    private static MacroAction CloneAction(MacroAction a) => new()
    {
        Type = a.Type,
        Key = a.Key,
        VirtualKeyCode = a.VirtualKeyCode,
        ScanCode = a.ScanCode,
        MouseButton = a.MouseButton,
        MouseDelta = a.MouseDelta,
        MoveX = a.MoveX,
        MoveY = a.MoveY,
        DelayMs = a.DelayMs,
        RandomJitterMs = a.RandomJitterMs,
        TextContent = a.TextContent,
        MediaCommand = a.MediaCommand,
        RepeatCount = a.RepeatCount
    };

    private static MacroDefinition CloneMacro(MacroDefinition src)
    {
        var clone = new MacroDefinition
        {
            Id = src.Id,
            Name = src.Name,
            Description = src.Description,
            Category = src.Category,
            IsEnabled = src.IsEnabled,
            Mode = src.Mode,
            RepeatCount = src.RepeatCount,
            LoopDelayMs = src.LoopDelayMs,
            RequiresArming = src.RequiresArming,
            ArmingKey = src.ArmingKey,
            ArmingGroupName = src.ArmingGroupName,
            ArmingDisplayName = src.ArmingDisplayName,
            IsCurrentlyArmed = src.IsCurrentlyArmed,
            ShowOnIndicator = src.ShowOnIndicator,
            ProcessFilter = src.ProcessFilter,
            ImportedFromAhk = src.ImportedFromAhk,
            OriginalAhkScript = src.OriginalAhkScript,
            Trigger = new MacroTrigger
            {
                PrimaryKey = src.Trigger.PrimaryKey,
                ChordKeys = new List<string>(src.Trigger.ChordKeys),
                RequireCtrl = src.Trigger.RequireCtrl,
                RequireShift = src.Trigger.RequireShift,
                RequireAlt = src.Trigger.RequireAlt,
                RequireWin = src.Trigger.RequireWin,
                Type = src.Trigger.Type
            }
        };
        clone.Actions = new ObservableCollection<MacroAction>(src.Actions.Select(CloneAction));
        return clone;
    }
}
