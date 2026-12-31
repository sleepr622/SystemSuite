# Performance Studio v0.1.12-dev

Local, standard-user WPF monitoring dashboard. No external packages, telemetry, installation service or AI runtime. See TEST-FIRST.txt to run. PROGRESS.md has the current test results; SESSION_1_VALIDATION.md is the older v0.1.5 report. Keep earlier builds separate.

## Reproduce on Windows x64

Use the .NET 10 SDK from the source root. The two publish commands target new output folders. Preserve earlier files.

```powershell
dotnet run --project .\tests\Refresh -c Release
$dest = Join-Path $env:USERPROFILE ("SystemSuite-builds\0.1.12-dev-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
if (Test-Path $dest) { throw "Choose a fresh folder" }
dotnet publish .\PerformanceStudio -c Release -r win-x64 --self-contained false -p:DebugType=None -o "$dest\light"
dotnet publish .\PerformanceStudio -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false -p:DebugType=None -o "$dest\portable"
```

The portable build extracts native components locally when launched. Rebuild with patched runtime releases to keep that distribution current. The lightweight build uses the installed .NET 10 x64 Desktop Runtime.

## MSIX packaging scaffold

No solution existed in this repository, so `PerformanceStudio.sln` was added. It contains the WPF app, the Refresh tests, and `PerformanceStudio.Package`, a Windows Application Packaging Project. Open the solution in Visual Studio on Windows with the MSIX Packaging Tools, choose the x64 platform, and build or deploy `PerformanceStudio.Package`. That project is listed first so a fresh Visual Studio open uses it as the default startup project. `.sln` files cannot store Set as Startup Project; confirm it in Visual Studio if a `.suo` already exists.

The package includes the .NET runtime, so users do not install it separately. Builds are unsigned by default, and Windows will not install an unsigned package normally. The package is not submitted to the Microsoft Store. `Package.appxmanifest` uses TODO identity placeholders until the Store name is reserved. After reserving the name, copy Package/Identity/Name, Package/Identity/Publisher and Package/Properties/PublisherDisplayName from Partner Center into the manifest. Logo files under `PerformanceStudio.Package\Images` are generated placeholders.

