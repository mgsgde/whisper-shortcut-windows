namespace WhisperShortcut;

/// <summary>
/// The chat's tools (Mac ChatToolStepsView): the model may read and change the app's settings and instructions. Every change
/// waits for the user on an approval card directly above the input: „Erlauben“ applies it, „Ablehnen“ (or Esc) refuses it.
/// The tool code itself lives in Core (<see cref="Core.ChatToolbox"/>); this file is the window side: running it on the UI thread
/// and drawing the card.
/// </summary>
internal sealed partial class ChatWindow
{
    private readonly Core.IChatToolbox _tools;

    // The card; hidden while idle. One at a time: the tool calls of a round run one after another.
    private readonly Panel _card = new()
    {
        Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false,
        Padding = new Padding(12), Margin = new Padding(0, 8, 0, 0), AccessibleName = "Erlaubnis für eine Änderung",
    };
    private readonly ThemedLabel _cardHeadline = new() { AutoSize = true, Font = Theme.Strong, Margin = new Padding(0, 0, 0, 6) };
    private readonly ThemedLabel _cardSummary = new() { AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
    private readonly ThemedLabel _cardPreviewTitle = new() { AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(0, 4, 0, 4) };
    private readonly TableLayoutPanel _cardPreview = new()
    {
        ColumnCount = 2, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 6),
    };
    private readonly TextBox _cardBefore = CardBox("Bisheriger Text");
    private readonly TextBox _cardAfter = CardBox("Neuer Text");
    private readonly FluentButton _cardDeny = new("Ablehnen") { AccessibleName = "Ablehnen" };
    private readonly FluentButton _cardAllow = new("Erlauben", accent: true) { AccessibleName = "Erlauben" };
    // Completed by the card's buttons; null while no card is shown.
    private TaskCompletionSource<bool>? _approval;

    // Lines of the summary the card shows before it cuts with „…“ (Mac: lineLimit 8).
    private const int CardSummaryLines = 8;
    private const int CardPreviewHeight = 130;

    /// <summary>A read-only, wrapping, monospaced box for one side of the before/after preview.</summary>
    private static TextBox CardBox(string name) => new()
    {
        Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, Font = Mono, AccessibleName = name,
        Dock = DockStyle.Fill, Height = CardPreviewHeight, Margin = new Padding(0, 0, 4, 0), BorderStyle = BorderStyle.FixedSingle,
    };

    /// <summary>Builds the card; the caller puts it into the main column above the input.</summary>
    private Control BuildApprovalCard()
    {
        var column = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _cardPreview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _cardPreview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _cardPreview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _cardPreview.RowStyles.Add(new RowStyle(SizeType.Absolute, CardPreviewHeight));
        _cardPreview.Controls.Add(new ThemedLabel { Text = "Bisher", Font = Theme.Strong, AutoSize = true, Margin = new Padding(0, 0, 0, 2) }, 0, 0);
        _cardPreview.Controls.Add(new ThemedLabel { Text = "Neu", Font = Theme.Strong, AutoSize = true, Margin = new Padding(4, 0, 0, 2) }, 1, 0);
        _cardAfter.Margin = new Padding(4, 0, 0, 0);
        _cardPreview.Controls.Add(_cardBefore, 0, 1);
        _cardPreview.Controls.Add(_cardAfter, 1, 1);
        _cardPreview.Visible = false;
        _cardPreviewTitle.Visible = false;

        // Right-to-left: the first control added ends up rightmost, so „Erlauben“ sits at the right edge.
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Margin = new Padding(0),
        };
        _cardAllow.TabIndex = 0;
        _cardDeny.TabIndex = 1;
        buttons.Controls.Add(_cardAllow);
        buttons.Controls.Add(_cardDeny);
        _cardAllow.Click += (_, _) => _approval?.TrySetResult(true);
        _cardDeny.Click += (_, _) => _approval?.TrySetResult(false);

