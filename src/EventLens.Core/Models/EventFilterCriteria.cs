namespace EventLens.Core.Models;

public enum TimeRangePreset
{
    All,
    Last15Minutes,
    Last1Hour,
    Last6Hours,
    Last24Hours,
    Last7Days,
    Custom
}

public sealed class EventFilterCriteria
{
    public HashSet<EventSeverity> EnabledSeverities { get; init; } =
    [
        EventSeverity.Critical,
        EventSeverity.Error,
        EventSeverity.Warning,
        EventSeverity.Information,
        EventSeverity.Verbose,
        EventSeverity.AuditSuccess,
        EventSeverity.AuditFailure
    ];

    public TimeRangePreset TimeRange { get; set; } = TimeRangePreset.Last24Hours;
    public DateTime? CustomStartUtc { get; set; }
    public DateTime? CustomEndUtc { get; set; }

    public string SearchText { get; set; } = string.Empty;
    public bool UseRegex { get; set; }
    public bool CaseSensitive { get; set; }

    public HashSet<int> IncludedEventIds { get; init; } = [];
    public HashSet<int> ExcludedEventIds { get; init; } = [];
    public HashSet<string> IncludedProviders { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ExcludedProviders { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public string? FieldFilterKey { get; set; }
    public string? FieldFilterValue { get; set; }

    public bool BookmarkedOnly { get; set; }
    public string? CustomXPath { get; set; }
    public bool SortDescending { get; set; } = true;
    public int MaxRecordsPerChannel { get; set; } = 5000;

    public EventFilterCriteria Clone() => new()
    {
        EnabledSeverities = [.. EnabledSeverities],
        TimeRange = TimeRange,
        CustomStartUtc = CustomStartUtc,
        CustomEndUtc = CustomEndUtc,
        SearchText = SearchText,
        UseRegex = UseRegex,
        CaseSensitive = CaseSensitive,
        IncludedEventIds = [.. IncludedEventIds],
        ExcludedEventIds = [.. ExcludedEventIds],
        IncludedProviders = new HashSet<string>(IncludedProviders, StringComparer.OrdinalIgnoreCase),
        ExcludedProviders = new HashSet<string>(ExcludedProviders, StringComparer.OrdinalIgnoreCase),
        FieldFilterKey = FieldFilterKey,
        FieldFilterValue = FieldFilterValue,
        BookmarkedOnly = BookmarkedOnly,
        CustomXPath = CustomXPath,
        SortDescending = SortDescending,
        MaxRecordsPerChannel = MaxRecordsPerChannel
    };
}
