using System.Windows;

namespace MacroMaster.UI.Windows;

/// <summary>Asks for the name of a new macro, before the editor opens.</summary>
public partial class NewMacroDialog : Window
{
    /// <summary>What was typed, without spaces around it. Never empty once the dialog was confirmed.</summary>
    public string MacroName => TxtMacroName.Text.Trim();

    public NewMacroDialog()
    {
        InitializeComponent();
        WindowHelper.Attach(this);
        UiScale.ApplyToDialog(this);
        Loaded += (_, _) => TxtMacroName.Focus();
    }

    private void TxtMacroName_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => BtnContinue.IsEnabled = MacroName.Length > 0;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ContinueBtn_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
