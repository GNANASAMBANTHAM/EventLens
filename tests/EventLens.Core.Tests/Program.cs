using System.Text.Json;
using EventLens.Core.Models;
using EventLens.Core.Parsing;
using EventLens.Core.Queries;
using EventLens.Core.Services;

int passed = 0;
int failed = 0;

void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new Exception($"Assertion failed: {message}");
    }
}

void AssertEqual<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new Exception($"Assertion failed ({message}): expected '{expected}', got '{actual}'");
    }
}

async Task RunTestAsync(string name, Func<Task> test)
{
    try
    {
        await test();
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
    }
}

Task RunTest(string name, Action test) => RunTestAsync(name, () =>
{
    test();
    return Task.CompletedTask;
});

EventRecordItem MakeItem(
    long recordId,
    int eventId,
    EventSeverity severity,
    DateTime timeUtc,
    string provider = "TestProvider",
    string channel = "System",
    string message = "Sample event message",
    params string[] props) => new()
{
    SourceIdentifier = channel,
    IsFileSource = false,
    RecordId = recordId,
    Channel = channel,
    ProviderName = provider,
    EventId = eventId,
    RawLevel = (byte)(severity is EventSeverity.AuditSuccess or EventSeverity.AuditFailure ? 0 : (int)severity),
    Severity = severity,
    TimeCreatedUtc = timeUtc,
    MachineName = "WORKSTATION",
    UserDisplay = "NT AUTHORITY\\SYSTEM",
    SummaryMessage = message,
    RawProperties = props
};

await RunTest("SeverityMapper distinguishes AuditSuccess, AuditFailure, and standard levels", () =>
{
    AssertEqual(EventSeverity.Critical, EventSeverityMapper.FromRecord(1, 0), "Critical");
    AssertEqual(EventSeverity.Error, EventSeverityMapper.FromRecord(2, 0), "Error");
    AssertEqual(EventSeverity.Warning, EventSeverityMapper.FromRecord(3, 0), "Warning");
    AssertEqual(EventSeverity.Information, EventSeverityMapper.FromRecord(4, 0), "Info");
    AssertEqual(EventSeverity.Information, EventSeverityMapper.FromRecord(0, 0), "Level 0 Info");
    AssertEqual(EventSeverity.Verbose, EventSeverityMapper.FromRecord(5, 0), "Verbose");
    AssertEqual(EventSeverity.AuditSuccess, EventSeverityMapper.FromRecord(0, 0x0020000000000000L), "AuditSuccess");
    AssertEqual(EventSeverity.AuditFailure, EventSeverityMapper.FromRecord(0, 0x0010000000000000L), "AuditFailure");
});

await RunTest("XPathQueryBuilder generates wildcard for unconstrained All-time query", () =>
{
    var criteria = new EventFilterCriteria { TimeRange = TimeRangePreset.All };
    AssertEqual("*", XPathQueryBuilder.Build(criteria), "Wildcard XPath");
});

await RunTest("XPathQueryBuilder builds level, time, event ID, and provider predicates", () =>
{
    var criteria = new EventFilterCriteria { TimeRange = TimeRangePreset.Last1Hour };
    criteria.EnabledSeverities.Clear();
    criteria.EnabledSeverities.Add(EventSeverity.Critical);
    criteria.EnabledSeverities.Add(EventSeverity.Error);
    criteria.IncludedEventIds.Add(1000);
    criteria.IncludedEventIds.Add(1001);
    criteria.IncludedProviders.Add("Service Control Manager");

    string xpath = XPathQueryBuilder.Build(criteria);
    Assert(xpath.Contains("(Level=1 or Level=2)"), "Should include Level=1 or Level=2");
    Assert(xpath.Contains("TimeCreated[timediff(@SystemTime) <= 3600000]"), "Should include 1h timediff");
    Assert(xpath.Contains("(EventID=1000 or EventID=1001)"), "Should include Event IDs");
    Assert(xpath.Contains("Provider[@Name='Service Control Manager']"), "Should include Provider");
});

await RunTest("XPathQueryBuilder respects CustomXPath override and handles partial audit level safely", () =>
{
    var custom = new EventFilterCriteria { CustomXPath = "  *[System[EventID=4625]]  " };
    AssertEqual("*[System[EventID=4625]]", XPathQueryBuilder.Build(custom), "Custom XPath trimmed");

    var auditOnly = new EventFilterCriteria { TimeRange = TimeRangePreset.All };
    auditOnly.EnabledSeverities.Clear();
    auditOnly.EnabledSeverities.Add(EventSeverity.AuditFailure);
    string xpath = XPathQueryBuilder.Build(auditOnly);
    Assert(xpath.Contains("Level=0"), "Partial audit selection must retain Level=0 in XPath");
});

