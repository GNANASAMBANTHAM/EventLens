using System.Globalization;
using EventLens.Core.Models;

namespace EventLens.Core.Queries;

public static class XPathQueryBuilder
{
    public static string Build(EventFilterCriteria criteria)
    {
        if (!string.IsNullOrWhiteSpace(criteria.CustomXPath))
        {
            return criteria.CustomXPath.Trim();
        }

        var predicates = new List<string>();

        string? levelPredicate = BuildLevelPredicate(criteria.EnabledSeverities);
        if (levelPredicate is not null)
        {
            predicates.Add(levelPredicate);
        }

        string? timePredicate = BuildTimePredicate(criteria);
        if (timePredicate is not null)
        {
            predicates.Add(timePredicate);
        }

        if (criteria.IncludedEventIds.Count > 0)
        {
            var idParts = criteria.IncludedEventIds
                .OrderBy(id => id)
                .Select(id => $"EventID={id}");
            predicates.Add($"({string.Join(" or ", idParts)})");
        }

        if (criteria.ExcludedEventIds.Count > 0 && criteria.ExcludedEventIds.Count <= 20)
        {
            var exclParts = criteria.ExcludedEventIds
                .OrderBy(id => id)
                .Select(id => $"EventID!={id}");
            predicates.Add($"({string.Join(" and ", exclParts)})");
        }

        if (criteria.IncludedProviders.Count > 0)
        {
            var safeProviders = criteria.IncludedProviders
                .Where(p => !p.Contains('\''))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => $"@Name='{p}'")
                .ToList();

            if (safeProviders.Count == criteria.IncludedProviders.Count && safeProviders.Count > 0)
            {
                predicates.Add($"Provider[{string.Join(" or ", safeProviders)}]");
            }
        }

        if (criteria.ExcludedProviders.Count > 0 && criteria.ExcludedProviders.Count <= 15)
        {
            var safeExcluded = criteria.ExcludedProviders
                .Where(p => !p.Contains('\''))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => $"@Name!='{p}'")
                .ToList();

            if (safeExcluded.Count == criteria.ExcludedProviders.Count && safeExcluded.Count > 0)
            {
                predicates.Add($"Provider[{string.Join(" and ", safeExcluded)}]");
            }
        }

        if (predicates.Count == 0)
        {
            return "*";
        }

        return $"*[System[{string.Join(" and ", predicates)}]]";
    }

    private static string? BuildLevelPredicate(HashSet<EventSeverity> severities)
    {
        // All 7 severities active -> no level filter needed.
        if (severities.Count >= 7)
        {
            return null;
        }

        if (severities.Count == 0)
        {
            return "Level=-1";
        }

        bool hasInfo = severities.Contains(EventSeverity.Information);
        bool hasAuditOk = severities.Contains(EventSeverity.AuditSuccess);
        bool hasAuditFail = severities.Contains(EventSeverity.AuditFailure);

        // Information and Audit events share raw Level=0 in Windows Event Log.
        // Only push down Level=0 when all three are aligned; otherwise in-memory filter handles it accurately.
        bool levelZeroAligned = (hasInfo == hasAuditOk) && (hasAuditOk == hasAuditFail);
        if (!levelZeroAligned && (hasInfo || hasAuditOk || hasAuditFail))
        {
            // If any of Level 0 group is active while another is inactive, omit Level=0 exclusion
            // so we don't drop AuditSuccess/AuditFailure at the reader boundary.
            var parts = new List<string> { "Level=0" };
            if (hasInfo) parts.Add("Level=4");
            if (severities.Contains(EventSeverity.Critical)) parts.Add("Level=1");
            if (severities.Contains(EventSeverity.Error)) parts.Add("Level=2");
            if (severities.Contains(EventSeverity.Warning)) parts.Add("Level=3");
            if (severities.Contains(EventSeverity.Verbose)) parts.Add("Level=5");
            return parts.Count >= 6 ? null : $"({string.Join(" or ", parts)})";
        }

        var levelParts = new List<string>();
        if (severities.Contains(EventSeverity.Critical)) levelParts.Add("Level=1");
        if (severities.Contains(EventSeverity.Error)) levelParts.Add("Level=2");
        if (severities.Contains(EventSeverity.Warning)) levelParts.Add("Level=3");
        if (hasInfo)
        {
            levelParts.Add("Level=4");
            levelParts.Add("Level=0");
        }
        if (severities.Contains(EventSeverity.Verbose)) levelParts.Add("Level=5");

        return levelParts.Count == 0 ? null : $"({string.Join(" or ", levelParts)})";
    }

    private static string? BuildTimePredicate(EventFilterCriteria criteria)
    {
        long? milliseconds = criteria.TimeRange switch
        {
            TimeRangePreset.Last15Minutes => 15L * 60_000L,
            TimeRangePreset.Last1Hour => 60L * 60_000L,
            TimeRangePreset.Last6Hours => 6L * 3_600_000L,
            TimeRangePreset.Last24Hours => 24L * 3_600_000L,
            TimeRangePreset.Last7Days => 7L * 86_400_000L,
            _ => null
        };

        if (milliseconds.HasValue)
        {
            return $"TimeCreated[timediff(@SystemTime) <= {milliseconds.Value}]";
        }

        if (criteria.TimeRange == TimeRangePreset.Custom &&
            (criteria.CustomStartUtc.HasValue || criteria.CustomEndUtc.HasValue))
        {
            var bounds = new List<string>();
            if (criteria.CustomStartUtc.HasValue)
            {
                string startIso = criteria.CustomStartUtc.Value.ToUniversalTime()
                    .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                bounds.Add($"@SystemTime>='{startIso}'");
            }

            if (criteria.CustomEndUtc.HasValue)
            {
                string endIso = criteria.CustomEndUtc.Value.ToUniversalTime()
                    .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                bounds.Add($"@SystemTime<='{endIso}'");
            }

            return $"TimeCreated[{string.Join(" and ", bounds)}]";
        }

        return null;
    }
}
