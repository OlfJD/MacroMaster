using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MacroMaster.Core.Models;
using MacroMaster.Core.Native;
using MacroMaster.UI;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;

namespace MacroMaster.UI.Views;

/// <summary>
/// Settings as a page inside the main window (see MainWindow.SettingsBtn_Click). Writes into the
/// AppSettings it was given only on Save, then raises <see cref="Finished"/>.
/// </summary>
public partial class SettingsView : System.Windows.Controls.UserControl
{
    /// <summary>True = saved, false = left without saving.</summary>
    public event Action<bool>? Finished;

    private readonly AppSettings _settings;
    private TextBox? _activeCaptureTextBox;
    private Button? _activeCaptureButton;
    private string _textBeforeCapture = string.Empty;
    private LowLevelKeyboardHook? _captureKeyboardHook;
    private LowLevelMouseHook? _captureMouseHook;

    // Custom spots being edited; written to the settings on Save
    private ScreenSpot _hudSpot = new();
    private ScreenSpot _indicatorSpot = new();
    private bool _loading;

    /// <summary>Order of the position lists (top row, bottom row, custom).</summary>
    private static readonly HudPosition[] PositionOrder =
    {
        HudPosition.TopLeft, HudPosition.TopCenter, HudPosition.TopRight,
        HudPosition.BottomLeft, HudPosition.BottomCenter, HudPosition.BottomRight,
        HudPosition.Custom
    };

    /// <param name="adminStartMissing">"As administrator" is on but Windows starts MacroMaster without those rights.</param>
    public SettingsView(AppSettings settings, bool adminStartMissing = false)
    {
        InitializeComponent();
        _settings = settings;
        LoadSettings();
        _loadedState = CurrentState();
        if (adminStartMissing)
        {
            TxtStartAsAdminHint.Text = "Not working yet: Windows hasn't given permission, so MacroMaster starts without administrator rights. Press Save and Windows asks again.";
            TxtStartAsAdminHint.Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush");
        }
        Unloaded += (_, _) =>
        {
            StopKeyCapture(); // never leave a keyboard hook behind
            if (!_saved) AccentTheme.Apply(_settings.AccentColor); // left without saving: undo the live accent preview
        };
    }

    #region Unsaved changes

    /// <summary>Everything on this page, flattened to one string; compared against the value at load.</summary>
    private readonly string _loadedState;

    private string CurrentState() => string.Join("\u001F",
        TxtEngineToggle.Text.Trim(), TxtQuickOpen.Text.Trim(),
        ChkShowOverlay.IsChecked, SelectedPosition(CmbHudPosition), _hudSpot.X, _hudSpot.Y, TxtHudDuration.Text.Trim(),
        ChkModeIndicator.IsChecked, SelectedPosition(CmbIndicatorPosition), _indicatorSpot.X, _indicatorSpot.Y,
        TxtAccent.Text.Trim().ToUpperInvariant(), CmbUiScale.SelectedIndex,
        ChkStartWithWindows.IsChecked, ChkStartAsAdmin.IsChecked, ChkAutoUpdate.IsChecked, ChkMinimizeToTray.IsChecked, ChkCloseToTray.IsChecked);

    /// <summary>True once anything differs from the saved settings.</summary>
    public bool HasUnsavedChanges => !_saved && CurrentState() != _loadedState;

    #endregion

    #region Accent colour

    private bool _saved;
    private bool _settingAccentText;

