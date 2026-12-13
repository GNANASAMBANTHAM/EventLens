using System.Text.RegularExpressions;
using EventLens.Core.Models;

namespace EventLens.Core.Queries;

public sealed record FilterExecutionResult(
    IReadOnlyList<EventRecordItem> FilteredEvents,
    string? RegexError);

public static class EventFilterEngine
{
    public static FilterExecutionResult Apply(
        IReadOnlyList<EventRecordItem> events,
        EventFilterCriteria criteria,
        DateTime? zoomStartUtc = null,
        DateTime? zoomEndUtc = null,
        DateTime? referenceNowUtc = null)
    {
        Regex? regex = null;
        string? regexError = null;

        if (!string.IsNullOrEmpty(criteria.SearchText) && criteria.UseRegex)
        {
            try
            {
                var options = RegexOptions.Compiled | (criteria.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
                regex = new Regex(criteria.SearchText, options, TimeSpan.FromMilliseconds(250));
            }
            catch (ArgumentException ex)
            {
                regexError = ex.Message;
            }
        }

        DateTime? effectiveStartUtc = ComputeEffectiveStart(criteria, zoomStartUtc, referenceNowUtc ?? DateTime.UtcNow);
        DateTime? effectiveEndUtc = zoomEndUtc ?? (criteria.TimeRange == TimeRangePreset.Custom ? criteria.CustomEndUtc : null);
        StringComparison textComparison = criteria.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        var matched = new List<EventRecordItem>(Math.Min(events.Count, 1024));

        foreach (var item in events)
        {
            if (!criteria.EnabledSeverities.Contains(item.Severity))
            {
                continue;
            }

            if (criteria.BookmarkedOnly && !item.IsBookmarked)
            {
                continue;
            }

            if (effectiveStartUtc.HasValue && item.TimeCreatedUtc < effectiveStartUtc.Value)
            {
                continue;
            }

            if (effectiveEndUtc.HasValue && item.TimeCreatedUtc > effectiveEndUtc.Value)
            {
                continue;
            }

            if (criteria.IncludedEventIds.Count > 0 && !criteria.IncludedEventIds.Contains(item.EventId))
            {
                continue;
            }

            if (criteria.ExcludedEventIds.Contains(item.EventId))
            {
                continue;
            }

            if (criteria.IncludedProviders.Count > 0 && !criteria.IncludedProviders.Contains(item.ProviderName))
            {
                continue;
            }

            if (criteria.ExcludedProviders.Contains(item.ProviderName))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(criteria.FieldFilterValue))
            {
                bool matchesField = item.RawProperties.Any(p => p.Contains(criteria.FieldFilterValue, textComparison))
                    || item.SummaryMessage.Contains(criteria.FieldFilterValue, textComparison)
                    || item.UserDisplay.Contains(criteria.FieldFilterValue, textComparison);

                if (!matchesField)
                {
                    continue;
                }
            }

            if (!string.IsNullOrEmpty(criteria.SearchText) && regexError is null)
            {
                if (!MatchesSearch(item, criteria.SearchText, regex, textComparison))
                {
                    continue;
                }
            }

            matched.Add(item);
        }

        IReadOnlyList<EventRecordItem> ordered = criteria.SortDescending
            ? matched.OrderByDescending(e => e.TimeCreatedUtc).ThenByDescending(e => e.RecordId).ToList()
            : matched.OrderBy(e => e.TimeCreatedUtc).ThenBy(e => e.RecordId).ToList();

        return new FilterExecutionResult(ordered, regexError);
    }

    private static DateTime? ComputeEffectiveStart(EventFilterCriteria criteria, DateTime? zoomStartUtc, DateTime nowUtc)
    {
        DateTime? presetStart = criteria.TimeRange switch
        {
            TimeRangePreset.Last15Minutes => nowUtc.AddMinutes(-15),
            TimeRangePreset.Last1Hour => nowUtc.AddHours(-1),
            TimeRangePreset.Last6Hours => nowUtc.AddHours(-6),
            TimeRangePreset.Last24Hours => nowUtc.AddHours(-24),
            TimeRangePreset.Last7Days => nowUtc.AddDays(-7),
            TimeRangePreset.Custom => criteria.CustomStartUtc,
            _ => null
        };

        if (zoomStartUtc.HasValue && presetStart.HasValue)
        {
            return zoomStartUtc.Value > presetStart.Value ? zoomStartUtc.Value : presetStart.Value;
        }

        return zoomStartUtc ?? presetStart;
    }

    private static bool MatchesSearch(EventRecordItem item, string query, Regex? regex, StringComparison comparison)
    {
        if (regex is not null)
        {
            try
            {
                if (regex.IsMatch(item.SummaryMessage) ||
                    regex.IsMatch(item.ProviderName) ||
                    regex.IsMatch(item.Channel) ||
                    regex.IsMatch(item.EventId.ToString()) ||
                    regex.IsMatch(item.UserDisplay) ||
                    regex.IsMatch(item.TaskName))
                {
                    return true;
                }

                foreach (string prop in item.RawProperties)
                {
                    if (regex.IsMatch(prop))
                    {
                        return true;
                    }
                }

                return false;
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        if (item.SummaryMessage.Contains(query, comparison) ||
            item.ProviderName.Contains(query, comparison) ||
            item.Channel.Contains(query, comparison) ||
            item.EventId.ToString().Contains(query, comparison) ||
            item.UserDisplay.Contains(query, comparison) ||
            item.TaskName.Contains(query, comparison) ||
            item.RecordId.ToString().Contains(query, comparison))
        {
            return true;
        }

        foreach (string prop in item.RawProperties)
        {
            if (prop.Contains(query, comparison))
            {
                return true;
            }
        }

        return false;
    }
}
