namespace WhisperShortcut;

/// <summary>
/// Page „Vorlesen“ (Mac ReadAloudSettingsTab: voice model, voice, playback speed, smart rewriting, rewrite prompt, how to use) and the
/// Vorlesen shortcut row on Allgemein. Kept in its own file so the main settings file only gets the hook lines: the page
/// constant and nav entry, the shortcut row; the settings of the page are bound in SettingsForm.Bindings.cs.
/// </summary>
internal sealed partial class SettingsForm
{
    public const string ReadAloudPage = "Vorlesen";

    private HotkeyBox _readAloudKey = null!;
    private FluentCombo _readAloudModel = null!, _readAloudVoice = null!, _readAloudSpeed = null!;
    private ToggleSwitch _readAloudRewrite = null!;
    private PromptEditor _readAloudPrompt = null!;
    // Each provider keeps its own voice (Mac: stored per provider), also while the model is switched back and forth here.
    private string _readAloudVoiceGemini = "", _readAloudVoiceOpenAi = "", _readAloudVoiceSystem = "";
    // Installed Windows voices, listed once per window (SAPI lookup).
    private IReadOnlyList<Core.TtsVoice>? _windowsVoices;
    private Core.TtsProvider _readAloudVoiceProvider;

    private sealed record VoiceItem(Core.TtsVoice Voice)
    {
        public override string ToString() => Voice.DisplayName;
    }

    private sealed record SpeedItem(double Speed)
    {
        public override string ToString() => Core.ReadAloud.SpeedLabel(Speed) + (Speed == Core.ReadAloud.DefaultSpeed ? " (Empfohlen)" : "");
    }

    /// <summary>The „Vorlesen“ row of the shortcut list on Allgemein (Mac order: after Bildschirmfoto).</summary>
    private TableLayoutPanel ReadAloudKeyRow()
    {
        _readAloudKey = KeyBox(Core.HotkeyAction.ReadAloud);
        return KeyRow("Vorlesen", "Markierten Text vorlesen lassen. Ein zweiter Druck beendet es.", _readAloudKey);
    }

    /// <summary>
    /// Mac TTSModelSelectionView: the voice models as tiles like on Diktieren (Empfohlen · Offline, the rest behind
    /// „Weitere Modelle“). The stored state stays <see cref="_readAloudModel"/> (one binding); the provider and model combos
    /// the picker needs are hidden adapters kept in step with it both ways.
    /// </summary>
    private void AddReadAloudModelPicker(TableLayoutPanel page)
    {
        IReadOnlyList<Core.ModelInfo> Of(Core.TtsProvider provider) => Core.ReadAloud.Models.Where(m => m.Provider == provider)
            .Select(m => new Core.ModelInfo(m.Id, m.Name, m.Description)).ToList();
        var gemini = Of(Core.TtsProvider.Gemini);
        var openAi = Of(Core.TtsProvider.OpenAI);
        var stored = Core.ReadAloud.ModelById(SelectedModel(_readAloudModel));
        var engine = EngineChoice(EngineOf(stored.Provider), "Anbieter der Sprachausgabe", "Auf diesem PC");
        var geminiCombo = ModelChoice(gemini, stored.Id);
        // WHY the Gemini list as a stand-in: the catalogue has no OpenAI voice model today, and a combo needs an item.
        var openAiCombo = ModelChoice(openAi.Count > 0 ? openAi : gemini, stored.Id);
        var card = ModelPicker("Sprachmodell", engine, geminiCombo, openAiCombo, Core.ModelPickers.TextToSpeech,
            list => Core.ModelPickers.Recommended(list, Core.ReadAloud.DefaultModel, ""), () => true);
        var picker = _pickers[^1];
        bool syncing = false;
        void ToStored(object? sender, EventArgs e)
        {
            if (syncing) return;
            var shown = Current(picker, picker.Models());
            if (shown == null) return;
            syncing = true;
            var id = Core.ModelPickers.TextToSpeechId(shown);
            _readAloudModel.SelectedItem = _readAloudModel.Items.Cast<ModelItem>().FirstOrDefault(i => i.Model.Id == id) ?? _readAloudModel.SelectedItem;
            syncing = false;
        }
        engine.SelectedIndexChanged += ToStored;
        geminiCombo.SelectedIndexChanged += ToStored;
        openAiCombo.SelectedIndexChanged += ToStored;
        // A restored or reset value comes in through the stored combo: show it in the tiles.
        _readAloudModel.SelectedIndexChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            var model = Core.ReadAloud.ModelById(SelectedModel(_readAloudModel));
            engine.SelectedItem = engine.Items.Cast<ChoiceItem<Core.Engine>>().First(i => i.Value == EngineOf(model.Provider));
            var combo = model.Provider == Core.TtsProvider.OpenAI ? openAiCombo : geminiCombo;
            combo.SelectedItem = combo.Items.Cast<ModelItem>().FirstOrDefault(i => i.Model.Id == model.Id) ?? combo.SelectedItem;
            syncing = false;
            RefreshPicker(picker);
        };
        page.Controls.Add(card);
        page.Controls.Add(Hidden(_readAloudModel, engine, geminiCombo, openAiCombo));

