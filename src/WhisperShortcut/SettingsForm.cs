using System.Diagnostics;
using static WhisperShortcut.NativeMethods;

namespace WhisperShortcut;

/// <summary>
/// Settings window in the style of the Windows 11 settings, pages and order as in the macOS app (SettingsTab):
/// Allgemein, Konten, Diktieren, Dictate Prompt, Vorlagen, Bildschirmfoto, Claude & KI-Apps, Datenschutz & Berechtigungen, Über; the page on the right as
/// rounded cards; every edit applies by itself (no Speichern, like the Mac). Light or dark follows Windows. German UI.
/// </summary>
internal sealed partial class SettingsForm : FastShowForm, IHotkeyRecordingHost
{
    private readonly Core.Settings _settings;
    private readonly OfflineEngine _offline;
    private readonly Core.GeminiClient _gemini;
    private readonly Core.OpenAiClient _openAi;
    private readonly OptionButton _onlineMode;
    private readonly OptionButton _offlineMode;
    private readonly Core.UsageLog? _usage;
    private readonly ToggleSwitch _saveUsageData;
    private Card _usageCard = null!;
    private Control _usagePausedRow = null!;
    private ThemedLabel _usageStatus = null!;
    private readonly ModelRow _speechRow;
    private readonly ModelRow _llmRow;
    private readonly FluentCombo _llmChoice;
    private readonly ThemedLabel _offlineState;
    private readonly KeyField _geminiKey;
    private readonly KeyField _openAiKey;
    private readonly ModelStepControls _dictateStep, _promptStep;
    private readonly Control[] _engineOnly;
    private readonly Card _dictateGeminiCard, _dictateOpenAiCard, _promptGeminiCard, _promptOpenAiCard;
    private readonly FluentCombo _punctuation;
    /// <summary>Diktieren → Modus (Mac Dictate → Mode): what the Diktieren shortcut and right Ctrl start.</summary>
    private readonly FluentCombo _dictateMode;
    private readonly ThemedLabel _dictateModeText;
    /// <summary>The orange note under Modus when Live is chosen but cannot start, with its one-click fix.</summary>
    private readonly TableLayoutPanel _liveWarning;
    private readonly Label _liveWarningText;
    /// <summary>Diktieren → System-Prompt: says the chosen Gemini model ignores prompt and glossary (audio-only 3.5 Transcribe).</summary>
    private readonly FluentButton _useParakeet;
    // Diktieren → Sprache (OpenAI only) and Erweitert → Genauigkeit (Gemini only), like the Mac.
    private readonly FluentCombo _language, _temperature, _thinking;
    /// <summary>Diktieren → Satzzeichen: only offline speech recognition writes spoken marks out as words.</summary>
    private readonly Control[] _punctuationOnly;
    // Diktieren → Sprache: only the OpenAI API takes a language (Mac: hidden for Gemini).
    private readonly Control[] _languageOnly;
    // Diktieren → Erweitert (Genauigkeit): temperature and thinking exist only for Gemini (Mac tuningSection).
    private readonly (LinkLabel Toggle, Control[] Items) _dictateAdvanced;
    // Diktieren → Erweitert → Diktat bereinigen (Mac cleanupSection): only with cloud speech, the model comes from the same provider.
    private readonly ToggleSwitch _dictateCleanup;
    private readonly Card _cleanupCard;
    private readonly Control _cleanupModelRow;
    private readonly ThemedLabel _cleanupModel;
    private readonly Control[] _cleanupOnly, _tuningOnly;
    private readonly FluentCombo _mic;
    private readonly FluentButton _micTest;
    private readonly Bar _micMeter;
    private readonly HotkeyBox _dictateKey;
    private readonly HotkeyBox _promptKey;
    private readonly LinkLabel _promptGlossaryLink;
    private readonly HotkeyBox _glossaryKey;
    // Diktieren: glossary and system prompt, ordered by whether the speech model reads the prompt (UpdateEngineSections).
    private readonly Control[] _glossaryGroup, _promptGroup;
    private readonly LinkLabel _dictatePromptToggle;
    private readonly ThemedLabel _dictatePromptIgnored;
    private bool _dictatePromptOpen;
    private readonly HotkeyBox _settingsKey;
    private readonly ToggleSwitch _rightCtrl;
    private readonly ToggleSwitch _capsLock;
    private readonly PromptEditor _dictatePrompt;
    private readonly PromptEditor _promptPrompt;
    private readonly ToggleSwitch _autoStart;
    private readonly ToggleSwitch _autoPaste;
    private readonly FluentCombo _afterPaste;
    private FluentCombo _updateChannel = null!;
    private readonly ToggleSwitch _sounds;
    private ThemedLabel _updateStatus = null!;
    private FluentButton _updateButton = null!;
    private readonly UpdateService _updates;
    private ToggleSwitch _autoUpdate = null!;
    private readonly TextBox _glossary;
    private readonly ThemedLabel _glossaryCount;
    private readonly TextBox _template;
    // Dictate Prompt → Schnellanweisungen: one text box per row, rows added and removed like on the Mac (QuickPromptsSection).
    private readonly List<TextBox> _quick = new();
    private TableLayoutPanel _quickRows = null!;
    private FluentButton _quickAdd = null!;
    // Vorlagen page: a working copy of the templates, written to the settings only on Save.
    private readonly List<Core.DictationTemplate> _templates;
    private readonly HotkeyBox _templateKey;
    private readonly ToggleSwitch _sendScreenshots;
    private readonly HotkeyBox _screenshotKey;
    private readonly HotkeyBox _liveKey;
    private readonly Label _screenshotOff;
    private readonly FluentCombo _templateChoice;
    private readonly FluentButton _templateRemove;
    private readonly Card _templateEditor;
    private readonly Label _templateEmpty;
    private readonly Card _templateKeyCard;
    private readonly Label _templateSelectionHint;
    private readonly FieldFrame _templateFormatFrame;
    private readonly TextBox _templateName;
    private readonly TextBox _templateInstructions;
    private readonly HotkeyBox _templateOwnKey;
    private readonly ThemedLabel _templateState;
    // Set while the editor fields are filled from a template, so their change events do not write back.
    private bool _loadingTemplate;
    private readonly ContextMenuStrip _sampleMenu, _starterMenu;
    private readonly Core.PromptHistory _history;
    private readonly HistoryLink _dictateHistory, _promptHistory, _templateHistory;
    private readonly ThemedLabel _dirty;
    private readonly List<(Label Label, int Inset)> _wraps = new();
    private readonly List<Control> _building = new();
    private readonly List<NavItem> _nav = new();
    // "Nur Diktat": the navigation as built (page, section header on the first item of a section, item); LayoutNav places what is shown.
    private readonly List<(Core.SettingsNavPage Page, ThemedLabel? Header, NavItem Item)> _navRows = new();
    private IReadOnlySet<Core.SettingsNavPage> _navShown = new HashSet<Core.SettingsNavPage>();
    private ToggleSwitch _dictationOnly = null!;
    private Card _dictationOnlyCard = null!;
    private TableLayoutPanel _dictationOnlyNoteRow = null!;
    private ThemedLabel _dictationOnlyNote = null!;
    private bool _syncingDictationOnly;
    private readonly Func<bool, Core.DictationOnlySwitchOutcome>? _setDictationOnly;
    private readonly List<(Card Card, Control Row)> _dictationOnlyKeyRows = new();
    // Allgemein: keys without a combination, folded behind „Weitere Tastenkürzel“ (Mac KeyboardShortcutsSection).
    private LinkLabel _moreKeysToggle = null!;
    private Card _moreKeysCard = null!;
    private bool _moreKeysOutsideDictationOnly;
    private readonly List<Control> _dictationOnlyHidden = new();
    private readonly Dictionary<string, Control> _pages = new();
    private readonly Panel _pageHost;
    private readonly System.Windows.Forms.Timer _meterTimer = new() { Interval = 50 };
    // Applies edits once they held still (see the constructor); runs only while the window is visible.
    private readonly System.Windows.Forms.Timer _applyTimer = new() { Interval = 150 };

    /// <summary>For the UI tests: whether the window does background work (edit check, AI-app clock).</summary>
    internal bool TimersRunningForTests => _applyTimer.Enabled || _mcpClock.Enabled;
    private LevelProbe? _probe;
    // Every user-changeable value is one binding (SettingsForm.Bindings.cs); the window is loaded once the baselines are taken.
    private readonly List<IBinding> _bindings = new();
    private bool _loaded;
    // A save left bindings edited (a shortcut was refused, writing failed): not tried again until something is edited.
    private bool _holdSave;
    // Set by TrySave for the shortcut bindings' gate: every shortcut valid.
    private bool _keysOk;
    // "✓ Gespeichert" stays in the status line until then (Environment.TickCount64).
    private long _savedHintUntil;
    // Mac: every edit applies on its own. A changed state is written once it held still this long (keys: 500 ms).
    private const int ApplyDelayMs = 500;
    private long _pendingSince;
    // Why the shortcuts were not taken over (invalid or taken twice); the rest of the edits still apply.
    private string? _keyProblem;
    private string? _lastSaveError;
    // The prompt texts when the window opened: replaced versions go into „Frühere Fassungen“ once, on close.
    private Core.PromptTexts _openedPrompts;

    /// <summary>Raised after the settings were written; the window stays open.</summary>
    public event Action? Saved;

    /// <summary>„Einführung öffnen …“ was clicked (Allgemein → Einführung). The tray opens the tour, which closes this window.</summary>
    public event Action? WelcomeRequested;

    private bool _discard;

    public const string General = "Allgemein", AccountsPage = "Konten", DictatePage = "Diktieren", PromptPage = "Dictate Prompt",
        TemplatesPage = "Vorlagen", ScreenshotPage = "Bildschirmfoto", PrivacyPage = "Datenschutz & Berechtigungen", InfoPage = "Über";

    // Segoe Fluent Icons (Windows 11) / Segoe MDL2 Assets (Windows 10) glyphs for the navigation.
    // Grouped under section headers as on the Mac (#381, SettingsTab.section): the order is the Mac's
    // section order, and SettingsTab.allCases order inside each section.
    private static readonly (string Name, string Icon, string Section, Core.SettingsNavPage Nav)[] Pages =
    {
        (General, "\uE713", "Allgemein", Core.SettingsNavPage.General), (AccountsPage, "\uE8D7", "Allgemein", Core.SettingsNavPage.Accounts),
        (PrivacyPage, "\uEA18", "Allgemein", Core.SettingsNavPage.Privacy),
        (DictatePage, "\uE720", "Diktat", Core.SettingsNavPage.Dictate), (PromptPage, "\uE70F", "Diktat", Core.SettingsNavPage.DictatePrompt),
        (TemplatesPage, "\uE8A5", "Diktat", Core.SettingsNavPage.Templates), (ReadAloudPage, "\uE767", "Diktat", Core.SettingsNavPage.ReadAloud),
        (ChatPage, "\uE8BD", "Chat & Meetings", Core.SettingsNavPage.Chat), (MeetingsPage, "\uE7C8", "Chat & Meetings", Core.SettingsNavPage.Meetings),
        (ScreenshotPage, "\uE722", "Mehr", Core.SettingsNavPage.Screenshot), (AiAppsPage, "\uE8F2", "Mehr", Core.SettingsNavPage.AiApps),
        (InfoPage, "\uE946", "Mehr", Core.SettingsNavPage.Info),
    };

    // Inset (96 dpi) of a description inside a card row with a control of this width on the right.
    private const int RowPadding = 16, RowGap = 24;
    private const int KeyWidth = 200, ComboWidth = 300, ToggleWidth = 88, ButtonWidth = 120;

