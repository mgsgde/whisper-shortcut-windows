namespace WhisperShortcut.Core;

/// <summary>
/// The bars of a level display: a short history of meter values, newest on the right. Every
/// <c>ticksPerBar</c> ticks the newest value pushes the oldest out; the shown heights ease towards the history.
/// </summary>
public sealed class LevelHistory
{
    private readonly int _ticksPerBar;
    private readonly float _ease;
    private readonly float[] _levels;
    private readonly float[] _shown;
    private int _tick;

    /// <param name="ease">Share of the distance to the history covered per tick; 1 = no easing, the bars show the history itself.</param>
    public LevelHistory(int bars, int ticksPerBar, float ease)
    {
        _ticksPerBar = ticksPerBar;
        _ease = ease;
        _levels = new float[bars];
        _shown = new float[bars];
    }

    /// <summary>The bar heights, oldest first.</summary>
    public IReadOnlyList<float> Shown => _shown;

    /// <summary>One animation frame with the meter's current <paramref name="level"/>.</summary>
    public void Tick(float level)
    {
        if (++_tick % _ticksPerBar == 0)
        {
            Array.Copy(_levels, 1, _levels, 0, _levels.Length - 1);
            _levels[^1] = level;
        }
        for (int i = 0; i < _shown.Length; i++)
            _shown[i] = _ease >= 1f ? _levels[i] : _shown[i] + (_levels[i] - _shown[i]) * _ease;
    }

    /// <summary>A new recording starts: the old bars must not leak into it.</summary>
    public void Reset()
    {
        Array.Clear(_levels);
        Array.Clear(_shown);
        _tick = 0;
    }
}
