# ET Ducky AvProfiler

AvProfiler is a Windows tool for measuring how much latency antivirus and
other filter drivers add to file I/O. Pick a process, or capture every
process, and run a workload. The tool reports how much slower the I/O ran than
the baseline of the machine, by path, by process, and by file extension. It
also writes exclusion commands for Defender, CrowdStrike, SentinelOne, and
Sophos.

The tool is open source under the [Apache License 2.0](LICENSE). It runs
locally and has no telemetry and no cloud service. The portable build runs
without an installer.

AvProfiler is built on `Microsoft.Diagnostics.Tracing.TraceEvent`, the library
PerfView uses.

## What it does

The window has four tabs.

- "Record" starts and stops a capture. Enter a process pattern such as
  `msbuild|dotnet|node`, or leave the field blank to capture every process.
  Click "Start capture", run the slow workload, and click "Stop". The tool
  measures a baseline first and then times every file I/O request packet (IRP)
  the tracked processes issue during the capture.
- "Results" has three grids, which are Hot Paths by folder, Hot Processes by
  image name, and Hot Extensions by file extension. Each row shows the
  operation count, the total latency, the mean and 95th percentile (P95) per
  IRP, and a multiplier against the baseline. A lower panel lists every
  minifilter driver attached to the I/O stack, such as antivirus, EDR, DLP,
  BitLocker, OneDrive, and backup agents, with the vendor product name where
  the tool can identify it.
- "Recommend" gives exclusion commands for the slowest entries, one set for
  each antivirus or EDR product found in the stack. Each recommendation has a
  rationale. It also has a safety note when the target is a system folder or a
  folder of user content.
- "Help" explains minifilter drivers, why they add latency, and which
  exclusions are safe.

The measurement is deterministic. Each IRP is timed in microseconds, and the
grouping and ranking are arithmetic over the timings. There is no AI.

A report can be saved as JSON with "Save report...", and "Compare to saved..."
compares the current capture against a saved report.

## Why this exists

Every minifilter driver attached to a volume adds to the time a file operation
takes. AvProfiler measures that time for each IRP the tracked processes issue
and compares each folder and process against the baseline of the machine. The
result is an exclusion list based on measurements of your workload and your
filter drivers.

Findings the tool is built to surface:

