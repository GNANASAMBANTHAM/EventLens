namespace EventLens.Core.Models;

public sealed class SavedViewPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public string Category { get; set; } = "Custom";
    public string Description { get; set; } = string.Empty;
    public List<string> Channels { get; set; } = [];
    public List<EventSeverity> Severities { get; set; } = [];
    public TimeRangePreset TimeRange { get; set; } = TimeRangePreset.Last24Hours;
    public string SearchText { get; set; } = string.Empty;
    public bool UseRegex { get; set; }
    public List<int> IncludedEventIds { get; set; } = [];
    public List<int> ExcludedEventIds { get; set; } = [];
    public List<string> IncludedProviders { get; set; } = [];
    public List<string> ExcludedProviders { get; set; } = [];
    public string? CustomXPath { get; set; }
    public bool IsBuiltIn { get; set; }
}

public sealed class BookmarkEntry
{
    public required string UniqueKey { get; set; }
    public required string SourceIdentifier { get; set; }
    public required long RecordId { get; set; }
    public required string Channel { get; set; }
    public required int EventId { get; set; }
    public required string ProviderName { get; set; }
    public required DateTime TimeCreatedUtc { get; set; }
    public string Note { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AppSettings
{
    public bool IsDarkTheme { get; set; } = true;
    public int DefaultMaxRecords { get; set; } = 5000;
    public TimeRangePreset DefaultTimeRange { get; set; } = TimeRangePreset.Last24Hours;
    public bool AutoOpenInspectorOnClick { get; set; } = true;
    public bool BackgroundHydrateMessages { get; set; } = true;
    public bool IncludeSecurityInAllLogsWhenAdmin { get; set; } = true;
    public List<string> RecentFiles { get; set; } = [];
}