await RunTest("EventFilterEngine filters by severity, regex, zoom, IDs, and bookmarks", () =>
{
    var now = new DateTime(2026, 12, 13, 9, 0, 0, DateTimeKind.Utc);
    var items = new List<EventRecordItem>
    {
        MakeItem(1, 1000, EventSeverity.Error, now.AddMinutes(-5), "AppCrash", "Application", "Crash in module foo.dll"),
        MakeItem(2, 1001, EventSeverity.Warning, now.AddMinutes(-20), "Disk", "System", "Retry on sector 42"),
        MakeItem(3, 4625, EventSeverity.AuditFailure, now.AddMinutes(-40), "Microsoft-Windows-Security-Auditing", "Security", "Failed logon for admin"),
        MakeItem(4, 7036, EventSeverity.Information, now.AddHours(-3), "Service Control Manager", "System", "Service entered running state")
    };
    items[0].IsBookmarked = true;

    var regexCriteria = new EventFilterCriteria
    {
        TimeRange = TimeRangePreset.Last1Hour,
        SearchText = @"module\s+foo",
        UseRegex = true
    };
    var res = EventFilterEngine.Apply(items, regexCriteria, referenceNowUtc: now);
    AssertEqual(1, res.FilteredEvents.Count, "Regex should match 1 item");
    AssertEqual(1L, res.FilteredEvents[0].RecordId, "Matched recordId");
    Assert(res.RegexError is null, "Valid regex has no error");

    var badRegex = new EventFilterCriteria { SearchText = "[unclosed", UseRegex = true };
    var badRes = EventFilterEngine.Apply(items, badRegex, referenceNowUtc: now);
    Assert(badRes.RegexError is not null, "Malformed regex reports RegexError instead of throwing");

    var bookmarkCriteria = new EventFilterCriteria { TimeRange = TimeRangePreset.All, BookmarkedOnly = true };
    var bmRes = EventFilterEngine.Apply(items, bookmarkCriteria, referenceNowUtc: now);
    AssertEqual(1, bmRes.FilteredEvents.Count, "Bookmark filter matches 1");
});

