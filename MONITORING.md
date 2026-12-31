# SystemSuite monitoring decisions

AMD describes selecting metrics, sampling them at intervals, graphing history and logging on request. ADLX exposes distinct GPU samples including hotspot, board power and VRAM. Ryzen Master offers separate CPU monitoring. No proprietary binary was inspected. These public interfaces describe achievable behavior, without establishing Adrenalin's internal implementation.

## Apply the pattern selectively

- Performance Studio now uses background reads, independent refresh periods, stale status and reduced minimized work. Temperature reads are informational. Prioritize a per-device picker and bounded recent temperature history after validating source identity. Keep units, source, acquisition time and sensor meaning together. A fresh poll does not establish that the driver refreshed its data.
- For graphics diagnostics, compare frame times, clocks, utilization, power and temperature under the same workload before suggesting throttling. Check feature availability per device. Investigate ADLX, NVIDIA NVML and Intel PresentMon separately only where Windows leaves gaps. Keep optional components out of the base install. Measure battery wakeups on hybrid laptops.
- For CPU, process, RAM, disk and network, use Windows counters. Compare matched idle and active windows, count failed samples and show uncertainty. Avoid collecting process names in exports. Keep snapshots local and opt-in.
- For updates and optimization, separate observation from action. Show a proposed change and rollback steps. Repeat the same workload afterward. Require independent evidence before changing drivers, power or cooling. Never tune from shared memory.
- Network Intelligence can reuse trend charts, freshness, adapter selection and cooldowns for authorized UniFi statistics. Keep credentials and network data in that application.
- Vault Studio can reuse status and accessibility controls only. Exclude secrets and account data from telemetry, logs, voice and overlays. Atlas can later read a sanitized performance snapshot on demand. No microphone or cross-app data service in this build.

## Release checks

Test Intel integrated graphics, AMD discrete, NVIDIA discrete, hybrid laptops and an unsupported VM separately. Compare named sensors at idle and under normal use, then minimize, restore, sleep and resume. Verify absent sharing, stale data, no fabricated zeros, no new services, normal exit and overhead versus v0.1.3. Record untested combinations explicitly.

## Public references
- https://www.amd.com/en/resources/support-articles/faqs/DH3-038.html
- https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/performance-monitoring/iadlxgpumetrics/
- https://www.amd.com/en/developer/ryzen-master-monitoring-sdk.html
- https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/d3dkmthk/ns-d3dkmthk-_d3dkmt_adapter_perfdata
