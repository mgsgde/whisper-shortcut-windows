using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WhisperShortcut;

/// <summary>
/// Colors and fonts of the settings window, following the Windows 11 settings app in light and dark.
/// Only the settings window uses it: the tray menu and the recording overlay keep their own look.
/// The controls below read the colors when they paint, so a theme switch only needs <see cref="Apply"/>
/// (<see cref="Follow"/> does that for a window).
/// </summary>
internal static class Theme
{
    public static bool Dark { get; private set; } = ReadDark();
    public static bool HighContrast { get; private set; } = SystemInformation.HighContrast;

    /// <summary>Re-reads app mode and high contrast from Windows. True when either changed.</summary>
    public static bool Refresh()
    {
        bool dark = ReadDark();
        bool hc = SystemInformation.HighContrast;
        if (dark == Dark && hc == HighContrast) return false;
        Dark = dark;
        HighContrast = hc;
        return true;
    }

    private static Action? _changed;
    private static bool _watching;

    /// <summary>
    /// Light/dark or high contrast switched in Windows; the colors here are the new ones already.
    /// One Windows subscription for all windows, made with the first subscriber and kept for the life of the app.
    /// </summary>
    public static event Action? Changed
    {
        add
        {
            _changed += value;
            if (_watching) return;
            _watching = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }
        remove => _changed -= value;
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General
                or UserPreferenceCategory.Color
                or UserPreferenceCategory.Accessibility)
            || !Refresh()) return;
        Core.Log.Info($"Theme {(Dark ? "dark" : "light")}");
        _changed?.Invoke();
    }

    /// <summary>Repaints <paramref name="form"/> in the new colors on every <see cref="Changed"/>, until it is disposed.</summary>
    public static void Follow(Form form)
    {
        void Reapply()
        {
            if (!form.IsDisposed && form.IsHandleCreated) form.BeginInvoke(() => Apply(form));
        }
        Changed += Reapply;
        // WHY on Disposed and not on FormClosed: a window built in advance can be disposed without ever being closed.
        form.Disposed += (_, _) => Changed -= Reapply;
    }

    private static bool ReadDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch { return false; }
    }

    private static Color Pick(int light, int dark) => Color.FromArgb(255, Color.FromArgb(Dark ? dark : light));

    public static Color Window => HighContrast ? SystemColors.Window : Pick(0xF3F3F3, 0x202020);
    public static Color Card => HighContrast ? SystemColors.Window : Pick(0xFBFBFB, 0x2B2B2B);
    public static Color CardBorder => HighContrast ? SystemColors.WindowFrame : Pick(0xE5E5E5, 0x1D1D1D);
    public static Color Divider => HighContrast ? SystemColors.WindowFrame : Pick(0xEAEAEA, 0x1D1D1D);
    public static Color Text => HighContrast ? SystemColors.WindowText : Pick(0x1B1B1B, 0xFFFFFF);
    public static Color Secondary => HighContrast ? SystemColors.GrayText : Pick(0x616161, 0xC5C5C5);
    public static Color Disabled => HighContrast ? SystemColors.GrayText : Pick(0xA0A0A0, 0x787878);
    public static Color Field => HighContrast ? SystemColors.Window : Pick(0xFFFFFF, 0x2F2F2F);
    public static Color FieldBorder => HighContrast ? SystemColors.WindowFrame : Pick(0xE0E0E0, 0x3A3A3A);
    public static Color FieldBottom => HighContrast ? SystemColors.WindowFrame : Pick(0x8A8A8A, 0x9A9A9A);
    public static Color ItemSelected => HighContrast ? SystemColors.Highlight : Pick(0xE8F1FA, 0x3A3A3A);
    public static Color NavSelected => HighContrast ? SystemColors.Highlight : Pick(0xEAEAEA, 0x2D2D2D);
    public static Color NavHover => HighContrast ? SystemColors.HotTrack : Pick(0xEDEDED, 0x292929);
    public static Color Accent => HighContrast ? SystemColors.Highlight : Pick(0x005FB8, 0x60CDFF);
    public static Color AccentHover => HighContrast ? SystemColors.Highlight : Pick(0x1A6FC0, 0x5BBDEC);
    public static Color AccentPressed => HighContrast ? SystemColors.Highlight : Pick(0x3381CA, 0x55A9D1);
    public static Color AccentText => HighContrast ? SystemColors.HighlightText : Pick(0xFFFFFF, 0x000000);
    public static Color Button => HighContrast ? SystemColors.ButtonFace : Pick(0xFEFEFE, 0x373737);
    public static Color ButtonHover => HighContrast ? SystemColors.ButtonFace : Pick(0xF6F6F6, 0x3D3D3D);
    public static Color ButtonPressed => HighContrast ? SystemColors.ButtonShadow : Pick(0xF0F0F0, 0x323232);
    public static Color ButtonBorder => HighContrast ? SystemColors.WindowFrame : Pick(0xD3D3D3, 0x454545);
    public static Color Track => HighContrast ? SystemColors.WindowFrame : Pick(0xD9D9D9, 0x454545);
    public static Color Good => HighContrast ? SystemColors.WindowText : Pick(0x0F7B0F, 0x6CCB5F);
    public static Color Bad => HighContrast ? SystemColors.WindowText : Pick(0xC42B1C, 0xFF99A4);
    public static Color Caution => HighContrast ? SystemColors.WindowText : Pick(0x9D5D00, 0xFCE100);
    public static Color OnSelected => HighContrast ? SystemColors.HighlightText : Text;

    public static Color Fore(Tone tone) => tone switch
    {
        Tone.Secondary => Secondary,
        Tone.Good => Good,
        Tone.Bad => Bad,
        Tone.Caution => Caution,
        Tone.Accent => Accent,
        _ => Text,
    };

    public static Tone ToneOf(Core.OfflineDownloadTone tone) => tone switch
    {
        Core.OfflineDownloadTone.Done => Tone.Good,
        Core.OfflineDownloadTone.Failed => Tone.Bad,
        _ => Tone.Secondary,
    };

    // Segoe UI Variable is the Windows 11 UI font; Windows 10 has only Segoe UI. GDI+ silently falls
    // back to Microsoft Sans Serif for a missing family, which the Name check catches.
    public static readonly Font Body = FontOr("Segoe UI Variable Text", "Segoe UI", 10.5f);
    public static readonly Font Small = FontOr("Segoe UI Variable Small", "Segoe UI", 9f);
    public static readonly Font Strong = new("Segoe UI Semibold", 10.5f);
    // Mac section headings are large (SectionHeader); between the 20 pt page title and the 10.5 pt body.
    public static readonly Font Section = new("Segoe UI Semibold", 14f);
    public static readonly Font SectionIcon = FontOr("Segoe Fluent Icons", "Segoe MDL2 Assets", 14f);
    public static readonly Font Title = new("Segoe UI Semibold", 20f);
    public static readonly Font AppTitle = new("Segoe UI Semibold", 11f);
    public static readonly Font Icons = FontOr("Segoe Fluent Icons", "Segoe MDL2 Assets", 12f);
    public static readonly Font SmallIcons = new(Icons.FontFamily, 8f);

    private static Font FontOr(string family, string fallback, float size)
    {
        var font = new Font(family, size);
        if (font.Name == family) return font;
        font.Dispose();
        return new Font(fallback, size);
    }

    /// <summary>Colors the standard controls under <paramref name="root"/> and repaints the custom ones.</summary>
    public static void Apply(Control root)
    {
        switch (root)
        {
            case Form form:
                form.BackColor = Window;
                form.ForeColor = Text;
                TitleBar(form);
                break;
            case TextBox box:
                box.BackColor = Field;
                box.ForeColor = Text;
                if (box.Multiline) NativeTheme(box, "Explorer");
                break;
            case ComboBox combo:
                combo.BackColor = Field;
                combo.ForeColor = Text;
                NativeTheme(combo, "CFD");
                break;
            case LinkLabel link:
                link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = Accent;
                link.DisabledLinkColor = Disabled;
                break;
            case ScrollableControl { AutoScroll: true } scroll:
                NativeTheme(scroll, "Explorer");
                break;
        }
        foreach (Control child in root.Controls) Apply(child);
        root.Invalidate();
    }

    /// <summary>Dark title bar and, on Windows 11, a caption in the window color (no white strip on top).</summary>
    public static void TitleBar(Form form)
    {
        if (!form.IsHandleCreated) return;
        int dark = Dark && !HighContrast ? 1 : 0;
        _ = NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int caption = ColorTranslator.ToWin32(Window);
        _ = NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
    }

    /// <summary>Scroll bars and drop-down lists follow the theme ("DarkMode_Explorer" is what Explorer uses).</summary>
    private static void NativeTheme(Control control, string lightClass)
    {
        void Set() => _ = SetWindowTheme(control.Handle, Dark ? "DarkMode_" + lightClass : lightClass, null);
        if (control.IsHandleCreated) Set();
        else control.HandleCreated += (_, _) => Set();
    }

    /// <summary>Colors for drop-down menus such as "Beispiel einsetzen".</summary>
    public static void Menu(ContextMenuStrip menu)
    {
        menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false };
        menu.BackColor = Card;
        menu.ForeColor = Text;
        menu.Font = Body;
        foreach (ToolStripItem item in menu.Items) item.ForeColor = Text;
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Card;
        public override Color ImageMarginGradientBegin => Card;
        public override Color ImageMarginGradientMiddle => Card;
        public override Color ImageMarginGradientEnd => Card;
        public override Color MenuBorder => ButtonBorder;
        public override Color MenuItemBorder => ItemSelected;
        public override Color MenuItemSelected => ItemSelected;
        public override Color SeparatorDark => Divider;
        public override Color SeparatorLight => Divider;
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);
}