    public SettingsForm(Core.Settings settings, OfflineEngine offline, Core.GeminiClient gemini, Core.OpenAiClient openAi, UpdateService updates, McpService? mcp = null,
        Func<bool, Core.DictationOnlySwitchOutcome>? setDictationOnly = null,
        Core.UsageLog? usage = null)
    {
        _settings = settings;
        _history = Core.PromptHistory.Load(Core.PromptHistory.PathFor(settings));
        _usage = usage;
        _setDictationOnly = setDictationOnly;
        _updates = updates;
        _offline = offline;
        _gemini = gemini;
        _openAi = openAi;

        // Designer pattern: all sizes below are written for 96 dpi and scaled once on ResumeLayout,
        // so 125/150/200 % get the same layout instead of big text in a small window.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = $"{Core.AppIdentity.Current.DisplayName} – Einstellungen";
        AccessibleDescription = Core.UserCopy.SettingsAccessibleDescription;
        Font = Theme.Body;
        StartPosition = FormStartPosition.Manual; // centered in Load, after the size is known
        ClientSize = new Size(1100, 780); // Mac: 1100×800 preferred, fitted to the work area in Load
        MinimumSize = new Size(760, 520);
        MaximizeBox = true; // resizable window: the maximize button must work (Mac: full screen is available)
        ShowInTaskbar = true;
        Icon = TrayIcons.App;

        // Pages and their order as in the macOS settings (SettingsTab): every page exists before the controls go onto it,
        // so each block below adds to the page where the Mac shows it.
        var general = NewPage(General, null);
        var accounts = NewPage(AccountsPage, "Verbinde mindestens einen Anbieter. Diktieren und Dictate Prompt wählen dann ein Modell "
            + "der hier verbundenen Anbieter. Offline-Modelle brauchen nichts davon.");
        // Diktieren and Dictate Prompt: no page intro (Mac); the steps are in „So geht's“ at the end of each page.
        var dictate = NewPage(DictatePage, null);
        var prompt = NewPage(PromptPage, null);
        var templatesPage = NewPage(TemplatesPage, null);
        var screenshotPage = NewPage(ScreenshotPage, null);
        var privacy = NewPage(PrivacyPage, "Worauf WhisperShortcut hier zugreifen kann, ob etwas diesen PC verlassen darf und was mit deinen Daten passiert.");

        // ================= page: Allgemein =================
        // --- "Nur Diktat" (Mac GeneralSettingsTab: the first card). Not a binding: it refuses while busy and restores on off. ---
        _dictationOnly = new ToggleSwitch { Checked = settings.DictationOnlyMode, AccessibleName = Core.DictationOnly.Label };
        var dictationOnlyCard = _dictationOnlyCard = new Card { Margin = new Padding(0, 6, 0, 4) };
        dictationOnlyCard.AddRow(SettingRow(Core.DictationOnly.Label,
            "Zeigt nur das Diktieren. Chat, Meetings, KI-Umschreiben und die übrigen Funktionen werden ausgeblendet. "
            + "Es wird nichts gelöscht. Wenn du es ausschaltest, sind deine Tastenkürzel und Einstellungen wieder da.",
            _dictationOnly, ToggleWidth, out _));
        _dictationOnlyNoteRow = Block();
        _dictationOnlyNote = new ThemedLabel { AutoSize = true, Margin = new Padding(0) };
        Fit(_dictationOnlyNote, 2 * RowPadding);
        _dictationOnlyNoteRow.Controls.Add(_dictationOnlyNote);
        dictationOnlyCard.AddRow(_dictationOnlyNoteRow);
        dictationOnlyCard.SetRowVisible(_dictationOnlyNoteRow, false);
        general.Controls.Add(dictationOnlyCard);
        _dictationOnly.CheckedChanged += (_, _) =>
        {
            if (_syncingDictationOnly || _dictationOnly.Checked == _settings.DictationOnlyMode) return;
            bool on = _dictationOnly.Checked;
            var outcome = _setDictationOnly?.Invoke(on) ?? Core.DictationOnlySettingsSwitch.Change(_settings, on, busy: false);
            if (outcome == Core.DictationOnlySwitchOutcome.RefusedWhileBusy)
            {
                _syncingDictationOnly = true;
                _dictationOnly.Checked = !on;
                _syncingDictationOnly = false;
                ShowDictationOnlyNote(Core.DictationOnly.RefusedMessage, Tone.Caution);
                return;
            }
            ShowDictationOnlyNote(!on && _settings.OfflineMode
                ? "Der Offline-Modus bleibt an. Du kannst ihn unter Datenschutz & Berechtigungen ausschalten." : null, Tone.Secondary);
            ApplyDictationOnly();
        };

        // --- Einführung: after „Nur Diktat“, like the Mac's WelcomeTourSection (besides the tray's „Einführung …“) ---
        general.Controls.Add(Section("Einführung", subtitle: "Die Einrichtung noch einmal durchgehen: wie das Diktat läuft, "
            + "Berechtigungen und ein erster Versuch. Deine Einstellungen bleiben, wie sie sind."));
        var tourButton = new FluentButton("Einführung öffnen …")
        {
            MinimumSize = new Size(ButtonWidth, 32), AutoSize = true, Anchor = AnchorStyles.Left, AccessibleName = "Einführung öffnen",
            Margin = new Padding(0, 2, 0, 0),
        };
        tourButton.Click += (_, _) => WelcomeRequested?.Invoke();
        general.Controls.Add(tourButton);

        // --- shortcuts: all in one list, like the Mac's General → Keyboard Shortcuts ---
        general.Controls.Add(Section("Tastenkürzel"));
        general.Controls.Add(Wrap("Globale Tastenkürzel – sie funktionieren in jeder App. Einmal drücken zum Starten, noch einmal zum Beenden. "
            + "Ins Feld klicken und die neue Kombination drücken, z. B. Alt+1; Entf entfernt ein Kürzel. Solange dieses Fenster vorne "
            + "ist, sind die Kürzel aus.", 0));
        _dictateKey = KeyBox(Core.HotkeyAction.Dictate);
        _promptKey = KeyBox(Core.HotkeyAction.Prompt);
        _screenshotKey = KeyBox(Core.HotkeyAction.Screenshot);
        // Empty = off (Mac: Add to Glossary ships disabled); the stored key stays as the suggestion.
        _glossaryKey = KeyBox(Core.HotkeyAction.Glossary);
        // Live diktieren (macOS Dictate Live): off until the user picks a key (Mac: shortcut ships disabled).
        _liveKey = KeyBox(Core.HotkeyAction.LiveDictate);
        _settingsKey = KeyBox(Core.HotkeyAction.OpenSettings);
        // Mac: „Also dictate with 🌐 Fn“. Windows has no Fn key; the right Ctrl takes its place (same toggle rules).
        // Mac #511: it sits right under Diktieren, the shortcut it is an alternative to.
        _rightCtrl = new ToggleSwitch { Checked = settings.RightCtrlDictation, AccessibleName = "Auch mit der rechten Strg-Taste diktieren" };
        // Windows-only addition (no Mac counterpart): the Fn key never reaches Windows, so Caps Lock is a second stand-in.
        _capsLock = new ToggleSwitch { Checked = settings.CapsLockDictation, AccessibleName = "Auch mit der Feststelltaste diktieren" };
        var keysCard = new Card();
        keysCard.AddRow(KeyRow("Diktieren", null, _dictateKey));
        keysCard.AddRow(SettingRow("Auch mit der rechten Strg-Taste diktieren", "Rechte Strg einmal drücken zum Starten, noch einmal zum "
            + "Stoppen. Zusammen mit einer anderen Taste bleibt sie die normale Strg-Taste.", _rightCtrl, ToggleWidth, out _));
        keysCard.AddRow(SettingRow("Auch mit der Feststelltaste diktieren", "Feststelltaste (Caps Lock) einmal drücken zum Starten, noch einmal zum Stoppen. "
            + "Großschreibung schaltest du dann mit Umschalt+Feststelltaste um.", _capsLock, ToggleWidth, out _));
        // The rows of keys that do not register in "Nur Diktat" hide with it (Mac KeyboardShortcutsSection).
        var promptKeyRow = KeyRow("Dictate Prompt", "Markierten Text per Sprache bearbeiten. Ein Druck während der Verarbeitung bricht ab.", _promptKey);
        var screenshotKeyRow = KeyRow("Bildschirmfoto", "Bereich aufziehen; das Bild landet in der Zwischenablage.", _screenshotKey);
        var readAloudKeyRow = ReadAloudKeyRow(); // SettingsForm.ReadAloud.cs
        var glossaryKeyRow = KeyRow("Ins Glossar", "Das richtig geschriebene Wort irgendwo markieren und das Kürzel drücken.", _glossaryKey);
        var liveKeyRow = KeyRow("Live diktieren", "Der Text erscheint schon beim Sprechen, nach jeder kurzen Pause. Nur mit der "
            + "Spracherkennung auf diesem PC (Parakeet).", _liveKey);
        var chatKeyRow = ChatKeyRow(); // SettingsForm.Chat.cs; Mac order: after Live diktieren, before Einstellungen
        var settingsKeyRow = KeyRow("Einstellungen öffnen", "Öffnet dieses Fenster, ein zweiter Druck schließt es.", _settingsKey);
        // Mac KeyboardShortcutsSection: after Diktieren, the set keys stay in the list; the empty ones sit behind
        // „Weitere Tastenkürzel“, decided once when the window is built (a key set there stays there until next time).
        var moreKeysCard = new Card();
        var others = new (Control Row, HotkeyBox Key)[]
        {
            (promptKeyRow, _promptKey), (screenshotKeyRow, _screenshotKey), (readAloudKeyRow, _readAloudKey),
            (glossaryKeyRow, _glossaryKey), (liveKeyRow, _liveKey), (chatKeyRow, _chatKey), (settingsKeyRow, _settingsKey),
        };
        var dictationOnlyRows = new HashSet<Control> { promptKeyRow, screenshotKeyRow, readAloudKeyRow, chatKeyRow };
        var foldedRows = new List<Control>();
        foreach (var (row, key) in others)
        {
            bool set = Hotkey.TryParse(key.Value, out _);
            var card = set ? keysCard : moreKeysCard;
            card.AddRow(row);
            if (!set) foldedRows.Add(row);
            // The rows of keys that do not register in "Nur Diktat" hide with it, in whichever card they are.
            if (dictationOnlyRows.Contains(row)) _dictationOnlyKeyRows.Add((card, row));
        }
        general.Controls.Add(keysCard);
        _moreKeysToggle = new LinkLabel { Text = "▸ Weitere Tastenkürzel", AutoSize = true, Margin = new Padding(0, 8, 0, 4), AccessibleName = "Weitere Tastenkürzel zeigen" };
        _moreKeysCard = moreKeysCard;
        _moreKeysCard.Visible = false;
        _moreKeysOutsideDictationOnly = foldedRows.Any(r => !dictationOnlyRows.Contains(r));
        _moreKeysToggle.LinkClicked += (_, _) =>
        {
            bool open = !_moreKeysCard.Visible;
            _moreKeysCard.Visible = open;
            _moreKeysToggle.Text = open ? "▾ Weitere Tastenkürzel" : "▸ Weitere Tastenkürzel";
            _moreKeysToggle.AccessibleName = open ? "Weitere Tastenkürzel verbergen" : "Weitere Tastenkürzel zeigen";
            FitHints();
        };
        _moreKeysToggle.Visible = foldedRows.Count > 0;
        general.Controls.Add(_moreKeysToggle);
        general.Controls.Add(_moreKeysCard);

        // --- start ---
        general.Controls.Add(Section("Start", subtitle: "Ob WhisperShortcut mit Windows startet."));
        _autoStart = new ToggleSwitch { Checked = AutoStart.IsEnabled, AccessibleName = "Mit Windows starten" };
        var startCard = new Card();
        startCard.AddRow(SettingRow("Mit Windows starten", "Dann ist WhisperShortcut nach jedem Neustart gleich unten rechts im Infobereich da.",
            _autoStart, ToggleWidth, out _));
        // Windows tucks new tray icons behind the arrow ^; "always show" is a switch on the taskbar page of Windows Settings.
        var pinIcon = new FluentButton("Symbol immer anzeigen …") { MinimumSize = new Size(ButtonWidth + 56, 32), AccessibleName = "Taskleisten-Einstellungen von Windows öffnen" };
        pinIcon.Click += (_, _) => OpenLocal("ms-settings:taskbar");
        startCard.AddRow(SettingRow("Symbol immer anzeigen", "Windows versteckt das Symbol oft hinter dem Pfeil ^. In den Taskleisten-Einstellungen "
            + "unter „Weitere Taskleistensymbole“ WhisperShortcut einschalten, dann bleibt es sichtbar.", pinIcon, ButtonWidth + 56, out _));
        general.Controls.Add(startCard);

        // --- updates (Mac #346: General → Updates, right after Startup; Über holds information only) ---
        AddUpdatesSection(general);

        // --- clipboard (Mac: Auto-paste, After auto-paste) ---
        general.Controls.Add(Section("Zwischenablage", subtitle: "Was passiert, wenn Diktieren oder Dictate Prompt fertig ist. Der Text liegt immer auch in der Zwischenablage."));
        _autoPaste = new ToggleSwitch { Checked = settings.AutoPaste, AccessibleName = "Automatisch einfügen" };
        _afterPaste = new FluentCombo { Width = ComboWidth, AccessibleName = "Zwischenablage nach dem Einfügen" };
        FillChoices(_afterPaste, Core.Choices.AfterPaste, settings.ClipboardAfterPaste);
        var pasteCard = new Card();
        pasteCard.AddRow(SettingRow("Automatisch einfügen", "Der Text erscheint dort, wo der Cursor steht. Aus: Er liegt nur in der "
            + "Zwischenablage und wird mit Strg+V selbst eingefügt.", _autoPaste, ToggleWidth, out _));
        // Mac "After auto-paste": the explanation line follows the chosen option.
        pasteCard.AddRow(SettingRow("Nach dem Einfügen", "", _afterPaste, ComboWidth, out var afterPasteText));
        void DescribeAfterPaste() => afterPasteText.Text = Core.Choices.AfterPaste.Explanation(SelectedAfterPaste);
        _afterPaste.SelectedIndexChanged += (_, _) => DescribeAfterPaste();
        DescribeAfterPaste();
        general.Controls.Add(pasteCard);
        // Without pasting there is nothing to settle afterwards: the text itself stays in the clipboard (Mac: disabled).
        _autoPaste.CheckedChanged += (_, _) => _afterPaste.Enabled = _autoPaste.Checked;
        _afterPaste.Enabled = _autoPaste.Checked;

        // --- Erweitert (Mac: General → Advanced at the end): sounds (Windows only, off like the Mac) and the recording keys ---
        _sounds = new ToggleSwitch { Checked = settings.Sounds, AccessibleName = "Signaltöne" };
        var soundCard = new Card();
        soundCard.AddRow(SettingRow("Signaltöne", "Ein kurzer Ton beim Start und Ende einer Aufnahme und bei Fehlern. "
            + "Aus: Nur das Symbol und die Anzeige am Bildschirm zeigen, was gerade passiert.", _sounds, ToggleWidth, out _));
        var fixedCard = new Card();
        fixedCard.AddRow(SettingRow("Aufnahme verwerfen oder Verarbeitung abbrechen", null, KeyCap("Esc"), ButtonWidth + 40, out _));
        fixedCard.AddRow(SettingRow("Schnellanweisung anwenden (nur bei Dictate Prompt)", null, KeyCap(Core.QuickActionCard.KeyRange), ButtonWidth + 40, out _));
        AddAdvanced(general,
            Section("Töne", first: true), soundCard,
            Section("Während einer Aufnahme", subtitle: "Diese Tasten sind nur belegt, solange die Anzeige unten zu sehen ist. "
                + "Sonst gehören sie wie gewohnt den anderen Programmen."), fixedCard);

        // --- Daten & Zurücksetzen: last on the page, where the Mac (#346) puts destructive actions ---
        AddDataSection(general);

        // ================= page: Konten (Mac Accounts: one section per provider key) =================
        _geminiKey = new KeyField(settings.ApiKey ?? "", (k, ct) => _gemini.CheckKeyAsync(k, ct), GeminiKeyMessage, k => SaveCheckedKey(k, Core.CloudProviders.Gemini));
        AddKeyCard(accounts, _geminiKey, "Google-API-Schlüssel", "Für Gemini: Diktieren und Dictate Prompt. Bitte einen Schlüssel aus einem "
            + "Google-Projekt mit Abrechnung verwenden: Im kostenlosen Kontingent darf Google die Aufnahmen zum Training nutzen.",
            "AIza…", ("Schlüssel in Google AI Studio erstellen", Core.CloudProviders.Gemini.KeyUrl),
            ("Limits einstellen unter console.cloud.google.com/…/quotas", "https://console.cloud.google.com/apis/api/generativelanguage.googleapis.com/quotas"));
        _openAiKey = new KeyField(settings.OpenAiKey ?? "", (k, ct) => _openAi.CheckKeyAsync(k, ct), OpenAiKeyMessage, k => SaveCheckedKey(k, Core.CloudProviders.OpenAi));
        AddKeyCard(accounts, _openAiKey, "OpenAI-API-Schlüssel", "Für die Transkriptions- und Textmodelle von OpenAI. Ein API-Schlüssel mit "
            + "Guthaben auf platform.openai.com; ein ChatGPT-Abo zählt dafür nicht.",
            "sk-…", ("Schlüssel bei OpenAI erstellen", Core.CloudProviders.OpenAi.KeyUrl));

        // ================= page: Diktieren =================
        // --- Modus (Mac SpeechToTextSettingsTab.dictateModeSection): above the model, because Live depends on it ---
        dictate.Controls.Add(Section("Modus", first: true,
            subtitle: "Was das Diktieren-Kürzel und die rechte Strg-Taste tun. Das Kürzel für Live diktieren startet immer Live diktieren."));
        _dictateMode = new FluentCombo { Width = ComboWidth, AccessibleName = "Modus" };
        FillChoices(_dictateMode, Core.Choices.DictateMode, settings.DictateMode);
        var dictateModeCard = new Card();
        dictateModeCard.AddRow(SettingRow("Modus", "", _dictateMode, ComboWidth, out _dictateModeText));
        // Selectable anyway (Mac): refusing the choice silently looked like a broken control. The note says why instead.
        _liveWarning = Block();
        var warningHead = new ThemedLabel { Text = "⚠", AutoSize = true, Tone = Tone.Caution, Margin = new Padding(0, 2, 0, 0) };
        _liveWarningText = Wrap("", 2 * RowPadding, small: false);
        _liveWarningText.Margin = new Padding(0, 2, 0, 2);
        ((ThemedLabel)_liveWarningText).Tone = Tone.Caution;
        var warningFoot = Wrap("Bis dahin starten das Diktieren-Kürzel und die rechte Strg-Taste nichts.", 2 * RowPadding, small: true);
        _useParakeet = new FluentButton("Parakeet verwenden") { AutoSize = true, Margin = new Padding(0, 4, 0, 4), AccessibleName = "Parakeet für Diktieren verwenden" };
        _useParakeet.Click += (_, _) =>
        {
            Core.Log.Info("SETTINGS: Live diktieren note — switched speech recognition to Parakeet on this PC");
            _dictateStep.Engine.SelectedItem = _dictateStep.Engine.Items.Cast<ChoiceItem<Core.Engine>>().First(i => i.Value == Core.Engine.Local);
            RefreshPickers();
        };
        _liveWarning.Controls.Add(warningHead);
        _liveWarning.Controls.Add(_liveWarningText);
        _liveWarning.Controls.Add(warningFoot);
        _liveWarning.Controls.Add(_useParakeet);
        dictateModeCard.AddRow(_liveWarning);
        _dictateMode.SelectedIndexChanged += (_, _) => UpdateDictateMode();
        dictate.Controls.Add(dictateModeCard);

        // --- microphone (Mac MicrophoneSection: on Dictate, after Modus; the level test is Windows only) ---
        dictate.Controls.Add(Section("Mikrofon", subtitle: "Mit welchem Mikrofon Diktieren, Dictate Prompt und Meetings aufnehmen."));
        _mic = new FluentCombo { Dock = DockStyle.Fill, AccessibleName = Core.UserCopy.MicAccessibleName };
        FillMicrophones(settings.Microphone);
        _micTest = new FluentButton("Testen") { MinimumSize = new Size(100, 32), AccessibleName = Core.UserCopy.MicTestAccessibleName };
        var micBlock = Block();
        micBlock.Controls.Add(Row(_mic, _micTest));
        _micMeter = new Bar(level: true) { Margin = new Padding(0, 8, 0, 4), Visible = false };
        micBlock.Controls.Add(_micMeter);
        micBlock.Controls.Add(Wrap("„Windows-Standard“ folgt dem Gerät, das in Windows unter System → Sound als Eingabe gewählt ist. "
            + "Ein Headset ist in der Praxis deutlich besser als das eingebaute Mikrofon. " + Core.UserCopy.MicTestHint,
            2 * RowPadding, small: true));
        var micCard = new Card();
        micCard.AddRow(micBlock);
        dictate.Controls.Add(micCard);
        _micTest.Click += (_, _) => ToggleMicTest();
        _mic.SelectedIndexChanged += (_, _) => { if (!_refillingMics && _probe != null) { StopMicTest(); ToggleMicTest(); } };
        // A headset plugged in while the window is open shows up when the list is opened.
        _mic.DropDown += (_, _) => RefreshMicrophones();
        _meterTimer.Tick += (_, _) => _micMeter.Value = _probe?.Level ?? 0;

        // --- transcription model: provider per step (Mac: one model picker that includes the offline models) ---
        var modelSection = Section("Transkriptionsmodell", subtitle: "Welches Modell deine Aufnahme in Text verwandelt.");
        dictate.Controls.Add(modelSection);
        _dictationOnlyHidden.Add(modelSection);
        _dictateStep = new ModelStepControls(Core.ModelStep.Transcription, settings.Dictate, "Spracherkennung", "Auf diesem PC (Parakeet)");
        var speechEngineCard = new Card();
        speechEngineCard.AddRow(SettingRow("Anbieter", "Wer die Aufnahme in Text verwandelt, auch die gesprochene Anweisung bei Dictate Prompt.",
            _dictateStep.Engine, ComboWidth, out _));
        var engineNote = Block();
        engineNote.Controls.Add(Wrap($"Gemischt geht auch: Die Spracherkennung auf diesem PC braucht nur {Core.ByteSize.German(ComponentSize(Core.OfflineCatalog.Parakeet))} "
            + "und ist sehr schnell, die Texte gehen online. Das große Sprachmodell muss dafür nicht geladen werden.", 2 * RowPadding, small: true));
        speechEngineCard.AddRow(engineNote);
        _dictateGeminiCard = ModelCard(_dictateStep.Gemini, "Gemini-Modell", "Gilt, wenn die Spracherkennung über Gemini läuft. "
            + "Auf diesem PC erkennt Parakeet die Sprache, ohne Modellwahl und ohne eigene Anweisungen.");
        _dictateOpenAiCard = ModelCard(_dictateStep.OpenAi, "OpenAI-Modell", "Gilt, wenn die Spracherkennung über OpenAI läuft. "
            + "Das Glossar geht als Hinweis mit; die Anweisungen unten gelten nur für Gemini.");
        // The provider and model combos stay the stored state; the tiles (Mac model picker) set them.
        dictate.Controls.Add(Hidden(speechEngineCard, _dictateGeminiCard, _dictateOpenAiCard));
        var modelPicker = ModelPicker("Transkriptionsmodell", _dictateStep);
        dictate.Controls.Add(modelPicker);
        _dictationOnlyHidden.Add(modelPicker);

        // --- offline speech model (Mac: Offline Models in this tab) ---
        dictate.Controls.Add(Section("Offline-Modell"));
        dictate.Controls.Add(Wrap("Läuft auf diesem PC, ohne Installation. Das Modell wird einmal geladen und bleibt gespeichert. "
            + $"Gemischt geht auch: Parakeet erkennt die Sprache, die Texte gehen online. Ablage: {Core.OfflineCatalog.Root}", 0));
        var speech = Core.OfflineCatalog.Parakeet;
        _speechRow = new ModelRow("Parakeet", "Für Diktieren und für gesprochene Anweisungen. Versteht Deutsch, Englisch und weitere Sprachen.", this);
        var speechCard = new Card();
        speechCard.AddRow(_speechRow);
        dictate.Controls.Add(speechCard);

        // Mac Diktieren → Sprache (languageSection, WhisperLanguage). Only the OpenAI API takes a language.
        var languageSection = Section("Sprache", subtitle: "In welcher Sprache du diktierst.");
        dictate.Controls.Add(languageSection);
        _language = new FluentCombo { Width = ComboWidth, AccessibleName = "Sprache" };
        foreach (var (code, name) in Core.TranscriptionLanguages.All) _language.Items.Add(new ChoiceItem<string>(code, name));
        _language.SelectedItem = _language.Items.Cast<ChoiceItem<string>>().First(i => i.Value == Core.TranscriptionLanguages.Normalize(settings.TranscriptionLanguage));
        var languageCard = new Card();
        languageCard.AddRow(SettingRow("Sprache", "Gilt nur für OpenAI: Bei „Automatisch erkennen“ bestimmt das Modell die Sprache selbst. "
            + "Gemini und Parakeet auf diesem PC erkennen die Sprache immer selbst und ignorieren diese Wahl.", _language, ComboWidth, out _));
        dictate.Controls.Add(languageCard);
        _languageOnly = new Control[] { languageSection, languageCard }; // also hidden in "Nur Diktat" (UpdateEngineSections)

        // Offline only (port of the Mac's Dictate → Punctuation): Gemini and OpenAI punctuate by themselves.
        var punctuationSection = Section("Satzzeichen", subtitle: "Wie Satzzeichen ins Diktat kommen.");
        dictate.Controls.Add(punctuationSection);
        _punctuation = new FluentCombo { Width = ComboWidth, AccessibleName = "Satzzeichen" };
        FillChoices(_punctuation, Core.Choices.Punctuation, settings.PunctuationMode);
        var punctuationCard = new Card();
        punctuationCard.AddRow(SettingRow("Satzzeichen", "", _punctuation, ComboWidth, out var punctuationText));
        void DescribePunctuation() => punctuationText.Text = SelectedPunctuation == Core.PunctuationMode.SpokenOnly
            ? "Nur gesagte Zeichen werden geschrieben: „Punkt“, „Komma“, „Fragezeichen“, „Ausrufezeichen“, „Doppelpunkt“ "
              + "und „Schrägstrich“. Am Ende kommt kein Punkt dazu."
            : "Parakeet setzt Punkt und Komma selbst.";
        _punctuation.SelectedIndexChanged += (_, _) => DescribePunctuation();
        DescribePunctuation();
        var punctuationNote = Block();
        punctuationNote.Controls.Add(Wrap("Gilt für die Spracherkennung auf diesem PC, auf Deutsch. Meetings und gesprochene Anweisungen "
            + "behalten die automatischen Satzzeichen.", 2 * RowPadding, small: true));
        punctuationCard.AddRow(punctuationNote);
        dictate.Controls.Add(punctuationCard);
        _punctuationOnly = new Control[] { punctuationSection, punctuationCard };

        // --- glossary (Mac: in the Dictate tab) ---
        var glossarySection = Section("Glossar");
        dictate.Controls.Add(glossarySection);
        var glossaryIntro = Wrap("Ein Begriff pro Zeile: Namen, Medikamente, Fachwörter, die richtig geschrieben werden sollen. "
            + "Gilt auch offline; dort braucht die Spracherkennung nach einer Änderung einige Sekunden.", 0);
        dictate.Controls.Add(glossaryIntro);
        _glossary = new TextBox
        {
            Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "Glossar",
            Text = string.Join("\r\n", settings.Glossary ?? new List<string>()),
        };
        _glossaryCount = new ThemedLabel { AutoSize = true, Tone = Tone.Secondary, Margin = new Padding(0, 4, 0, 0) };
        _glossary.TextChanged += (_, _) => UpdateGlossaryCount();
        UpdateGlossaryCount();
        // Mac #472: one-click starter lists of specialist terms, appended as new lines.
        var starterStatus = new ThemedLabel { AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(0, 4, 0, 0), Visible = false };
        var starter = new FluentButton("Fachbegriffe hinzufügen ▾") { AccessibleName = "Fachbegriffe aus einer Startliste hinzufügen" };
        _starterMenu = new ContextMenuStrip();
        foreach (var list in Core.GlossaryStarterLists.All)
            // "&" would be read as a mnemonic and vanish ("Psychiatrie & Psychotherapie").
            _starterMenu.Items.Add(list.Name.Replace("&", "&&"), null, (_, _) => AddStarterList(list, starterStatus));
        starter.Click += (_, _) => { Theme.Menu(_starterMenu); _starterMenu.Show(starter, new Point(0, starter.Height)); };
        var glossaryBlock = Block();
        glossaryBlock.Controls.Add(new FieldFrame(_glossary, multiline: true) { Height = 220 });
        glossaryBlock.Controls.Add(_glossaryCount);
        glossaryBlock.Controls.Add(Row(Wrap("Fachbegriffe als Startpunkt. Lösche, was du nie diktierst.", 2 * RowPadding + 220, small: true), starter));
        glossaryBlock.Controls.Add(starterStatus);
        var glossaryCard = new Card();
        glossaryCard.AddRow(glossaryBlock);
        // Mac ShortcutHintRow „Auswahl ins Glossar:“ under the editor, with what the key does.
        var glossaryKeyBlock = Block();
        glossaryKeyBlock.Controls.Add(KeyHintLine("Auswahl ins Glossar:", _glossaryKey, "Kürzel für Auswahl ins Glossar ändern"));
        glossaryKeyBlock.Controls.Add(Wrap("Markier einen richtig geschriebenen Begriff irgendwo, in der Praxissoftware, einem Dokument oder "
            + "einer Mail, und drück das Kürzel: Er wird hier angehängt. Dabei ist kein Modell beteiligt, das geht also auch im Offline-Modus.",
            2 * RowPadding, small: true));
        glossaryCard.AddRow(glossaryKeyBlock);
        dictate.Controls.Add(glossaryCard);

        var promptSection = Section("System-Prompt");
        dictate.Controls.Add(promptSection);
        // Mac: when the speech model ignores the prompt, the Glossary comes first and the prompt folds away behind this.
        _dictatePromptToggle = new LinkLabel { AutoSize = true, Font = Theme.Strong, Margin = new Padding(0, 26, 0, 6) };
        _dictatePromptToggle.LinkClicked += (_, _) =>
        {
            _dictatePromptOpen = !_dictatePromptOpen;
            UpdateEngineSections();
            FitHints();
        };
        dictate.Controls.Add(_dictatePromptToggle);
        var promptHint = Wrap("So soll Gemini transkribieren (gilt nur für Gemini): Füllwörter, Satzzeichen, Formatierung. Namen und Fachwörter gehören "
            + "ins Glossar, nicht hierher. Der Standardtext ist englisch; geschrieben wird trotzdem in der gesprochenen Sprache.", 0);
        dictate.Controls.Add(promptHint);
        _dictatePrompt = new PromptEditor(Core.Prompts.DefaultTranscriptionSystemPrompt, settings.DictateSystemPrompt, "System-Prompt Diktieren");
        _dictateHistory = new HistoryLink(_dictatePrompt.Box, _history, Core.PromptField.Dictate);
        var dictatePromptCard = PromptCard(_dictatePrompt, _dictateHistory);
        dictate.Controls.Add(dictatePromptCard);
        _dictationOnlyHidden.Add(promptSection);
        _dictationOnlyHidden.Add(promptHint);
        _dictationOnlyHidden.Add(dictatePromptCard);
        _dictatePromptIgnored = new ThemedLabel { AutoSize = true, Tone = Tone.Caution, Font = Theme.Small, Margin = new Padding(0, 6, 0, 0), UseMnemonic = false };
        Fit(_dictatePromptIgnored, 0);
        dictate.Controls.Add(_dictatePromptIgnored);
        // UpdateEngineSections reorders these: prompt first for Gemini, the Glossary first for the rest (Mac SpeechToTextSettingsTab).
        _glossaryGroup = new Control[] { glossarySection, glossaryIntro, glossaryCard };
        _promptGroup = new Control[] { promptSection, _dictatePromptToggle, promptHint, dictatePromptCard, _dictatePromptIgnored };

        // Mac Diktieren → Advanced → „Diktat bereinigen“ (cleanupSection), before „Genauigkeit“ like there.
        _dictateCleanup = new ToggleSwitch { Checked = settings.DictateCleanupEnabled, AccessibleName = "Transkript vor dem Einfügen bereinigen" };
        _cleanupCard = new Card();
        _cleanupCard.AddRow(SettingRow("Transkript vor dem Einfügen bereinigen", "Ein zweites, schnelles Textmodell desselben Anbieters entfernt "
            + "Füllwörter, behält bei Selbstkorrekturen nur die korrigierte Fassung und macht aus gesprochenen Satzzeichen wie „Komma“ Zeichen. "
            + "Es fügt nichts Eigenes hinzu; schlägt es fehl oder dauert es zu lange, wird das unveränderte Transkript eingefügt. Kostet etwa eine "
            + "Viertelsekunde, bei langen Diktaten bis zu einer Sekunde. Am besten mit Gemini 3.5 Transcribe.", _dictateCleanup, ToggleWidth, out _));
        _cleanupModel = new ThemedLabel { AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(RowPadding, 10, RowPadding, 10), UseMnemonic = false };
        var cleanupModelRow = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        cleanupModelRow.Controls.Add(_cleanupModel);
        _cleanupModelRow = cleanupModelRow;
        _cleanupCard.AddRow(cleanupModelRow);
        _cleanupOnly = new Control[] { Section("Diktat bereinigen", subtitle: "Standardmäßig aus.", first: true), _cleanupCard };
        _dictateCleanup.CheckedChanged += (_, _) => { UpdateEngineSections(); FitHints(); };

        // Mac Diktieren → Advanced → „Genauigkeit“ (tuningSection): temperature and thinking for Gemini.
        _temperature = new FluentCombo { Width = ComboWidth, AccessibleName = "Temperatur" };
        foreach (var (value, label) in Core.TranscriptionTuning.Temperatures) _temperature.Items.Add(new ChoiceItem<double>(value, label));
        _temperature.SelectedItem = _temperature.Items.Cast<ChoiceItem<double>>()
            .First(i => i.Value == Core.TranscriptionTuning.NormalizeTemperature(settings.TranscriptionTemperature));
        _thinking = new FluentCombo { Width = ComboWidth, AccessibleName = "Denkaufwand" };
        foreach (var (value, label) in Core.TranscriptionTuning.ThinkingLevels) _thinking.Items.Add(new ChoiceItem<string>(value, label));
        _thinking.SelectedItem = _thinking.Items.Cast<ChoiceItem<string>>()
            .First(i => i.Value == Core.TranscriptionTuning.NormalizeThinking(settings.TranscriptionThinking));
        var tuningCard = new Card();
        tuningCard.AddRow(SettingRow("Temperatur", "Niedriger heißt wörtlicher. WhisperShortcut nutzt 0,0, das gibt wieder, was gesagt wurde. "
            + "Höhere Werte sind die häufigste Ursache für erfundene oder vertauschte Wörter.", _temperature, ComboWidth, out _));
        tuningCard.AddRow(SettingRow("Denkaufwand", "Mehr Denkaufwand hilft bei schwierigem Ton, Akzenten und ungewöhnlichem Vokabular, "
            + "kostet aber Zeit: bei Flash-Lite fast nichts, bei Pro etwa das Doppelte. Nur Flash-Lite kann „Minimal“; die anderen "
            + "Gemini-Modelle werden auf „Niedrig“ angehoben.", _thinking, ComboWidth, out _));
        AddHowTo(dictate, _dictateKey, "Kürzel für Diktieren ändern", new[]
        {
            "1. Drück dein Tastenkürzel",
            "2. Sprich deinen Text",
            "3. Zum Beenden das Tastenkürzel erneut drücken",
            "4. Der Text erscheint dort, wo der Cursor steht. Ist „Automatisch einfügen“ aus, liegt er in der Zwischenablage.",
        });

        _tuningOnly = new Control[]
        {
            Section("Genauigkeit", subtitle: "Wie frei das Modell vom Gehörten abweichen darf und wie lange es vorher nachdenken darf. "
                + "Gilt nur für Gemini; OpenAI und Parakeet nehmen diese Werte nicht."), tuningCard,
        };
        _dictateAdvanced = AddAdvanced(dictate, _cleanupOnly.Concat(_tuningOnly).ToArray());
        // WHY: unfolding shows every item; OpenAI has no „Genauigkeit“.
        _dictateAdvanced.Toggle.LinkClicked += (_, _) => { UpdateEngineSections(); FitHints(); };

        // ================= page: Dictate Prompt =================
        prompt.Controls.Add(Section("Modell", subtitle: "Das Modell, das deine gesprochene Anweisung hört und auf den markierten Text anwendet."));
        _promptStep = new ModelStepControls(Core.ModelStep.Text, settings.Prompt, "Texte bearbeiten", "Auf diesem PC (Sprachmodell)");
        var textEngineCard = new Card();
        textEngineCard.AddRow(SettingRow("Anbieter", "Wer die Anweisung auf den markierten Text anwendet, neue Texte schreibt und die "
            + "Schnellanweisungen ausführt.", _promptStep.Engine, ComboWidth, out _));
        _engineOnly = new Control[] { speechEngineCard, textEngineCard };
        _promptGeminiCard = ModelCard(_promptStep.Gemini, "Gemini-Modell", "Gilt, wenn Texte über Gemini bearbeitet werden. "
            + "Auf diesem PC arbeitet das Sprachmodell darunter.");
        _promptOpenAiCard = ModelCard(_promptStep.OpenAi, "OpenAI-Modell", "Gilt, wenn Texte über OpenAI bearbeitet werden.");
        prompt.Controls.Add(Hidden(textEngineCard, _promptGeminiCard, _promptOpenAiCard));
        var promptPicker = ModelPicker("Modell für Dictate Prompt", _promptStep);
        prompt.Controls.Add(promptPicker);
        // Mac #429: right under the speech note („Spracherkennung: … mit deinem Glossar“), inside the picker card, a way to that Glossary.
        _promptGlossaryLink = new LinkLabel { Text = "Glossar bearbeiten", AutoSize = true, Margin = new Padding(0, 4, 0, 0), AccessibleName = "Glossar unter Diktieren bearbeiten" };
        _promptGlossaryLink.LinkClicked += (_, _) => { ShowPage(DictatePage); _glossary.Focus(); };
        promptPicker.Controls[0].Controls.Add(_promptGlossaryLink); // the card's one row: tiles, „Weitere Modelle“, note

        // --- offline language model (Mac: the local models in the Dictate Prompt picker) ---
        prompt.Controls.Add(Section("Offline-Sprachmodell"));
        prompt.Controls.Add(Wrap("„Dictate Prompt“ dauert offline länger, je nach PC einige Sekunden bis eine Minute.", 0));
        _llmChoice = new FluentCombo { Dock = DockStyle.Top, AccessibleName = "Sprachmodell" };
        var recommended = Core.OfflineCatalog.Recommended(OfflineEngine.TotalRam);
        foreach (var llm in Core.OfflineCatalog.Llms) _llmChoice.Items.Add(new LlmItem(llm, llm.Id == recommended.Id));
        _llmChoice.SelectedItem = _llmChoice.Items.Cast<LlmItem>().First(i => i.Llm.Id == offline.SelectedLlm.Id);
        var llmBlock = Block();
        llmBlock.Controls.Add(_llmChoice);
        llmBlock.Controls.Add(Wrap($"Dieser PC hat {Core.ByteSize.German(OfflineEngine.TotalRam, binary: true)} Arbeitsspeicher. "
            + "Das größere Modell schreibt bessere Texte, braucht aber mehr Speicher und Zeit.", 2 * RowPadding, small: true));
        _llmRow = new ModelRow("Gewähltes Sprachmodell", null, this);
        var llmCard = new Card();
        llmCard.AddRow(llmBlock);
        llmCard.AddRow(_llmRow);
        prompt.Controls.Add(llmCard);
        _speechRow.Action.Click += (_, _) => ToggleDownload("speech", new[] { speech });
        _speechRow.Remove.LinkClicked += (_, _) => RemoveModel(speech, "die Offline-Spracherkennung");
        _llmRow.Action.Click += (_, _) => ToggleDownload("llm",
            new[] { Core.OfflineCatalog.LlamaServer(OfflineEngine.Arch), SelectedLlmChoice.Component });
        _llmRow.Remove.LinkClicked += (_, _) => RemoveModel(SelectedLlmChoice.Component, SelectedLlmChoice.DisplayName);
        _llmChoice.SelectedIndexChanged += (_, _) => { UpdateModelRows(); RefreshPickers(); };
        _offline.DownloadChanged += UpdateModelRows;
        Disposed += (_, _) => _offline.DownloadChanged -= UpdateModelRows;

        // --- screen content (Mac: Include screenshot) ---
        prompt.Controls.Add(Section("Bildschirminhalt", subtitle: "Schickt bei Dictate Prompt ein Bildschirmfoto mit, damit das Modell sieht, was du siehst."));
        _sendScreenshots = new ToggleSwitch { Checked = settings.SendScreenshots, AccessibleName = "Bildschirmfoto mitschicken" };
        var shotCard = new Card();
        shotCard.AddRow(SettingRow("Bildschirmfoto mitschicken", "Ein Bildschirmfoto (Kürzel unter Allgemein) geht einmal mit der nächsten "
            + "Anweisung oder Vorlage an das Sprachmodell in der Cloud und wird nach 5 Minuten verworfen. Achtung: Auf dem Bildschirm "
            + "der Praxissoftware stehen meist Patientendaten.", _sendScreenshots, ToggleWidth, out _));
        prompt.Controls.Add(shotCard);
        _screenshotOff = Wrap("Offline und mit dem Sprachmodell auf diesem PC geht kein Bild mit: Es würde den PC verlassen, "
            + "und das lokale Modell kann keine Bilder lesen.", 0);
        prompt.Controls.Add(_screenshotOff);

        prompt.Controls.Add(Section("Schnellanweisungen"));
        // Mac wording (QuickActionStore.cardEntries = 3): "Die drei meistgenutzten erscheinen über der Aufnahmeanzeige …".
        prompt.Controls.Add(Wrap($"Die drei meistgenutzten der letzten 30 Tage erscheinen in der Anzeige, während du einen Prompt diktierst "
            + $"({Hotkey.Display(settings.ActiveKey(Core.HotkeyAction.Prompt).Length > 0 ? settings.ActiveKey(Core.HotkeyAction.Prompt) : settings.Key(Core.HotkeyAction.Prompt))}). "
            + $"Klick einen an oder drück {Core.QuickActionCard.KeyRange}, statt zu sprechen: Er wirkt auf die Markierung oder, ohne Markierung, "
            + "auf das gerade Diktierte. Bei Gleichstand gewinnt die obere. Leere Felder werden ausgelassen.", 0));
        _quickRows = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        _quickAdd = new FluentButton("+ Anweisung hinzufügen") { MinimumSize = new Size(ButtonWidth, 32), Margin = new Padding(0, 4, 0, 0) };
        _quickAdd.Click += (_, _) =>
        {
            ShowQuick(QuickTexts().Append("").ToList());
            _quick[^1].Focus();
        };
        var quickReset = new LinkLabel { Text = "Vorschläge wiederherstellen", AutoSize = true, Margin = new Padding(16, 12, 0, 0), AccessibleName = "Vorschläge wiederherstellen" };
        quickReset.LinkClicked += (_, _) => ShowQuick(Core.QuickActionList.Defaults);
        ShowQuick(settings.QuickActions);
        var quickBlock = Block();
        quickBlock.Controls.Add(_quickRows);
        var quickButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        quickButtons.Controls.Add(_quickAdd);
        quickButtons.Controls.Add(quickReset);
        quickBlock.Controls.Add(quickButtons);
        var quickCard = new Card();
        quickCard.AddRow(quickBlock);
        prompt.Controls.Add(quickCard);

        prompt.Controls.Add(Section("Vorlage für neue Texte"));
        prompt.Controls.Add(Wrap("So soll ein Text aussehen, der ohne Markierung geschrieben wird: eine Behandlungsdokumentation, "
            + "ein Angebot, eine Mail. Was in [eckigen Klammern] steht, füllt das Modell nur, wenn es diktiert wurde. "
            + "Leer lassen = ohne Vorlage.", 0));
        _template = new TextBox
        {
            Multiline = true, AcceptsReturn = true, AcceptsTab = false, ScrollBars = ScrollBars.Vertical, WordWrap = true,
            Text = (settings.DictatePromptTemplate ?? "").ReplaceLineEndings("\r\n"), AccessibleName = "Vorlage für neue Texte",
        };
        var samples = new FluentButton("Beispiel einsetzen ▾") { AccessibleName = "Beispielvorlage einsetzen" };
        _sampleMenu = new ContextMenuStrip();
        _sampleMenu.Items.Add("Praxis: Anamnese, Befund, Therapie", null, (_, _) => ReplaceTemplate(QuoteTemplate.Praxis));
        _sampleMenu.Items.Add("Werkstatt: Auftragsbericht", null, (_, _) => ReplaceTemplate(QuoteTemplate.Werkstatt));
        _sampleMenu.Items.Add("Handwerk: Angebot", null, (_, _) => ReplaceTemplate(QuoteTemplate.Default));
        _sampleMenu.Items.Add(new ToolStripSeparator());
        _sampleMenu.Items.Add("Leeren (ohne Vorlage)", null, (_, _) => ReplaceTemplate(""));
        samples.Click += (_, _) => { Theme.Menu(_sampleMenu); _sampleMenu.Show(samples, new Point(0, samples.Height)); };
        var templateBlock = Block();
        templateBlock.Controls.Add(new FieldFrame(_template, multiline: true) { Height = 260 });
        _templateHistory = new HistoryLink(_template, _history, Core.PromptField.Template);
        templateBlock.Controls.Add(Row(Wrap("Gilt nur, wenn nichts markiert ist. Regeln, die immer gelten sollen, gehören unten unter Anweisungen.",
            2 * RowPadding + 180, small: true), _templateHistory, samples));
        var templateCard = new Card();
        templateCard.AddRow(templateBlock);
        prompt.Controls.Add(templateCard);

        prompt.Controls.Add(Section("System-Prompt"));
        prompt.Controls.Add(Wrap("Grundregeln fürs Bearbeiten und Schreiben. Gelten immer: beim Bearbeiten einer Markierung, bei neuen Texten "
            + "und bei den Schnellanweisungen, online und offline. Hier hinein gehören feste Regeln wie Ton, Rechtschreibung oder "
            + "„nichts erfinden“. Der Standardtext ist englisch; geantwortet wird trotzdem in der Sprache des Textes.", 0));
        _promptPrompt = new PromptEditor(Core.Prompts.DefaultPromptModeSystemPrompt, settings.PromptModeSystemPrompt, "Anweisungen Dictate Prompt");
        _promptHistory = new HistoryLink(_promptPrompt.Box, _history, Core.PromptField.PromptMode);
        prompt.Controls.Add(PromptCard(_promptPrompt, _promptHistory));

        AddHowTo(prompt, _promptKey, "Kürzel für Dictate Prompt ändern", new[]
        {
            "1. Text markieren",
            "2. Drück dein Tastenkürzel",
            "3. Sprich deine Anweisung, etwa „freundlicher“ oder „ins Englische“",
            "4. Zum Beenden das Tastenkürzel erneut drücken",
            "5. Der geänderte Text ersetzt die Markierung. Ist „Automatisch einfügen“ aus, liegt er in der Zwischenablage.",
        }, "Ohne Markierung schreibt das Modell einen neuen Text nach der „Vorlage für neue Texte“.");

        // ================= page: Vorlagen (dictation templates) =================
        _templates = (settings.Templates ?? new()).Select(t => t.Clone()).ToList();
        _templateKey = KeyBox(Core.HotkeyAction.TemplatePicker, "Tastenkürzel Vorlage");
        // Mac TemplatesSettingsTab: the heading first, then the key (only once a template exists), then the templates.
        templatesPage.Controls.Add(Section("Vorlagen", first: true, subtitle: "Diktiere direkt in ein festes Format, etwa eine Behandlungsnotiz."));
        _templateKeyCard = KeyCard(_templateKey, "Wendet die zuletzt benutzte Vorlage an. Ins Feld klicken und die Kombination "
            + "drücken, z. B. Strg+Umschalt+V. Entf entfernt das Kürzel.");
        // Mac step chips under the key: „{Taste} drücken › Sprechen › {Taste} erneut drücken“ (UpdateTemplateState fills them).
        var stepsBlock = Block();
        stepsBlock.Padding = new Padding(RowPadding, 10, RowPadding, 12);
        _templateSteps = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0), AccessibleName = "So geht's" };
        stepsBlock.Controls.Add(_templateSteps);
        _templateKeyCard.AddRow(stepsBlock);
        templatesPage.Controls.Add(_templateKeyCard);
        // Was the page intro: the Mac's line under the key („Ist Text markiert, …“), in what Windows does.
        _templateSelectionHint = Wrap("Ist beim Drücken Text markiert, bringt die Vorlage die Markierung in das Format.", 0, small: true);
        templatesPage.Controls.Add(_templateSelectionHint);
        _templateKey.ValueChanged += UpdateTemplateState;
        _templateChoice = new FluentCombo { AccessibleName = "Vorlage auswählen" };
        var templateAdd = new FluentButton("Vorlage hinzufügen");
        _templateRemove = new FluentButton("Löschen");
        templateAdd.Click += (_, _) => AddTemplate();
        _templateRemove.Click += (_, _) => RemoveTemplate();
        _templateChoice.SelectedIndexChanged += (_, _) => { if (!_loadingTemplate) LoadTemplate(); };
        var listBlock = Block();
        // Empty (Mac): the example sentence above „Vorlage hinzufügen“; with templates the list row alone.
        _templateEmpty = Wrap("Zum Beispiel eine Behandlungsnotiz: Du sprichst wie gewohnt, und die Notiz kommt mit Anamnese, Befund "
            + "und Therapie zurück.", 2 * RowPadding, small: true);
        listBlock.Controls.Add(_templateEmpty);
        listBlock.Controls.Add(Row(_templateChoice, templateAdd, _templateRemove));
        var listCard = new Card();
        listCard.AddRow(listBlock);
        templatesPage.Controls.Add(listCard);

        _templateName = new TextBox { AccessibleName = "Name der Vorlage", PlaceholderText = "z. B. Behandlungsnotiz", MaxLength = 60 };
        _templateInstructions = new TextBox
        {
            Multiline = true, AcceptsReturn = true, AcceptsTab = false, ScrollBars = ScrollBars.Vertical, WordWrap = true,
            AccessibleName = "Anweisungen der Vorlage",
            PlaceholderText = "z. B.: " + TemplateExample,
        };
        _templateOwnKey = new HotkeyBox("", allowEmpty: true) { AccessibleName = "Eigenes Tastenkürzel der Vorlage" };
        _templateState = new ThemedLabel { AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(0, 4, 0, 0) };
        Fit(_templateState, 2 * RowPadding + 160);
        _templateName.TextChanged += (_, _) => TemplateEdited();
        _templateInstructions.TextChanged += (_, _) => TemplateEdited();
        _templateOwnKey.ValueChanged += TemplateEdited;
        var example = new LinkLabel { Text = "Beispiel einsetzen", AutoSize = true, Margin = new Padding(0, 4, 0, 0), Anchor = AnchorStyles.Right };
        example.LinkClicked += (_, _) => InsertTemplateExample();

        _templateEditor = new Card();
        _templateEditor.AddRow(SettingRow("Name", "Steht während der Aufnahme in der Anzeige.",
            new FieldFrame(_templateName) { Width = ComboWidth, Dock = DockStyle.None }, ComboWidth, out _));
        var formatBlock = Block();
        formatBlock.Controls.Add(new ThemedLabel { Text = "Format", AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        formatBlock.Controls.Add(Wrap("Was gesagt wird, wird wie gewohnt erkannt und dann in dieses Format gebracht. Nur diese Anweisungen gelten: "
            + "nicht die Anweisungen, die Vorlage für neue Texte oder die Schnellanweisungen von Dictate Prompt.", 2 * RowPadding, small: true));
        _templateFormatFrame = new FieldFrame(_templateInstructions, multiline: true) { Height = 140 };
        formatBlock.Controls.Add(_templateFormatFrame);
        _templateInstructions.TextChanged += (_, _) => FitTemplateFormat();
        // Only a new width changes the line count; reacting to the height the frame just gave it would re-enter mid-layout.
        int formatWidth = 0;
        _templateInstructions.SizeChanged += (_, _) =>
        {
            if (_templateInstructions.Width == formatWidth) return;
            formatWidth = _templateInstructions.Width;
            FitTemplateFormat();
        };
        _templateInstructions.HandleCreated += (_, _) => FitTemplateFormat();
        var formatFooter = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        formatFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        formatFooter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _templateState.Anchor = AnchorStyles.Left;
        formatFooter.Controls.Add(_templateState, 0, 0);
        formatFooter.Controls.Add(example, 1, 0);
        formatBlock.Controls.Add(formatFooter);
        _templateEditor.AddRow(formatBlock);
        // Mac: the own key is folded away (open once it is set); a click opens the row, the row is the unchanged SettingRow.
        _templateOwnKeyRow = SettingRow("Eigenes Kürzel (optional)", "Startet genau diese Vorlage, z. B. über eine Taste am Diktiermikrofon. "
            + "Meist reicht das Kürzel oben. Entf entfernt es.",
            new FieldFrame(_templateOwnKey) { Width = KeyWidth, Dock = DockStyle.None }, KeyWidth, out _);
        _templateOwnKeyFold = Block();
        var openOwnKey = new LinkLabel { Text = "▸ Eigenes Kürzel (optional)", AutoSize = true, Margin = new Padding(0), AccessibleName = "Eigenes Kürzel der Vorlage zeigen" };
        openOwnKey.LinkClicked += (_, _) =>
        {
            ShowTemplateOwnKey(true);
            _templateOwnKey.Focus();
        };
        _templateOwnKeyFold.Controls.Add(openOwnKey);
        _templateEditor.AddRow(_templateOwnKeyFold);
        _templateEditor.AddRow(_templateOwnKeyRow);
        templatesPage.Controls.Add(_templateEditor);
        FillTemplateChoice(Math.Max(0, _templates.FindIndex(t => t.Id == settings.LastTemplateId)));

        // ================= page: Bildschirmfoto (Mac: How it works; saving to a folder does not exist on Windows) =================
        AddHowTo(screenshotPage, _screenshotKey, "Kürzel für Bildschirmfoto ändern", new[]
        {
            "Kürzel drücken und einen Bereich aufziehen. Das Bild landet in der Zwischenablage und lässt sich überall mit Strg+V einfügen.",
            "Ist unter Dictate Prompt „Bildschirmfoto mitschicken“ an, geht es außerdem einmal mit der nächsten Anweisung oder Vorlage an das Sprachmodell.",
        }, first: true);

        // ================= page: Datenschutz & Berechtigungen =================
        // Mac order (PrivacyPermissionsTab): permissions, offline mode, the privacy promise last.
        privacy.Controls.Add(Section("Berechtigungen", first: true, subtitle: "Worauf WhisperShortcut auf diesem PC zugreift."));
        var micPrivacy = new FluentButton("Windows-Einstellungen öffnen") { MinimumSize = new Size(ButtonWidth + 100, 32), AccessibleName = "Mikrofon-Datenschutz in Windows öffnen" };
        micPrivacy.Click += (_, _) => OpenLocal("ms-settings:privacy-microphone");
        var permissionsCard = new Card();
        var micRow = SettingRow("Mikrofon", "Nimmt auf, was du für Diktieren und Dictate Prompt sagst. Ist der Zugriff "
            + "gesperrt, unter Datenschutz → Mikrofon „Desktop-Apps den Zugriff erlauben“ einschalten.", micPrivacy, ButtonWidth + 100, out _);
        TitleBadge(micRow, new Pill("Erforderlich")); // Mac PermissionsOverview: name + „Erforderlich“ capsule
        permissionsCard.AddRow(micRow);
        privacy.Controls.Add(permissionsCard);

        // Mac OfflineModeSection: a card of its own (no section heading), the switch in its head, the ✓ lines while on.
        _onlineMode = new OptionButton("Online") { Checked = !settings.OfflineMode, AccessibleName = "Arbeitsweise Online" };
        _offlineMode = new OptionButton("Offline auf diesem PC") { Checked = settings.OfflineMode, AccessibleName = "Arbeitsweise Offline auf diesem PC" };
        // Each option sits in its own card row, so the automatic radio grouping (same parent) does not apply.
        _onlineMode.CheckedChanged += (_, _) => { if (_onlineMode.Checked) _offlineMode.Checked = false; };
        _offlineMode.CheckedChanged += (_, _) => { if (_offlineMode.Checked) _onlineMode.Checked = false; };
        // Mac: one switch. The two option buttons stay the stored state (bound in SettingsForm.Bindings.cs) without being shown.
        var offlineSwitch = new ToggleSwitch { Checked = settings.OfflineMode, AccessibleName = "Offline-Modus" };
        offlineSwitch.CheckedChanged += (_, _) => (offlineSwitch.Checked ? _offlineMode : _onlineMode).Checked = true;
        _offlineMode.CheckedChanged += (_, _) => offlineSwitch.Checked = _offlineMode.Checked;
        var modeCard = new Card { Margin = new Padding(0, 28, 0, 4) };
        modeCard.AddRow(SettingRow("Offline-Modus", "Alles läuft auf diesem PC: Diktat und Dictate Prompt nutzen die Modelle auf "
            + "diesem PC, keine Anfrage verlässt den Rechner, egal was sonst eingestellt ist. Gebaut für Diktate mit Patientendaten, bei "
            + "denen „die Aufnahme verlässt dieses Gerät nie“ gelten muss. Die Modelle werden einmal geladen (Diktieren, Dictate Prompt).",
            offlineSwitch, ToggleWidth, out _));
        var offlineBullets = Block();
        offlineBullets.Padding = new Padding(RowPadding, 10, RowPadding, 12);
        foreach (var bullet in Core.PrivacyCopy.OfflineBullets) offlineBullets.Controls.Add(PrivacyPromise.CheckRow(bullet, Fit, 2 * RowPadding, small: true));
        modeCard.AddRow(offlineBullets);
        void ShowOfflineBullets()
        {
            modeCard.SetRowVisible(offlineBullets, offlineSwitch.Checked);
            modeCard.Highlighted = offlineSwitch.Checked;
        }
        offlineSwitch.CheckedChanged += (_, _) => { ShowOfflineBullets(); FitHints(); };
        ShowOfflineBullets();
        privacy.Controls.Add(modeCard);
        _offlineState = new ThemedLabel { AutoSize = true, Tone = Tone.Secondary, Margin = new Padding(0, 4, 0, 4) };
        Fit(_offlineState, 0);
        privacy.Controls.Add(_offlineState);
        _onlineMode.CheckedChanged += (_, _) =>
        {
        UpdateMode();
            RefreshPickers();
            // Switching to online: say right away whether the stored keys work.
            if (_onlineMode.Checked && IsHandleCreated) CheckVisibleKeys();
        };
        _dictateStep.Engine.SelectedIndexChanged += (_, _) => UpdateMode();
        // The folded system prompt names the speech model („von gpt-4o-transcribe nicht genutzt“).
        _dictateStep.OpenAi.SelectedIndexChanged += (_, _) => UpdateEngineSections();
        _promptStep.Engine.SelectedIndexChanged += (_, _) => UpdateMode();
        // „Schlüssel nötig“ on the tiles follows the key fields on Konten.
        _geminiKey.Box.TextChanged += (_, _) => RefreshPickers();
        _openAiKey.Box.TextChanged += (_, _) => RefreshPickers();

        // --- Nutzungsdaten (Mac UsageDataSection). Hidden in Nur Diktat like on the Mac; paused, not hidden, in Offline Mode. ---
        var usageSection = Section(Core.UsageDataCopy.Section);
        privacy.Controls.Add(usageSection);
        _saveUsageData = new ToggleSwitch { Checked = settings.SaveUsageData, AccessibleName = Core.UsageDataCopy.Title };
        _usageCard = new Card();
        _usageCard.AddRow(SettingRow(Core.UsageDataCopy.Title, Core.UsageDataCopy.SettingsCaption, _saveUsageData, ToggleWidth, out _));
        var paused = Block();
        var pausedText = new ThemedLabel { Text = Core.UsageDataCopy.PausedOffline, AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(0) };
        Fit(pausedText, 2 * RowPadding);
        paused.Controls.Add(pausedText);
        _usagePausedRow = paused;
        _usageCard.AddRow(paused);
        _usageCard.SetRowVisible(paused, settings.OfflineMode);
        var openUsage = new FluentButton(Core.UsageDataCopy.OpenButton) { MinimumSize = new Size(ButtonWidth + 40, 32), AccessibleName = Core.UsageDataCopy.OpenAccessible };
        openUsage.Click += (_, _) => OpenFolder(_usage?.Folder ?? Core.UsageLog.DefaultDirectory);
        var deleteUsage = new FluentButton(Core.UsageDataCopy.DeleteButton) { MinimumSize = new Size(ButtonWidth + 40, 32), Danger = true, AccessibleName = Core.UsageDataCopy.DeleteAccessible };
        deleteUsage.Click += (_, _) => DeleteUsageData();
        var usageButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        usageButtons.Controls.Add(openUsage);
        usageButtons.Controls.Add(deleteUsage);
        _usageCard.AddRow(SettingRow(Core.UsageDataCopy.FolderTitle, Core.UsageDataCopy.FolderCaption, usageButtons, 2 * (ButtonWidth + 40) + 8, out _usageStatus));
        privacy.Controls.Add(_usageCard);
        _dictationOnlyHidden.Add(usageSection);
        _dictationOnlyHidden.Add(_usageCard);

        // Mac PrivacyPermissionsTab „Privacy“ (PrivacyCopy): what the app does and does not do with your data.
        privacy.Controls.Add(Section(Core.PrivacyCopy.SectionTitle, subtitle: Core.PrivacyCopy.SectionSubtitle));
        privacy.Controls.Add(PrivacyPromise.Build(Fit, OpenWeb));

        // ================= page: Vorlesen (SettingsForm.ReadAloud.cs) =================
        BuildReadAloudPage();

        // ================= page: Chat (SettingsForm.Chat.cs) =================
        BuildChatPage();

        // ================= page: Meetings (SettingsForm.Meetings.cs) =================
        BuildMeetingsPage();

        // ================= page: Claude & KI-Apps (SettingsForm.AiApps.cs) =================
        BuildAiAppsPage(mcp);

        // ================= page: Info =================
        BuildInfoPage();

        // Every control above that holds a setting, in one list (SettingsForm.Bindings.cs).
        BuildBindings();

        // ================= frame: navigation, page host, buttons =================
        // Scrolls when the window is lower than the pages and their section headers.
        var nav = new Panel { Dock = DockStyle.Left, Width = 290, Padding = new Padding(8, 12, 8, 8), AutoScroll = true };
        var logo = new PictureBox
        {
            Image = new Icon(TrayIcons.App, 64, 64).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(20, 18), Size = new Size(20, 20),
            AccessibleRole = AccessibleRole.None, TabStop = false,
        };
        var appTitle = new ThemedLabel
        {
            Text = Core.AppIdentity.Current.DisplayName, AutoSize = false, Location = new Point(48, 16), Size = new Size(200, 24),
            Font = Theme.AppTitle, TextAlign = ContentAlignment.MiddleLeft,
        };
        nav.Controls.Add(logo);
        nav.Controls.Add(appTitle);
        string? section = null;
        foreach (var (name, icon, pageSection, navPage) in Pages)
        {
            ThemedLabel? header = null;
            if (pageSection != section)
            {
                // Mac sidebar section header: small secondary text above its group, not a page. Placed by LayoutNav.
                section = pageSection;
                header = new ThemedLabel
                {
                    Text = pageSection, Tone = Tone.Secondary, Font = Theme.Small, AutoSize = false,
                    Size = new Size(240, 22), TextAlign = ContentAlignment.BottomLeft,
                    AccessibleRole = AccessibleRole.StaticText, UseMnemonic = false,
                };
                nav.Controls.Add(header);
            }
            // 262 wide: leaves room for the vertical scroll bar, so a low window never scrolls sideways.
            var item = new NavItem(name, icon) { Size = new Size(262, 38) };
            item.Picked += (_, _) => ShowPage(name);
            _nav.Add(item);
            _navRows.Add((navPage, header, item));
            nav.Controls.Add(item);
        }
        LayoutNav(scaled: false);

        _pageHost = new Panel { Dock = DockStyle.Fill };
        foreach (var page in _pages.Values) _pageHost.Controls.Add(page);

        // No Speichern (Mac): edits apply by themselves. The line below says when a shortcut could not be taken over.
        _dirty = new ThemedLabel { Text = "", Tone = Tone.Secondary, AutoSize = true, Visible = false, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        var version = new ThemedLabel { Text = $"Version {AppVersion}", Tone = Tone.Secondary, Font = Theme.Small, AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(12, 0, 0, 0) };
        var buttons = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(28, 6, 20, 8) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.Controls.Add(_dirty, 0, 0);
        buttons.Controls.Add(version, 1, 0);

        var content = new Panel { Dock = DockStyle.Fill };
        // Docking runs in reverse order of adding: buttons take the bottom, the page the rest.
        content.Controls.Add(_pageHost);
        content.Controls.Add(buttons);
        Controls.Add(content);
        Controls.Add(nav);
        ApplyDictationOnly();
        // Pages stay suspended until first shown (ShowPage): laying out all twelve up front cost seconds on open.
        ResumeLayout(false);
        PerformLayout();

        // The wheel moves the page on over a prompt box at its end and never changes a closed drop-down.
        WheelToPage.Attach(this);

        // Hints wrap at the visible page width, never wider.
        _pageHost.ClientSizeChanged += (_, _) => { FitHints(); foreach (var p in _pickers) p.Tiles.Parent?.PerformLayout(); };

        Load += (_, _) =>
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Width = Math.Min(Width, area.Width);
            Height = Math.Min(Height, area.Height);
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            Theme.Apply(this);
            FitHints();
            foreach (var b in _bindings) b.Rebase(_settings);
            _loaded = true;
            _openedPrompts = Core.PromptTexts.Of(_settings);
        };
        UpdateMode();
        UpdateModelRows();
        ShowPage(General);
        Shown += (_, _) =>
        {
            var emptyKey = new[] { _geminiKey, _openAiKey }.FirstOrDefault(k => k.Card.Visible && k.Value.Length == 0);
            (emptyKey != null && _onlineMode.Checked ? (Control)emptyKey.Box : _nav[0]).Focus();
            if (_onlineMode.Checked) CheckVisibleKeys();
        };

        // Any edit is written once it held still for ApplyDelayMs (Mac: no Speichern, keys 500 ms after the last keystroke).
        var dirtyTimer = _applyTimer;
        // WHY skipped while a combo is open: Win32 reports the hot-tracked item as the selection, so hovering would apply it.
        // Every FluentCombo, not a hand-written list: Read Aloud and Meetings were missing from that list.
        dirtyTimer.Tick += (_, _) =>
        {
            if (!_loaded || AnyComboDropped(this)) return;
            bool edited = PollBindings(out bool moved);
            if (!edited) _holdSave = false;
            else if (moved) (_holdSave, _pendingSince) = (false, Environment.TickCount64);
            else if (!_holdSave && Environment.TickCount64 - _pendingSince >= ApplyDelayMs) TrySave();
            UpdateSaveState();
        };
        // WHY only while visible: the window built in advance waits hidden for hours, and reading every field
        // (prompts, glossary, templates) seven times a second there only costs CPU while the user dictates.
        VisibleChanged += (_, _) => dirtyTimer.Enabled = Visible;
        FormClosing += OnClosing;
        // The tray, the playback bar or an AI app may have changed settings while the window was behind: show them.
        Activated += (_, _) => { if (!IsDisposed && !_discard) Pull(); };
        // A running mic test keeps the microphone (and the Windows mic indicator) busy in the background.
        Deactivate += (_, _) => { if (_probe != null) StopMicTest(); };
        // Light/dark switched in Windows while the window is open: follow it.
        Theme.Follow(this);
        FormClosed += (_, _) =>
        {
            if (!_discard) RecordPromptHistory(_openedPrompts, Core.PromptTexts.Of(_settings));
        };
        // WHY on Disposed and not on FormClosed: a window built in advance that went stale is disposed without ever
        // being closed. Its subscriptions kept it alive and ran its handlers (download ticks, theme switches) forever.
        Disposed += (_, _) =>
        {
            dirtyTimer.Dispose();
            _geminiKey.Dispose();
            _openAiKey.Dispose();
            StopMicTest();
            _meterTimer.Dispose();
            _sampleMenu.Dispose();
        };
    }

    /// <summary>True when any drop-down on the form is open. Walks every <see cref="FluentCombo"/>, including ones on a page built later.</summary>
    private static bool AnyComboDropped(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is FluentCombo combo && combo.IsHandleCreated && combo.DroppedDown) return true;
            if (AnyComboDropped(child)) return true;
        }
        return false;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.TitleBar(this);
    }

    /// <summary>Opens one of the pages (<see cref="General"/>, <see cref="DictatePage"/>, …).</summary>
    public void ShowPage(string name)
    {
        // "Nur Diktat": a hidden page is never opened (Mac reachableTab): Konten → Diktieren, anything else → Allgemein.
        if (Pages.FirstOrDefault(p => p.Name == name) is { Name: not null } known)
            name = Pages.First(p => p.Nav == Core.DictationOnly.ReachablePage(known.Nav, DictationOnlyOn, SpeechIsCloud)).Name;
        if (!_pages.TryGetValue(name, out var page)) return;
        Core.Log.Info($"Settings page {name}");
        if (page.Controls.Count > 0 && page.Controls[0] is TableLayoutPanel root && _building.Remove(root)) root.ResumeLayout(false);
        // Suspended: a page becoming visible otherwise lays itself out once per container (see SetVisibleCore).
        LayoutBatch.Run(page, () => { foreach (var p in _pages.Values) p.Visible = p == page; });
        foreach (var n in _nav) n.Selected = n.Text == name;
        if (name != DictatePage) StopMicTest();
        FitHints();
    }

    // ---------------- pages ----------------

    /// <summary>A scrolling page: title, optional intro, then controls stacked top to bottom.</summary>
    private TableLayoutPanel NewPage(string title, string? intro)
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Visible = false };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(36, 24, 36, 24), ColumnCount = 1,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // Rows are added as controls come in; AutoSize rows keep the stack tight.
        root.ControlAdded += (_, _) => root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        // WHY suspended: an auto-size page re-lays out on every added row; the constructor resumes it once at the end.
        root.SuspendLayout();
        _building.Add(root);
        root.Controls.Add(PageTitle(title));
        if (intro != null) root.Controls.Add(Wrap(intro, 0));
        scroll.Controls.Add(root);
        _pages[title] = scroll;
        return root;
    }

    /// <summary>A page whose editor fills the height (glossary): no scroll, the text box grows.</summary>
    private void NewFillPage(string title, Control top, Control hint, Control editor, Control footer)
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(36, 24, 36, 20), Visible = false };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (c, fill) in new[] { (PageTitle(title), false), (top, false), (hint, false), (editor, true), (footer, false) })
        {
            root.Controls.Add(c);
            root.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        }
        _pages[title] = root;
    }

    private void BuildInfoPage()
    {
        // Mac #346: Über holds information only (what it is, support, credits). Updates and Daten & Zurücksetzen
        // live on Allgemein, the Einführung in the tray menu („Einführung …“).
        var info = NewPage(InfoPage, null);
        var head = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(RowPadding, 14, RowPadding, 14), Margin = new Padding(0) };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.Controls.Add(new PictureBox { Image = new Icon(TrayIcons.App, 48, 48).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48), Margin = new Padding(0, 0, 16, 0), AccessibleRole = AccessibleRole.None, TabStop = false }, 0, 0);
        var names = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Left };
        names.Controls.Add(new ThemedLabel { Text = "WhisperShortcut für Windows", Font = Theme.Strong, AutoSize = true, Margin = new Padding(0) });
        names.Controls.Add(new ThemedLabel
        {
            Text = $"Version {AppVersion} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()})",
            Tone = Tone.Secondary, AutoSize = true, Margin = new Padding(0, 2, 0, 0),
        });
        head.Controls.Add(names, 1, 0);
        var headCard = new Card();
        headCard.AddRow(head);
        info.Controls.Add(headCard);

        // Mac #549 SupportFeedbackSection: one way to give feedback, the same window as the tray's „Problem melden …“.
        info.Controls.Add(Section("Support & Feedback", subtitle: "Funktioniert etwas nicht, hast du eine Idee oder eine Frage? "
            + "Melde es hier. Deine Konfiguration geht mit, damit ich das Problem nachstellen kann."));
        var links = new Card();
        var report = new FluentButton("Problem melden …", accent: true) { MinimumSize = new Size(ButtonWidth + 40, 32), AccessibleName = "Problem melden" };
        report.Click += (_, _) => ProblemReportWindow.Open(startOnGeneral: true);
        links.AddRow(SettingRow("Problem melden", "Schick dem Entwickler ein Problem, eine Idee oder eine Frage, samt deiner Konfiguration. "
            + $"Du siehst alles, bevor es gesendet wird. Oder schreib an {Core.FeedbackLinks.SupportEmail}.", report, ButtonWidth + 40, out _));
        links.AddRow(SettingRow("Entwickelt von Magnus Goedde", "github.com/" + Core.AppIdentity.GitHubRepo,
            LinkButton("GitHub", "https://github.com/" + Core.AppIdentity.GitHubRepo), ButtonWidth, out _));
        info.Controls.Add(links);

        // Mac AboutSettingsTab.acknowledgementsSection: the credits the licences require (CC BY 4.0 asks for attribution).
        // The app's own licence stays as a first sentence; the Mac names none.
        info.Controls.Add(Section("Danksagungen"));
        info.Controls.Add(Wrap("Freie Software unter der GNU AGPL-3.0. Die Windows-Version ist ein Ableger von WhisperShortcut für macOS.", 0, small: true));
        info.Controls.Add(Wrap("Offline-Spracherkennung: NVIDIA Parakeet TDT 0.6B v3, lizenziert unter CC BY 4.0, "
            + "als int8-Umrechnung von csukuangfj, ausgeführt mit sherpa-onnx (Apache 2.0). "
            + "Offline-Sprachmodell: Qwen (Alibaba) über Unsloth-GGUF, ausgeführt mit llama.cpp (MIT).", 0, small: true));
        var licenseLinks = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 8, 0, 0) };
        licenseLinks.Controls.Add(LinkButton("NVIDIA Parakeet", "https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3"));
        licenseLinks.Controls.Add(LinkButton("CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/"));
        licenseLinks.Controls.Add(LinkButton("sherpa-onnx", "https://github.com/k2-fsa/sherpa-onnx"));
        licenseLinks.Controls.Add(LinkButton("llama.cpp", "https://github.com/ggml-org/llama.cpp"));
        info.Controls.Add(licenseLinks);
    }

    /// <summary>Allgemein → Updates (Mac #346 moved it there from Über): manual check and the automatic-check switch.</summary>
    private void AddUpdatesSection(TableLayoutPanel page)
    {
        page.Controls.Add(Section("Updates", subtitle: "Ob WhisperShortcut nach neuen Versionen sucht."));
        var card = new Card();
        if (!Core.AppIdentity.Current.UpdatesEnabled)
        {
            // Dev: no controls, no GitHub request. The unused controls only keep the bindings and handlers below valid.
            _updateButton = new FluentButton("Suchen");
            _updateStatus = new ThemedLabel();
            _autoUpdate = new ToggleSwitch { Checked = _settings.AutoUpdateCheck };
            // The "updateChannel" binding reads this combo when the window loads; left null it threw in OnLoad,
            // so the Dev window never finished loading and saved no change.
            _updateChannel = new FluentCombo();
            FillChoices(_updateChannel, Core.Choices.UpdateChannel, _settings.UpdateChannel);
            var note = new ThemedLabel
            {
                Text = "Die Dev-Version wird über die Aufgabenplanung aktualisiert (tools/dev).",
                AutoSize = true, Tone = Tone.Secondary, Margin = new Padding(RowPadding, 12, RowPadding, 12),
            };
            Fit(note, 2 * RowPadding);
            card.AddRow(note);
            page.Controls.Add(card);
            return;
        }
        _updateButton = new FluentButton("Suchen") { MinimumSize = new Size(ButtonWidth, 32), AccessibleName = "Nach Updates suchen" };
        _updateButton.Click += (_, _) =>
        {
            if (_updates.Available != null) _updates.ShowDialog();
            else _ = CheckUpdateAsync();
        };
        card.AddRow(SettingRow("Nach Updates suchen", "", _updateButton, ButtonWidth, out _updateStatus));
        _updateStatus.Text = "Fragt GitHub nach der neuesten Version. Installiert wird erst nach deinem Klick.";
        if (_updates.Available != null) ShowUpdateFound(_updates.Available);
        // The app builds this window in advance (TrayApp.ScheduleSpareSettings), before the first automatic check
        // a minute after start: a version found since then shows when the window does.
        VisibleChanged += (_, _) => { if (Visible && _updates.Available is { } found) ShowUpdateFound(found); };
        // Mac "Update-Kanal": the help line follows the chosen option (same pattern as "Nach dem Einfügen").
        _updateChannel = new FluentCombo { Width = ComboWidth, AccessibleName = "Update-Kanal" };
        FillChoices(_updateChannel, Core.Choices.UpdateChannel, _settings.UpdateChannel);
        card.AddRow(SettingRow("Update-Kanal", "", _updateChannel, ComboWidth, out var channelText));
        void DescribeChannel() => channelText.Text = Core.Choices.UpdateChannel.Explanation(((ChoiceItem<Core.UpdateChannel>)_updateChannel.SelectedItem!).Value);
        _updateChannel.SelectedIndexChanged += (_, _) => DescribeChannel();
        DescribeChannel();
        _autoUpdate = new ToggleSwitch { Checked = _settings.AutoUpdateCheck, AccessibleName = "Automatisch nach Updates suchen" };
        // The practice runs in offline mode, which promises that nothing leaves the PC: say plainly what this one request sends.
        card.AddRow(SettingRow("Automatisch nach Updates suchen", "Kurz nach dem Start und einmal am Tag. Eine neue Version meldet sich "
            + "mit einem Hinweis; installiert wird erst, wenn du auf „Jetzt installieren“ klickst. Auch im Offline-Modus: Die App fragt "
            + "dabei nur github.com nach der neuesten Versionsnummer, ohne Aufnahmen, Texte oder Einstellungen.", _autoUpdate, ToggleWidth, out _));
        page.Controls.Add(card);
    }

    /// <summary>Allgemein → Daten & Zurücksetzen, last on the page (Mac #346 moved it there from Über).</summary>
    private void AddDataSection(TableLayoutPanel page)
    {
        page.Controls.Add(Section("Daten & Zurücksetzen"));
        // Two folders on disk: %APPDATA% (settings, glossary, key) and %LOCALAPPDATA% (log and the Offline models).
        // Each row names what is really inside, so "Ordner öffnen" never surprises.
        var dataFolder = new FluentButton("Ordner öffnen") { MinimumSize = new Size(ButtonWidth, 32), AccessibleName = "Ordner mit Einstellungen öffnen" };
        dataFolder.Click += (_, _) => OpenFolder(Core.AppData.SettingsFolder);
        var logFile = new FluentButton("Protokoll") { MinimumSize = new Size(96, 32), AccessibleName = "Protokolldatei öffnen" };
        logFile.Click += (_, _) =>
        {
            if (File.Exists(Core.Log.DefaultPath)) OpenLocal(Core.Log.DefaultPath);
            else OpenFolder(Core.AppData.LocalFolder);
        };
        var logFolder = new FluentButton("Ordner öffnen") { MinimumSize = new Size(ButtonWidth, 32), AccessibleName = "Ordner mit Modellen und Protokoll öffnen" };
        logFolder.Click += (_, _) => OpenFolder(Core.AppData.LocalFolder);
        var logButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        logButtons.Controls.Add(logFile);
        logButtons.Controls.Add(logFolder);
        var reset = new FluentButton("Zurücksetzen …") { MinimumSize = new Size(ButtonWidth, 32), Danger = true, AccessibleName = "App zurücksetzen" };
        reset.Click += (_, _) => ResetApp();
        var uninstall = new FluentButton("Deinstallieren …") { MinimumSize = new Size(ButtonWidth, 32), Danger = true, AccessibleName = "WhisperShortcut deinstallieren" };
        uninstall.Click += (_, _) => StartUninstall();
        var export = new FluentButton("Exportieren …") { MinimumSize = new Size(ButtonWidth, 32), AccessibleName = "Einstellungen exportieren" };
        export.Click += (_, _) => ExportSettings();
        var import = new FluentButton("Importieren …") { MinimumSize = new Size(96, 32), AccessibleName = "Einstellungen importieren" };
        import.Click += (_, _) => ImportSettings();
        var transferButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        transferButtons.Controls.Add(export);
        transferButtons.Controls.Add(import);
        var dataCard = new Card();
        dataCard.AddRow(SettingRow("Einrichtung übertragen", "Vorlagen, Glossar, Anweisungen und Modellwahl als Datei, etwa um eine getestete "
            + "Einrichtung auf einen anderen PC oder Mac zu bringen. API-Schlüssel, Kürzel und Mikrofon bleiben draußen.",
            transferButtons, ButtonWidth + 104, out _));
        dataCard.AddRow(SettingRow("Einstellungen und Glossar", "Einstellungen, Glossar, eigene Anweisungen und der Schlüssel (verschlüsselt).",
            dataFolder, ButtonWidth, out _));
        dataCard.AddRow(SettingRow("Offline-Modelle und Protokoll", "Die geladenen Modelle (Unterordner Offline), das Protokoll und, wenn du sie speicherst, die Nutzungsdaten (Unterordner UsageData). "
            + "Das Protokoll hilft bei Fehlermeldungen und enthält keine diktierten Texte und keinen Schlüssel.", logButtons, ButtonWidth + 104, out _));
        dataCard.AddRow(SettingRow("App zurücksetzen", "Löscht alle Einstellungen, das Glossar, die Anweisungen und das Protokoll. "
            + "API-Schlüssel und Offline-Modelle bleiben. Danach beendet sich WhisperShortcut und beginnt beim nächsten Start mit der Einführung.",
            reset, ButtonWidth, out _));
        dataCard.AddRow(SettingRow("WhisperShortcut deinstallieren", "Entfernt die App ganz: Start mit Windows, Startmenü, Einstellungen, Schlüssel, "
            + "Glossar, Offline-Modelle und den Eintrag in Claude. Vorher fragt ein eigenes Fenster noch einmal nach.", uninstall, ButtonWidth, out _));
        page.Controls.Add(dataCard);
    }

    private static string AppVersion => Application.ProductVersion.Split('+')[0];

    private const string TransferFilter = "WhisperShortcut-Einstellungen (*" + Core.SettingsTransfer.FileExtension + ")|*"
        + Core.SettingsTransfer.FileExtension + "|JSON-Dateien (*.json)|*.json";

    /// <summary>„Exportieren …“: templates, glossary and the Windows settings as one file (docs/einstellungen-export-format.md).</summary>
    private void ExportSettings()
    {
        TrySave(); // edits still waiting for the apply timer belong in the file
        using var dialog = new SaveFileDialog
        {
            Title = "Einstellungen exportieren",
            Filter = TransferFilter,
            FileName = $"WhisperShortcut-Einstellungen-{DateTime.Now:yyyy-MM-dd}{Core.SettingsTransfer.FileExtension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dialog.FileName, Core.SettingsTransfer.Export(_settings, AppVersion, DateTimeOffset.Now),
                new System.Text.UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Core.Log.Error("Settings export failed", e);
            Warn(Core.UserCopy.TechnicalFallback("Die Datei konnte nicht gespeichert werden.", e.Message));
            return;
        }
        Core.Log.Info("Settings: exported");
        if (ChoiceDialog.Ask(this, "Einstellungen exportiert",
                $"Gespeichert als „{Path.GetFileName(dialog.FileName)}“. Auf dem anderen Rechner unter Einstellungen → Allgemein → "
                + "„Importieren …“ wählen. Den API-Schlüssel trägt dort jeder selbst ein.",
                new[] { "Im Ordner zeigen", "Fertig" }) == 0)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{dialog.FileName}\""); }
            catch (Exception e) { Core.Log.Error("Showing the exported file failed", e); }
        }
    }

    /// <summary>„Importieren …“: reads a file, shows what it changes, merges templates and glossary and takes the Windows settings over.</summary>
    private void ImportSettings()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Einstellungen importieren",
            Filter = TransferFilter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Core.SettingsImport file;
        try
        {
            file = Core.SettingsTransfer.Read(File.ReadAllText(dialog.FileName));
        }
        catch (Core.SettingsImportException e)
        {
            Warn(e.Message);
            return;
        }
        catch (Exception e)
        {
            Core.Log.Error("Reading the settings file failed", e);
            Warn(Core.UserCopy.TechnicalFallback("Die Datei konnte nicht gelesen werden.", e.Message));
            return;
        }
        try
        {
            if (!TrySave()) return; // pending edits first, so the preview compares against what the window shows
            var plan = Core.SettingsTransfer.Plan(_settings, file);
            if (ChoiceDialog.Ask(this, "Einstellungen übernehmen?",
                    Core.SettingsTransfer.Summary(plan) + "\n\nVorlagen mit gleichem Namen werden ersetzt, ihre Kürzel bleiben. "
                    + "Das Glossar wird nur ergänzt. API-Schlüssel, Kürzel und Mikrofon ändern sich nicht.",
                    new[] { "Übernehmen", "Abbrechen" }) != 0) return;
        }
        catch (Exception e)
        {
            Core.Log.Error("Previewing the settings file failed", e);
            Warn(Core.UserCopy.TechnicalFallback("Die Einstellungen konnten nicht übernommen werden.", e.Message));
            return;
        }
        TakeOver(file);
    }

    /// <summary>Applies a confirmed import, saves it and shows it in the window. The replaced prompts go into "Frühere Fassungen".</summary>
    internal void TakeOver(Core.SettingsImport file)
    {
        Core.SettingsState? before = null;
        var saved = false;
        try
        {
            before = _settings.Capture();
            var oldPrompts = Core.PromptTexts.Of(_settings);
            Core.SettingsTransfer.Apply(_settings, file);
            if (!_settings.TrySave(out var error))
            {
                _settings.Restore(before);
                Warn(error ?? Core.UserCopy.TechnicalFallback("Die Einstellungen konnten nicht gespeichert werden.", null));
                return;
            }
            saved = true;
            Core.Log.Info($"Settings: imported from {file.SourcePlatform} {file.SourceAppVersion}");
            // WHY here and not on close: Pull makes the imported texts the opened ones, so closing sees no change.
            // The text from opening the window first: it may have been edited since.
            var newPrompts = Core.PromptTexts.Of(_settings);
            RecordPromptHistory(_openedPrompts, oldPrompts);
            RecordPromptHistory(oldPrompts, newPrompts);
            Pull();
            _openedPrompts = newPrompts;
            Saved?.Invoke();
        }
        catch (Exception e)
        {
            Core.Log.Error("Importing the settings file failed", e);
            if (before != null && !saved) _settings.Restore(before);
            Warn(Core.UserCopy.TechnicalFallback(saved
                ? "Die Einstellungen wurden übernommen, aber nicht vollständig angewendet. Bitte WhisperShortcut neu starten."
                : "Die Einstellungen konnten nicht übernommen werden.", e.Message));
        }
    }

    private async Task CheckUpdateAsync()
    {
        _updateButton.Enabled = false;
        _updateStatus.Text = "Wird gesucht …";
        _updateStatus.Tone = Tone.Secondary;
        try
        {
            var latest = await _updates.CheckAsync(manual: true);
            if (IsDisposed) return;
            if (latest != null) ShowUpdateFound(latest);
            else
            {
                _updateStatus.Text = $"✓ Version {AppVersion} ist die neueste.";
                _updateStatus.Tone = Tone.Good;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Core.Log.Error($"Update check failed: {e.GetType().Name}");
            if (IsDisposed) return;
            _updateStatus.Text = "Keine Verbindung zu GitHub. Später noch einmal versuchen.";
            _updateStatus.Tone = Tone.Caution;
        }
        if (!IsDisposed) _updateButton.Enabled = true;
    }

    private void ShowUpdateFound(Core.UpdateInfo update)
    {
        _updateStatus.Text = $"Version {update.Version} ist da. „Installieren“ zeigt, was neu ist.";
        _updateStatus.Tone = Tone.Accent;
        _updateButton.Text = "Installieren …";
        _updateButton.Accent = true;
    }

    /// <summary>„Kontextdaten löschen …“: only the usage-log files; prompts, chat commands and settings stay (Windows keeps prompts in settings.json).</summary>
    private void DeleteUsageData()
    {
        if (ChoiceDialog.Ask(this, Core.UsageDataCopy.DeleteHeading, Core.UsageDataCopy.DeleteText,
            new[] { Core.UsageDataCopy.DeleteConfirm, Core.UsageDataCopy.Cancel }, danger: true) != 0) return;
        try
        {
            if (_usage != null) _usage.DeleteAll();
            else Core.UsageLog.DeleteFiles(Core.UsageLog.DefaultDirectory);
            _usageStatus.Text = Core.UsageDataCopy.Deleted;
            _usageStatus.Tone = Tone.Good;
        }
        catch (Exception e)
        {
            Warn(Core.UserCopy.TechnicalFallback("Nicht alles konnte gelöscht werden, vermutlich ist eine Datei noch geöffnet.", e.Message));
        }
    }

    internal (bool Cleanup, bool Tuning, bool ModelRow) DictateAdvancedForTests =>
        (_cleanupCard.Visible, _tuningOnly[1].Visible, _cleanupModelRow.Visible);
    internal void ScrollToDictateAdvancedEndForTests()
    {
        Control last = _tuningOnly[1].Visible ? _tuningOnly[1] : _cleanupCard;
        for (var c = last.Parent; c != null; c = c.Parent)
            if (c is ScrollableControl { AutoScroll: true } scroller) { scroller.ScrollControlIntoView(last); return; }
    }
    internal ToggleSwitch DictateCleanupForTests => _dictateCleanup;
    internal string DictateCleanupModelForTests => _cleanupModel.Text;
    /// <summary>A click on „Erweitert“ under Diktieren.</summary>
    internal void ToggleDictateAdvancedForTests()
    {
        typeof(LinkLabel).GetMethod("OnLinkClicked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(_dictateAdvanced.Toggle, new object[] { new LinkLabelLinkClickedEventArgs(_dictateAdvanced.Toggle.Links[0]) });
        Application.DoEvents();
    }
    internal bool UsageToggleEnabledForTests => _saveUsageData.Enabled;
    internal bool UsagePausedVisibleForTests => _usagePausedRow.Visible;
    internal bool UsageSectionVisibleForTests => _usageCard.Visible;

    private void ResetApp()
    {
        // Mac „Reset app to default?“: everything goes except the API keys (and, there as here, the downloaded models).
        if (ChoiceDialog.Ask(this, "App auf Standard zurücksetzen?",
            "Gelöscht werden alle Einstellungen, das Glossar, die Schnellanweisungen, die Vorlagen, die eigenen Anweisungen mit "
            + "ihren früheren Fassungen, die Nutzungsdaten und das Protokoll. Der Start mit Windows wird abgeschaltet. API-Schlüssel und geladene "
            + "Offline-Modelle bleiben erhalten.\n\n"
            + "Danach beendet sich WhisperShortcut. Beim nächsten Start beginnt es mit der Einführung. Das lässt sich nicht rückgängig machen.",
            new[] { "Zurücksetzen und beenden", "Abbrechen" }, danger: true) != 0) return;
        Core.Log.Info("Settings: reset app");
        StopMicTest();
        // The language model server and the speech model keep files open that the reset has to delete.
        _offline.Dispose();
        AutoStart.Disable();
        try { Core.AppData.ResetKeepingKeysAndModels(_settings); }
        catch (Exception e)
        {
            Warn(Core.UserCopy.TechnicalFallback(
                "Nicht alles konnte gelöscht werden, vermutlich ist eine Datei noch geöffnet. WhisperShortcut beendet sich jetzt; danach den App-Datenordner von Hand löschen.",
                e.Message));
        }
        _discard = true;
        Application.Exit();
    }

    /// <summary>
    /// Starts <c>"&lt;exe&gt;" --uninstall</c>, which asks, quits this app and removes everything. Nothing is closed here:
    /// cancelling in its dialog leaves the app as it is.
    /// </summary>
    private void StartUninstall()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--uninstall") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e)
        {
            Core.Log.Error("Starting the uninstaller failed", e);
            Warn("Das Deinstallieren konnte nicht starten. Du findest WhisperShortcut auch unter Windows → Einstellungen → Apps.");
        }
    }

    private static void OpenFolder(string path)
    {
        try { Directory.CreateDirectory(path); }
        catch (Exception e) { Core.Log.Error($"Creating folder failed: {e.GetType().Name}"); }
        OpenLocal(path);
    }

    private FluentButton LinkButton(string text, string url)
    {
        var button = new FluentButton(text) { MinimumSize = new Size(ButtonWidth, 32) };
        button.Click += (_, _) => OpenWeb(url);
        return button;
    }

    /// <summary>Card with one row: "Tastenkürzel", a description, the hotkey field on the right.</summary>
    private Card KeyCard(HotkeyBox box, string description)
    {
        var card = new Card();
        card.AddRow(SettingRow("Tastenkürzel", description, new FieldFrame(box) { Width = KeyWidth, Dock = DockStyle.None }, KeyWidth, out _));
        return card;
    }

    /// <summary>Controls that hold state but are not shown (the provider and model combos behind the model tiles).</summary>
    /// <summary>For the UI tests: the Schnellanweisungen rows as shown.</summary>
    internal IReadOnlyList<string> QuickTextsForTests => QuickTexts();

    /// <summary>What the Schnellanweisungen rows hold, blank rows included (the binding drops them).</summary>
    private List<string> QuickTexts() => _quick.Select(q => q.Text).ToList();

    /// <summary>
    /// Mac QuickPromptsSection: one row per instruction with its key (Strg+n), „nach oben“ and „entfernen“; at most
    /// <see cref="Core.QuickActionList.Max"/>, one per Strg key.
    /// </summary>
    private void ShowQuick(IReadOnlyList<string> texts)
    {
        _quickRows.SuspendLayout();
        foreach (Control c in _quickRows.Controls.Cast<Control>().ToList()) c.Dispose();
        _quickRows.Controls.Clear();
        _quick.Clear();
        if (texts.Count == 0)
            _quickRows.Controls.Add(Wrap("Noch keine Schnellanweisungen. Leg eine an oder hol die Vorschläge zurück.", 2 * RowPadding, small: true));
        for (int i = 0; i < texts.Count && i < Core.QuickActionList.Max; i++)
        {
            int index = i;
            var box = new TextBox
            {
                MaxLength = Core.QuickActionList.MaxLength, AccessibleName = $"Schnellanweisung {i + 1}", Text = texts[i],
                PlaceholderText = "z. B. Als Arztbrief formulieren",
            };
            _quick.Add(box);
            var row = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0, 0, 0, 6) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int c = 0; c < 3; c++) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(new FieldFrame(box) { Dock = DockStyle.Fill, Margin = new Padding(0) }, 0, 0);
            row.Controls.Add(new ThemedLabel
            {
                Text = $"Strg+{i + 1}", Tone = Tone.Secondary, AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(8, 0, 4, 0),
                AccessibleRole = AccessibleRole.None,
            }, 1, 0);
            var up = IconButton("\uE74A", $"Schnellanweisung {i + 1} nach oben", "Nach oben – eine kleinere Nummer");
            up.Enabled = i > 0;
            up.Click += (_, _) =>
            {
                var list = QuickTexts();
                (list[index - 1], list[index]) = (list[index], list[index - 1]);
                ShowQuick(list);
                _quick[index - 1].Focus();
            };
            var remove = IconButton("\uE738", $"Schnellanweisung {i + 1} entfernen", "Diese Anweisung entfernen");
            remove.Click += (_, _) =>
            {
                var list = QuickTexts();
                list.RemoveAt(index);
                ShowQuick(list);
            };
            row.Controls.Add(up, 2, 0);
            row.Controls.Add(remove, 3, 0);
            _quickRows.Controls.Add(row);
        }
        _quickAdd.Enabled = _quick.Count < Core.QuickActionList.Max;
        new ToolTip().SetToolTip(_quickAdd, _quickAdd.Enabled ? "Eine eigene Anweisung hinzufügen"
            : $"Höchstens {Core.QuickActionList.Max} Anweisungen, eine je Strg-Taste");
        _quickRows.ResumeLayout(true);
        Theme.Apply(_quickRows);
        if (_loaded) FitHints();

        FluentButton IconButton(string glyph, string name, string tip)
        {
            var b = new FluentButton(glyph) { Font = Theme.Icons, AutoSize = false, MinimumSize = new Size(36, 30), Size = new Size(36, 30), Margin = new Padding(4, 0, 0, 0), AccessibleName = name };
            new ToolTip().SetToolTip(b, tip);
            return b;
        }
    }

    private static Panel Hidden(params Control[] controls)
    {
        var holder = new Panel { Visible = false, Size = Size.Empty, Margin = new Padding(0) };
        holder.Controls.AddRange(controls);
        return holder;
    }

    /// <summary>The offline language model's name for the Dictate Prompt tile.</summary>
    private string LocalLlmName => _llmChoice?.SelectedItem is LlmItem item ? item.Llm.DisplayName : "Sprachmodell auf diesem PC";

    /// <summary>One row of the shortcut list: the function, an optional hint, the hotkey field on the right.</summary>
    private TableLayoutPanel KeyRow(string title, string? description, HotkeyBox box) =>
        SettingRow(title, description, new FieldFrame(box) { Width = KeyWidth, Dock = DockStyle.None }, KeyWidth, out _);

    private static FluentCombo ModelChoice(IReadOnlyList<Core.ModelInfo> models, string selected)
    {
        var combo = new FluentCombo { Width = ComboWidth };
        foreach (var m in models) combo.Items.Add(new ModelItem(m));
        combo.SelectedItem = combo.Items.Cast<ModelItem>().FirstOrDefault(i => i.Model.Id == selected) ?? combo.Items[0];
        return combo;
    }

    /// <summary>Model card ("Gemini-Modell" / "OpenAI-Modell") with the chosen model's one-line description under the title.</summary>
    private Card ModelCard(FluentCombo combo, string title, string note)
    {
        combo.AccessibleName = title;
        var card = new Card();
        card.AddRow(SettingRow(title, "", combo, ComboWidth, out var description));
        void Describe() => description.Text = ((ModelItem)combo.SelectedItem!).Model.Description;
        combo.SelectedIndexChanged += (_, _) => Describe();
        Describe();
        var noteBlock = Block();
        noteBlock.Controls.Add(Wrap(note, 2 * RowPadding, small: true));
        card.AddRow(noteBlock);
        return card;
    }

    private sealed record ModelItem(Core.ModelInfo Model)
    {
        public override string ToString() => Model.Name;
    }

    private Card PromptCard(PromptEditor editor, HistoryLink history)
    {
        var block = Block();
        block.Controls.Add(new FieldFrame(editor.Box, multiline: true) { Height = 240 });
        var footer = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editor.State.Anchor = AnchorStyles.Left;
        history.Anchor = AnchorStyles.Right;
        history.Margin = new Padding(0, 4, 20, 0);
        editor.Reset.Anchor = AnchorStyles.Right;
        footer.Controls.Add(editor.State, 0, 0);
        footer.Controls.Add(history, 1, 0);
        footer.Controls.Add(editor.Reset, 2, 0);
        block.Controls.Add(footer);
        var card = new Card();
        card.AddRow(block);
        return card;
    }

    /// <summary>
    /// A system prompt field that shows the default text until the user changes it. Saved as "" while it
    /// equals the default, so a later improvement of the default reaches the user.
    /// </summary>
    private sealed class PromptEditor
    {
        private readonly string _default;
        public TextBox Box { get; }
        public ThemedLabel State { get; } = new() { AutoSize = true, Tone = Tone.Secondary, Margin = new Padding(0, 4, 0, 0) };
        public LinkLabel Reset { get; } = new() { Text = "Standard wiederherstellen", AutoSize = true, Margin = new Padding(0, 4, 0, 0) };

        public PromptEditor(string defaultText, string stored, string name)
        {
            _default = defaultText;
            Box = new TextBox
            {
                Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, AccessibleName = name,
                Text = (stored.Length > 0 ? stored : defaultText).ReplaceLineEndings("\r\n"),
            };
            Box.TextChanged += (_, _) => Update();
            Reset.LinkClicked += (_, _) => Box.Text = _default.ReplaceLineEndings("\r\n");
            Update();
        }

        /// <summary>What to store: "" for the default.</summary>
        public string Value => Core.Settings.CustomOrEmpty(Box.Text, _default);

        /// <summary>Shows a stored value ("" = the default text).</summary>
        public void Show(string stored) => Box.Text = (stored.Length > 0 ? stored : _default).ReplaceLineEndings("\r\n");

        private void Update()
        {
            bool custom = Value.Length > 0;
            State.Text = custom ? "Angepasst" : Box.Text.Trim().Length == 0 ? "Leer: es gilt der Standard" : "Standard";
            Reset.Enabled = custom || Box.Text.Trim().Length == 0;
        }
    }

    /// <summary>
    /// "Frühere Fassungen ▾" under a prompt field, shown only once that field has history. A pick only fills the
    /// field; Save keeps it, and the text it replaced goes into the history, so a restore can be undone the same way.
    /// </summary>
    private sealed class HistoryLink : LinkLabel
    {
        private readonly TextBox _box;
        private readonly Core.PromptHistory _history;
        private readonly Core.PromptField _field;
        private readonly ContextMenuStrip _menu = new() { ShowItemToolTips = true };

        public HistoryLink(TextBox box, Core.PromptHistory history, Core.PromptField field)
        {
            (_box, _history, _field) = (box, history, field);
            Text = "Frühere Fassungen ▾";
            AutoSize = true;
            AccessibleName = "Frühere Fassungen von " + box.AccessibleName;
            LinkClicked += (_, _) => { Theme.Menu(_menu); _menu.Show(this, new Point(0, Height)); };
            Reload();
        }

        /// <summary>Rebuilds the menu from the history; hides the link while there is none.</summary>
        public void Reload()
        {
            var versions = _history.Versions(_field);
            Visible = versions.Count > 0;
            _menu.Items.Clear();
            foreach (var v in versions)
            {
                var item = new ToolStripMenuItem(Label(v))
                {
                    ToolTipText = v.Text.Length > 600 ? v.Text[..600] + " …" : v.Text, AccessibleName = "Fassung bis " + When(v),
                };
                var text = v.Text;
                item.Click += (_, _) => _box.Text = text.ReplaceLineEndings("\r\n");
                _menu.Items.Add(item);
            }
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Einsetzen ersetzt den Text im Feld; er gilt sofort.") { Enabled = false });
        }

        /// <summary>"bis 28.10., 14:32 · first line …": until when the text was the saved one.</summary>
        private static string Label(Core.PromptVersion v)
        {
            var first = v.Text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            return $"bis {When(v)}  ·  {Core.RecentTexts.Preview(first, 50)}";
        }

        private static string When(Core.PromptVersion v)
        {
            var at = v.ReplacedAt.ToLocalTime();
            return at.ToString(at.Year == DateTime.Now.Year ? "dd.MM., HH:mm" : "dd.MM.yyyy, HH:mm");
        }
    }

    /// <summary>Page title, 20 pt like the Windows 11 settings.</summary>
    private static Label PageTitle(string text) => new ThemedLabel
    {
        Text = text, AutoSize = true, Font = Theme.Title, Margin = new Padding(0, 0, 0, 10), UseMnemonic = false,
    };

    // Mac SectionHeader: an accent symbol before each heading. Segoe Fluent Icons / MDL2 glyphs, by heading text.
    // Concurrent: the pages add their own symbols while they are built, and the UI tests build several windows at once.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> SectionIcons = new()
    {
        ["Einführung"] = "\uE7BE", ["Tastenkürzel"] = "\uE765", ["Start"] = "\uE7E8", ["Mikrofon"] = "\uE720", ["Zwischenablage"] = "\uE77F",
        ["Töne"] = "\uE767", ["Modus"] = "\uE8AC", ["Während einer Aufnahme"] = "\uE916", ["Transkriptionsmodell"] = "\uE8D6",
        ["Offline-Modell"] = "\uE896", ["Offline-Sprachmodell"] = "\uE896", ["Satzzeichen"] = "\uE8D2", ["Sprache"] = "\uE774", ["Glossar"] = "\uE82D",
        ["System-Prompt"] = "\uE8BD", ["Modell"] = "\uE950", ["Bildschirminhalt"] = "\uE7F4", ["Schnellanweisungen"] = "\uE945",
        ["Vorlage für neue Texte"] = "\uE8A5", ["Vorlagen"] = "\uE8A5", ["So geht's"] = "\uE897", ["Offline-Modus"] = "\uE839",
        ["Berechtigungen"] = "\uEA18", ["Datenschutz"] = "\uE72E", ["Einführung"] = "\uE734", ["Daten & Zurücksetzen"] = "\uE7B8",
        ["Hilfe und Entwickler"] = "\uE897", ["Danksagungen"] = "\uEB51", ["Verbindung"] = "\uE71B", ["Was KI-Apps dürfen"] = "\uE72E",
        ["Mit Claude verbinden"] = "\uE8F2", ["Änderungen durch KI-Apps"] = "\uE81C",
        ["Google-API-Schlüssel"] = "\uE8D7", ["OpenAI-API-Schlüssel"] = "\uE8D7",
        ["Nutzungsdaten"] = "\uE81C", ["Diktat bereinigen"] = "\uE945",
    };

    /// <summary>
    /// Section heading like the Mac's SectionHeader: accent symbol, heading and, when given, one sentence of subtitle.
    /// </summary>
    private Control Section(string text, bool first = false, string? subtitle = null)
    {
        var head = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(0) };
        if (SectionIcons.TryGetValue(text, out var glyph))
            head.Controls.Add(new ThemedLabel { Text = glyph, Font = Theme.SectionIcon, Tone = Tone.Accent, AutoSize = true, Margin = new Padding(0, 3, 8, 0), UseMnemonic = false });
        head.Controls.Add(new ThemedLabel { Text = text, AutoSize = true, Font = Theme.Section, Margin = new Padding(0), UseMnemonic = false });
        var box = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            Margin = new Padding(0, first ? 6 : 26, 0, 8), Padding = new Padding(0),
        };
        box.Controls.Add(head);
        if (subtitle != null)
        {
            var sub = Wrap(subtitle, 0);
            sub.Margin = new Padding(0, 4, 0, 0);
            box.Controls.Add(sub);
        }
        return box;
    }

    /// <summary>
    /// Mac AdvancedSettingsGroup: rarely needed settings at the end of a page, folded in until „Erweitert“ is clicked.
    /// </summary>
    private (LinkLabel Toggle, Control[] Items) AddAdvanced(TableLayoutPanel page, params Control[] items)
    {
        var toggle = new LinkLabel { Text = "▸ Erweitert", AutoSize = true, Margin = new Padding(0, 26, 0, 4), AccessibleName = "Erweiterte Einstellungen zeigen" };
        page.Controls.Add(toggle);
        foreach (var item in items)
        {
            item.Visible = false;
            page.Controls.Add(item);
        }
        toggle.LinkClicked += (_, _) =>
        {
            bool open = !toggle.Text.StartsWith("▾", StringComparison.Ordinal);
            foreach (var item in items) item.Visible = open;
            toggle.Text = open ? "▾ Erweitert" : "▸ Erweitert";
            toggle.AccessibleName = open ? "Erweiterte Einstellungen verbergen" : "Erweiterte Einstellungen zeigen";
            FitHints();
        };
        return (toggle, items);
    }

    /// <summary>Wrapping secondary text; <paramref name="inset"/> = how much narrower than the page (96 dpi).</summary>
    private Label Wrap(string text, int inset, bool small = false)
    {
        var label = new ThemedLabel
        {
            Text = text, AutoSize = true, Tone = Tone.Secondary, Margin = new Padding(0, 2, 0, 6),
            Font = small ? Theme.Small : Theme.Body,
        };
        Fit(label, inset);
        return label;
    }

    private void Fit(Label label, int inset)
    {
        label.MaximumSize = new Size(560, 0); // replaced by FitHints once the real width is known
        _wraps.Add((label, inset));
    }

    /// <summary>Free-form content inside a card (key field, microphone, prompt editor).</summary>
    private static TableLayoutPanel Block()
    {
        var block = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(RowPadding, 12, RowPadding, 12), Margin = new Padding(0),
        };
        block.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        block.ControlAdded += (_, _) => block.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return block;
    }

    /// <summary>One card row: title and description on the left, the control on the right (Windows 11 settings row).</summary>
    private TableLayoutPanel SettingRow(string title, string? description, Control? right, int rightWidth, out ThemedLabel descriptionLabel)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(RowPadding, 12, RowPadding, 12), Margin = new Padding(0), MinimumSize = new Size(0, 64),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Left };
        var titleLabel = new ThemedLabel { Text = title, AutoSize = true, Margin = new Padding(0) };
        Fit(titleLabel, 2 * RowPadding + rightWidth + RowGap);
        text.Controls.Add(titleLabel);
        descriptionLabel = new ThemedLabel { Text = description ?? "", AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(0, 2, 0, 0), Visible = description != null };
        Fit(descriptionLabel, 2 * RowPadding + rightWidth + RowGap);
        text.Controls.Add(descriptionLabel);
        row.Controls.Add(text, 0, 0);
        if (right != null)
        {
            right.Anchor = AnchorStyles.Right;
            right.Margin = new Padding(RowGap, 0, 0, 0);
            row.Controls.Add(right, 1, 0);
        }
        return row;
    }

    /// <summary>
    /// Mac „So geht's“ (SectionHeader + ShortcutHintRow + callout text): the heading, the line „⌨ Tastenkürzel: Alt+3  Ändern …“
    /// and the steps as plain secondary text, no card. <paramref name="note"/> is a smaller last line.
    /// </summary>
    private void AddHowTo(TableLayoutPanel page, HotkeyBox key, string changeName, IEnumerable<string> lines, string? note = null, bool first = false)
    {
        page.Controls.Add(Section("So geht's", first));
        var keyLine = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        keyLine.Controls.Add(new ThemedLabel { Text = "\uE765", Font = Theme.Icons, Tone = Tone.Secondary, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 8, 0), AccessibleRole = AccessibleRole.None });
        keyLine.Controls.Add(new ThemedLabel { Text = "Tastenkürzel:", Tone = Tone.Secondary, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) });
        var shown = new ThemedLabel { AutoSize = true, Font = Theme.Strong, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 12, 0) };
        void ShowKey()
        {
            bool set = Hotkey.TryParse(key.Value, out var k);
            shown.Text = set ? k.ToDisplayString() : "Nicht festgelegt";
            shown.Font = set ? Theme.Strong : Theme.Body;
            shown.Tone = set ? Tone.Primary : Tone.Secondary;
        }
        key.ValueChanged += ShowKey;
        ShowKey();
        keyLine.Controls.Add(shown);
        var change = new LinkLabel { Text = "Ändern …", AutoSize = true, Anchor = AnchorStyles.Left, AccessibleName = changeName };
        change.LinkClicked += (_, _) => { ShowPage(General); key.Focus(); };
        keyLine.Controls.Add(change);
        page.Controls.Add(keyLine);
        foreach (var line in lines)
        {
            var text = Wrap(line, 0);
            text.Margin = new Padding(0, 0, 0, 6);
            page.Controls.Add(text);
        }
        if (note != null)
        {
            var small = Wrap(note, 0, small: true);
            small.Margin = new Padding(0, 4, 0, 6);
            page.Controls.Add(small);
        }
    }

    /// <summary>Puts <paramref name="badge"/> right of a <see cref="SettingRow"/>'s title (Mac: name + capsule badge).</summary>
    private static void TitleBadge(TableLayoutPanel row, Control badge)
    {
        var text = (FlowLayoutPanel)row.GetControlFromPosition(0, 0)!;
        var title = text.Controls[0];
        var line = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        text.Controls.Remove(title);
        line.Controls.Add(title);
        badge.Margin = new Padding(8, 2, 0, 0);
        line.Controls.Add(badge);
        text.Controls.Add(line);
        text.Controls.SetChildIndex(line, 0);
    }

    /// <summary>An option (online/offline) with its explanation below, as one card row.</summary>
    private TableLayoutPanel OptionRow(OptionButton option, string description)
    {
        var block = Block();
        block.Controls.Add(option);
        var hint = Wrap(description, 2 * RowPadding + 32, small: true);
        hint.Margin = new Padding(32, 0, 0, 0);
        block.Controls.Add(hint);
        return block;
    }

    /// <summary>A fixed key like "Esc", right-aligned in a row.</summary>
    private static Label KeyCap(string keys) => new ThemedLabel { Text = keys, AutoSize = true, Font = Theme.Strong, Tone = Tone.Secondary };

    /// <summary>Field (or combo) filling the width, buttons at its right.</summary>
    private static TableLayoutPanel Row(Control fill, params Control[] right)
    {
        var row = new TableLayoutPanel { ColumnCount = 1 + right.Length, Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fill.Dock = DockStyle.Fill;
        fill.Margin = new Padding(0, 0, 0, 0);
        row.Controls.Add(fill, 0, 0);
        for (int i = 0; i < right.Length; i++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            right[i].Anchor = AnchorStyles.Left;
            right[i].Margin = new Padding(8, 0, 0, 0);
            row.Controls.Add(right[i], i + 1, 0);
        }
        return row;
    }

    private void ReplaceTemplate(string text)
    {
        if (_template.Text.Trim().Length > 0 && _template.Text.Trim() != text.Trim()
            && ChoiceDialog.Ask(this, "Vorlage ersetzen?", "Die jetzige Vorlage wird ersetzt.",
                new[] { "Ersetzen", "Abbrechen" }) != 0) return;
        _template.Text = text.ReplaceLineEndings("\r\n");
    }

    /// <summary>Mac #472: appends a starter list in one edit, skipping terms already there, within the glossary budget.</summary>
    private void AddStarterList(Core.GlossaryStarterList list, Label status)
    {
        var plan = Core.GlossaryStarterLists.Plan(list.Terms, _glossary.Lines);
        if (plan.Added.Count > 0)
        {
            _glossary.Text = string.Join("\r\n", plan.Updated);
            _glossary.SelectionStart = _glossary.TextLength;
            _glossary.ScrollToCaret();
            Core.Log.Info($"GLOSSARY: Added starter list {list.Id}, {plan.Added.Count} terms ({string.Join(", ", plan.Updated.Where(l => l.Trim().Length > 0).Select(l => l.Trim())).Length} chars total)");
        }
        status.Text = Core.GlossaryStarterLists.StatusText(plan.Added.Count, plan.AlreadyThere.Count, plan.DidNotFit.Count);
        status.Visible = true;
    }

    private void UpdateGlossaryCount()
    {
        int n = _glossary.Lines.Count(l => l.Trim().Length > 0);
        _glossaryCount.Text = n switch { 0 => "Noch keine Begriffe", 1 => "1 Begriff", _ => $"{n} Begriffe" };
    }

    // ---------------- API key ----------------

    private void CheckVisibleKeys()
    {
        foreach (var key in new[] { _geminiKey, _openAiKey })
            if (key.Card.Visible && key.Value.Length > 0) _ = key.CheckAsync();
    }

    /// <summary>
    /// A key the check confirmed is saved right away, without waiting for the automatic apply. True when newly saved.
    /// </summary>
    private bool SaveCheckedKey(string key, Core.CloudProvider provider)
    {
        if (key == provider.GetKey(_settings) || !_loaded) return false;
        var snapshot = _settings.Capture();
        provider.SetKey(_settings, key);
        if (!_settings.TrySave(out var error))
        {
            _settings.Restore(snapshot);
            Warn(error ?? Core.UserCopy.TechnicalFallback("Die Einstellungen konnten nicht gespeichert werden.", null));
            return false;
        }
        Core.Log.Info($"{provider.Name} key saved after a successful check");
        // The key is no longer an unsaved change; everything else keeps its state.
        (provider.Engine == Core.Engine.Gemini ? _geminiKeyBinding : _openAiKeyBinding).Commit(_settings);
        _savedHintUntil = Environment.TickCount64 + 3000;
        UpdateSaveState();
        Saved?.Invoke();
        return true;
    }

    /// <summary>What the Google key check says (also used by the welcome tour).</summary>
    internal static (string Text, Tone Tone) GeminiKeyMessage(Core.KeyCheck result) => result switch
    {
        Core.KeyCheck.Ok => ("✓ Schlüssel funktioniert", Tone.Good),
        Core.KeyCheck.Invalid => ("✗ Google kennt diesen Schlüssel nicht. Bitte noch einmal kopieren, ohne Leerzeichen.", Tone.Bad),
        Core.KeyCheck.Forbidden => ("✗ Google kennt den Schlüssel, lässt ihn aber nicht an Gemini. In Google AI Studio einen neuen Schlüssel erstellen.", Tone.Bad),
        Core.KeyCheck.NoConnection => ("Keine Verbindung zu Google. Internet prüfen; gespeichert werden kann trotzdem.", Tone.Caution),
        _ => ("Google hat nicht eindeutig geantwortet. Später noch einmal prüfen.", Tone.Caution),
    };

    /// <summary>What the OpenAI key check says (also used by the welcome tour).</summary>
    internal static (string Text, Tone Tone) OpenAiKeyMessage(Core.KeyCheck result) => result switch
    {
        Core.KeyCheck.Ok => ("✓ Schlüssel funktioniert", Tone.Good),
        Core.KeyCheck.Invalid => ("✗ OpenAI kennt diesen Schlüssel nicht. Bitte noch einmal kopieren, ohne Leerzeichen.", Tone.Bad),
        Core.KeyCheck.Forbidden => ("✗ OpenAI kennt den Schlüssel, er darf aber keine Modelle benutzen. Rechte des Projekts prüfen.", Tone.Bad),
        Core.KeyCheck.NoConnection => ("Keine Verbindung zu OpenAI. Internet prüfen; gespeichert werden kann trotzdem.", Tone.Caution),
        _ => ("OpenAI hat nicht eindeutig geantwortet. Später noch einmal prüfen.", Tone.Caution),
    };

    /// <summary>One API key: the field, Anzeigen / Prüfen, and a check that runs while the key is pasted. Also used by the welcome tour.</summary>
    internal sealed class KeyField : IDisposable
    {
        public TextBox Box { get; }
        public ThemedLabel Status { get; } = new() { AutoSize = true, Margin = new Padding(0, 4, 0, 0), Text = "" };
        /// <summary>Mac APIKeyStatusChip: the short state next to the section heading; <see cref="Status"/> says why.</summary>
        public Pill Badge { get; } = new("Nicht festgelegt", Tone.Secondary);
        public Control Section { get; set; } = null!;
        public Card Card { get; set; } = null!;
        public string Value => Box.Text.Trim();

        private readonly Func<string, CancellationToken, Task<Core.KeyCheck>> _check;
        private readonly Func<Core.KeyCheck, (string Text, Tone Tone)> _message;
        private readonly Func<string, bool> _commit;
        private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 700 };
        private CancellationTokenSource? _cts;

        /// <param name="commit">Saves a key the check confirmed; true when it was not saved before.</param>
        public KeyField(string value, Func<string, CancellationToken, Task<Core.KeyCheck>> check,
            Func<Core.KeyCheck, (string Text, Tone Tone)> message, Func<string, bool> commit)
        {
            _check = check;
            _message = message;
            _commit = commit;
            Box = new TextBox { UseSystemPasswordChar = true, Text = value };
            ShowUnchecked();
            // Pasting a key is the moment to know whether it works.
            Box.TextChanged += (_, _) =>
            {
                SetStatus("", Tone.Secondary);
                ShowUnchecked();
                _debounce.Stop();
                if (Value.Length >= 20) _debounce.Start();
            };
            _debounce.Tick += (_, _) => { _debounce.Stop(); _ = CheckAsync(); };
        }

        public async Task CheckAsync()
        {
            _cts?.Cancel();
            var cts = _cts = new CancellationTokenSource();
            string key = Value;
            if (key.Length == 0)
            {
                SetStatus("", Tone.Secondary);
                ShowUnchecked();
                return;
            }
            SetStatus("Wird geprüft …", Tone.Secondary);
            Badge.Set("Wird geprüft …", Tone.Secondary);
            Core.KeyCheck result;
            try { result = await _check(key, cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                Core.Log.Error($"Key check failed: {e.GetType().Name}");
                result = Core.KeyCheck.Other;
            }
            if (cts.IsCancellationRequested || Box.IsDisposed) return;
            var (text, tone) = _message(result);
            // Value may have changed while Google answered: only the key that was checked is saved.
            if (result == Core.KeyCheck.Ok && key == Value && _commit(key)) text = "✓ Schlüssel funktioniert und ist gespeichert";
            SetStatus(text, tone);
            var (badge, badgeTone, glyph) = BadgeFor(result);
            Badge.Set(badge, badgeTone, glyph);
        }

        /// <summary>Mac APIKeyStatus: connected, invalid, or present but not verified (no connection, odd answer).</summary>
        internal static (string Text, Tone Tone, string Glyph) BadgeFor(Core.KeyCheck result) => result switch
        {
            Core.KeyCheck.Ok => ("Verbunden", Tone.Good, "\uE73E"),
            Core.KeyCheck.Invalid or Core.KeyCheck.Forbidden => ("Ungültiger Schlüssel", Tone.Bad, "\uE711"),
            _ => ("Nicht geprüft", Tone.Caution, "\uE9CE"),
        };

        /// <summary>Before a check: „Nicht festgelegt“ for an empty field, otherwise „Nicht geprüft“.</summary>
        private void ShowUnchecked()
        {
            if (Value.Length == 0) Badge.Set("Nicht festgelegt", Tone.Secondary);
            else Badge.Set("Nicht geprüft", Tone.Secondary);
        }

        private void SetStatus(string text, Tone tone)
        {
            Status.Text = text;
            Status.Tone = tone;
            Status.Visible = text.Length > 0;
        }

        public void Dispose()
        {
            _debounce.Dispose();
            _cts?.Cancel();
            Badge.Dispose(); // the tour shows no badge, so nothing else disposes it there
        }
    }

    /// <summary>
    /// Mac APIKeyEntrySection: heading with the status capsule at its right, the field with the provider's key prefix as
    /// placeholder and an eye to show the key, then the help links. Windows adds „Prüfen“ and a line that says why.
    /// </summary>
    private void AddKeyCard(Control page, KeyField key, string title, string note, string placeholder, params (string Text, string Url)[] links)
    {
        var head = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Margin = new Padding(0), Padding = new Padding(0) };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var section = Section(title);
        head.Controls.Add(section, 0, 0);
        key.Badge.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        key.Badge.Margin = new Padding(12, 0, 0, section.Margin.Bottom + 2);
        head.Controls.Add(key.Badge, 1, 0);
        key.Section = head;
        page.Controls.Add(head);
        key.Box.AccessibleName = title;
        key.Box.PlaceholderText = placeholder;
        const string ShowGlyph = "\uE7B3", HideGlyph = "\uED1A";
        var show = new FluentButton(ShowGlyph) { Font = Theme.Icons, AutoSize = false, MinimumSize = new Size(40, 32), Size = new Size(40, 32), AccessibleName = "API-Schlüssel anzeigen" };
        var tip = new ToolTip();
        tip.SetToolTip(show, "API-Schlüssel anzeigen");
        show.Disposed += (_, _) => tip.Dispose();
        show.Click += (_, _) =>
        {
            key.Box.UseSystemPasswordChar = !key.Box.UseSystemPasswordChar;
            bool hidden = key.Box.UseSystemPasswordChar;
            show.Text = hidden ? ShowGlyph : HideGlyph;
            show.AccessibleName = hidden ? "API-Schlüssel anzeigen" : "API-Schlüssel ausblenden";
            tip.SetToolTip(show, show.AccessibleName);
        };
        var check = new FluentButton("Prüfen") { MinimumSize = new Size(100, 32), AccessibleName = title + " prüfen" };
        check.Click += (_, _) => _ = key.CheckAsync();
        var block = Block();
        block.Controls.Add(Row(new FieldFrame(key.Box), show, check));
        Fit(key.Status, 2 * RowPadding);
        block.Controls.Add(key.Status);
        block.Controls.Add(Wrap(note, 2 * RowPadding, small: true));
        foreach (var (text, url) in links)
        {
            var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
            link.LinkClicked += (_, _) => OpenWeb(url);
            block.Controls.Add(link);
        }
        key.Card = new Card();
        key.Card.AddRow(block);
        page.Controls.Add(key.Card);
    }

    private static FluentCombo EngineChoice(Core.Engine selected, string name, string localLabel)
    {
        var combo = new FluentCombo { Width = ComboWidth, AccessibleName = name };
        foreach (var c in Core.Choices.Engine.All)
            combo.Items.Add(new ChoiceItem<Core.Engine>(c.Value, c.Value == Core.Engine.Local ? localLabel : c.Label));
        combo.SelectedItem = combo.Items.Cast<ChoiceItem<Core.Engine>>().First(i => i.Value == selected);
        return combo;
    }

    private static Core.Engine SelectedEngine(FluentCombo combo) => ((ChoiceItem<Core.Engine>)combo.SelectedItem!).Value;

    /// <summary>Fills a combo from a choice table (its order and labels) and selects <paramref name="selected"/>.</summary>
    private static void FillChoices<T>(FluentCombo combo, Core.ChoiceSet<T> set, T selected)
    {
        foreach (var c in set.All) combo.Items.Add(new ChoiceItem<T>(c.Value, c.Label));
        combo.SelectedItem = combo.Items.Cast<ChoiceItem<T>>().First(i => EqualityComparer<T>.Default.Equals(i.Value, selected));
    }

    /// <summary>A combo entry: the stored value and its German label.</summary>
    private sealed record ChoiceItem<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private string SelectedLanguage => ((ChoiceItem<string>)_language.SelectedItem!).Value;
    private double SelectedTemperature => ((ChoiceItem<double>)_temperature.SelectedItem!).Value;
    private string SelectedThinking => ((ChoiceItem<string>)_thinking.SelectedItem!).Value;

    private Core.ClipboardAfterPaste SelectedAfterPaste => ((ChoiceItem<Core.ClipboardAfterPaste>)_afterPaste.SelectedItem!).Value;

    private Core.PunctuationMode SelectedPunctuation => ((ChoiceItem<Core.PunctuationMode>)_punctuation.SelectedItem!).Value;

    private Core.DictateMode SelectedDictateMode => ((ChoiceItem<Core.DictateMode>)_dictateMode.SelectedItem!).Value;

    /// <summary>
    /// Modus caption, or the orange note when Live is chosen but cannot start (Mac liveUnavailableWarning). Recomputed on
    /// every model, provider, offline or download change, so switching the model below updates it at once.
    /// </summary>
    private void UpdateDictateMode()
    {
        if (IsDisposed) return;
        bool offlineSpeech = !_onlineMode.Checked || _dictateStep.SelectedEngine == Core.Engine.Local;
        var reason = SelectedDictateMode == Core.DictateMode.Live
            ? Core.LiveDictation.UnavailableReason(duringMeeting: false, offlineSpeech, OfflineEngine.SpeechInstalled)
            : null;
        string caption = SelectedDictateMode == Core.DictateMode.Dictate
            ? "Der Text wird eingefügt, wenn du stoppst."
            : reason == null ? "Der Text erscheint nach jeder Pause am Cursor, offline transkribiert von Parakeet." : "";
        if (_dictateModeText.Text != caption) _dictateModeText.Text = caption;
        _dictateModeText.Visible = caption.Length > 0;
        if (reason is { } why)
        {
            // The message points to Einstellungen → Diktieren, which is this page (Mac: "Select it below").
            _liveWarningText.Text = why == Core.LiveUnavailable.NotParakeet
                ? "Live diktieren funktioniert mit dem Offline-Modell Parakeet. Wähle es unten aus."
                : Core.LiveDictation.Message(why);
            _useParakeet.Visible = why == Core.LiveUnavailable.NotParakeet && OfflineEngine.SpeechInstalled;
        }
        _liveWarning.Visible = reason != null;
    }

    // ---------------- microphone ----------------

    private sealed record MicItem(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    private bool _refillingMics;

    private void FillMicrophones(string? selected)
    {
        var names = Microphones.Names();
        _mic.Items.Add(new MicItem("", "Windows-Standard"));
        foreach (var name in names) _mic.Items.Add(new MicItem(name, name));
        var items = _mic.Items.Cast<MicItem>().ToList();
        int found = Core.MicMatch.Find(selected, names);
        var match = found >= 0
            ? items.First(i => i.Value == names[found])
            : items.FirstOrDefault(i => i.Value == (selected ?? ""));
        if (match == null)
        {
            // Headset unplugged: keep the choice instead of silently switching to the default.
            match = new MicItem(selected!, $"{selected} (nicht angeschlossen, solange gilt Windows-Standard)");
            _mic.Items.Add(match);
        }
        _mic.SelectedItem = match;
    }

    private void RefreshMicrophones()
    {
        var selected = _mic.SelectedItem is MicItem current ? current.Value : "";
        var names = Microphones.Names();
        var wanted = new List<MicItem> { new("", "Windows-Standard") };
        wanted.AddRange(names.Select(n => new MicItem(n, n)));
        int found = Core.MicMatch.Find(selected, names);
        if (found >= 0)
            selected = names[found];
        else if (!wanted.Any(i => i.Value == selected))
            wanted.Add(new MicItem(selected, $"{selected} (nicht angeschlossen, solange gilt Windows-Standard)"));
        if (wanted.SequenceEqual(_mic.Items.Cast<MicItem>())) return; // same devices: leave everything untouched
        _refillingMics = true;
        try
        {
            _mic.Items.Clear();
            foreach (var item in wanted) _mic.Items.Add(item);
            _mic.SelectedItem = wanted.First(i => i.Value == selected);
        }
        finally { _refillingMics = false; }
    }

    private string SelectedMicrophone => ((MicItem)_mic.SelectedItem!).Value;

    private void ToggleMicTest()
    {
        if (_probe != null)
        {
            StopMicTest();
            return;
        }
        try
        {
            _probe = new LevelProbe(SelectedMicrophone);
            _probe.Start();
        }
        catch (Exception e)
        {
            Core.Log.Error($"Mic test failed: {e.GetType().Name}");
            _probe?.Dispose();
            _probe = null;
            Warn(e is MicrophoneUnavailableException ? e.Message : Core.UserCopy.TechnicalFallback("Das Mikrofon lässt sich nicht öffnen.", e.Message));
            return;
        }
        _micTest.Text = "Stopp";
        _micTest.AccessibleName = Core.UserCopy.MicTestStopAccessibleName;
        _micMeter.Value = 0;
        _micMeter.Visible = true;
        _meterTimer.Start();
    }

    private void StopMicTest()
    {
        _meterTimer.Stop();
        _probe?.Dispose();
        _probe = null;
        if (IsDisposed) return;
        _micTest.Text = "Testen";
        _micTest.AccessibleName = Core.UserCopy.MicTestAccessibleName;
        _micMeter.Visible = false;
    }

    // ---------------- offline models ----------------

    private Core.LocalLlm SelectedLlmChoice => ((LlmItem)_llmChoice.SelectedItem!).Llm;

    // ---------------- "Nur Diktat" ----------------

    private bool DictationOnlyOn => _settings.DictationOnlyMode;

    /// <summary>Konten stays while dictation runs in the cloud: that page holds its key.</summary>
    private bool SpeechIsCloud => _onlineMode.Checked && _dictateStep.SelectedEngine != Core.Engine.Local;

    private IReadOnlySet<Core.SettingsNavPage> VisibleNav() =>
        Core.DictationOnly.VisiblePages(Pages.Select(p => p.Nav), DictationOnlyOn, SpeechIsCloud).ToHashSet();

    /// <summary>The pages the navigation shows (tests).</summary>
    internal IReadOnlyList<string> VisibleNavPagesForTests => Pages.Where(p => _navShown.Contains(p.Nav)).Select(p => p.Name).ToList();

    /// <summary>Places the navigation: hidden pages and a section left without a page take no room (Mac visibleTabs).</summary>
    private void LayoutNav(bool scaled)
    {
        int S(int v) => scaled ? LogicalToDeviceUnits(v) : v;
        var visible = VisibleNav();
        _navShown = visible;
        int y = 56;
        bool any = false;
        for (int i = 0; i < _navRows.Count; i++)
        {
            var (page, header, item) = _navRows[i];
            if (header != null)
            {
                bool shown = false;
                for (int k = i; k < _navRows.Count && (k == i || _navRows[k].Header == null); k++) shown |= visible.Contains(_navRows[k].Page);
                header.Visible = shown;
                if (shown)
                {
                    if (any) y += 8;
                    header.Location = new Point(S(22), S(y));
                    y += 24;
                }
            }
            item.Visible = visible.Contains(page);
            if (item.Visible)
            {
                item.Location = new Point(S(8), S(y));
                y += 40;
                any = true;
            }
        }
    }

    private void ShowDictationOnlyNote(string? text, Tone tone)
    {
        _dictationOnlyNote.Text = text ?? "";
        _dictationOnlyNote.Tone = tone;
        _dictationOnlyCard.SetRowVisible(_dictationOnlyNoteRow, text != null);
    }

    /// <summary>
    /// Hides what "Nur Diktat" hides: the keys that do not register, the Diktieren sections that are not part of the reduced
    /// page (Mac SpeechToTextSettingsTab), and the pages. Never changes a value. Called whenever the mode, or what Konten depends on, may have changed.
    /// </summary>
    private void ApplyDictationOnly()
    {
        bool on = DictationOnlyOn;
        foreach (var (card, row) in _dictationOnlyKeyRows) card.SetRowVisible(row, !on);
        // „Weitere Tastenkürzel“ only while one of its rows can show.
        bool anyFolded = _moreKeysCard.Controls.Count > 0 && (!on || _moreKeysOutsideDictationOnly);
        _moreKeysToggle.Visible = anyFolded;
        if (!anyFolded) _moreKeysCard.Visible = false;
        foreach (var c in _dictationOnlyHidden) c.Visible = !on;
        if (on)
        {
            _dictateAdvanced.Toggle.Text = "▸ Erweitert";
            _dictateAdvanced.Toggle.AccessibleName = "Erweiterte Einstellungen zeigen";
        }
        UpdateEngineSections();
        LayoutNav(scaled: IsHandleCreated);
        if (_nav.FirstOrDefault(n => n.Selected) is { } sel && !sel.Visible) ShowPage(General);
        FitHints();
    }

    /// <summary>
    /// Diktieren sections that depend on the speech engine and on "Nur Diktat": Sprache only for OpenAI (Mac: hidden for Gemini),
    /// Erweitert only for cloud speech, in it „Diktat bereinigen“ for both providers (Mac cleanupSection) and „Genauigkeit“
    /// only for Gemini (Mac tuningSection). None of it in "Nur Diktat".
    /// </summary>
    private void UpdateEngineSections()
    {
        // WHY: the model picker is filled (and calls this) before these sections and the offline switch exist.
        if (_onlineMode == null || _promptGroup == null) return;
        bool online = _onlineMode.Checked, full = !DictationOnlyOn;
        foreach (var c in _languageOnly) c.Visible = full && online && _dictateStep.SelectedEngine == Core.Engine.OpenAI;
        var cleanupModel = full && online ? Core.DictationCleanup.ModelNameFor(_dictateStep.SelectedEngine) : null;
        bool tuning = full && online && _dictateStep.SelectedEngine == Core.Engine.Gemini;
        _dictateAdvanced.Toggle.Visible = cleanupModel != null;
        bool advancedOpen = _dictateAdvanced.Toggle.Text.StartsWith("▾", StringComparison.Ordinal);
        foreach (var c in _cleanupOnly) c.Visible = cleanupModel != null && advancedOpen;
        foreach (var c in _tuningOnly) c.Visible = tuning && advancedOpen;
        if (cleanupModel != null) _cleanupModel.Text = $"Textmodell: {cleanupModel}";
        _cleanupCard.SetRowVisible(_cleanupModelRow, _dictateCleanup.Checked);

        // Only Gemini reads the Diktieren system prompt. For the others the Glossary is the only lever: it comes first,
        // the prompt folds away behind „System-Prompt – von X nicht genutzt“ with a note (Mac systemPromptIgnoredReason).
        // Gemini 3.5 Transcribe takes audio only: neither the prompt nor the Glossary reaches it (Mac systemPromptIgnoredReason).
        bool audioOnly = online && _dictateStep.SelectedEngine == Core.Engine.Gemini
            && Core.GeminiModels.IsAudioOnly(SelectedModel(_dictateStep.Gemini));
        bool promptRead = online && _dictateStep.SelectedEngine == Core.Engine.Gemini && !audioOnly;
        var (promptSection, toggle, hint, card, ignored) = (_promptGroup[0], _promptGroup[1], _promptGroup[2], _promptGroup[3], _promptGroup[4]);
        var page = (TableLayoutPanel)card.Parent!;
        int at = _glossaryGroup.Concat(_promptGroup).Min(c => page.Controls.GetChildIndex(c));
        foreach (var c in promptRead ? _promptGroup.Concat(_glossaryGroup) : _glossaryGroup.Concat(_promptGroup))
            page.Controls.SetChildIndex(c, at++);
        string model = DictateModelName();
        promptSection.Visible = full && promptRead;
        toggle.Visible = full && !promptRead;
        hint.Visible = card.Visible = full && (promptRead || _dictatePromptOpen);
        ignored.Visible = full && !promptRead;
        _dictatePromptToggle.Text = $"{(_dictatePromptOpen ? "▾" : "▸")} System-Prompt – von {model} nicht genutzt";
        _dictatePromptToggle.AccessibleName = _dictatePromptOpen ? "System-Prompt verbergen" : "System-Prompt zeigen";
        _dictatePromptIgnored.Text = audioOnly
            ? $"{model} ignoriert den System-Prompt: Es ist ein reines Spracherkennungsmodell, das nur Audio annimmt. Auch dein Glossar "
              + "wird nicht mitgeschickt, und Regeln zu Füllwörtern, Satzzeichen und Formatierung wirken nicht. Wähl ein anderes "
              + "Gemini-Modell, wenn Prompt und Glossar beachtet werden sollen."
            : $"{model} ignoriert den System-Prompt, er gilt nur für Gemini. Regeln zu Füllwörtern, Satzzeichen "
              + "und Formatierung wirken nicht; dein Glossar gilt weiterhin. Wähl ein Gemini-Modell, wenn der Prompt beachtet werden soll.";
    }

    /// <summary>The speech model Diktieren uses now, by its picker name (offline: the local one).</summary>
    private string DictateModelName()
    {
        bool offline = !_onlineMode.Checked;
        var picker = _pickers.FirstOrDefault(x => x.Engine == _dictateStep.Engine);
        if (picker == null) return "Dieses Modell";
        var models = picker.Models();
        var model = offline ? models.FirstOrDefault(m => m.Engine == Core.Engine.Local) : Current(picker, models);
        return model?.Name ?? "Dieses Modell";
    }

    /// <summary>
    /// Mac ShortcutHintRow: „⌨ {label} Alt+G  Ändern …“ in one line; „Ändern …“ jumps to the key under Allgemein.
    /// </summary>
    private FlowLayoutPanel KeyHintLine(string label, HotkeyBox key, string changeName)
    {
        var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
        line.Controls.Add(new ThemedLabel { Text = "\uE765", Font = Theme.Icons, Tone = Tone.Secondary, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 8, 0), AccessibleRole = AccessibleRole.None });
        line.Controls.Add(new ThemedLabel { Text = label, Tone = Tone.Secondary, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) });
        var shown = new ThemedLabel { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 12, 0) };
        void ShowKey()
        {
            bool set = Hotkey.TryParse(key.Value, out var k);
            shown.Text = set ? k.ToDisplayString() : "Nicht festgelegt";
            shown.Font = set ? Theme.Strong : Theme.Body;
            shown.Tone = set ? Tone.Primary : Tone.Secondary;
        }
        key.ValueChanged += ShowKey;
        ShowKey();
        line.Controls.Add(shown);
        var change = new LinkLabel { Text = "Ändern …", AutoSize = true, Anchor = AnchorStyles.Left, AccessibleName = changeName };
        change.LinkClicked += (_, _) => { ShowPage(General); key.Focus(); };
        line.Controls.Add(change);
        return line;
    }

    /// <summary>Online shows the key, offline a summary of the models. Hidden, not greyed out: one way of working at a time.</summary>
    private void UpdateMode()
    {
        SuspendLayout();
        bool online = _onlineMode.Checked;
        var engines = online ? new[] { _dictateStep.SelectedEngine, _promptStep.SelectedEngine } : new[] { Core.Engine.Local };
        foreach (var c in _engineOnly) c.Visible = online;
        bool offlineSpeech = !online || _dictateStep.SelectedEngine == Core.Engine.Local;
        foreach (var c in _punctuationOnly) c.Visible = offlineSpeech;
        UpdateEngineSections();
        UpdateDictateMode();
        bool openAiSpeech = online && _dictateStep.SelectedEngine == Core.Engine.OpenAI;
        bool openAiText = online && _promptStep.SelectedEngine == Core.Engine.OpenAI;
        (_dictateGeminiCard.Visible, _dictateOpenAiCard.Visible) = (!openAiSpeech, openAiSpeech);
        (_promptGeminiCard.Visible, _promptOpenAiCard.Visible) = (!openAiText, openAiText);
        bool shotsPossible = online && _promptStep.SelectedEngine != Core.Engine.Local;
        _sendScreenshots.Enabled = _screenshotKey.Enabled = shotsPossible;
        _screenshotOff.Visible = !shotsPossible;
        // Gemini online hears the instruction itself, without the Glossary (PromptSpeechNote): then no link.
        _promptGlossaryLink.Visible = !online || _promptStep.SelectedEngine != Core.Engine.Gemini;
        _offlineState.Text = _offlineMode.Checked
            ? "Der Offline-Modus ist an: Aufnahmen und Texte bleiben auf diesem PC. Beides muss einmal geladen sein."
            : _dictateStep.SelectedEngine == Core.Engine.Local && _promptStep.SelectedEngine != Core.Engine.Local
                ? "Die Spracherkennung läuft auf diesem PC, Texte gehen online. Nur die Spracherkennung muss geladen sein."
            : _promptStep.SelectedEngine == Core.Engine.Local && _dictateStep.SelectedEngine != Core.Engine.Local
                ? "Texte werden auf diesem PC bearbeitet, die Spracherkennung läuft online. Dafür muss das Sprachmodell geladen sein."
            : "Der Offline-Modus ist aus. Die Modelle lassen sich schon vorher laden (Diktieren, Dictate Prompt).";
        // Mac: the switch keeps its value and is disabled while Offline Mode pauses the log.
        if (_usageCard != null)
        {
            _saveUsageData.Enabled = !_offlineMode.Checked;
            _usageCard.SetRowVisible(_usagePausedRow, _offlineMode.Checked);
        }
        ApplyDictationOnly();
        ResumeLayout(true);
    }

    private void ToggleDownload(string id, IReadOnlyList<Core.OfflineComponent> components)
    {
        var running = _offline.CurrentDownload;
        if (running != null)
        {
            if (running.Id == id) running.Cancel.Cancel();
            return;
        }
        _offline.StartDownload(id, components);
    }

    private void RemoveModel(Core.OfflineComponent component, string name)
    {
        if (Core.AppIdentity.Current.IsDev)
        {
            Warn(Core.AppIdentity.OfflineDeleteLockedReason);
            return;
        }
        if (ChoiceDialog.Ask(this, "Modell entfernen?", $"{name} wird von diesem PC gelöscht. Für den Offline-Modus muss es danach neu geladen werden.",
                new[] { "Entfernen", "Abbrechen" }, danger: true) != 0) return;
        try { _offline.Delete(component); }
        catch (Exception e)
        {
            Core.Log.Error("Deleting model failed", e);
            Warn(Core.UserCopy.TechnicalFallback("Das Modell konnte nicht gelöscht werden.", e.Message));
        }
        UpdateModelRows();
    }

    private void UpdateModelRows()
    {
        if (IsDisposed) return;
        var download = _offline.CurrentDownload;
        var llm = SelectedLlmChoice;
        var llmParts = new[] { Core.OfflineCatalog.LlamaServer(OfflineEngine.Arch), llm.Component };
        bool speechReady = OfflineEngine.SpeechInstalled, llmReady = OfflineEngine.LlmInstalled(llm);
        UpdateRow(_speechRow, "speech", speechReady, ComponentSize(Core.OfflineCatalog.Parakeet), download);
        UpdateRow(_llmRow, "llm", llmReady, llmParts.Sum(ComponentSize), download);
        // WHY: this runs on every download progress tick. Rebuilding the tiles relayouts the whole page and froze the
        // window during a download; the tiles only show installed or not, so refresh only when that changes.
        var pickerState = (speechReady, llmReady, llm.Component.Id);
        if (pickerState != _pickerModelState)
        {
            _pickerModelState = pickerState;
            RefreshPickers();
            UpdateDictateMode(); // "Parakeet verwenden" appears once Parakeet is on this PC
        }
        _llmChoice.Enabled = download?.Id != "llm";
    }

    private void UpdateRow(ModelRow row, string id, bool installed, long size, OfflineEngine.Download? download)
    {
        bool mine = download?.Id == id;
        string? error = _offline.LastFinished is { Error: { } e } last && last.Id == id ? e : null;
        var status = Core.OfflineDownloadStatus.For(installed, mine, download != null && !mine, download?.Fraction ?? 0,
            size, error, Core.OfflineRowOptions.Settings(Core.AppIdentity.Current.IsDev));
        // WHY: this runs on every download tick. On a page that is not in front, setting Visible = true lays out the
        // whole page each time even when nothing changed (about 120 ms), so the window froze during a download.
        if (Equals(row.Shown, status)) return;
        row.Shown = status;
        row.Progress.Visible = status.ShowProgress;
        row.Remove.Visible = status.RemoveVisible;
        row.Remove.Enabled = status.RemoveEnabled;
        row.Action.Visible = status.ActionVisible;
        row.Action.Enabled = status.ActionEnabled;
        row.Action.Text = status.ActionText;
        if (status.ShowProgress) row.Progress.Value = status.Progress;
        row.SetStatus(status.Text, Theme.ToneOf(status.Tone));
    }

    private static long ComponentSize(Core.OfflineComponent c) => c.Files.Sum(f => f.Size);

    private sealed record LlmItem(Core.LocalLlm Llm, bool Recommended)
    {
        public override string ToString() => $"{Llm.DisplayName}{(Recommended ? " (empfohlen für diesen PC)" : "")} – {Llm.Description}";
    }

    /// <summary>One model as a card row: name, status line, Laden/Abbrechen button, progress bar, "Entfernen" link.</summary>
    private sealed class ModelRow : TableLayoutPanel
    {
        private readonly ThemedLabel _status;
        public FluentButton Action { get; }
        /// <summary>The state last drawn (UpdateRow skips identical ticks).</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public object? Shown { get; set; }
        public LinkLabel Remove { get; }
        public Bar Progress { get; }

        public ModelRow(string title, string? subtitle, SettingsForm form)
        {
            ColumnCount = 2;
            Dock = DockStyle.Top;
            AutoSize = true;
            Padding = new Padding(RowPadding, 12, RowPadding, 12);
            Margin = new Padding(0);
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0), Dock = DockStyle.Fill };
            text.Controls.Add(new ThemedLabel { Text = title, AutoSize = true, Font = Theme.Strong, Margin = new Padding(0) });
            if (subtitle != null)
            {
                var sub = new ThemedLabel { Text = subtitle, AutoSize = true, Tone = Tone.Secondary, Font = Theme.Small, Margin = new Padding(0, 2, 0, 0) };
                form.Fit(sub, 2 * RowPadding + ButtonWidth + RowGap);
                text.Controls.Add(sub);
            }
            _status = new ThemedLabel { AutoSize = true, Font = Theme.Small, Margin = new Padding(0, 4, 0, 0) };
            form.Fit(_status, 2 * RowPadding + ButtonWidth + RowGap);
            text.Controls.Add(_status);

            Action = new FluentButton("Laden") { MinimumSize = new Size(ButtonWidth, 32), Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(RowGap, 2, 0, 0) };
            Remove = new LinkLabel { Text = "Entfernen", AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(RowGap, 8, 0, 0) };
            var actions = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Right | AnchorStyles.Top };
            actions.Controls.Add(Action);
            actions.Controls.Add(Remove);

            Progress = new Bar(level: false) { Margin = new Padding(0, 10, 0, 0), Visible = false };

            Controls.Add(text, 0, 0);
            Controls.Add(actions, 1, 0);
            Controls.Add(Progress, 0, 1);
            SetColumnSpan(Progress, 2);
        }

        public void SetStatus(string text, Tone tone)
        {
            _status.Text = text;
            _status.Tone = tone;
        }
    }

    private void FitHints()
    {
        // The AI-apps page refreshes while the constructor still builds the pages; the resize after the
        // window is laid out fits the hints then.
        if (_pageHost is null) return;
        // Page padding (72 at 96 dpi) and a possible scroll bar.
        int width = _pageHost.ClientSize.Width - LogicalToDeviceUnits(72) - SystemInformation.VerticalScrollBarWidth;
        var changed = _wraps
            .Select(w => (w.Label, Size: new Size(Math.Max(width - LogicalToDeviceUnits(w.Inset), LogicalToDeviceUnits(200)), 0)))
            .Where(w => w.Label.MaximumSize != w.Size)
            .ToList();
        if (changed.Count == 0) return;
        // WHY batched: every new MaximumSize re-lays out the nested auto-size tables of all pages, about a
        // hundred times on the first open (2 s). Batched, each container lays out once, children first.
        LayoutBatch.Run(_pageHost, () => { foreach (var (label, size) in changed) label.MaximumSize = size; });
    }

    // ---------------- save / close ----------------

    private static string SelectedModel(FluentCombo combo) => ((ModelItem)combo.SelectedItem!).Model.Id;

    private static Keys ToKeys(Hotkey h) => h.Key
        | ((h.Modifiers & NativeMethods.MOD_CONTROL) != 0 ? Keys.Control : 0)
        | ((h.Modifiers & NativeMethods.MOD_ALT) != 0 ? Keys.Alt : 0)
        | ((h.Modifiers & NativeMethods.MOD_SHIFT) != 0 ? Keys.Shift : 0);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (IsPageShortcut(keyData, out int step))
        {
            ShowAdjacentPage(step);
            return true;
        }
        if (ActiveControl is NavItem && keyData is Keys.Down or Keys.Right)
        {
            ShowAdjacentPage(1);
            return true;
        }
        if (ActiveControl is NavItem && keyData is Keys.Up or Keys.Left)
        {
            ShowAdjacentPage(-1);
            return true;
        }
        // The open-settings hotkey closes the window again (Mac toggleSettings). The global hotkeys are off only while a
        // hotkey field is focused, so this branch is a fallback (e.g. a registration that failed); a hotkey field records the key instead.
        if (ActiveControl is not HotkeyBox && Hotkey.TryParse(_settings.ActiveKey(Core.HotkeyAction.OpenSettings), out var toggle)
            && keyData == ToKeys(toggle))
        {
            Close();
            return true;
        }
        // Esc out of habit must not throw away typed glossary terms: close the way the X does.
        // Hotkey fields record Esc themselves, an open dropdown closes itself.
        if (keyData == Keys.Escape && ActiveControl is not HotkeyBox && ActiveControl is not ComboBox { DroppedDown: true })
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static bool IsPageShortcut(Keys keyData, out int step)
    {
        if (keyData is (Keys.Control | Keys.Tab) or (Keys.Control | Keys.Next))
        {
            step = 1;
            return true;
        }
        if (keyData is (Keys.Control | Keys.Shift | Keys.Tab) or (Keys.Control | Keys.PageUp))
        {
            step = -1;
            return true;
        }
        step = 0;
        return false;
    }

    private void ShowAdjacentPage(int step)
    {
        var visible = VisibleNav();
        var names = Pages.Where(p => visible.Contains(p.Nav)).Select(p => p.Name).ToArray();
        int current = Array.FindIndex(names, n => _nav.Any(item => item.Selected && item.Text == n));
        if (current < 0) current = 0;
        int next = Core.UserCopy.NextPage(current, names.Length, step);
        ShowPage(names[next]);
        _nav.FirstOrDefault(n => n.Text == names[next])?.Focus();
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_discard || !_loaded) return;
        if (PollBindings(out bool moved) && (moved || !_holdSave)) TrySave();
        if (_keyProblem == null || e.CloseReason != CloseReason.UserClosing) return;
        if (ChoiceDialog.Ask(this, "Kürzel nicht übernommen", _keyProblem + " Es gelten weiter die bisherigen Kürzel.",
                new[] { "Trotzdem schließen", "Zurück" }) != 0)
            e.Cancel = true;
    }

    /// <summary>Status line at the bottom: a shortcut that was not taken over, just saved, or nothing.</summary>
    private void UpdateSaveState()
    {
        var (text, tone, visible) = _keyProblem != null ? ("⚠ " + _keyProblem, Tone.Bad, true)
            : _lastSaveError != null ? ("⚠ " + _lastSaveError, Tone.Bad, true)
            : ("✓ Gespeichert", Tone.Good, Environment.TickCount64 < _savedHintUntil);
        if (_dirty.Text != text) _dirty.Text = text;
        _dirty.Tone = tone;
        _dirty.Visible = visible;
    }

    /// <summary>Why the shortcuts cannot be taken over as they are, or null: what the fields show against everything the tray would register.</summary>
    private string? KeyProblem() =>
        Core.HotkeySlots.Check(_settings, new Core.HotkeyOverrides(BoxValue, _templates, _rightCtrl.Checked)) is { } c ? KeyProblemText(c) : null;

    /// <summary>The field of every slot that has one, filled by <see cref="KeyBox"/> (Live Meeting is set from the tray menu).</summary>
    private readonly Dictionary<Core.HotkeyAction, HotkeyBox> _keyBoxes = new();

    /// <summary>The field of a slot; null = the window has no field for it.</summary>
    private HotkeyBox? BoxOf(Core.HotkeySlot slot) => _keyBoxes.GetValueOrDefault(slot.Action);

    /// <summary>The field of <paramref name="action"/>, showing the key that is on now, registered for <see cref="BoxOf"/>.</summary>
    private HotkeyBox KeyBox(Core.HotkeyAction action, string? accessibleName = null)
    {
        var box = new HotkeyBox(_settings.ActiveKey(action), allowEmpty: true)
        {
            AccessibleName = accessibleName ?? "Tastenkürzel " + Core.HotkeySlots.Of(action).Owner,
        };
        _keyBoxes[action] = box;
        return box;
    }

    /// <summary>The field value of a slot ("" = off); null = the window has no field for it.</summary>
    private string? BoxValue(Core.HotkeySlot slot) => BoxOf(slot)?.Value;

    /// <summary>The German wording of one conflict; the table knows the owners' names.</summary>
    internal static string KeyProblemText(Core.HotkeyConflict c)
    {
        var offender = c.Offender;
        bool template = offender.Action == Core.HotkeyAction.Template;
        if (c.Kind == Core.HotkeyConflictKind.Taken)
            return $"{c.Display} ist schon für „{c.Other!.Owner}“ vergeben. Bitte für {(template ? "die " : "")}{offender.Owner} ein anderes Kürzel wählen.";
        return (template ? offender.Owner : "Kürzel für " + offender.Owner)
            + ": Bitte ein Tastenkürzel festlegen, z. B. Alt+1 oder Strg+Umschalt+V, oder es mit Entf entfernen. "
            + "Strg+Alt allein geht nicht, das ist auf deutschen Tastaturen AltGr.";
    }

    /// <summary>One field's key to the settings (Mac isEnabled: empty switches a shortcut off and keeps the key as the suggestion).</summary>
    internal static void StoreKey(Core.Settings s, Core.HotkeySlot slot, string box)
    {
        if (!slot.HasSwitch) { slot.Set(s, Core.HotkeySlots.Normalize(box) ?? ""); return; }
        var (key, on) = StoredKey(box, slot.Get(s));
        slot.Set(s, key);
        slot.SetOn(s, on);
    }

    /// <summary>
    /// Writes what the user edited to the settings (called shortly after each edit, and on close): only the bindings that were
    /// edited, so nothing changed from outside meanwhile is overwritten. Shortcuts that are invalid or taken twice are not
    /// taken over (<see cref="_keyProblem"/>); everything else is. Writing fails: the settings are put back as they were.
    /// </summary>
    private bool TrySave()
    {
        _keyProblem = KeyProblem();
        _keysOk = _keyProblem == null;
        // Before the bindings are applied: a failed write must not leave those edits in the running app.
        var before = _settings.Capture();
        var written = _bindings.Where(b => b.Apply(_settings)).ToList();
        if (!_settings.TrySave(out var error))
        {
            _settings.Restore(before);
            // Said once, then in the status line: this runs after every edit.
            error ??= Core.UserCopy.TechnicalFallback("Die Einstellungen konnten nicht gespeichert werden.", null);
            if (error != _lastSaveError) Warn(error);
            _lastSaveError = error;
            _holdSave = true; // the edits stay in the window; not tried again until the user edits something
            UpdateSaveState();
            return false;
        }
        _lastSaveError = null;
        // Windows autostart is no setting: only a change made here is carried out.
        if (written.Contains(_autoStartBinding) && _autoStart.Checked != AutoStart.IsEnabled)
        {
            if (!(_autoStart.Checked ? AutoStart.Enable() : AutoStart.Disable()))
                Warn("Der automatische Start konnte nicht geändert werden. Details stehen im Protokoll.");
        }
        Core.Log.Info($"Settings saved (autostart {AutoStart.IsEnabled}, offline {_settings.OfflineMode}, llm {_settings.OfflineLlmId}, key set: {_settings.ApiKey.Length > 0}, mic {(_settings.Microphone.Length > 0 ? _settings.Microphone : "default")}, glossary {_settings.Glossary.Count}, quick actions {_settings.QuickActions.Count}, template {_settings.DictatePromptTemplate.Length} chars, models {_settings.Dictate.Gemini}/{_settings.Prompt.Gemini}, own prompts {_settings.DictateSystemPrompt.Length}/{_settings.PromptModeSystemPrompt.Length} chars, auto-paste {_settings.AutoPaste}, after paste {_settings.ClipboardAfterPaste}, sounds {_settings.Sounds}, update check {_settings.AutoUpdateCheck}, channel {Core.Choices.UpdateChannel.Token(_settings.UpdateChannel)}, engines {_settings.Dictate.Engine}/{_settings.Prompt.Engine}, openai key set: {_settings.OpenAiKey.Length > 0}, openai models {_settings.Dictate.OpenAi}/{_settings.Prompt.OpenAi}, templates {_settings.Templates.Count}, template key {(_settings.Key(Core.HotkeyAction.TemplatePicker).Length > 0 ? "set" : "none")}, screenshots {_settings.SendScreenshots}, screenshot key {(_settings.Key(Core.HotkeyAction.Screenshot).Length > 0 ? "set" : "none")}, live key {(_settings.Key(Core.HotkeyAction.LiveDictate).Length > 0 ? "set" : "none")}, punctuation {_settings.PunctuationMode}, dictate mode {_settings.DictateMode})");
        foreach (var b in written) b.Commit(_settings);
        // Also with a key problem: what stays edited (the refused shortcuts) is not written again until the user edits something.
        _holdSave = _bindings.Any(b => b.Edited);
        if (_keysOk) _savedHintUntil = Environment.TickCount64 + 2000;
        UpdateSaveState();
        Saved?.Invoke();
        return true;
    }

    /// <summary>On close and on import: the prompt texts that were replaced go into "Frühere Fassungen".</summary>
    private void RecordPromptHistory(Core.PromptTexts previous, Core.PromptTexts current)
    {
        if (!_history.Record(previous, current, DateTime.UtcNow)) return;
        try { _history.Save(); }
        catch (Exception e) { Core.Log.Error($"Saving prompt history failed: {e.GetType().Name}"); }
        _dictateHistory.Reload();
        _promptHistory.Reload();
        _templateHistory.Reload();
    }

    // ---------------- Vorlagen ----------------

    private const string TemplateExample = "Das Diktat ist eine ärztliche Behandlungsdokumentation. Schreibe sie mit den Abschnitten "
        + "„Anamnese:“, „Befund:“ und „Therapie:“, jeder Abschnitt in einer neuen Zeile. Ordne alles Gesagte dem passenden Abschnitt zu. "
        + "Übernimm alle Angaben vollständig und genau (Zahlen, Dosierungen, Seitenangaben). Fasse nichts zusammen, lass nichts weg "
        + "und füge nichts hinzu. Wurde zu einem Abschnitt nichts gesagt, lass ihn weg.";

    private sealed record TemplateItem(Core.DictationTemplate Template, int Index)
    {
        public override string ToString() => $"{Index + 1}   {Template.DisplayName}";
    }

    private Core.DictationTemplate? CurrentTemplate =>
        _templateChoice.SelectedItem is TemplateItem item && item.Index < _templates.Count ? _templates[item.Index] : null;

    /// <summary>Refills the list (after add or remove) and shows template <paramref name="select"/>.</summary>
    private void FillTemplateChoice(int select)
    {
        _loadingTemplate = true;
        _templateChoice.BeginUpdate();
        _templateChoice.Items.Clear();
        for (int i = 0; i < _templates.Count; i++) _templateChoice.Items.Add(new TemplateItem(_templates[i], i));
        _templateChoice.SelectedIndex = _templates.Count == 0 ? -1 : Math.Clamp(select, 0, _templates.Count - 1);
        _templateChoice.EndUpdate();
        _loadingTemplate = false;
        LoadTemplate();
    }

    /// <summary>Shows the selected template in the editor; with none, only the "Neue Vorlage" hint.</summary>
    private void LoadTemplate()
    {
        var t = CurrentTemplate;
        bool any = t != null;
        _templateEditor.Visible = any;
        _templateEmpty.Visible = !any;
        _templateChoice.Visible = _templateRemove.Visible = any;
        _templateKeyCard.Visible = _templateSelectionHint.Visible = any;
        _loadingTemplate = true;
        _templateName.Text = t?.Name ?? "";
        _templateInstructions.Text = (t?.Instructions ?? "").ReplaceLineEndings("\r\n");
        _templateOwnKey.SetValue(t?.Hotkey ?? "");
        _loadingTemplate = false;
        ShowTemplateOwnKey(!string.IsNullOrEmpty(t?.Hotkey));
        UpdateTemplateState();
    }

    /// <summary>The own key row, or the „▸ Eigenes Kürzel (optional)“ line that opens it.</summary>
    private void ShowTemplateOwnKey(bool open)
    {
        _templateEditor.SetRowVisible(_templateOwnKeyFold, !open);
        _templateEditor.SetRowVisible(_templateOwnKeyRow, open);
    }

    /// <summary>A field of the selected template changed: keep it in the working copy, refresh the list entry.</summary>
    private void TemplateEdited()
    {
        if (_loadingTemplate || CurrentTemplate is not { } t) return;
        bool renamed = t.Name != _templateName.Text;
        t.Name = _templateName.Text;
        t.Instructions = _templateInstructions.Text;
        t.Hotkey = _templateOwnKey.Value;
        if (renamed)
        {
            // WHY replace the item: a combo box draws the text it read when the item was added.
            int index = _templateChoice.SelectedIndex;
            _loadingTemplate = true;
            _templateChoice.Items[index] = new TemplateItem(t, index);
            _templateChoice.SelectedIndex = index;
            _loadingTemplate = false;
        }
        UpdateTemplateState();
    }

    /// <summary>One line under the format box: what is missing, or which key starts this template.</summary>
    private FlowLayoutPanel _templateSteps = null!;
    private TableLayoutPanel _templateOwnKeyRow = null!, _templateOwnKeyFold = null!;

    private void UpdateTemplateState()
    {
        var t = CurrentTemplate;
        bool hasPicker = Hotkey.TryParse(_templateKey.Value, out var picker);
        _templateState.Text = t == null ? ""
            : !t.IsUsable ? "Noch ohne Anweisungen: beschreiben, wie der Text aussehen soll, damit die Vorlage etwas tut."
            : Hotkey.TryParse(t.Hotkey, out var own)
                ? $"Startet mit {own.ToDisplayString()}" + (hasPicker ? $", als zuletzt benutzte auch mit {picker.ToDisplayString()}" : "")
            : hasPicker ? $"Startet als zuletzt benutzte Vorlage mit {picker.ToDisplayString()}"
            : "Noch ohne Kürzel: oben das Kürzel für Vorlagen festlegen oder unten ein eigenes.";

        // Mac TemplatesSettingsTab step chips; without a key the generic words.
        string key = hasPicker ? picker.ToDisplayString() : "";
        var steps = hasPicker
            ? new[] { $"{key} drücken", "Sprechen", $"{key} erneut drücken" }
            : new[] { "Taste drücken", "Sprechen", "Erneut drücken" };
        _templateSteps.SuspendLayout();
        foreach (Control c in _templateSteps.Controls.Cast<Control>().ToList()) c.Dispose();
        for (int i = 0; i < steps.Length; i++)
        {
            if (i > 0)
                _templateSteps.Controls.Add(new ThemedLabel { Text = "›", Tone = Tone.Secondary, AutoSize = true, Margin = new Padding(6, 1, 6, 0), AccessibleRole = AccessibleRole.None });
            _templateSteps.Controls.Add(new Pill(steps[i], Tone.Secondary) { Margin = new Padding(0, 2, 0, 0) });
        }
        _templateSteps.ResumeLayout();
    }

    /// <summary>The format box is as tall as its text (at least 140, at most 480 at 96 dpi; beyond that it scrolls).</summary>
    private void FitTemplateFormat()
    {
        var box = _templateInstructions;
        if (!box.IsHandleCreated) return;
        int lines = box.TextLength == 0 ? 1 : box.GetLineFromCharIndex(box.TextLength) + 1;
        // One empty line below the text, plus the frame's padding and the box's own inner margin.
        int wanted = (lines + 1) * box.Font.Height + _templateFormatFrame.Padding.Vertical + LogicalToDeviceUnits(14);
        int height = Math.Clamp(wanted, LogicalToDeviceUnits(140), LogicalToDeviceUnits(480));
        if (_fittingTemplateFormat || _templateFormatFrame.Height == height) return;
        _fittingTemplateFormat = true;
        try
        {
            _templateFormatFrame.Height = height;
            _templateFormatFrame.PerformLayout(); // the text box fills the frame again
        }
        finally { _fittingTemplateFormat = false; }
    }

    private bool _fittingTemplateFormat;

    private void AddTemplate()
    {
        _templates.Add(new Core.DictationTemplate());
        FillTemplateChoice(_templates.Count - 1);
        _templateName.Focus();
    }

    private void RemoveTemplate()
    {
        if (CurrentTemplate is not { } t) return;
        if (ChoiceDialog.Ask(this, $"„{t.DisplayName}“ löschen?", "Die Vorlage wird gelöscht.",
                new[] { "Löschen", "Abbrechen" }, danger: true) != 0) return;
        int index = _templateChoice.SelectedIndex;
        _templates.RemoveAt(index);
        FillTemplateChoice(index);
    }

    private void InsertTemplateExample()
    {
        if (CurrentTemplate == null) return;
        if (_templateInstructions.Text.Trim().Length > 0 && _templateInstructions.Text.Trim() != TemplateExample
            && ChoiceDialog.Ask(this, "Anweisungen ersetzen?", "Die jetzigen Anweisungen dieser Vorlage werden ersetzt.",
                new[] { "Ersetzen", "Abbrechen" }) != 0) return;
        _templateInstructions.Text = TemplateExample;
        if (_templateName.Text.Trim().Length == 0) _templateName.Text = "Behandlungsnotiz";
    }

    /// <summary>
    /// A field that may be empty, to the stored key and its on flag (Mac isEnabled): a combination switches it on; empty
    /// switches it off and keeps the previous key as the suggestion.
    /// </summary>
    private static (string Hotkey, bool Enabled) StoredKey(string boxValue, string current) =>
        Core.HotkeySlots.Normalize(boxValue) is { } key ? (key, true) : (current, false);

    private void ShowTemplate(int index)
    {
        ShowPage(TemplatesPage);
        if (_templateChoice.SelectedIndex != index) FillTemplateChoice(index);
        _templateOwnKey.Focus();
    }

    private void Warn(string text) =>
        MessageBox.Show(this, text, Core.AppIdentity.Current.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static void OpenWeb(string url)
    {
        Shell.OpenBrowser(url);
    }

    private static void OpenLocal(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) { Core.Log.Error($"Opening URL failed: {e.GetType().Name}"); }
    }

    /// <summary>A hotkey field has the focus: the global hotkeys are off meanwhile (see TrayApp.SyncGlobalHotkeys).</summary>
    public bool RecordingHotkey => ActiveControl is HotkeyBox;

    /// <summary>A hotkey field got or lost the focus.</summary>
    internal event Action? HotkeyFieldFocusChanged;

    void IHotkeyRecordingHost.HotkeyFieldFocusChanged() => HotkeyFieldFocusChanged?.Invoke();

}
