namespace WhisperShortcut;

/// <summary>
/// /improve in the chat (Mac handleImproveCommand, ChatView review chip and starter chips): the command switches the chat to a
/// strong review model and sends the review request; a chip in the header shows that model and changes or ends it; an empty
/// chat offers the common commands as buttons.
/// </summary>
internal sealed partial class ChatWindow
{
    private const string ImproveLabel = "Verbessern";

    private readonly Core.ImproveState _improve = Core.ImproveState.Shared;
    private readonly LinkLabel _reviewChip = new()
    {
        AutoSize = true, AccessibleName = "Modell für Verbessern", Margin = new Padding(0, 4, 4, 4), Visible = false,
    };
    private readonly LinkLabel _reviewEnd = new()
    {
        AutoSize = true, AccessibleName = "Prüfung beenden", Text = "✕", Margin = new Padding(0, 4, 12, 4), Visible = false,
    };
    private readonly ToolTip _reviewTips = new();
    private readonly ContextMenuStrip _reviewMenu = new();
    private readonly FlowLayoutPanel _starters = new()
    {
        AutoSize = true, WrapContents = true, Dock = DockStyle.Top, Margin = new Padding(0, 6, 0, 0), Visible = false,
        AccessibleName = "Befehle für einen neuen Chat",
    };
    // The request the last /improve sent; a switched review model asks it again while it is still the newest message.
    private string? _lastImproveRequest;
    // The review model was switched while an answer ran: SendAsync's finally asks again once that answer is cancelled.
    private bool _rerunImprove;

    private void AddReviewChip(FlowLayoutPanel header)
    {
        header.Controls.Add(_reviewChip);
        header.Controls.Add(_reviewEnd);
        _reviewChip.LinkClicked += (_, _) => ShowReviewMenu();
        _reviewEnd.LinkClicked += (_, _) => EndImproveReview();
        Disposed += (_, _) => _reviewTips.Dispose();
    }

    /// <summary>The row of command chips of an empty chat (Mac: Bildschirmfoto, Meeting starten, Verbessern, Einstellungen).</summary>
    private Control BuildStarters()
    {
        foreach (var (label, command) in new[]
        {
            ("Bildschirmfoto", "/screenshot"), ("Meeting starten", "/meeting"), (ImproveLabel, "/improve"), ("Einstellungen", "/settings"),
        })
        {
            var chip = new FluentButton(label) { AutoSize = true, Height = 30, Margin = new Padding(0, 0, 6, 4), AccessibleName = label };
            var cmd = command;
            chip.Click += (_, _) =>
            {
                if (Core.ChatCommands.TryParse(cmd, out var kind, out var argument)) Run(kind, argument);
                _input.Focus();
            };
            _starters.Controls.Add(chip);
        }
        return _starters;
    }

    /// <summary>The chips only help in an empty chat while nothing runs.</summary>
    private void UpdateStarters() => _starters.Visible = _session.Messages.Count == 0 && _cts == null;

    private void UpdateImproveUi()
    {
        var global = _settings.EffectiveChat;
        var effective = Effective;
        bool show = _session.ModelOverride != null && (effective.Engine != global.Engine || effective.Model != global.Model);
        _reviewChip.Visible = _reviewEnd.Visible = show;
        if (!show) return;
        _reviewChip.Text = $"Verbessern: {ModelNameOf(effective)} ▾";
        _reviewTips.SetToolTip(_reviewChip, "Die Prüfung läuft mit diesem Modell. Klicken zum Wechseln.");
        _reviewTips.SetToolTip(_reviewEnd, $"Prüfung beenden und mit {GlobalModelName()} weitermachen");
    }

    private string ModelNameOf(Core.ChatModelRef m) => Core.ImproveModels.Name(m, _offline.SelectedLlm.DisplayName);

    private string GlobalModelName() => ModelNameOf(new Core.ChatModelRef(_settings.EffectiveChat.Engine, _settings.EffectiveChat.Model));

    /// <summary>A note from /improve in the chat, shown like an answer under the name „Verbessern“.</summary>
    private void AddImproveNote(string text)
    {
        _session.Add(new Core.ChatMessage(Core.ChatRole.Model, text, DateTimeOffset.Now, Model: ImproveLabel));
        Persist(_session);
        Render();
    }

    // ---------------- /improve ----------------