    private void FillAccentSwatches()
    {
        foreach (var (name, hex) in AccentTheme.Presets)
        {
            AccentTheme.TryParse(hex, out var c);
            var swatch = new System.Windows.Controls.Button
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = name,
                Tag = hex,
                FocusVisualStyle = (Style)FindResource("FocusRing"),
                Template = SwatchTemplate(new System.Windows.Media.SolidColorBrush(c))
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, $"{name} accent");
            swatch.Click += (_, _) => SetAccent(hex);
            AccentSwatches.Children.Add(swatch);
        }
    }

    /// <summary>A round colour dot; the chosen one gets a ring (see <see cref="MarkChosenSwatch"/>).</summary>
    private static ControlTemplate SwatchTemplate(System.Windows.Media.Brush fill)
    {
        var ring = new FrameworkElementFactory(typeof(Border), "Ring");
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        ring.SetValue(Border.BorderBrushProperty, System.Windows.Media.Brushes.Transparent);
        ring.SetValue(Border.PaddingProperty, new Thickness(3));
        var dot = new FrameworkElementFactory(typeof(Border));
        dot.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        dot.SetValue(Border.BackgroundProperty, fill);
        ring.AppendChild(dot);
        return new ControlTemplate(typeof(System.Windows.Controls.Button)) { VisualTree = ring };
    }

    private void MarkChosenSwatch()
    {
        foreach (var child in AccentSwatches.Children.OfType<System.Windows.Controls.Button>())
        {
            child.ApplyTemplate();
            if (child.Template?.FindName("Ring", child) is Border ring)
            {
                bool chosen = string.Equals(child.Tag as string, AccentTheme.Current, StringComparison.OrdinalIgnoreCase);
                ring.BorderBrush = chosen ? (System.Windows.Media.Brush)FindResource("TextPrimaryBrush") : System.Windows.Media.Brushes.Transparent;
            }
        }
    }

    /// <summary>Shows the colour everywhere right away (Save keeps it, Cancel undoes it).</summary>
    private void SetAccent(string hex)
    {
        AccentTheme.Apply(hex);
        _settingAccentText = true;
        TxtAccent.Text = AccentTheme.Current;
        _settingAccentText = false;
        MarkChosenSwatch();
    }

    private void TxtAccent_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingAccentText || !IsLoaded) return;
        // Only complete colours are applied; half-typed ones wait
        if (AccentTheme.TryParse(TxtAccent.Text, out _))
        {
            AccentTheme.Apply(TxtAccent.Text);
            MarkChosenSwatch();
        }
    }

    #endregion

    private void LoadSettings()
    {
        // Hotkeys & Triggers
        TxtEngineToggle.Text = _settings.EngineToggleKey;
        TxtQuickOpen.Text = _settings.QuickOpenKey;
        ShowQuickOpenAsUnderstood();

        if (Environment.IsPrivilegedProcess)
        {
            TxtAdminHint.Text = "MacroMaster is running as administrator, so hotkeys also work in apps that run as administrator.";
            BtnRestartAsAdmin.Visibility = Visibility.Collapsed;
        }

        // HUD / Overlay
        _loading = true;
        _hudSpot = Copy(_settings.OverlayCustomSpot);
        _indicatorSpot = Copy(_settings.ModeIndicatorCustomSpot);
        FillPositions(CmbHudPosition, HudPosition.TopRight, _settings.OverlayPosition);
        FillPositions(CmbIndicatorPosition, HudPosition.TopLeft, _settings.ModeIndicatorPosition);
        ChkShowOverlay.IsChecked = _settings.ShowHudOverlay;
        TxtHudDuration.Text = _settings.HudDurationMs.ToString();
        ChkModeIndicator.IsChecked = _settings.ShowModeIndicator;
        _loading = false;

        // Display
        FillAccentSwatches();
        _settingAccentText = true;
        TxtAccent.Text = AccentTheme.Current;
        _settingAccentText = false;
        Loaded += (_, _) => MarkChosenSwatch();

        double auto = UiScale.AutoFor(new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(this) ?? System.Windows.Application.Current.MainWindow).Handle);
        foreach (int percent in UiScale.Choices)
        {
            CmbUiScale.Items.Add(new ComboBoxItem
            {
                Content = percent == 0 ? $"Auto ({auto * 100:0} % on this screen)" : $"{percent} %",
                Tag = percent
            });
        }
        int current = Array.IndexOf(UiScale.Choices, _settings.UiScalePercent);
        CmbUiScale.SelectedIndex = Math.Max(0, current);

        // System
        ChkStartWithWindows.IsChecked = _settings.StartWithWindows;
        ChkStartAsAdmin.IsChecked = _settings.StartAsAdmin;
        UpdateStartAsAdminRow();
        ChkAutoUpdate.IsChecked = _settings.AutoUpdate;
        TxtUpdateHint.Text = $"You have version {AppUpdater.CurrentVersion.ToString(3)}. New versions from GitHub are installed quietly in the background.";
        if (AppUpdater.IsDevBuild)
        {
            // A Debug build never touches the Windows start entry or updates itself (see MainWindow.SyncAutostart):
            // say so, instead of switches that silently do nothing
            TxtStartHint.Text = "Development build: this is saved, but only the installed copy changes the Windows start entry.";
            TxtUpdateHint.Text = $"Version {AppUpdater.CurrentVersion.ToString(3)}, development build: it never updates itself.";
        }
        ChkMinimizeToTray.IsChecked = _settings.MinimizeToTray;
        ChkCloseToTray.IsChecked = _settings.CloseToTray;
    }

    #region Key & Mouse Capture Logic

    private void BtnCaptureEngineToggle_Click(object sender, RoutedEventArgs e)
    {
        ToggleCapture(TxtEngineToggle, BtnCaptureEngineToggle, allowMouse: false);
    }

    /// <summary>
    /// "Show preview": the main window shows the mode indicator for a few seconds at the position
    /// picked here (saved or not), so it can be judged without starting the game.
    /// </summary>
    public event Action<HudPosition, ScreenSpot>? ModeIndicatorPreviewRequested;

    /// <summary>"Show preview" next to notifications: an example notification at the position picked here.</summary>
    public event Action<HudPosition, ScreenSpot>? NotificationPreviewRequested;

    private void BtnPreviewIndicator_Click(object sender, RoutedEventArgs e)
        => ModeIndicatorPreviewRequested?.Invoke(SelectedPosition(CmbIndicatorPosition), _indicatorSpot);

    private void BtnPreviewHud_Click(object sender, RoutedEventArgs e)
        => NotificationPreviewRequested?.Invoke(SelectedPosition(CmbHudPosition), _hudSpot);

    #region Positions

    private static ScreenSpot Copy(ScreenSpot? s) => new() { X = s?.X ?? 0.5, Y = s?.Y ?? 0.1 };

    private static string PositionName(HudPosition p) => p switch
    {
        HudPosition.TopLeft => "Top left",
        HudPosition.TopCenter => "Top center",
        HudPosition.TopRight => "Top right",
        HudPosition.BottomLeft => "Bottom left",
        HudPosition.BottomCenter => "Bottom center",
        HudPosition.BottomRight => "Bottom right",
        _ => "Custom (drag it anywhere)"
    };

    private static void FillPositions(ComboBox box, HudPosition defaultPosition, HudPosition current)
    {
        box.Items.Clear();
        foreach (var p in PositionOrder)
        {
            box.Items.Add(new ComboBoxItem
            {
                Content = PositionName(p) + (p == defaultPosition ? " (default)" : ""),
                Tag = p
            });
        }
        box.SelectedIndex = Math.Max(0, Array.IndexOf(PositionOrder, current));
    }

    private static HudPosition SelectedPosition(ComboBox box)
        => box.SelectedItem is ComboBoxItem { Tag: HudPosition p } ? p : HudPosition.TopRight;

    private void CmbHudPosition_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => PositionChanged(CmbHudPosition, BtnPlaceHud, BtnPlaceHud_Click);

    private void CmbIndicatorPosition_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => PositionChanged(CmbIndicatorPosition, BtnPlaceIndicator, BtnPlaceIndicator_Click);

    /// <summary>Custom shows the "Place it…" button; picking Custom in the list opens the picker straight away.</summary>
    private void PositionChanged(ComboBox box, Button placeButton, RoutedEventHandler place)
    {
        if (placeButton == null) return; // during InitializeComponent
        bool custom = SelectedPosition(box) == HudPosition.Custom;
        placeButton.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        if (!custom || _loading || !IsLoaded) return;

        // Only once the drop-down has closed, or it would take the focus from the picker
        void Open() => Dispatcher.BeginInvoke(() => place(placeButton, new RoutedEventArgs()), System.Windows.Threading.DispatcherPriority.Background);
        if (!box.IsDropDownOpen) { Open(); return; }
        void Closed(object? s, EventArgs e) { box.DropDownClosed -= Closed; Open(); }
        box.DropDownClosed += Closed;
    }

    private void BtnPlaceHud_Click(object sender, RoutedEventArgs e)
    {
        var spot = Windows.PositionPickerWindow.Pick("Notifications show up here", _hudSpot, Window.GetWindow(this));
        if (spot != null) _hudSpot = spot;
    }

    private void BtnPlaceIndicator_Click(object sender, RoutedEventArgs e)
    {
        var spot = Windows.PositionPickerWindow.Pick("The mode indicator sits here", _indicatorSpot, Window.GetWindow(this));
        if (spot != null) _indicatorSpot = spot;
    }

    #endregion

    #region Start with Windows

    private void ChkStartWithWindows_Changed(object sender, RoutedEventArgs e) => UpdateStartAsAdminRow();

    /// <summary>"As administrator" belongs to "Start with Windows" and only matters while that is on.</summary>
    private void UpdateStartAsAdminRow()
    {
        if (StartAsAdminRow == null) return;
        bool on = ChkStartWithWindows.IsChecked == true;
        StartAsAdminRow.IsEnabled = on;
        StartAsAdminRow.Opacity = on ? 1 : 0.45;
    }

    #endregion

    /// <summary>The main window does the restart (it owns the engine and the tray icon).</summary>
    public event Action? RestartAsAdminRequested;

    private void BtnRestartAsAdmin_Click(object sender, RoutedEventArgs e)
    {
        StopKeyCapture();
        RestartAsAdminRequested?.Invoke();
    }

    private void BtnCaptureQuickOpen_Click(object sender, RoutedEventArgs e)
    {
        ToggleCapture(TxtQuickOpen, BtnCaptureQuickOpen, allowMouse: false, combination: true);
    }

    private void TxtQuickOpen_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowQuickOpenAsUnderstood();

    /// <summary>"öäül" becomes "Ö + Ä + Ü + L", so it's clear how it was read. Anything not understood stays as typed.</summary>
    private void ShowQuickOpenAsUnderstood()
    {
        if (_activeCaptureTextBox != TxtQuickOpen && KeyCombo.Parse(TxtQuickOpen.Text) is { } combo) TxtQuickOpen.Text = combo.Text;
    }

    /// <param name="combination">Several keys held together count as one hotkey, instead of the first key pressed.</param>
    private void ToggleCapture(TextBox targetBox, Button targetButton, bool allowMouse, bool combination = false)
    {
        if (_activeCaptureButton == targetButton)
        {
            targetBox.Text = _textBeforeCapture; // cancelled, perhaps with a few keys already showing
            StopKeyCapture();
        }
        else
        {
            StartKeyCapture(targetBox, targetButton, allowMouse, combination);
        }
    }

    private void StartKeyCapture(TextBox targetBox, Button targetButton, bool allowMouse, bool combination)
    {
        StopKeyCapture();

        _activeCaptureTextBox = targetBox;
        _activeCaptureButton = targetButton;
        _textBeforeCapture = targetBox.Text;
        _activeCaptureButton.Content = combination ? "Press keys…" : "Press a key…";
        _activeCaptureButton.BorderBrush = (System.Windows.Media.Brush)FindResource("AccentBrush");

        _captureKeyboardHook = new LowLevelKeyboardHook();
        if (combination) CaptureCombination(_captureKeyboardHook);
        else _captureKeyboardHook.OnKeyDown += (vk, isExt) =>
        {
            if (_activeCaptureTextBox == null) return false;
            string keyName = KeyHelper.VkToString((uint)vk);
            Dispatcher.BeginInvoke(() =>
            {
                if (_activeCaptureTextBox != null)
                {
                    _activeCaptureTextBox.Text = keyName;
                }
                StopKeyCapture();
            });
            return true;
        };
        _captureKeyboardHook.Install();

        if (allowMouse)
        {
            _captureMouseHook = new LowLevelMouseHook();
            _captureMouseHook.OnMouseEvent += (btn, isDown) =>
            {
                if (_activeCaptureTextBox == null || !isDown) return false;
                string btnName = btn switch
                {
                    MouseButtonType.Left => "Left Click",
                    MouseButtonType.Right => "Right Click",
                    MouseButtonType.Middle => "Middle Click",
                    MouseButtonType.XButton1 => "Mouse 4",
                    MouseButtonType.XButton2 => "Mouse 5",
                    _ => btn.ToString()
                };

                Dispatcher.BeginInvoke(() =>
                {
                    if (_activeCaptureTextBox != null)
                    {
                        _activeCaptureTextBox.Text = btnName;
                    }
                    StopKeyCapture();
                });
                return true;
            };
            _captureMouseHook.Install();
        }
    }

    /// <summary>
    /// Collects every key pressed until all of them are let go again. Ending on the first release would
    /// hand the keys still held to whatever has the focus.
    /// </summary>
    private void CaptureCombination(LowLevelKeyboardHook hook)
    {
        var held = new HashSet<int>();
        var pressed = new List<int>();
        hook.OnKeyDown += (vk, _) =>
        {
            if (_captureKeyboardHook != hook) return false;
            held.Add(vk);
            if (!pressed.Contains(vk)) pressed.Add(vk);
            string soFar = KeyCombo.FromPressed(pressed)!.Text;
            Dispatcher.BeginInvoke(() =>
            {
                if (_captureKeyboardHook == hook && _activeCaptureTextBox != null) _activeCaptureTextBox.Text = soFar;
            });
            return true;
        };
        hook.OnKeyUp += (vk, _) =>
        {
            // Not pressed during the capture: let go of a key that was already down before it
            if (_captureKeyboardHook != hook || !held.Remove(vk)) return false;
            if (held.Count == 0) Dispatcher.BeginInvoke(() => { if (_captureKeyboardHook == hook) StopKeyCapture(); });
            return true;
        };
    }

    private void StopKeyCapture()
    {
        if (_activeCaptureButton != null)
        {
            _activeCaptureButton.Content = "Capture";
            _activeCaptureButton.ClearValue(Button.BorderBrushProperty);
            _activeCaptureButton = null;
        }
        _activeCaptureTextBox = null;

        _captureKeyboardHook?.Dispose();
        _captureKeyboardHook = null;
        _captureMouseHook?.Dispose();
        _captureMouseHook = null;
    }

    #endregion

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        StopKeyCapture();
        if (HasUnsavedChanges && Window.GetWindow(this) is { } owner &&
            !Windows.ConfirmDialog.Show(owner, "Discard your changes?", "You've changed settings. If you go back now, those changes are lost.",
                                        "Discard", "Keep editing", danger: true))
        {
            return;
        }
        AccentTheme.Apply(_settings.AccentColor); // undo the live preview
        Finished?.Invoke(false);
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        StopKeyCapture();

        string quickOpen = TxtQuickOpen.Text.Trim();
        string engineKey = TxtEngineToggle.Text.Trim();
        if (engineKey.Length > 0 && KeyHelper.NormalizeToVk(engineKey) == 0)
        {
            Windows.ConfirmDialog.Show(Window.GetWindow(this)!, "That engine key isn't recognised", $"“{engineKey}” isn't a key MacroMaster knows. Use Capture and press the key.", "OK", cancelText: null);
            return;
        }
        if (quickOpen.Length > 0)
        {
            if (KeyCombo.Parse(quickOpen) is not { } combo)
            {
                Windows.ConfirmDialog.Show(Window.GetWindow(this)!, "That quick-open key isn't recognised", $"“{quickOpen}” isn't a key or a combination MacroMaster knows. Use Capture and press the key, or all keys together.", "OK", cancelText: null);
                return;
            }
            if (combo.Keys.Any(vk => KeyHelper.VkToMouseButton(vk) != null))
            {
                Windows.ConfirmDialog.Show(Window.GetWindow(this)!, "Pick a different quick-open key", "Mouse buttons can't open MacroMaster, only keys on the keyboard.", "OK", cancelText: null);
                return;
            }
            // One key can't do both jobs: the engine key is checked first and would always win
            if (combo.Keys.Contains(KeyHelper.NormalizeToVk(engineKey)))
            {
                Windows.ConfirmDialog.Show(Window.GetWindow(this)!, "Pick a different quick-open key",
                    combo.Keys.Count == 1 ? "It's the same key as the engine on / off key, which would always win."
                                          : $"{engineKey.ToUpperInvariant()} is the engine on / off key: pressing the combination would switch the engine too.", "OK", cancelText: null);
                return;
            }
            quickOpen = combo.Text;
        }
        if (!AccentTheme.TryParse(TxtAccent.Text, out _))
        {
            Windows.ConfirmDialog.Show(Window.GetWindow(this)!, "That accent colour isn't a colour",
                $"“{TxtAccent.Text.Trim()}” isn't a colour MacroMaster understands. Pick a swatch or type one like #ECE4D3.", "OK", cancelText: null);
            return;
        }

        // Everything is fine: only now change the settings, so nothing half-changed is left behind
        _settings.QuickOpenKey = quickOpen;
        _settings.EngineToggleKey = engineKey;

        // HUD / Overlay
        _settings.ShowHudOverlay = ChkShowOverlay.IsChecked == true;
        _settings.OverlayPosition = SelectedPosition(CmbHudPosition);
        _settings.OverlayCustomSpot = _hudSpot;
        if (int.TryParse(TxtHudDuration.Text, out int dur))
        {
            _settings.HudDurationMs = Math.Max(500, dur);
        }

        _settings.ShowModeIndicator = ChkModeIndicator.IsChecked == true;
        _settings.ModeIndicatorPosition = SelectedPosition(CmbIndicatorPosition);
        _settings.ModeIndicatorCustomSpot = _indicatorSpot;

        // Display
        _settings.AccentColor = AccentTheme.Current;
        _saved = true;
        if (CmbUiScale.SelectedItem is ComboBoxItem { Tag: int percent }) _settings.UiScalePercent = percent;

        // System
        _settings.StartWithWindows = ChkStartWithWindows.IsChecked == true;
        _settings.StartAsAdmin = ChkStartAsAdmin.IsChecked == true;
        _settings.AutoUpdate = ChkAutoUpdate.IsChecked == true;
        _settings.MinimizeToTray = ChkMinimizeToTray.IsChecked == true;
        _settings.CloseToTray = ChkCloseToTray.IsChecked == true;

        Finished?.Invoke(true);
    }
}
