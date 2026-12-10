using System.Text.Json;
using System.Text.Json.Serialization;

namespace WhisperShortcut.Core;

/// <summary>
/// What /improve remembers between runs (Mac UserDefaults improveSuppressions / improveReviewModel): the findings the user
/// declined or dismissed, each with the value it had then, and the model the user picked for the review.
/// A file next to settings.json; null path = in memory only (tests).
/// </summary>
public sealed class ImproveState
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly Lazy<ImproveState> SharedInstance = new(() => new ImproveState(DefaultPath));

    private readonly object _gate = new();
    private readonly string? _path;
    private readonly Dictionary<string, string> _suppressions = new(StringComparer.Ordinal);
    private ChatModelRef? _reviewModel;

    /// <summary>Loads the state from <paramref name="path"/> at once; a missing or unreadable file is an empty state.</summary>
    public ImproveState(string? path)
    {
        _path = path;
        if (path == null || !File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<StateFile>(File.ReadAllBytes(path), Json);
            if (file?.Suppressions != null)
                foreach (var (id, label) in file.Suppressions)
                    if (label != null) _suppressions[id] = label;
            if (file?.ReviewModel is { Model: { Length: > 0 } } m) _reviewModel = new ChatModelRef(m.Engine, m.Model);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Error("Improve state could not be read", ex);
            _suppressions.Clear();
            _reviewModel = null;
        }
    }

    /// <summary>%APPDATA%\WhisperShortcut\improve.json (next to settings.json).</summary>
    public static string DefaultPath => Path.Combine(AppData.SettingsFolder, "improve.json");

    /// <summary>The state of the real file, created on first use.</summary>
    public static ImproveState Shared => SharedInstance.Value;

    /// <summary>Remembers that the user does not want <paramref name="id"/> raised again while it still has <paramref name="currentValue"/>.</summary>
    public void Suppress(string id, string currentValue)
    {
        lock (_gate)
        {
            _suppressions[id] = currentValue;
            Save();
        }
    }

    /// <summary>True when <paramref name="id"/> was suppressed with exactly this value (ordinal).</summary>
    public bool IsSuppressed(string id, string currentValue)
    {
        lock (_gate) return _suppressions.TryGetValue(id, out var stored) && string.Equals(stored, currentValue, StringComparison.Ordinal);
    }

    /// <summary>The value <paramref name="id"/> had when it was suppressed, or null.</summary>
    public string? StoredLabel(string id)
    {
        lock (_gate) return _suppressions.GetValueOrDefault(id);
    }

    /// <summary>Forgets the suppression of <paramref name="id"/>.</summary>
    public void Clear(string id)
    {
        lock (_gate)
        {
            if (_suppressions.Remove(id)) Save();
        }
    }

    /// <summary>The review model the user chose ("gemini:gemini-4-neon"); null = none yet.</summary>
    public ChatModelRef? ReviewModel
    {
        get { lock (_gate) return _reviewModel; }
        set
        {
            lock (_gate)
            {
                _reviewModel = value;
                Save();
            }
        }
    }

    // Callers hold _gate. Atomic: temp file, then move over the old one.
    private void Save()
    {
        if (_path == null || AppData.ResetDone) return;
        try
        {
            var file = new StateFile
            {
                Suppressions = new Dictionary<string, string>(_suppressions),
                ReviewModel = _reviewModel == null ? null : new ModelFile { Engine = _reviewModel.Engine, Model = _reviewModel.Model },
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(file, Json);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Improve state could not be saved", ex);
        }
    }

    private sealed class StateFile
    {
        [JsonPropertyName("suppressions")] public Dictionary<string, string>? Suppressions { get; set; }
        [JsonPropertyName("reviewModel")] public ModelFile? ReviewModel { get; set; }
    }

    private sealed class ModelFile
    {
        [JsonPropertyName("engine")] public Engine Engine { get; set; }
        [JsonPropertyName("model")] public string Model { get; set; } = "";
    }
}
