using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace WhisperShortcut;

/// <summary>
/// The welcome tour, like the Mac's (Onboarding/WelcomeView.swift, WelcomeSteps.swift): Intro, Einrichtung
/// (Offline or Cloud), Mikrofon, Ausprobieren, Fertig, with Back/Next and step dots in the footer. It uses the
/// settings window's look (SettingsUi: cards, buttons, theme). Closing the window is not finishing: the step is stored
/// and the next start resumes there. „Fertig“ marks the tour completed and raises <see cref="Completed"/>.
/// </summary>
internal sealed class WelcomeForm : FastShowForm, IHotkeyRecordingHost
{
    private const int ContentWidth = 680, PagePadX = 40;
    // Shared by all tour windows: a font made per window was never disposed.
    private static readonly Font HeaderIconFont = new(Theme.Icons.FontFamily, 24f);
    private static readonly Font DoneIconFont = new(Theme.Icons.FontFamily, 32f);

    private readonly Core.Settings _settings;
    private readonly OfflineEngine _offline;
    private readonly Func<bool> _busy;
    private readonly Panel _host;
    private readonly TableLayoutPanel[] _pages;
    private readonly FluentButton _back, _next;
    private readonly StepDots _dots;
    private readonly ThemedLabel _index;
    private readonly List<(Label Label, int Inset)> _wraps = new();
    private Core.WelcomeStep _step;
    private readonly ToolTip _nextTip = new();
    private bool _nextTipShown;

    /// <summary>Mac footer help on a disabled Continue.</summary>
    internal const string NextBlockedTip = "Schließ zuerst diesen Schritt ab – der orange Hinweis darüber sagt, was noch fehlt.";

    private IReadOnlyList<Core.WelcomeStep> _path;

    // Intro: "Nur Diktat" or "Alle Funktionen" (Mac WelcomeModeChoiceStep)
    private const string ModeNoteDefault = "Du kannst das später unter Einstellungen → Allgemein ändern.";
    private readonly ChoiceCard _dictationOnlyCard, _allFeaturesCard;
    private readonly ThemedLabel _modeNote;
    private Core.OnboardingModeChoice? _modeChoice;

    // Einrichtung
    private readonly ChoiceCard _offlineCard, _cloudCard;
    private readonly Control _offlineDetails, _cloudDetails;
    // The speech-model row of Einrichtung and of the Nur-Diktat download page.
    private sealed record SpeechRow(TableLayoutPanel Block, FluentButton Load, ThemedLabel Status, Bar Progress);
    private readonly List<SpeechRow> _speechRows = new();
    private bool _speechWasInstalled;
    private readonly ThemedLabel _downloadContinueNote;
    private readonly ToggleSwitch _offlineMode;
    private readonly SettingsForm.KeyField _googleKey, _openAiKey;
    private readonly Control _openAiBlock;
    private readonly LinkLabel _otherProviders;
    private readonly ThemedLabel _setupStatus;
    private Core.DictationChoice? _choice;

    // Mikrofon
    private readonly Bar _micMeter;
    private readonly ThemedLabel _micStatus;
    private readonly FluentButton _micTest;
    private readonly FluentCombo _micChoice;
    private bool _refillingMics;
    private readonly System.Windows.Forms.Timer _micTimer = new() { Interval = 50 };
    private LevelProbe? _probe;
    private long _probeStarted;
    private float _probePeak;

    // Ausprobieren
    private readonly ThemedLabel _tryStatus;
    private readonly TextBox _tryText;
    private readonly ThemedLabel _trySubtitle;
    private readonly LinkLabel _tryByClick;
    private bool _tryListening;

    /// <summary>„Lieber per Klick testen“ was clicked: start or stop a dictation as the tray's „Diktieren“ does.</summary>
    public event Action? TryDictateRequested;
    private readonly Card _trySentenceCard;
    private readonly ThemedLabel _trySentence, _trySpokenHint;

    // Fertig
    private readonly ThemedLabel _doneIcon, _doneTitle, _doneHint;
    private readonly TableLayoutPanel _shortcutList;
    private readonly Card _shortcutCard;
    private readonly ThemedLabel _doneGlossary;
    private readonly Card _usageCard;
    private readonly ToggleSwitch _usageToggle;
    private readonly ThemedLabel _usageText, _usageHint;
    private bool _syncingUsage;

    /// <summary>A hotkey field on „Fertig“ got or lost the focus (the tray turns the global hotkeys off while one records).</summary>
    public event Action? HotkeyFieldFocusChanged;

    public bool RecordingHotkey => ActiveControl is HotkeyBox;

    void IHotkeyRecordingHost.HotkeyFieldFocusChanged() => HotkeyFieldFocusChanged?.Invoke();

    /// <summary>The user pressed „Fertig“; the settings are already saved with the tour completed.</summary>
    public event Action? Completed;

    /// <summary>A setting changed in the tour (key, offline model choice, offline mode) and was saved.</summary>
    public event Action? Saved;

