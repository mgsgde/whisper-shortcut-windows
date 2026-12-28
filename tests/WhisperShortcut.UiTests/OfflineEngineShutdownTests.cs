using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WhisperShortcut.UiTests;

/// <summary>Runs alone: the test points WSW_OFFLINE_ROOT, which every settings window reads, at its own folder.</summary>
[CollectionDefinition("offline root", DisableParallelization = true)]
public sealed class OfflineRootCollection;

/// <summary>
/// Quits the real <see cref="OfflineEngine"/> while the language model is still loading. A small program stands in for
/// llama-server.exe: it notes each start in a file and then never answers /health.
/// </summary>
[Collection("offline root")]
public sealed class OfflineEngineShutdownTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wsw-offline-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldRoot = Environment.GetEnvironmentVariable("WSW_OFFLINE_ROOT");
    private readonly string _exe;
    private string StartsFile => _exe + ".starts";

    public OfflineEngineShutdownTests()
    {
        Environment.SetEnvironmentVariable("WSW_OFFLINE_ROOT", _root);
        _exe = Core.OfflineCatalog.LlamaServerExe(RuntimeInformation.ProcessArchitecture);
        Directory.CreateDirectory(Path.GetDirectoryName(_exe)!);
        Core.Log.Init(Path.Combine(_root, "test.log"));
        CompileStandIn(_exe);
        foreach (var c in Core.OfflineCatalog.Llms.Select(l => l.Component).Append(Core.OfflineCatalog.LlamaServer(RuntimeInformation.ProcessArchitecture)))
        {
            Directory.CreateDirectory(c.FullPath);
            File.WriteAllText(Path.Combine(c.FullPath, ".complete"), "");
        }
    }

    public void Dispose()
    {
        foreach (var p in Running()) p.Kill();
        Environment.SetEnvironmentVariable("WSW_OFFLINE_ROOT", _oldRoot);
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void QuitWhileTheModelLoads_StartsNoSecondServer_AndRemembersNothing()
    {
        Sta.Run(() =>
        {
            var engine = new OfflineEngine(Core.Settings.Load(Path.Combine(_root, "settings.json"), new Core.PlainSecretProtector()));
            engine.PrewarmLlm();
            Assert.True(SpinWait.SpinUntil(() => Starts().Length == 1, TimeSpan.FromSeconds(20)), "the stand-in never started");

            engine.Dispose();
            // The start loop polls every 50 ms: a wrong CPU retry would be there long before this ends.
            Thread.Sleep(3000);

            Assert.Single(Starts());
            Assert.Empty(Running());
            Assert.False(File.Exists(Path.Combine(_root, "llm-gpu-fallback.txt")));
        });
    }

    private string[] Starts()
    {
        try { return File.Exists(StartsFile) ? File.ReadAllLines(StartsFile) : []; }
        catch (IOException) { return []; } // being written
    }

    private Process[] Running() => Process.GetProcessesByName("llama-server").Where(p =>
    {
        try { return string.Equals(p.MainModule?.FileName, _exe, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; } // just gone
    }).ToArray();

    // The C# compiler that is part of every Windows (.NET Framework 4).
    private static void CompileStandIn(string exe)
    {
        var source = exe + ".cs";
        File.WriteAllText(source, "class P { static void Main(string[] a) { "
            + "System.IO.File.AppendAllText(System.Reflection.Assembly.GetExecutingAssembly().Location + \".starts\", string.Join(\" \", a) + \"\\r\\n\"); "
            + "System.Threading.Thread.Sleep(60000); } }");
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var p = Process.Start(new ProcessStartInfo(csc, $"/nologo /out:\"{exe}\" \"{source}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }
}
