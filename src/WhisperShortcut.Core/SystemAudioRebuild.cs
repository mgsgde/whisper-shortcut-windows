namespace WhisperShortcut.Core;

/// <summary>
/// When to rebuild the system-audio loopback after the default output changes or the capture dies.
/// The fast table matches the Mac's SystemAudioCapture <c>rebuildRetryDelay</c> (0.5 / 1 / 2 s per episode).
/// When an episode's fast retries are used up, the Mac's LiveMeetingSession
/// <c>systemAudioRebuildRetryDelays</c> (10 / 30 / 60 s, three per meeting, R282) follow, because the
/// next device change may never come. A spent budget is not a latch: the next device change starts a
/// fresh fast episode (the meeting's slow retries stay used). A capture that dies inside
/// <see cref="StartupGraceSeconds"/> of its start counts as a failed start, so a headset that drops the
/// endpoint immediately cannot spin a new budget forever; this holds for slow retries too, so the whole
/// meeting is bounded.
/// </summary>
public static class SystemAudioRebuild
{
    /// <summary>Wait before the first rebuild of a device-change burst, so two notifications become one.</summary>
    public const double DeviceChangeDebounceSeconds = 1;

    /// <summary>A stop this soon after start is a failed start, not a capture that had been running.</summary>
    public const double StartupGraceSeconds = 2;

    /// <summary>One try plus three fast retries per episode.</summary>
    public const int MaxAttempts = 4;

    /// <summary>Slow retries available per meeting.</summary>
    public const int MaxSlowRetries = 3;

    /// <summary>
    /// Failures = failed attempts in this episode (fast and slow), SlowRetries = slow retries armed so far
    /// in this meeting (0..MaxSlowRetries), SlowAttempt = the scheduled or last started attempt is a slow retry.
    /// </summary>
    public readonly record struct State(int Failures, bool InFlight, bool BudgetSpent, int SlowRetries = 0, bool SlowAttempt = false);

    /// <summary>Nothing pending.</summary>
    public static State Idle => new(0, false, false);

    /// <summary>
    /// Seconds before retry number <paramref name="failuresSoFar"/> + 1 (0-based failures).
    /// Null once the three retries are used up. Negative counts as used up.
    /// </summary>
    public static double? RetryDelaySeconds(int failuresSoFar)
    {
        if (failuresSoFar < 0) return null;
        double[] delays = { 0.5, 1, 2 };
        return failuresSoFar < delays.Length ? delays[failuresSoFar] : null;
    }

    /// <summary>Seconds before slow retry number <paramref name="slowRetriesSoFar"/> + 1 (10 / 30 / 60). Null once used up.</summary>
    public static double? SlowRetryDelaySeconds(int slowRetriesSoFar)
    {
        if (slowRetriesSoFar < 0) return null;
        double[] delays = { 10, 30, 60 };
        return slowRetriesSoFar < delays.Length ? delays[slowRetriesSoFar] : null;
    }

    /// <summary>A default-output change. Always a fresh budget, including after a give-up.</summary>
    public static (State State, double? WaitSeconds) DeviceChanged(State state) =>
        (new State(0, true, false, state.SlowRetries, false), DeviceChangeDebounceSeconds);

    /// <summary>
    /// The scheduled attempt finished. <paramref name="started"/> is false when opening the new
    /// endpoint threw or the capture already died before the attempt returned.
    /// </summary>
    public static (State State, double? WaitSeconds) AttemptFinished(State state, bool started)
    {
        if (!state.InFlight) return (state, null);
        if (started) return (state with { InFlight = false, BudgetSpent = false }, null);
        return Failed(state);
    }

    /// <summary>
    /// The running loopback stopped with an error. Ignored while a rebuild is scheduled; when the budget
    /// is spent nothing is running (only a device change starts again). A stop after the grace period is a
    /// new fast episode, the meeting's slow retries are not refunded.
    /// </summary>
    public static (State State, double? WaitSeconds) CaptureStopped(State state, double captureAgeSeconds)
    {
        if (state.BudgetSpent || state.InFlight) return (state, null);
        if (captureAgeSeconds >= StartupGraceSeconds)
            return (new State(0, true, false, state.SlowRetries, false), DeviceChangeDebounceSeconds);
        return Failed(state);
    }

    private static (State State, double? WaitSeconds) Failed(State state)
    {
        var failures = state.Failures + 1;
        if (!state.SlowAttempt)
        {
            var delay = RetryDelaySeconds(state.Failures);
            if (delay != null) return (new State(failures, true, false, state.SlowRetries, false), delay);
        }
        var slow = SlowRetryDelaySeconds(state.SlowRetries);
        if (slow == null) return (new State(failures, false, true, state.SlowRetries, false), null);
        return (new State(failures, true, false, state.SlowRetries + 1, true), slow);
    }
}
