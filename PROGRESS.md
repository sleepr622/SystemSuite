# Session 1 - Performance Studio v0.1

Date: 2026-12-21 UTC (2026-12-20 local). Build: Release, framework-dependent, release-20261220-232627. Previous local publish preserved.
Platform: physical Windows PC; Windows 11 Pro build 26300 x64, app x64; .NET SDK 10.0.405 and Git 2.56.1. Launch shell had medium integrity, administrators group deny-only. Runtime: .NET 10 Windows Desktop Runtime x64.
Workload: interactive desktop with other apps open, no load generator. Idle observation was a short visible-app sample, not an isolated benchmark or baseline.

## Readings and tests

* Minimal WPF window built first. Release build and fresh local publish passed.
* Comparison at about 23:26:39 local: dashboard CPU 4.8% vs Windows counter 3.0% (different intervals); RAM used 15.36/31.93 GiB vs Windows 15.37/31.93 GiB; system drive free 468.86/930.44 GiB vs Windows 468.86/930.44 GiB. CPU is time-varying.
* Published copy showed collecting then ready states. Simulated missing memory provider showed Unavailable with a reason while other cards continued. Test environment variable removed from shell.
* Minimized: sample time held over six seconds, then advanced on the 15-second cadence; restore advanced the sample. Close left no PerformanceStudio process.
* Manual keyboard navigation: CPU, RAM, drive, processes, adapter, Refresh in order with visible focus. Unique automation names specified in XAML; screen-reader behavior not assessed.
* Short visible idle observation: 0.557% total machine CPU over 10.0 seconds, normalized across 16 logical CPUs; working set 131.9 MiB at end. One observation, not a claim of gains.
* Additional published-copy UI Automation tests simulated CPU, disk, process and adapter provider failures separately: each target was Unavailable, other cards remained Ready, and each copy exited.

## Failed, skipped, limitations

No failed core tests observed. Stale-state triggering, a separate standard account, and screen-reader testing were not exercised; non-elevated medium-integrity launch was exercised. GPU was not implemented. Adapter throughput was seen at 0.0 KiB/s on the selected local interface; nonzero throughput and independent counter agreement were not checked. The selected interface may be virtual. Multi-processor-group behavior was not tested.
Blocker: no core blocker observed on this PC; skipped validation remains pending. Exact paths and logs stay local.
Next step: in a future session, verify stale handling with controlled provider delays.
Git identity was supplied for a one-time local commit; no persistent Git configuration was changed.

## Session 1.5 · Refresh candidate 0.1.1

Separated card scheduling, added per-card successful timestamps, delayed RAM simulation and headless regression tests. Release build and headless checks passed. Physical Windows validation pending. See SESSION\_1\_VALIDATION.md before promoting the build. No system changes or new package dependencies.

## 0.1.2 candidate

Added gateway-aware adapter selection, a process-only adapter override, and optional measurement script. See SESSION\_1\_VALIDATION.md and TEST-FIRST.txt. Windows validation pending.

## v0.1.3 | Dashboard refinement

Compact WPF dashboard, utilization meters and recent sample charts, per-session theme and network controls, footer overhead and bounded top-five process ranking. Lightweight and portable builds published, scheduler and metric logic tested. Check SESSION\_1\_VALIDATION.md for the physical baseline and pending Windows checks. No new milestone started.

## v0.1.4 candidate

Added independent temperature sampling at two seconds visible and 15 seconds minimized. Synthetic package, age, unit, corrupt length and sentinel checks passed alongside scheduler tests. No physical verification yet. Validate Windows driver layout, missing-provider behavior, overhead, sleep/resume and hybrid graphics. Treat software-only tests as insufficient for vendor compatibility claims.

## v0.1.5 candidate

Corrected the missing GPU notice on CPU-only feeds. Added rolling sampled peaks, separate Windows adapter and shared sensor keys, and an age label for shared readings older than two seconds. Passed synthetic checks for independent peaks, expiration, disconnect and missing sensors. Real hardware and overhead remain unverified.

## v0.1.6 work in progress

GPU engine parsing, bounded aggregation, a PDH wildcard reader and an experimental LUID-labelled card are drafted. App and harness compile; earlier simulated checks passed. A newer harness run was blocked by Windows Application Control (Refresh.dll, 0x800711C7). PDH acquisition, GUI and physical comparisons remain unvalidated. LUIDs are not hardware names and idle adapters may not appear. No policy changes or bypass.

## Release integrity roadmap

Select a trusted signing process, protect keys, and timestamp releases. Publish SHA-256 hashes and provenance; verify signatures and hashes. Validate signed releases in an authorized Windows environment without weakening application-control policy.

## Phase 2A preparation - 2026-12-25

