using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using EventLens.App.Helpers;
using EventLens.Core.Models;
using EventLens.Core.Queries;
using EventLens.Core.Services;

namespace EventLens.App.ViewModels;

public sealed class FilterChipItem
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required Action RemoveAction { get; init; }
    public ICommand RemoveCommand { get; }

    public FilterChipItem()
    {
        RemoveCommand = new RelayCommand(() => RemoveAction?.Invoke());
    }
}

public sealed record MaxRecordOption(string Label, int Count)
{
    public override string ToString() => Label;
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly WindowsEventLogService _logService;
    private readonly UserDataStore _userDataStore;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _searchDebounceTimer;

    private CancellationTokenSource? _queryCts;
    private CancellationTokenSource? _hydrateCts;
    private CancellationTokenSource? _detailCts;

    private List<EventRecordItem> _loadedEvents = [];
    private List<EventSourceTarget> _activeSources = [EventSourceTarget.FromChannel("System")];
    private EventFilterCriteria _criteria = new();
    private Dictionary<string, BookmarkEntry> _bookmarks = new(StringComparer.Ordinal);
    private AppSettings _settings = new();

    private DateTime? _timelineZoomStartUtc;
    private DateTime? _timelineZoomEndUtc;

    private string _activeSourceTitle = "System";
    private string _channelFilterText = string.Empty;
    private string _presetFilterText = string.Empty;
    private int _sidebarTabIndex;
    private int _totalChannelCount;
    private int _checkedChannelsCount;
    private string _searchText = string.Empty;
    private bool _useRegex;
    private bool _caseSensitive;
    private string? _regexError;
    private bool _isLoading;
    private bool _isHydrating;
    private bool _isLiveTailing;
    private bool _isLivePaused;
    private int _pausedBufferedCount;
    private bool _showElevationBanner;
    private string _elevationBannerText = string.Empty;
    private bool _isXPathDrawerOpen;
    private string _xPathEditorText = "*";
    private bool _isCustomXPathActive;
    private bool _isDarkTheme = true;
    private bool _isSidebarVisible = true;
    private bool _isInspectorVisible;
    private string _statusMessage = "Ready";
    private string _queryStatsText = "0 events";
    private string _warningBannerText = string.Empty;

    private EventRecordItem? _selectedEvent;
    private EventDetailModel? _selectedDetail;
    private bool _isDetailLoading;
    private string _bookmarkNoteDraft = string.Empty;

    private int _critCount;
    private int _errCount;
    private int _warnCount;
    private int _infoCount;
    private int _verbCount;
    private int _auditOkCount;
    private int _auditFailCount;

    private IReadOnlyList<TimelineBucket> _timelineBuckets = [];
    private MaxRecordOption _selectedMaxRecords;

    public MainViewModel(WindowsEventLogService logService, UserDataStore userDataStore, Dispatcher dispatcher)
    {
        _logService = logService;
        _userDataStore = userDataStore;
        _dispatcher = dispatcher;

        _settings = _userDataStore.LoadSettings();
        _bookmarks = _userDataStore.LoadBookmarks();
        _isDarkTheme = _settings.IsDarkTheme;
        _criteria.TimeRange = _settings.DefaultTimeRange;
        _criteria.MaxRecordsPerChannel = _settings.DefaultMaxRecords;

        MaxRecordOptions =
        [
            new MaxRecordOption("1,000 / log", 1000),
            new MaxRecordOption("5,000 / log", 5000),
            new MaxRecordOption("15,000 / log", 15000),
            new MaxRecordOption("50,000 / log", 50000),
            new MaxRecordOption("All events", 0)
        ];
        _selectedMaxRecords = MaxRecordOptions.FirstOrDefault(o => o.Count == _criteria.MaxRecordsPerChannel)
                              ?? MaxRecordOptions[1];

        _searchDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            _criteria.SearchText = _searchText;
            ApplyLocalFiltersAndRefreshViews();
        };

        _logService.LiveEventArrived += OnLiveEventArrived;
        _logService.LiveWatchWarning += OnLiveWatchWarning;

