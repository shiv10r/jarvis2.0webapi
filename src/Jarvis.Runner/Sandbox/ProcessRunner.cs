using System.Diagnostics;
using System.Text;

namespace Jarvis.Runner.Sandbox;

public delegate void OutputHandler(string stream, string text, int secretsMasked);

public sealed record ProcessRequest(
    string Exe, IReadOnlyList<string> Args, string Cwd, IReadOnlyDictionary<string, string> Env,
    TimeSpan Timeout, string? Stdin = null, OutputHandler? OnOutput = null);

public sealed record ProcessOutcome(
    int ExitCode, bool TimedOut, bool Cancelled, bool Truncated, int SecretsMasked, string Stdout, string Stderr);

/// <summary>
/// Starts one process with a scrubbed environment, no shell, a timeout, an output cap and secret
/// masking. Timeout, cancel and cap overflow all kill the whole process tree.
/// </summary>
public sealed class ProcessRunner(SandboxOptions options, SecretMasker masker)
{
    public async Task<ProcessOutcome> RunAsync(ProcessRequest r, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(r.Exe)
        {
            WorkingDirectory = r.Cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment.Clear();
        foreach (var (k, v) in r.Env) psi.Environment[k] = v;
        foreach (var a in r.Args) psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        try { proc.Start(); }
        catch (Exception e)
        {
            return new ProcessOutcome(-1, false, false, false, 0, "", $"failed to start: {e.Message}");
        }

        using var tree = ProcessTree.Create(proc);
        // Fail closed: a process that could not be put under the resource caps is stopped at once instead of running without them.
        var applied = tree.VerifyLimits();
        if (applied.Outcome == "deny")
        {
            tree.Kill();
            return new ProcessOutcome(-1, false, false, false, 0, "", $"{applied.Rule}: {applied.Reason}");
        }
        var state = new OutputState(options.MaxOutputBytes, masker, r.OnOutput, tree.Kill);
        try
        {
            if (r.Stdin is not null) await proc.StandardInput.WriteAsync(r.Stdin);
            proc.StandardInput.Close();
        }
        catch (IOException) { /* child closed stdin early */ }

        var pumps = new[]
        {
            Task.Run(() => Pump(proc.StandardOutput, "stdout", state, options.MaxOutputBytes)),
            Task.Run(() => Pump(proc.StandardError, "stderr", state, options.MaxOutputBytes)),
        };

        using var timeoutCts = new CancellationTokenSource(r.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        try { await proc.WaitForExitAsync(linked.Token); }
        catch (OperationCanceledException)
        {
            tree.Kill();
            await proc.WaitForExitAsync(CancellationToken.None);
        }
        await Task.WhenAny(Task.WhenAll(pumps), Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None));

        var cancelled = ct.IsCancellationRequested;
        var timedOut = !cancelled && timeoutCts.IsCancellationRequested;
        return new ProcessOutcome(proc.ExitCode, timedOut, cancelled, state.Truncated, state.Masked,
            state.Text("stdout"), state.Text("stderr"));
    }

    public static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (Exception) { /* already gone */ }
    }

    private static async Task Pump(StreamReader reader, string stream, OutputState state, int cap)
    {
        var buf = new char[4096];
        var pending = new StringBuilder();
        while (true)
        {
            int n;
            try { n = await reader.ReadAsync(buf.AsMemory()); }
            catch (Exception) { break; }
            if (n == 0) break;
            pending.Append(buf, 0, n);
            var s = pending.ToString();
            var nl = s.LastIndexOf('\n');
            var openKey = s.Contains("-----BEGIN", StringComparison.Ordinal) && !s.Contains("-----END", StringComparison.Ordinal);
            if (nl >= 0 && !openKey) { state.Emit(stream, s[..(nl + 1)]); pending.Clear().Append(s, nl + 1, s.Length - nl - 1); }
            else if (pending.Length > cap) { state.Stop(); break; }
        }
        if (pending.Length > 0) state.Emit(stream, pending.ToString());
    }

    private sealed class OutputState(int cap, SecretMasker masker, OutputHandler? handler, Action kill)
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, StringBuilder> _text = new() { ["stdout"] = new(), ["stderr"] = new() };
        private long _bytes;
        public bool Truncated { get; private set; }
        public int Masked { get; private set; }

        public string Text(string stream) { lock (_gate) return _text[stream].ToString(); }

        public void Stop()
        {
            kill();
            lock (_gate)
            {
                if (Truncated) return;
                Truncated = true;
                handler?.Invoke("system", $"output truncated at {(cap == 1_000_000 ? "1 MB" : cap + " bytes")}", 0);
            }
        }

        public void Emit(string stream, string raw)
        {
            lock (_gate)
            {
                if (Truncated) return;
                var (text, count) = masker.Apply(raw);
                var room = cap - _bytes;
                var bytes = Encoding.UTF8.GetByteCount(text);
                var over = bytes > room;
                if (over)
                {
                    var max = (int)Math.Max(0, Math.Min(text.Length, room));
                    text = text[..max];
                    bytes = Encoding.UTF8.GetByteCount(text);
                }
                _bytes += bytes;
                Masked += count;
                if (text.Length > 0)
                {
                    _text[stream].Append(text);
                    handler?.Invoke(stream, text, count);
                }
                if (over || _bytes >= cap)
                {
                    Truncated = over;
                    if (over)
                    {
                        handler?.Invoke("system", $"output truncated at {(cap == 1_000_000 ? "1 MB" : cap + " bytes")}", 0);
                        kill();
                    }
                }
            }
        }
    }
}