    /// <param name="busy">A recording or a meeting runs: "Nur Diktat" cannot be switched then (Mac Activity).</param>
    public WelcomeForm(Core.Settings settings, OfflineEngine offline, Core.GeminiClient gemini, Core.OpenAiClient openAi, Func<bool>? busy = null)
    {
        _settings = settings;
        _offline = offline;
        _busy = busy ?? (() => false);
        _speechWasInstalled = OfflineEngine.SpeechInstalled;
        _path = Core.WelcomeTour.Path(settings.DictationOnlyMode, OfflineEngine.SpeechInstalled);
        _step = Core.WelcomeTour.Resume(settings.WelcomeStep, settings.DictationOnlyMode, _path);
        _modeChoice = Core.OnboardingMode.Prefilled(settings.DictationOnlyMode, settings.WelcomeCompleted);
        _choice = Core.WelcomeTour.Inferred(settings, OfflineEngine.SpeechInstalled);

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = $"Willkommen bei {Core.AppIdentity.Current.DisplayName}"; // Mac window title
        Font = Theme.Body;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(ContentWidth + 2 * PagePadX + 20, 640); // Mac: min 720×640
        MinimumSize = new Size(640, 560);
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = true;
        Icon = TrayIcons.App;
        KeyPreview = true;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0), Padding = new Padding(0) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(PagePadX, 28, PagePadX, 12), Margin = new Padding(0) };
        root.Controls.Add(_host, 0, 0);
        root.Controls.Add(new Line(), 0, 1);

        // ---- footer: dots and "n von 5" centred between two spacers, Zurück / Weiter on the right (Mac footerBar) ----
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, AutoSize = true, Padding = new Padding(PagePadX, 16, PagePadX, 20), Margin = new Padding(0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var dotsRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.None, Margin = new Padding(0) };
        _dots = new StepDots { Margin = new Padding(0, 10, 0, 0), Count = _path.Count };
        _index = new ThemedLabel { AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(8, 7, 0, 0) };
        dotsRow.Controls.Add(_dots);
        dotsRow.Controls.Add(_index);
        footer.Controls.Add(dotsRow, 1, 0);
        _back = new FluentButton("Zurück") { MinimumSize = new Size(110, 32), Margin = new Padding(12, 0, 0, 0) };
        _next = new FluentButton("Weiter", accent: true) { MinimumSize = new Size(110, 32), Margin = new Padding(12, 0, 0, 0) };
        _back.Click += (_, _) => GoBack();
        _next.Click += (_, _) => Advance();
        footer.Controls.Add(_back, 3, 0);
        footer.Controls.Add(_next, 4, 0);
        // A greyed-out Weiter alone does not say why (Mac .help on the disabled button). Windows shows no tooltip on a
        // disabled control, so the footer shows it while the pointer is over the button.
        footer.MouseMove += (_, e) =>
        {
            bool over = !_next.Enabled && _next.Bounds.Contains(e.Location);
            if (over == _nextTipShown) return;
            _nextTipShown = over;
            if (over) _nextTip.Show(NextBlockedTip, footer, _next.Left, _next.Top - LogicalToDeviceUnits(28));
            else _nextTip.Hide(footer);
        };
        footer.MouseLeave += (_, _) => { if (_nextTipShown) { _nextTipShown = false; _nextTip.Hide(footer); } };
        root.Controls.Add(footer, 0, 2);
        Controls.Add(root);
        AcceptButton = _next;

        // ================= Intro (Mac WelcomeModeChoiceStep): Nur Diktat or Alle Funktionen =================
        var intro = NewPage();
        intro.Padding = new Padding(0, 24, 0, 0);
        intro.Controls.Add(Centered(new ThemedLabel { Text = "Willkommen bei WhisperShortcut", Font = Theme.Title, AutoSize = true, Margin = new Padding(0, 0, 0, 6) }));
        intro.Controls.Add(Centered(new ThemedLabel { Text = "Wie möchtest du WhisperShortcut nutzen?", Font = Theme.Section, Tone = Tone.Secondary, AutoSize = true }));
        _dictationOnlyCard = new ChoiceCard("\uE720", Core.DictationOnly.Label, "", new[]
        {
            "Taste drücken, sprechen, und der Text erscheint dort, wo dein Cursor steht.",
            "Funktioniert ohne Internet. Nichts verlässt diesen PC.",
            "Kein Konto nötig.",
        }, height: 170);
        _allFeaturesCard = new ChoiceCard("\uE80A", "Alle Funktionen", "", new[]
        {
            "Diktieren und dazu KI, die deinen Text umschreibt.",
            "Chat mit KI und Notizen aus Meetings.",
            "Mehr einzurichten.",
        }, height: 170);
        var modeCards = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 22, 0, 12) };
        modeCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        modeCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _dictationOnlyCard.Margin = new Padding(0, 0, 6, 0);
        _allFeaturesCard.Margin = new Padding(6, 0, 0, 0);
        modeCards.Controls.Add(_dictationOnlyCard, 0, 0);
        modeCards.Controls.Add(_allFeaturesCard, 1, 0);
        intro.Controls.Add(modeCards);
        _dictationOnlyCard.Picked += () => PickMode(Core.OnboardingModeChoice.DictationOnly);
        _allFeaturesCard.Picked += () => PickMode(Core.OnboardingModeChoice.AllFeatures);
        _modeNote = Wrap(ModeNoteDefault, 80, small: true, top: 8);
        _modeNote.TextAlign = ContentAlignment.MiddleCenter;
        intro.Controls.Add(Centered(_modeNote));

        // ================= Einrichtung (Mac WelcomeDictationSetupStep) =================
        var setup = NewPage();
        setup.Controls.Add(Header("", "Wie soll das Diktat laufen?",
            "Wähl eins für den Anfang. Das andere kannst du jederzeit in den Einstellungen ergänzen."));
        long parakeetSize = Core.OfflineCatalog.Parakeet.Files.Sum(f => f.Size);
        _offlineCard = new ChoiceCard("", "Offline", "Privat und kostenlos", new[]
        {
            "Die Aufnahme verlässt diesen PC nie",
            "Funktioniert ohne Internet und ohne Konto",
            $"Einmal laden, {FormatBytes(parakeetSize)}",
        });
        _cloudCard = new ChoiceCard("", "Cloud", "Am genauesten", new[]
        {
            "Beste Erkennung, in mehr Sprachen",
            "Ermöglicht auch Chat und Vorlesen",
            "Braucht ein Konto, du bezahlst den Anbieter",
        });
        var cards = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 18, 0, 12) };
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _offlineCard.Margin = new Padding(0, 0, 6, 0);
        _cloudCard.Margin = new Padding(6, 0, 0, 0);
        cards.Controls.Add(_offlineCard, 0, 0);
        cards.Controls.Add(_cloudCard, 1, 0);
        setup.Controls.Add(cards);
        _offlineCard.Picked += () => Choose(Core.DictationChoice.Offline);
        _cloudCard.Picked += () => Choose(Core.DictationChoice.Cloud);

        // Offline: load Parakeet, and the switch that keeps everything on this PC.
        var offlineCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right };
        var speechRow = MakeSpeechRow();
        _speechRows.Add(speechRow);
        var speechBlock = speechRow.Block;
        offlineCard.AddRow(speechBlock);
        var modeBlock = Block();
        _offlineMode = new ToggleSwitch { Checked = settings.OfflineMode, AccessibleName = "Alle Cloud-Funktionen sperren (Offline-Modus)" };
        modeBlock.Controls.Add(Row(new ThemedLabel { Text = "Alle Cloud-Funktionen sperren (Offline-Modus)", AutoSize = true, Anchor = AnchorStyles.Left }, _offlineMode));
        modeBlock.Controls.Add(Wrap("Für Patientendaten oder Fallnotizen: Nichts verlässt diesen PC, auch nicht der Chat. Dictate Prompt braucht dann "
            + "zusätzlich das Sprachmodell (Einstellungen → Dictate Prompt). Später änderbar unter Einstellungen → Datenschutz & Berechtigungen.", 2 * 16, small: true));
        _offlineMode.CheckedChanged += (_, _) => SetOfflineMode(_offlineMode.Checked);
        offlineCard.AddRow(modeBlock);
        _offlineDetails = offlineCard;
        setup.Controls.Add(offlineCard);

        // Cloud: the Google key first, OpenAI folded away (Mac: OpenRouter, Google; others in a disclosure).
        var cloudCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right };
        _googleKey = new SettingsForm.KeyField(settings.ApiKey, (k, ct) => gemini.CheckKeyAsync(k, ct), SettingsForm.GeminiKeyMessage,
            k => SaveKey(k, Core.CloudProviders.Gemini));
        cloudCard.AddRow(KeyBlock(_googleKey, "Google-API-Schlüssel (Gemini)",
            "Du hast schon einen Schlüssel aus Google AI Studio? Hier einfügen. Am besten aus einem Projekt mit Abrechnung: "
            + "Im kostenlosen Kontingent darf Google die Aufnahmen zum Training nutzen.",
            "Schlüssel in Google AI Studio erstellen", Core.CloudProviders.Gemini.KeyUrl));
        _openAiKey = new SettingsForm.KeyField(settings.OpenAiKey, (k, ct) => openAi.CheckKeyAsync(k, ct), SettingsForm.OpenAiKeyMessage,
            k => SaveKey(k, Core.CloudProviders.OpenAi));
        var otherBlock = Block();
        _otherProviders = new LinkLabel { Text = "▸ Weitere Anbieter – OpenAI", AutoSize = true, Margin = new Padding(0) };
        otherBlock.Controls.Add(_otherProviders);
        cloudCard.AddRow(otherBlock);
        _openAiBlock = KeyBlock(_openAiKey, "OpenAI-API-Schlüssel",
            "Ein API-Schlüssel mit Guthaben auf platform.openai.com; ein ChatGPT-Abo zählt dafür nicht.",
            "Schlüssel bei OpenAI erstellen", Core.CloudProviders.OpenAi.KeyUrl);
        _openAiBlock.Visible = settings.OpenAiKey.Length > 0;
        cloudCard.AddRow(_openAiBlock);
        _otherProviders.LinkClicked += (_, _) =>
        {
            _openAiBlock.Visible = !_openAiBlock.Visible;
            UpdateOtherProvidersLink();
        };
        UpdateOtherProvidersLink();
        _cloudDetails = cloudCard;
        setup.Controls.Add(cloudCard);

        // Mac WelcomeDictationSetupStep.privacyLine: the sentence and „Details zum Datenschutz“ (the promise, as in Settings).
        var privacyDetails = new LinkLabel { Text = Core.PrivacyCopy.TourLink, AutoSize = true, Font = Theme.Small, AccessibleName = Core.PrivacyCopy.TourLink };
        privacyDetails.LinkClicked += (_, _) => PrivacyPromise.ShowDetails(this, OpenUri);
        var privacyLine = Row(Wrap(Core.PrivacyCopy.TourLine, 180, small: true), privacyDetails);
        privacyLine.Margin = new Padding(0, 12, 0, 0);
        setup.Controls.Add(privacyLine);
        _setupStatus = new ThemedLabel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        setup.Controls.Add(_setupStatus);
        _offline.DownloadChanged += OnDownloadChanged;

        // ================= Mikrofon (Mac WelcomePermissionsStep; Windows asks nothing up front, so test it) =================
        var mic = NewPage();
        mic.Controls.Add(Header("", "Mikrofon",
            "Nur das Mikrofon ist nötig. Sprich ein paar Worte: Der Balken zeigt, ob WhisperShortcut dich hört."));
        var micCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 18, 0, 4) };
        var micBlock = Block();
        _micTest = new FluentButton("Testen") { MinimumSize = new Size(100, 32) };
        _micTest.Click += (_, _) => { if (_probe == null) StartMicTest(); else StopMicTest(); };
        // Better than the Mac: the microphone is chosen right here. The settings window does not open while the tour
        // runs, so "choose it in Settings" was a dead end for a headset that is not the Windows default.
        _micChoice = new FluentCombo { Width = 360, AccessibleName = Core.UserCopy.MicAccessibleName };
        FillMicrophones();
        _micChoice.DropDown += (_, _) => FillMicrophones();
        _micChoice.SelectedIndexChanged += (_, _) => { if (!_refillingMics) ChooseMicrophone(); };
        var micPick = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        micPick.Controls.Add(new ThemedLabel { Text = "Mikrofon:", AutoSize = true, Margin = new Padding(0, 7, 8, 0) });
        _micChoice.Margin = new Padding(0, 2, 0, 0);
        micPick.Controls.Add(_micChoice);
        micBlock.Controls.Add(Row(micPick, _micTest));
        _micMeter = new Bar(level: true) { Margin = new Padding(0, 10, 0, 4) };
        micBlock.Controls.Add(_micMeter);
        _micStatus = new ThemedLabel { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        micBlock.Controls.Add(_micStatus);
        micCard.AddRow(micBlock);
        var privacyBlock = Block();
        var privacyButton = new FluentButton("Windows-Einstellungen öffnen") { MinimumSize = new Size(120, 32) };
        privacyButton.Click += (_, _) => OpenUri("ms-settings:privacy-microphone");
        privacyBlock.Controls.Add(Row(Wrap("Hört der Balken nichts? Unter Windows → Datenschutz und Sicherheit → Mikrofon müssen „Mikrofonzugriff“ und "
            + "„Desktop-Apps den Zugriff auf das Mikrofon erlauben“ eingeschaltet sein.", 2 * 16 + 260, small: true), privacyButton));
        privacyBlock.Controls.Add(Wrap("Das falsche Mikrofon? Wähl oben das richtige, etwa dein Headset. Später änderbar unter "
            + "Einstellungen → Diktieren → Mikrofon.", 2 * 16, small: true, top: 6));
        micCard.AddRow(privacyBlock);
        mic.Controls.Add(micCard);
        _micTimer.Tick += (_, _) => UpdateMicTest();

        // ================= Ausprobieren (Mac WelcomeTryItStep, with the real shortcut instead of a button) =================
        var tryIt = NewPage();
        var tryHeader = Header("", "Jetzt ausprobieren", "");
        _trySubtitle = (ThemedLabel)tryHeader.Tag!;
        tryIt.Controls.Add(tryHeader);
        // Nur Diktat: the sentence to read aloud (Mac DictationOnlyTestSentence), above the result.
        _trySentenceCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 18, 0, 0), Visible = false };
        var sentenceBlock = Block();
        _trySentence = Wrap("", 2 * 16);
        _trySentence.Font = Theme.Section;
        sentenceBlock.Controls.Add(_trySentence);
        _trySpokenHint = Wrap("Aus „Komma“ wird ein Komma, aus „Punkt“ ein Punkt.", 2 * 16, small: true, top: 6);
        sentenceBlock.Controls.Add(_trySpokenHint);
        _trySentenceCard.AddRow(sentenceBlock);
        tryIt.Controls.Add(_trySentenceCard);
        var tryCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 18, 0, 4) };
        var tryBlock = Block();
        _tryStatus = new ThemedLabel { AutoSize = true, Tone = Tone.Secondary, Margin = new Padding(0, 0, 0, 8) };
        tryBlock.Controls.Add(_tryStatus);
        _tryText = new TextBox { Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, Height = 120, AccessibleName = "Dein Diktat" };
        tryBlock.Controls.Add(new FieldFrame(_tryText, multiline: true) { Height = 130 });
        tryCard.AddRow(tryBlock);
        tryIt.Controls.Add(tryCard);
        // Mac RealKeyTryIt: „Taste funktioniert nicht? Lieber per Klick testen“. A shortcut taken by another program (or a
        // keyboard without a right Ctrl) otherwise leaves this step with nothing to try.
        var byClick = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        byClick.Controls.Add(new ThemedLabel { Text = "Taste funktioniert nicht?", Font = Theme.Small, Tone = Tone.Secondary, AutoSize = true, Margin = new Padding(0) });
        _tryByClick = new LinkLabel { AutoSize = true, Font = Theme.Small, Margin = new Padding(4, 0, 0, 0) };
        _tryByClick.LinkClicked += (_, _) => TryDictateRequested?.Invoke();
        byClick.Controls.Add(_tryByClick);
        tryIt.Controls.Add(byClick);
        tryIt.Controls.Add(Wrap("Du kannst diesen Schritt auch überspringen.", 0, small: true, top: 8));
        ResetTry();

        // ================= Fertig (Mac WelcomeDoneStep) =================
        var done = NewPage();
        done.Padding = new Padding(0, 16, 0, 0);
        // Mac WelcomeDoneStep: a large green seal when dictation can run, an orange mark when it cannot yet.
        _doneIcon = new ThemedLabel { Font = DoneIconFont, AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
        done.Controls.Add(Centered(_doneIcon));
        _doneTitle = new ThemedLabel { Font = Theme.Title, AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
        done.Controls.Add(Centered(_doneTitle));
        _doneHint = Wrap("", 80);
        _doneHint.TextAlign = ContentAlignment.MiddleCenter;
        done.Controls.Add(Centered(_doneHint));
        // Windows hides new tray icons behind the arrow; the taskbar page is where "always show" is switched on.
        var pinButton = new FluentButton("Symbol immer anzeigen …") { MinimumSize = new Size(120, 32), Margin = new Padding(0, 8, 0, 0) };
        pinButton.Click += (_, _) => OpenUri("ms-settings:taskbar");
        done.Controls.Add(Centered(pinButton));
        done.Controls.Add(Wrap("Deine Tastenkürzel – grün ist bereit.", 0, small: true, top: 18));
        _shortcutCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 6, 0, 4) };
        _shortcutList = Block();
        _shortcutCard.AddRow(_shortcutList);
        done.Controls.Add(_shortcutCard);
        // Nur Diktat: how to teach a word (Mac Done step glossary line); shown by FillDone.
        _doneGlossary = Wrap("Für Wörter, die falsch geschrieben werden: Markier die richtige Schreibweise, klick mit der rechten Maustaste auf das "
            + "WhisperShortcut-Symbol unten rechts und wähl „Auswahl zum Glossar hinzufügen“.", 0, small: true, top: 10);
        _doneGlossary.Visible = false;
        done.Controls.Add(_doneGlossary);
        done.Controls.Add(ShortcutRecorders());
        // „Nutzungsdaten speichern“ (Mac UsageDataTourToggle): on for a new Alle-Funktionen install, turned on where the user sees it.
        _usageCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 14, 0, 4) };
        var usageBlock = Block();
        _usageToggle = new ToggleSwitch { AccessibleName = Core.UsageDataCopy.Title };
        usageBlock.Controls.Add(Row(new ThemedLabel { Text = Core.UsageDataCopy.Title, Font = Theme.Strong, AutoSize = true, Anchor = AnchorStyles.Left }, _usageToggle));
        _usageText = Wrap(Core.UsageDataCopy.TourText, 2 * 16, small: true, top: 6);
        usageBlock.Controls.Add(_usageText);
        _usageHint = Wrap(Core.UsageDataCopy.TourPatientHint, 2 * 16, small: true, top: 4);
        usageBlock.Controls.Add(_usageHint);
        _usageCard.AddRow(usageBlock);
        done.Controls.Add(_usageCard);
        _usageToggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUsage || _settings.OfflineMode || _usageToggle.Checked == _settings.SaveUsageData) return;
            _settings.SaveUsageData = _usageToggle.Checked;
            TrySaveSettings();
            Saved?.Invoke();
            Core.Log.Info($"Welcome: usage data {(_usageToggle.Checked ? "on" : "off")}");
        };
        var revisit = Wrap(Core.WelcomeTour.RevisitHint, 80, small: true, top: 14);
        revisit.TextAlign = ContentAlignment.MiddleCenter;
        done.Controls.Add(Centered(revisit));

        // ================= Einmaliger Download (Nur Diktat, Mac WelcomeDictationOnlyDownloadStep) =================
        var download = NewPage();
        download.Controls.Add(Header("\uE896", "Einmaliger Download",
            $"WhisperShortcut braucht seine Spracherkennung auf diesem PC (etwa {FormatBytes(parakeetSize)}). Danach ist kein Internet mehr nötig."));
        var downloadCard = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 18, 0, 4) };
        var downloadRow = MakeSpeechRow();
        _speechRows.Add(downloadRow);
        downloadCard.AddRow(downloadRow.Block);
        download.Controls.Add(downloadCard);
        _downloadContinueNote = Wrap("Du kannst weitermachen, während er läuft.", 0, small: true, top: 8);
        _downloadContinueNote.Visible = false;
        download.Controls.Add(_downloadContinueNote);

        // The page index is the step's value (WelcomeStep.Download = 5).
        _pages = new[] { intro, setup, mic, tryIt, done, download };
        foreach (var page in _pages)
        {
            page.Visible = false;
            _host.Controls.Add(page);
        }
        ResumeLayout(true);

        Load += (_, _) =>
        {
            Theme.Apply(this);
            FitWraps();
            ShowStep(_step);
        };
        _host.Resize += (_, _) => FitWraps();
        HandleCreated += (_, _) => Theme.TitleBar(this);
        Theme.Follow(this);
        FormClosed += (_, _) =>
        {
            StopMicTest();
            _offline.DownloadChanged -= OnDownloadChanged;
            _googleKey.Dispose();
            _openAiKey.Dispose();
            _micTimer.Dispose();
            _nextTip.Dispose();
        };
    }

    // ---------------- navigation ----------------

    private bool CanAdvance => _step == Core.WelcomeStep.Intro ? _modeChoice != null : Core.WelcomeTour.CanAdvance(_step, TranscriptionReady);

    private int PathIndex => Core.WelcomeTour.IndexOf(_path, _step);

    private bool TranscriptionReady => Core.WelcomeTour.TranscriptionReady(_settings, OfflineEngine.SpeechInstalled);

    internal bool DictationOnlyCardSelectedForTests => _dictationOnlyCard.Selected;
    internal bool AllFeaturesCardSelectedForTests => _allFeaturesCard.Selected;
    internal string ModeNoteForTests => _modeNote.Text;
    internal Core.WelcomeStep StepForTests => _step;
    internal void AdvanceForTests() => Advance();
    internal void ShowStepForTests(Core.WelcomeStep step) => ShowStep(step);
    internal ToggleSwitch UsageToggleForTests => _usageToggle;
    internal bool UsageCardVisibleForTests => _usageCard.Visible;
    internal bool UsageToggleCheckedForTests => _usageToggle.Checked;
    internal bool UsageToggleEnabledForTests => _usageToggle.Enabled;

    /// <summary>The tour is on „Ausprobieren“: a finished dictation belongs here, not into a window.</summary>
    public bool TakesTryResult => !IsDisposed && Visible && _step == Core.WelcomeStep.TryIt;

    /// <summary>Brings the tour to the front.</summary>
    public void Reveal()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void ShowStep(Core.WelcomeStep step)
    {
        bool usageTurnedOn = false;
        if (step != Core.WelcomeStep.Permissions) StopMicTest();
        _step = step;
        // Batched: a page becoming visible otherwise lays out each of its nested auto-size tables (see FastShowForm).
        LayoutBatch.Run(_host, () => { for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = i == (int)step; });
        _host.AutoScrollPosition = Point.Empty;
        UpdateProgress();
        _next.Text = step == Core.WelcomeStep.Done ? "Fertig" : "Weiter";
        switch (step)
        {
            case Core.WelcomeStep.Intro: UpdateIntro(); break;
            case Core.WelcomeStep.Download:
                UpdateSpeechRow();
                _downloadContinueNote.Visible = _offline.CurrentDownload?.Id == "speech";
                break;
            case Core.WelcomeStep.Setup: UpdateSetup(); break;
            case Core.WelcomeStep.Permissions: StartMicTest(); break;
            case Core.WelcomeStep.TryIt: DescribeTry(); break;
            case Core.WelcomeStep.Done:
                usageTurnedOn = Core.UsageDataTourDefault.ApplyIfNeeded(_settings);
                if (usageTurnedOn) Core.Log.Info("Welcome: usage data switched on (tour default)");
                FillDone();
                break;
        }
        UpdateNext();
        // Closing is not finishing: the next start resumes on this step (Mac onboardingCurrentStep).
        _settings.WelcomeStep = (int)step;
        TrySaveSettings();
        if (usageTurnedOn) Saved?.Invoke(); // an open settings window pulls the new value
        Core.Log.Info($"Welcome: step {step}");
    }

    /// <summary>The step dots, "n von m" and the Zurück button follow the path.</summary>
    private void UpdateProgress()
    {
        _dots.Count = _path.Count;
        _dots.Current = Math.Max(0, PathIndex);
        _index.Text = Core.WelcomeTour.IndexLabel(_step, _path);
        _back.Visible = PathIndex > 0;
    }

    private void UpdateNext() => _next.Enabled = CanAdvance;

    // ---------------- Intro ----------------

    private void PickMode(Core.OnboardingModeChoice choice)
    {
        _modeChoice = choice;
        SetStatus(_modeNote, ModeNoteDefault, Tone.Secondary); // clears a refusal
        UpdateIntro();
    }

    private void UpdateIntro()
    {
        _dictationOnlyCard.Selected = _modeChoice == Core.OnboardingModeChoice.DictationOnly;
        _allFeaturesCard.Selected = _modeChoice == Core.OnboardingModeChoice.AllFeatures;
        // A preview for the dots; the path is fixed when the choice is committed.
        _path = Core.WelcomeTour.Path(_modeChoice == Core.OnboardingModeChoice.DictationOnly, OfflineEngine.SpeechInstalled);
        UpdateProgress();
        UpdateNext();
    }

    /// <summary>Weiter on the first screen (Mac WelcomeView.commitModeChoice): switches the mode, then goes on along the chosen path.</summary>
    private void CommitModeChoice()
    {
        if (_modeChoice is not { } choice) return;
        bool busy = _busy();
        var outcome = Core.OnboardingMode.Commit(choice, _settings.DictationOnlyMode,
            on => Core.DictationOnly.SetEnabled(_settings, on, busy),
            () => Core.DictationOnlyDefaults.Apply(_settings, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
            () => Core.DictationOnlyDefaults.Restore(_settings));
        switch (outcome.Kind)
        {
            case Core.OnboardingCommitKind.RefusedWhileBusy:
                SetStatus(_modeNote, Core.DictationOnly.RefusedMessage, Tone.Caution);
                return;
            case Core.OnboardingCommitKind.AllFeatures:
                TrySaveSettings();
                Saved?.Invoke();
                _offlineMode.Checked = _settings.OfflineMode; // restore may have changed it; SetOfflineMode returns early on an equal value
                _choice = Core.WelcomeTour.Inferred(_settings, OfflineEngine.SpeechInstalled);
                _path = Core.WelcomeTour.FullPath;
                Core.Log.Info("Welcome: chose all features");
                ShowStep(Core.WelcomeStep.Setup);
                return;
            default:
                // Nothing is stored in Nur Diktat (Magnus, 2026-12-10): a tour default from an earlier Alle-Funktionen pass goes off.
                if (Core.UsageDataTourDefault.TurnOffForDictationOnly(_settings)) Core.Log.Info("Welcome: usage data switched off (dictation only)");
                TrySaveSettings();
                Saved?.Invoke();
                Core.Log.Info($"Welcome: chose dictation only (defaults: {outcome.Defaults})");
                _path = Core.WelcomeTour.Path(true, OfflineEngine.SpeechInstalled); // fixed now, as on the Mac
                StartSpeechDownloadIfNeeded();
                ShowStep(_path[1]);
                return;
        }
    }

    private void Advance()
    {
        if (!CanAdvance) return;
        if (_step == Core.WelcomeStep.Done)
        {
            _settings.WelcomeCompleted = true;
            _settings.WelcomeStep = 0;
            TrySaveSettings();
            Core.Log.Info("Welcome: completed");
            Completed?.Invoke();
            Close();
            return;
        }
        if (_step == Core.WelcomeStep.Intro)
        {
            CommitModeChoice();
            return;
        }
        ShowStep(_path[PathIndex + 1]);
    }

    private void GoBack()
    {
        // Back from the first step of a path returns to the first screen; the mode stays on (Mac).
        if (PathIndex > 0) ShowStep(_path[PathIndex - 1]);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Left/right arrows step through the tour, except while a text field has the cursor (Mac arrow-key monitor).
        if (ActiveControl is not TextBox)
        {
            if (keyData == Keys.Left && PathIndex > 0) { GoBack(); return true; }
            if (keyData == Keys.Right && _step != Core.WelcomeStep.Done && CanAdvance) { Advance(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void TrySaveSettings()
    {
        if (_settings.TrySave(out var error)) return;
        MessageBox.Show(this, error ?? Core.UserCopy.TechnicalFallback("Die Einstellungen konnten nicht gespeichert werden.", null),
            Core.AppIdentity.Current.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ---------------- Einrichtung ----------------

    private void Choose(Core.DictationChoice choice)
    {
        _choice = choice;
        if (choice == Core.DictationChoice.Offline) Core.WelcomeTour.ChooseOffline(_settings);
        else Core.WelcomeTour.ChooseCloud(_settings);
        if (choice == Core.DictationChoice.Cloud && _offlineMode.Checked) _offlineMode.Checked = false; // saves via SetOfflineMode
        TrySaveSettings();
        Saved?.Invoke();
        Core.Log.Info($"Welcome: chose {choice}");
        UpdateSetup();
        if (choice == Core.DictationChoice.Offline) StartSpeechDownloadIfNeeded();
        if (choice == Core.DictationChoice.Cloud && _googleKey.Value.Length == 0) _googleKey.Box.Focus();
    }

    // Mac #418: picking Offline starts the one-time model download, so Weiter does not wait for a click on Laden that is easy to miss.
    // Only when nothing is installed or running: never a second download, and picking Cloud again never cancels one.
    private void StartSpeechDownloadIfNeeded()
    {
        if (OfflineEngine.SpeechInstalled || _offline.CurrentDownload != null) return;
        ToggleSpeechDownload(); // nothing runs here, so the toggle starts the download
        UpdateSpeechRow();
        Core.Log.Info("Welcome: offline chosen, speech model download started");
    }

    private void UpdateSetup()
    {
        AdoptInstalledOfflineModel();
        _offlineCard.Selected = _choice == Core.DictationChoice.Offline;
        _cloudCard.Selected = _choice == Core.DictationChoice.Cloud;
        LayoutBatch.Run(_host, () =>
        {
            _offlineDetails.Visible = _choice == Core.DictationChoice.Offline;
            _cloudDetails.Visible = _choice == Core.DictationChoice.Cloud;
        });
        UpdateSpeechRow();
        bool ready = TranscriptionReady;
        _setupStatus.Text = ready ? "✓ Bereit zum Weitermachen." : "⚠ " + SetupPendingHint();
        _setupStatus.Tone = ready ? Tone.Good : Tone.Caution; // Mac: green when ready, the orange note otherwise
        UpdateNext();
    }

    /// <summary>
    /// Offline is chosen and the model is already on this PC (a reinstall, the Dev copy sharing the models, a download
    /// that finished): dictation moves to it, as the Mac's download card does when it finds the file (syncReady). Without
    /// this the tour showed Offline ticked and „Geladen“, with Weiter greyed out.
    /// </summary>
    private void AdoptInstalledOfflineModel()
    {
        if (_choice != Core.DictationChoice.Offline || !OfflineEngine.SpeechInstalled || _settings.Dictate.Engine == Core.Engine.Local) return;
        Core.WelcomeTour.ChooseOffline(_settings);
        TrySaveSettings();
        Saved?.Invoke();
        Core.Log.Info("Welcome: offline model already installed, dictation set to it");
    }

    /// <summary>What is still missing on „Einrichtung“ (Mac pendingHint), with the download's progress.</summary>
    private string SetupPendingHint()
    {
        if (_choice == Core.DictationChoice.Cloud) return "Trag einen Schlüssel ein, um weiterzumachen.";
        if (_choice != Core.DictationChoice.Offline) return "Wähl Offline oder Cloud, um weiterzumachen.";
        var download = _offline.CurrentDownload;
        if (download?.Id == "speech")
            return $"Offline-Modell wird geladen ({(int)Math.Round(download.Fraction * 100)} %). Weiter ist möglich, sobald es fertig ist.";
        // Better than the Mac: a failed download says what to do next instead of repeating "load it".
        if (download == null && _offline.LastFinished is { Error: not null, Id: "speech" })
            return "Das Laden hat nicht geklappt. Klick oben auf „Laden“, um es noch einmal zu versuchen.";
        return "Lade das Offline-Modell, um weiterzumachen.";
    }

    private void OnDownloadChanged()
    {
        if (IsDisposed) return;
        UpdateSpeechRow();
        if (_step == Core.WelcomeStep.Setup) UpdateSetup();
        if (_step == Core.WelcomeStep.Download) _downloadContinueNote.Visible = _offline.CurrentDownload?.Id == "speech";
        if (_step == Core.WelcomeStep.TryIt) DescribeTry();
        if (_step == Core.WelcomeStep.Done) FillDone();
        // The model just arrived: warm it up so the first dictation is quick (Mac warmModel).
        bool installed = OfflineEngine.SpeechInstalled;
        if (installed && !_speechWasInstalled) _offline.Prewarm();
        _speechWasInstalled = installed;
    }

    private void UpdateSpeechRow()
    {
        var download = _offline.CurrentDownload;
        bool mine = download?.Id == "speech";
        bool installed = OfflineEngine.SpeechInstalled;
        long size = Core.OfflineCatalog.Parakeet.Files.Sum(f => f.Size);
        string? error = download == null && _offline.LastFinished is { Error: { } e } last && last.Id == "speech" ? e : null;
        foreach (var row in _speechRows)
        {
            row.Progress.Visible = mine;
            row.Load.Visible = !installed || mine;
            row.Load.Enabled = download == null || mine;
            row.Load.Text = mine ? "Abbrechen" : "Laden";
            if (mine)
            {
                int percent = (int)Math.Round(download!.Fraction * 100);
                row.Progress.Value = Math.Clamp(percent, 0, 100) / 100f;
                SetStatus(row.Status, $"Wird geladen … {percent} % von {FormatBytes(size)}", Tone.Secondary);
            }
            else if (installed) SetStatus(row.Status, $"✓ Geladen ({FormatBytes(size)} auf diesem PC)", Tone.Good);
            else if (error != null) SetStatus(row.Status, error, Tone.Bad);
            else if (download != null) SetStatus(row.Status, "Ein anderes Modell wird gerade geladen. Danach geht es hier weiter.", Tone.Secondary);
            else SetStatus(row.Status, $"Noch nicht geladen, ca. {FormatBytes(size)}", Tone.Secondary);
        }
    }

    /// <summary>One "Parakeet – Spracherkennung auf diesem PC" row with its status, Laden/Abbrechen and progress bar.</summary>
    private SpeechRow MakeSpeechRow()
    {
        var block = Block();
        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        text.Controls.Add(new ThemedLabel { Text = "Parakeet – Spracherkennung auf diesem PC", Font = Theme.Strong, AutoSize = true, Margin = new Padding(0) });
        text.Controls.Add(Wrap("Versteht Deutsch, Englisch und weitere Sprachen.", 2 * 16 + 140, small: true));
        var status = new ThemedLabel { AutoSize = true, Font = Theme.Small, Margin = new Padding(0, 4, 0, 0) };
        text.Controls.Add(status);
        var load = new FluentButton("Laden") { MinimumSize = new Size(120, 32), Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(16, 2, 0, 0) };
        load.Click += (_, _) => ToggleSpeechDownload();
        row.Controls.Add(text, 0, 0);
        row.Controls.Add(load, 1, 0);
        block.Controls.Add(row);
        var progress = new Bar(level: false) { Margin = new Padding(0, 10, 0, 0), Visible = false };
        block.Controls.Add(progress);
        return new SpeechRow(block, load, status, progress);
    }

    private void ToggleSpeechDownload()
    {
        var running = _offline.CurrentDownload;
        if (running != null)
        {
            if (running.Id == "speech") running.Cancel.Cancel();
            return;
        }
        _offline.StartDownload("speech", new[] { Core.OfflineCatalog.Parakeet });
    }

    private void SetOfflineMode(bool on)
    {
        if (_settings.OfflineMode == on) return;
        _settings.OfflineMode = on;
        if (on) Core.WelcomeTour.ChooseOffline(_settings);
        TrySaveSettings();
        Saved?.Invoke();
        Core.Log.Info($"Welcome: offline mode {(on ? "on" : "off")}");
        UpdateSetup();
    }

    /// <summary>Saves a key the check confirmed (same rule as the settings window); true when it was new.</summary>
    private bool SaveKey(string key, Core.CloudProvider provider)
    {
        if (key == provider.GetKey(_settings)) return false;
        var snapshot = _settings.Capture();
        provider.SetKey(_settings, key);
        Core.WelcomeTour.ChooseCloud(_settings);
        if (!_settings.TrySave(out var error))
        {
            _settings.Restore(snapshot);
            MessageBox.Show(this, error ?? Core.UserCopy.TechnicalFallback("Die Einstellungen konnten nicht gespeichert werden.", null),
                Core.AppIdentity.Current.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        Core.Log.Info($"Welcome: {provider.Name} key saved after a successful check");
        Saved?.Invoke();
        if (_offlineMode.Checked) _offlineMode.Checked = false;
        UpdateSetup();
        return true;
    }

    private void UpdateOtherProvidersLink() =>
        _otherProviders.Text = (_openAiBlock.Visible ? "▾" : "▸") + " Weitere Anbieter – OpenAI";

    private TableLayoutPanel KeyBlock(SettingsForm.KeyField key, string title, string note, string linkText, string url)
    {
        var block = Block();
        key.Box.AccessibleName = title;
        block.Controls.Add(new ThemedLabel { Text = title, Font = Theme.Strong, AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        var show = new FluentButton("Anzeigen") { MinimumSize = new Size(100, 32), AccessibleName = title + " anzeigen oder verbergen" };
        show.Click += (_, _) =>
        {
            key.Box.UseSystemPasswordChar = !key.Box.UseSystemPasswordChar;
            show.Text = key.Box.UseSystemPasswordChar ? "Anzeigen" : "Verbergen";
        };
        var check = new FluentButton("Prüfen") { MinimumSize = new Size(100, 32), AccessibleName = title + " prüfen" };
        check.Click += (_, _) => _ = key.CheckAsync();
        var row = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var frame = new FieldFrame(key.Box) { Anchor = AnchorStyles.Left | AnchorStyles.Right, Dock = DockStyle.None };
        row.Controls.Add(frame, 0, 0);
        row.Controls.Add(show, 1, 0);
        row.Controls.Add(check, 2, 0);
        block.Controls.Add(row);
        key.Status.MaximumSize = new Size(ContentWidth - 2 * 16, 0);
        block.Controls.Add(key.Status);
        block.Controls.Add(Wrap(note, 2 * 16, small: true, top: 4));
        var link = new LinkLabel { Text = linkText, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
        link.LinkClicked += (_, _) => OpenUri(url);
        block.Controls.Add(link);
        return block;
    }

    // ---------------- Mikrofon ----------------

    private void StartMicTest()
    {
        if (_probe != null) return;
        var probe = new LevelProbe(_settings.Microphone);
        try
        {
            probe.Start();
        }
        catch (Exception e)
        {
            probe.Dispose();
            Core.Log.Error($"Welcome: microphone test failed: {e.GetType().Name}");
            SetStatus(_micStatus, Core.UserCopy.TechnicalFallback("Das Mikrofon lässt sich nicht öffnen.", e.Message), Tone.Bad);
            return;
        }
        _probe = probe;
        _probeStarted = Environment.TickCount64;
        _probePeak = 0;
        _micTest.Text = "Beenden";
        SetStatus(_micStatus, "Sprich ein paar Worte …", Tone.Secondary);
        _micTimer.Start();
    }

    private sealed record MicItem(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>"Windows-Standard" and every input device; a stored one that is unplugged stays listed (as in the settings).</summary>
    private void FillMicrophones()
    {
        var selected = _micChoice.SelectedItem is MicItem current ? current.Value : _settings.Microphone;
        var names = Microphones.Names();
        var wanted = new List<MicItem> { new("", "Windows-Standard") };
        wanted.AddRange(names.Select(n => new MicItem(n, n)));
        int found = Core.MicMatch.Find(selected, names);
        if (found >= 0) selected = names[found];
        else if (!wanted.Any(i => i.Value == selected))
            wanted.Add(new MicItem(selected, $"{selected} (nicht angeschlossen, solange gilt Windows-Standard)"));
        if (wanted.SequenceEqual(_micChoice.Items.Cast<MicItem>())) return;
        _refillingMics = true;
        try
        {
            _micChoice.Items.Clear();
            foreach (var item in wanted) _micChoice.Items.Add(item);
            _micChoice.SelectedItem = wanted.First(i => i.Value == selected);
        }
        finally { _refillingMics = false; }
    }

    /// <summary>Stores the picked microphone and restarts the level test on it.</summary>
    private void ChooseMicrophone()
    {
        if (_micChoice.SelectedItem is not MicItem item || item.Value == _settings.Microphone) return;
        _settings.Microphone = item.Value;
        TrySaveSettings();
        Saved?.Invoke();
        Core.Log.Info("Welcome: microphone changed");
        StopMicTest();
        if (_step == Core.WelcomeStep.Permissions) StartMicTest();
    }

    private void StopMicTest()
    {
        _micTimer.Stop();
        _probe?.Dispose();
        _probe = null;
        if (!_micTest.IsDisposed) _micTest.Text = "Testen";
        if (!_micMeter.IsDisposed) _micMeter.Value = 0;
    }

    private void UpdateMicTest()
    {
        if (_probe == null) return;
        float level = _probe.Level;
        _micMeter.Value = level;
        _probePeak = Math.Max(_probePeak, level);
        long ms = Environment.TickCount64 - _probeStarted;
        // Same bars as the recording overlay: under 1 % after 3 s is a blocked or muted microphone, not a quiet voice.
        if (_probePeak >= 0.05f) SetStatus(_micStatus, "✓ Das Mikrofon hört dich.", Tone.Good);
        else if (Core.LevelMeter.IsSilent(_probePeak, TimeSpan.FromMilliseconds(ms), TimeSpan.FromSeconds(3)))
            SetStatus(_micStatus, "Kein Ton vom Mikrofon. Ist es stumm geschaltet oder unter Windows → Datenschutz gesperrt?", Tone.Caution);
        // Ten seconds are enough; the meter stops so the microphone is not held open while the user reads.
        if (ms > 10000) StopMicTest();
    }

    // ---------------- Ausprobieren ----------------

    private void DescribeTry()
    {
        _trySubtitle.Text = TryInstruction(_settings.RightCtrlDictation, _settings.CapsLockDictation, _settings.ActiveKey(Core.HotkeyAction.Dictate));
        var lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        _trySentenceCard.Visible = _settings.DictationOnlyMode;
        _trySentence.Text = Core.DictationOnlyTestSentence.Sentence(lang);
        _trySpokenHint.Visible = Core.DictationOnlyTestSentence.UsesSpokenPunctuation(lang);
        if (!TranscriptionReady)
        {
            if (_settings.DictationOnlyMode && !OfflineEngine.SpeechInstalled)
                SetStatus(_tryStatus, "Der Download ist noch nicht fertig. Der Test kann beginnen, sobald er fertig ist.", Tone.Caution);
            else
                SetStatus(_tryStatus, "Noch kein Diktat eingerichtet. Geh einen Schritt zurück zu „Einrichtung“.", Tone.Caution);
        }
        else if (_tryText.Text.Length == 0)
        {
            ResetTry();
        }
    }

    private void SetTryListening(bool on)
    {
        _tryListening = on;
        _tryByClick.Text = on ? "Diktat beenden" : "Lieber per Klick testen";
    }

    /// <summary>
    /// The instruction on „Jetzt ausprobieren“ (Mac RealKeyTryItCopy.freeInstruction). The single key comes first, as Fn
    /// does on the Mac: it is the quickest way to dictate.
    /// </summary>
    internal static string TryInstruction(bool rightCtrl, bool capsLock, string dictateKey)
    {
        if (rightCtrl) return "Drück die rechte Strg-Taste, sprich einen Satz und drück sie dann noch einmal. So funktioniert es in jedem Programm.";
        if (capsLock) return "Drück die Feststelltaste, sprich einen Satz und drück sie dann noch einmal. So funktioniert es in jedem Programm.";
        if (dictateKey.Length > 0)
            return $"Drück {Hotkey.Display(dictateKey)} gleichzeitig, sprich einen Satz und drück die Tasten dann noch einmal. "
                + "So funktioniert es in jedem Programm.";
        return "Sprich einen Satz: Klick im Menü am Symbol auf „Diktieren“, sprich und klick dann noch einmal.";
    }

    private void ResetTry()
    {
        SetTryListening(false);
        _tryText.Text = "";
        SetStatus(_tryStatus, "Wartet auf dein Diktat …", Tone.Secondary);
    }

    /// <summary>A dictation started while the tour shows „Ausprobieren“.</summary>
    public void ShowTryListening()
    {
        if (!TakesTryResult) return;
        _tryText.Text = "";
        SetTryListening(true);
        SetStatus(_tryStatus, "Hört zu … drück das Kürzel noch einmal oder klick auf „Diktat beenden“, wenn du fertig bist.", Tone.Accent);
    }

    /// <summary>The app is idle again: a dictation that ended without a result (Esc, a failure) must not leave „Hört zu …“ standing.</summary>
    public void EndTryListening()
    {
        if (!IsDisposed && _tryListening) ResetTry();
    }

    internal string TryStatusForTests => _tryStatus.Text;
    internal string TryByClickForTests => _tryByClick.Text;

    /// <summary>The dictation of „Ausprobieren“ is done (Mac OnboardingTryItPanel: „Es funktioniert“).</summary>
    public void ShowTryResult(string text)
    {
        if (IsDisposed) return;
        SetTryListening(false);
        _tryText.Text = text.Length > 0 ? text.ReplaceLineEndings("\r\n") : "(keine Sprache erkannt)";
        SetStatus(_tryStatus, text.Length > 0 ? "✓ Es funktioniert. Der Text liegt auch in der Zwischenablage." : "Nichts verstanden. Versuch es noch einmal.",
            text.Length > 0 ? Tone.Good : Tone.Caution);
    }

    // ---------------- Fertig ----------------

    private void FillDone()
    {
        bool ready = TranscriptionReady;
        _doneIcon.Text = ((char)(ready ? 0xE930 : 0xE7BA)).ToString(); // Segoe Fluent Icons: Completed / Warning
        _doneIcon.Tone = ready ? Tone.Good : Tone.Caution;
        _doneTitle.Text = ready ? "Alles bereit" : "Fast fertig";
        // Mac menuBarHint: always say where the app lives, then what is still missing.
        const string where = "WhisperShortcut sitzt unten rechts im Infobereich (oft hinter dem Pfeil ^).";
        bool dictationOnly = _settings.DictationOnlyMode;
        _doneHint.Text = ready
            ? where + " Ein Rechtsklick auf das Symbol zeigt das Menü."
            : dictationOnly ? where + " Der Download ist noch nicht fertig. Das Diktieren funktioniert, sobald er fertig ist."
            : where + " Fürs Diktat fehlt noch ein Schlüssel oder das Offline-Modell: Nach „Fertig“ öffnen sich die Einstellungen auf „Konten“.";
        _doneGlossary.Visible = dictationOnly;
        // Mac: the Nur-Diktat tour has no usage card. Offline Mode: the switch shows off and cannot be used.
        _usageCard.Visible = !dictationOnly;
        bool offline = _settings.OfflineMode;
        _syncingUsage = true;
        _usageToggle.Checked = !offline && _settings.SaveUsageData;
        _syncingUsage = false;
        _usageToggle.Enabled = !offline;
        _usageText.Text = offline ? Core.UsageDataCopy.PausedOffline : Core.UsageDataCopy.TourText;
        _usageHint.Visible = !offline;
        _doneHint.Tone = ready ? Tone.Secondary : Tone.Caution;

        _shortcutList.SuspendLayout();
        _shortcutList.Controls.Clear();
        _shortcutList.RowStyles.Clear();
        void Add(string key, string name, string detail, bool needsModel = false, bool badge = true)
        {
            var row = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0, 4, 0, 4) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(new KeyCap(key) { Anchor = AnchorStyles.Left | AnchorStyles.Top }, 0, 0);
            var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            text.Controls.Add(new ThemedLabel { Text = name, Font = Theme.Strong, AutoSize = true, Margin = new Padding(0) });
            text.Controls.Add(new ThemedLabel { Text = detail, Font = Theme.Small, Tone = Tone.Secondary, AutoSize = true,
                MaximumSize = new Size(ContentWidth - 2 * 16 - 160 - 120, 0), Margin = new Padding(0, 2, 0, 0) });
            row.Controls.Add(text, 1, 0);
            // Mac statusBadge: „Bereit“, or „Braucht ein Modell“ on Diktieren while nothing can transcribe. Windows asks for
            // no permissions, so there is no red badge.
            if (badge)
            {
                bool missing = needsModel && !ready;
                row.Controls.Add(new ThemedLabel
                {
                    Text = missing ? "⚠ Braucht ein Modell" : "✓ Bereit", Tone = missing ? Tone.Caution : Tone.Good, Font = Theme.Small,
                    AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(12, 2, 0, 0),
                }, 2, 0);
            }
            _shortcutList.Controls.Add(row);
        }
        static string Show(string key) => Hotkey.Display(key);
        if (_settings.ActiveKey(Core.HotkeyAction.Dictate).Length > 0)
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.Dictate)), "Diktieren", "drücken und lossprechen, deine Worte werden zu Text", needsModel: true);
        if (_settings.RightCtrlDictation)
            Add("Rechte Strg", "Diktieren", "einmal drücken startet, noch einmal beendet das Diktat", needsModel: true);
        if (_settings.CapsLockDictation)
            Add("Feststelltaste", "Diktieren", "einmal drücken startet, noch einmal beendet das Diktat", needsModel: true);
        if (_settings.ActiveKey(Core.HotkeyAction.Prompt).Length > 0 && Core.DictationOnly.RegistersShortcut(Core.HotkeyAction.Prompt, dictationOnly))
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.Prompt)), "Dictate Prompt", "Text markieren, eine Anweisung sprechen, die Auswahl wird an Ort und Stelle umgeschrieben");
        if (_settings.ActiveKey(Core.HotkeyAction.Screenshot).Length > 0 && Core.DictationOnly.RegistersShortcut(Core.HotkeyAction.Screenshot, dictationOnly))
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.Screenshot)), "Bildschirmfoto", "einen Bereich wählen, das Bild geht mit der nächsten Anweisung mit");
        // Mac WelcomeSteps: Chat and Vorlesen follow Bildschirmfoto.
        if (_settings.ActiveKey(Core.HotkeyAction.Chat).Length > 0 && Core.DictationOnly.RegistersShortcut(Core.HotkeyAction.Chat, dictationOnly))
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.Chat)), "Chat", "ein vollständiges Chatfenster, mit Bildschirmfotos und Dateien");
        if (_settings.ActiveKey(Core.HotkeyAction.ReadAloud).Length > 0 && Core.DictationOnly.RegistersShortcut(Core.HotkeyAction.ReadAloud, dictationOnly))
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.ReadAloud)), "Vorlesen", "Text irgendwo markieren und vorlesen lassen");
        if (_settings.ActiveKey(Core.HotkeyAction.LiveDictate).Length > 0)
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.LiveDictate)), "Live diktieren", "der Text erscheint nach jeder Pause am Cursor", needsModel: true);
        if (_settings.ActiveKey(Core.HotkeyAction.Glossary).Length > 0)
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.Glossary)), "Auswahl zum Glossar hinzufügen", "ein Wort markieren, damit es künftig richtig geschrieben wird");
        if (_settings.ActiveKey(Core.HotkeyAction.OpenSettings).Length > 0)
            Add(Show(_settings.ActiveKey(Core.HotkeyAction.OpenSettings)), "Einstellungen", "öffnet und schließt die Einstellungen");
        Add("Esc", "Abbrechen", "verwirft eine laufende Aufnahme", badge: false);
        _shortcutList.ResumeLayout(true);
        Theme.Apply(_shortcutList);
    }

    // ---------------- Fertig: record other shortcuts (Mac onboardingShortcutRecorder) ----------------

    private ThemedLabel? _keyProblem;

    /// <summary>
    /// „Kürzel“ with fields for Diktieren, Dictate Prompt and Bildschirmfoto (Mac WelcomeDoneStep). The settings window does
    /// not open while the tour runs, so a clash with another program used to wait until after „Fertig“.
    /// </summary>
    private Control ShortcutRecorders()
    {
        var card = new Card { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 14, 0, 4) };
        var block = Block();
        block.Controls.Add(new ThemedLabel { Text = "Kürzel", Font = Theme.Strong, AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
        block.Controls.Add(Wrap("Nimm eine andere Kombination auf, falls eine davon mit einem deiner Programme kollidiert. "
            + "Klick ins Feld und drück die neue Kombination; Entf schaltet ein Kürzel aus.", 2 * 16, small: true));
        foreach (var (action, label) in new[]
        {
            (Core.HotkeyAction.Dictate, "Diktieren:"),
            (Core.HotkeyAction.Prompt, "Dictate Prompt:"),
            (Core.HotkeyAction.Screenshot, "Bildschirmfoto:"),
        })
        {
            var box = new HotkeyBox(_settings.ActiveKey(action), allowEmpty: true) { Width = 200, AccessibleName = "Tastenkürzel " + label.TrimEnd(':') };
            box.ValueChanged += () => StoreRecordedKey(action, box);
            var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0, 8, 0, 0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(new ThemedLabel { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            row.Controls.Add(new FieldFrame(box) { Width = 200, Dock = DockStyle.None, Anchor = AnchorStyles.Left }, 1, 0);
            block.Controls.Add(row);
        }
        _keyProblem = new ThemedLabel { AutoSize = true, Tone = Tone.Bad, Font = Theme.Small, Margin = new Padding(0, 8, 0, 0), Visible = false,
            MaximumSize = new Size(ContentWidth - 2 * 16, 0) };
        block.Controls.Add(_keyProblem);
        card.AddRow(block);
        return card;
    }

    /// <summary>Takes a recorded combination over unless it clashes (same check and wording as the settings window).</summary>
    private void StoreRecordedKey(Core.HotkeyAction action, HotkeyBox box)
    {
        var slot = Core.HotkeySlots.Of(action);
        var conflict = Core.HotkeySlots.Check(_settings, new Core.HotkeyOverrides(s => s.Action == action ? box.Value : null));
        _keyProblem!.Text = conflict is { } c ? SettingsForm.KeyProblemText(c) : "";
        _keyProblem.Visible = conflict != null;
        if (conflict != null) return;
        var snapshot = _settings.Capture();
        SettingsForm.StoreKey(_settings, slot, box.Value);
        if (!_settings.TrySave(out var error))
        {
            _settings.Restore(snapshot);
            MessageBox.Show(this, error ?? Core.UserCopy.TechnicalFallback("Die Einstellungen konnten nicht gespeichert werden.", null),
                Core.AppIdentity.Current.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Core.Log.Info($"Welcome: shortcut for {action} changed");
        Saved?.Invoke();
        FillDone(); // the list above shows the new combination
    }

    // ---------------- layout helpers ----------------

    private static TableLayoutPanel NewPage()
    {
        var page = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.ControlAdded += (_, _) => page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return page;
    }

    private static TableLayoutPanel Block()
    {
        var block = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16, 12, 16, 12), Margin = new Padding(0),
        };
        block.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        block.ControlAdded += (_, _) => block.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return block;
    }

    /// <summary>A label on the left, a control on the right.</summary>
    private static TableLayoutPanel Row(Control left, Control right)
    {
        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        left.Anchor = AnchorStyles.Left;
        right.Anchor = AnchorStyles.Right;
        right.Margin = new Padding(16, 0, 0, 0);
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(right, 1, 0);
        return row;
    }

    /// <summary>Icon, title and one line of subtitle at the top of a step (Mac WelcomeStepHeader). Tag = the subtitle label.</summary>
    private Control Header(string icon, string title, string subtitle)
    {
        var header = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.Controls.Add(new ThemedLabel { Text = icon, Font = HeaderIconFont, Tone = Tone.Accent, AutoSize = true, Margin = new Padding(0, 4, 14, 0) }, 0, 0);
        var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        text.Controls.Add(new ThemedLabel { Text = title, Font = Theme.Section, AutoSize = true, Margin = new Padding(0) });
        var sub = Wrap(subtitle, 60, top: 4);
        sub.Tone = Tone.Secondary;
        text.Controls.Add(sub);
        header.Controls.Add(text, 1, 0);
        header.Tag = sub;
        return header;
    }

    private static Control Centered(Control c, int top = 0)
    {
        c.Anchor = AnchorStyles.None;
        if (top > 0) c.Margin = new Padding(c.Margin.Left, top, c.Margin.Right, c.Margin.Bottom);
        return c;
    }

    /// <summary>A wrapping label; its width follows the window (<see cref="FitWraps"/>) minus <paramref name="inset"/>.</summary>
    private ThemedLabel Wrap(string text, int inset, bool small = false, int top = 0)
    {
        var label = new ThemedLabel
        {
            // UseMnemonic off: „Datenschutz & Berechtigungen“ lost its "&" as an access-key marker.
            Text = text, AutoSize = true, UseMnemonic = false, Font = small ? Theme.Small : Theme.Body, Tone = small ? Tone.Secondary : Tone.Primary,
            Margin = new Padding(0, top, 0, 0), MaximumSize = new Size(ContentWidth - inset, 0),
        };
        _wraps.Add((label, inset));
        return label;
    }

    private int _wrapWidth;

    private void FitWraps()
    {
        int width = _host.ClientSize.Width - _host.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth;
        // Resize also fires for height changes and while the user drags the frame: only a new width re-wraps.
        if (width <= 100 || width == _wrapWidth) return;
        _wrapWidth = width;
        // Batched: each new MaximumSize otherwise re-lays out the nested auto-size tables of every page.
        LayoutBatch.Run(_host, () =>
        {
            foreach (var (label, inset) in _wraps) label.MaximumSize = new Size(Math.Max(120, width - LogicalToDeviceUnits(inset)), 0);
        });
    }

    private static void SetStatus(ThemedLabel label, string text, Tone tone)
    {
        label.Text = text;
        label.Tone = tone;
    }

    private static void OpenUri(string uri)
    {
        if (uri.StartsWith("ms-settings:", StringComparison.Ordinal)) Shell.OpenSystemSettings(uri);
        else Shell.OpenBrowser(uri);
    }

    /// <summary>"670 MB", "1,2 GB" (German decimal comma).</summary>
    private static string FormatBytes(long bytes)
    {
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        return bytes >= 1e9 ? (bytes / 1e9).ToString("0.0", de) + " GB" : (bytes / 1e6).ToString("0", de) + " MB";
    }

    // ---------------- small controls ----------------

    /// <summary>The hairline above the footer.</summary>
    private sealed class Line : Control
    {
        public Line() { Dock = DockStyle.Fill; Margin = new Padding(0); }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public override Color BackColor { get => Theme.Divider; set { } }
    }

    /// <summary>One dot per step, filled up to the current one (Mac stepIndicator).</summary>
    private sealed class StepDots : Control
    {
        private int _current;
        private int _count = Core.WelcomeTour.Steps.Count;

        public StepDots()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(_count * 13, 10);
            AccessibleRole = AccessibleRole.ProgressBar;
        }

        /// <summary>How many dots: the length of the chosen path.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Count
        {
            get => _count;
            set
            {
                if (_count == value) return;
                _count = value;
                Size = IsHandleCreated ? new Size(LogicalToDeviceUnits(value * 13), LogicalToDeviceUnits(10)) : new Size(value * 13, 10);
                AccessibleName = $"Schritt {_current + 1} von {_count}";
                Invalidate();
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Current
        {
            get => _current;
            set
            {
                _current = value;
                AccessibleName = $"Schritt {value + 1} von {_count}";
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Window);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = LogicalToDeviceUnits(7), step = LogicalToDeviceUnits(13);
            for (int i = 0; i < _count; i++)
            {
                using var brush = new SolidBrush(i <= _current ? Theme.Accent : Theme.Track);
                g.FillEllipse(brush, i * step, (Height - d) / 2, d, d);
            }
        }
    }

    /// <summary>A key combination as a small rounded cap (Fertig: the shortcut list).</summary>
    private sealed class KeyCap : Label
    {
        public KeyCap(string text)
        {
            Text = text;
            AutoSize = true;
            Font = Theme.Small;
            Padding = new Padding(8, 3, 8, 3);
            Margin = new Padding(0, 2, 12, 0);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), LogicalToDeviceUnits(4)))
            {
                using var fill = new SolidBrush(Theme.Button);
                using var pen = new Pen(Theme.ButtonBorder);
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>
    /// One of the two answers to "Wie soll das Diktat laufen?" (Mac choiceCard): icon, title, tagline, three facts, and a
    /// ring that fills when chosen. Click, Space or Enter picks it; screen readers see a radio button.
    /// </summary>
    private sealed class ChoiceCard : Control
    {
        private readonly string _icon, _title, _tagline;
        private readonly string[] _facts;
        private bool _selected, _hover;

        public event Action? Picked;

        public ChoiceCard(string icon, string title, string tagline, string[] facts, int height = 150)
        {
            _icon = icon;
            _title = title;
            _tagline = tagline;
            _facts = facts;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Height = height;
            Anchor = AnchorStyles.Left | AnchorStyles.Right;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.RadioButton;
            AccessibleName = title;
            AccessibleDescription = (tagline.Length > 0 ? tagline + ". " : "") + string.Join(". ", facts);
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
                Invalidate();
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new CardAccessible(this);

        private sealed class CardAccessible(ChoiceCard owner) : ControlAccessibleObject(owner)
        {
            public override AccessibleStates State =>
                base.State | AccessibleStates.Focusable | (owner.Selected ? AccessibleStates.Checked : AccessibleStates.None);

            public override string DefaultAction => "Auswählen";

            public override void DoDefaultAction() => owner.Picked?.Invoke();
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Focus();
            Picked?.Invoke();
        }

        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Space || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is Keys.Space)
            {
                Picked?.Invoke();
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Window);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float lw = _selected ? LogicalToDeviceUnits(2) : 1;
            var r = new RectangleF(lw / 2 + 0.5f, lw / 2 + 0.5f, Width - lw - 1.5f, Height - lw - 1.5f);
            using (var path = Theme.Rounded(r, LogicalToDeviceUnits(8)))
            {
                using var fill = new SolidBrush(_selected ? Theme.ItemSelected : _hover ? Theme.ButtonHover : Theme.Card);
                using var pen = new Pen(_selected ? Theme.Accent : Theme.CardBorder, lw);
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            if (Focused && ShowFocusCues)
            {
                using var ring = new Pen(Theme.Text, LogicalToDeviceUnits(2)) { DashStyle = DashStyle.Dot };
                using var path = Theme.Rounded(RectangleF.Inflate(r, -LogicalToDeviceUnits(4), -LogicalToDeviceUnits(4)), LogicalToDeviceUnits(6));
                g.DrawPath(ring, path);
            }

            int pad = LogicalToDeviceUnits(14);
            using var iconFont = new Font(Theme.Icons.FontFamily, 18f);
            TextRenderer.DrawText(g, _icon, iconFont, new Point(pad, pad + LogicalToDeviceUnits(2)), Theme.Accent, TextFormatFlags.NoPadding);
            int textX = pad + LogicalToDeviceUnits(36);
            TextRenderer.DrawText(g, _title, Theme.Strong, new Point(textX, pad), Theme.Text, TextFormatFlags.NoPadding);
            if (_tagline.Length > 0)
                TextRenderer.DrawText(g, _tagline, Theme.Small, new Point(textX, pad + LogicalToDeviceUnits(20)), Theme.Secondary, TextFormatFlags.NoPadding);

            // The ring on the right, filled when chosen.
            float d = LogicalToDeviceUnits(18);
            var circle = new RectangleF(Width - pad - d, pad + LogicalToDeviceUnits(2), d, d);
            if (_selected)
            {
                using var fill = new SolidBrush(Theme.Accent);
                g.FillEllipse(fill, circle);
                using var tick = new Pen(Theme.AccentText, LogicalToDeviceUnits(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                float cx = circle.X + d / 2, cy = circle.Y + d / 2, k = d / 18f;
                g.DrawLines(tick, new[] { new PointF(cx - 4 * k, cy), new PointF(cx - 1 * k, cy + 3 * k), new PointF(cx + 4.5f * k, cy - 3 * k) });
            }
            else
            {
                using var pen = new Pen(Theme.Secondary, 1.2f);
                g.DrawEllipse(pen, circle);
            }

            int y = pad + LogicalToDeviceUnits(_tagline.Length == 0 ? 36 : 50);
            foreach (var fact in _facts)
            {
                var flags = TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
                var size = TextRenderer.MeasureText(g, "•  " + fact, Theme.Small, new Size(Width - 2 * pad, int.MaxValue), flags);
                TextRenderer.DrawText(g, "•  " + fact, Theme.Small, new Rectangle(pad, y, Width - 2 * pad, size.Height), Theme.Secondary, flags);
                y += size.Height + LogicalToDeviceUnits(4);
            }
        }
    }
}
