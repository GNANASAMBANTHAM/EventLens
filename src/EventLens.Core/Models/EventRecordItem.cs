namespace EventLens.Core.Models;

public sealed class EventRecordItem : ObservableObject
{
    private string _summaryMessage = string.Empty;
    private bool _isMessageFormatted;
    private bool _isBookmarked;
    private string? _bookmarkNote;

    public required string SourceIdentifier { get; init; }
    public required bool IsFileSource { get; init; }
    public required long RecordId { get; init; }
    public required string Channel { get; init; }
    public required string ProviderName { get; init; }
    public required int EventId { get; init; }
    public required byte RawLevel { get; init; }
    public required EventSeverity Severity { get; init; }
    public required DateTime TimeCreatedUtc { get; init; }
    public required string MachineName { get; init; }
    public required string UserDisplay { get; init; }
    public int? ProcessId { get; init; }
    public int? ThreadId { get; init; }
    public string TaskName { get; init; } = string.Empty;
    public string OpcodeName { get; init; } = string.Empty;
    public string KeywordsDisplay { get; init; } = string.Empty;
    public Guid? ActivityId { get; init; }
    public IReadOnlyList<string> RawProperties { get; init; } = [];

    public DateTime TimeCreatedLocal => TimeCreatedUtc.ToLocalTime();
    public string SeverityLabel => EventSeverityMapper.ToShortLabel(Severity);
    public string SeverityDisplayName => EventSeverityMapper.ToDisplayName(Severity);

    public string UniqueKey => $"{SourceIdentifier}|{RecordId}|{TimeCreatedUtc.Ticks}";

    public string SummaryMessage
    {
        get => _summaryMessage;
        set => SetProperty(ref _summaryMessage, value);
    }

    public bool IsMessageFormatted
    {
        get => _isMessageFormatted;
        set => SetProperty(ref _isMessageFormatted, value);
    }

    public bool IsBookmarked
    {
        get => _isBookmarked;
        set => SetProperty(ref _isBookmarked, value);
    }

    public string? BookmarkNote
    {
        get => _bookmarkNote;
        set => SetProperty(ref _bookmarkNote, value);
    }
}
