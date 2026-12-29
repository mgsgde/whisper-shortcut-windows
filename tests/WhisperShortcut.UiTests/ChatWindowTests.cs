using WhisperShortcut.TestSupport;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace WhisperShortcut.UiTests;

/// <summary>Opens the real chat window off screen against a throwaway settings.json.</summary>
public sealed class ChatWindowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wsw-uitests-" + Guid.NewGuid().ToString("N"));

    public ChatWindowTests()
    {
        Directory.CreateDirectory(_dir);
        Core.Log.Init(Path.Combine(_dir, "test.log"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }


    /// <summary>The app builds the chat in advance, so the shortcut only has to make it visible.</summary>
    [Fact]
    public void PrewarmedChat_ShowsInstantly()
    {
        Sta.Run(() =>
        {
            using var form = NewChat();
            form.Prewarm();
            Assert.False(form.Visible);
            Assert.Equal(1.0, form.Opacity);

            form.Load += (_, _) => form.Location = new System.Drawing.Point(-3000, -3000); // keep the test off screen
            form.Location = new System.Drawing.Point(-3000, -3000);
            var watch = Stopwatch.StartNew();
            form.Show();
            Application.DoEvents();
            watch.Stop();
            Assert.True(watch.ElapsedMilliseconds < TimingBudget.Ms(600), $"prewarmed chat window took {watch.ElapsedMilliseconds} ms to show (budget {TimingBudget.Ms(600)} ms)");
        });
    }

    /// <summary>Without the prebuilt window this is what the first chat shortcut costs.</summary>
    [Fact]
    public void Chat_OpensQuickly()
    {
        Sta.Run(() =>
        {
            using (var warm = NewChat()) { Place(warm); warm.Show(); Application.DoEvents(); } // JIT/font warm-up
            var watch = Stopwatch.StartNew();
            using var form = NewChat();
            Place(form);
            form.Show();
            Application.DoEvents();
            watch.Stop();
            var budget = TimingBudget.Ms(3000);
            Assert.True(watch.ElapsedMilliseconds < budget, $"chat window took {watch.ElapsedMilliseconds} ms to open (budget {budget} ms)");
        });
    }

    private static void Place(ChatWindow form)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new System.Drawing.Point(-3000, -3000);
    }

    /// <summary>
    /// The permission card appears while the user is already typing the next message: a space or Enter meant for the text
    /// must not press „Erlauben“. With an empty input Enter still approves (Mac default button).
    /// </summary>
    [Theory]
    [InlineData("und noch et", false)]
    [InlineData("", true)]
    public void ApprovalCard_TakesTheKeyboardOnlyFromAnEmptyInput(string typed, bool allowFocused)
    {
        Sta.Run(() =>
        {
            Func<Core.ChatApprovalRequest, CancellationToken, Task<bool>>? approve = null;
            using var form = NewChat(toolbox: ask => { approve = ask; return new NoTools(); });
            Place(form);
            form.Show();
            form.Activate();
            var input = Find<TextBox>(form, "Nachricht an den Chat");
            input.Focus();
            input.Text = typed;
            Application.DoEvents();

            var answer = approve!(new Core.ChatApprovalRequest("t", "Diese Aktion erlauben?", "Ändern", null), CancellationToken.None);
            Application.DoEvents();
            var allow = Find<Button>(form, "Erlauben");
            Assert.True(allow.Visible);
            Assert.Equal(allowFocused, form.ActiveControl == allow);
            Assert.Equal(!allowFocused, form.ActiveControl == input);

            Find<Button>(form, "Ablehnen").PerformClick();
            PumpUntil(() => answer.IsCompleted);
            Assert.False(answer.Result);
        });
    }

    /// <summary>The connection drops in the middle of an answer: what the user already read stays in the chat and on disk (Mac commitPartialOrRemove).</summary>
    [Fact]
    public void AnswerThatBreaksOff_KeepsTheTextSoFar()
    {
        Sta.Run(() =>
        {
            const string first = "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Der erste Absatz\"}]}}]}\r\n\r\n";
            using var http = new HttpClient(new DroppingHandler(Encoding.UTF8.GetBytes(first)));
            using var form = NewChat(new Core.ChatClient(() => "k", () => "k", http));
            Place(form);
            form.Show();
            Find<TextBox>(form, "Nachricht an den Chat").Text = "Schreib einen Text";
            var send = Find<Button>(form, "Senden");
            send.PerformClick();
            Assert.False(send.Enabled); // the answer is running
            PumpUntil(() => send.Enabled);

            Assert.Contains("Der erste Absatz …", Find<RichTextBox>(form, "Chatverlauf").Text);
            var saved = Assert.Single(new Core.ChatSessionStore(Path.Combine(_dir, "chats")).List());
            Assert.Equal(new[] { "Schreib einen Text", "Der erste Absatz …" }, saved.Messages.Select(m => m.Text));
        });
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        All(root).OfType<T>().First(c => c.AccessibleName == name);

    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));

    private static void PumpUntil(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("the chat did not finish");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    /// <summary>Answers with <paramref name="first"/>, then the connection is gone.</summary>
    private sealed class DroppingHandler(byte[] first) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppingStream(first)) });
    }

    private sealed class DroppingStream(byte[] first) : MemoryStream
    {
        private bool _sent;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Delay(50, ct); // like a network: never answers within the call that asks
            if (_sent) throw new IOException("connection reset");
            _sent = true;
            first.CopyTo(buffer);
            return first.Length;
        }
    }

    /// <summary>A toolbox with nothing in it: these tests do not run tools.</summary>
    private sealed class NoTools : Core.IChatToolbox
    {
        public IReadOnlyList<Core.ChatToolDeclaration> Declarations => Array.Empty<Core.ChatToolDeclaration>();
        public Task<Core.ChatToolResult> RunAsync(Core.ChatToolCall call, CancellationToken ct) => throw new NotSupportedException();
    }

    private ChatWindow NewChat(Core.ChatClient? client = null,
        Func<Func<Core.ChatApprovalRequest, CancellationToken, Task<bool>>, Core.IChatToolbox>? toolbox = null)
    {
        var settings = Core.Settings.Load(Path.Combine(_dir, "settings.json"), new Core.PlainSecretProtector());
        return new ChatWindow(settings, client ?? new Core.ChatClient(() => "", () => ""), new OfflineEngine(settings),
            new Core.MeetingStore(Path.Combine(_dir, "meetings")), () => { }, () => false, () => { }, () => { }, toolbox ?? (_ => new NoTools()),
            () => Array.Empty<Core.Mcp.McpSetting>(), store: new Core.ChatSessionStore(Path.Combine(_dir, "chats")))
        {
            ShowInTaskbar = false,
        };
    }
}
