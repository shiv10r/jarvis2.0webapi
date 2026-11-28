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
        // The web app runs on 5173 in development; only that origin may call the API from a browser.
        builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
            p.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
        builder.Services.AddSingleton<RunStore>();
        builder.Services.AddSingleton<ApprovalBroker>();
        builder.Services.AddSingleton(new Jarvis.AgentLoop.Tools.Workspace(Workspace(builder.Configuration)));
        builder.Services.AddSingleton<Jarvis.Providers.ILlmProvider, Jarvis.AgentLoop.OfflineProvider>(); // replaced by the provider registry when keys exist
        builder.Services.AddSingleton<RunStubDriver>();
        builder.Services.AddSingleton<AgentRunDriver>();
        // Jarvis:Driver=stub keeps the old status-only walk (used by the skeleton tests); the default is the real agent loop.
        builder.Services.AddSingleton<IRunDriver>(sp => builder.Configuration["Jarvis:Driver"] == "stub" ? sp.GetRequiredService<RunStubDriver>() : sp.GetRequiredService<AgentRunDriver>());

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseCors();
        app.MapHealthEndpoints();
        app.MapRunEndpoints();
        app.MapHub<AgentHub>("/hubs/agent");
        return app;
    }

    private static string Workspace(IConfiguration c)
    {
        var root = c["Jarvis:WorkspaceRoot"] ?? Path.Combine(AppContext.BaseDirectory, "workspace");
        Directory.CreateDirectory(root);
        return root;
    }
}