        InitializeCommands();
        LoadInitialMetadata();
    }

    public bool IsRunningAsAdministrator { get; } = PrivilegeHelper.IsRunningAsAdministrator();
    public string PrivilegeLabel => IsRunningAsAdministrator ? "Administrator" : "Standard User";

    public ObservableCollection<ChannelNode> ChannelRoots { get; } = [];
    public ObservableCollection<ChannelNode> OpenedFileNodes { get; } = [];
    public ObservableCollection<SavedViewPreset> Presets { get; } = [];
    public ObservableCollection<SavedViewPreset> FilteredPresets { get; } = [];
    public ObservableCollection<EventRecordItem> FilteredEvents { get; } = [];
    public ObservableCollection<FilterChipItem> ActiveFilterChips { get; } = [];
    public IReadOnlyList<MaxRecordOption> MaxRecordOptions { get; }

    public AppSettings CurrentSettings => _settings;
    public string DataDirectoryPath => _userDataStore.DataDirectoryPath;

    public bool IsChannelsTabSelected
    {
        get => _sidebarTabIndex == 0;
        set { if (value) { _sidebarTabIndex = 0; OnPropertyChanged(); OnPropertyChanged(nameof(IsQueriesTabSelected)); } }
    }

    public bool IsQueriesTabSelected
    {
        get => _sidebarTabIndex == 1;
        set { if (value) { _sidebarTabIndex = 1; OnPropertyChanged(); OnPropertyChanged(nameof(IsChannelsTabSelected)); } }
    }

    public string PresetFilterText
    {
        get => _presetFilterText;
        set
        {
            if (SetProperty(ref _presetFilterText, value))
            {
                RefreshFilteredPresets();
            }
        }
    }

    public int TotalChannelCount
    {
        get => _totalChannelCount;
        private set => SetProperty(ref _totalChannelCount, value);
    }

    public int CheckedChannelsCount
    {
        get => _checkedChannelsCount;
        private set => SetProperty(ref _checkedChannelsCount, value);
    }

    public IReadOnlyList<TimelineBucket> TimelineBuckets
    {
        get => _timelineBuckets;
        private set => SetProperty(ref _timelineBuckets, value);
    }

    public MaxRecordOption SelectedMaxRecords
    {
        get => _selectedMaxRecords;
        set
        {
            if (SetProperty(ref _selectedMaxRecords, value) && value is not null)
            {
                _criteria.MaxRecordsPerChannel = value.Count;
                _settings.DefaultMaxRecords = value.Count;
                _userDataStore.SaveSettings(_settings);
                _ = ExecuteQueryAsync();
            }
        }
    }

    public string ActiveSourceTitle
    {
        get => _activeSourceTitle;
        private set => SetProperty(ref _activeSourceTitle, value);
    }

    public string ChannelFilterText
    {
        get => _channelFilterText;
        set
        {
            if (SetProperty(ref _channelFilterText, value))
            {
                ChannelTreeBuilder.ApplyFilter(ChannelRoots, value);
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                _searchDebounceTimer.Stop();
                _searchDebounceTimer.Start();
            }
        }
    }

    public bool UseRegex
    {
        get => _useRegex;
        set
        {
            if (SetProperty(ref _useRegex, value))
            {
                _criteria.UseRegex = value;
                ApplyLocalFiltersAndRefreshViews();
            }
        }
    }

    public bool CaseSensitive
    {
        get => _caseSensitive;
        set
        {
            if (SetProperty(ref _caseSensitive, value))
            {
                _criteria.CaseSensitive = value;
                ApplyLocalFiltersAndRefreshViews();
            }
        }
    }

    public string? RegexError
    {
        get => _regexError;
        private set => SetProperty(ref _regexError, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public bool IsHydrating
    {
        get => _isHydrating;
        private set => SetProperty(ref _isHydrating, value);
    }

    public bool IsLiveTailing
    {
        get => _isLiveTailing;
        set
        {
            if (SetProperty(ref _isLiveTailing, value))
            {
                if (value)
                {
                    StartLiveTailing();
                }
                else
                {
                    StopLiveTailing();
                }
            }
        }
    }

    public bool IsLivePaused
    {
        get => _isLivePaused;
        set
        {
            if (SetProperty(ref _isLivePaused, value) && !value)
            {
                PausedBufferedCount = 0;
                ApplyLocalFiltersAndRefreshViews();
            }
        }
    }

    public int PausedBufferedCount
    {
        get => _pausedBufferedCount;
        private set => SetProperty(ref _pausedBufferedCount, value);
    }

    public bool ShowElevationBanner
    {
        get => _showElevationBanner;
        private set => SetProperty(ref _showElevationBanner, value);
    }

    public string ElevationBannerText
    {
        get => _elevationBannerText;
        private set => SetProperty(ref _elevationBannerText, value);
    }

    public bool IsXPathDrawerOpen
    {
        get => _isXPathDrawerOpen;
        set => SetProperty(ref _isXPathDrawerOpen, value);
    }

    public string XPathEditorText
    {
        get => _xPathEditorText;
        set => SetProperty(ref _xPathEditorText, value);
    }

    public bool IsCustomXPathActive
    {
        get => _isCustomXPathActive;
        private set => SetProperty(ref _isCustomXPathActive, value);
    }

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetProperty(ref _isDarkTheme, value))
            {
                ThemeManager.ApplyTheme(value);
                _settings.IsDarkTheme = value;
                _userDataStore.SaveSettings(_settings);
                ThemeChanged?.Invoke();
            }
        }
    }

    public bool IsSidebarVisible
    {
        get => _isSidebarVisible;
        set => SetProperty(ref _isSidebarVisible, value);
    }

    public bool IsInspectorVisible
    {
        get => _isInspectorVisible;
        set => SetProperty(ref _isInspectorVisible, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string QueryStatsText
    {
        get => _queryStatsText;
        private set => SetProperty(ref _queryStatsText, value);
    }

    public string WarningBannerText
    {
        get => _warningBannerText;
        private set => SetProperty(ref _warningBannerText, value);
    }

    public EventRecordItem? SelectedEvent
    {
        get => _selectedEvent;
        set
        {
            if (SetProperty(ref _selectedEvent, value))
            {
                _bookmarkNoteDraft = value?.BookmarkNote ?? string.Empty;
                OnPropertyChanged(nameof(BookmarkNoteDraft));
                _ = LoadSelectedDetailAsync(value);
            }
        }
    }

    public EventDetailModel? SelectedDetail
    {
        get => _selectedDetail;
        private set => SetProperty(ref _selectedDetail, value);
    }

    public bool IsDetailLoading
    {
        get => _isDetailLoading;
        private set => SetProperty(ref _isDetailLoading, value);
    }

    public string BookmarkNoteDraft
    {
        get => _bookmarkNoteDraft;
        set
        {
            if (SetProperty(ref _bookmarkNoteDraft, value) && SelectedEvent is not null)
            {
                SaveBookmarkNoteForSelected(value);
            }
        }
    }

    // Severity toggle properties bound to filter pills
    public bool FilterCritical
    {
        get => _criteria.EnabledSeverities.Contains(EventSeverity.Critical);
        set => ToggleSeverity(EventSeverity.Critical, value);
    }

    public bool FilterError
    {
        get => _criteria.EnabledSeverities.Contains(EventSeverity.Error);
        set => ToggleSeverity(EventSeverity.Error, value);
    }

    public bool FilterWarning
    {
        get => _criteria.EnabledSeverities.Contains(EventSeverity.Warning);
        set => ToggleSeverity(EventSeverity.Warning, value);
    }

    public bool FilterInformation
    {
        get => _criteria.EnabledSeverities.Contains(EventSeverity.Information);
        set => ToggleSeverity(EventSeverity.Information, value);
    }

    public bool FilterVerbose
    {
        get => _criteria.EnabledSeverities.Contains(EventSeverity.Verbose);
        set => ToggleSeverity(EventSeverity.Verbose, value);
    }

    public bool FilterAuditSuccess
    {
        get => _criteria.EnabledSeverities.Contains(EventSeverity.AuditSuccess);
        set => ToggleSeverity(EventSeverity.AuditSuccess, value);
    }

    public bool FilterAuditFailure
    {
        get => _criteria.EnabledSeverities.Contains(EventSeverity.AuditFailure);
        set => ToggleSeverity(EventSeverity.AuditFailure, value);
    }

    public bool BookmarkedOnly
    {
        get => _criteria.BookmarkedOnly;
        set
        {
            if (_criteria.BookmarkedOnly != value)
            {
                _criteria.BookmarkedOnly = value;
                OnPropertyChanged();
                RebuildFilterChips();
                ApplyLocalFiltersAndRefreshViews();
            }
        }
    }

    public int CritCount { get => _critCount; private set => SetProperty(ref _critCount, value); }
    public int ErrCount { get => _errCount; private set => SetProperty(ref _errCount, value); }
    public int WarnCount { get => _warnCount; private set => SetProperty(ref _warnCount, value); }
    public int InfoCount { get => _infoCount; private set => SetProperty(ref _infoCount, value); }
    public int VerbCount { get => _verbCount; private set => SetProperty(ref _verbCount, value); }
    public int AuditOkCount { get => _auditOkCount; private set => SetProperty(ref _auditOkCount, value); }
    public int AuditFailCount { get => _auditFailCount; private set => SetProperty(ref _auditFailCount, value); }

    // Time range radio bindings
    public bool IsTime15m { get => _criteria.TimeRange == TimeRangePreset.Last15Minutes; set { if (value) SetTimeRange(TimeRangePreset.Last15Minutes); } }
    public bool IsTime1h { get => _criteria.TimeRange == TimeRangePreset.Last1Hour; set { if (value) SetTimeRange(TimeRangePreset.Last1Hour); } }
    public bool IsTime6h { get => _criteria.TimeRange == TimeRangePreset.Last6Hours; set { if (value) SetTimeRange(TimeRangePreset.Last6Hours); } }
    public bool IsTime24h { get => _criteria.TimeRange == TimeRangePreset.Last24Hours; set { if (value) SetTimeRange(TimeRangePreset.Last24Hours); } }
    public bool IsTime7d { get => _criteria.TimeRange == TimeRangePreset.Last7Days; set { if (value) SetTimeRange(TimeRangePreset.Last7Days); } }
    public bool IsTimeAll { get => _criteria.TimeRange == TimeRangePreset.All; set { if (value) SetTimeRange(TimeRangePreset.All); } }
    public bool IsTimeCustom { get => _criteria.TimeRange == TimeRangePreset.Custom; set { if (value && _criteria.TimeRange != TimeRangePreset.Custom) RequestCustomTimeRange?.Invoke(); } }

    public event Action? ThemeChanged;
    public event Action? RequestCustomTimeRange;
    public event Action? RequestOpenEvtxDialog;
    public event Action? RequestSavePresetDialog;
    public event Action? RequestOpenSettingsDialog;
    public event Action<string>? RequestExportFile; // "csv" | "json" | "evtx"

    // Commands
    public ICommand RefreshCommand { get; private set; } = null!;
    public ICommand ClearSearchCommand { get; private set; } = null!;
    public ICommand MergeCoreLogsCommand { get; private set; } = null!;
    public ICommand LoadCheckedChannelsCommand { get; private set; } = null!;
    public ICommand ClearCheckedChannelsCommand { get; private set; } = null!;
    public ICommand SelectChannelQuickCommand { get; private set; } = null!;
    public ICommand OpenEvtxCommand { get; private set; } = null!;
    public ICommand ApplyPresetCommand { get; private set; } = null!;
    public ICommand ApplyPresetByIdCommand { get; private set; } = null!;
    public ICommand DeletePresetCommand { get; private set; } = null!;
    public ICommand SavePresetCommand { get; private set; } = null!;
    public ICommand OpenSettingsCommand { get; private set; } = null!;
    public ICommand ToggleThemeCommand { get; private set; } = null!;
    public ICommand RestartAsAdminCommand { get; private set; } = null!;
    public ICommand ToggleXPathDrawerCommand { get; private set; } = null!;
    public ICommand ApplyCustomXPathCommand { get; private set; } = null!;
    public ICommand ResetCustomXPathCommand { get; private set; } = null!;
    public ICommand ClearAllFiltersCommand { get; private set; } = null!;
    public ICommand IncludeEventIdCommand { get; private set; } = null!;
    public ICommand ExcludeEventIdCommand { get; private set; } = null!;
    public ICommand IncludeProviderCommand { get; private set; } = null!;
    public ICommand ExcludeProviderCommand { get; private set; } = null!;
    public ICommand FilterByFieldValueCommand { get; private set; } = null!;
    public ICommand ToggleBookmarkCommand { get; private set; } = null!;
    public ICommand ExportCsvCommand { get; private set; } = null!;
    public ICommand ExportJsonCommand { get; private set; } = null!;
    public ICommand ExportEvtxCommand { get; private set; } = null!;
    public ICommand ToggleSortDirectionCommand { get; private set; } = null!;
    public ICommand CopySummaryCommand { get; private set; } = null!;
    public ICommand CopyXmlCommand { get; private set; } = null!;
    public ICommand CopyJsonCommand { get; private set; } = null!;
    public ICommand CopyMessageCommand { get; private set; } = null!;
    public ICommand CopyXPathCommand { get; private set; } = null!;
    public ICommand RemoveOpenedFileCommand { get; private set; } = null!;
    public ICommand DismissWarningCommand { get; private set; } = null!;
    public ICommand CloseInspectorCommand { get; private set; } = null!;

    private void InitializeCommands()
    {
        RefreshCommand = new AsyncRelayCommand(ExecuteQueryAsync);
        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
        MergeCoreLogsCommand = new RelayCommand(SelectMergedCoreLogs);
        LoadCheckedChannelsCommand = new RelayCommand(LoadCheckedChannels, () => CheckedChannelsCount > 0);
        ClearCheckedChannelsCommand = new RelayCommand(() =>
        {
            ChannelTreeBuilder.ClearAllChecked(ChannelRoots);
            UpdateCheckedChannelsCount();
        }, () => CheckedChannelsCount > 0);
        SelectChannelQuickCommand = new RelayCommand(p =>
        {
            if (p is string ch) SelectSingleChannel(ch);
        });
        OpenEvtxCommand = new RelayCommand(() => RequestOpenEvtxDialog?.Invoke());
        ApplyPresetCommand = new RelayCommand(p =>
        {
            if (p is SavedViewPreset preset) ApplyPreset(preset);
        });
        ApplyPresetByIdCommand = new RelayCommand(p =>
        {
            if (p is string id)
            {
                var found = Presets.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                if (found is not null) ApplyPreset(found);
            }
        });
        DeletePresetCommand = new RelayCommand(p =>
        {
            if (p is SavedViewPreset preset && !preset.IsBuiltIn)
            {
                Presets.Remove(preset);
                _userDataStore.SaveUserPresets(Presets);
                RefreshFilteredPresets();
                StatusMessage = $"Deleted view '{preset.Name}'.";
            }
        });
        SavePresetCommand = new RelayCommand(() => RequestSavePresetDialog?.Invoke());
        OpenSettingsCommand = new RelayCommand(() => RequestOpenSettingsDialog?.Invoke());
        ToggleThemeCommand = new RelayCommand(() => IsDarkTheme = !IsDarkTheme);
        RestartAsAdminCommand = new RelayCommand(() =>
        {
            if (PrivilegeHelper.TryRelaunchAsAdministrator())
            {
                Application.Current?.Shutdown();
            }
            else
            {
                StatusMessage = "Elevation cancelled.";
            }
        });
        ToggleXPathDrawerCommand = new RelayCommand(() => IsXPathDrawerOpen = !IsXPathDrawerOpen);
        ApplyCustomXPathCommand = new RelayCommand(() =>
        {
            _criteria.CustomXPath = string.IsNullOrWhiteSpace(XPathEditorText) ? "*" : XPathEditorText.Trim();
            IsCustomXPathActive = true;
            RebuildFilterChips();
            _ = ExecuteQueryAsync();
        });
        ResetCustomXPathCommand = new RelayCommand(() =>
        {
            _criteria.CustomXPath = null;
            IsCustomXPathActive = false;
            UpdateXPathPreview();
            RebuildFilterChips();
            _ = ExecuteQueryAsync();
        });
        ClearAllFiltersCommand = new RelayCommand(ClearAllFilters);

        IncludeEventIdCommand = new RelayCommand(p =>
        {
            if (p is EventRecordItem item)
            {
                _criteria.ExcludedEventIds.Remove(item.EventId);
                _criteria.IncludedEventIds.Add(item.EventId);
                OnFilterConstraintsChanged(requery: true);
            }
        });
        ExcludeEventIdCommand = new RelayCommand(p =>
        {
            if (p is EventRecordItem item)
            {
                _criteria.IncludedEventIds.Remove(item.EventId);
                _criteria.ExcludedEventIds.Add(item.EventId);
                OnFilterConstraintsChanged(requery: false);
            }
        });
        IncludeProviderCommand = new RelayCommand(p =>
        {
            if (p is EventRecordItem item)
            {
                _criteria.ExcludedProviders.Remove(item.ProviderName);
                _criteria.IncludedProviders.Add(item.ProviderName);
                OnFilterConstraintsChanged(requery: true);
            }
        });
        ExcludeProviderCommand = new RelayCommand(p =>
        {
            if (p is EventRecordItem item)
            {
                _criteria.IncludedProviders.Remove(item.ProviderName);
                _criteria.ExcludedProviders.Add(item.ProviderName);
                OnFilterConstraintsChanged(requery: false);
            }
        });
        FilterByFieldValueCommand = new RelayCommand(p =>
        {
            if (p is EventDataField field && !string.IsNullOrWhiteSpace(field.Value))
            {
                _criteria.FieldFilterKey = field.Name;
                _criteria.FieldFilterValue = field.Value;
                OnFilterConstraintsChanged(requery: false);
            }
        });
        ToggleBookmarkCommand = new RelayCommand(p =>
        {
            var target = p as EventRecordItem ?? SelectedEvent;
            if (target is not null)
            {
                ToggleBookmark(target);
            }
        });
        ExportCsvCommand = new RelayCommand(() => RequestExportFile?.Invoke("csv"), () => FilteredEvents.Count > 0);
        ExportJsonCommand = new RelayCommand(() => RequestExportFile?.Invoke("json"), () => FilteredEvents.Count > 0);
        ExportEvtxCommand = new RelayCommand(() => RequestExportFile?.Invoke("evtx"), () => _activeSources.Count == 1);
        ToggleSortDirectionCommand = new RelayCommand(() =>
        {
            _criteria.SortDescending = !_criteria.SortDescending;
            _ = ExecuteQueryAsync();
        });
        CopySummaryCommand = new RelayCommand(p => CopyText((p as EventRecordItem ?? SelectedEvent)?.SummaryMessage));
        CopyMessageCommand = new RelayCommand(() => CopyText(SelectedDetail?.FormattedMessage ?? SelectedEvent?.SummaryMessage));
        CopyXmlCommand = new RelayCommand(() => CopyText(SelectedDetail?.PrettyXml));
        CopyJsonCommand = new RelayCommand(() => CopyText(SelectedDetail?.PrettyJson));
        CopyXPathCommand = new RelayCommand(() => CopyText(XPathEditorText));
        RemoveOpenedFileCommand = new RelayCommand(p =>
        {
            if (p is ChannelNode node)
            {
                OpenedFileNodes.Remove(node);
                if (_activeSources.Any(s => s.IsFile && s.Identifier.Equals(node.FullPath, StringComparison.OrdinalIgnoreCase)))
                {
                    SelectSingleChannel("System");
                }
            }
        });
        DismissWarningCommand = new RelayCommand(() => WarningBannerText = string.Empty);
        CloseInspectorCommand = new RelayCommand(() => IsInspectorVisible = false);
    }

    public void OpenInspectorForEvent(EventRecordItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (!ReferenceEquals(SelectedEvent, item))
        {
            SelectedEvent = item;
        }

        if (_settings.AutoOpenInspectorOnClick)
        {
            IsInspectorVisible = true;
        }
    }

    public void UpdateCheckedChannelsCount()
    {
        CheckedChannelsCount = ChannelTreeBuilder.GetCheckedChannels(ChannelRoots).Count;
        RelayCommand.RaiseCanExecuteChanged();
    }

    public void LoadCheckedChannels()
    {
        var checkedNodes = ChannelTreeBuilder.GetCheckedChannels(ChannelRoots);
        if (checkedNodes.Count == 0)
        {
            return;
        }

        _activeSources = checkedNodes
            .Select(n => EventSourceTarget.FromChannel(n.FullPath))
            .ToList();

        ActiveSourceTitle = checkedNodes.Count == 1
            ? checkedNodes[0].FullPath
            : $"{checkedNodes.Count} Channels (Merged)";

        if (IsLiveTailing)
        {
            StartLiveTailing();
        }
        _ = ExecuteQueryAsync();
    }

    public void ApplyUpdatedSettings(AppSettings updated)
    {
        _settings = updated;
        _userDataStore.SaveSettings(_settings);

        if (IsDarkTheme != updated.IsDarkTheme)
        {
            IsDarkTheme = updated.IsDarkTheme;
        }

        var matchMax = MaxRecordOptions.FirstOrDefault(o => o.Count == updated.DefaultMaxRecords);
        if (matchMax is not null && !Equals(_selectedMaxRecords, matchMax))
        {
            _selectedMaxRecords = matchMax;
            _criteria.MaxRecordsPerChannel = matchMax.Count;
            OnPropertyChanged(nameof(SelectedMaxRecords));
        }

        StatusMessage = "Settings saved.";
    }

    private void RefreshFilteredPresets()
    {
        FilteredPresets.Clear();
        string q = _presetFilterText.Trim();
        foreach (var preset in Presets)
        {
            if (string.IsNullOrEmpty(q) ||
                preset.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                preset.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                preset.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredPresets.Add(preset);
            }
        }
    }

    private void LoadInitialMetadata()
    {
        Presets.Clear();
        foreach (var preset in _userDataStore.LoadPresets())
        {
            Presets.Add(preset);
        }
        RefreshFilteredPresets();

        // Load channels asynchronously so startup window paints immediately
        _ = Task.Run(() =>
        {
            var names = _logService.GetAvailableChannelNames();
            var tree = ChannelTreeBuilder.BuildTree(names);
            _dispatcher.Invoke(() =>
            {
                TotalChannelCount = names.Count;
                ChannelRoots.Clear();
                foreach (var root in tree)
                {
                    ChannelRoots.Add(root);
                }
            });
        });

        UpdateXPathPreview();
    }

    public Task InitializeAsync() => ExecuteQueryAsync();

    public void SelectChannelNode(ChannelNode? node)
    {
        if (node is null || node.Kind == ChannelNodeKind.Category)
        {
            return;
        }

        if (node.IsFileSource)
        {
            _activeSources = [EventSourceTarget.FromFile(node.FullPath)];
            ActiveSourceTitle = node.Name;
        }
        else
        {
            _activeSources = [EventSourceTarget.FromChannel(node.FullPath)];
            ActiveSourceTitle = node.FullPath;
        }

        if (IsLiveTailing)
        {
            StartLiveTailing();
        }

        _ = ExecuteQueryAsync();
    }

    public void SelectSingleChannel(string channelName)
    {
        _activeSources = [EventSourceTarget.FromChannel(channelName)];
        ActiveSourceTitle = channelName;
        if (IsLiveTailing)
        {
            StartLiveTailing();
        }
        _ = ExecuteQueryAsync();
    }

    public void SelectMergedCoreLogs()
    {
        var channels = new List<EventSourceTarget>
        {
            EventSourceTarget.FromChannel("Application"),
            EventSourceTarget.FromChannel("System"),
            EventSourceTarget.FromChannel("Setup"),
            EventSourceTarget.FromChannel("ForwardedEvents")
        };

        if (IsRunningAsAdministrator && _settings.IncludeSecurityInAllLogsWhenAdmin)
        {
            channels.Insert(1, EventSourceTarget.FromChannel("Security"));
            ActiveSourceTitle = "All Windows Logs (App + Security + System + Setup)";
        }
        else if (!IsRunningAsAdministrator)
        {
            // Attempt Security too so Elevation Banner prompts cleanly if user wants Security included
            channels.Insert(1, EventSourceTarget.FromChannel("Security"));
            ActiveSourceTitle = "All Windows Logs (Unified)";
        }
        else
        {
            ActiveSourceTitle = "Core Windows Logs (App + System + Setup)";
        }

        _activeSources = channels;
        if (IsLiveTailing)
        {
            StartLiveTailing();
        }
        _ = ExecuteQueryAsync();
    }

    public void OpenEvtxFiles(IEnumerable<string> paths)
    {
        var validPaths = paths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (validPaths.Count == 0)
        {
            return;
        }

        foreach (string path in validPaths)
        {
            if (!OpenedFileNodes.Any(n => n.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase)))
            {
                OpenedFileNodes.Add(new ChannelNode
                {
                    Name = Path.GetFileName(path),
                    FullPath = path,
                    Kind = ChannelNodeKind.File
                });
            }
        }

        _activeSources = validPaths.Select(EventSourceTarget.FromFile).ToList();
        ActiveSourceTitle = validPaths.Count == 1
            ? Path.GetFileName(validPaths[0])
            : $"{validPaths.Count} .evtx files (merged)";

        // Offline logs often span older dates, so switch to All time automatically for .evtx
        _criteria.TimeRange = TimeRangePreset.All;
        NotifyTimeRangeChanged();
        IsLiveTailing = false;
        _ = ExecuteQueryAsync();
    }

    public void ApplyPreset(SavedViewPreset preset)
    {
        if (preset.Channels.Count > 0)
        {
            _activeSources = preset.Channels.Select(EventSourceTarget.FromChannel).ToList();
            ActiveSourceTitle = preset.Name;
        }

        _criteria.EnabledSeverities.Clear();
        if (preset.Severities.Count > 0)
        {
            foreach (var sev in preset.Severities)
            {
                _criteria.EnabledSeverities.Add(sev);
            }
        }
        else
        {
            foreach (EventSeverity sev in Enum.GetValues<EventSeverity>())
            {
                _criteria.EnabledSeverities.Add(sev);
            }
        }

        _criteria.TimeRange = preset.TimeRange;
        _criteria.CustomStartUtc = null;
        _criteria.CustomEndUtc = null;
        _timelineZoomStartUtc = null;
        _timelineZoomEndUtc = null;

        _searchText = preset.SearchText;
        _criteria.SearchText = preset.SearchText;
        _useRegex = preset.UseRegex;
        _criteria.UseRegex = preset.UseRegex;

        _criteria.IncludedEventIds.Clear();
        foreach (int id in preset.IncludedEventIds) _criteria.IncludedEventIds.Add(id);
        _criteria.ExcludedEventIds.Clear();
        foreach (int id in preset.ExcludedEventIds) _criteria.ExcludedEventIds.Add(id);

        _criteria.IncludedProviders.Clear();
        foreach (string p in preset.IncludedProviders) _criteria.IncludedProviders.Add(p);
        _criteria.ExcludedProviders.Clear();
        foreach (string p in preset.ExcludedProviders) _criteria.ExcludedProviders.Add(p);

        _criteria.CustomXPath = preset.CustomXPath;
        IsCustomXPathActive = !string.IsNullOrWhiteSpace(preset.CustomXPath);

        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(UseRegex));
        NotifySeverityProperties();
        NotifyTimeRangeChanged();
        UpdateXPathPreview();
        RebuildFilterChips();

        if (IsLiveTailing)
        {
            StartLiveTailing();
        }

        _ = ExecuteQueryAsync();
    }

    public void SaveCurrentViewAsPreset(string name, string description)
    {
        var preset = new SavedViewPreset
        {
            Name = name.Trim(),
            Description = description.Trim(),
            Channels = _activeSources.Where(s => !s.IsFile).Select(s => s.Identifier).ToList(),
            Severities = [.. _criteria.EnabledSeverities],
            TimeRange = _criteria.TimeRange,
            SearchText = _criteria.SearchText,
            UseRegex = _criteria.UseRegex,
            IncludedEventIds = [.. _criteria.IncludedEventIds],
            ExcludedEventIds = [.. _criteria.ExcludedEventIds],
            IncludedProviders = [.. _criteria.IncludedProviders],
            ExcludedProviders = [.. _criteria.ExcludedProviders],
            CustomXPath = _criteria.CustomXPath,
            IsBuiltIn = false
        };

        Presets.Add(preset);
        _userDataStore.SaveUserPresets(Presets);
        RefreshFilteredPresets();
        StatusMessage = $"Saved custom view '{preset.Name}'.";
    }

    public void SetCustomTimeRange(DateTime startLocal, DateTime endLocal)
    {
        _criteria.TimeRange = TimeRangePreset.Custom;
        _criteria.CustomStartUtc = startLocal.ToUniversalTime();
        _criteria.CustomEndUtc = endLocal.ToUniversalTime();
        _timelineZoomStartUtc = null;
        _timelineZoomEndUtc = null;
        NotifyTimeRangeChanged();
        UpdateXPathPreview();
        RebuildFilterChips();
        _ = ExecuteQueryAsync();
    }

    public void ApplyTimelineZoom(DateTime startUtc, DateTime endUtc)
    {
        _timelineZoomStartUtc = startUtc;
        _timelineZoomEndUtc = endUtc;
        RebuildFilterChips();
        ApplyLocalFiltersAndRefreshViews();
    }

    public async Task ExportToFileAsync(string format, string destinationPath)
    {
        try
        {
            IsLoading = true;
            StatusMessage = $"Exporting {FilteredEvents.Count:N0} events to {Path.GetFileName(destinationPath)}...";
            if (format == "csv")
            {
                await EventExportService.ExportCsvAsync(FilteredEvents.ToList(), destinationPath);
            }
            else if (format == "json")
            {
                await EventExportService.ExportJsonAsync(FilteredEvents.ToList(), destinationPath);
            }
            else if (format == "evtx" && _activeSources.Count == 1)
            {
                string xpath = XPathQueryBuilder.Build(_criteria);
                await _logService.ExportEvtxAsync(_activeSources[0], xpath, destinationPath, CancellationToken.None);
            }
            StatusMessage = $"Exported successfully to {destinationPath}";
        }
        catch (Exception ex)
        {
            WarningBannerText = $"Export failed: {ex.Message}";
            StatusMessage = "Export failed.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void SetTimeRange(TimeRangePreset preset)
    {
        _criteria.TimeRange = preset;
        if (preset != TimeRangePreset.Custom)
        {
            _criteria.CustomStartUtc = null;
            _criteria.CustomEndUtc = null;
        }
        _timelineZoomStartUtc = null;
        _timelineZoomEndUtc = null;
        NotifyTimeRangeChanged();
        UpdateXPathPreview();
        RebuildFilterChips();
        _ = ExecuteQueryAsync();
    }

    private void ToggleSeverity(EventSeverity severity, bool enabled)
    {
        if (enabled)
        {
            _criteria.EnabledSeverities.Add(severity);
        }
        else
        {
            _criteria.EnabledSeverities.Remove(severity);
        }

        NotifySeverityProperties();
        UpdateXPathPreview();
        ApplyLocalFiltersAndRefreshViews();
    }

    private void OnFilterConstraintsChanged(bool requery)
    {
        UpdateXPathPreview();
        RebuildFilterChips();
        if (requery)
        {
            _ = ExecuteQueryAsync();
        }
        else
        {
            ApplyLocalFiltersAndRefreshViews();
        }
    }

    private void ClearAllFilters()
    {
        foreach (EventSeverity sev in Enum.GetValues<EventSeverity>())
        {
            _criteria.EnabledSeverities.Add(sev);
        }

        _criteria.IncludedEventIds.Clear();
        _criteria.ExcludedEventIds.Clear();
        _criteria.IncludedProviders.Clear();
        _criteria.ExcludedProviders.Clear();
        _criteria.FieldFilterKey = null;
        _criteria.FieldFilterValue = null;
        _criteria.BookmarkedOnly = false;
        _criteria.CustomXPath = null;
        _timelineZoomStartUtc = null;
        _timelineZoomEndUtc = null;
        IsCustomXPathActive = false;
        _searchText = string.Empty;
        _criteria.SearchText = string.Empty;

        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(BookmarkedOnly));
        NotifySeverityProperties();
        UpdateXPathPreview();
        RebuildFilterChips();
        _ = ExecuteQueryAsync();
    }

    public async Task ExecuteQueryAsync()
    {
        _queryCts?.Cancel();
        _hydrateCts?.Cancel();

        var cts = new CancellationTokenSource();
        _queryCts = cts;

        IsLoading = true;
        ShowElevationBanner = false;
        WarningBannerText = string.Empty;
        StatusMessage = $"Querying {ActiveSourceTitle}...";
        UpdateXPathPreview();

        try
        {
            // When user wants to filter by Severity pills locally without re-querying every click,
            // query with all severities when TimeRange != All, OR build query without overly restrictive Level
            // so toggling Warning/Error pills in the toolbar reacts instantaneously without losing hidden rows!
            var queryCriteria = _criteria.Clone();
            if (string.IsNullOrWhiteSpace(queryCriteria.CustomXPath))
            {
                foreach (EventSeverity sev in Enum.GetValues<EventSeverity>())
                {
                    queryCriteria.EnabledSeverities.Add(sev);
                }
            }

            var result = await _logService.QueryAsync(_activeSources, queryCriteria, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            foreach (var item in result.Events)
            {
                if (_bookmarks.TryGetValue(item.UniqueKey, out var bm))
                {
                    item.IsBookmarked = true;
                    item.BookmarkNote = bm.Note;
                }
            }

            _loadedEvents = result.Events.ToList();

            if (result.RequiresElevation)
            {
                ShowElevationBanner = true;
                ElevationBannerText = "Administrator privileges are required to inspect protected logs such as Security.";
            }

            if (result.Warnings.Count > 0 && !result.RequiresElevation)
            {
                WarningBannerText = string.Join("  •  ", result.Warnings.Distinct());
            }

            ApplyLocalFiltersAndRefreshViews();
            StatusMessage = $"Loaded {_loadedEvents.Count:N0} events in {result.Elapsed.TotalMilliseconds:F0} ms";

            if (_settings.BackgroundHydrateMessages)
            {
                StartBackgroundHydration();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer query.
        }
        catch (Exception ex)
        {
            WarningBannerText = $"Query error: {ex.Message}";
            StatusMessage = "Query failed.";
        }
        finally
        {
            if (ReferenceEquals(_queryCts, cts))
            {
                IsLoading = false;
            }
        }
    }

    private void StartBackgroundHydration()
    {
        _hydrateCts?.Cancel();
        var cts = new CancellationTokenSource();
        _hydrateCts = cts;
        IsHydrating = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await _logService.HydrateSummariesAsync(_loadedEvents, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Expected when user switches channels.
            }
            finally
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    if (ReferenceEquals(_hydrateCts, cts))
                    {
                        IsHydrating = false;
                    }
                });
            }
        }, cts.Token);
    }

    private void ApplyLocalFiltersAndRefreshViews()
    {
        // Compute severity badge counts across loaded events with non-severity filters applied
        var baseCriteria = _criteria.Clone();
        foreach (EventSeverity sev in Enum.GetValues<EventSeverity>())
        {
            baseCriteria.EnabledSeverities.Add(sev);
        }

        var baseRes = EventFilterEngine.Apply(_loadedEvents, baseCriteria, _timelineZoomStartUtc, _timelineZoomEndUtc);
        UpdateSeverityCounts(baseRes.FilteredEvents);

        var filteredRes = EventFilterEngine.Apply(_loadedEvents, _criteria, _timelineZoomStartUtc, _timelineZoomEndUtc);
        RegexError = filteredRes.RegexError;

        string? previousKey = SelectedEvent?.UniqueKey;

        FilteredEvents.Clear();
        foreach (var item in filteredRes.FilteredEvents)
        {
            FilteredEvents.Add(item);
        }

        TimelineBuckets = TimelineAggregator.BuildBuckets(filteredRes.FilteredEvents, bucketCount: 56);
        QueryStatsText = $"Showing {FilteredEvents.Count:N0} of {_loadedEvents.Count:N0} loaded";

        if (FilteredEvents.Count > 0)
        {
            var restore = previousKey is not null
                ? FilteredEvents.FirstOrDefault(e => e.UniqueKey == previousKey)
                : null;
            SelectedEvent = restore ?? FilteredEvents[0];
        }
        else
        {
            SelectedEvent = null;
        }
    }

    private void UpdateSeverityCounts(IReadOnlyList<EventRecordItem> items)
    {
        int crit = 0, err = 0, warn = 0, info = 0, verb = 0, aOk = 0, aFail = 0;
        foreach (var item in items)
        {
            switch (item.Severity)
            {
                case EventSeverity.Critical: crit++; break;
                case EventSeverity.Error: err++; break;
                case EventSeverity.Warning: warn++; break;
                case EventSeverity.Information: info++; break;
                case EventSeverity.Verbose: verb++; break;
                case EventSeverity.AuditSuccess: aOk++; break;
                case EventSeverity.AuditFailure: aFail++; break;
            }
        }

        CritCount = crit;
        ErrCount = err;
        WarnCount = warn;
        InfoCount = info;
        VerbCount = verb;
        AuditOkCount = aOk;
        AuditFailCount = aFail;
    }

    private async Task LoadSelectedDetailAsync(EventRecordItem? item)
    {
        _detailCts?.Cancel();
        if (item is null)
        {
            SelectedDetail = null;
            return;
        }

        var cts = new CancellationTokenSource();
        _detailCts = cts;
        IsDetailLoading = true;

        try
        {
            var detail = await _logService.LoadEventDetailAsync(item, cts.Token);
            if (!cts.IsCancellationRequested && ReferenceEquals(SelectedEvent, item))
            {
                SelectedDetail = detail;
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore when selection moved quickly.
        }
        finally
        {
            if (ReferenceEquals(_detailCts, cts))
            {
                IsDetailLoading = false;
            }
        }
    }

    private void StartLiveTailing()
    {
        var liveChannels = _activeSources.Where(s => !s.IsFile).ToList();
        if (liveChannels.Count == 0)
        {
            _isLiveTailing = false;
            OnPropertyChanged(nameof(IsLiveTailing));
            StatusMessage = "Live Tail is only supported on live Windows Event channels (not static .evtx files).";
            return;
        }

        IsLivePaused = false;
        PausedBufferedCount = 0;
        _logService.StartLiveWatch(liveChannels, "*");
        StatusMessage = $"Live Tail active on {string.Join(", ", liveChannels.Select(c => c.DisplayName))}";
    }

    private void StopLiveTailing()
    {
        _logService.StopLiveWatch();
        IsLivePaused = false;
        PausedBufferedCount = 0;
        StatusMessage = "Live Tail stopped.";
    }

    private void OnLiveEventArrived(EventRecordItem item)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (!IsLiveTailing)
            {
                return;
            }

            if (_bookmarks.TryGetValue(item.UniqueKey, out var bm))
            {
                item.IsBookmarked = true;
                item.BookmarkNote = bm.Note;
            }

            _loadedEvents.Insert(0, item);
            if (_loadedEvents.Count > 50_000)
            {
                _loadedEvents.RemoveAt(_loadedEvents.Count - 1);
            }

            if (IsLivePaused)
            {
                PausedBufferedCount++;
                return;
            }

            var check = EventFilterEngine.Apply([item], _criteria, _timelineZoomStartUtc, _timelineZoomEndUtc);
            if (check.FilteredEvents.Count > 0)
            {
                if (_criteria.SortDescending)
                {
                    FilteredEvents.Insert(0, item);
                }
                else
                {
                    FilteredEvents.Add(item);
                }
            }

            var baseCriteria = _criteria.Clone();
            foreach (EventSeverity sev in Enum.GetValues<EventSeverity>()) baseCriteria.EnabledSeverities.Add(sev);
            UpdateSeverityCounts(EventFilterEngine.Apply(_loadedEvents, baseCriteria, _timelineZoomStartUtc, _timelineZoomEndUtc).FilteredEvents);
            QueryStatsText = $"Showing {FilteredEvents.Count:N0} of {_loadedEvents.Count:N0} loaded (Live)";
            TimelineBuckets = TimelineAggregator.BuildBuckets(FilteredEvents.ToList(), 56);
        });
    }

    private void OnLiveWatchWarning(string warning)
    {
        _dispatcher.BeginInvoke(() => WarningBannerText = warning);
    }

    private void ToggleBookmark(EventRecordItem item)
    {
        item.IsBookmarked = !item.IsBookmarked;
        if (item.IsBookmarked)
        {
            _bookmarks[item.UniqueKey] = new BookmarkEntry
            {
                UniqueKey = item.UniqueKey,
                SourceIdentifier = item.SourceIdentifier,
                RecordId = item.RecordId,
                Channel = item.Channel,
                EventId = item.EventId,
                ProviderName = item.ProviderName,
                TimeCreatedUtc = item.TimeCreatedUtc,
                Note = item.BookmarkNote ?? string.Empty
            };
        }
        else
        {
            item.BookmarkNote = null;
            _bookmarks.Remove(item.UniqueKey);
            if (ReferenceEquals(SelectedEvent, item))
            {
                _bookmarkNoteDraft = string.Empty;
                OnPropertyChanged(nameof(BookmarkNoteDraft));
            }
        }

        _userDataStore.SaveBookmarks(_bookmarks.Values);
        if (_criteria.BookmarkedOnly)
        {
            ApplyLocalFiltersAndRefreshViews();
        }
    }

    private void SaveBookmarkNoteForSelected(string note)
    {
        if (SelectedEvent is null)
        {
            return;
        }

        SelectedEvent.BookmarkNote = note;
        if (!SelectedEvent.IsBookmarked && !string.IsNullOrWhiteSpace(note))
        {
            SelectedEvent.IsBookmarked = true;
        }

        if (SelectedEvent.IsBookmarked)
        {
            _bookmarks[SelectedEvent.UniqueKey] = new BookmarkEntry
            {
                UniqueKey = SelectedEvent.UniqueKey,
                SourceIdentifier = SelectedEvent.SourceIdentifier,
                RecordId = SelectedEvent.RecordId,
                Channel = SelectedEvent.Channel,
                EventId = SelectedEvent.EventId,
                ProviderName = SelectedEvent.ProviderName,
                TimeCreatedUtc = SelectedEvent.TimeCreatedUtc,
                Note = note
            };
            _userDataStore.SaveBookmarks(_bookmarks.Values);
        }
    }

    private void RebuildFilterChips()
    {
        ActiveFilterChips.Clear();

        foreach (int id in _criteria.IncludedEventIds.OrderBy(x => x))
        {
            int captured = id;
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = $"inc-id-{captured}",
                Label = $"EventID = {captured}",
                RemoveAction = () =>
                {
                    _criteria.IncludedEventIds.Remove(captured);
                    OnFilterConstraintsChanged(requery: true);
                }
            });
        }

        foreach (int id in _criteria.ExcludedEventIds.OrderBy(x => x))
        {
            int captured = id;
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = $"exc-id-{captured}",
                Label = $"Exclude ID {captured}",
                RemoveAction = () =>
                {
                    _criteria.ExcludedEventIds.Remove(captured);
                    OnFilterConstraintsChanged(requery: false);
                }
            });
        }

        foreach (string prov in _criteria.IncludedProviders.OrderBy(x => x))
        {
            string captured = prov;
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = $"inc-prov-{captured}",
                Label = $"Provider: {captured}",
                RemoveAction = () =>
                {
                    _criteria.IncludedProviders.Remove(captured);
                    OnFilterConstraintsChanged(requery: true);
                }
            });
        }

        foreach (string prov in _criteria.ExcludedProviders.OrderBy(x => x))
        {
            string captured = prov;
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = $"exc-prov-{captured}",
                Label = $"Exclude: {captured}",
                RemoveAction = () =>
                {
                    _criteria.ExcludedProviders.Remove(captured);
                    OnFilterConstraintsChanged(requery: false);
                }
            });
        }

        if (!string.IsNullOrEmpty(_criteria.FieldFilterValue))
        {
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = "field-filter",
                Label = $"{_criteria.FieldFilterKey}: {_criteria.FieldFilterValue}",
                RemoveAction = () =>
                {
                    _criteria.FieldFilterKey = null;
                    _criteria.FieldFilterValue = null;
                    OnFilterConstraintsChanged(requery: false);
                }
            });
        }

        if (_timelineZoomStartUtc.HasValue && _timelineZoomEndUtc.HasValue)
        {
            var s = _timelineZoomStartUtc.Value.ToLocalTime();
            var e = _timelineZoomEndUtc.Value.ToLocalTime();
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = "zoom",
                Label = $"Zoom: {s:HH:mm:ss} – {e:HH:mm:ss}",
                RemoveAction = () =>
                {
                    _timelineZoomStartUtc = null;
                    _timelineZoomEndUtc = null;
                    RebuildFilterChips();
                    ApplyLocalFiltersAndRefreshViews();
                }
            });
        }

        if (_criteria.BookmarkedOnly)
        {
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = "bookmarked",
                Label = "Bookmarked Only",
                RemoveAction = () => BookmarkedOnly = false
            });
        }

        if (IsCustomXPathActive)
        {
            ActiveFilterChips.Add(new FilterChipItem
            {
                Key = "custom-xpath",
                Label = "Custom XPath Active",
                RemoveAction = () => ResetCustomXPathCommand.Execute(null)
            });
        }
    }

    private void UpdateXPathPreview()
    {
        if (!IsCustomXPathActive)
        {
            XPathEditorText = XPathQueryBuilder.Build(_criteria);
        }
    }

    private void NotifySeverityProperties()
    {
        OnPropertyChanged(nameof(FilterCritical));
        OnPropertyChanged(nameof(FilterError));
        OnPropertyChanged(nameof(FilterWarning));
        OnPropertyChanged(nameof(FilterInformation));
        OnPropertyChanged(nameof(FilterVerbose));
        OnPropertyChanged(nameof(FilterAuditSuccess));
        OnPropertyChanged(nameof(FilterAuditFailure));
    }

    private void NotifyTimeRangeChanged()
    {
        OnPropertyChanged(nameof(IsTime15m));
        OnPropertyChanged(nameof(IsTime1h));
        OnPropertyChanged(nameof(IsTime6h));
        OnPropertyChanged(nameof(IsTime24h));
        OnPropertyChanged(nameof(IsTime7d));
        OnPropertyChanged(nameof(IsTimeAll));
        OnPropertyChanged(nameof(IsTimeCustom));
    }

    private void CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
            StatusMessage = "Copied to clipboard.";
        }
        catch
        {
            StatusMessage = "Clipboard busy — try copying again.";
        }
    }

    public void Dispose()
    {
        _searchDebounceTimer.Stop();
        _queryCts?.Cancel();
        _hydrateCts?.Cancel();
        _detailCts?.Cancel();
        _logService.Dispose();
    }
}
