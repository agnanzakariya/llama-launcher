using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;

namespace LlamaLauncher;

public enum RunState { Stopped, Loading, Running, Failed }

/// <summary>Mengelola llama-server dan jembatan Ollama sebagai satu kesatuan.</summary>
public sealed class ServerRunner(string logPath)
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
    readonly SemaphoreSlim gate = new(1, 1);
    CancellationTokenSource? stop;
    Task monitor = Task.CompletedTask;

    public RunState State { get; private set; }
    public string Error { get; private set; } = "";
    public string Model { get; private set; } = "";
    public int OllamaPort { get; private set; }
    public int LlamaPort { get; private set; }

    public static bool PortInUse(int port)
    {
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync("127.0.0.1", port).Wait(500) && client.Connected;
        }
        catch (AggregateException) { return false; }
    }

    void Fail(string error) { Error = error; State = RunState.Failed; }

    public async Task StartAsync(string exe, string model, string alias, int ctx, int ollamaPort, int llamaPort)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCore().ConfigureAwait(false);
            (Model, OllamaPort, LlamaPort) = (alias, ollamaPort, llamaPort);
            foreach (var port in new[] { llamaPort, ollamaPort })
                if (PortInUse(port))
                {
                    Fail($"Port {port} sudah dipakai program lain." +
                        (port == LauncherConfig.DefaultOllamaPort ? " Mungkin Ollama sedang berjalan; tutup dulu atau ganti port." : ""));
                    return;
                }
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[]
            {
                "-m", model, "--alias", alias, "--host", "127.0.0.1", "--port", $"{llamaPort}",
                "-c", $"{ctx}", "-t", $"{Math.Max(1, Environment.ProcessorCount / 2)}"
            }) info.ArgumentList.Add(arg);

            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            var log = TextWriter.Synchronized(new StreamWriter(
                new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true });
            var process = new Process { StartInfo = info };
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) log.WriteLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) log.WriteLine(e.Data); };
            try { process.Start(); }
            catch (System.ComponentModel.Win32Exception e)
            {
                log.Dispose();
                process.Dispose();
                Fail("llama-server gagal dibuka: " + e.Message);
                return;
            }
            ChildProcesses.Track(process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            State = RunState.Loading;
            stop = new CancellationTokenSource();
            var token = stop.Token;
            monitor = Task.Run(() => Monitor(process, log, token));
        }
        finally { gate.Release(); }
    }

    public async Task StopAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { await StopCore().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    async Task StopCore()
    {
        stop?.Cancel();
        await monitor.ConfigureAwait(false);
        stop?.Dispose();
        stop = null;
        State = RunState.Stopped;
    }

    // Satu-satunya pemilik proses, log, dan jembatan; selalu membersihkan semuanya.
    async Task Monitor(Process process, TextWriter log, CancellationToken ct)
    {
        WebApplication? bridge = null;
        var error = "";
        try
        {
            var upstream = $"http://127.0.0.1:{LlamaPort}";
            while (!process.HasExited)
            {
                if (bridge is null && await Healthy(upstream, ct))
                {
                    bridge = await OllamaBridge.StartAsync(OllamaPort, upstream);
                    State = RunState.Running;
                }
                await Task.Delay(400, ct);
            }
            error = $"llama-server berhenti (kode {process.ExitCode}). Klik Lihat log untuk detailnya.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e) { error = $"Port {OllamaPort} tidak bisa dipakai: {e.Message}"; }
        finally
        {
            if (bridge is not null)
            {
                try { await bridge.StopAsync(); } catch (OperationCanceledException) { }
                await bridge.DisposeAsync();
            }
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync(CancellationToken.None);
            process.Dispose();
            log.Dispose();
        }
        if (error.Length > 0) Fail(error);
    }

    static async Task<bool> Healthy(string upstream, CancellationToken ct)
    {
        try { return (await Http.GetAsync(upstream + "/health", ct)).IsSuccessStatusCode; }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { return false; }
    }
}