Packaged desktop apps virtualize HKCU writes by default. The Optimize Turn off / Undo path writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved` inside a registry transaction. The manifest therefore declares `unvirtualizedResources` and excludes those StartupApproved keys from virtualization, with `desktop6:RegistryWriteVirtualization` disabled as the Windows 10 fallback. Both `runFullTrust` and `unvirtualizedResources` are restricted capabilities and need Store approval later. Sideload testing does not need that approval. After a packaged build, confirm with Task Manager or `reg query` from an unpackaged prompt that Turn off and Undo change the real StartupApproved values, not only the package's private view.

`.wapproj` builds need Windows and Visual Studio's Desktop Bridge targets. The existing unpackaged `dotnet publish` commands above are unchanged.

## Dashboard behavior

CPU uses GetSystemTimes delta (may cover only one processor group on very large systems). Physical RAM uses GlobalMemoryStatusEx. Drive usage comes from GetDiskFreeSpaceEx on the Windows volume. Top processes show total working set, including shared memory. Unreadable or exited tasks can be omitted. The footer uses process CPU time divided by elapsed time and logical processors plus current total working set, sampled around every five seconds. Compare private memory separately using the script.

The dashboard targets CPU every second, RAM and local adapter every two seconds, processes and own usage every five seconds, disk every 30. Minimized sampling intervals are at least 15 seconds, with drawing skipped. Restoring requests a fresh read. Since v0.1.11, CPU, network, GPU and own-usage readings start again after the PC sleeps or after a gap of more than a minute, so nothing is averaged across it. Each graph covers 30 visible positions on a 0–100% vertical scale. Failed readings leave gaps. The horizontal axis is sample order and can span a pause. A stalled provider cannot block other cards. Missing results appear as dashes, with the reason or last good time in the tooltip.

Network Auto prefers gateway-bearing interfaces and uses a virtual-adapter name heuristic. This cannot guarantee the OS route. Only up Ethernet or Wi-Fi adapters are listed. A pinned adapter stays selected when disconnected. No Windows networking settings are edited. The optional PERFORMANCE_STUDIO_ADAPTER launch variable is still supported. Byte mode scales by 1024 and bit mode uses decimal Mbps. Theme, unit and adapter selections last only for the session.

For a simulated missing collector use PERFORMANCE_STUDIO_TEST_FAIL in a test process only, with cpu, memory, disk, processes, adapter, temperature or overhead. Remove it before benchmarking. Never commit local binaries or test logs.

## v0.1.5 sensor design

Windows x64 only. Uses the public Windows SDK d3dkmthk.h layout. D3DKMTEnumAdapters2 returns adapter handles. KMTQAITYPE_ADAPTERPERFDATA gives the main temperature in tenths of a degree when implemented. Device ID queries only supply a vendor label. Enumeration numbers may change and may differ from Task Manager. Only physical index zero per logical adapter is queried. The value is not labeled junction. No vendor DLLs ship here.

Optional HWiNFO SM2 shared data (format versions 1 and 2) can supply CPU package, Tctl/Tdie, die average, GPU and hot spot readings. Only a running local provider with shared memory available can supply these extra values. The reader accepts selected original English labels, Celsius and recent timestamps (10 s). Group numbers are separate from Windows numbering. Duplicate observations can appear. Treat these values as informational. Shared memory is not authenticated. Never use it as a control input. Since v0.1.11 the data is used only if two copies in a row are identical, with one retry. No temperatures are estimated. Both sources depend on system support. No installation or configuration is automated.

The project .agents/skills directory contains reviewed C# and PowerShell guidance and licenses from https://github.com/sickn33/agentic-awesome-skills/tree/48e0c41310732af5a699763d7a98a7379ab304cb/skills . Open the extracted root in Codex to discover them. They are excluded from application builds.

The highest observed temperature per sensor over the last 60 seconds is held in process memory (up to 128 samples per sensor). History clears when a reading disappears. Windows uses adapter LUID internally, while HWiNFO groups and reading IDs are tracked separately. A group may change on restart. Different sources may represent the same GPU. No peak is inferred between polls.

## v0.1.7 Optimize page

Select Optimize to scan; Refresh scans again. It never scans on a timer or sends results. Since v0.1.9 it can turn off a startup entry; see below.

* Memory by app: grouped by process name and ordered by RAM in use. In RAM is the Process V2 "Working Set - Private" counter. Committed is PrivateMemorySize64, which can be compressed, in the page file or unused. Totals come from GetPerformanceInfo.
* Starts with Windows: Run keys, Startup folders and Store app startup tasks. On/off comes from the StartupApproved and AppModel registry data, whose format is observed rather than documented; anything unrecognized shows as Unknown. Services and scheduled tasks are not included.
* Optional Windows apps: a fixed list checked for the current user with GetPackagesByPackageFamily. Reinstall availability is not checked.

Keep advice is based on entry names, so treat it as a hint.

## v0.1.12 check and write as one step

The startup setting is written inside a registry transaction (CreateTransaction, RegCreateKeyTransacted). The app writes first, then checks the value everyone else sees and the app behind the entry, then commits. From its write until the commit, any outside change under the same StartupApproved key makes Windows cancel this app's write and keep the other one. If Windows can't start a transaction, nothing is changed.

The transaction covers the setting, not the startup entry or the program file. If either is swapped just after the check, the check after the write finds it and puts the setting back.

An interrupted change that something else also touched is listed under "Changes made here" for a week, without an Undo button. The log is still not protected against programs running as the same user. Undo limits the effect: it acts only on a verified, approved app whose current setting matches the log.

## v0.1.10 verified apps only

Turn off is offered only when the entry is a plain full path to a program on a short approved list (currently Gemini and Ollama), with no arguments, and Windows confirms an embedded signature from the expected publisher. Everything else is report-only, which replaces the wider rule described under v0.1.9.

Each change is tied to the entry's exact command, or for a shortcut its target, arguments and working folder. That and the signature are checked in the preview, again just before writing, and again afterwards; Undo does the same. If the entry was swapped during the change, its setting is put back. If an app moves or changes its startup command, Undo refuses and points to Task Manager. The signature check never goes online, so it does not detect revoked certificates. Another program running as the same user could still edit the registry or the log directly.

The change log is now version 2 and rejects version 1. The change lock covers all sessions of the same Windows account.

## v0.1.9 Turn off and Undo buttons

The Optimize page offers Turn off for the current user's own Run key and Startup folder entries, always with a confirmation that defaults to No. Undo appears while Windows still holds the value this app wrote. All-user entries, Store apps, protected and unknown entries stay report-only. This is the only change the app can make.

## v0.1.8 change log and undo

ChangeLog.cs and StartupChanges.cs can turn off one startup entry of the current user and restore it.

* Order: preview, save the log, write one StartupApproved value, read it back, save the result. The startup entry itself is never edited.
* Undo restores the exact earlier value, and refuses if something else changed the entry since.
* After an interruption, Recover compares Windows with the log and settles the status. It never writes to Windows.
* Protected, unknown and already-off entries are refused. A damaged log blocks changes and is left as it is.
* The log is plain JSON in the user's local app data. It is not protected against tampering by programs running as the same user.

`dotnet run --project tests/Refresh -c Release -- --undo` runs only the undo checks, in memory. `--live` writes to the registry and refuses to run outside Windows Sandbox.

`--signin setup`, then sign out and in, then `--signin check` and `--signin cleanup`: a manual check that Windows skips an entry this app turned off. It adds two temporary startup entries for the current user, and cleanup removes them.