internal enum Tone { Primary, Secondary, Good, Bad, Caution, Accent }

/// <summary>Label whose color is a role (primary, secondary, good …), so a theme switch recolors it.</summary>
internal class ThemedLabel : Label
{
    private Tone _tone;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Tone Tone
    {
        get => _tone;
        set
        {
            // Status lines set their tone on every update and timer tick; an unchanged tone needs no repaint.
            if (_tone == value) return;
            _tone = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public override Color ForeColor
    {
        get => Theme.Fore(_tone);
        set { }
    }
}

/// <summary>
/// A rounded group of settings, like the cards in the Windows 11 settings. Rows stack top to bottom;
/// <see cref="AddRow"/> puts a hairline between them.
/// </summary>
internal sealed class Card : TableLayoutPanel
{
    public Card()
    {
        ColumnCount = 1;
        Dock = DockStyle.Top;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(1);
        Margin = new Padding(0, 0, 0, 4);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public override Color BackColor { get => Theme.Card; set { } }

    public void AddRow(Control row)
    {
        if (Controls.Count > 0) Add(new Divider());
        Add(row);
    }

    /// <summary>Shows or hides a row with the divider above it (the first row: the divider below it).</summary>
    public void SetRowVisible(Control row, bool visible)
    {
        int i = Controls.IndexOf(row);
        if (i < 0) return;
        row.Visible = visible;
        var divider = i > 0 ? Controls[i - 1] : Controls.Count > 1 ? Controls[1] : null;
        if (divider is Divider d) d.Visible = visible;
    }

    private void Add(Control c)
    {
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(c, 0, Controls.Count);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Rounded(r, LogicalToDeviceUnits(6));
        using var fill = new SolidBrush(Theme.Card);
        using var pen = new Pen(_highlighted ? Theme.Accent : Theme.CardBorder);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
    }

    private bool _highlighted;

    /// <summary>Accent rim instead of the hairline, for a card whose switch is on (Mac Offline-Modus card).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Highlighted
    {
        get => _highlighted;
        set
        {
            if (_highlighted == value) return;
            _highlighted = value;
            Invalidate();
        }
    }

    private sealed class Divider : Control
    {
        public Divider()
        {
            Height = 1;
            Dock = DockStyle.Fill;
            Margin = new Padding(0);
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public override Color BackColor { get => Theme.Divider; set { } }
    }
}

/// <summary>
/// A text box in the Windows 11 style: rounded field, a line at the bottom that turns into the accent
/// color while typing. The text box itself has no border and sits inside.
/// </summary>
internal sealed class FieldFrame : Panel
{
    private readonly Control _inner;
    private readonly bool _multiline;

    public FieldFrame(Control inner, bool multiline = false)
    {
        _inner = inner;
        _multiline = multiline;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        Padding = multiline ? new Padding(10, 7, 3, 5) : new Padding(10, 6, 8, 4);
        Margin = new Padding(0, 4, 0, 4);
        Dock = DockStyle.Top;
        if (inner is TextBox box) box.BorderStyle = BorderStyle.None;
        inner.Dock = multiline ? DockStyle.Fill : DockStyle.Top;
        inner.Margin = new Padding(0);
        Controls.Add(inner);
        inner.GotFocus += (_, _) => Invalidate();
        inner.LostFocus += (_, _) => Invalidate();
        if (!multiline) inner.SizeChanged += (_, _) => FitHeight();
        FitHeight();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public override Color BackColor { get => Theme.Field; set { } }

    private void FitHeight()
    {
        if (!_multiline) Height = _inner.Height + Padding.Vertical + 2;
    }

    /// <summary>
    /// A multiline field fills the frame on every resize. Docking alone lost a resize made while the settings window was
    /// still being built (the Vorlagen format box stayed at its first, taller height and ran over the line below).
    /// </summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_multiline && _inner.Bounds != DisplayRectangle) _inner.Bounds = DisplayRectangle;
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        _inner.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        float radius = LogicalToDeviceUnits(4);
        using (var path = Theme.Rounded(r, radius))
        using (var fill = new SolidBrush(Theme.Field))
        using (var pen = new Pen(Theme.FieldBorder))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        // Bottom line: thin grey at rest, 2 px accent while the field has focus.
        bool focused = _inner.ContainsFocus;
        float line = focused ? LogicalToDeviceUnits(2) : 1;
        g.SmoothingMode = SmoothingMode.None;
        using var bottom = new SolidBrush(focused ? Theme.Accent : Theme.FieldBottom);
        g.FillRectangle(bottom, radius, Height - line - 1, Width - 2 * radius, line);
    }
}

/// <summary>Button drawn like a Windows 11 button; <see cref="Accent"/> for the main action (Speichern).</summary>
internal sealed class FluentButton : Button
{
    private bool _hover, _pressed, _accent, _danger;

    public FluentButton(string text, bool accent = false)
    {
        Text = text;
        _accent = accent;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        AutoSize = true;
        MinimumSize = new Size(96, 32);
        Padding = new Padding(10, 0, 10, 0);
        Margin = new Padding(8, 0, 0, 0);
        Font = Theme.Body;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Accent
    {
        get => _accent;
        set { _accent = value; Invalidate(); }
    }

    /// <summary>Destructive action (Zurücksetzen): red text on a normal button, like the Windows 11 settings.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Danger
    {
        get => _danger;
        set { _danger = value; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fill = !Enabled ? Theme.Button
            : _accent ? (_pressed ? Theme.AccentPressed : _hover ? Theme.AccentHover : Theme.Accent)
            : _pressed ? Theme.ButtonPressed : _hover ? Theme.ButtonHover : Theme.Button;
        using (var path = Theme.Rounded(r, LogicalToDeviceUnits(4)))
        using (var brush = new SolidBrush(fill))
        {
            g.FillPath(brush, path);
            if (!_accent || !Enabled)
            {
                using var pen = new Pen(Theme.ButtonBorder);
                g.DrawPath(pen, path);
            }
        }
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(Theme.Text, LogicalToDeviceUnits(2));
            using var path = Theme.Rounded(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), LogicalToDeviceUnits(4));
            g.DrawPath(ring, path);
        }
        Color text = !Enabled ? Theme.Disabled : _accent ? Theme.AccentText : _danger ? Theme.Bad : Theme.Text;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

/// <summary>On/off switch like in the Windows 11 settings, with "Ein"/"Aus" beside it. Still a CheckBox for keyboard and UI Automation.</summary>
internal sealed class ToggleSwitch : CheckBox
{
    private bool _hover;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Size = new Size(88, 28);
        Font = Theme.Body;
        AnnounceState();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnCheckedChanged(EventArgs e) { AnnounceState(); Invalidate(); base.OnCheckedChanged(e); }

    private void AnnounceState() => AccessibleDescription = Checked ? "Ein" : "Aus";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = LogicalToDeviceUnits(40), h = LogicalToDeviceUnits(20);
        var track = new RectangleF(1, (Height - h) / 2, w, h);
        using (var path = Theme.Rounded(track, h / 2))
        {
            if (Checked)
            {
                using var fill = new SolidBrush(!Enabled ? Theme.Disabled : _hover ? Theme.AccentHover : Theme.Accent);
                g.FillPath(fill, path);
            }
            else
            {
                using var pen = new Pen(Enabled ? Theme.Secondary : Theme.Disabled);
                g.DrawPath(pen, path);
            }
        }
        float knob = LogicalToDeviceUnits(_hover && Enabled ? 14 : 12);
        float x = Checked ? track.Right - knob - (h - knob) / 2 : track.X + (h - knob) / 2;
        using (var brush = new SolidBrush(Checked ? Theme.AccentText : Enabled ? Theme.Secondary : Theme.Disabled))
            g.FillEllipse(brush, x, track.Y + (h - knob) / 2, knob, knob);
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(Theme.Text, LogicalToDeviceUnits(2));
            using var path = Theme.Rounded(RectangleF.Inflate(track, 2.5f, 2.5f), h / 2 + 2.5f);
            g.DrawPath(ring, path);
        }
        var textBox = new Rectangle((int)(track.Right + LogicalToDeviceUnits(12)), 0, Width, Height);
        TextRenderer.DrawText(g, Checked ? "Ein" : "Aus", Font, textBox, Enabled ? Theme.Text : Theme.Disabled, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

/// <summary>Round option button in the Windows 11 style (accent ring with a dot when chosen).</summary>
internal sealed class OptionButton : RadioButton
{
    private bool _hover;

    public OptionButton(string text)
    {
        Text = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Font = Theme.Strong;
        Margin = new Padding(0);
        Dock = DockStyle.Top;
        Height = 26;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float d = LogicalToDeviceUnits(20);
        var circle = new RectangleF(1, (Height - d) / 2, d, d);
        if (Checked)
        {
            using var fill = new SolidBrush(Theme.Accent);
            g.FillEllipse(fill, circle);
            float dot = LogicalToDeviceUnits(_hover ? 10 : 8);
            using var inner = new SolidBrush(Theme.AccentText);
            g.FillEllipse(inner, circle.X + (d - dot) / 2, circle.Y + (d - dot) / 2, dot, dot);
        }
        else
        {
            using var fill = new SolidBrush(Theme.Field);
            using var pen = new Pen(_hover ? Theme.Text : Theme.Secondary);
            g.FillEllipse(fill, circle);
            g.DrawEllipse(pen, circle);
        }
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(Theme.Text, LogicalToDeviceUnits(2));
            g.DrawEllipse(ring, RectangleF.Inflate(circle, 2.5f, 2.5f));
        }
        var text = new Rectangle((int)(circle.Right + LogicalToDeviceUnits(12)), 0, Width, Height);
        TextRenderer.DrawText(g, Text, Font, text, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

/// <summary>Drop-down list drawn in the theme colors (the closed box and the open list).</summary>
internal sealed class FluentCombo : ComboBox
{
    public FluentCombo()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        Font = Theme.Body;
        Margin = new Padding(0, 4, 0, 4);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 32 px closed height like the buttons; ItemHeight is in device pixels and not scaled by WinForms.
        ItemHeight = LogicalToDeviceUnits(26);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // The flat combo draws its frame in the text color (white in dark mode) and a tiny arrow:
        // paint over both with the field frame and a chevron like the Windows 11 combo boxes.
        if (m.Msg != 0x000F /* WM_PAINT */ || !IsHandleCreated) return;
        using var g = Graphics.FromHwnd(Handle);
        int arrow = SystemInformation.VerticalScrollBarWidth + LogicalToDeviceUnits(4);
        var box = new Rectangle(Width - arrow - 1, 1, arrow, Height - 2);
        using (var back = new SolidBrush(Enabled ? Theme.Field : Theme.Button)) g.FillRectangle(back, box);
        using (var pen = new Pen(Focused || DroppedDown ? Theme.Accent : Theme.FieldBorder))
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(g, "\uE70D", Theme.SmallIcons, box,
            Enabled ? Theme.Secondary : Theme.Disabled, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
        bool selected = !edit && (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? Theme.ItemSelected : Theme.Field))
            e.Graphics.FillRectangle(back, e.Bounds);
        var text = Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(6), 0);
        Color fore = !Enabled ? Theme.Disabled : selected ? Theme.OnSelected : Theme.Text;
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text, fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        if (edit && Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, text, Theme.Text, Theme.Field);
    }
}

/// <summary>A page entry on the left, drawn like the Windows 11 settings (icon, pill, accent bar when selected).</summary>
internal sealed class NavItem : Button
{
    private readonly string _icon;
    private bool _selected, _hover;

    public NavItem(string text, string icon)
    {
        Text = text;
        _icon = icon;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Body;
        TabStop = true;
        AccessibleRole = AccessibleRole.PageTab;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set { _selected = value; AccessibleDescription = value ? "ausgewählt" : null; Invalidate(); }
    }

    /// <summary>Raised on mouse press (like a tab, so a click that loses the window's activation
    /// halfway still switches) and on keyboard or UI Automation clicks.</summary>
    public event EventHandler? Picked;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) Picked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        // A mouse click already raised Picked on press.
        if (MouseButtons == MouseButtons.None) Picked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Window);
        var r = new RectangleF(0.5f, 2.5f, Width - 1, Height - 5);
        if (_selected || _hover)
        {
            using var fill = new SolidBrush(_selected ? Theme.NavSelected : Theme.NavHover);
            using var path = Theme.Rounded(r, LogicalToDeviceUnits(4));
            g.FillPath(fill, path);
        }
        if (_selected)
        {
            float barH = LogicalToDeviceUnits(16), barW = LogicalToDeviceUnits(3);
            using var bar = new SolidBrush(Theme.Accent);
            using var path = Theme.Rounded(new RectangleF(r.X + 1, (Height - barH) / 2, barW, barH), barW / 2);
            g.FillPath(bar, path);
        }
        Color fore = Theme.HighContrast && _selected ? Theme.OnSelected : Theme.Text;
        int left = LogicalToDeviceUnits(14);
        TextRenderer.DrawText(g, _icon, Theme.Icons, new Rectangle(left, 0, LogicalToDeviceUnits(20), Height), fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        int textLeft = left + LogicalToDeviceUnits(32);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(textLeft, 0, Width - textLeft - LogicalToDeviceUnits(4), Height),
            fore, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(Theme.Text, LogicalToDeviceUnits(2));
            using var path = Theme.Rounded(RectangleF.Inflate(r, -1, -1), LogicalToDeviceUnits(4));
            g.DrawPath(ring, path);
        }
    }
}

/// <summary>Thin rounded bar: microphone level (<see cref="Good"/> green) or download progress (accent).</summary>
internal sealed class Bar : Control
{
    private readonly bool _level;
    private float _shown;

    /// <param name="level">Level meter: quick rise and slow fall. Otherwise a plain 0-100 % progress bar.</param>
    public Bar(bool level)
    {
        _level = level;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = level ? 6 : 4;
        Dock = DockStyle.Top;
    }

    /// <summary>0..1.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Value
    {
        get => _shown;
        set
        {
            if (_level)
            {
                // Speech peaks are short; falling slowly keeps the bar readable.
                float v = Math.Clamp(value * 2.5f, 0, 1);
                _shown = v > _shown ? v : Math.Max(v, _shown - 0.04f);
            }
            else _shown = Math.Clamp(value, 0, 1);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        var track = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var back = new SolidBrush(Theme.Track))
        using (var path = Theme.Rounded(track, Height / 2f))
            g.FillPath(back, path);
        if (_shown <= 0.01f) return;
        var fill = new RectangleF(0, 0, Math.Max(Height, (Width - 1) * _shown), Height - 1);
        using var brush = new SolidBrush(_level ? Theme.Good : Theme.Accent);
        using var fillPath = Theme.Rounded(fill, Height / 2f);
        g.FillPath(brush, fillPath);
    }
}

/// <summary>
/// One tile of a model picker (Mac ModelTile): the model's name and, below it, why it is featured or what it still
/// needs. The chosen tile is filled with the accent color.
/// </summary>
internal sealed class ModelTile : Button
{
    private bool _selected, _hover;
    private readonly string _badges;

    public ModelTile(string name, string badges)
    {
        Text = name;
        _badges = badges;
        AccessibleName = badges.Length > 0 ? $"{name}, {badges}" : name;
        AccessibleRole = AccessibleRole.RadioButton;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Strong;
        TabStop = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set { _selected = value; AccessibleDescription = value ? "ausgewählt" : null; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Card);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        float radius = LogicalToDeviceUnits(6);
        bool on = _selected && Enabled;
        using (var fill = new SolidBrush(on ? Theme.Accent : _hover && Enabled ? Theme.ButtonHover : Theme.Button))
        using (var path = Theme.Rounded(r, radius))
        {
            g.FillPath(fill, path);
            using var border = new Pen(on ? Theme.Accent : Theme.ButtonBorder);
            g.DrawPath(border, path);
        }
        Color fore = !Enabled ? Theme.Disabled : on ? Theme.AccentText : Theme.Text;
        Color sub = !Enabled ? Theme.Disabled : on ? Theme.AccentText : Theme.Secondary;
        int pad = LogicalToDeviceUnits(8), half = Height / 2;
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Text, Font, new Rectangle(pad, 0, Width - 2 * pad, _badges.Length > 0 ? half + LogicalToDeviceUnits(2) : Height),
            fore, flags | (_badges.Length > 0 ? TextFormatFlags.Bottom : TextFormatFlags.VerticalCenter));
        if (_badges.Length > 0)
            TextRenderer.DrawText(g, _badges, Theme.Small, new Rectangle(pad, half + LogicalToDeviceUnits(2), Width - 2 * pad, half - LogicalToDeviceUnits(2)),
                sub, flags | TextFormatFlags.Top);
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(Theme.Text, LogicalToDeviceUnits(2));
            using var path = Theme.Rounded(RectangleF.Inflate(r, -2, -2), radius);
            g.DrawPath(ring, path);
        }
    }
}
