using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Security.Principal;
using EventLens.Core.Models;
using EventLens.Core.Parsing;
using EventLens.Core.Queries;

namespace EventLens.Core.Services;

public sealed class WindowsEventLogService : IDisposable
{
    private const int ImmediateFormatBudgetPerSource = 120;
    private readonly ConcurrentDictionary<string, string> _sidCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, EventDetailModel> _detailCache = new(StringComparer.Ordinal);
    private readonly List<EventLogWatcher> _watchers = [];
    private readonly object _watcherLock = new();

    public event Action<EventRecordItem>? LiveEventArrived;
    public event Action<string>? LiveWatchWarning;

    public IReadOnlyList<string> GetAvailableChannelNames()
    {
        try
        {
            return EventLogSession.GlobalSession.GetLogNames()
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
        }
        catch
        {
            return ["Application", "Security", "Setup", "System"];
        }
    }

    public (long? RecordCount, bool RequiresElevation) ProbeChannelMetadata(string channelName)
    {
        try
        {
            var info = EventLogSession.GlobalSession.GetLogInformation(channelName, PathType.LogName);
            return (info.RecordCount, false);
        }
        catch (UnauthorizedAccessException)
        {
            return (null, true);
        }
        catch
        {
            return (null, false);
        }
    }

    public async Task<EventQueryResult> QueryAsync(
        IReadOnlyList<EventSourceTarget> sources,
        EventFilterCriteria criteria,
        CancellationToken cancellationToken)
    {
        if (sources.Count == 0)
        {
            return new EventQueryResult([], TimeSpan.Zero, [], false);
        }

        var sw = Stopwatch.StartNew();
        string xpath = XPathQueryBuilder.Build(criteria);
        var warnings = new ConcurrentBag<string>();
        bool requiresElevation = false;
        var allEvents = new ConcurrentBag<EventRecordItem>();

        await Task.Run(() =>
        {
            Parallel.ForEach(
                sources,
                new ParallelOptions
                {
                    CancellationToken = cancellationToken,
                    MaxDegreeOfParallelism = Math.Min(4, sources.Count)
                },
                source =>
                {
                    var (items, sourceWarnings, sourceElevation) = ReadSingleSource(
                        source,
                        xpath,
                        criteria,
                        cancellationToken);

                    foreach (var item in items)
                    {
                        allEvents.Add(item);
                    }

                    foreach (var w in sourceWarnings)
                    {
                        warnings.Add(w);
                    }

                    if (sourceElevation)
                    {
                        requiresElevation = true;
                    }
                });
        }, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        List<EventRecordItem> ordered = criteria.SortDescending
            ? allEvents.OrderByDescending(e => e.TimeCreatedUtc).ThenByDescending(e => e.RecordId).ToList()
            : allEvents.OrderBy(e => e.TimeCreatedUtc).ThenBy(e => e.RecordId).ToList();

        sw.Stop();
        return new EventQueryResult(ordered, sw.Elapsed, warnings.ToList(), requiresElevation);
    }

    private (List<EventRecordItem> Items, List<string> Warnings, bool RequiresElevation) ReadSingleSource(
        EventSourceTarget source,
        string xpath,
        EventFilterCriteria criteria,
        CancellationToken cancellationToken)
    {
        var items = new List<EventRecordItem>();
        var warnings = new List<string>();
        bool requiresElevation = false;

        try
        {
            if (source.IsFile && !File.Exists(source.Identifier))
            {
                warnings.Add($"File not found: {source.Identifier}");
                return (items, warnings, false);
            }

            var pathType = source.IsFile ? PathType.FilePath : PathType.LogName;
            var query = new EventLogQuery(source.Identifier, pathType, xpath)
            {
                ReverseDirection = criteria.SortDescending,
                TolerateQueryErrors = true
            };

            using var reader = new EventLogReader(query);
            int maxCount = criteria.MaxRecordsPerChannel <= 0 ? int.MaxValue : criteria.MaxRecordsPerChannel;

            while (items.Count < maxCount)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using EventRecord? record = reader.ReadEvent();
                if (record is null)
                {
                    break;
                }

                bool formatImmediately = items.Count < ImmediateFormatBudgetPerSource;
                var item = MapEventRecord(record, source, formatImmediately);
                items.Add(item);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            requiresElevation = true;
            warnings.Add($"Administrator privileges are required to read '{source.DisplayName}'.");
        }
        catch (EventLogNotFoundException)
        {
            warnings.Add($"Channel '{source.DisplayName}' was not found.");
        }
        catch (EventLogInvalidDataException ex)
        {
            warnings.Add($"Invalid query or log data for '{source.DisplayName}': {ex.Message}");
        }
        catch (EventLogException ex)
        {
            if (ex.Message.Contains("access", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("privilege", StringComparison.OrdinalIgnoreCase))
            {
                requiresElevation = true;
            }
            warnings.Add($"Could not query '{source.DisplayName}': {ex.Message}");
        }

        return (items, warnings, requiresElevation);
    }

    private EventRecordItem MapEventRecord(EventRecord record, EventSourceTarget source, bool formatDescriptionNow)
    {
        byte rawLevel = record.Level ?? 4;
        long? keywords = null;
        try
        {
            keywords = record.Keywords;
        }
        catch
        {
            // Ignore malformed keyword bitmasks on custom providers.
        }

        EventSeverity severity = EventSeverityMapper.FromRecord(record.Level, keywords);
        DateTime timeUtc = record.TimeCreated?.ToUniversalTime() ?? DateTime.UtcNow;
        long recordId = record.RecordId ?? 0;
        string provider = record.ProviderName ?? "Unknown";
        string channel = string.IsNullOrWhiteSpace(record.LogName) ? source.DisplayName : record.LogName;

        string userDisplay = TranslateSid(record.UserId);
        List<string> props = ExtractProperties(record);

        string taskName = string.Empty;
        string opcodeName = string.Empty;
        string keywordsDisplay = string.Empty;
        string summaryMessage;
        bool formatted = false;

        if (formatDescriptionNow)
        {
            string? desc = TryFormatDescription(record);
            taskName = SafeGetString(() => record.TaskDisplayName);
            opcodeName = SafeGetString(() => record.OpcodeDisplayName);
            keywordsDisplay = SafeGetKeywords(record);

            if (!string.IsNullOrWhiteSpace(desc))
            {
                summaryMessage = EventXmlParser.CollapseWhitespace(desc);
                formatted = true;
            }
            else
            {
                summaryMessage = BuildFastFallbackSummary(provider, record.Id, severity, props);
            }
        }
        else
        {
            summaryMessage = BuildFastFallbackSummary(provider, record.Id, severity, props);
        }

        return new EventRecordItem
        {
            SourceIdentifier = source.Identifier,
            IsFileSource = source.IsFile,
            RecordId = recordId,
            Channel = channel,
            ProviderName = provider,
            EventId = record.Id,
            RawLevel = rawLevel,
            Severity = severity,
            TimeCreatedUtc = timeUtc,
            MachineName = record.MachineName ?? Environment.MachineName,
            UserDisplay = userDisplay,
            ProcessId = record.ProcessId,
            ThreadId = record.ThreadId,
            TaskName = taskName,
            OpcodeName = opcodeName,
            KeywordsDisplay = keywordsDisplay,
            ActivityId = record.ActivityId,
            RawProperties = props,
            SummaryMessage = summaryMessage,
            IsMessageFormatted = formatted
        };
    }

    public async Task HydrateSummariesAsync(
        IReadOnlyList<EventRecordItem> items,
        CancellationToken cancellationToken)
    {
        var unformatted = items
            .Where(i => !i.IsMessageFormatted && i.RecordId > 0)
            .Take(1500)
            .GroupBy(i => (i.SourceIdentifier, i.IsFileSource))
            .ToList();

        if (unformatted.Count == 0)
        {
            return;
        }

        await Task.Run(() =>
        {
            foreach (var group in unformatted)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var byRecordId = group
                    .GroupBy(i => i.RecordId)
                    .ToDictionary(g => g.Key, g => g.First());

                var idList = byRecordId.Keys.ToList();
                const int batchSize = 35;

                for (int offset = 0; offset < idList.Count; offset += batchSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var batchIds = idList.Skip(offset).Take(batchSize).ToList();
                    string xpath = $"*[System[({string.Join(" or ", batchIds.Select(id => $"EventRecordID={id}"))})]]";

                    try
                    {
                        var pathType = group.Key.IsFileSource ? PathType.FilePath : PathType.LogName;
                        var query = new EventLogQuery(group.Key.SourceIdentifier, pathType, xpath)
                        {
                            TolerateQueryErrors = true
                        };

                        using var reader = new EventLogReader(query);
                        while (true)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            using EventRecord? record = reader.ReadEvent();
                            if (record is null)
                            {
                                break;
                            }

                            if (record.RecordId is long rid && byRecordId.TryGetValue(rid, out var targetItem))
                            {
                                string? desc = TryFormatDescription(record);
                                if (!string.IsNullOrWhiteSpace(desc))
                                {
                                    targetItem.SummaryMessage = EventXmlParser.CollapseWhitespace(desc);
                                }
                                targetItem.IsMessageFormatted = true;
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Leave fallback summary in place if background batch cannot access channel.
                    }
                }
            }
        }, cancellationToken);
    }

    public async Task<EventDetailModel> LoadEventDetailAsync(EventRecordItem item, CancellationToken cancellationToken)
    {
        if (_detailCache.TryGetValue(item.UniqueKey, out var cached))
        {
            return cached;
        }

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            string rawXml = string.Empty;
            string? formattedDesc = null;

            try
            {
                var pathType = item.IsFileSource ? PathType.FilePath : PathType.LogName;
                string xpath = $"*[System[(EventRecordID={item.RecordId})]]";
                var query = new EventLogQuery(item.SourceIdentifier, pathType, xpath)
                {
                    TolerateQueryErrors = true
                };

                using var reader = new EventLogReader(query);
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using EventRecord? record = reader.ReadEvent();
                    if (record is null)
                    {
                        break;
                    }

                    DateTime recTime = record.TimeCreated?.ToUniversalTime() ?? item.TimeCreatedUtc;
                    if (Math.Abs((recTime - item.TimeCreatedUtc).TotalSeconds) > 2 && item.RecordId == 0)
                    {
                        continue;
                    }

                    rawXml = record.ToXml();
                    formattedDesc = TryFormatDescription(record);
                    break;
                }
            }
            catch
            {
                // Fallback to basic detail if record was rotated out of live circular log.
            }

            var parsed = EventXmlParser.Parse(item, rawXml, formattedDesc);
            bool usedFallback = string.IsNullOrWhiteSpace(formattedDesc);
            string displayMessage = !usedFallback
                ? formattedDesc!
                : parsed.FallbackSummary;

            if (!item.IsMessageFormatted && !string.IsNullOrWhiteSpace(displayMessage))
            {
                item.SummaryMessage = EventXmlParser.CollapseWhitespace(displayMessage);
                item.IsMessageFormatted = true;
            }

            var detail = new EventDetailModel
            {
                Summary = item,
                FormattedMessage = displayMessage,
                RawXml = rawXml,
                PrettyXml = parsed.PrettyXml,
                PrettyJson = parsed.PrettyJson,
                DataFields = parsed.Fields,
                UsedFallbackFormatting = usedFallback
            };

            if (_detailCache.Count > 400)
            {
                _detailCache.Clear();
            }
            _detailCache[item.UniqueKey] = detail;

            return detail;
        }, cancellationToken);
    }

    public void StartLiveWatch(IReadOnlyList<EventSourceTarget> sources, string xpath = "*")
    {
        StopLiveWatch();

        lock (_watcherLock)
        {
            foreach (var source in sources.Where(s => !s.IsFile))
            {
                try
                {
                    var query = new EventLogQuery(source.Identifier, PathType.LogName, xpath);
                    var watcher = new EventLogWatcher(query);
                    watcher.EventRecordWritten += (_, args) =>
                    {
                        if (args.EventException is not null)
                        {
                            LiveWatchWarning?.Invoke($"Live watch warning on '{source.DisplayName}': {args.EventException.Message}");
                            return;
                        }

                        if (args.EventRecord is not null)
                        {
                            using (args.EventRecord)
                            {
                                var item = MapEventRecord(args.EventRecord, source, formatDescriptionNow: true);
                                LiveEventArrived?.Invoke(item);
                            }
                        }
                    };
                    watcher.Enabled = true;
                    _watchers.Add(watcher);
                }
                catch (UnauthorizedAccessException)
                {
                    LiveWatchWarning?.Invoke($"Live watch requires Administrator rights for '{source.DisplayName}'.");
                }
                catch (EventLogException ex)
                {
                    LiveWatchWarning?.Invoke($"Live watch unavailable on '{source.DisplayName}': {ex.Message}");
                }
            }
        }
    }

    public void StopLiveWatch()
    {
        lock (_watcherLock)
        {
            foreach (var watcher in _watchers)
            {
                try
                {
                    watcher.Enabled = false;
                    watcher.Dispose();
                }
                catch
                {
                    // Ignore disposal cleanup errors.
                }
            }

            _watchers.Clear();
        }
    }

    public Task ExportEvtxAsync(
        EventSourceTarget source,
        string xpath,
        string outputEvtxPath,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(outputEvtxPath))
            {
                File.Delete(outputEvtxPath);
            }

            EventLogSession.GlobalSession.ExportLog(
                source.Identifier,
                source.IsFile ? PathType.FilePath : PathType.LogName,
                string.IsNullOrWhiteSpace(xpath) ? "*" : xpath,
                outputEvtxPath,
                tolerateQueryErrors: true);
        }, cancellationToken);
    }

    private string TranslateSid(SecurityIdentifier? sid)
    {
        if (sid is null)
        {
            return "N/A";
        }

        string sidStr = sid.Value;
        return _sidCache.GetOrAdd(sidStr, static key =>
        {
            try
            {
                var secId = new SecurityIdentifier(key);
                return secId.Translate(typeof(NTAccount)).Value;
            }
            catch
            {
                return key;
            }
        });
    }

    private static List<string> ExtractProperties(EventRecord record)
    {
        var result = new List<string>();
        try
        {
            var properties = record.Properties;
            if (properties is null)
            {
                return result;
            }

            int count = Math.Min(properties.Count, 12);
            for (int i = 0; i < count; i++)
            {
                object? val = properties[i]?.Value;
                if (val is byte[] bytes)
                {
                    result.Add($"[{bytes.Length} bytes]");
                }
                else
                {
                    result.Add(val?.ToString() ?? string.Empty);
                }
            }
        }
        catch
        {
            // Ignore unparseable property payloads.
        }

        return result;
    }

    private static string? TryFormatDescription(EventRecord record)
    {
        try
        {
            return record.FormatDescription();
        }
        catch
        {
            return null;
        }
    }

    private static string SafeGetString(Func<string?> getter)
    {
        try
        {
            return getter() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string SafeGetKeywords(EventRecord record)
    {
        try
        {
            var names = record.KeywordsDisplayNames;
            return names is null ? string.Empty : string.Join(", ", names);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string BuildFastFallbackSummary(
        string provider,
        int eventId,
        EventSeverity severity,
        IReadOnlyList<string> props)
    {
        if (props.Count > 0)
        {
            var nonEmpty = props
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Take(4)
                .Select(p =>
                {
                    var clean = EventXmlParser.CollapseWhitespace(p);
                    return clean.Length > 100 ? clean[..97] + "..." : clean;
                })
                .ToList();

            if (nonEmpty.Count > 0)
            {
                return string.Join(" | ", nonEmpty);
            }
        }

        return $"{provider} • Event {eventId} ({EventSeverityMapper.ToDisplayName(severity)})";
    }

    public void Dispose()
    {
        StopLiveWatch();
    }
}
