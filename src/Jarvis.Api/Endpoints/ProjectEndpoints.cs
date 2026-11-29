using Jarvis.Api.Endpoints;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class ProjectEndpoints
{
    public static void MapProjectEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/projects");
        g.MapGet("/", List);
        g.MapPost("/", Create);
        g.MapGet("/{id}", Get);
        g.MapPatch("/{id}", Patch);
    }

    private static IResult List(HttpContext ctx, IConfiguration config, ProjectStore projects,
        int limit = 20, string? cursor = null)
    {
        if (Caller.From(ctx, config) is null) return Problems.Unauthenticated(ctx);
        return Paging.Page(ctx, projects.List(), limit, cursor);
    }

    private static IResult Get(HttpContext ctx, string id, IConfiguration config, ProjectStore projects)
    {
        if (Caller.From(ctx, config) is null) return Problems.Unauthenticated(ctx);
        return projects.Get(id) is { } project ? Results.Ok(project) : Problems.NotFound(ctx);
    }

    private static IResult Create(HttpContext ctx, CreateProjectRequest? body, IConfiguration config,
        ProjectStore projects, RunnerStore runners, RunStore runs, RunStubDriver driver, AuditStore audit)
    {
        var caller = Authorize(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        var errors = Validate(body);
        if (errors.Count > 0)
            return Problems.Make(ctx, 400, "validation_failed", "Validation failed", errors: errors);
        if (runners.Get(body!.RunnerId!) is null) return Problems.NotFound(ctx);
        if (!runners.IsOnline(body.RunnerId!))
            return Problems.Make(ctx, 503, "runner_offline", "Runner offline");
        if (projects.NameExists(body.Name!))
            return Problems.Conflict(ctx, "conflict", "Project already exists");

        var project = new Project(Ids.New("prj"), body.Name!, body.RunnerId!, body.Source!, body.BaseBranch!,
            [], new ProjectCommands(null, null, false), "grp_jv2", DateTimeOffset.UtcNow);
        if (!projects.Add(project)) return Problems.Conflict(ctx, "conflict", "Project already exists");
        var run = runs.Create(new CreateRunRequest(null, project.Id, "code",
            new RunInput("text", "T0 onboarding scan for " + project.Name)));
        driver.Start(run.Id);
        audit.Add(AuditStore.Entry("tool_call", new AuditActor("user", caller.UserId),
            "created project " + project.Name, run.Id, tool: "project.create", tier: "T1", decision: "allow"));
        return Results.Json(new { project, runId = run.Id }, Json.Options, statusCode: 202);
    }

    private static IResult Patch(HttpContext ctx, string id, PatchProjectRequest? body, IConfiguration config,
        ProjectStore projects, AuditStore audit)
    {
        var caller = Authorize(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (projects.Get(id) is not { } current) return Problems.NotFound(ctx);
        if (body is null) return Problems.Validation(ctx, "body", "body is required");
        if (body.BaseBranch is { } branch && string.IsNullOrWhiteSpace(branch))
            return Problems.Validation(ctx, "baseBranch", "baseBranch is required");
        var commands = body.Commands is null
            ? current.Commands
            : new ProjectCommands(body.Commands.Build, body.Commands.Test, true);
        var updated = current with { BaseBranch = body.BaseBranch ?? current.BaseBranch, Commands = commands };
        projects.Replace(updated);
        audit.Add(AuditStore.Entry("tool_call", new AuditActor("user", caller.UserId),
            "updated project " + updated.Name, tool: "project.patch", tier: "T1", decision: "allow"));
        return Results.Ok(updated);
    }

    private static Caller? Authorize(HttpContext ctx, IConfiguration config)
    {
        var caller = Caller.From(ctx, config);
        return caller is { IsDemo: false } ? caller : null;
    }

    private static Dictionary<string, string[]> Validate(CreateProjectRequest? b)
    {
        var e = new Dictionary<string, string[]>();
        if (b is null) { e["body"] = ["body is required"]; return e; }
        if (string.IsNullOrWhiteSpace(b.Name)) e["name"] = ["name is required"];
        if (string.IsNullOrWhiteSpace(b.RunnerId)) e["runnerId"] = ["runnerId is required"];
        if (string.IsNullOrWhiteSpace(b.BaseBranch)) e["baseBranch"] = ["baseBranch is required"];
        if (b.Source is null) e["source"] = ["source is required"];
        else if (b.Source.Kind == "github" && string.IsNullOrWhiteSpace(b.Source.Repo))
            e["source.repo"] = ["repo is required for github sources"];
        else if (b.Source.Kind == "local" && string.IsNullOrWhiteSpace(b.Source.Path))
            e["source.path"] = ["path is required for local sources"];
        else if (b.Source.Kind is not ("github" or "local"))
            e["source.kind"] = ["must be github or local"];
        return e;
    }
}
