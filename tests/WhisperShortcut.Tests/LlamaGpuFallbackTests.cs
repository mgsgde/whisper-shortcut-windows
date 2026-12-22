using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>
/// GPU to CPU fallback of <see cref="LlamaServerHost"/> with a real child process: a script stands in for
/// llama-server and the test itself answers /health on the port the host passed to it.
/// </summary>
public sealed class LlamaGpuFallbackTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wsw-llama-").FullName;
    private readonly ConcurrentQueue<TcpListener> _listeners = new();
    private readonly List<Process> _started = new();
    private readonly List<string> _args = new();
    private int _remembered;

    public void Dispose()
    {
        foreach (var l in _listeners) l.Stop();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* Windows may still hold the script */ }
    }

    /// <summary>A stand-in server. "none" is only in the arguments of a CPU start (--device none).</summary>
    private string Script(bool gpuStarts, bool cpuStarts)
    {
        string Sh(bool ok) => ok ? "exec sleep 120" : "exit 1";
        string Cmd(bool ok) => ok ? "ping -n 120 127.0.0.1 >nul" : "exit 1";
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(_dir, "server.cmd");
            File.WriteAllText(cmd, "@echo off\r\necho %* | find \"--device none\" >nul\r\nif errorlevel 1 goto gpu\r\n"
                + Cmd(cpuStarts) + "\r\nexit 0\r\n:gpu\r\n" + Cmd(gpuStarts) + "\r\n");
            return cmd;
        }
        var sh = Path.Combine(_dir, "server.sh");
        File.WriteAllText(sh, $"#!/bin/sh\ncase \"$*\" in\n*'--device none'*) {Sh(cpuStarts)} ;;\n*) {Sh(gpuStarts)} ;;\nesac\n");
        File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return sh;
    }

    private LlamaServerHost Host(bool gpuStarts, bool cpuStarts = true, Action? remember = null) =>
        new(Script(gpuStarts, cpuStarts), "model.gguf", p =>
        {
            _started.Add(p);
            var args = p.StartInfo.ArgumentList;
            _args.Add(string.Join(" ", args));
            // A start that is meant to die must not look healthy.
            if (!(args.Contains("--device") ? cpuStarts : gpuStarts)) return;
            var listener = new TcpListener(IPAddress.Loopback, int.Parse(args[args.IndexOf("--port") + 1]));
            listener.Start();
            _listeners.Enqueue(listener);
            _ = AnswerOkAsync(listener);
        }, onFellBackToCpu: remember ?? (() => Interlocked.Increment(ref _remembered)));

    private static async Task AnswerOkAsync(TcpListener listener)
    {
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                _ = await stream.ReadAsync(new byte[4096]);
                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"));
            }
        }
        catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException) { /* test over */ }
    }

    [Fact]
    public async Task ConnectionErrorWithRunningServer_StaysOnGpu()
    {
        using var host = Host(gpuStarts: true);
        await host.EnsureStartedAsync(CancellationToken.None);
        var url = host.BaseUrl!;
        foreach (var l in _listeners) l.Stop(); // the port is gone, the process lives

        using var http = new HttpClient();
        var e = await Assert.ThrowsAsync<LocalLlmException>(() =>
            new LocalLlmClient(http).CompleteAsync(url, "s", "u", CancellationToken.None));
        Assert.IsType<HttpRequestException>(e.InnerException);
        await host.WaitForExitAsync(TimeSpan.FromMilliseconds(200));

        Assert.False(host.SwitchToCpuIfCrashed(url));
        Assert.True(host.IsRunning);
        Assert.Equal(url, host.BaseUrl);
        Assert.Single(_started);
        Assert.Equal(0, _remembered);
    }

    [Fact]
    public async Task CrashDuringRequest_UsesCpuForThisSession_ButIsNotRemembered()
    {
        using var host = Host(gpuStarts: true);
        await host.EnsureStartedAsync(CancellationToken.None);
        var url = host.BaseUrl!;
        _started[0].Kill(entireProcessTree: true);
        await host.WaitForExitAsync(TimeSpan.FromSeconds(10));

        Assert.True(host.SwitchToCpuIfCrashed(url));
        Assert.True(host.SwitchToCpuIfCrashed(url)); // a second request that died with the same process
        await host.EnsureStartedAsync(CancellationToken.None);
        host.Stop(); // idle stop: the session stays on CPU
        await host.EnsureStartedAsync(CancellationToken.None);

        Assert.Equal(3, _args.Count);
        Assert.DoesNotContain("--device none", _args[0]);
        Assert.Contains("-ngl 0 --device none", _args[1]);
        Assert.Contains("-ngl 0 --device none", _args[2]);
        Assert.Equal(0, _remembered);
    }

    [Fact]
    public async Task FailedGpuStart_FallsBackToCpu_AndIsRememberedInTheMarkerFile()
    {
        var marker = new LlmGpuFallbackMarker(Path.Combine(_dir, "llm-gpu-fallback.txt"));
        using var host = Host(gpuStarts: false, remember: () => marker.Write("0.7.24", "model.gguf"));
        await host.EnsureStartedAsync(CancellationToken.None);

        Assert.True(host.IsRunning);
        Assert.Equal(2, _args.Count);
        Assert.DoesNotContain("-ngl", _args[0]);
        Assert.Contains("-ngl 0 --device none", _args[1]);
        Assert.True(marker.Matches("0.7.24", "model.gguf"));
    }

    [Fact]
    public async Task StartThatFailsOnCpuToo_IsNotRemembered_AndTriesTheGpuNextTime()
    {
        using var host = Host(gpuStarts: false, cpuStarts: false);
        await Assert.ThrowsAsync<LlamaStartupExitException>(() => host.EnsureStartedAsync(CancellationToken.None));
        await Assert.ThrowsAsync<LlamaStartupExitException>(() => host.EnsureStartedAsync(CancellationToken.None));
        Assert.Equal(4, _args.Count);
        Assert.DoesNotContain("--device none", _args[2]);
        Assert.Equal(0, _remembered);
    }

    [Fact]
    public async Task DisposeDuringStart_EndsTheStart_AndTheHostNeverStartsAgain()
    {
        var started = new List<Process>();
        var host = new LlamaServerHost(Script(gpuStarts: true, cpuStarts: true), "model.gguf", started.Add, // never healthy
            onFellBackToCpu: () => Interlocked.Increment(ref _remembered));
        var start = host.EnsureStartedAsync(CancellationToken.None);
        Assert.Single(started);
        host.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => start.WaitAsync(TimeSpan.FromSeconds(10)));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => host.EnsureStartedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Single(started);
        Assert.Equal(0, _remembered);
    }

    [Fact]
    public async Task ServerThatCannotBeTiedToTheApp_IsKilled_WithoutCpuRetry()
    {
        var pids = new List<int>();
        using var host = new LlamaServerHost(Script(gpuStarts: true, cpuStarts: true), "model.gguf", p =>
        {
            pids.Add(p.Id);
            throw new InvalidOperationException("no job object");
        }, onFellBackToCpu: () => Interlocked.Increment(ref _remembered));

        var e = await Assert.ThrowsAsync<LocalLlmException>(() => host.EnsureStartedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.IsNotType<LlamaStartupExitException>(e);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(Assert.Single(pids)));
        Assert.Equal(0, _remembered);
    }

    [Fact]
    public void Marker_MatchesSameVersionAndModelOnly()
    {
        var path = Path.Combine(_dir, "marker.txt");
        var marker = new LlmGpuFallbackMarker(path);
        Assert.False(marker.Matches("0.7.24", "qwen.gguf"));
        marker.Write("0.7.24", "qwen.gguf");
        Assert.True(marker.Matches("0.7.24", "qwen.gguf"));
        Assert.False(marker.Matches("0.7.25", "qwen.gguf"));
        Assert.False(marker.Matches("0.7.24", "other.gguf"));
        File.WriteAllText(path, "");
        Assert.False(marker.Matches("0.7.24", "qwen.gguf"));
        Assert.False(marker.Matches("", ""));
    }

    [Fact]
    public void BuildArgs_OnlyCpuSetsLayers()
    {
        string[] common = ["-m", "model.gguf", "--host", "127.0.0.1", "--port", "9", "-c", "16384", "--jinja", "--no-webui"];
        Assert.Equal(common, LlamaServerHost.BuildArgs("model.gguf", 9, LlamaStartMode.Auto));
        Assert.Equal([.. common, "-ngl", "0", "--device", "none"], LlamaServerHost.BuildArgs("model.gguf", 9, LlamaStartMode.Cpu));
    }

    [Theory]
    [InlineData(LlamaStartMode.Auto, 1, true)]
    [InlineData(LlamaStartMode.Auto, null, false)] // still running
    [InlineData(LlamaStartMode.Auto, unchecked((int)0xC000001D), false)] // unsupported CPU
    [InlineData(LlamaStartMode.Auto, unchecked((int)0xC0000135), false)] // missing DLL
    [InlineData(LlamaStartMode.Cpu, 1, false)]
    public void ShouldRetryOnCpu_OnlyWhenTheGpuServerDied(LlamaStartMode mode, int? exitCode, bool expected) =>
        Assert.Equal(expected, LlamaServerHost.ShouldRetryOnCpu(mode, exitCode));
}
