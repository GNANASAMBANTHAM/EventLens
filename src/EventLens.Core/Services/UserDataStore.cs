using System.Text.Json;
using EventLens.Core.Models;

namespace EventLens.Core.Services;

public sealed class UserDataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _baseDir;
    private readonly string _presetsPath;
    private readonly string _bookmarksPath;
    private readonly string _settingsPath;

    public string DataDirectoryPath => _baseDir;

    public UserDataStore(string? customDirectory = null)
    {
        _baseDir = customDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EventLens");

        Directory.CreateDirectory(_baseDir);
        _presetsPath = Path.Combine(_baseDir, "presets.json");
        _bookmarksPath = Path.Combine(_baseDir, "bookmarks.json");
        _settingsPath = Path.Combine(_baseDir, "settings.json");
    }

    public IReadOnlyList<SavedViewPreset> LoadPresets()
    {
        var builtIns = GetBuiltInPresets();
        if (!File.Exists(_presetsPath))
        {
            return builtIns;
        }

        try
        {
            string json = File.ReadAllText(_presetsPath);
            var userPresets = JsonSerializer.Deserialize<List<SavedViewPreset>>(json) ?? [];
            return [.. builtIns, .. userPresets.Where(p => !p.IsBuiltIn)];
        }
        catch
        {
            return builtIns;
        }
    }

    public void SaveUserPresets(IEnumerable<SavedViewPreset> allPresets)
    {
        var userOnly = allPresets.Where(p => !p.IsBuiltIn).ToList();
        string json = JsonSerializer.Serialize(userOnly, JsonOptions);
        File.WriteAllText(_presetsPath, json);
    }

    public Dictionary<string, BookmarkEntry> LoadBookmarks()
    {
        if (!File.Exists(_bookmarksPath))
        {
            return new Dictionary<string, BookmarkEntry>(StringComparer.Ordinal);
        }

        try
        {
            string json = File.ReadAllText(_bookmarksPath);
            var list = JsonSerializer.Deserialize<List<BookmarkEntry>>(json) ?? [];
            return list.ToDictionary(b => b.UniqueKey, StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, BookmarkEntry>(StringComparer.Ordinal);
        }
    }

    public void SaveBookmarks(IEnumerable<BookmarkEntry> bookmarks)
    {
        string json = JsonSerializer.Serialize(bookmarks.ToList(), JsonOptions);
        File.WriteAllText(_bookmarksPath, json);
    }

    public AppSettings LoadSettings()
    {
        if (!File.Exists(_settingsPath))
        {
            return new AppSettings();
        }

        try
        {
            string json = File.ReadAllText(_settingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsPath, json);
    }

    private static List<SavedViewPreset> GetBuiltInPresets() =>
    [
        new SavedViewPreset
        {
            Id = "builtin-core-errors",
            Name = "System + App Errors (24h)",
            Category = "Health",
            Description = "Critical, Error, and Warning events across System & Application",
            Channels = ["System", "Application"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning],
            TimeRange = TimeRangePreset.Last24Hours,
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-all-critical",
            Name = "All Critical & Errors (7d)",
            Category = "Health",
            Description = "Critical and Error events across System, Application & Setup",
            Channels = ["System", "Application", "Setup"],
            Severities = [EventSeverity.Critical, EventSeverity.Error],
            TimeRange = TimeRangePreset.Last7Days,
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-boot-power",
            Name = "Power, Crashes & Reboots (7d)",
            Category = "System",
            Description = "Kernel-Power, BugCheck, EventLog start/stop & unexpected shutdowns (41, 1001, 1074, 6005-6009)",
            Channels = ["System"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [41, 1001, 1074, 6005, 6006, 6008, 6009],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-app-crashes",
            Name = "Application Crashes & Hangs",
            Category = "Apps",
            Description = "Application Error, Windows Error Reporting & AppHang events (1000, 1001, 1002)",
            Channels = ["Application"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [1000, 1001, 1002],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-dotnet-errors",
            Name = ".NET Runtime & App Exceptions",
            Category = "Apps",
            Description = ".NET Runtime crash logs and unhandled application exceptions (1023, 1026)",
            Channels = ["Application"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedProviders = [".NET Runtime", "Application Error"],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-service-changes",
            Name = "Service Crashes & Failures",
            Category = "System",
            Description = "Service Control Manager failures, timeouts & unexpected terminations (7000, 7001, 7009, 7023, 7031, 7034)",
            Channels = ["System"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last24Hours,
            IncludedProviders = ["Service Control Manager"],
            IncludedEventIds = [7000, 7001, 7009, 7022, 7023, 7024, 7031, 7034],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-storage-disk",
            Name = "Disk, Storage & NTFS Warnings",
            Category = "Hardware",
            Description = "Disk, NTFS, NVMe, storahci, and volume errors/warnings",
            Channels = ["System"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedProviders = ["disk", "Ntfs", "storahci", "stornvme", "partmgr", "volmgr", "volsnap"],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-network-dns",
            Name = "Network, Wi-Fi & DNS Issues",
            Category = "Network",
            Description = "DNS client timeouts, TCP/IP, NDIS & link state warnings/errors",
            Channels = ["System"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning],
            TimeRange = TimeRangePreset.Last24Hours,
            IncludedProviders = ["Microsoft-Windows-DNS-Client", "Tcpip", "Ndis", "NetBT"],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-windows-update",
            Name = "Windows Update & Setup Installs",
            Category = "Updates",
            Description = "Windows Update client installations, restarts & setup servicing logs",
            Channels = ["System", "Setup"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedProviders = ["Microsoft-Windows-WindowsUpdateClient", "Microsoft-Windows-Servicing"],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-security-logons",
            Name = "Security: Logons & Failures (Admin)",
            Category = "Security",
            Description = "Successful, failed, explicit-credential logons & lockouts (4624, 4625, 4634, 4648, 4740)",
            Channels = ["Security"],
            Severities = [EventSeverity.AuditSuccess, EventSeverity.AuditFailure, EventSeverity.Information, EventSeverity.Error],
            TimeRange = TimeRangePreset.Last24Hours,
            IncludedEventIds = [4624, 4625, 4634, 4648, 4740],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-security-failed-only",
            Name = "Security: Failed Logons Only (4625)",
            Category = "Security",
            Description = "Audit failures & invalid password logon attempts (4625, 4771, 4776)",
            Channels = ["Security"],
            Severities = [EventSeverity.AuditFailure, EventSeverity.Error, EventSeverity.Critical],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [4625, 4740, 4771, 4776],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-security-accounts",
            Name = "Security: Account & Group Changes",
            Category = "Security",
            Description = "User creation, password resets, admin group edits & special privileges (4720-4732, 4672)",
            Channels = ["Security"],
            Severities = [EventSeverity.AuditSuccess, EventSeverity.AuditFailure, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [4672, 4720, 4722, 4723, 4724, 4726, 4728, 4732, 4756],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-security-audit-clear",
            Name = "Security: Audit Log Cleared & Processes",
            Category = "Security",
            Description = "Audit log clear alerts (1102, 104) & new process creations (4688)",
            Channels = ["Security", "System"],
            Severities = [EventSeverity.AuditSuccess, EventSeverity.AuditFailure, EventSeverity.Information, EventSeverity.Warning, EventSeverity.Critical],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [104, 1102, 4688],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-rdp-sessions",
            Name = "Remote Desktop (RDP) Sessions",
            Category = "Remote",
            Description = "Terminal Services session logons, reconnects & disconnects (21-25)",
            Channels = ["Microsoft-Windows-TerminalServices-LocalSessionManager/Operational"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [21, 22, 23, 24, 25],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-powershell",
            Name = "PowerShell Script & Engine Activity",
            Category = "Scripting",
            Description = "PowerShell engine start/stop & script block execution logs (400, 4103, 4104)",
            Channels = ["Windows PowerShell", "Microsoft-Windows-PowerShell/Operational"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [400, 4103, 4104],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-task-scheduler",
            Name = "Scheduled Task Runs & Failures",
            Category = "Automation",
            Description = "Task Scheduler launches, completions, action failures & warnings (100-103, 200-202)",
            Channels = ["Microsoft-Windows-TaskScheduler/Operational"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last24Hours,
            IncludedEventIds = [100, 101, 102, 103, 200, 201, 202],
            IsBuiltIn = true
        },
        new SavedViewPreset
        {
            Id = "builtin-defender",
            Name = "Windows Defender Threats & Scans",
            Category = "Security",
            Description = "Microsoft Defender threat detections, remediations & scan events (1006-1008, 1116, 1117)",
            Channels = ["Microsoft-Windows-Windows Defender/Operational"],
            Severities = [EventSeverity.Critical, EventSeverity.Error, EventSeverity.Warning, EventSeverity.Information],
            TimeRange = TimeRangePreset.Last7Days,
            IncludedEventIds = [1000, 1001, 1006, 1007, 1008, 1116, 1117],
            IsBuiltIn = true
        }
    ];
}
