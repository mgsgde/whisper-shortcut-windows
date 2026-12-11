using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WhisperShortcut;

/// <summary>
/// A small capsule next to a title, like the Mac's badges: „Erforderlich“ (PermissionsOverview) and the key status
/// (APIKeyStatusChip). Text and optional glyph in the tone's color on that color at 15 %.
/// </summary>
internal sealed class Pill : Control
{
    private const int PadX = 7, PadY = 2, GlyphGap = 4;
    private static readonly Font GlyphFont = new(Theme.Icons.FontFamily, 8f);
    private Tone _tone;
    private string? _glyph;

    public Pill(string text, Tone tone = Tone.Accent, string? glyph = null)
    {
        _tone = tone;
        _glyph = glyph;
        Text = text;
        Font = Theme.Small;
        AccessibleRole = AccessibleRole.StaticText;
        TabStop = false;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
        Size = GetPreferredSize(Size.Empty);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Tone Tone
    {
        get => _tone;
        set
        {
            if (_tone == value) return;
            _tone = value;
            Invalidate();
        }
    }

    /// <summary>Segoe Fluent glyph before the text, or null.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Glyph
    {
        get => _glyph;
        set
        {
            if (_glyph == value) return;
            _glyph = value;
            Size = GetPreferredSize(Size.Empty);
            Invalidate();
        }
    }

    /// <summary>Changes text, tone and glyph at once (a status that moves on).</summary>
    public void Set(string text, Tone tone, string? glyph = null)
    {
        _tone = tone;
        _glyph = glyph;
        Text = text;
        Size = GetPreferredSize(Size.Empty);
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        var text = TextRenderer.MeasureText(Text, Font, Size.Empty, flags);
        int glyph = _glyph == null ? 0 : TextRenderer.MeasureText(_glyph, GlyphFont, Size.Empty, flags).Width + LogicalToDeviceUnits(GlyphGap);
        return new Size(glyph + text.Width + 2 * LogicalToDeviceUnits(PadX), text.Height + 2 * LogicalToDeviceUnits(PadY));
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Size = GetPreferredSize(Size.Empty);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = Text;
        Size = GetPreferredSize(Size.Empty);
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Size = GetPreferredSize(Size.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = Parent?.BackColor ?? Theme.Card;
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var fore = Theme.HighContrast ? SystemColors.WindowText : _tone == Tone.Accent ? Theme.Accent : Theme.Fore(_tone);
        using (var path = Theme.Rounded(new RectangleF(0, 0, Width - 1, Height - 1), (Height - 1) / 2f))
        using (var fill = new SolidBrush(Theme.HighContrast ? SystemColors.Window : Blend(back, fore, 0.15f)))
        {
            g.FillPath(fill, path);
            if (Theme.HighContrast)
            {
                using var pen = new Pen(SystemColors.WindowText);
                g.DrawPath(pen, path);
            }
        }
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        int x = LogicalToDeviceUnits(PadX);
        if (_glyph != null)
        {
            int w = TextRenderer.MeasureText(_glyph, GlyphFont, Size.Empty, flags).Width;
            TextRenderer.DrawText(g, _glyph, GlyphFont, new Rectangle(x, 0, w, Height), fore, flags);
            x += w + LogicalToDeviceUnits(GlyphGap);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Height), fore, flags);
    }

    private static Color Blend(Color back, Color fore, float amount) => Color.FromArgb(
        (int)(back.R + (fore.R - back.R) * amount), (int)(back.G + (fore.G - back.G) * amount), (int)(back.B + (fore.B - back.B) * amount));
}
