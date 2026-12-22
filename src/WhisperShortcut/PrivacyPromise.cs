namespace WhisperShortcut;

/// <summary>
/// The privacy promise card (Mac PrivacyPermissionsTab „Datenschutz“ and WelcomePrivacyDetails): title, the
/// open-source banner, four ✓ lines. The texts live in <see cref="Core.PrivacyCopy"/>. Built by the settings page and
/// by the tour's details window; <paramref name="fit"/> gives each wrapping label its width (label, inset at 96 dpi).
/// </summary>
internal static class PrivacyPromise
{
    private const int Pad = 16;

    public static Card Build(Action<Label, int> fit, Action<string> openWeb)
    {
        var block = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(Pad, 14, Pad, 14), Margin = new Padding(0),
        };
        block.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        block.ControlAdded += (_, _) => block.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Title only: the section heading above already carries the lock (the Mac shows one in each place).
        block.Controls.Add(new ThemedLabel { Text = Core.PrivacyCopy.PromiseTitle, Font = Theme.Strong, AutoSize = true, Margin = new Padding(0, 0, 0, 10), UseMnemonic = false });

        block.Controls.Add(Banner(fit, openWeb));

        foreach (var bullet in Core.PrivacyCopy.PromiseBullets) block.Controls.Add(CheckRow(bullet, fit, 2 * Pad));

        var card = new Card();
        card.AddRow(block);
        return card;
    }

    /// <summary>
    /// A green check and a wrapping line (Mac checkmark.circle.fill rows). <paramref name="inset"/> = how much narrower
    /// than the page the row's container is; <paramref name="small"/> uses the caption font (Mac offlineModeBullet).
    /// </summary>
    public static Control CheckRow(string text, Action<Label, int> fit, int inset, bool small = false)
    {
        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Margin = new Padding(0, small ? 2 : 4, 0, small ? 2 : 4) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.Controls.Add(new ThemedLabel { Text = "", Font = Theme.Icons, Tone = Tone.Good, AutoSize = true, Margin = new Padding(0, small ? 1 : 3, 8, 0), AccessibleRole = AccessibleRole.None }, 0, 0);
        var label = new ThemedLabel { Text = text, AutoSize = true, Margin = new Padding(0), UseMnemonic = false };
        if (small)
        {
            label.Font = Theme.Small;
            label.Tone = Tone.Secondary;
        }
        fit(label, inset + 28);
        row.Controls.Add(label, 1, 0);
        return row;
    }

    /// <summary>
    /// The tour's „Details zum Datenschutz“ (Mac WelcomePrivacyDetails, a popover there): the same card in a small
    /// window over the tour, closed with „Schließen“ or Esc.
    /// </summary>
    public static void ShowDetails(IWin32Window owner, Action<string> openWeb)
    {
        const int width = 520;
        using var dialog = new Form
        {
            Text = Core.PrivacyCopy.TourLink, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoScaleDimensions = new SizeF(96F, 96F),
            AutoScaleMode = AutoScaleMode.Dpi, Font = Theme.Body, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(18), KeyPreview = true,
        };
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Width = width, Margin = new Padding(0) };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        stack.ControlAdded += (_, _) => stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(Build((label, inset) => label.MaximumSize = new Size(width - inset, 0), openWeb));
        var close = new FluentButton("Schließen", accent: true) { MinimumSize = new Size(110, 32), Anchor = AnchorStyles.Right, Margin = new Padding(0, 12, 0, 0) };
        close.Click += (_, _) => dialog.Close();
        stack.Controls.Add(close);
        dialog.Controls.Add(stack);
        dialog.AcceptButton = close;
        dialog.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) dialog.Close(); };
        dialog.Load += (_, _) => Theme.Apply(dialog);
        Core.Log.Info("Welcome: privacy details opened");
        dialog.ShowDialog(owner);
    }

    /// <summary>Mac OpenSourceBanner: an accent-tinted box with the repository link.</summary>
    private static Control Banner(Action<Label, int> fit, Action<string> openWeb)
    {
        var box = new TintedBox();
        box.Controls.Add(new ThemedLabel { Text = Core.PrivacyCopy.OpenSourceHeadline, Font = Theme.Strong, AutoSize = true, Margin = new Padding(0), UseMnemonic = false });
        var detail = new ThemedLabel { Text = Core.PrivacyCopy.OpenSourceDetail, Tone = Tone.Secondary, AutoSize = true, Margin = new Padding(0, 2, 0, 4), UseMnemonic = false };
        fit(detail, 2 * Pad + 28);
        box.Controls.Add(detail);
        var link = new LinkLabel
        {
            Text = Core.AppIdentity.GitHubRepo + " ↗", AutoSize = true, Margin = new Padding(0),
            AccessibleName = Core.PrivacyCopy.OpenSourceAccessibleName, UseMnemonic = false,
        };
        link.LinkClicked += (_, _) => openWeb(Core.PrivacyCopy.RepositoryUrl);
        box.Controls.Add(link);
        return box;
    }

    /// <summary>A stack with the accent at 10 % behind it and a 35 % rim (Mac OpenSourceBanner).</summary>
    private sealed class TintedBox : TableLayoutPanel
    {
        public TintedBox()
        {
            ColumnCount = 1;
            Dock = DockStyle.Top;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(14, 10, 14, 10);
            Margin = new Padding(0, 0, 0, 8);
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ControlAdded += (_, _) => RowStyles.Add(new RowStyle(SizeType.AutoSize));
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public override Color BackColor { get => Theme.HighContrast ? SystemColors.Window : Blend(Theme.Card, Theme.Accent, 0.10f); set { } }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Card);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var path = Theme.Rounded(r, LogicalToDeviceUnits(6));
            using var fill = new SolidBrush(BackColor);
            using var pen = new Pen(Theme.HighContrast ? SystemColors.WindowFrame : Blend(Theme.Card, Theme.Accent, 0.35f));
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        private static Color Blend(Color back, Color fore, float amount) => Color.FromArgb(
            (int)(back.R + (fore.R - back.R) * amount), (int)(back.G + (fore.G - back.G) * amount), (int)(back.B + (fore.B - back.B) * amount));
    }
}
