<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/arkadia-wordmark-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="assets/arkadia-wordmark-light.png">
  <img src="assets/arkadia-wordmark-dark.png" alt="Arkadia" width="360">
</picture>

# Arkadia GPU Monitor v1.0.1
Created by JT4G • https://jt4g.com

A lightweight, local-only Windows desktop utility for recording NVIDIA GPU telemetry.
Designed for Lexa and the RTX 5080, with support for selecting other NVIDIA GPUs.

## First run on Windows 11 (x64)

The Windows build workflow also produces a ready-to-run executable as an Actions
artifact when the workflow succeeds. The local build option below requires no download
of third-party tools.

1. Extract the **entire** ZIP to a writable local folder, e.g. `G:\Apps\Arkadia GPU Monitor`.
2. Double-click **Build-and-Launch.cmd**. The script uses the existing Windows
   .NET Framework C# compiler, builds a native Windows Forms executable and runs
   an offline self-test before launching. No downloads or administrator rights are needed.
3. On subsequent runs, double-click **Arkadia.GpuMonitor.exe**.
4. The self-test result is written to `self-test.txt` alongside the app.
   If compilation or the self-test fails, send the exact command window output or
   self-test result. No failed build is launched.

Requirements: Windows x64, .NET Framework 4.5+ (Windows 11 includes a newer
version), installed NVIDIA driver with nvidia-smi.exe. MSI Afterburner is optional.
There is no installer, background service, scheduled task, or network telemetry.

## Recommended first test: stock gaming baseline

- Leave MSI Afterburner at factory settings. Session labels are your notes,
  not proof that the settings are stock.
- Select the RTX 5080, label **Stock - Gaming**, and choose **1000 ms**.
- Save folder defaults to `G:\Logs\GPU` if G: exists, otherwise
  Documents\Arkadia\GPU Logs. You can change it.
- Click **START RECORDING**, minimise the app, and play a normal DMZ session
  for 30–60 minutes. Include some menu and idle transitions.
- Return to the app and click **STOP & SAVE**.
- Click **Open folder** to locate that session's files. Send telemetry.csv and
  summary.txt for analysis, and events.csv if it contains matches.
- For the original video-playback issue, run a separate **Stock - Video Playback**
  session. Keep the factory curve unchanged for now.

The "High-load" columns contain samples with reported GPU utilisation >=90%, not
the entire gameplay session. If a CPU-limited game stays below 90% GPU utilisation,
use the all-session statistics or filter the CSV by a suitable utilisation band.
Sample averages are arithmetic averages of available readings, not exact time-weighted
energy or frame-rate measurements. Each session directory is unique.

## Voltage and effective clock

The app checks available NVIDIA query fields. Some drivers do not expose voltage via
nvidia-smi. When NVIDIA doesn't provide it, the app can optionally read MSI
Afterburner's existing hardware-monitoring shared memory without changing any settings:
- Open Afterburner and enable **GPU voltage** in Settings > Monitoring if supported.
  In some versions, General > Unlock voltage monitoring must also be enabled.
  This is distinct from unlocking voltage control; do not change voltage control.
- Keep Afterburner monitoring active. A hardware polling period of 1000 ms is a
  good starting point.
- If the optional **GPU effective clock** sensor is available, enable it too.
- The shared-memory fallback is conservative: it requires exactly one detected
  NVIDIA GPU and a single Afterburner GPU that matches the selected model or PCI ID.
  It rejects stale or implausible sensor data. Sensor availability, names, privileges
  and the shared-memory layout may differ across versions.
- For missing or unsupported readings the live display shows a dash; CSV cells
  are blank, not zero. A per-row source column distinguishes NVIDIA and Afterburner.
  Effective clock is optional and is not substituted with the requested core clock.

Regular nvidia-smi reports GPU graphics clock (not necessarily effective clock).
GPU power is NVIDIA board power; it is not the total PC's outlet consumption.
Instantaneous and averaged power availability depend on the GPU and driver.

## Files made per session

- **telemetry.csv** — timestamps, GPU ID, driver, label, GPU/VRAM usage, clocks,
  voltage, power, temperatures, fans, power limit, P-state, available NVIDIA clock
  limiting reasons and high-load flag.
- **summary.txt** — sample counts, duration, all-sample and high-load min/mean/max,
  per-metric valid reading counts, limiter active/valid counts, and event-check status.
- **events.csv** — Windows System events from nvlddmkm, Display and WHEA-Logger
  (these may include non-GPU hardware events). Checked every 10 seconds and at
  session stop; event log failure is explicitly displayed, not treated as zero events.

CSV files flush as recording progresses. Closing the UI while recording requests
a normal stop and summary save. If the entire PC crashes, previous flushed rows
should normally remain, but the summary may be missing; check Windows event logs
after reboot. Driver polling can slightly affect power/idle behaviour, especially at
250 ms. For normal sessions use 1000 or 2000 ms. This is not a stress test, FPS
benchmark, or guarantee of hardware stability; there is no game injection.

## Offline demo and build validation

After building, double-click **Launch-Demo.cmd**. It shows explicitly simulated
readings and writes to a DEMO-prefixed session folder. It does not poll hardware or
Windows event logs. Do not use demo data to decide GPU tuning.

Build-and-Launch.cmd runs an embedded-brand-resource check, CSV parsing, missing-value, statistics, UUID matching,
and a short simulated recording/export self-test. Source code is included. The
development environment available for this release was Linux, without a Windows
compiler or GPU. The actual Windows build, live GPU sensors, interface appearance
and runtime behaviour must be verified on Lexa. The app uses the official crest and multi-resolution Windows icon from the supplied Arkadia brand kit, embedded at build time.

## Changes in v1.0.1

- Official raster crest in the app header and official ICO in the executable.
- Midnight navy native Windows 11 title bar, signal teal and ice-highlight brand palette.
- Automated Windows build and offline self-test workflow.
- Fixed the filename sanitisation regression that blocked the v1.0 self-test; GPU monitoring functionality remains read-only.

## Technical references

NVIDIA System Management Interface:
https://docs.nvidia.com/deploy/nvidia-smi/index.html

Afterburner optional shared-memory layout reference (public layout examples):
https://gist.github.com/yamamaya/aabfa16daf35cee4059fc0b74c83b2d8
https://github.com/yklee1008/afterburner_parser_with_RUST

No third-party binaries or copied application code are bundled. The source queries
the installed NVIDIA driver and optionally reads an existing Afterburner mapping.
