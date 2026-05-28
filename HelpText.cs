namespace ETDucky.AvProfiler;

/// <summary>
/// The text content rendered in the Help tab. Lifted out of MainForm so
/// edits to the primer don't churn the UI code.
/// </summary>
internal static class HelpText
{
    public static string Get() =>
@"ETW AVPROFILER — HELP

WHAT THIS TOOL DOES
-------------------
Measures, for each file I/O operation your tracked processes make, the
wall-clock time the I/O spent traversing the kernel I/O stack. That
stack includes every registered minifilter driver — antivirus, EDR,
DLP, backup, file-sync, BitLocker, etc. — and the latency you see is
the cumulative cost of all of them.

The unit of measurement is one IRP (I/O Request Packet). For each
CreateFile, Read, Write, Cleanup, and Close the tool sees the IRP
issued and the IRP completed and records the difference in
microseconds. A 'baseline probe' runs first, against a synthetic
workload in your %TEMP% folder, to establish what 'normal' latency
looks like on this machine. Every hot path is then reported as Nx
baseline rather than raw microseconds.


WHY MINIFILTERS CAN BE SLOW
---------------------------
A minifilter driver attaches to the I/O stack between the application
and the underlying file system. When your app calls CreateFile, the
IRP travels DOWN the stack through every attached filter; the on-disk
file system processes it; the response travels back UP through the
same filters. Most AV / EDR filters do an on-access scan in the
downward path: read the file's first few KB, hash it, look up the
hash, run signature + ML classification, decide allow/block, then let
the IRP continue.

For a small executable touched once: invisible.
For 30,000 .obj files in a clean rebuild: catastrophic.

Files that are frequently scanned heavily:
  - Executables (.exe, .dll, .com, .sys)
  - Script files (.ps1, .vbs, .bat, .cmd, .js)
  - Anything that decompresses (.zip, .tar, .gz, .7z)
  - Anything from the internet (alternate data stream Zone.Identifier)

Files that are usually scanned lightly:
  - Plain text / source code (.txt, .cs, .py, .js)
  - Already-known-good caches (some AVs cache by hash)


READING THE RESULTS TAB
-----------------------
'× baseline' is the column to watch. A value of 1.0 means the I/O on
this path is as fast as your machine's everyday I/O — there's nothing
to optimise. A value of 50 means 50x slower than baseline, which is
almost always a minifilter intercepting and scanning every operation.

'Total' is sorted descending. A path with mean = 2x baseline but a
million operations dwarfs a path with mean = 500x baseline but only
twenty operations. The recommendation engine weights by total, not
mean.

The 'Minifilter stack' panel at the bottom lists every minifilter
attached to your I/O path with its altitude (Windows' I/O ordering
token; higher = closer to your app). If you see WdFilter + CSAgent +
SAVOnAccess simultaneously, you have THREE on-access scanners stacked,
each scanning every file independently. The latency is additive.


EXCLUSION SAFETY
----------------
Exclusions trade SECURITY for PERFORMANCE. Every excluded path or
process is a path or process that won't be scanned, period — so if
malware lands there it runs unchecked.

Safe to exclude:
  - Compiler / linker output directories (bin\, obj\, target\, build\)
  - Local package caches (NuGet, npm, pip, Maven, Cargo) — they're
    already integrity-checked by their package manager
  - Source-control internal directories (.git\, .hg\) — these hold
    immutable, hash-named blobs
  - VM images (.vhd, .vhdx, .vmdk) — scanning a 50GB disk image on
    every read is pointless and the disk itself is scanned by the
    guest OS

Never exclude:
  - C:\Windows or C:\Program Files (system binaries)
  - The user's Downloads, Desktop, or Documents folders (where
    untrusted files actually arrive)
  - Temp directories used by random apps (legitimate apps share them
    with malware droppers)
  - The AV product's own program directory (some products refuse to
    function correctly with parts of themselves excluded)

When you must exclude, prefer PROCESS exclusions over PATH exclusions
where possible. Excluding 'msbuild.exe' means only msbuild's I/O is
exempt from scanning — if malware later puts a file in your build
directory, accessing it from any OTHER process still triggers scans.
Path exclusions don't have that asymmetry: the path is exempt for
everyone.


CAVEATS AND LIMITATIONS
-----------------------
- The tool measures IRP latency, not 'time spent in the AV scanner.'
  We can't attribute a 50ms IRP to a specific minifilter; ETW doesn't
  break it down. We can only tell you that the latency happened and
  which minifilters are in the stack.

- The baseline probe runs THROUGH the resident AV's filters, so it
  already includes everyday AV overhead. The multiplier shows
  ADDITIONAL cost above the AV's everyday baseline, not absolute AV
  cost. This makes the multiplier conservative (less likely to flag
  trivial overhead as actionable).

- We only enable the kernel FileIO + Process providers. Network I/O,
  registry, DPC, interrupts, and disk-stack timing are not in scope —
  this is an AV-tax tool, not a general performance profiler.

- Per-host limit of 8 concurrent kernel ETW sessions. If you have
  PerfView, xperf, the ET Ducky agent, ProcDelta, ProviderExplorer,
  Sysmon, and AvProfiler all running simultaneously you may run out
  of slots. Stop something.

- Single-machine only. For fleet-wide AV-cost profiling across many
  endpoints, see ET Ducky (etducky.com) — same provider set, but
  central correlation across your population.


TROUBLESHOOTING
---------------
'Could not start: Access denied'
  Run as Administrator. Kernel ETW sessions and fltmc both require
  elevation.

'Could not start: The instance name is already in use'
  Another AvProfiler instance is still running. Close it (or kill
  any orphaned 'ETDuckyAvProfiler_*' session via `logman query -ets`).

Captured 0 IRPs
  Your process filter didn't match any running process. Start the
  process AFTER clicking Start, or leave the filter blank to capture
  system-wide.

Capture is extremely slow / UI freezes
  You captured system-wide on a busy machine. Add a process filter
  to narrow the scope, or shorten the capture window.
";
}
