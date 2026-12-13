namespace EventLens.Core.Models;

public enum EventSeverity
{
    Critical = 1,
    Error = 2,
    Warning = 3,
    Information = 4,
    Verbose = 5,
    AuditSuccess = 6,
    AuditFailure = 7
}

public static class EventSeverityMapper
{
    private const long AuditFailureKeyword = 0x0010000000000000L;
    private const long AuditSuccessKeyword = 0x0020000000000000L;

    public static EventSeverity FromRecord(byte? level, long? keywords)
    {
        long kw = keywords ?? 0L;
        if ((kw & AuditFailureKeyword) != 0)
        {
            return EventSeverity.AuditFailure;
        }

        if ((kw & AuditSuccessKeyword) != 0)
        {
            return EventSeverity.AuditSuccess;
        }

        return level switch
        {
            1 => EventSeverity.Critical,
            2 => EventSeverity.Error,
            3 => EventSeverity.Warning,
            5 => EventSeverity.Verbose,
            _ => EventSeverity.Information
        };
    }

    public static string ToShortLabel(EventSeverity severity) => severity switch
    {
        EventSeverity.Critical => "CRIT",
        EventSeverity.Error => "ERROR",
        EventSeverity.Warning => "WARN",
        EventSeverity.Information => "INFO",
        EventSeverity.Verbose => "VERB",
        EventSeverity.AuditSuccess => "AUDIT+",
        EventSeverity.AuditFailure => "AUDIT-",
        _ => "INFO"
    };

    public static string ToDisplayName(EventSeverity severity) => severity switch
    {
        EventSeverity.Critical => "Critical",
        EventSeverity.Error => "Error",
        EventSeverity.Warning => "Warning",
        EventSeverity.Information => "Information",
        EventSeverity.Verbose => "Verbose",
        EventSeverity.AuditSuccess => "Audit Success",
        EventSeverity.AuditFailure => "Audit Failure",
        _ => "Information"
    };
}
