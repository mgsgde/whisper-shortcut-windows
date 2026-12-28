namespace WhisperShortcut.Core;

/// <summary>Where the app keeps data on disk, the uninstaller's <see cref="Reset"/> that removes all of it, and the
/// settings window's „Zurücksetzen“ that keeps the API keys and the offline models (Mac).</summary>
public static class AppData
{
    /// <summary>%APPDATA%\WhisperShortcut: settings.json (API key, glossary, prompts).</summary>
    public static string SettingsFolder => Path.GetDirectoryName(Settings.DefaultPath)!;

    /// <summary>%LOCALAPPDATA%\WhisperShortcut: log file and offline models.</summary>
    public static string LocalFolder => Path.GetDirectoryName(Log.DefaultPath)!;

    /// <summary>Folder of the log file. Same path as <see cref="LocalFolder"/> today; kept as a named alias for callers.</summary>
    public static string LogFolder => LocalFolder;

    /// <summary>
    /// Every folder the app writes to, distinct. Recent texts live in memory only; the opt-in usage log lives in <c>UsageData</c> under <see cref="LocalFolder"/>. An unfinished
    /// recording may sit in <c>unfinished</c> under <see cref="LocalFolder"/> until the next start.
    /// </summary>
    public static IReadOnlyList<string> Folders => new[] { SettingsFolder, LocalFolder, LogFolder }
        .Concat(AppIdentity.Current.IsDev ? Array.Empty<string>() : new[] { OfflineCatalog.Root }) // Dev never deletes the shared models
        .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// True once <see cref="Reset"/> ran on the real folders: <see cref="Settings.Save"/> and <see cref="Log"/>
    /// then do nothing, so the exit that follows cannot recreate what was just deleted.
    /// </summary>
    public static bool ResetDone { get; private set; }

    /// <summary>
    /// Deletes the folders recursively (default: <see cref="Folders"/>). Each folder is tried even if another failed;
    /// the ones that could not be deleted (e.g. a model file in use) are listed in the thrown <see cref="IOException"/>.
    /// </summary>
    public static void Reset(IEnumerable<string>? folders = null)
    {
        bool real = folders == null;
        if (real) ResetDone = true; // before deleting: stop writers first
        var failed = new List<string>();
        foreach (var folder in folders ?? Folders)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception)
            {
                failed.Add(folder);
            }
        }
        if (failed.Count > 0)
            throw new IOException("Nicht gelöscht werden konnte: " + string.Join("; ", failed));
    }

    /// <summary>
    /// Einstellungen → „Zurücksetzen“, as on the Mac (SettingsViewModel.resetAllDataAndRestart: „API keys are preserved“,
    /// downloaded models are not in its list): deletes everything in <see cref="Folders"/> except the offline models
    /// folder, then writes a settings file that holds only the API keys. The next start is a fresh install with keys
    /// and models already there. Throws <see cref="IOException"/> listing what could not be deleted.
    /// </summary>
    public static void ResetKeepingKeysAndModels(Settings settings)
    {
        ResetDone = true; // before deleting: stop writers first
        ResetKeepingKeysAndModels(Folders, OfflineCatalog.Root, settings);
    }

    /// <summary>The work of <see cref="ResetKeepingKeysAndModels(Settings)"/> on given folders (tests).</summary>
    internal static void ResetKeepingKeysAndModels(IEnumerable<string> folders, string keep, Settings settings)
    {
        var failed = new List<string>();
        keep = Path.GetFullPath(keep).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var folder in folders) DeleteExcept(folder, keep, failed);
        try { settings.SaveKeysOnly(); }
        catch (Exception) { failed.Add("API-Schlüssel"); }
        if (failed.Count > 0)
            throw new IOException("Nicht gelöscht werden konnte: " + string.Join("; ", failed));
    }

    /// <summary>Deletes <paramref name="folder"/> recursively, but leaves <paramref name="keep"/> and the folders above it.</summary>
    private static void DeleteExcept(string folder, string keep, List<string> failed)
    {
        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(full) || string.Equals(full, keep, StringComparison.OrdinalIgnoreCase)) return;
        if (!keep.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            try { Directory.Delete(full, recursive: true); }
            catch (Exception) { failed.Add(full); }
            return;
        }
        foreach (var file in Directory.GetFiles(full))
        {
            try { File.Delete(file); }
            catch (Exception) { failed.Add(file); }
        }
        foreach (var dir in Directory.GetDirectories(full)) DeleteExcept(dir, keep, failed);
    }
}
