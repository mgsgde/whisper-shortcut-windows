using static WhisperShortcut.NativeMethods;

namespace WhisperShortcut;

/// <summary>
/// Picks the hotkey that starts and ends a meeting. A dialog of its own instead of a row in the
/// settings window: the meeting key is optional (none by default, the tray menu is enough for most),
/// and the settings window's hotkey page is shared by several changes in flight.
/// </summary>
internal sealed class MeetingHotkeyDialog : Form
{
    /// <summary>
    /// Shows the dialog. Returns the new stored hotkey, "" when the user removed it, or null when the
    /// dialog was closed without a change. <paramref name="taken"/> are the owners and keys of the other
    /// functions; the same combination cannot be picked twice.
    /// </summary>
    public static string? Ask(string current, IReadOnlyCollection<(string Owner, string Key)> taken)
    {
        using var dialog = new MeetingHotkeyDialog(current, taken);
        dialog.ShowDialog();
        return dialog._result;
    }

    private readonly HotkeyBox _box;
    private readonly ThemedLabel _error;
    private readonly IReadOnlyCollection<(string Owner, string Key)> _taken;
    private string? _result;

    private MeetingHotkeyDialog(string current, IReadOnlyCollection<(string Owner, string Key)> taken)
    {
        _taken = taken;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = Core.AppIdentity.Current.DisplayName;
        Font = Theme.Body;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = true; // opened from the tray: without a taskbar button it can vanish behind other windows
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(24, 20, 24, 18) };
        root.Controls.Add(new ThemedLabel
        {
            Text = "Tastenkürzel für Meetings", Font = new Font("Segoe UI Semibold", 14f), AutoSize = true, Margin = new Padding(0, 0, 0, 6),
        });
        root.Controls.Add(new ThemedLabel
        {
            Text = "Startet ein Meeting und beendet es wieder. Ohne Kürzel geht das über das Symbol unten rechts → Meeting.",
            AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 14),
        });
        _box = new HotkeyBox(current, inDialog: true) { Width = 220, AccessibleName = "Tastenkürzel Meeting", PlaceholderText = "Tasten drücken …" };
        root.Controls.Add(new FieldFrame(_box) { Width = 220, Dock = DockStyle.None, Margin = new Padding(0, 0, 0, 6) });
        _error = new ThemedLabel { AutoSize = true, MaximumSize = new Size(420, 0), Tone = Tone.Bad, Margin = new Padding(0, 0, 0, 14), Text = "" };
        root.Controls.Add(_error);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
        var save = new FluentButton("Speichern", accent: true) { MinimumSize = new Size(112, 32), Margin = new Padding(0) };
        var remove = new FluentButton("Kein Kürzel") { MinimumSize = new Size(112, 32), Margin = new Padding(8, 0, 0, 0), Enabled = current.Length > 0 };
        var cancel = new FluentButton("Abbrechen") { MinimumSize = new Size(112, 32), Margin = new Padding(8, 0, 0, 0) };
        save.Click += (_, _) => Save();
        remove.Click += (_, _) => { _result = ""; Close(); };
        cancel.Click += (_, _) => Close();
        buttons.Controls.AddRange(new Control[] { save, remove, cancel });
        root.Controls.Add(buttons);

        Controls.Add(root);
        AcceptButton = save;
        CancelButton = cancel;
        ResumeLayout(true);

        Load += (_, _) => Theme.Apply(this);
        Shown += (_, _) => { Activate(); _box.Focus(); };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.TitleBar(this);
    }

    private void Save()
    {
        if (!Hotkey.TryParse(_box.Value, out var key))
        {
            _error.Text = "Bitte in das Feld klicken und die Tasten drücken, z. B. Strg+Umschalt+M.";
            return;
        }
        if (_taken.FirstOrDefault(t => Core.HotkeySlots.SameKey(t.Key, key.ToString())) is { Owner: { } owner })
        {
            _error.Text = $"{key.ToDisplayString()} ist schon für „{owner}“ vergeben. Bitte ein anderes Kürzel wählen.";
            return;
        }
        _result = key.ToString();
        Close();
    }
}
