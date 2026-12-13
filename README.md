# EventLens — Modern Windows Event Log Studio

EventLens is a modern, high-speed WPF (.NET 8) GUI replacement for the legacy Windows Event Viewer (`eventvwr.msc`), built directly on top of Windows' native Event Log engine (`System.Diagnostics.Eventing.Reader` / `wevtapi.dll`).

## Key Features
- **Multi-Channel Unified Timeline & Offline `.evtx` Support**: Browse all 1,100+ local Windows Event Log channels (`Application`, `Security`, `System`, `Setup`, `ForwardedEvents`, `Windows PowerShell`, and nested `Applications & Services Logs`), check multiple channels to merge them chronologically, or open/drag-and-drop multiple `.evtx` files.
- **Interactive Severity Timeline Histogram**: Stacked severity distribution chart with hover inspection and click/drag time-window zooming.
- **High-Speed Virtualized Stream & Lazy Template Formatting**: Loads thousands of records quickly without stalling on publisher DLL lookups, resolving formatted event descriptions asynchronously in the background with structured `<EventData>` fallback for offline `.evtx` files from other hosts.
- **Real-Time Live Tailing (`EventLogWatcher`)**: Stream incoming events live with Pause/Resume buffering.
- **17 Built-in Common Search Presets + Visual Facets + Native Windows XPath 1.0**:
  - One-click common queries for boot/power crashes, application crashes, `.NET` errors, service failures, disk/NTFS warnings, network/DNS issues, Windows Update, Security logons/failed logons/account changes/audit clearing, RDP sessions, PowerShell, Task Scheduler, and Defender.
  - Instant debounced search with Regex (`.*`) and Case (`Aa`) toggles.
  - Severity filter pills (`Critical`, `Error`, `Warning`, `Information`, `Verbose`, `Audit Success`, `Audit Failure`) with live counts.
  - Right-click context menu to include/exclude Event IDs, Providers, or `<EventData>` field values.
  - Built-in XPath drawer showing the compiled XPath query with full custom XPath execution.
- **Auto-Open 4-Tab Structured Event Inspector**:
  - Automatically opens when clicking any event row, with **Overview**, **Event Data**, **XML** (syntax-highlighted), and **JSON** tabs.
- **Settings, About & Local Storage**: Configure default theme, time window, record limits, auto-open inspector, and background template resolution; all settings, custom views, and bookmarks are persisted locally under `%LocalAppData%\EventLens\` with zero telemetry.
- **Exports & Elevation**: Export filtered results to **CSV**, **JSON**, or native **`.evtx`**, plus one-click **Restart as Administrator** when inspecting protected channels like `Security`.

## Credits
Designed and Developed By Sam — In partnership with Gradix Technologies

## Project Structure
- [EventLens.sln](EventLens.sln)
- [src/EventLens.Core](src/EventLens.Core/EventLens.Core.csproj) — Event Log query engine, XPath 1.0 compiler, XML/JSON parser, filtering, timeline aggregator, export, and user storage.
- [src/EventLens.App](src/EventLens.App/EventLens.App.csproj) — .NET 8 WPF studio UI with Obsidian Dark & Daylight Light themes.
- [tests/EventLens.Core.Tests](tests/EventLens.Core.Tests/EventLens.Core.Tests.csproj) — Automated tests for XPath generation, XML parsing, filtering, timeline bucketing, export, and live Event Log queries.

## Build & Run
```powershell
dotnet build EventLens.sln -c Release
dotnet run --project src/EventLens.App/EventLens.App.csproj -c Release
dotnet run --project tests/EventLens.Core.Tests/EventLens.Core.Tests.csproj -c Release
```

## Portable Single-File Executable
Generate a standalone portable `EventLens.exe` (bundles the .NET 8 Desktop runtime — runs on any Windows 10/11 x64 PC without preinstalled dependencies):
```powershell
.\publish-portable.ps1
# Output: publish\portable\EventLens.exe
```
Or build the lightweight framework-dependent single-file `.exe` (requires .NET 8 Desktop Runtime on the target machine):
```powershell
.\publish-portable.ps1 -FrameworkDependent
# Output: publish\lite\EventLens.exe
```

> **Note:** On Windows systems enforcing **Smart App Control / Application Control (WDAC)**, unsigned locally built `.exe` / `.dll` binaries may be blocked with `0x800711C7` / `Win32Exception (4551)` until signed with a trusted certificate or explicitly permitted by your system policy.
