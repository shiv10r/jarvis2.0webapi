using Jarvis.Api.Endpoints;
using Jarvis.Api.Hubs;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api;

public static class JarvisApp
{
    /// <param name="services">Tests replace a service here (for example a scripted model); the last registration wins.</param>
    public static WebApplication Build(string[] args, Action<IServiceCollection>? services = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = Json.Options.PropertyNamingPolicy;
            o.SerializerOptions.DictionaryKeyPolicy = Json.Options.DictionaryKeyPolicy;
        });
        builder.Services.AddSignalR().AddJsonProtocol(o =>
        {
            o.PayloadSerializerOptions.PropertyNamingPolicy = Json.Options.PropertyNamingPolicy;
            o.PayloadSerializerOptions.DictionaryKeyPolicy = Json.Options.DictionaryKeyPolicy;
        });
        builder.Services.AddProblemDetails();
        // Jarvis:DataDir set = finished runs are saved there and restored after a restart. Unset = memory only.
        builder.Services.AddSingleton(sp => new RunStore(builder.Configuration["Jarvis:DataDir"] is { Length: > 0 } dir ? new FileRunArchive(dir) : null,
            sp.GetService<ILoggerFactory>()?.CreateLogger("Jarvis.RunStore")));
        builder.Services.AddSingleton(new RateGate());
        builder.Services.AddSingleton(new ConversationStore());
        // Text to speech: Groq (default) or ElevenLabs (optional). Picked per request from the configured keys.
        builder.Services.AddSingleton(sp => new SpeakerSelector(builder.Configuration, sp.GetRequiredService<System.Net.Http.HttpClient>()));
        // Outside MCP servers: only the ones in Jarvis:McpServers. No redirects are followed.
        builder.Services.AddSingleton(sp => new Services.Mcp.McpToolSource(builder.Configuration,
            new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) }));
        // Speech to text: Groq Whisper (key read when a request is made). Jarvis:Transcriber=stub is for tests and works in the mock environment only.
        builder.Services.AddSingleton<Jarvis.Providers.ITranscriber>(sp =>
            builder.Configuration["Jarvis:Transcriber"] is "stub" or "stub-fail" && (builder.Configuration["Jarvis:Environment"] ?? "mock") == "mock"
                ? new StubTranscriber(fail: builder.Configuration["Jarvis:Transcriber"] == "stub-fail")
                : new Jarvis.Providers.Live.GroqTranscriber(sp.GetRequiredService<System.Net.Http.HttpClient>(), () => builder.Configuration["GROQ_API_KEY"]));
        builder.Services.AddSingleton<RunStubDriver>();
        builder.Services.AddSingleton<IdempotencyStore>();
        builder.Services.AddSingleton<AuditStore>();
        builder.Services.AddSingleton<ProjectStore>();
        builder.Services.AddSingleton<RunnerStore>();
        builder.Services.AddSingleton(new FeedbackStore(builder.Configuration["Jarvis:DataDir"]));
        builder.Services.AddSingleton<PairingStore>();
        builder.Services.AddSingleton<ApprovalStore>();
        builder.Services.AddSingleton<PolicyService>();
        builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
            p.WithOrigins(AllowedOrigins(builder.Configuration)).AllowAnyHeader().AllowAnyMethod().AllowCredentials())); // only the listed web origins
        builder.Services.AddSingleton(new Jarvis.AgentLoop.Tools.Workspace(WorkspaceRoot(builder.Configuration)));
        builder.Services.AddSingleton<System.Net.Http.HttpClient>(_ => new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(60) });
        // Groq and Gemini are used only when their key variables exist (names GROQ_API_KEY and GEMINI_API_KEY; values are read when a request is made, never stored or logged).
        // With no key the offline brain answers, so a fresh checkout works end to end without any key.
        builder.Services.AddSingleton<Jarvis.Providers.ILlmProvider>(sp => Jarvis.Providers.Live.ProviderRegistry.Build(
            name => builder.Configuration[name], sp.GetRequiredService<System.Net.Http.HttpClient>(), new Jarvis.AgentLoop.OfflineProvider(modelsConfigured: Jarvis.Providers.Live.ProviderRegistry.Configured(name => builder.Configuration[name]).Count > 0),
            new Jarvis.Providers.ProviderRouterOptions { BusyRetryDelay = TimeSpan.FromSeconds(3), OnFailure = m => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Jarvis.Providers").LogWarning("model provider failed, falling back: {Reason}", m) }));
        builder.Services.AddSingleton(sp =>
        {
            Func<string, string?> setting = name => builder.Configuration[name];
            return new WorkflowModel(Jarvis.Providers.Live.ProviderRegistry.Configured(setting).Count == 0
                ? sp.GetRequiredService<Jarvis.Providers.ILlmProvider>()
                : Jarvis.Providers.Live.ProviderRegistry.Build(setting, sp.GetRequiredService<System.Net.Http.HttpClient>(), new Jarvis.AgentLoop.OfflineProvider(modelsConfigured: true),
                    new Jarvis.Providers.ProviderRouterOptions { FirstTokenDeadline = TimeSpan.FromSeconds(25), OnFailure = m => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Jarvis.Providers").LogWarning("build model provider failed: {Reason}", m) }, fallbackWhenBusy: false));
        });
        // Build mode saves each workflow after every step, so a failed or stopped run can be continued.
        builder.Services.AddSingleton<Jarvis.AgentLoop.Workflows.IWorkflowStore>(_ => builder.Configuration["Jarvis:DataDir"] is { Length: > 0 } dataDir
            ? new Jarvis.AgentLoop.Workflows.FileWorkflowStore(Path.Combine(dataDir, "workflows"))
            : new Jarvis.AgentLoop.Workflows.MemoryWorkflowStore());
        builder.Services.AddSingleton(new Jarvis.AgentLoop.Tools.UndoStore());
        builder.Services.AddSingleton(new Jarvis.AgentLoop.Tools.WriteLedger(builder.Configuration["Jarvis:DataDir"]));
        builder.Services.AddSingleton(new Jarvis.Providers.UsageLedger());
        builder.Services.AddSingleton(new Jarvis.AgentLoop.Tools.MemoryBook(builder.Configuration["Jarvis:DataDir"] is { Length: > 0 } memoryDir ? Path.Combine(memoryDir, "memory") : null));
        builder.Services.AddSingleton<AgentRunDriver>();
        // Jarvis:Driver=stub keeps the status-only walk (contract tests); the default is the real agent loop.
        builder.Services.AddSingleton<IRunDriver>(sp => builder.Configuration["Jarvis:Driver"] == "stub" ? sp.GetRequiredService<RunStubDriver>() : sp.GetRequiredService<AgentRunDriver>());

        // ASP.NET's own request log prints the full URL, and the live-stream URL carries ?access_token=. Ours (UseRequestLog) prints the path only.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

        services?.Invoke(builder.Services);
        var app = builder.Build();
        // One line at start-up, names only: which live models this process can see (so "why is it offline?" is answered in the first line of the log).
        var live = Jarvis.Providers.Live.ProviderRegistry.Configured(name => builder.Configuration[name]);
        app.Logger.LogInformation("Models: {Models}", live.Count == 0 ? "none (offline brain only: no GROQ_API_KEY or GEMINI_API_KEY seen by this process)" : string.Join(", ", live));
        app.UseSecurityHeaders();
        app.UseLocalHostOnly();
        app.UseRequestLog();
        app.UseExceptionHandler();
        app.UseCors();
        app.UseIdempotency();
        app.MapHealthEndpoints();
        app.MapPreviewEndpoints();
        app.MapMeEndpoints();
        app.MapRunEndpoints();
        app.MapRunControlEndpoints();
        app.MapProjectEndpoints();
        app.MapRunnerEndpoints();
        app.MapApprovalEndpoints();
        app.MapPolicyEndpoints();
        app.MapAuditEndpoints();
        app.MapMcpEndpoints();
        app.MapVoiceEndpoints();
        app.MapSpeakEndpoints();
        app.MapFeedbackEndpoints();
        app.MapWorkspaceEndpoints();
        app.MapUsageEndpoints();
        app.MapMemoryEndpoints();
        app.MapHub<AgentHub>("/hubs/agent");
        return app;
    }

    private static void UseIdempotency(this WebApplication app)
    {
        const int maxBodyBytes = 1024 * 1024;
        app.Use(async (ctx, next) =>
        {
            var key = ctx.Request.Headers["Idempotency-Key"].ToString();
            // Voice routes are never cached: a replayed audio reply would sit in memory for a day (up to 5 MB each).
            if (!IsMutation(ctx.Request.Method) || !Guid.TryParse(key, out _) || ctx.Request.Path.StartsWithSegments("/api/v1/voice"))
            {
                await next();
                return;
            }

            var config = ctx.RequestServices.GetRequiredService<IConfiguration>();
            var caller = Caller.From(ctx, config);
            if (caller is null)
            {
                await next();
                return;
            }

            var body = await ReadBody(ctx.Request, maxBodyBytes);
            if (body is null)
            {
                var tooLarge = Problems.Make(ctx, 413, "body_too_large", "Request body too large");
                await tooLarge.ExecuteAsync(ctx);
                return;
            }

            var bodyHash = IdempotencyStore.HashBody(body);
            var cache = ctx.RequestServices.GetRequiredService<IdempotencyStore>();
            var cacheKey = caller.UserId + " " + ctx.Request.Method + " " + ctx.Request.Path + " " + key;
            var gate = cache.LockFor(cacheKey);
            await gate.WaitAsync();
            try
            {
                if (cache.HasDifferentBody(cacheKey, bodyHash))
                {
                    var problem = Problems.Unprocessable(ctx, "idempotency_key_reused",
                        "Idempotency key was used with a different request body");
                    await problem.ExecuteAsync(ctx);
                    return;
                }

                cache.Observe(cacheKey, bodyHash);
                if (cache.TryGet(cacheKey, bodyHash, out var cached))
                {
                    ctx.Response.StatusCode = cached.Status;
                    if (cached.ContentType is not null) ctx.Response.ContentType = cached.ContentType;
                    if (cached.RetryAfter is not null) ctx.Response.Headers.RetryAfter = cached.RetryAfter;
                    await ctx.Response.Body.WriteAsync(cached.Body);
                    return;
                }

                var original = ctx.Response.Body;
                using var buffer = new MemoryStream();
                ctx.Response.Body = buffer;
                try { await next(); }
                finally { ctx.Response.Body = original; }
                var bytes = buffer.ToArray();
                if (IdempotencyStore.IsCacheable(ctx.Response.StatusCode))
                {
                    var retryAfter = ctx.Response.Headers.RetryAfter.ToString();
                    cache.Put(cacheKey, new CachedResponse(ctx.Response.StatusCode, ctx.Response.ContentType,
                        bytes, bodyHash, string.IsNullOrEmpty(retryAfter) ? null : retryAfter));
                }

                if (bytes.Length > 0) await ctx.Response.Body.WriteAsync(bytes);
            }
            finally { gate.Release(); }
        });
    }

    private static async Task<byte[]?> ReadBody(HttpRequest request, int maxBytes)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > maxBytes) return null;
            buffer.Write(chunk, 0, read);
        }

        var bytes = buffer.ToArray();
        request.Body = new MemoryStream(bytes, writable: false);
        request.ContentLength = bytes.Length;
        return bytes;
    }

    private static bool IsMutation(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

    /// <summary>Jarvis:AllowedOrigins is a comma-separated list (the deployed web app). Without it only the local dev origins are allowed. A wildcard is never accepted.</summary>
    public static string[] AllowedOrigins(IConfiguration c)
    {
        var configured = (c["Jarvis:AllowedOrigins"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(o => o != "*" && Uri.TryCreate(o, UriKind.Absolute, out var u) && (u.Scheme is "https" or "http") && u.AbsolutePath == "/").Select(o => o.TrimEnd('/')).ToArray();
        return configured.Length > 0 ? configured : ["http://localhost:5173", "http://127.0.0.1:5173"];
    }

    private static string WorkspaceRoot(IConfiguration c)
    {
        var root = c["Jarvis:WorkspaceRoot"] ?? Path.Combine(AppContext.BaseDirectory, "workspace");
        Directory.CreateDirectory(root);
        return root;
    }
}
