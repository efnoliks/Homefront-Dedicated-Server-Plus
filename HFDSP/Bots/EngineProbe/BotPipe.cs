using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Hfdsp.EngineProbe;

sealed class BotPipe(string name, Action<string> log)
{
    readonly ConcurrentQueue<Request> inbox = new();
    sealed record Request(JsonObject Data, TaskCompletionSource<JsonObject> Result);

    public async Task Listen()
    {
        try
        {
            while (true)
            {
                using var pipe = new NamedPipeServerStream("HFDSP-Bots-" + name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                try { await Serve(pipe); }
                catch (Exception error) when (error is IOException or OperationCanceledException or TimeoutException)
                {
                    log("Bot control: " + error.Message);
                }
            }
        }
        catch (Exception error) { log("Bot control stopped: " + error.Message); }
    }

    async Task Serve(NamedPipeServerStream pipe)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(2));
        string? line = await reader.ReadLineAsync(timeout.Token);
        if (line == null || line.Length > 1024) return;
        JsonObject? data;
        try { data = JsonNode.Parse(line) as JsonObject; }
        catch (System.Text.Json.JsonException) { return; }
        if (data == null) return;
        var result = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        inbox.Enqueue(new Request(data, result));
        try { await writer.WriteLineAsync((await result.Task.WaitAsync(timeout.Token)).ToJsonString()); }
        finally { result.TrySetCanceled(); }
    }

    public void ProcessOne(DedicatedGame? game, string? failure)
    {
        if (!inbox.TryDequeue(out var request) || request.Result.Task.IsCompleted) return;
        var reply = new JsonObject();
        try
        {
            if (game == null) throw new InvalidOperationException(failure ?? "Модуль болванчиков недоступен.");
            reply["result"] = game.Reply(request.Data);
            reply["ok"] = true;
        }
        catch (Exception error)
        {
            reply["ok"] = false;
            reply["error"] = error.Message;
        }
        request.Result.TrySetResult(reply);
    }
}
