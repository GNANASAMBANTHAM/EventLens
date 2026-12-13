using EventLens.Core.Models;

namespace EventLens.Core.Queries;

public static class TimelineAggregator
{
    public static IReadOnlyList<TimelineBucket> BuildBuckets(
        IReadOnlyList<EventRecordItem> events,
        int bucketCount = 48)
    {
        if (events.Count == 0 || bucketCount <= 0)
        {
            return [];
        }

        DateTime minUtc = DateTime.MaxValue;
        DateTime maxUtc = DateTime.MinValue;

        foreach (var ev in events)
        {
            if (ev.TimeCreatedUtc < minUtc) minUtc = ev.TimeCreatedUtc;
            if (ev.TimeCreatedUtc > maxUtc) maxUtc = ev.TimeCreatedUtc;
        }

        if (maxUtc <= minUtc)
        {
            maxUtc = minUtc.AddSeconds(1);
        }

        long totalTicks = Math.Max(1L, (maxUtc - minUtc).Ticks);
        long bucketTicks = Math.Max(1L, totalTicks / bucketCount);

        var critical = new int[bucketCount];
        var error = new int[bucketCount];
        var warning = new int[bucketCount];
        var info = new int[bucketCount];
        var auditFail = new int[bucketCount];

        foreach (var ev in events)
        {
            long offset = ev.TimeCreatedUtc.Ticks - minUtc.Ticks;
            int idx = (int)Math.Clamp(offset * bucketCount / totalTicks, 0, bucketCount - 1);

            switch (ev.Severity)
            {
                case EventSeverity.Critical:
                    critical[idx]++;
                    break;
                case EventSeverity.Error:
                    error[idx]++;
                    break;
                case EventSeverity.Warning:
                    warning[idx]++;
                    break;
                case EventSeverity.AuditFailure:
                    auditFail[idx]++;
                    break;
                default:
                    info[idx]++;
                    break;
            }
        }

        var buckets = new List<TimelineBucket>(bucketCount);
        for (int i = 0; i < bucketCount; i++)
        {
            var start = new DateTime(minUtc.Ticks + i * bucketTicks, DateTimeKind.Utc);
            var end = i == bucketCount - 1
                ? maxUtc
                : new DateTime(minUtc.Ticks + (i + 1) * bucketTicks, DateTimeKind.Utc);

            buckets.Add(new TimelineBucket(
                start,
                end,
                critical[i],
                error[i],
                warning[i],
                info[i],
                auditFail[i]));
        }

        return buckets;
    }
}
