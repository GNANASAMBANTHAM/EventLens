using System.Globalization;
using System.Text;
using System.Text.Json;
using EventLens.Core.Models;

namespace EventLens.Core.Services;

public static class EventExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static async Task ExportCsvAsync(
        IReadOnlyList<EventRecordItem> events,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        await using var writer = new StreamWriter(outputPath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteLineAsync("TimestampLocal,TimestampUtc,Severity,Channel,Provider,EventId,RecordId,Machine,User,ProcessId,ThreadId,Task,Bookmarked,Summary");

        foreach (var ev in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string line = string.Join(",",
                CsvEscape(ev.TimeCreatedLocal.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)),
                CsvEscape(ev.TimeCreatedUtc.ToString("O", CultureInfo.InvariantCulture)),
                CsvEscape(ev.SeverityDisplayName),
                CsvEscape(ev.Channel),
                CsvEscape(ev.ProviderName),
                ev.EventId.ToString(CultureInfo.InvariantCulture),
                ev.RecordId.ToString(CultureInfo.InvariantCulture),
                CsvEscape(ev.MachineName),
                CsvEscape(ev.UserDisplay),
                ev.ProcessId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                ev.ThreadId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                CsvEscape(ev.TaskName),
                ev.IsBookmarked ? "true" : "false",
                CsvEscape(ev.SummaryMessage));

            await writer.WriteLineAsync(line);
        }
    }

    public static async Task ExportJsonAsync(
        IReadOnlyList<EventRecordItem> events,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        var exportRows = events.Select(ev => new
        {
            timeCreatedLocal = ev.TimeCreatedLocal.ToString("O", CultureInfo.InvariantCulture),
            timeCreatedUtc = ev.TimeCreatedUtc.ToString("O", CultureInfo.InvariantCulture),
            severity = ev.SeverityDisplayName,
            channel = ev.Channel,
            provider = ev.ProviderName,
            eventId = ev.EventId,
            recordId = ev.RecordId,
            machineName = ev.MachineName,
            user = ev.UserDisplay,
            processId = ev.ProcessId,
            threadId = ev.ThreadId,
            task = ev.TaskName,
            isBookmarked = ev.IsBookmarked,
            bookmarkNote = ev.BookmarkNote,
            summary = ev.SummaryMessage,
            properties = ev.RawProperties
        }).ToList();

        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = File.Create(outputPath);
        await JsonSerializer.SerializeAsync(stream, exportRows, JsonOptions, cancellationToken);
    }

    public static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool needsQuotes = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        if (!needsQuotes)
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
