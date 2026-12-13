using System.Windows;
using EventLens.App.Helpers;

namespace EventLens.App.Dialogs;

public partial class SavePresetDialog : Window
{
    public string PresetName => NameBox.Text.Trim();
    public string PresetDescription => DescBox.Text.Trim();

    public SavePresetDialog(string defaultName = "")
    {
        InitializeComponent();
        NameBox.Text = defaultName;
        Loaded += (_, _) =>
        {
            NativeWindowChrome.ApplyTitleBarTheme(this, ThemeManager.IsDark);
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            MessageBox.Show(this, "Please enter a name for this custom view.", "Save Custom View",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }
}