        static Core.Engine EngineOf(Core.TtsProvider provider) => provider switch
        {
            Core.TtsProvider.Gemini => Core.Engine.Gemini,
            Core.TtsProvider.OpenAI => Core.Engine.OpenAI,
            _ => Core.Engine.Local,
        };
    }

    /// <summary>For the UI tests: the stored Vorlesen model, and a way to set it as a restore would.</summary>
    internal string ReadAloudModelForTests => SelectedModel(_readAloudModel);

    internal void SetReadAloudModelForTests(string id) =>
        _readAloudModel.SelectedItem = _readAloudModel.Items.Cast<ModelItem>().First(i => i.Model.Id == id);

    private void BuildReadAloudPage()
    {
        SectionIcons.TryAdd("Sprachmodell", "\uE7F3");
        SectionIcons.TryAdd("Stimme", "\uE720");
        SectionIcons.TryAdd("Wiedergabetempo", "\uEC4A");
        SectionIcons.TryAdd("Intelligentes Umschreiben", "\uE70F");
        SectionIcons.TryAdd("Umschreib-Prompt", "\uE8D2");
        SectionIcons.TryAdd("So geht's", "\uE897");
        var page = NewPage(ReadAloudPage, "Markierten Text in jeder App vorlesen lassen: markieren, Kürzel drücken, zuhören.");

        // --- voice model (Mac TTSModelSelectionView) ---
        page.Controls.Add(Section("Sprachmodell", first: true, subtitle: "Welcher Anbieter die Sprachausgabe erzeugt. Die Stimme wählst du unten."));
        _readAloudModel = ModelChoice(Core.ReadAloud.Models.Select(m => new Core.ModelInfo(m.Id, m.Name, m.Description)).ToList(),
            _settings.ReadAloudModel);
        AddReadAloudModelPicker(page);
        page.Controls.Add(Wrap("Gemini-Stimmen brauchen den Google-API-Schlüssel (Konten); der markierte Text geht dann an diesen "
            + "Anbieter. Die Windows-Stimmen laufen auf diesem PC und sind im Offline-Modus automatisch gewählt.", 0, small: true));

        // --- voice, per provider ---
        var voiceSection = Section("Stimme", subtitle: "");
        page.Controls.Add(voiceSection);
        _readAloudVoiceGemini = _settings.ReadAloudVoiceFor(Core.TtsProvider.Gemini);
        _readAloudVoiceOpenAi = _settings.ReadAloudVoiceFor(Core.TtsProvider.OpenAI);
        _readAloudVoiceSystem = _settings.ReadAloudVoiceFor(Core.TtsProvider.System);
        _readAloudVoice = new FluentCombo { Width = ComboWidth, AccessibleName = "Stimme" };
        _readAloudVoiceProvider = ReadAloudProvider;
        FillReadAloudVoices();
        _readAloudVoice.SelectedIndexChanged += (_, _) =>
        {
            if (_readAloudVoice.SelectedItem is not VoiceItem v) return;
            switch (_readAloudVoiceProvider)
            {
                case Core.TtsProvider.Gemini: _readAloudVoiceGemini = v.Voice.Id; break;
                case Core.TtsProvider.OpenAI: _readAloudVoiceOpenAi = v.Voice.Id; break;
                default: _readAloudVoiceSystem = v.Voice.Id; break;
            }
        };
        // Mac: „The specific voice %@ uses. Each provider has its own set.“
        void DescribeVoice() => SetSectionSubtitle(voiceSection, $"Die Stimme, die {ProviderLabel(_readAloudVoiceProvider)} nutzt. "
            + "Jeder Anbieter hat eigene Stimmen.");
        DescribeVoice();
        _readAloudModel.SelectedIndexChanged += (_, _) =>
        {
            if (ReadAloudProvider == _readAloudVoiceProvider) return;
            _readAloudVoiceProvider = ReadAloudProvider;
            FillReadAloudVoices();
            DescribeVoice();
        };
        var voiceCard = new Card();
        voiceCard.AddRow(SettingRow("Stimme", null, _readAloudVoice, ComboWidth, out _));
        page.Controls.Add(voiceCard);

        // --- playback speed ---
        page.Controls.Add(Section("Wiedergabetempo", subtitle: "Wie schnell vorgelesen wird. Die Tonhöhe bleibt gleich."));
        _readAloudSpeed = new FluentCombo { Width = ComboWidth, AccessibleName = "Wiedergabetempo" };
        foreach (var speed in Core.ReadAloud.Speeds) _readAloudSpeed.Items.Add(new SpeedItem(speed));
        SelectReadAloudSpeed(_settings.ReadAloudSpeed);
        var speedCard = new Card();
        speedCard.AddRow(SettingRow("Tempo", "Lässt sich beim Vorlesen auch in der Leiste unten umschalten.", _readAloudSpeed, ComboWidth, out _));
        page.Controls.Add(speedCard);

        // --- smart rewriting ---
        page.Controls.Add(Section("Intelligentes Umschreiben", subtitle: "Lass dein Chat-Modell (Einstellungen → Chat) Code, Logs, "
            + "Markdown oder unordentliche Notizen fürs Vorlesen umschreiben. Normaler Fließtext wird direkt vorgelesen, ohne den zusätzlichen Umweg."));
        _readAloudRewrite = new ToggleSwitch { Checked = _settings.ReadAloudSmartRewrite, AccessibleName = "Text vor dem Vorlesen sprechgerecht umschreiben" };
        var rewriteCard = new Card();
        rewriteCard.AddRow(SettingRow("Text vor dem Vorlesen sprechgerecht umschreiben", "Kostet vor dem Vorlesen einen kurzen Modellaufruf.",
            _readAloudRewrite, ToggleWidth, out _));
        page.Controls.Add(rewriteCard);

        // --- rewrite prompt (Mac SystemPromptSectionEditor „Rewrite Prompt“) ---
        page.Controls.Add(Section("Umschreib-Prompt", subtitle: "Anweisungen an dein Chat-Modell, wenn intelligentes Umschreiben eingeschaltet "
            + "ist. Es bekommt den markierten Text und gibt eine gut vorlesbare Fassung zurück."));
        _readAloudPrompt = new PromptEditor(Core.ReadAloud.DefaultRewritePrompt, _settings.ReadAloudRewritePrompt, "Umschreib-Prompt");
        page.Controls.Add(PlainPromptCard(_readAloudPrompt));

        // --- how to use ---
        page.Controls.Add(Section("So geht's"));
        var keyShown = new ThemedLabel { AutoSize = true, Font = Theme.Strong, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 12, 0) };
        void ShowKey() => keyShown.Text = Hotkey.TryParse(_readAloudKey.Value, out var k) ? k.ToDisplayString() : "Nicht festgelegt";
        _readAloudKey.ValueChanged += ShowKey;
        ShowKey();
        var changeKey = new LinkLabel { Text = "Ändern …", AutoSize = true, Anchor = AnchorStyles.Left, AccessibleName = "Kürzel für Vorlesen ändern" };
        changeKey.LinkClicked += (_, _) => { ShowPage(General); _readAloudKey.Focus(); };
        var keyLine = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        keyLine.Controls.Add(keyShown);
        keyLine.Controls.Add(changeKey);
        var howCard = new Card();
        howCard.AddRow(SettingRow("Tastenkürzel", null, keyLine, ComboWidth, out _));
        var how = Block();
        how.Controls.Add(Wrap("Markiere einen beliebigen Text mit Maus oder Tastatur und drück dann das Tastenkürzel für Vorlesen.", 2 * RowPadding));
        how.Controls.Add(Wrap("Drück das Tastenkürzel noch einmal, um die Wiedergabe zu beenden. Unten in der Leiste kannst du anhalten, "
            + "10 Sekunden springen und das Tempo ändern.", 2 * RowPadding));
        how.Controls.Add(Wrap("Cloud-Stimmen brauchen einen API-Schlüssel (Einstellungen → Konten). Die Windows-Stimmen auf diesem PC brauchen "
            + "keinen und werden im Offline-Modus automatisch gewählt.", 2 * RowPadding, small: true));
        howCard.AddRow(how);
        page.Controls.Add(howCard);
    }

    private Core.TtsProvider ReadAloudProvider => Core.ReadAloud.ModelById(SelectedModel(_readAloudModel)).Provider;

    private static string ProviderLabel(Core.TtsProvider provider) => provider switch
    {
        Core.TtsProvider.Gemini => "Gemini",
        Core.TtsProvider.OpenAI => "OpenAI",
        _ => "Windows",
    };

    private void FillReadAloudVoices()
    {
        var provider = _readAloudVoiceProvider;
        var stored = provider switch
        {
            Core.TtsProvider.Gemini => _readAloudVoiceGemini,
            Core.TtsProvider.OpenAI => _readAloudVoiceOpenAi,
            _ => _readAloudVoiceSystem,
        };
        var voices = provider == Core.TtsProvider.System ? _windowsVoices ??= WindowsVoice.Voices() : Core.ReadAloud.Voices(provider);
        _readAloudVoice.BeginUpdate();
        _readAloudVoice.Items.Clear();
        foreach (var v in voices) _readAloudVoice.Items.Add(new VoiceItem(v));
        _readAloudVoice.EndUpdate();
        _readAloudVoice.Enabled = voices.Count > 0;
        if (voices.Count == 0) return; // no Windows voice installed: speaking says so
        var id = provider == Core.TtsProvider.System
            ? Core.ReadAloud.PickSystemVoice(stored, voices.Select(v => (v.Id, v.Descriptor)).ToList(), System.Globalization.CultureInfo.CurrentUICulture.Name)
            : Core.ReadAloud.NormalizeVoice(provider, stored);
        _readAloudVoice.SelectedItem = _readAloudVoice.Items.Cast<VoiceItem>().FirstOrDefault(i => i.Voice.Id == id) ?? _readAloudVoice.Items[0];
    }

    /// <summary>Replaces the subtitle of a <see cref="Section"/> built with one.</summary>
    private static void SetSectionSubtitle(Control section, string text)
    {
        if (section.Controls.Count > 1 && section.Controls[1] is Label label) label.Text = text;
    }

    /// <summary>A prompt editor card without the history link (the history covers the Diktieren and Dictate Prompt fields only).</summary>
    private static Card PlainPromptCard(PromptEditor editor)
    {
        var block = Block();
        block.Controls.Add(new FieldFrame(editor.Box, multiline: true) { Height = 240 });
        var footer = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editor.State.Anchor = AnchorStyles.Left;
        editor.Reset.Anchor = AnchorStyles.Right;
        footer.Controls.Add(editor.State, 0, 0);
        footer.Controls.Add(editor.Reset, 1, 0);
        block.Controls.Add(footer);
        var card = new Card();
        card.AddRow(block);
        return card;
    }

    private void SelectReadAloudSpeed(double speed) =>
        _readAloudSpeed.SelectedItem = _readAloudSpeed.Items.Cast<SpeedItem>().FirstOrDefault(i => i.Speed == Core.ReadAloud.NormalizeSpeed(speed))
            ?? _readAloudSpeed.Items[1];

    private double SelectedReadAloudSpeed => ((SpeedItem)_readAloudSpeed.SelectedItem!).Speed;
}
