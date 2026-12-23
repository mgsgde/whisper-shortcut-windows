using System.Drawing.Drawing2D;

namespace WhisperShortcut;

/// <summary>
/// What the meeting card and the read-aloud card share: the dark card colours, a position the user can drag the
/// card to (and that is remembered while it is still on a screen), the pill button and the spinner.
/// Hit tests, layout and the rest of the painting stay per window.
/// </summary>
internal abstract class DraggableCard : OverlayForm
{
    protected static readonly Color Back = Color.FromArgb(30, 30, 30);
    protected static readonly Color Border = Color.FromArgb(62, 62, 62);
    protected static readonly Color Primary = Color.White;
    protected static readonly Color Muted = Color.FromArgb(150, 150, 150);
    protected static readonly Color ButtonBack = Color.FromArgb(58, 58, 58);
    protected static readonly Color ButtonHover = Color.FromArgb(80, 80, 80);

    // Dragging: where the mouse went down, and where the window was then.
    private Point? _dragFrom;
    private Point _dragOrigin;
    private Point? _userLocation;

    protected DraggableCard() : base(layered: false, clickThrough: false)
    {
        BackColor = Back;
        DoubleBuffered = true;
        Opacity = 0.97;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRoundedBorder(Border);
    }

    /// <summary>True where a press starts a drag: on the card, not on a button or the progress bar.</summary>
    protected abstract bool IsDragArea(Point p);

    /// <summary>The window's bounds: where the user dragged it if that is still on a screen, else <paramref name="defaultLocation"/>.</summary>
    protected void Place(Size size, Point defaultLocation)
    {
        var location = _userLocation is { } placed && Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Rectangle(placed, size)))
            ? placed
            : defaultLocation;
        if (Size != size || Location != location) SetBounds(location.X, location.Y, size.Width, size.Height);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !IsDragArea(e.Location)) return;
        _dragFrom = Cursor.Position;
        _dragOrigin = Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragFrom = null;
    }

    /// <summary>Call first in OnMouseMove: moves the card while the button is held and returns true, the move is then handled.</summary>
    protected bool DragMove(MouseEventArgs e)
    {
        if (_dragFrom is not { } from || e.Button != MouseButtons.Left) return false;
        var now = Cursor.Position;
        Location = new Point(_dragOrigin.X + now.X - from.X, _dragOrigin.Y + now.Y - from.Y);
        _userLocation = Location;
        return true;
    }

    protected static Size MeasureLabel(Graphics g, string label, Font font) =>
        TextRenderer.MeasureText(g, label, font, Size.Empty, TextFormatFlags.NoPadding);

    /// <summary>A rounded button with its label centred; <paramref name="labelSize"/> comes from <see cref="MeasureLabel"/>.</summary>
    protected static void DrawPillButton(Graphics g, RectangleF box, string label, Font font, Size labelSize, bool hover, float s)
    {
        using (var fill = new SolidBrush(hover ? ButtonHover : ButtonBack))
        using (var path = Theme.Rounded(box, 6 * s))
            g.FillPath(fill, path);
        TextRenderer.DrawText(g, label, font,
            new Point((int)(box.X + (box.Width - labelSize.Width) / 2f), (int)(box.Y + (box.Height - labelSize.Height) / 2f)),
            Primary, TextFormatFlags.NoPadding);
    }

    /// <summary>A faint ring with a bright arc turning <paramref name="degreesPerTick"/> per tick (the windows differ in speed).</summary>
    protected static void DrawSpinner(Graphics g, PointF c, float s, Color color, int tick, int degreesPerTick)
    {
        float r = 6.5f * s;
        using var track = new Pen(Color.FromArgb(70, color), 2.2f * s);
        using var arc = new Pen(color, 2.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var box = new RectangleF(c.X - r, c.Y - r, r * 2, r * 2);
        g.DrawEllipse(track, box);
        g.DrawArc(arc, box, tick * degreesPerTick % 360, 100);
    }
}