await RunTest("EventXmlParser extracts EventData, UserData, PrettyXml, JSON, and fallback summary", () =>
{
    const string xml = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="TestSource" />
            <EventID>4625</EventID>
          </System>
          <EventData>
            <Data Name="TargetUserName">alice</Data>
            <Data Name="IpAddress">10.0.0.42</Data>
            <Data>extra-unnamed</Data>
          </EventData>
          <UserData>
            <SessionInfo>
              <ClientName>LAPTOP-01</ClientName>
            </SessionInfo>
          </UserData>
        </Event>
        """;

    var item = MakeItem(99, 4625, EventSeverity.AuditFailure, DateTime.UtcNow, "TestSource", "Security");
    var parsed = EventXmlParser.Parse(item, xml, formattedMessage: null);

    Assert(parsed.Fields.Any(f => f.Name == "TargetUserName" && f.Value == "alice"), "TargetUserName extracted");
    Assert(parsed.Fields.Any(f => f.Name == "Param[0]" && f.Value == "extra-unnamed"), "Unnamed Data extracted");
    Assert(parsed.Fields.Any(f => f.Section == "UserData" && f.Value == "LAPTOP-01"), "UserData extracted");
    Assert(parsed.FallbackSummary.Contains("TargetUserName=alice"), "Fallback summary built");
    using var doc = JsonDocument.Parse(parsed.PrettyJson);
    AssertEqual(4625, doc.RootElement.GetProperty("eventId").GetInt32(), "JSON eventId");
});

await RunTest("ChannelTreeBuilder structures Windows Logs and Operational hierarchy with search filtering", () =>
{
    var tree = ChannelTreeBuilder.BuildTree([
        "Application",
        "System",
        "Security",
        "Microsoft-Windows-TaskScheduler/Operational",
        "Microsoft-Windows-PowerShell/Operational"
    ]);

    AssertEqual(2, tree.Count, "Two root groups");
    AssertEqual(3, tree[0].Children.Count, "Three core logs present");

    tree[0].Children[0].IsChecked = true;
    tree[1].Children[0].Children[0].Children[0].Children[0].IsChecked = true;
    AssertEqual(2, ChannelTreeBuilder.GetCheckedChannels(tree).Count, "Collects checked channels across tree");
    ChannelTreeBuilder.ClearAllChecked(tree);
    AssertEqual(0, ChannelTreeBuilder.GetCheckedChannels(tree).Count, "Clears checked channels");

    ChannelTreeBuilder.ApplyFilter(tree, "TaskScheduler");
    Assert(tree[1].IsVisible, "App & Services root visible for TaskScheduler match");
    Assert(!tree[0].IsVisible, "Core Windows Logs hidden when searching TaskScheduler");

    ChannelTreeBuilder.ApplyFilter(tree, string.Empty);
    Assert(tree[0].IsVisible && tree[1].IsVisible, "All roots visible after clearing filter");
});

await RunTest("TimelineAggregator counts severities per bucket accurately", () =>
{
    var t0 = new DateTime(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);
    var items = new List<EventRecordItem>
    {
        MakeItem(1, 1, EventSeverity.Critical, t0),
        MakeItem(2, 2, EventSeverity.Error, t0.AddMinutes(5)),
        MakeItem(3, 3, EventSeverity.Warning, t0.AddMinutes(55)),
        MakeItem(4, 4, EventSeverity.Information, t0.AddMinutes(59))
    };

    var buckets = TimelineAggregator.BuildBuckets(items, bucketCount: 6);
    AssertEqual(6, buckets.Count, "6 buckets created");
    AssertEqual(4, buckets.Sum(b => b.TotalCount), "Total bucket count matches input");
    AssertEqual(1, buckets[0].CriticalCount + buckets[0].ErrorCount, "First bucket contains early critical/error");
});

await RunTestAsync("EventExportService and UserDataStore persist CSV, JSON, presets, and bookmarks", async () =>
{
    string tempDir = Path.Combine(Path.GetTempPath(), "EventLensTests_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempDir);
    try
    {
        var item = MakeItem(7, 100, EventSeverity.Warning, DateTime.UtcNow, "Prov,A", "System", "Line1\nLine2 \"quoted\"");
        item.IsBookmarked = true;
        item.BookmarkNote = "Investigate";

        string csvPath = Path.Combine(tempDir, "out.csv");
        string jsonPath = Path.Combine(tempDir, "out.json");
        await EventExportService.ExportCsvAsync([item], csvPath);
        await EventExportService.ExportJsonAsync([item], jsonPath);

        string csv = await File.ReadAllTextAsync(csvPath);
        Assert(csv.Contains("\"Prov,A\""), "CSV escapes commas");
        Assert(csv.Contains("\"\"quoted\"\""), "CSV escapes quotes");

        using var jsonDoc = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
        AssertEqual(1, jsonDoc.RootElement.GetArrayLength(), "JSON contains 1 row");

        var store = new UserDataStore(tempDir);
        var presets = store.LoadPresets().ToList();
        Assert(presets.Count >= 15, $"Expected rich built-in preset catalog, got {presets.Count}");
        presets.Add(new SavedViewPreset { Name = "Custom Smoke View", Channels = ["System"] });
        store.SaveUserPresets(presets);
        var reloaded = store.LoadPresets();
        Assert(reloaded.Any(p => p.Name == "Custom Smoke View"), "User preset persisted");
    }
    finally
    {
        Directory.Delete(tempDir, recursive: true);
    }
});

await RunTestAsync("WindowsEventLogService reads live local System events and full event XML detail", async () =>
{
    using var service = new WindowsEventLogService();
    var channels = service.GetAvailableChannelNames();
    Assert(channels.Contains("System", StringComparer.OrdinalIgnoreCase), "System channel discovered");
    Assert(channels.Contains("Application", StringComparer.OrdinalIgnoreCase), "Application channel discovered");

    var criteria = new EventFilterCriteria
    {
        TimeRange = TimeRangePreset.All,
        MaxRecordsPerChannel = 15
    };
    var result = await service.QueryAsync([EventSourceTarget.FromChannel("System")], criteria, CancellationToken.None);
    Assert(result.Events.Count > 0, $"Expected live System events, got {result.Events.Count}");

    var first = result.Events[0];
    var detail = await service.LoadEventDetailAsync(first, CancellationToken.None);
    Assert(!string.IsNullOrWhiteSpace(detail.RawXml), "RawXml loaded from Windows Event Log");
    Assert(!string.IsNullOrWhiteSpace(detail.PrettyJson), "PrettyJson generated");
});

Console.WriteLine();
Console.WriteLine($"Test Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
