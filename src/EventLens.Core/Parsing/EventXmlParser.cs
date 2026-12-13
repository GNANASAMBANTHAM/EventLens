using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using EventLens.Core.Models;

namespace EventLens.Core.Parsing;

public sealed record ParsedEventXml(
    string PrettyXml,
    IReadOnlyList<EventDataField> Fields,
    string PrettyJson,
    string FallbackSummary);

public static class EventXmlParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static ParsedEventXml Parse(EventRecordItem item, string rawXml, string? formattedMessage = null)
    {
        if (string.IsNullOrWhiteSpace(rawXml))
        {
            var emptyFields = Array.Empty<EventDataField>();
            return new ParsedEventXml(
                string.Empty,
                emptyFields,
                BuildJson(item, formattedMessage ?? item.SummaryMessage, emptyFields),
                BuildFallbackSummary(item, emptyFields));
        }

        try
        {
            var doc = XDocument.Parse(rawXml, LoadOptions.PreserveWhitespace);
            string prettyXml = doc.ToString(SaveOptions.None);
            var fields = new List<EventDataField>();

            var root = doc.Root;
            if (root is not null)
            {
                ExtractEventData(root, fields);
                ExtractUserData(root, fields);
                ExtractDebugOrProcessingData(root, fields);
            }

            string fallback = BuildFallbackSummary(item, fields);
            string effectiveMessage = !string.IsNullOrWhiteSpace(formattedMessage)
                ? formattedMessage
                : fallback;

            string json = BuildJson(item, effectiveMessage, fields);
            return new ParsedEventXml(prettyXml, fields, json, fallback);
        }
        catch (XmlException)
        {
            var fields = Array.Empty<EventDataField>();
            return new ParsedEventXml(
                rawXml,
                fields,
                BuildJson(item, formattedMessage ?? item.SummaryMessage, fields),
                BuildFallbackSummary(item, fields));
        }
    }

    private static void ExtractEventData(XElement root, List<EventDataField> fields)
    {
        var eventData = root.Elements().FirstOrDefault(e => e.Name.LocalName == "EventData");
        if (eventData is null)
        {
            return;
        }

        int unnamedIndex = 0;
        foreach (var child in eventData.Elements())
        {
            string localName = child.Name.LocalName;
            if (localName == "Data")
            {
                string? nameAttr = child.Attribute("Name")?.Value;
                string key = string.IsNullOrWhiteSpace(nameAttr)
                    ? $"Param[{unnamedIndex++}]"
                    : nameAttr;
                fields.Add(new EventDataField(key, child.Value, "EventData"));
            }
            else if (localName == "Binary")
            {
                fields.Add(new EventDataField("Binary", child.Value, "EventData"));
            }
            else
            {
                FlattenElement(child, localName, "EventData", fields);
            }
        }
    }

    private static void ExtractUserData(XElement root, List<EventDataField> fields)
    {
        var userData = root.Elements().FirstOrDefault(e => e.Name.LocalName == "UserData");
        if (userData is null)
        {
            return;
        }

        foreach (var child in userData.Elements())
        {
            FlattenElement(child, child.Name.LocalName, "UserData", fields);
        }
    }

    private static void ExtractDebugOrProcessingData(XElement root, List<EventDataField> fields)
    {
        foreach (var element in root.Elements())
        {
            if (element.Name.LocalName is "DebugData" or "ProcessingErrorData")
            {
                FlattenElement(element, element.Name.LocalName, element.Name.LocalName, fields);
            }
        }
    }

    private static void FlattenElement(XElement element, string prefix, string section, List<EventDataField> fields)
    {
        foreach (var attr in element.Attributes())
        {
            if (attr.IsNamespaceDeclaration)
            {
                continue;
            }

            fields.Add(new EventDataField($"{prefix}.@{attr.Name.LocalName}", attr.Value, section));
        }

        var children = element.Elements().ToList();
        if (children.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(element.Value) || element.Attributes().All(a => a.IsNamespaceDeclaration))
            {
                fields.Add(new EventDataField(prefix, element.Value, section));
            }
            return;
        }

        foreach (var child in children)
        {
            FlattenElement(child, $"{prefix}.{child.Name.LocalName}", section, fields);
        }
    }

    public static string BuildFallbackSummary(EventRecordItem item, IReadOnlyList<EventDataField> fields)
    {
        if (fields.Count > 0)
        {
            var sb = new StringBuilder();
            int take = Math.Min(fields.Count, 5);
            for (int i = 0; i < take; i++)
            {
                var field = fields[i];
                if (string.IsNullOrWhiteSpace(field.Value))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(" | ");
                }

                string val = CollapseWhitespace(field.Value);
                if (val.Length > 100)
                {
                    val = val[..97] + "...";
                }

                sb.Append(field.Name).Append('=').Append(val);
            }

            if (sb.Length > 0)
            {
                return sb.ToString();
            }
        }

        if (item.RawProperties.Count > 0)
        {
            var joined = string.Join(" | ", item.RawProperties
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Take(4)
                .Select(p =>
                {
                    var cleaned = CollapseWhitespace(p);
                    return cleaned.Length > 100 ? cleaned[..97] + "..." : cleaned;
                }));
            if (!string.IsNullOrWhiteSpace(joined))
            {
                return joined;
            }
        }

        return $"{item.ProviderName} event {item.EventId} ({item.SeverityDisplayName})";
    }

    public static string CollapseWhitespace(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length);
        bool prevWhitespace = false;
        foreach (char ch in input)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevWhitespace)
                {
                    sb.Append(' ');
                    prevWhitespace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevWhitespace = false;
            }
        }

        return sb.ToString().Trim();
    }

    private static string BuildJson(EventRecordItem item, string message, IReadOnlyList<EventDataField> fields)
    {
        var eventDataDict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (eventDataDict.TryGetValue(field.Name, out var existing))
            {
                if (existing is List<string> list)
                {
                    list.Add(field.Value);
                }
                else
                {
                    eventDataDict[field.Name] = new List<string> { existing?.ToString() ?? string.Empty, field.Value };
                }
            }
            else
            {
                eventDataDict[field.Name] = field.Value;
            }
        }

        var payload = new
        {
            recordId = item.RecordId,
            channel = item.Channel,
            provider = item.ProviderName,
            eventId = item.EventId,
            severity = item.SeverityDisplayName,
            level = item.RawLevel,
            timeCreatedUtc = item.TimeCreatedUtc.ToString("O"),
            timeCreatedLocal = item.TimeCreatedLocal.ToString("O"),
            machineName = item.MachineName,
            user = item.UserDisplay,
            processId = item.ProcessId,
            threadId = item.ThreadId,
            task = item.TaskName,
            opcode = item.OpcodeName,
            keywords = item.KeywordsDisplay,
            activityId = item.ActivityId,
            message,
            eventData = eventDataDict
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }
}
