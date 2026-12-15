using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BigBlueFish.Windows;

internal sealed record CodexServerAsk(JsonElement Id, string Method, JsonElement Params);

// Long-lived stdio app-server connection for controlling Codex.
// Unlike the quota client, server requests are handed to the caller and are not rejected here.
internal sealed class CompanionCodexConnector : IDisposable
{
    private readonly Process process;
    private readonly CompanionJob job;
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> pending = new();
    private int nextId;
    private bool disposed;
    internal event Action<string, JsonElement>? Notification;
    internal event Action<CodexServerAsk>? ServerRequest;
    internal event Action<string>? Disconnected;

    internal CompanionCodexConnector(string executable, string? workingDirectory = null)
    {
        process = new Process { StartInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
            WorkingDirectory = workingDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        } };
        process.StartInfo.ArgumentList.Add("app-server");
        process.StartInfo.ArgumentList.Add("--listen");
        process.StartInfo.ArgumentList.Add("stdio://");
        job = new CompanionJob();
        if (!process.Start()) throw new IOException("Codex startup failed");
        if (!job.Attach(process))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new IOException("Codex process could not be contained");
        }
        _ = Task.Run(ReadLoop);
        _ = Task.Run(DrainError);
    }

    private async Task DrainError()
    {
        var buffer = new char[2048];
        try { while (await process.StandardError.ReadAsync(buffer.AsMemory()) != 0) { } }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private async Task ReadLoop()
    {
        try
        {
            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync();
                if (line == null) break;
                if (line.Length == 0 || line.Length > 8 * 1024 * 1024) continue;
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                bool hasId = root.TryGetProperty("id", out var id);
                bool hasMethod = root.TryGetProperty("method", out var method) && method.ValueKind == JsonValueKind.String;
                if (hasMethod && hasId)
                {
                    var parameters = root.TryGetProperty("params", out var p) ? p.Clone() : default;
                    ServerRequest?.Invoke(new CodexServerAsk(id.Clone(), method.GetString()!, parameters));
                    continue;
                }
                if (hasMethod)
                {
                    var parameters = root.TryGetProperty("params", out var p) ? p.Clone() : default;
                    Notification?.Invoke(method.GetString()!, parameters);
                    continue;
                }
                if (hasId && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int number) && pending.TryRemove(number, out var waiter))
                {
                    if (root.TryGetProperty("error", out var error))
                        waiter.TrySetException(new IOException(error.TryGetProperty("message", out var message) ? message.GetString() ?? "Codex 请求失败" : "Codex 请求失败"));
                    else if (root.TryGetProperty("result", out var result))
                        waiter.TrySetResult(result.Clone());
                    else
                        waiter.TrySetException(new IOException("Codex 返回缺少结果"));
                }
            }
        }
        catch (Exception error) when (error is IOException or JsonException or ObjectDisposedException or InvalidOperationException) { }
        FailPending("Codex 连接已断开");
        if (!disposed) Disconnected?.Invoke("Codex 连接已断开");
    }

    private void FailPending(string message)
    {
        foreach (var pair in pending)
            if (pending.TryRemove(pair.Key, out var waiter)) waiter.TrySetException(new IOException(message));
    }

    private async Task Write(object message)
    {
        var json = JsonSerializer.Serialize(message);
        await writeLock.WaitAsync();
        try { await process.StandardInput.WriteLineAsync(json); await process.StandardInput.FlushAsync(); }
        finally { writeLock.Release(); }
    }

    internal async Task<JsonElement> Request(string method, object? parameters = null, CancellationToken token = default)
    {
        int id = Interlocked.Increment(ref nextId);
        var waiter = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = waiter;
        try { await Write(new { id, method, @params = parameters ?? new { } }); }
        catch (Exception error)
        {
            pending.TryRemove(id, out _);
            throw new IOException("无法向 Codex 发送请求", error);
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        linked.CancelAfter(TimeSpan.FromMinutes(2));
        try { return await waiter.Task.WaitAsync(linked.Token); }
        catch (OperationCanceledException)
        {
            pending.TryRemove(id, out _);
            throw;
        }
    }

    internal Task Notify(string method, object? parameters = null) => Write(new { method, @params = parameters ?? new { } });

    internal Task Reply(JsonElement id, object result) => Write(new { id, result });

    internal Task ReplyError(JsonElement id, string message) => Write(new { id, error = new { code = -32601, message } });

    internal async Task Initialize()
    {
        await Request("initialize", new
        {
            clientInfo = new { name = "bigbluefish_workbench", title = "BigBlueFish workbench", version = "1.4.0" },
            capabilities = new { experimentalApi = true }
        });
        await Notify("initialized");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { process.StandardInput.Close(); } catch (Exception error) when (error is IOException or InvalidOperationException) { }
        try
        {
            if (!process.WaitForExit(1500)) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        FailPending("Codex 连接已关闭");
        job.Dispose();
        process.Dispose();
    }
}