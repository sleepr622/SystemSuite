# v0.1.5 test report

> Historical record for v0.1.5 and early 0.1.6-dev. For current results, see PROGRESS.md.

**Status** — Windows validation pending. Both x64 packages compiled on Linux with the .NET 10.0.405 SDK. The portable bundle was checked for its single-file runtime, managed assemblies, WPF and native rendering components. No signing or installation was performed.

**Headless checks passed** — Automatic and pinned adapter choices, failover, offline state, utilization math, rate units, fixed-size top five versus sorting, scheduler ticks, minimized cadence, restore, failure timestamps, no overlapping RAM read, stale indication with independent CPU updates, recovery and close cancellation. The harness uses substitute controls and providers. Its results do not measure Windows rendering, hardware accuracy, RAM savings or actual UI response time.

## Previous physical baseline from v0.1.3 (10 minute run)

| Mode | CPU share | Private MiB | Total MiB | Seconds |
| --- | ---: | ---: | ---: | ---: |
| Visible | 0.067% | 83.40 | 165.70 | 601.4 |
| Minimized | 0.012% | 84.84 | 167.31 | 601.2 |

Use TEST-FIRST.txt. Repeat under similar conditions and compare the same package type. Measure more than once before claiming a change. Record UI clipping, keyboard focus, screen reader labels, actual process exit, selected adapter accuracy, performance and trends locally. The new column values are unmeasured until a Windows run.

## Optional delayed RAM test

In PowerShell, from the lightweight build folder with the application closed

```powershell
$env:PERFORMANCE_STUDIO_TEST_DELAY_RAM = "1"
try { Start-Process .\PerformanceStudio.exe }
finally { Remove-Item Env:PERFORMANCE_STUDIO_TEST_DELAY_RAM }
```

Leave the app visible. The second memory read waits ten seconds. Check for stale status around four seconds, CPU updates throughout and memory recovery around twelve seconds. Relaunch normally before benchmarking.

The v0.1.5 headless run produced 32 passing assertions, including repeated scheduler checks. New coverage includes CPU-only availability, independent peaks, expiration at 60 seconds, disappearing hardware and no supported sensors. No live hardware tests were performed.

## Phase 2A preparation - 2026-12-25
- Windows Features completed the Sandbox change; reboot is required and has not yet occurred. Sandbox launch and guest tests are unverified.
- Release build of the copied Sandbox-Work project succeeded with --no-restore. This is v0.1.6 work in progress; the project file still declares version 0.1.5.
- SystemSuite-Lab.wsb requests 8192 MB, disabled networking and clipboard, and a read-only dedicated test folder. XML parsed; effective configuration is untested.
- Four framework-dependent application files were staged; SHA256-Sandbox-FrameworkDependent.txt in Sandbox-Work records their hashes. The executable is NotSigned. A self-contained package is not yet prepared.
- Earlier simulated tests passed; the later updated harness and host GUI were blocked by Application Control. No policy was changed or bypassed. GUI, native GPU, sensor accuracy, resource usage, and physical hardware remain untested.
- Next: finish Sandbox installation after an approved reboot, verify its policy and configuration, then test only where permitted. An approved signing path remains unresolved.

## Sandbox GUI smoke observation - 2026-12-25
- User manually launched the earlier self-contained v0.1.5 build in Sandbox, observed it for about 60 seconds, minimized/restored it, and closed it. No visible crash or error occurred.
- CPU, memory, process, temperature and GPU timestamps advanced. GPU showed a LUID and 0.0%; AMD GPU temperatures showed 47-48 C. Network and CPU temperature displayed unavailable with explanations.
- This was a GUI smoke check only: it did not establish sensor accuracy, unsupported GPU fallback, performance targets, or physical-hardware behavior.
- The new 0.1.6-dev staging build has not been run or smoke-tested. Its new regression tests compiled but have not executed. Host Application Control blocked prior newly built binaries; no override was attempted.
