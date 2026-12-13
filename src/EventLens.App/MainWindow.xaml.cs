using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EventLens.App.Dialogs;
using EventLens.App.Helpers;
using EventLens.App.ViewModels;
using EventLens.Core.Models;
using EventLens.Core.Services;
using Microsoft.Win32;

namespace EventLens.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        var logService = new WindowsEventLogService();
        var userStore = new UserDataStore();
        _viewModel = new MainViewModel(logService, userStore, Dispatcher);
        DataContext = _viewModel;

        Icon = NativeWindowChrome.CreateAppIcon();
        BrandLogoImage.Source = Icon;
        ThemeManager.ApplyTheme(_viewModel.IsDarkTheme);

        _viewModel.ThemeChanged += () => XmlViewer.RefreshTheme();
        _viewModel.RequestOpenEvtxDialog += OnRequestOpenEvtx;
        _viewModel.RequestCustomTimeRange += OnRequestCustomTimeRange;
        _viewModel.RequestSavePresetDialog += OnRequestSavePreset;
        _viewModel.RequestOpenSettingsDialog += OnRequestOpenSettings;
        _viewModel.RequestExportFile += OnRequestExportFile;
        TimelineControl.RangeSelected += (startUtc, endUtc) => _viewModel.ApplyTimelineZoom(startUtc, endUtc);

        Loaded += async (_, _) =>
        {
            NativeWindowChrome.ApplyTitleBarTheme(this, _viewModel.IsDarkTheme);
            await _viewModel.InitializeAsync();
        };

        PreviewKeyDown += OnPreviewKeyDown;
        Closed += (_, _) => _viewModel.Dispose();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _viewModel.IsLiveTailing = !_viewModel.IsLiveTailing;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (_viewModel.IsXPathDrawerOpen)
            {
                _viewModel.IsXPathDrawerOpen = false;
                e.Handled = true;
            }
            else if (!string.IsNullOrEmpty(_viewModel.SearchText))
            {
                _viewModel.SearchText = string.Empty;
                e.Handled = true;
            }
            else if (_viewModel.IsInspectorVisible)
            {
                _viewModel.IsInspectorVisible = false;
                e.Handled = true;
            }
        }
    }

    private void OnEventRowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow row || row.DataContext is not EventRecordItem item)
        {
            return;
        }

        // Do not open inspector when user only clicks the inline bookmark star button
        if (IsInsideButton(e.OriginalSource as DependencyObject, row))
        {
            return;
        }

        _viewModel.OpenInspectorForEvent(item);
    }

    private void OnEventsGridPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && EventsGrid.SelectedItem is EventRecordItem item)
        {
            _viewModel.OpenInspectorForEvent(item);
            e.Handled = true;
        }
    }

    private static bool IsInsideButton(DependencyObject? source, DependencyObject stopAt)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, stopAt))
        {
            if (current is ButtonBase)
            {
                return true;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private void OnChannelTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ChannelNode node && node.Kind != ChannelNodeKind.Category)
        {
            _viewModel.SelectChannelNode(node);
        }
    }

    private void OnOpenedFileClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChannelNode node })
        {
            _viewModel.SelectChannelNode(node);
        }
    }

    private void OnExportDropdownClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.ContextMenu is not null)
        {
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            btn.ContextMenu.IsOpen = true;
        }
    }

    private void OnCommonQueriesDropdownClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.ContextMenu is not null)
        {
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            btn.ContextMenu.IsOpen = true;
        }
    }

    private void OnChannelCheckChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.UpdateCheckedChannelsCount();
    }

    private void OnRequestOpenSettings()
    {
        var dialog = new SettingsAboutWindow(_viewModel.CurrentSettings, _viewModel.DataDirectoryPath)
        {
            Owner = this
        };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.ApplyUpdatedSettings(dialog.UpdatedSettings);
        }
    }

    private void OnCopyFieldValueClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi &&
            mi.Parent is ContextMenu cm &&
            cm.PlacementTarget is DataGridRow { DataContext: EventDataField field })
        {
            try
            {
                Clipboard.SetText(field.Value);
            }
            catch
            {
                // Ignore clipboard contention.
            }
        }
    }

    private void OnRequestOpenEvtx()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open Windows Event Log (.evtx)",
            Filter = "Windows Event Log (*.evtx)|*.evtx|All files (*.*)|*.*",
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.OpenEvtxFiles(dialog.FileNames);
        }
    }

    private void OnRequestCustomTimeRange()
    {
        var dialog = new CustomTimeRangeDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.SetCustomTimeRange(dialog.StartLocal, dialog.EndLocal);
        }
    }

    private void OnRequestSavePreset()
    {
        var dialog = new SavePresetDialog(_viewModel.ActiveSourceTitle) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.SaveCurrentViewAsPreset(dialog.PresetName, dialog.PresetDescription);
        }
    }

    private async void OnRequestExportFile(string format)
    {
        (string filter, string ext) = format switch
        {
            "csv" => ("CSV File (*.csv)|*.csv", ".csv"),
            "json" => ("JSON File (*.json)|*.json", ".json"),
            _ => ("Windows Event Log (*.evtx)|*.evtx", ".evtx")
        };

        var dialog = new SaveFileDialog
        {
            Title = $"Export Events ({format.ToUpperInvariant()})",
            Filter = filter,
            DefaultExt = ext,
            FileName = $"EventLens_{DateTime.Now:yyyyMMdd_HHmmss}{ext}"
        };

        if (dialog.ShowDialog(this) == true)
        {
            await _viewModel.ExportToFileAsync(format, dialog.FileName);
        }
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Any(f => string.Equals(Path.GetExtension(f), ".evtx", StringComparison.OrdinalIgnoreCase)))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            var evtxFiles = files
                .Where(f => string.Equals(Path.GetExtension(f), ".evtx", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (evtxFiles.Count > 0)
            {
                _viewModel.OpenEvtxFiles(evtxFiles);
            }
        }
    }
}
