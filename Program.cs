using System;
using System.Windows.Forms;

namespace ETDucky.AvProfiler;

/// <summary>
/// WinForms entry point. The app.manifest requests administrator elevation
/// (one UAC prompt at launch) so by the time MainForm constructs we already
/// have the rights for both kernel ETW (TraceEventSession) and minifilter
/// enumeration (FilterFindFirst).
/// </summary>
internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
