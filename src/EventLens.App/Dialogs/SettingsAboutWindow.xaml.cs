using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using EventLens.App.Helpers;
using EventLens.Core.Models;

namespace EventLens.App.Dialogs;

public partial class SettingsAboutWindow : Window
{
    private readonly AppSettings _workingSettings;
    private readonly string _dataDirectory;

    public AppSettings UpdatedSettings => _workingSettings;

    public SettingsAboutWindow(AppSettings currentSettings, string dataDirectory)
    {
        InitializeComponent();

        _dataDirectory = dataDirectory;
        _workingSettings = new AppSettings
        {
            IsDarkTheme = currentSettings.IsDarkTheme,
            DefaultMaxRecords = currentSettings.DefaultMaxRecords,
            DefaultTimeRange = currentSettings.DefaultTimeRange,
            AutoOpenInspectorOnClick = currentSettings.AutoOpenInspectorOnClick,
            BackgroundHydrateMessages = currentSettings.BackgroundHydrateMessages,
            IncludeSecurityInAllLogsWhenAdmin = currentSettings.IncludeSecurityInAllLogsWhenAdmin,
            RecentFiles = [.. currentSettings.RecentFiles]
        };

        Icon = NativeWindowChrome.CreateAppIcon();
        AboutLogoImage.Source = Icon;

        LoadIntoControls();

        Loaded += (_, _) => NativeWindowChrome.ApplyTitleBarTheme(this, ThemeManager.IsDark);
    }

    private void LoadIntoControls()
    {
        ThemeCombo.SelectedIndex = _workingSettings.IsDarkTheme ? 0 : 1;

        string targetTimeTag = _workingSettings.DefaultTimeRange.ToString();
        foreach (ComboBoxItem item in TimeRangeCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), targetTimeTag, StringComparison.Ordinal))
            {
                TimeRangeCombo.SelectedItem = item;
                break;
            }
        }
        if (TimeRangeCombo.SelectedItem is null)
        {
            TimeRangeCombo.SelectedIndex = 3; // 24h
        }

        string targetMaxTag = _workingSettings.DefaultMaxRecords.ToString();
        foreach (ComboBoxItem item in MaxRecordsCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), targetMaxTag, StringComparison.Ordinal))
            {
                MaxRecordsCombo.SelectedItem = item;
                break;
            }
        }
        if (MaxRecordsCombo.SelectedItem is null)
        {
            MaxRecordsCombo.SelectedIndex = 1; // 5000
        }

        AutoInspectorCheck.IsChecked = _workingSettings.AutoOpenInspectorOnClick;
        HydrateCheck.IsChecked = _workingSettings.BackgroundHydrateMessages;
        IncludeSecurityCheck.IsChecked = _workingSettings.IncludeSecurityInAllLogsWhenAdmin;
        DataDirText.Text = _dataDirectory;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (ThemeCombo.SelectedItem is ComboBoxItem themeItem)
        {
            _workingSettings.IsDarkTheme = string.Equals(themeItem.Tag?.ToString(), "Dark", StringComparison.Ordinal);
        }

        if (TimeRangeCombo.SelectedItem is ComboBoxItem timeItem &&
            Enum.TryParse<TimeRangePreset>(timeItem.Tag?.ToString(), out var parsedTime))
        {
            _workingSettings.DefaultTimeRange = parsedTime;
        }

        if (MaxRecordsCombo.SelectedItem is ComboBoxItem maxItem &&
            int.TryParse(maxItem.Tag?.ToString(), out int maxVal))
        {
            _workingSettings.DefaultMaxRecords = maxVal;
        }

        _workingSettings.AutoOpenInspectorOnClick = AutoInspectorCheck.IsChecked == true;
        _workingSettings.BackgroundHydrateMessages = HydrateCheck.IsChecked == true;
        _workingSettings.IncludeSecurityInAllLogsWhenAdmin = IncludeSecurityCheck.IsChecked == true;

        DialogResult = true;
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(_dataDirectory))
            {
                Directory.CreateDirectory(_dataDirectory);
            }
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = _dataDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore explorer launch errors.
        }
    }
}
