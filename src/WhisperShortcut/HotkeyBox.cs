namespace WhisperShortcut;

/// <summary>A window with hotkey fields (settings, welcome tour): while one has the focus the global hotkeys are off.</summary>
internal interface IHotkeyRecordingHost
{
    /// <summary>A hotkey field has the focus.</summary>
    bool RecordingHotkey { get; }

    /// <summary>A hotkey field got or lost the focus.</summary>
    void HotkeyFieldFocusChanged();
}

/// <summary>Text box that records a key combination instead of text.</summary>
internal sealed class HotkeyBox : TextBox
{
    private readonly bool _allowEmpty;
    private readonly bool _inDialog;

    public string Value { get; private set; }

    /// <summary>The user recorded or removed a combination (not raised by <see cref="SetValue"/>).</summary>
    public event Action? ValueChanged;

    /// <param name="allowEmpty">Optional key (Vorlagen): Entf or Backspace removes it, the field then reads „Kein Kürzel“.</param>
    /// <param name="inDialog">Bare Enter and Escape are not recorded: they go to the dialog's AcceptButton and CancelButton.</param>
    public HotkeyBox(string stored, bool allowEmpty = false, bool inDialog = false)
    {
        _allowEmpty = allowEmpty;
        _inDialog = inDialog;
        Value = stored;
        Text = Hotkey.Display(stored);
        ReadOnly = true;
        ShortcutsEnabled = false;
        TextAlign = HorizontalAlignment.Center;
        if (allowEmpty) PlaceholderText = "Kein Kürzel";
    }

    /// <summary>
    /// Shows another stored combination ("" = none), e.g. when a different template is selected.
    /// <paramref name="notify"/>: also raise <see cref="ValueChanged"/> (a value taken over from the settings, not a template switch).
    /// </summary>
    public void SetValue(string stored, bool notify = false)
    {
        Value = stored;
        Text = Hotkey.Display(stored);
        if (notify) ValueChanged?.Invoke();
    }

    protected override bool IsInputKey(Keys keyData) => !(_inDialog && keyData is Keys.Enter or Keys.Escape);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Alt combinations arrive here, not in OnKeyDown.
        if (Focused && (keyData & Keys.Alt) != 0)
        {
            Apply(keyData & Keys.KeyCode, keyData & Keys.Modifiers);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;
        if (e.KeyCode == Keys.Tab && e.Modifiers is Keys.None or Keys.Shift)
        {
            // Form-wide: the parent is the small field frame, where Tab would go nowhere.
            FindForm()?.SelectNextControl(this, e.Modifiers == Keys.None, true, true, true);
            return;
        }
        // Ctrl+Tab / Ctrl+PageDown belong to the settings pages, not to a new hotkey.
        if (e.Modifiers.HasFlag(Keys.Control) && e.KeyCode is Keys.Tab or Keys.Next or Keys.PageUp)
        {
            e.SuppressKeyPress = false;
            e.Handled = false;
            return;
        }
        if (_allowEmpty && e.KeyCode is Keys.Delete or Keys.Back && e.Modifiers == Keys.None)
        {
            Value = "";
            Text = "";
            ValueChanged?.Invoke();
            return;
        }
        Apply(e.KeyCode, e.Modifiers);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        // Released without a main key: show the stored combination again.
        if (Text.EndsWith('+')) Text = Hotkey.Display(Value);
    }

    protected override void OnLeave(EventArgs e)
    {
        Text = Hotkey.Display(Value);
        base.OnLeave(e);
    }

    // One place for all hotkey fields: the window tells the tray, which re-evaluates the global hotkeys.
    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        (FindForm() as IHotkeyRecordingHost)?.HotkeyFieldFocusChanged();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        (FindForm() as IHotkeyRecordingHost)?.HotkeyFieldFocusChanged();
    }

    private void Apply(Keys key, Keys modifiers)
    {
        var prefix = (modifiers.HasFlag(Keys.Control) ? "Strg+" : "") + (modifiers.HasFlag(Keys.Alt) ? "Alt+" : "")
            + (modifiers.HasFlag(Keys.Shift) ? "Umschalt+" : "");
        if (key is Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.LWin or Keys.RWin or Keys.None)
        {
            Text = prefix;
            return;
        }
        var stored = (modifiers.HasFlag(Keys.Control) ? "Ctrl+" : "") + (modifiers.HasFlag(Keys.Alt) ? "Alt+" : "")
            + (modifiers.HasFlag(Keys.Shift) ? "Shift+" : "") + key;
        // Two of Ctrl/Alt/Shift, one of them Ctrl or Alt, or Alt+digit (Mac digits). Ctrl+V or Alt+F as a global hotkey
        // would take that key away from every program; Ctrl+Alt without Shift is AltGr on German keyboards
        // (Ctrl+Alt+Q would swallow every @). Rule: Core.HotkeyText.IsSafe.
        if (!Hotkey.TryParse(stored, out var parsed) || !parsed.IsSafe)
        {
            Text = "Bitte Strg+Umschalt+… verwenden";
            return;
        }
        Value = parsed.ToString();
        Text = parsed.ToDisplayString();
        ValueChanged?.Invoke();
    }
}
