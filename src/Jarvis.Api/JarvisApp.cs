using Jarvis.Api.Endpoints;
using Jarvis.Api.Hubs;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api;

public static class JarvisApp
{
    public static WebApplication Build(string[] args)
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
        builder.Services.AddSingleton<RunStore>();
        builder.Services.AddSingleton<RunStubDriver>();
        builder.Services.AddSingleton<IdempotencyStore>();
        builder.Services.AddSingleton<AuditStore>();
        builder.Services.AddSingleton<ProjectStore>();
        builder.Services.AddSingleton<RunnerStore>();
        builder.Services.AddSingleton<PairingStore>();
        builder.Services.AddSingleton<ApprovalStore>();
        builder.Services.AddSingleton<PolicyService>();

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseIdempotency();
        app.MapHealthEndpoints();
        app.MapMeEndpoints();
        app.MapRunEndpoints();
        app.MapRunControlEndpoints();
        app.MapProjectEndpoints();
        app.MapRunnerEndpoints();
        app.MapApprovalEndpoints();
        app.MapPolicyEndpoints();
        app.MapAuditEndpoints();
        app.MapHub<AgentHub>("/hubs/agent");
        return app;
    }

    private static void UseIdempotency(this WebApplication app)
    {
        const int maxBodyBytes = 1024 * 1024;
        app.Use(async (ctx, next) =>
        {
            var key = ctx.Request.Headers["Idempotency-Key"].ToString();
            if (!IsMutation(ctx.Request.Method) || !Guid.TryParse(key, out _))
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
}