    /// <summary>Mac handleImproveCommand.</summary>
    private void HandleImprove()
    {
        if (Core.DictationOnly.Blocks(_settings, "Improve")) return; // Mac DictationOnlyMode.blocks("Improve"); the chat itself is blocked too
        if (_cts != null)
        {
            SetStatus("Warte, bis die Antwort fertig ist.", Tone.Secondary);
            return;
        }
        var effective = Effective;
        var action = Core.ImproveModels.ActionFor(_settings.OfflineMode, effective.Engine);
        if (action != Core.ImproveModels.Action.Ask)
        {
            // No model call: the review of the settings alone (it records nag-once findings like the model's review).
            var findings = Core.SettingsAdvisor.Review(_catalog(), _settings, _improve).Findings;
            Core.Log.Info("Chat: /improve answered offline");
            AddImproveNote(Core.SettingsAdvisor.OfflineMessage(findings, action));
            UpdateHeader();
            return;
        }
        var choice = Core.ImproveModels.Decide(effective, _improve.ReviewModel, e => Core.ImproveModels.HasCredential(_settings, e));
        switch (choice.Kind)
        {
            case Core.ImproveModels.ChoiceKind.Use when choice.Model is { } use:
                bool first = _improve.ReviewModel == null; // remembered only when the user picks one in the chip, like the Mac
                _session.ModelOverride = use;
                AddImproveNote(first ? Core.ImproveModels.RunningFirstTime(ModelNameOf(use), GlobalModelName()) : Core.ImproveModels.Running(ModelNameOf(use)));
                break;
            case Core.ImproveModels.ChoiceKind.NoneAvailable:
                AddImproveNote(Core.ImproveModels.NoneAvailable());
                break;
        }
        Core.Log.Info("Chat: /improve ran");
        _lastImproveRequest = Core.ImproveModels.Request;
        UpdateHeader();
        _ = SendAsync(Core.ImproveModels.Request);
    }

    // ---------------- review chip ----------------

    private void ShowReviewMenu()
    {
        _reviewMenu.Items.Clear();
        _reviewMenu.Items.Add(new ToolStripMenuItem("Modell für Verbessern") { Enabled = false });
        var known = ChatModels();
        var options = Core.ImproveModels.Preferred.Concat(Core.ImproveModels.Capable).Distinct()
            .Where(m => Core.ImproveModels.HasCredential(_settings, m.Engine) && Core.ModelPickers.Find(known, m.Engine, m.Model) != null)
            .ToList();
        var effective = Effective;
        for (int i = 0; i < options.Count; i++)
        {
            var m = options[i];
            var item = new ToolStripMenuItem(i == 0 ? $"{ModelNameOf(m)} (empfohlen)" : ModelNameOf(m)) { Checked = m == effective };
            item.Click += (_, _) => SwitchImproveModel(m);
            _reviewMenu.Items.Add(item);
        }
        var keep = new ToolStripMenuItem($"Mit {GlobalModelName()} fortfahren (ungenauer)");
        keep.Click += (_, _) => SwitchImproveModel(null);
        _reviewMenu.Items.Add(keep);
        _reviewMenu.Items.Add(new ToolStripSeparator());
        _reviewMenu.Items.Add("Prüfung beenden", null, (_, _) => EndImproveReview());
        Theme.Menu(_reviewMenu);
        _reviewMenu.Show(_reviewChip, new Point(0, _reviewChip.Height));
    }

    /// <summary>Mac switchImproveModel: remembers the choice and, while the review request is the newest message, asks it again.</summary>
    private void SwitchImproveModel(Core.ChatModelRef? m)
    {
        _improve.ReviewModel = m ?? new Core.ChatModelRef(_settings.EffectiveChat.Engine, _settings.EffectiveChat.Model);
        _session.ModelOverride = m;
        if (_session.Messages.Count > 0) Persist(_session);
        UpdateHeader();
        Core.Log.Info($"Chat: /improve switch review model to {_improve.ReviewModel.Engine} {_improve.ReviewModel.Model}");
        if (!NewestIsImproveRequest()) return;
        if (_cts != null)
        {
            _rerunImprove = true;
            _cts.Cancel();
        }
        else RerunImprove();
    }

    private bool NewestIsImproveRequest() =>
        _lastImproveRequest != null && _session.Messages.LastOrDefault(x => x.Role == Core.ChatRole.User)?.Text == _lastImproveRequest;

    /// <summary>Mac retryMessage: drops the request and everything after it, then sends it again.</summary>
    private void RerunImprove()
    {
        if (_cts != null || !NewestIsImproveRequest()) return;
        int index = _session.Messages.FindLastIndex(x => x.Role == Core.ChatRole.User);
        var text = _session.Messages[index].Text;
        _session.Messages.RemoveRange(index, _session.Messages.Count - index);
        _ = SendAsync(text);
    }

    private void EndImproveReview()
    {
        _session.ModelOverride = null;
        _lastImproveRequest = null;
        AddImproveNote(Core.ImproveModels.Finished(GlobalModelName()));
        UpdateHeader();
    }
}
