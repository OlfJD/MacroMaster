using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;
using MacroMaster.UI.Editor;
using Brush = System.Windows.Media.Brush;

namespace MacroMaster.UI.Controls;

public partial class AppPicker : System.Windows.Controls.UserControl
{
    private string _app = string.Empty;
    private List<RunningApp> _apps = new();
    private bool _looked; // only then do we know what is running

    /// <summary>Raised when the user picks another app (not when the code sets one).</summary>
    public event EventHandler? AppChanged;

    public AppPicker()
    {
        InitializeComponent();
        ShowApp();
    }

    /// <summary>"destiny2.exe", or "" for any app.</summary>
    public string App
    {
        get => _app;
        set
        {
            string exe = (value ?? string.Empty).Trim().ToLowerInvariant();
            if (exe == "*") exe = string.Empty;
            if (exe.Length > 0 && !exe.EndsWith(".exe")) exe += ".exe";
            _app = exe;
            ShowApp();
        }
    }

    private void ShowApp()
    {
        var app = _app.Length == 0 ? null : _apps.FirstOrDefault(a => a.ExeName.Equals(_app, StringComparison.OrdinalIgnoreCase));
        AppPickerText.Text = _app.Length == 0 ? "Any app" : app?.DisplayName ?? _app;
        AppPickerText.Foreground = (Brush)FindResource(_app.Length == 0 ? "TextSecondaryBrush" : "TextPrimaryBrush");
        AppPickerSub.Text = _app.Length == 0 ? string.Empty
                          : app != null && app.DisplayName != _app ? _app
                          : app == null && _looked ? "Not running right now" : string.Empty;
        AppPickerSub.Visibility = AppPickerSub.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AppPickerImage.Source = app?.Icon;
        AppPickerImage.Visibility = app?.Icon != null ? Visibility.Visible : Visibility.Collapsed;
        AppPickerGlyph.Visibility = app?.Icon != null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(AppPickerBtn, $"App: {AppPickerText.Text}");
    }

    private void Pick(string exe)
    {
        AppPopup.IsOpen = false;
        string before = _app;
        App = exe;
        if (_app != before) AppChanged?.Invoke(this, EventArgs.Empty);
    }

    private async void AppPicker_Click(object sender, RoutedEventArgs e)
    {
        TxtAppSearch.Text = string.Empty;
        AppList.ItemsSource = null;
        AppListStatus.Text = "Looking for open apps…";
        AppListStatus.Visibility = Visibility.Visible;
        AppPopup.IsOpen = true;
        AppPickerBtn.Tag = "open";
        _ = Dispatcher.InvokeAsync(() => TxtAppSearch.Focus(), DispatcherPriority.Input);

        try
        {
            _apps = await Task.Run(RunningApps.List);
            _looked = true;
        }
        catch
        {
            _apps = new List<RunningApp>();
        }
        FilterApps();
        ShowApp(); // picks up the icon / window title of the current choice
    }

    private void AppPopup_Closed(object? sender, EventArgs e) => AppPickerBtn.Tag = null;

    private void FilterApps()
    {
        string q = TxtAppSearch.Text.Trim();
        var list = q.Length == 0 ? _apps
            : _apps.Where(a => a.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                               a.ExeName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        AppList.ItemsSource = list;
        AppList.SelectedItem = list.FirstOrDefault(a => a.ExeName.Equals(_app, StringComparison.OrdinalIgnoreCase));
        AppListStatus.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AppListStatus.Text = _apps.Count == 0 ? "No open apps found. Start your game first, or browse for its .exe." : "Nothing matches.";
    }

    private void TxtAppSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (AppPopup.IsOpen) FilterApps();
    }

    /// <summary>Esc closes only this popup, not the page or dialog behind it; arrows and Enter work from the search box.</summary>
    private void Panel_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            AppPopup.IsOpen = false;
            AppPickerBtn.Focus();
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Down or Key.Up or Key.Enter)) return;
        if (!TxtAppSearch.IsKeyboardFocusWithin && !AppList.IsKeyboardFocusWithin) return; // a button below the list
        e.Handled = true; // Enter must not press the dialog's default button either
        if (AppList.ItemsSource is not List<RunningApp> { Count: > 0 } list) return;

        int i = AppList.SelectedIndex;
        if (e.Key == Key.Enter)
        {
            Pick(((AppList.SelectedItem as RunningApp) ?? list[0]).ExeName);
            AppPickerBtn.Focus();
            return;
        }
        AppList.SelectedIndex = e.Key == Key.Down ? Math.Min(list.Count - 1, i + 1) : Math.Max(0, i - 1);
        AppList.ScrollIntoView(AppList.SelectedItem);
    }

    private void AppList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: RunningApp app }) Pick(app.ExeName);
    }

    private void AppAny_Click(object sender, RoutedEventArgs e) => Pick(string.Empty);

    private void AppBrowse_Click(object sender, RoutedEventArgs e)
    {
        AppPopup.IsOpen = false;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pick the game or app",
            Filter = "Programs (*.exe)|*.exe"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        string exe = System.IO.Path.GetFileName(dialog.FileName).ToLowerInvariant();
        if (!_apps.Any(a => a.ExeName == exe))
            _apps.Add(new RunningApp { ExeName = exe, Path = dialog.FileName, Icon = RunningApps.IconFor(dialog.FileName) });
        Pick(exe);
    }
}
