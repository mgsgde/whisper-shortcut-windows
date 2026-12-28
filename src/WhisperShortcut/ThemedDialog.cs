namespace WhisperShortcut;

/// <summary>
/// The shared frame of the small dialogs: theme colors (also after a light/dark switch), dark title bar, font, DPI
/// scaling, no minimize or maximize button.
/// </summary>
/// <remarks>
/// The layout starts suspended so that all controls are scaled together: a dialog's constructor adds them and ends
/// with <c>ResumeLayout(true)</c>.
/// </remarks>
internal abstract class ThemedDialog : Form
{
    protected ThemedDialog()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = Theme.Body;
        MaximizeBox = false;
        MinimizeBox = false;
        Theme.Follow(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Theme.Apply(this);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.TitleBar(this);
    }
}