* Windows Features completed the Sandbox change; reboot is required and has not yet occurred. Sandbox launch and guest tests are unverified.
* Release build of the copied Sandbox-Work project succeeded with --no-restore. This is v0.1.6 work in progress; the project file still declares version 0.1.5.
* SystemSuite-Lab.wsb requests 8192 MB, disabled networking and clipboard, and a read-only dedicated test folder. XML parsed; effective configuration is untested.
* Four framework-dependent application files were staged; SHA256-Sandbox-FrameworkDependent.txt in Sandbox-Work records their hashes. The executable is NotSigned. A self-contained package is not yet prepared.
* Earlier simulated tests passed; the later updated harness and host GUI were blocked by Application Control. No policy was changed or bypassed. GUI, native GPU, sensor accuracy, resource usage, and physical hardware remain untested.
* Next: finish Sandbox installation after an approved reboot, verify its policy and configuration, then test only where permitted. An approved signing path remains unresolved.

## Stabilization work in progress - 2026-12-25

* Separate work copy created from Sandbox-Work; 16 .cs/.xaml/.csproj files under PerformanceStudio and tests matched the original source by hash, excluding bin/obj and other file types.
* Project version is 0.1.6-dev; UI subtitle reads assembly informational version. GPU PDH priming is distinguished from unavailable failures. Three simulated GPU aggregation regressions were added.
* Release application and Refresh test project compiled successfully. New tests have NOT run; host Application Control blocked newly built app and harness previously. No policy was changed or bypassed.
* Local-cache win-x64 restore and self-contained publish succeeded to staging-0.1.6-dev-unvalidated. The adjacent SHA-256 manifest covers 401 staged files. This is a WIP artifact, not a validated release candidate.
* Outstanding: validate hardware identity/model mapping, investigate duplicate AMD temperatures without merging distinct sensors, test GPU state transitions and hardware behavior, implement manually initiated read-only diagnostics, and complete validation before release.
* A temperature-summary regression was added for exact-key deduplication and preservation of equal-valued distinct device/sensor keys; Refresh rebuilt successfully, but it has not run.
* The unvalidated 0.1.6-dev publish was copied to SystemSuite-Sandbox-Test\\0.1.6-dev-unvalidated without overwriting the earlier build. All 401 copied files matched the adjacent source manifest.

Sandbox follow-up (2026-12-28): The xamlfix WIP opened in Sandbox and refreshed for about 60 seconds. The user minimized, restored and closed its window without a visible error.

The mapped copies matched by hash (xamlfix 401 files; Refresh harness 192). In Sandbox, earlier synthetic checks passed, but the harness stopped at "60 visible ticks + initial load" (Program.cs:161); later checks did not run. Guest smoke is not physical-hardware or release validation.

## HWiNFO version 2 fix - 2026-12-31

* Problem: with HWiNFO 8.60 sharing on, the CPU temperature stayed unavailable. The reader accepted only format version 1 and rejected mappings over 4 MiB; HWiNFO now uses version 2 and maps about 15.5 MiB.
* Fix: accept versions 1 and 2, and copy only the bytes that hold readings. The 4 MiB limit now applies to that copy. Unknown versions are still rejected.
* Tests: the version 2 test failed before the fix. The full Refresh harness then passed, with five new checks.
* Physical PC, near idle: CPU (Tctl/Tdie) and CPU Die (average) followed HWiNFO across 11 paired samples. Mismatches occurred when a sample fell between updates. Own use was 0.22% CPU and 89 MiB private working set over 45 seconds, above the 75 MiB design goal.
* The app shows HWiNFO's own CPU value, so this checks the display, not the sensor itself. Load, sleep/resume and long runs remain untested. The build is unsigned.

## v0.1.7-dev Optimize page - 2026-12-31

* Added a report-only Optimize page at the user's request: memory by app, startup entries and optional Windows apps. It has no action that changes Windows.
* Tests: the full Refresh harness passed on the physical PC with 56 checks, 12 of them new. The page also opened, refreshed, changed theme and closed in Windows Sandbox, before the final advice and column changes.
* Physical PC, with Smart App Control turned off by the user: startup counts (11 on, 25 off) and optional apps (13) matched separate PowerShell checks. No App Control block was logged.
* Own use over 15 seconds on the page, with the tests running during part of it: 0.23% CPU, 173 MiB working set and 121 MiB private memory. One short observation.
* Not tested: load, sleep/resume, long runs, screen readers and other PCs. No independent review yet. The build is unsigned.

## v0.1.8-dev change log and undo - 2026-12-31

* Added the change log, preview, undo and interruption recovery for current-user startup entries. No button uses them, so the app remains read-only.
* The full Refresh harness passed on the physical PC with 82 checks, 26 of them new and in memory. The PC's startup settings were identical before and after.
* Windows Sandbox, real registry: turning off and undoing restored the exact earlier values. The process was killed before and after the write; both cases were identified afterwards, and the applied change was undone.
* The 0.1.8-dev build opened and closed normally on the physical PC.
* Sign-in test on the physical PC passed the same day (one run): Windows ran the entry left on and skipped the one turned off. Undo and cleanup then removed both test entries.
* Not tested: power loss, all-user entries, Store app startup tasks and app removal. No independent review yet. The build is unsigned.

