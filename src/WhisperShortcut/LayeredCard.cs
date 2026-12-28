using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace WhisperShortcut;

/// <summary>
/// What the recording pill and the toast share: a per-pixel-alpha window that fades in and out on a 33 ms timer,
/// with fonts per DPI, the text setup, and the "nothing moves, draw nothing" skip for a card at rest.
/// Each subclass keeps its own paint content and its own Mac-tuned constants.
/// </summary>
internal abstract class LayeredCard : OverlayForm
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private readonly List<Font> _fonts = new();
    private int _fontDpi;
    // The last frame drawn showed the card at rest: until it fades, nothing on it moves (hover redraws itself).
    private bool _settled;

    /// <summary>One line, cut with an ellipsis.</summary>
    protected readonly StringFormat Line;

    /// <summary>Wrapping text.</summary>
    protected readonly StringFormat Wrap = new(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisWord };

    protected DateTime AppearStart;
    protected DateTime? FadeStart;

    /// <param name="measureTrailingSpaces">The pill measures text with its trailing spaces; the toast never did, and its layout stays as it was.</param>
    protected LayeredCard(bool clickThrough, bool measureTrailingSpaces) : base(layered: true, clickThrough)
    {
        Line = new StringFormat(StringFormat.GenericTypographic)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip
                | (measureTrailingSpaces ? StringFormatFlags.MeasureTrailingSpaces : 0),
        };
        _timer.Tick += (_, _) => OnTick();
    }

    protected override void OnPaint(PaintEventArgs e) { }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    /// <summary>One animation frame, as the 33 ms timer runs it.</summary>
    protected abstract void OnTick();

    // ---------------- fonts ----------------

    /// <summary>Creates the fonts with <see cref="NewFont"/>; runs again when the DPI changes.</summary>
    protected abstract void BuildFonts();

    protected void EnsureFonts()
    {
        if (_fonts.Count > 0 && _fontDpi == DeviceDpi) return;
        foreach (var f in _fonts) f.Dispose();
        _fonts.Clear();
        _fontDpi = DeviceDpi;
        BuildFonts();
    }

    /// <summary>A font of <paramref name="pixels"/> at 96 dpi, scaled to this window's DPI; disposed with the card.</summary>
    protected Font NewFont(string face, float pixels)
    {
        var font = new Font(face, pixels * S, FontStyle.Regular, GraphicsUnit.Pixel);
        _fonts.Add(font);
        return font;
    }

    protected static string Pick(string preferred, string fallback) =>
        FontFamily.Families.Any(f => f.Name == preferred) ? preferred : fallback;

    // ---------------- painting ----------------

    protected static void ConfigureText(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias; // unhinted like macOS; GridFit spread some word gaps
    }

    protected static float Ease(float t) => 1 - MathF.Pow(1 - Math.Clamp(t, 0f, 1f), 3);

    // ---------------- fade and frame clock ----------------

    /// <summary>The window's alpha parts: <c>Appear</c> rises from 0 to 1 after the show, <c>Fade</c> falls from 1 to 0 once the fade-out began.</summary>
    protected (float Appear, float Fade) FadeParts(DateTime now, float appearSeconds, float fadeSeconds) =>
        (Ease((float)(now - AppearStart).TotalSeconds / appearSeconds),
         FadeStart == null ? 1f : 1f - Ease((float)(now - FadeStart.Value).TotalSeconds / fadeSeconds));

    protected bool Appearing(DateTime now, float appearSeconds) => (now - AppearStart).TotalSeconds < appearSeconds;

    protected bool FadeFinished(DateTime now, float fadeSeconds) =>
        FadeStart != null && (now - FadeStart.Value).TotalSeconds >= fadeSeconds;

    protected static byte AlphaOf(float appear, float fade) => (byte)Math.Clamp(255 * appear * fade, 0, 255);

    /// <summary>True when the frame can be skipped: nothing animates and the card at rest is already drawn.</summary>
    protected bool SkipFrame(bool animating)
    {
        if (!animating && _settled) return true;
        _settled = !animating;
        return false;
    }

    /// <summary>The card changed: start the timer and draw the next frame even if it was at rest.</summary>
    protected void StartFrames()
    {
        _settled = false;
        _timer.Start();
    }

    protected void StopFrames() => _timer.Stop();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            foreach (var f in _fonts) f.Dispose();
            Line.Dispose();
            Wrap.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Marks the recording pill and the toast both draw; the caller sets the pen, the colour and the size.</summary>
internal static class OverlayGlyphs
{
    /// <summary>✕ centred on (<paramref name="cx"/>, <paramref name="cy"/>), arms of <paramref name="k"/> to each side.</summary>
    public static void Cross(Graphics g, Pen pen, float cx, float cy, float k)
    {
        g.DrawLine(pen, cx - k, cy - k, cx + k, cy + k);
        g.DrawLine(pen, cx + k, cy - k, cx - k, cy + k);
    }

    /// <summary>
    /// The "i": a stem and a dot above it. The stem runs from <paramref name="stemTop"/> to <paramref name="stemBottom"/>
    /// (96-dpi pixels below the centre), everything scaled by <paramref name="s"/> and <paramref name="grow"/> (the pill's pop-in).
    /// </summary>
    public static void InfoMark(Graphics g, Pen stem, Brush dot, PointF c, float s, float stemTop, float stemBottom, float grow = 1f)
    {
        g.DrawLine(stem, c.X, c.Y + stemTop * s * grow, c.X, c.Y + stemBottom * s * grow);
        float d = 1.3f * s * grow;
        g.FillEllipse(dot, c.X - d, c.Y - 4.8f * s - d, d * 2, d * 2);
    }
}
