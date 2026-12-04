using System.Text.Json;
using Jarvis.Runner.Sandbox;
using Jarvis.Runner.Tools;

// Console host. One JSON object per stdin line:
//   {"runId":"run_1","callId":"tc_1","tool":"fs.read","args":{...}}
//   {"cancel":"tc_1"}   {"cancelRun":"run_1"}
// One JSON object per stdout line: {"type":"output",...} and {"type":"completed",...}.
var root = ArgValue("--root") ?? Environment.GetEnvironmentVariable("JARVIS_WORKSPACE");
if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
{
    Console.Error.WriteLine("usage: Jarvis.Runner --root <workspace> [--audit <file.jsonl>]");
    return 2;
}

var auditPath = ArgValue("--audit") ?? Path.Combine(Path.GetTempPath(), "jarvis-runner", "audit.jsonl");
var router = new ToolRouter(new SandboxOptions(root), new FileAuditSink(auditPath));
var gate = new object();
var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never };
var running = new List<Task>();

void Emit(object o) { lock (gate) Console.Out.WriteLine(JsonSerializer.Serialize(o, json)); }

string? line;
while ((line = Console.In.ReadLine()) is not null)
{
    try
    {
        using var doc = JsonDocument.Parse(line);
        var r = doc.RootElement.Clone();
        if (r.TryGetProperty("cancel", out var cc)) { router.Cancel(cc.GetString() ?? ""); continue; }
        if (r.TryGetProperty("cancelRun", out var cr)) { router.CancelRun(cr.GetString() ?? ""); continue; }
        var call = new ToolCall(
            r.GetProperty("runId").GetString() ?? "", r.GetProperty("callId").GetString() ?? "",
            r.GetProperty("tool").GetString() ?? "", r.TryGetProperty("args", out var a) ? a : default);
        running.Add(Task.Run(async () =>
        {
            var result = await router.ExecuteAsync(call, (id, stream, i, text, masked) =>
                Emit(new { type = "output", callId = id, stream, chunkIndex = i, text, secretsMasked = masked }));
            Emit(new { type = "completed", callId = call.CallId, result });
        }));
    }
    catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
    {
        Emit(new { type = "error", code = "schema.invalid", message = "Malformed request line." });
    }
}
await Task.WhenAll(running);
return 0;

static string? ArgValue(string name)
{
    var args = Environment.GetCommandLineArgs();
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