## v0.1.9-dev Turn off and Undo buttons - 2026-12-31

* Connected the change log and undo to the Optimize page at the user's request, for the current user's own startup entries only. The app is no longer read-only: this is its one change, and it needs a confirmation.
* The full Refresh harness passed on the physical PC with 84 checks.
* Windows Sandbox click-through: No changed nothing, Yes turned the entry off, Undo was still offered after reopening and restored the exact value, undo refused after an outside change, and a damaged log removed every button.
* Physical PC: four entries offered a button. None was pressed, and startup settings were unchanged.
* Not tested: load, long runs, screen readers and pressing the buttons on a real app. No independent review yet. The build is unsigned.

## v0.1.10-dev startup safety fixes - 2026-12-31

* Fixes three findings from the review of `456b0ee`: a startup target could change after confirmation, protection relied on a few names, and the change lock covered only one Windows session. Records now also hold the exact target.
* The full Refresh harness passed on the physical PC with 94 checks.
* Windows Sandbox: 24 live checks passed using the real signed Gemini and Ollama programs. Unsigned, edited and wrong-publisher copies, added arguments, swapped programs and changed shortcuts were refused.
* Sandbox click-through: decline, confirm, reopen and undo worked. A swap while the confirmation was open changed nothing, and Undo was withdrawn after a swap.
* Physical PC: only Gemini and Ollama offer a button. None was pressed, and startup settings were unchanged.
* Not tested: two Windows sessions at once, a real app update, and pressing the buttons on a real app.
* Still open from the review: memory labels, temperature snapshot consistency and sleep/resume. The build is unsigned.

## v0.1.11-dev remaining review findings - 2026-12-31

* Memory by app shows RAM in use and reserved memory separately, and orders apps by RAM in use.
* HWiNFO data is used only if two copies in a row match, with one retry. This also catches readings that change while the header stays the same.
* CPU, network, GPU and own-usage readings start again after sleep or a gap of more than a minute. The CPU and network calculations moved to Deltas.cs so they can be tested.
* The full Refresh harness passed on the physical PC with 112 checks, including simulated sleep, half-finished sensor updates and 20,000 damaged headers.
* Physical PC: RAM figures matched the Windows counters, dashboard CPU was 0.14% over 20 seconds, private memory was 120 MiB, and startup settings were unchanged.
* Not tested: a real sleep and wake, and the new temperature read against a running HWiNFO. The GPU and own-usage resets have no test of their own. The build is unsigned.

## v0.1.12-dev one-step startup change - 2026-12-31

* Second review of 0.1.11: closed the gap between the last check and the registry write by using a registry transaction. Corrected the "reserved" label to "committed". Unsettled interrupted changes are now shown, and no longer fill up the log.
* The full Refresh harness passed on the physical PC with 116 checks. Windows Sandbox passed 30 live checks and the click-through.
* Contention test in the Sandbox: another writer fought over the same entry for 8 seconds. 507 writes went through, 512 were refused and no outside change was lost.
* GPU load on the physical PC (RX 6700 XT, about 20 seconds): the app read 99 to 100% and Windows 98.5 to 100.2%. GPU temperature rose from 44 to 48 °C. App CPU was 0.25%.
* Private memory was 105 MiB after 20 seconds, above the 75 MB goal. Turning off concurrent GC and PGO and conserving memory gave 101 MiB, so those settings were not adopted.
* Not tested: pressing the buttons on a real app. The build is unsigned.
* One-hour run on the dashboard, 12:06 to 13:06, 120 samples: private memory rose from 120 to about 126 MiB in the first 20 minutes, then stayed level. Handles and threads were steady, and average CPU was 0.07%.
* Real sleep and wake with 0.1.12 open: asleep about 32 seconds from 13:58:10 to 13:58:42. When checked two minutes later the app was still running and every reading was live. The user watched the wake and reported no spike.
* HWiNFO running: CPU (Tctl/Tdie) and die average appeared, at about 51 to 61 °C, and kept updating.

## MSIX package review follow-up (2026-12-31)

* Labels: README and TEST-FIRST.txt now say 0.1.12-dev. SESSION_1_VALIDATION.md stays a v0.1.5 report and is marked as historical. The placeholder wording was removed from the package description.
* Checked: a separate x64 Release package built with these changes. It has 475 files, includes the .NET runtime and is unsigned. Only the manifest, the block map and the rebuilt app DLL differ from the previous package.
* Tag mismatch: the public v0.1.5 tag points to 847c343, whose project version is 0.1.12-dev.
* Not done: installing or running the package; testing Turn off and Undo in it; Store identity; real logos and an exe icon; Store approval of unvirtualizedResources.
