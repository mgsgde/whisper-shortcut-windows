namespace WhisperShortcut.Core;

/// <summary>
/// A small file that says: this app version could not start this model on the GPU, so start on CPU at once.
/// WHY a file and not a setting: it is written from the server's start on a thread-pool thread, while the
/// settings window may be changing the same <see cref="Settings"/> object. An app update or another model
/// tries the GPU again; deleting the file does too.
/// </summary>
public sealed class LlmGpuFallbackMarker
{
    private readonly string _path;

    /// <summary>Uses the file at <paramref name="path"/>; it need not exist.</summary>
    public LlmGpuFallbackMarker(string path) => _path = path;

    /// <summary>True when the file names exactly this app version and model file. Unreadable or damaged counts as no.</summary>
    public bool Matches(string appVersion, string modelFile)
    {
        if (string.IsNullOrWhiteSpace(appVersion) || string.IsNullOrWhiteSpace(modelFile)) return false;
        try
        {
            if (!File.Exists(_path)) return false;
            var lines = File.ReadAllLines(_path);
            return lines.Length >= 2 && lines[0] == appVersion && lines[1] == modelFile;
        }
        catch (Exception e)
        {
            Log.Error("Could not read the GPU fallback marker", e);
            return false;
        }
    }

    /// <summary>Records the failed GPU start. A write error is only logged: the next start then tries the GPU again.</summary>
    public void Write(string appVersion, string modelFile)
    {
        try
        {
            File.WriteAllText(_path, $"{appVersion}\r\n{modelFile}\r\n"
                + $"GPU start failed on {DateTime.Now:yyyy-MM-dd HH:mm}, the model runs on the CPU. Delete this file to try the GPU again.\r\n");
            Log.Info($"llama-server CPU fallback remembered ({appVersion}, {modelFile})");
        }
        catch (Exception e) { Log.Error("Could not write the GPU fallback marker", e); }
    }
}
