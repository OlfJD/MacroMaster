using System.Windows;
using MacroMaster.Core.Models;

namespace MacroMaster.UI.Windows;

/// <summary>Creates a new profile, or edits the name and app of an existing one when constructed with it.</summary>
public partial class NewProfileDialog : Window
{
    private readonly MacroProfile? _existing;
    private readonly string _appBefore;

    public MacroProfile? CreatedProfile { get; private set; }

    public NewProfileDialog(MacroProfile? existing = null)
    {
        InitializeComponent();
        WindowHelper.Attach(this);
        UiScale.ApplyToDialog(this);
        _existing = existing;

        if (existing != null)
        {
            TxtHeader.Text = "Edit profile";
            Title = "Edit profile - MacroMaster";
            BtnCreate.Content = "Save";
            TxtProfileName.Text = existing.Name;
            if (existing.AppsText.Length > 0)
            {
                AppBox.App = existing.TargetProcesses[0];
                if (existing.TargetProcesses.Count > 1)
                    AppHint.Text = $"Works in {existing.AppsText}. Picking another app here replaces them all.";
            }
        }

        _appBefore = AppBox.App;

        Loaded += (_, _) =>
        {
            TxtProfileName.Focus();
            TxtProfileName.SelectAll();
        };
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void CreateBtn_Click(object sender, RoutedEventArgs e)
    {
        string name = TxtProfileName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "New profile";

        var apps = new List<string> { AppBox.App.Length == 0 ? "*" : AppBox.App };

        if (_existing != null)
        {
            _existing.Name = name;
            if (AppBox.App != _appBefore) _existing.TargetProcesses = apps; // otherwise a list of several apps stays
            CreatedProfile = _existing;
        }
        else
        {
            CreatedProfile = new MacroProfile
            {
                Name = name,
                IconKey = "gamepad-2",
                IsActive = true,
                TargetProcesses = apps
            };
        }

        DialogResult = true;
    }
}
