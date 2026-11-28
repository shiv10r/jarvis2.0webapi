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
        app.Use(async (ctx, next) =>
        {
            var key = ctx.Request.Headers["Idempotency-Key"].ToString();
            if (!IsMutation(ctx.Request.Method) || !Guid.TryParse(key, out _))
            {
                await next();
                return;
            }

            var cache = ctx.RequestServices.GetRequiredService<IdempotencyStore>();
            var cacheKey = ctx.Request.Method + " " + ctx.Request.Path + " " + key + " " +
                           ctx.Request.Headers["X-Device-Id"];
            if (cache.TryGet(cacheKey, out var cached))
            {
                ctx.Response.StatusCode = cached.Status;
                if (cached.ContentType is not null) ctx.Response.ContentType = cached.ContentType;
                await ctx.Response.Body.WriteAsync(cached.Body);
                return;
            }

            var body = ctx.Response.Body;
            using var buffer = new MemoryStream();
            ctx.Response.Body = buffer;
            try { await next(); }
            finally { ctx.Response.Body = body; }
            var bytes = buffer.ToArray();
            cache.Put(cacheKey, new CachedResponse(ctx.Response.StatusCode, ctx.Response.ContentType, bytes));
            if (bytes.Length > 0) await ctx.Response.Body.WriteAsync(bytes);
        });
    }

    private static bool IsMutation(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);
}
