using Jarvis.MockServer.Endpoints;
using Jarvis.MockServer.Hubs;
using Jarvis.MockServer.Services;

namespace Jarvis.MockServer;

public static class MockServerApp
{
    public static WebApplication Build(string[]? args = null, string? url = null)
    {
        var builder = WebApplication.CreateBuilder(args ?? []);
        builder.WebHost.UseUrls(url ?? "http://localhost:5199");
        builder.Services.AddSingleton(_ => new ScenarioRepository(builder.Environment.ContentRootPath));
        builder.Services.AddSingleton<ScenarioRunner>();
        builder.Services.AddSignalR().AddJsonProtocol(o =>
        {
            o.PayloadSerializerOptions.PropertyNamingPolicy = Jarvis.Contracts.Json.Options.PropertyNamingPolicy;
            o.PayloadSerializerOptions.DictionaryKeyPolicy = Jarvis.Contracts.Json.Options.DictionaryKeyPolicy;
        });
        builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
            p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

        var app = builder.Build();
        app.UseCors();
        app.MapMockEndpoints();
        app.MapHub<AgentHub>("/hubs/agent");
        return app;
    }
}
