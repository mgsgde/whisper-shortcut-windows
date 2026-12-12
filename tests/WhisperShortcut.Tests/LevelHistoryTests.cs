using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class LevelHistoryTests
{
    private static float[] Levels(int seed, int count)
    {
        var random = new Random(seed);
        var levels = new float[count];
        for (int i = 0; i < count; i++) levels[i] = random.NextSingle();
        return levels;
    }

    /// <summary>The recording pill's old code: shift array, a bar every 3 ticks, 0.55 easing.</summary>
    [Fact]
    public void MatchesTheRecordingPillsOldBars()
    {
        const int Bars = 10, TicksPerBar = 3;
        var oldLevels = new float[Bars];
        var oldShown = new float[Bars];
        int tick = 0;
        var history = new LevelHistory(Bars, TicksPerBar, 0.55f);
        foreach (var v in Levels(1, 500))
        {
            if (++tick % TicksPerBar == 0)
            {
                Array.Copy(oldLevels, 1, oldLevels, 0, Bars - 1);
                oldLevels[Bars - 1] = v;
            }
            for (int i = 0; i < Bars; i++) oldShown[i] += (oldLevels[i] - oldShown[i]) * 0.55f;

            history.Tick(v);
            Assert.Equal(oldShown, history.Shown);
        }
    }

    /// <summary>The meeting card's old code: ring buffer, a bar every 2 ticks, no easing, read from the head.</summary>
    [Fact]
    public void MatchesTheMeetingCardsOldBars()
    {
        const int Bars = 12;
        var ring = new float[Bars];
        int head = 0, tick = 0;
        var history = new LevelHistory(Bars, 2, 1f);
        foreach (var v in Levels(2, 500))
        {
            tick++;
            if (tick % 2 == 0)
            {
                ring[head] = v;
                head = (head + 1) % Bars;
            }
            var expected = new float[Bars];
            for (int i = 0; i < Bars; i++) expected[i] = ring[(head + i) % Bars];

            history.Tick(v);
            Assert.Equal(expected, history.Shown);
        }
    }

    [Fact]
    public void ResetClearsTheBars()
    {
        var history = new LevelHistory(4, 1, 1f);
        for (int i = 0; i < 4; i++) history.Tick(1f);
        history.Reset();
        Assert.All(history.Shown, v => Assert.Equal(0f, v));
    }
}
