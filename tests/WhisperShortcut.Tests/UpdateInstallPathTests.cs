using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class UpdateInstallPathTests
{
    [Fact]
    public void FreeOldPath_SkipsAnOldCopyThatIsStillRunning_AndDeleteOldCopiesRemovesThemAll()
    {
        var dir = Directory.CreateTempSubdirectory("wsw-old-").FullName;
        try
        {
            var exe = Path.Combine(dir, "WhisperShortcut.exe");
            File.WriteAllText(exe, "new");
            Assert.Equal(exe + ".old", UpdateInstallPath.FreeOldPath(exe));

            File.WriteAllText(exe + ".old", "stale");
            Assert.Equal(exe + ".old", UpdateInstallPath.FreeOldPath(exe)); // deletable: the name is free again
            Assert.False(File.Exists(exe + ".old"));

            File.WriteAllText(exe + ".old", "running");
            // Windows refuses to delete a running exe with UnauthorizedAccessException.
            Assert.Equal(exe + ".old1", UpdateInstallPath.FreeOldPath(exe, _ => throw new UnauthorizedAccessException()));

            File.WriteAllText(exe + ".old1", "x");
            UpdateInstallPath.DeleteOldCopies(exe);
            Assert.Equal(new[] { exe }, Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AcceptsLocalWhisperShortcutExe()
    {
        var path = Path.Combine(Path.GetTempPath(), "WhisperShortcut.exe");
        Assert.True(UpdateInstallPath.IsAllowedTarget(path));
        Assert.True(UpdateInstallPath.IsAllowedTarget(path.ToLowerInvariant()));
    }

    [Theory]
    [InlineData("WhisperShortcut-Windows-x64.exe")]
    [InlineData("WhisperShortcut-Windows-arm64.exe")]
    [InlineData("WhisperShortcut (1).exe")]
    [InlineData("whispershortcut_2.EXE")]
    public void AcceptsDownloadNames(string name) =>
        Assert.True(UpdateInstallPath.IsAllowedTarget(Path.Combine(Path.GetTempPath(), name)));

    [Theory]
    [InlineData("OtherWhisperShortcut.exe")]
    [InlineData("WhisperShortcut.exe.txt")]
    [InlineData("WhisperShortcut&calc.exe")]
    [InlineData("WhisperShortcut.dll")]
    public void RejectsOtherNames(string name) =>
        Assert.False(UpdateInstallPath.IsAllowedTarget(Path.Combine(Path.GetTempPath(), name)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    [InlineData("//server/share/WhisperShortcut.exe")]
    [InlineData("C:\\Apps\\WhisperShortcut.exe\" --install-update \"C:\\evil.exe")]
    public void RejectsOtherTargets(string? path) =>
        Assert.False(UpdateInstallPath.IsAllowedTarget(path));
}
