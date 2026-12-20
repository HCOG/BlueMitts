using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace BlueMitts;

enum Mood { Idle, Busy, Read, Write, Shell, Mcp, Helper, Done, Cancel, Error }

record Signal(string Chat, string Turn, Mood Mood, string Kind, string ToolId, long Time)
{
    public static Signal? Parse(JsonElement root)
    {
        string Get(string key) => root.TryGetProperty(key, out var field) &&
            field.ValueKind == JsonValueKind.String ? field.GetString()! : "";
        string Id(string value) => value.Length == 0 ? "" :
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..20];

        string chat = Get("conversation_id");
        if (chat.Length == 0) chat = Get("session_id");
        if (chat.Length == 0) return null;
        string hook = Get("hook_event_name");
        if (!Hooks.Events.Contains(hook)) return null;
        Mood mood = hook switch
        {
            "preToolUse" => Get("tool_name").ToLowerInvariant() switch
            {
                "read" or "grep" or "glob" or "semanticsearch" or "websearch" or "webfetch" or "readfile" => Mood.Read,
                "write" or "delete" or "edit" or "editnotebook" or "strreplace" or "applypatch" => Mood.Write,
                "shell" or "bash" => Mood.Shell,
                "task" => Mood.Helper,
                var name when name.StartsWith("mcp", StringComparison.Ordinal) => Mood.Mcp,
                _ => Mood.Busy
            },
            "afterFileEdit" => Mood.Write,
            "subagentStart" => Mood.Helper,
            "stop" => Get("status") switch
            {
                "completed" => Mood.Done,
                "error" => Mood.Error,
                _ => Mood.Cancel
            },
            "sessionEnd" => Mood.Cancel,
            _ => Mood.Busy
        };
        return new(Id(chat), Id(Get("generation_id")), mood, hook,
            Id(Get("tool_use_id")), Environment.TickCount64);
    }
}

static class Bridge
{
    // Keep the Windows endpoint compatible with existing WPF Hooks. Unix socket paths
    // have a short byte limit, especially under the per-user macOS temporary directory.
    static readonly string UserKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName)))[..12];
    static string PipeName => OperatingSystem.IsWindows()
        ? "BlueMitts.v1." + WindowsIdentity.GetCurrent().User!.Value : "bm1-" + UserKey;
    internal static string MutexName(string name) => OperatingSystem.IsWindows()
        ? @"Local\BlueMitts." + name : "BlueMitts." + name + "." + UserKey;

    public static async Task Send(Signal signal, string? endpoint = null)
    {
        using var pipe = new NamedPipeClientStream(".", endpoint ?? PipeName, PipeDirection.Out,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = new CancellationTokenSource(350);
        await pipe.ConnectAsync(180, timeout.Token);
        await pipe.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(signal), timeout.Token);
    }

    public static async Task Listen(Action<Signal> callback, CancellationToken token, string? endpoint = null)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(endpoint ?? PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
                timer.CancelAfter(500);
                var buffer = new byte[1024];
                int count = await pipe.ReadAtLeastAsync(buffer, buffer.Length, false, timer.Token).ConfigureAwait(false);
                if (count == buffer.Length) continue;
                var signal = JsonSerializer.Deserialize<Signal>(buffer.AsSpan(0, count));
                if (signal is { Chat.Length: 20, Turn.Length: <= 20, ToolId.Length: <= 20 } &&
                    Enum.IsDefined(signal.Mood) && (signal.Kind is "show" or "gallery" || Hooks.Events.Contains(signal.Kind)))
                    callback(signal);
            }
            catch (OperationCanceledException) { }
            catch (JsonException) { }
            catch (IOException) { await Task.Delay(150).ConfigureAwait(false); }
            catch (UnauthorizedAccessException) { await Task.Delay(1000).ConfigureAwait(false); }
        }
    }

    // Cursor expects valid JSON even if the UI is closed or an event is malformed.
    public static void Forward()
    {
        try
        {
            using var input = Console.OpenStandardInput();
            using var doc = JsonDocument.Parse(input);
            var signal = Signal.Parse(doc.RootElement);
            if (signal != null) Send(signal).GetAwaiter().GetResult();
        }
        catch (Exception) { /* An optional animation should never block a tool. */ }
        finally
        {
            using var output = Console.OpenStandardOutput();
            output.Write("{}\n"u8);
        }
    }
}

static class Hooks
{
    public static readonly string[] Events = ["beforeSubmitPrompt", "preToolUse", "postToolUse",
        "postToolUseFailure", "afterFileEdit", "subagentStart", "subagentStop", "stop", "sessionEnd"];
    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cursor", "hooks.json");
    static string Command => BuildCommand(Environment.ProcessPath!, OperatingSystem.IsWindows());
    internal static string BuildCommand(string executable, bool windows)
    {
        if (executable.Contains('\n') || executable.Contains('\r'))
            throw new InvalidOperationException("可执行文件路径不能包含换行符。");
        return windows ? "& '" + executable.Replace("'", "''") + "' --hook"
                       : "'" + executable.Replace("'", "'\\''") + "' --hook";
    }
    static bool Ours(JsonNode? item) => item is JsonObject obj && obj["command"]?.ToString() == Command;

    public static bool Installed()
    {
        try
        {
            return File.Exists(FilePath) && JsonNode.Parse(File.ReadAllText(FilePath))?["hooks"]?["stop"]
                is JsonArray list && list.Any(Ours);
        }
        catch { return false; }
    }

    // Preserve unrelated rules, and refuse to rewrite JSONC or incompatible schemas.
    public static void Set(bool enabled, string path)
    {
        using var mutex = new Mutex(false, Bridge.MutexName("Configuration"));
        if (!mutex.WaitOne(1000)) throw new IOException("配置正被使用，请稍后重试。");
        try
        {
            var old = File.Exists(path) ? File.ReadAllText(path) : null;
            if (old == null && !enabled) return;
            var root = old == null ? new JsonObject { ["version"] = 1 } :
                JsonNode.Parse(old)?.AsObject() ?? throw new InvalidDataException("hooks.json 格式不兼容。");
            if (root["version"]?.GetValue<int>() != 1) throw new InvalidDataException("仅支持版本 1。");
            root["hooks"] ??= new JsonObject();
            var hooks = root["hooks"]!.AsObject();
            foreach (string name in Events)
            {
                if (hooks[name] == null && !enabled) continue;
                hooks[name] ??= new JsonArray();
                var list = hooks[name]!.AsArray();
                int original = list.Count;
                for (int i = list.Count-1; i >= 0; i--)
                    if (Ours(list[i])) list.RemoveAt(i);
                if (enabled) list.Add(new JsonObject { ["command"] = Command, ["timeout"] = 2 });
                else if (original > 0 && list.Count == 0) hooks.Remove(name);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                if (old == null) File.Move(temp, path);
                else
                {
                    if (File.ReadAllText(path) != old) throw new IOException("配置已被修改，请重试。");
                    File.Replace(temp, path, path + ".bluemitts.bak");
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        finally { mutex.ReleaseMutex(); }
    }
}
