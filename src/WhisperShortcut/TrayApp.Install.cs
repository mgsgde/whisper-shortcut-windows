using System.Diagnostics;

namespace WhisperShortcut;

/// <summary>
/// Install-related behaviour of the tray app: the signals from a second start / the uninstaller, and the offer to move
/// the exe to its fixed place (%LOCALAPPDATA%\Programs\WhisperShortcut), so autostart, Start menu and updates keep working
/// when Downloads is cleaned up or a ZIP was never unpacked.
/// </summary>
internal sealed partial class TrayApp
{
    /// <summary>Second start of the app (Start menu search): like the Mac's reopen, show the settings. Any thread.</summary>
    public void ShowSettingsFromSecondStart() => _ui.Post(_ => ShowSettings(), null);

    /// <summary><c>--uninstall</c> asks the running instance to exit. Any thread.</summary>
    public void QuitFromUninstall()
    {
        Core.Log.Info("Quit requested by the uninstaller");
        _ui.Post(_ => Quit(), null);
    }

    /// <summary>True when the other version (Dev from the normal app, normal from Dev) is installed at its canonical place.</summary>
    private static bool OtherVersionInstalled()
    {
        try { return File.Exists(Core.AppIdentity.Current.OtherInstallExe); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// Tray „Zur Dev-Version wechseln“ / „Zur normalen Version wechseln“ (the Mac's Switch to Dev/Release Build): starts the other
    /// exe with <c>--takeover</c> (it asks this instance to quit and waits for it before it takes the hotkeys) and quits here.
    /// Refused while a meeting records in this instance.
    /// </summary>
    private void SwitchVersion()
    {
        var id = Core.AppIdentity.Current;
        var target = id.OtherInstallExe;
        try
        {
            if (_meeting.IsActive)
            {
                MessageBox.Show("Ein Meeting wird gerade aufgenommen. Beende es zuerst, dann kannst du die Version wechseln.",
                    id.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!File.Exists(target))
            {
                MessageBox.Show($"Die andere Version ist nicht installiert ({target}).", id.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Core.Log.Info($"Switching version: starting {target} --takeover");
            using var started = Process.Start(new ProcessStartInfo(target)
            {
                Arguments = "--takeover", UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)!,
            });
            if (started == null) throw new InvalidOperationException("process did not start");
        }
        catch (Exception ex)
        {
            Core.Log.Error("Switching version failed", ex);
            MessageBox.Show("Die andere Version ließ sich nicht starten. Sie wird nicht beendet; diese läuft weiter.",
                id.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Quit();
    }

    /// <summary>
    /// Once per exe path: offers to copy the exe to its fixed place and restart from there. Posted after the welcome tour
    /// has opened (if it does), so the two never fight over the first window.
    /// </summary>
    private void OfferMoveToFixedPlace()
    {
        try
        {
            var exe = InstallState.ExePath;
            var place = InstallState.Place;
            if (!Core.AppIdentity.Current.MayRegisterSystemEntries) return; // Dev: installed by the update script, never moved by the app
            if (InstallState.TestRun || string.IsNullOrEmpty(exe) || !Core.InstallLocation.ShouldOfferMove(place)) return;
            if (_settings.MoveOfferDismissed.Contains(exe, StringComparer.OrdinalIgnoreCase)) return;

            var where = place == Core.InstallPlace.Desktop ? "dem Desktop" : "Downloads";
            var text = place == Core.InstallPlace.Temporary
                ? "Du hast WhisperShortcut direkt aus der ZIP-Datei gestartet, ohne sie zu entpacken. Diese Kopie ist nur vorübergehend da "
                    + "und verschwindet bald.\n\n"
                : $"WhisperShortcut läuft gerade aus {where}. Wenn dort aufgeräumt wird, ist die App weg.\n\n";
            text += "Soll es sich in deinen Programme-Ordner kopieren (%LOCALAPPDATA%\\Programs\\WhisperShortcut)? Dann funktionieren Autostart, "
                + "Startmenü und Updates dauerhaft. Danach startet WhisperShortcut von dort neu. Die Datei hier bleibt liegen.";
            int choice = ChoiceDialog.Ask(null!, "WhisperShortcut an seinen festen Platz legen?", text, new[] { "Verschieben", "Hier lassen" });
            if (choice != 0)
            {
                // Esc and the X count as "Hier lassen": one question per path is enough.
                _settings.MoveOfferDismissed.Add(exe);
                TrySave();
                return;
            }
            if (MoveToFixedPlace(exe, out var error)) Quit();
            else
            {
                Core.Log.Error($"Move to the fixed place failed: {error}");
                MessageBox.Show("Das Verschieben hat nicht geklappt. WhisperShortcut läuft weiter von hier. "
                    + "Du kannst die Datei auch selbst nach %LOCALAPPDATA%\\Programs\\WhisperShortcut legen.",
                    "WhisperShortcut", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            Core.Log.Error("Move offer failed", ex);
        }
    }

    /// <summary>
    /// Copies this exe to the canonical path and starts it with <c>--moved</c> (it waits for our mutex). True when the copy runs.
    /// An existing file there is replaced unless it is this very file or already at least as new.
    /// </summary>
    private static bool MoveToFixedPlace(string self, out string? error)
    {
        error = null;
        try
        {
            var target = InstallState.CanonicalExe;
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(self), StringComparison.OrdinalIgnoreCase)) return true;
            Directory.CreateDirectory(InstallState.CanonicalDir);
            if (!File.Exists(target) || !ExistingIsNewer(target, self))
            {
                // Copy beside, then rename: a half-written exe never sits at the final name.
                var tmp = target + ".new";
                File.Copy(self, tmp, overwrite: true);
                try { File.Move(tmp, target, overwrite: true); }
                catch (Exception e) when (File.Exists(target) && e is IOException or UnauthorizedAccessException)
                {
                    // Claude Desktop may be running the old copy as its MCP bridge: it can be renamed, not overwritten.
                    var old = Core.UpdateInstallPath.FreeOldPath(target);
                    File.Move(target, old);
                    try { File.Move(tmp, target); }
                    catch (Exception) { File.Move(old, target); throw; }
                }
            }
            Core.Log.Info($"Moved to the fixed place, starting {target}");
            Process.Start(new ProcessStartInfo(target) { Arguments = "--moved", UseShellExecute = false, WorkingDirectory = InstallState.CanonicalDir })?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name;
            return false;
        }
    }

    private static bool ExistingIsNewer(string existing, string self)
    {
        try
        {
            return Version.TryParse(FileVersionInfo.GetVersionInfo(existing).FileVersion, out var a)
                && Version.TryParse(FileVersionInfo.GetVersionInfo(self).FileVersion, out var b) && a > b;
        }
        catch (Exception) { return false; }
    }
}
