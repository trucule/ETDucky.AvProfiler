using System.Runtime.InteropServices;
using System.Text;

namespace ETDucky.AvProfiler.Models;

/// <summary>
/// Normalises file paths for aggregation and display.
///
/// The kernel ETW stream gives us device-namespace paths
/// ("\Device\HarddiskVolume3\Users\Chris\repo\bin\foo.obj"). The user
/// thinks in DOS paths ("C:\Users\Chris\repo\bin\foo.obj") and AV
/// exclusion commands need DOS paths too. We build the device → DOS
/// mapping once at first use via QueryDosDeviceW and cache it for the
/// life of the process — the mapping is effectively static on a running
/// system (drive letters can be added but rarely change underneath you).
///
/// Paths are NOT replaced with tokens (no &lt;USER&gt;, &lt;APPDATA&gt;) — the AV
/// exclusion commands need the real on-disk path. ProcDelta tokenises
/// because its baselines move between machines; AvProfiler doesn't.
/// </summary>
public static class PathNormalizer
{
    // Device-namespace prefix → DOS drive letter (with colon, no slash).
    //   "\Device\HarddiskVolume3"  →  "C:"
    private static IReadOnlyDictionary<string, string>? _deviceMap;
    private static readonly object _mapLock = new();

    /// <summary>
    /// Returns a display-friendly path. Resolves \Device\HarddiskVolume*
    /// prefixes to DOS drive letters via QueryDosDevice. Falls back to
    /// the original string when the prefix can't be resolved.
    /// </summary>
    public static string ToDisplayPath(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        if (!raw.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))
            return raw;

        var map = GetDeviceMap();

        // Find the longest matching device prefix. We can't just split
        // on the third backslash — some device names contain extra
        // segments (e.g. \Device\Mup\server\share for SMB).
        foreach (var (devicePrefix, dosLetter) in map)
        {
            if (raw.Length > devicePrefix.Length
                && raw.StartsWith(devicePrefix, StringComparison.OrdinalIgnoreCase)
                && raw[devicePrefix.Length] == '\\')
            {
                return dosLetter + raw[devicePrefix.Length..];
            }
        }

        return raw;   // unresolvable — return as-is so the user still sees something
    }

    /// <summary>
    /// Returns the directory portion of a path. Used for aggregation by
    /// directory rather than per-file, which is the unit AV exclusions
    /// operate on.
    /// </summary>
    public static string DirectoryOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        try
        {
            var dir = Path.GetDirectoryName(path);
            return string.IsNullOrEmpty(dir) ? path : dir;
        }
        catch { return path; }
    }

    /// <summary>
    /// Returns the extension (".obj", ".pdb", ".tmp") or "(no extension)"
    /// when none is present. Lowercased for stable aggregation.
    /// </summary>
    public static string ExtensionOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return "(no extension)";
        try
        {
            var ext = Path.GetExtension(path);
            return string.IsNullOrEmpty(ext) ? "(no extension)" : ext.ToLowerInvariant();
        }
        catch { return "(no extension)"; }
    }

    // ── Device map construction ───────────────────────────────────────

    private static IReadOnlyDictionary<string, string> GetDeviceMap()
    {
        if (_deviceMap is not null) return _deviceMap;
        lock (_mapLock)
        {
            if (_deviceMap is not null) return _deviceMap;
            _deviceMap = BuildDeviceMap();
            return _deviceMap;
        }
    }

    /// <summary>
    /// Walks A: through Z:, asks Windows for each one's underlying
    /// device path via QueryDosDeviceW, returns the inverted map
    /// (device → DOS letter). Drives that don't exist return ERROR
    /// and are skipped silently.
    /// </summary>
    private static Dictionary<string, string> BuildDeviceMap()
    {
        // Use a case-insensitive comparer so we tolerate weird-cased
        // device prefixes coming out of the ETW stream.
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var buf = new StringBuilder(512);
        for (var c = 'A'; c <= 'Z'; c++)
        {
            var dosName = c + ":";
            buf.Clear();
            var len = QueryDosDeviceW(dosName, buf, buf.Capacity);
            if (len == 0) continue;   // drive doesn't exist or denied

            // QueryDosDevice returns a null-delimited list; we take the
            // first entry. The result already includes the \Device\ prefix.
            var devicePath = buf.ToString();
            var nul = devicePath.IndexOf('\0');
            if (nul >= 0) devicePath = devicePath[..nul];

            if (!string.IsNullOrEmpty(devicePath))
                map[devicePath] = dosName;
        }
        return map;
    }

    // CA1838 flags StringBuilder marshalling for its copying cost. This is
    // called 26 times, once per run, so the cost does not matter.
#pragma warning disable CA1838
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDeviceW(
        string lpDeviceName,
        StringBuilder lpTargetPath,
        int ucchMax);
#pragma warning restore CA1838
}