        column.Controls.Add(_cardHeadline);
        column.Controls.Add(_cardSummary);
        column.Controls.Add(_cardPreviewTitle);
        column.Controls.Add(_cardPreview);
        column.Controls.Add(buttons);
        _card.Controls.Add(column);
        // Labels wrap at the card's width, and the summary is cut after its 8th line.
        _card.SizeChanged += (_, _) =>
        {
            int width = Math.Max(200, _card.ClientSize.Width - _card.Padding.Horizontal);
            _cardHeadline.MaximumSize = new Size(width, 0);
            _cardSummary.MaximumSize = new Size(width, CardSummaryLines * _cardSummary.Font.Height + 2);
            _cardPreviewTitle.MaximumSize = new Size(width, 0);
        };
        return _card;
    }

    /// <summary>Card colours after Theme.Apply: the card stands out from the window, its text boxes from the card.</summary>
    private void ColorApprovalCard()
    {
        _card.BackColor = Theme.Card;
        _cardBefore.BackColor = _cardAfter.BackColor = Theme.Field;
    }

    /// <summary>The summary cut after <see cref="CardSummaryLines"/> lines.</summary>
    private static string CutSummary(string summary)
    {
        var lines = summary.ReplaceLineEndings("\n").Split('\n');
        return lines.Length <= CardSummaryLines ? summary : string.Join("\n", lines.Take(CardSummaryLines)) + "…";
    }

    /// <summary>
    /// Shows the card and waits for the user: true = „Erlauben“, false = „Ablehnen“ or Esc. A cancelled <paramref name="ct"/>
    /// (Esc on the turn, new chat, quit) cancels the task. UI thread only.
    /// </summary>
    private async Task<bool> ShowApprovalAsync(Core.ChatApprovalRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // A card nobody can see would block the turn for ever (the window can be hidden by Esc or by the tray row).
        bool surfaced = !Visible || WindowState == FormWindowState.Minimized;
        if (surfaced) ShowInFront();

        _approval?.TrySetResult(false); // defensive: calls run one after another, so this is never expected
        var done = _approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _cardHeadline.Text = "✋  " + request.Headline;
        _cardSummary.Text = CutSummary(request.Summary);
        if (request.Preview is { } preview)
        {
            _cardPreviewTitle.Text = preview.Title;
            _cardBefore.Text = preview.Before.ReplaceLineEndings("\r\n");
            _cardAfter.Text = preview.After.ReplaceLineEndings("\r\n");
        }
        _cardPreviewTitle.Visible = _cardPreview.Visible = request.Preview != null;
        _card.Visible = true;
        SetStatus("Wartet auf deine Erlaubnis …", Tone.Caution);
        // Enter = Erlauben (Mac default button), but only for someone who is looking at the chat and not typing: a focused button
        // also takes the space bar, so the next word of a message, or of the app the window just came in front of, would approve.
        if (!surfaced && _input.TextLength == 0) _cardAllow.Focus();

        using var registration = ct.Register(() => PostToUi(() => done.TrySetCanceled(ct)));
        try
        {
            return await done.Task;
        }
        finally
        {
            if (_approval == done) _approval = null;
            _card.Visible = false;
            _cardHeadline.Text = _cardSummary.Text = _cardPreviewTitle.Text = _cardBefore.Text = _cardAfter.Text = "";
            if (!IsDisposed)
            {
                _input.Focus();
                SetStatus("Denkt nach … (Esc bricht ab)", Tone.Secondary);
            }
        }
    }

    /// <summary>
    /// The window's toolbox: runs every call on the UI thread (the card and the settings objects live there) while the chat loop
    /// itself runs on the HTTP thread. BeginInvoke and not Control.InvokeAsync, which is still experimental.
    /// </summary>
    private sealed class UiToolbox : Core.IChatToolbox
    {
        private readonly Control _ui;
        private readonly Core.IChatToolbox _inner;

        public UiToolbox(Control ui, Core.IChatToolbox inner)
        {
            _ui = ui;
            _inner = inner;
        }

        public IReadOnlyList<Core.ChatToolDeclaration> Declarations => _inner.Declarations;

        public Task<Core.ChatToolResult> RunAsync(Core.ChatToolCall call, CancellationToken ct)
        {
            var done = new TaskCompletionSource<Core.ChatToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                _ui.BeginInvoke(async () =>
                {
                    try { done.TrySetResult(await _inner.RunAsync(call, ct)); }
                    catch (OperationCanceledException) { done.TrySetCanceled(ct); }
                    catch (Exception e) { done.TrySetException(e); }
                });
            }
            catch (InvalidOperationException)
            {
                done.TrySetCanceled(ct); // the window is gone (app quit)
            }
            return done.Task;
        }
    }
}