- A build output folder (`bin\`, `obj\`, or `target\`) runs at 50 to 200 times
  the baseline latency because every `.obj` and `.pdb` file gets an on-access
  scan.
- A local package cache (npm, NuGet, or Maven) is scanned again on every read,
  although the package manager already checked its integrity.
- A `.git` folder with thousands of small object reads pays the scan cost for
  each file.
- Every write from a development tool (msbuild, dotnet, or node) is scanned
  because the antivirus does not treat it as a known process.

## Download

Signed Windows executables are published on the [Releases](../../releases)
page in two forms.

`ETDucky.AvProfiler.exe` is a portable single-file build. Download it, open
its Properties, tick "Unblock" to clear the mark of the web, and run it.
Nothing is installed. Delete the file to remove it.

`ETDuckyAvProfilerSetup-<version>.exe` installs the same executable to
`C:\Program Files\ETDucky\AvProfiler` with a Start Menu shortcut and a
Programs and Features entry, for deployment tools that expect an installer.
The first line below installs silently and the second uninstalls silently.

```
ETDuckyAvProfilerSetup-<version>.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-
"C:\Program Files\ETDucky\AvProfiler\uninstall\unins000.exe" /VERYSILENT /NORESTART
```

A detection rule can read `DisplayVersion` under
`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A292B9D4-26F9-4FDB-B339-B4D132C714CB}_is1`
in the 64-bit registry view. `SHA256SUMS.txt` on the release has the hash of
each file.

The tool requires Administrator because kernel ETW sessions and `fltmc`
require it. The manifest requests elevation, so Windows shows one UAC prompt
at launch.

## Build from source

Building requires Windows 10 version 2004 (build 19041) or later and the .NET
10 SDK.

```powershell
git clone https://github.com/trucule/ETDucky.AvProfiler.git
cd ETDucky.AvProfiler
dotnet build -c Release
```

The command below publishes a self-contained single-file executable.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Packages are restored in locked mode in CI against the committed
`packages.lock.json` files. A dependency that resolves differently from the
lock file fails the build. Update a lock file by running `dotnet restore` and
committing the result.

## Tests and quality gates

```powershell
dotnet test tests/ETDucky.AvProfiler.Tests -c Release
python tools/check-ccn.py
```

The complexity check needs `pip install lizard`. CI runs both commands on
every push and pull request and holds the code to four rules:

- Warnings are errors, at the analyzer level set in the project file.
- No function is above cyclomatic complexity 15.
- The tests pass.
- The mutation score is at least 95 percent.

For the mutation score, Stryker.NET makes small edits to the logic files named
in `tests/ETDucky.AvProfiler.Tests/stryker-config.json` and reruns the tests.
An edit that no test notices counts against the score. The CI log names each
one. To run it locally, install the tool with
`dotnet tool install -g dotnet-stryker` and run `dotnet stryker` in the test
project folder.

The window and the live ETW capture code are not mutation tested, because unit
tests cannot reach them.

## How it works

### IRP latency capture

The window drives a private kernel ETW session (System Trace Provider Group,
Windows 8 and later) with two providers enabled.

| Provider | Captured |
|---|---|
| `Microsoft-Windows-Kernel-FileIO` | Create, Read, Write, Cleanup, and Close, matched by IRP |
| `Microsoft-Windows-Kernel-Process` | Process start and exit, for following child processes |

For every file operation the tool stores the event that issues the IRP under
its `IrpPtr` value. It matches that event to the completion event of the same
IRP and takes the time between the two. The result is the total time the
operation spent in the kernel I/O stack, which includes every minifilter
driver attached to the volume.

`ProcessTracker` keeps the set of tracked process IDs. A process joins the set
when its image file name matches the pattern or when its parent is already
tracked, so the children of a build tool or a service are followed. Every
event is filtered against the set before it is recorded. A blank pattern or
`*` captures every process.

The session is a private kernel session and does not use the legacy
`NT Kernel Logger`. It coexists with PerfView, xperf, ProcDelta, Provider
Explorer, the ET Ducky agent, and other ETW capture tools. The host limit is 8
concurrent kernel sessions.

### Baseline probe

Before the capture starts, the tool runs a synthetic workload in the `%TEMP%`
folder. The workload is 20 rounds of create, write, close, open, read, close,
and delete on small files. Each operation is timed with `Stopwatch`. The tool
takes a 20 percent trimmed mean, so one interrupted round does not change the
result.

The aggregator divides the latency of each hot entry by the baseline mean. A
multiplier of 1.0 means the entry was no slower than the everyday I/O of the
machine, and 50.0 means it was 50 times slower. The multiplier is comparable
across SSDs, hard disks, encrypted volumes, and virtual machines without
knowing the usual latency of the hardware.

The probe runs through the same minifilter stack as the workload, so the
baseline already includes the everyday antivirus overhead. The multiplier
therefore shows the cost above that overhead and understates the full cost of
the filter drivers.

### Aggregation

Captured IRPs are grouped by folder (Hot Paths), by process image name (Hot
Processes), and by file extension (Hot Extensions). Each group reports a
count, the total latency, the mean, the P95, and a baseline multiplier
weighted by the mix of operations in the group, because a Create costs more
than a Read on most stacks. Groups are ranked by total latency. Twenty Creates
of 50 microseconds each are not worth an exclusion. Thirty thousand Creates of
2 milliseconds each are.

### Minifilter enumeration

The tool runs `fltmc.exe filters` to list every minifilter registered on the
host. It matches each driver name against a built-in table of known antivirus,
EDR, and utility products to get a vendor label such as CrowdStrike Falcon,
Microsoft Defender, SentinelOne, Sophos, or ESET. A driver the table does not
contain is listed with the vendor "(unknown)", which helps find an unexpected
filter such as a DLP, file sync, or backup agent.

### Exclusion command generation

For each hot entry above 3 times the baseline, the recommender writes
exclusion commands for each vendor.

| Vendor | Output |
|---|---|
| Defender | PowerShell `Add-MpPreference` with `-ExclusionPath` or `-ExclusionProcess` |
| CrowdStrike | Falcon console navigation and the exclusion pattern |
| SentinelOne | Management console navigation, the path, and the mode |
| Sophos | Sophos Central navigation and the exclusion value |
| Generic | The path or process, for an antivirus not listed above |

When the hot entry is a known development tool, such as msbuild, dotnet, node,
gcc, clang, or git, the recommender prefers a process exclusion to a path
exclusion because its scope is narrower. When the hot path is under a system
folder (`C:\Windows`) or a folder of user content (`Downloads`, `Desktop`, or
`Documents`), the recommendation carries a safety note.

## Architecture

```
ETDucky.AvProfiler/
|-- MainForm.cs                     Four tabs: Record, Results, Recommend, Help
|-- Program.cs
|-- HelpText.cs                     Content of the Help tab
|-- app.manifest                    requireAdministrator
|-- app.ico
|-- Models/
|   |-- IrpLatencyEvent.cs          One observed I/O operation and its duration
|   |-- CaptureSession.cs           Lock-free queue of captured events
|   |-- HotEntry.cs                 One row of aggregated statistics
|   |-- MinifilterInfo.cs           One registered filter driver and its vendor
|   |-- ExclusionRecommendation.cs  Exclusion commands for each vendor
|   |-- CaptureSummary.cs           Top-level result
|   `-- PathNormalizer.cs           Device path to DOS path, and file extension
|-- Services/
|   |-- ProcessTracker.cs           Tracked PID set and child following
|   |-- IrpLatencyCapture.cs        ETW session and IRP matching
|   |-- BaselineProbe.cs            Baseline measurement from a synthetic workload
|   |-- HotEntryAggregator.cs       Groups and ranks events into the three grids
|   |-- MinifilterEnumerator.cs     Minifilter list from fltmc
|   |-- VendorMapper.cs             Driver name to vendor product
|   |-- ExclusionGenerator.cs       Hot entries and vendors to exclusion commands
|   `-- ResultExporter.cs           JSON save and load
|-- tests/
|   `-- ETDucky.AvProfiler.Tests/   xunit tests and the Stryker configuration
`-- tools/
    `-- check-ccn.py                Complexity gate run by CI
```

