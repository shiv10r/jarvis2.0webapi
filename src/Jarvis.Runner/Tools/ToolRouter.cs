using System.Collections.Concurrent;
using System.Diagnostics;
using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tools;

public delegate void ChunkHandler(string callId, string stream, int chunkIndex, string text, int secretsMasked);

/// <summary>
/// Single entry point for every tool call. Deny by default: unknown tools, T2+ tools without a
/// grant, and anything outside the implemented set are refused. Every call is audited.
/// </summary>
public sealed class ToolRouter
{
    private static readonly Dictionary<string, int> Tiers = new()
    {
        ["fs.read"] = 0, ["fs.list"] = 0, ["git.status"] = 0, ["git.diff"] = 0,
        ["fs.write"] = 1, ["fs.patch"] = 1, ["fs.delete"] = 1, ["shell.run"] = 1, ["test.run"] = 1,
        ["git.push"] = 2, ["pr.open"] = 2, ["pkg.install"] = 2, ["net.fetch"] = 2,
    };

    private readonly ToolContext _ctx;
    private readonly IAuditSink _audit;
    private readonly FsReadTools _read;
    private readonly FsWriteTools _write;
    private readonly FsDeleteTool _delete;
    private readonly ShellTools _shell;
    private readonly GitTools _git;
    private readonly ConcurrentDictionary<string, (string RunId, CancellationTokenSource Cts)> _active = new();

    public ToolRouter(SandboxOptions options, IAuditSink audit, SecretMasker? masker = null)
    {
        _ctx = new ToolContext(options, masker);
        _audit = audit;
        _read = new FsReadTools(_ctx);
        _write = new FsWriteTools(_ctx);
        _delete = new FsDeleteTool(_ctx);
        _shell = new ShellTools(_ctx);
        _git = new GitTools(_ctx);
    }

    public ToolContext Context => _ctx;

    /// <summary>Stop one call: kills its process tree.</summary>
    public bool Cancel(string callId)
    {
        if (!_active.TryGetValue(callId, out var a)) return false;
        a.Cts.Cancel();
        return true;
    }

    /// <summary>Stop every call of a run.</summary>
    public int CancelRun(string runId)
    {
        var n = 0;
        foreach (var (_, a) in _active.Where(kv => kv.Value.RunId == runId).ToList()) { a.Cts.Cancel(); n++; }
        return n;
    }

    public async Task<ToolResult> ExecuteAsync(ToolCall call, ChunkHandler? onChunk, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _active[call.CallId] = (call.RunId, cts);
        ToolResult result;
        var tier = Tiers.GetValueOrDefault(call.Tool, -1);
        try
        {
            result = tier switch
            {
                < 0 => ToolResult.Fail("tool_unavailable", $"Unknown tool '{call.Tool}'."),
                >= 2 => ToolResult.Fail("grant_invalid", $"{call.Tool} is T2 and needs a signed grant; the lite runner does not implement network tools."),
                _ => await Dispatch(call, new ToolArgs(call.Args), onChunk, cts.Token),
            };
        }
        catch (ToolArgs.Invalid e) { result = ToolResult.Fail("schema.invalid", e.Message); }
        catch (OperationCanceledException) { result = ToolResult.Fail("cancelled", "Cancelled."); }
        catch (Exception) { result = ToolResult.Fail("internal", "Unexpected runner error."); }
        finally { _active.TryRemove(call.CallId, out _); }

        sw.Stop();
        result = result with { DurationMs = sw.ElapsedMilliseconds };
        _audit.Record(new AuditEntry(_ctx.Options.Clock.GetUtcNow(), call.RunId, call.CallId, call.Tool, Math.Max(tier, 0),
            ToolArgs.Hash(call.Args), result.Ok, result.Error?.Code, result.DurationMs));
        return result;
    }

    private async Task<ToolResult> Dispatch(ToolCall c, ToolArgs a, ChunkHandler? onChunk, CancellationToken ct)
    {
        var idx = 0;
        OutputHandler? output = onChunk is null ? null
            : (stream, text, masked) => onChunk(c.CallId, stream, Interlocked.Increment(ref idx) - 1, text, masked);
        return c.Tool switch
        {
            "fs.read" => _read.Read(c.CallId, a),
            "fs.list" => _read.List(a),
            "fs.write" => _write.Write(a),
            "fs.patch" => _write.Patch(a),
            "fs.delete" => _delete.Delete(a),
            "shell.run" => await _shell.ShellRun(c.CallId, a, output, ct),
            "test.run" => await _shell.TestRun(c.CallId, a, output, ct),
            "git.status" => await _git.Status(ct),
            "git.diff" => await _git.Diff(c.CallId, a, ct),
            _ => ToolResult.Fail("tool_unavailable", $"Tool '{c.Tool}' is not implemented."),
        };
    }
}
