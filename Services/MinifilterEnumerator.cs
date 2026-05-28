using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ETDucky.AvProfiler.Models;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Lists the registered minifilter drivers on the host. We shell out to
/// fltmc.exe rather than P/Invoke FilterFindFirst/FilterFindNext from
/// fltlib.dll — fltmc is shipped on every Windows 7+ install, the output
/// is stable, and the parse code is trivial. The P/Invoke route would
/// save one process spawn at the cost of marshalling complexity and a
/// dependency on fltlib.dll being present (which it is on Pro/Enterprise
/// SKUs but not always on Home).
///
/// fltmc.exe output format (one-time, on Windows 10+):
///   Filter Name                     Num Instances    Altitude    Frame
///   ------------------------------  -------------    --------    -----
///   bindflt                                 1        409800        0
///   WdFilter                               13        328010        0
///   storqosflt                              4        244000        0
///   ...
///
/// We parse this by column position rather than splitting on whitespace,
/// because filter names can contain spaces in rare cases (third-party
/// vendors who name their driver inconsistently).
/// </summary>
public static class MinifilterEnumerator
{
    public static IReadOnlyList<MinifilterInfo> Enumerate()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName               = "fltmc.exe",
                Arguments              = "filters",
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                UseShellExecute        = false,
                CreateNoWindow         = true,
            };

            using var p = Process.Start(psi);
            if (p is null) return Array.Empty<MinifilterInfo>();

            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);

            return Parse(output);
        }
        catch (Exception)
        {
            // fltmc not present, denied access, weird Windows variant —
            // return empty rather than crashing the app. The Recommend
            // tab will still work, it just won't have vendor-detection.
            return Array.Empty<MinifilterInfo>();
        }
    }

    internal static IReadOnlyList<MinifilterInfo> Parse(string output)
    {
        var list = new List<MinifilterInfo>();
        if (string.IsNullOrEmpty(output)) return list;

        using var reader = new StringReader(output);
        string? line;
        bool seenDashes = false;
        while ((line = reader.ReadLine()) != null)
        {
            // Skip blank lines and the header.
            var trimmed = line.TrimEnd();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;

            // The "----  ----  ..." line marks the start of data rows.
            if (!seenDashes)
            {
                if (trimmed.TrimStart().StartsWith("---")) seenDashes = true;
                continue;
            }

            // Data row: split on runs of 2+ whitespace, which separates
            // the columns regardless of how each value was right-aligned.
            var parts = System.Text.RegularExpressions.Regex
                .Split(trimmed, @"\s{2,}");
            if (parts.Length < 3) continue;

            var name = parts[0].Trim();
            if (!int.TryParse(parts[1].Trim(), out var instances)) continue;
            if (!double.TryParse(parts[2].Trim(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var altitude)) continue;

            var product = VendorMapper.LookupProduct(name);
            list.Add(new MinifilterInfo(name, instances, altitude, product));
        }

        // Sort by altitude desc — higher altitude runs first in the I/O
        // stack, which is the natural "closest to your app" reading.
        return list.OrderByDescending(m => m.Altitude).ToList();
    }
}