The project has no external services and no reference to `ETDucky.Core`. It
builds on its own.

## Caveats

- Windows only. ETW is a Windows subsystem.
- Administrator required. Kernel sessions and `fltmc` both need it.
- The host limit is 8 concurrent kernel sessions. The tool uses a private
  kernel session and coexists with PerfView, xperf, ProcDelta, the ET Ducky
  agent, and other ETW capture tools. "Start capture" fails only when all 8
  slots are in use.
- IRP latency is the latency of the whole stack. ETW does not report how much
  each minifilter contributed. The tool can report that an IRP took 50 ms and
  that CrowdStrike, Defender, and Sophos are all installed, but it cannot
  assign the 50 ms to one of them.
- The baseline is measured through the antivirus stack, so the multiplier
  already leaves out the everyday antivirus overhead. Do not read the
  multiplier as a comparison of the machine with and without antivirus.
- The recommendations carry no security warranty. Every exclusion trades
  security for performance. The tool flags system paths and folders of user
  content, but it cannot evaluate your threat model. Review each exclusion
  before applying it.

## Relationship to ET Ducky

ET Ducky (https://etducky.com) is a commercial endpoint management platform.
Its agent uses ETW on Windows and eBPF on Linux for continuous kernel
observability across a fleet, with AI-assisted diagnosis. AvProfiler is the
standalone, manual, single-machine version of one investigation the agent runs
continuously. The two are independent repositories.

## License

[Apache License 2.0](LICENSE). Free for any use, commercial or otherwise, with
a patent grant and trademark protection. See LICENSE for the full terms.

Contributions submitted as pull requests are accepted under the same license.
By submitting a pull request you confirm you have the right to license your
contribution this way.

## Contributing

Pull requests are welcome. The codebase is small. Useful directions:

- More vendor templates in `VendorMapper.cs` and `ExclusionGenerator.cs`, with
  the console paths and exclusion formats of Trend Micro, McAfee, Bitdefender,
  and Kaspersky.
- Latency attribution for each minifilter. It needs either driver
  instrumentation that a user-mode tool cannot ship or two captures with
  different filters unloaded. The second approach has its own assumptions.
- A set of recorded baselines for common development workloads, such as a
  `dotnet build` of a representative solution, an `npm install` of a Node
  monorepo, and a Visual Studio open and restore.
- CSV export beside the JSON export.
