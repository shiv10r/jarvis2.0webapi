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

        var app = builder.Build();
        app.UseExceptionHandler();
        app.MapHealthEndpoints();
        app.MapRunEndpoints();
        app.MapHub<AgentHub>("/hubs/agent");
        return app;
    }
}
