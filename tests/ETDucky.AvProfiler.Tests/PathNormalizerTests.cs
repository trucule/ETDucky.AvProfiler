using ETDucky.AvProfiler.Models;
using Xunit;

namespace ETDucky.AvProfiler.Tests;

// Device paths and backslash handling are Windows behaviour, so each test
// returns at once anywhere else.
public class PathNormalizerTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(@"C:\src\file.cs", @"C:\src\file.cs")]
    [InlineData("relative.txt", "relative.txt")]
    [InlineData(@"\Device\NoSuchVolume999\dir\file.cs", @"\Device\NoSuchVolume999\dir\file.cs")]
    public void Display_path_leaves_non_device_and_unresolvable_paths_alone(string? raw, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(expected, PathNormalizer.ToDisplayPath(raw));
    }

    [Fact]
    public void Display_path_turns_the_system_volume_device_path_into_its_drive_letter()
    {
        if (!OperatingSystem.IsWindows()) return;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var drive = windows[..2];
        var device = @"\Device\" + QueryDevice(drive);
        Assert.Equal(windows, PathNormalizer.ToDisplayPath(device + windows[2..]));
        Assert.Equal(device, PathNormalizer.ToDisplayPath(device));

        static string QueryDevice(string drive)
        {
            // The reverse of what the normalizer does, found the slow way:
            // try every device path a drive letter could map to.
            for (int n = 0; n < 64; n++)
            {
                var candidate = "HarddiskVolume" + n;
                if (PathNormalizer.ToDisplayPath(@"\Device\" + candidate + @"\x") == drive + @"\x") return candidate;
            }
            throw new InvalidOperationException("System drive device path not found.");
        }
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("file.txt", "file.txt")]
    [InlineData(@"C:\src\app\file.cs", @"C:\src\app")]
    [InlineData(@"C:\", @"C:\")]
    public void Directory_of_a_path_falls_back_to_the_path_itself(string path, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(expected, PathNormalizer.DirectoryOf(path));
    }

    [Theory]
    [InlineData("", "(no extension)")]
    [InlineData("noext", "(no extension)")]
    [InlineData(@"C:\src\file.CS", ".cs")]
    [InlineData("archive.tar.GZ", ".gz")]
    public void Extension_is_lower_cased_or_a_placeholder(string path, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(expected, PathNormalizer.ExtensionOf(path));
    }
}
