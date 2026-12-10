using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WhisperShortcut;

/// <summary>
/// A small capsule label next to a title, like the Mac's „Erforderlich“/„Optional“ badges (PermissionsOverview):
/// accent text on the accent at 15 % for <see cref="Accent"/>, otherwise the secondary color.
/// </summary>
internal sealed class Pill : Control
{
    private const int PadX = 6, PadY = 1;

    public Pill(string text, bool accent = true)
    {
        Text = text;
        Accent = accent;
        Font = Theme.Small;
        AccessibleName = text;
        AccessibleRole = AccessibleRole.StaticText;
        TabStop = false;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
        Size = GetPreferredSize(Size.Empty);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Accent { get; }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        return new Size(text.Width + 2 * LogicalToDeviceUnits(PadX), text.Height + 2 * LogicalToDeviceUnits(PadY));
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Size = GetPreferredSize(Size.Empty);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Size = GetPreferredSize(Size.Empty);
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
        var fore = Theme.HighContrast ? SystemColors.WindowText : Accent ? Theme.Accent : Theme.Fore(Tone.Secondary);
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var path = Theme.Rounded(r, Height / 2f))
        using (var fill = new SolidBrush(Theme.HighContrast ? SystemColors.Window : Blend(back, fore, 0.15f)))
        {
            g.FillPath(fill, path);
            if (Theme.HighContrast)
            {
                using var pen = new Pen(SystemColors.WindowText);
                g.DrawPath(pen, path);
            }
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, fore,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private static Color Blend(Color back, Color fore, float amount) => Color.FromArgb(
        (int)(back.R + (fore.R - back.R) * amount), (int)(back.G + (fore.G - back.G) * amount), (int)(back.B + (fore.B - back.B) * amount));
}
