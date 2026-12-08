namespace WhisperShortcut.Core;

/// <summary>
/// Loads a value once, on first use, never at launch (Mac SpeechActivityGate loadState, R240). A caller
/// that must not wait calls <see cref="Start"/> and reads <see cref="ReadyValue"/> later; a caller that
/// may wait a little uses <see cref="GetAsync"/>. A failed load is not retried.
/// </summary>
public sealed class OnDemandLoad<T> where T : class
{
    private enum State { NotStarted, Loading, Ready, Failed }

    private readonly Func<CancellationToken, Task<T>> _load;
    private readonly Func<bool> _mayLoad;
    private readonly object _lock = new();
    private State _state = State.NotStarted;
    private T? _value;
    private Task? _running;

    public OnDemandLoad(Func<CancellationToken, Task<T>> load, Func<bool> mayLoad)
    {
        _load = load;
        _mayLoad = mayLoad;
    }

    /// <summary>True once the value is loaded.</summary>
    public bool IsReady
    {
        get { lock (_lock) return _state == State.Ready; }
    }

    /// <summary>The value when loaded, else null. Starts nothing.</summary>
    public T? ReadyValue
    {
        get { lock (_lock) return _state == State.Ready ? _value : null; }
    }

    /// <summary>
    /// Starts the load in the background when it is allowed and not started yet. When it is not allowed
    /// the state stays "not started", so a later allowed use can try again. Returns at once.
    /// </summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_state != State.NotStarted) return;
            if (!_mayLoad()) return;
            _state = State.Loading;
            _running = Task.Run(RunAsync);
        }
    }

    // Never throws: the load delegate logs its own failure.
    private async Task RunAsync()
    {
        try
        {
            var v = await _load(CancellationToken.None).ConfigureAwait(false);
            lock (_lock) { _value = v; _state = State.Ready; }
        }
        catch
        {
            lock (_lock) _state = State.Failed;
        }
    }

    /// <summary>
    /// Starts the load if needed and waits at most <paramref name="wait"/> for it. Bounded on purpose: a
    /// hung download never holds the caller longer than that. Null when not allowed, failed or too slow.
    /// </summary>
    public async Task<T?> GetAsync(TimeSpan wait, CancellationToken ct)
    {
        Start();
        Task running;
        lock (_lock)
        {
            switch (_state)
            {
                case State.Ready: return _value;
                case State.Loading: running = _running!; break;
                default: return null;
            }
        }
        if (wait <= TimeSpan.Zero) return null;
        await Task.WhenAny(running, Task.Delay(wait, ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return ReadyValue;
    }
}
