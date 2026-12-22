using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class AppDataTests
{
    [Fact]
    public void Folders_AreDistinctAndCoverSettingsAndLocal()
    {
        var folders = AppData.Folders;
        Assert.Equal(folders.Count, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(Path.GetFullPath(AppData.SettingsFolder), folders);
        Assert.Contains(Path.GetFullPath(AppData.LocalFolder), folders);
    }

    [Fact]
    public void Reset_DeletesFoldersRecursively_AndIgnoresMissingOnes()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var a = Path.Combine(root, "a");
        var b = Path.Combine(root, "b", "Offline");
        Directory.CreateDirectory(Path.Combine(a, "sub"));
        Directory.CreateDirectory(b);
        File.WriteAllText(Path.Combine(a, "sub", "settings.json"), "{}");
        File.WriteAllText(Path.Combine(b, "model.bin"), "x");

        AppData.Reset(new[] { a, b, Path.Combine(root, "missing") });

        Assert.False(Directory.Exists(a));
        Assert.False(Directory.Exists(b));
        Directory.Delete(root, true);
        Assert.False(AppData.ResetDone); // only a reset of the real folders sets it
    }

    [Fact]
    public void Reset_ListsFoldersThatCannotBeDeleted()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var locked = Path.Combine(root, "locked");
        Directory.CreateDirectory(locked);
        var busy = Path.Combine(locked, "busy.bin");
        File.WriteAllText(busy, "x");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var fs = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None);
                var ex = Assert.Throws<IOException>(() => AppData.Reset(new[] { locked }));
                Assert.Contains("Nicht gelöscht werden konnte", ex.Message);
                Assert.Contains(locked, ex.Message);
            }
            else
            {
                File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                try
                {
                    var ex = Assert.Throws<IOException>(() => AppData.Reset(new[] { locked }));
                    Assert.Contains("Nicht gelöscht werden konnte", ex.Message);
                }
                finally
                {
                    File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        Assert.False(AppData.ResetDone);
    }
    /// <summary>Mac „API keys are preserved“: everything else goes, the keys and the offline models stay.</summary>
    [Fact]
    public void ResetKeepingKeysAndModels_KeepsKeysAndModels_DeletesTheRest()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var roaming = Path.Combine(root, "Roaming");
        var local = Path.Combine(root, "Local");
        var offline = Path.Combine(local, "Offline");
        Directory.CreateDirectory(Path.Combine(roaming, "commands"));
        Directory.CreateDirectory(Path.Combine(offline, "parakeet"));
        File.WriteAllText(Path.Combine(roaming, "commands", "mine.md"), "x");
        File.WriteAllText(Path.Combine(local, "app.log"), "x");
        File.WriteAllText(Path.Combine(offline, "parakeet", "model.onnx"), "m");
        var path = Path.Combine(roaming, "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.ApiKey = "AIzaKEEP";
        s.OpenAiKey = "sk-KEEP";
        s.Glossary = new() { "Ibuprofen" };
        s.WelcomeCompleted = true;
        s.Save();
        try
        {
            AppData.ResetKeepingKeysAndModels(new[] { roaming, local, offline }, offline, s);

            Assert.False(Directory.Exists(Path.Combine(roaming, "commands")));
            Assert.False(File.Exists(Path.Combine(local, "app.log")));
            Assert.True(File.Exists(Path.Combine(offline, "parakeet", "model.onnx")));
            var after = Settings.Load(path, new PlainSecretProtector());
            Assert.Equal("AIzaKEEP", after.ApiKey);
            Assert.Equal("sk-KEEP", after.OpenAiKey);
            Assert.Empty(after.Glossary);
            Assert.False(after.WelcomeCompleted); // the next start begins with the tour
            Assert.False(AppData.ResetDone); // only the real folders set it
        }
        finally { Directory.Delete(root, true); }
    }
}
