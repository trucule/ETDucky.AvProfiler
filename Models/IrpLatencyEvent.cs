using System;

namespace ETDucky.AvProfiler.Models;

/// <summary>
/// One observed file I/O operation, with the wall-clock duration the IRP
/// spent in the I/O stack. Latency is wall-time between FileIOCreate (IRP
/// issued) and FileIOOperationEnd (IRP completed) for the matching IrpPtr.
///
/// High latency on a Create/Read/Write that should be cheap is the signal
/// we're hunting: it usually means a minifilter driver (AV, EDR, DLP,
/// backup agent) intercepted the IRP and synchronously did work on it
/// before letting it through.
/// </summary>
public sealed record IrpLatencyEvent(
    DateTime    TimestampUtc,
    int         ProcessId,
    string      ProcessName,
    FileOp      Operation,
    string      Path,
    long        DurationMicroseconds,
    uint        NtStatus
);

public enum FileOp
{
    Create,        // CreateFile / NtCreateFile — most expensive AV path because the scan happens here
    Read,          // file content read
    Write,         // file content write
    Cleanup,       // last handle release before close
    Close,         // handle close
    Other          // unmapped opcode — keep the row but classify-and-ignore
}
