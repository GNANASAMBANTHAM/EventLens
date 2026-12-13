namespace EventLens.Core.Models;

public sealed record EventDataField(string Name, string Value, string Section);

public sealed class EventDetailModel
{
    public required EventRecordItem Summary { get; init; }
    public required string FormattedMessage { get; init; }
    public required string RawXml { get; init; }
    public required string PrettyXml { get; init; }
    public required string PrettyJson { get; init; }
    public required IReadOnlyList<EventDataField> DataFields { get; init; }
    public required bool UsedFallbackFormatting { get; init; }
}

public sealed record EventSourceTarget(string Identifier, string DisplayName, bool IsFile)
{
    public static EventSourceTarget FromChannel(string channelName) =>
        new(channelName, channelName, IsFile: false);

    public static EventSourceTarget FromFile(string filePath) =>
        new(filePath, Path.GetFileName(filePath), IsFile: true);
}

public sealed record TimelineBucket(
    DateTime StartUtc,
    DateTime EndUtc,
    int CriticalCount,
    int ErrorCount,
    int WarningCount,
    int InfoCount,
    int AuditFailureCount)
{
    public int TotalCount => CriticalCount + ErrorCount + WarningCount + InfoCount + AuditFailureCount;
}

public sealed record EventQueryResult(
    IReadOnlyList<EventRecordItem> Events,
    TimeSpan Elapsed,
    IReadOnlyList<string> Warnings,
    bool RequiresElevation);
