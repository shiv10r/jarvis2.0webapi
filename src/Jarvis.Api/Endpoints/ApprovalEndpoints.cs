using Jarvis.Api.Endpoints;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class ApprovalEndpoints
{
    private static readonly string[] Statuses = ["pending", "approved", "denied", "expired", "cancelled"];

    public static void MapApprovalEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/approvals");
        g.MapGet("/", List);
        g.MapGet("/{id}", Get);
        g.MapPost("/{id}/decision", Decide);
    }

    private static IResult List(HttpContext ctx, IConfiguration config, ApprovalStore approvals,
        string? status = null, int limit = 20, string? cursor = null)
    {
        if (Unauthorized(ctx, config) is { } error) return error;
        if (status is not null && !Statuses.Contains(status, StringComparer.Ordinal))
            return Problems.Validation(ctx, "status", "unknown approval status");
        return Paging.Page(ctx, approvals.List(status), limit, cursor);
    }

    private static IResult Get(HttpContext ctx, string id, IConfiguration config, ApprovalStore approvals)
    {
        if (Unauthorized(ctx, config) is { } error) return error;
        approvals.List(null);
        return approvals.View(id) is { } view ? Results.Ok(view) : Problems.NotFound(ctx);
    }

    private static IResult Decide(HttpContext ctx, string id, ApprovalDecisionRequest? body, IConfiguration config,
        ApprovalStore approvals, AuditStore audit)
    {
        var caller = Authorize(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (!caller.Trusted) return Problems.Forbidden(ctx, "forbidden", "Device is not trusted");
        var record = approvals.Get(id);
        if (record is null) return Problems.NotFound(ctx);
        if (StateError(ctx, record, approvals) is { } stateError) return stateError;
        if (body is null || body.Decision is not ("approve" or "deny") || string.IsNullOrWhiteSpace(body.Nonce))
            return Problems.Validation(ctx, "decision", "decision and nonce are required");
        if (!string.Equals(record.Nonce, body.Nonce, StringComparison.Ordinal))
        {
            approvals.SetStatus(id, "cancelled");
            return Problems.Conflict(ctx, "conflict", "Approval preview changed");
        }

        if (body.Decision == "deny")
        {
            approvals.SetStatus(id, "denied");
            audit.Add(AuditStore.Entry("approval", new AuditActor("user", caller.UserId),
                "denied approval " + id, record.RunId, id, decision: "deny"));
            return Results.Ok(new ApprovalDecisionResponse("denied", id, null, null));
        }

        if (body.Proof is null) return Problems.Validation(ctx, "proof", "proof is required");
        var secondDeviceNeeded = record.Kind == "pin_second_device" && record.Remaining.Contains("second_device");
        if (secondDeviceNeeded && body.Proof.Method != "tap")
            return Problems.Validation(ctx, "proof.method", "Second device must tap");
        if (!secondDeviceNeeded && record.Kind == "pin_second_device" && body.Proof.Method != "pin")
            return Problems.Validation(ctx, "proof.method", "First device must use PIN");

        var proofError = ApplyProof(ctx, record, body.Proof, caller, approvals);
        if (proofError is not null)
        {
            audit.Add(AuditStore.Entry("approval", new AuditActor("user", caller.UserId),
                "rejected approval proof for " + id, record.RunId, id, decision: "deny"));
            return proofError;
        }

        if (secondDeviceNeeded)
        {
            if (approvals.FirstDevice(id) == caller.DeviceId || !caller.Trusted)
                return Problems.Forbidden(ctx, "device_not_allowed", "A different trusted device must tap");
            return Approve(approvals.Get(id)!, caller, audit, approvals);
        }

        if (record.Kind == "pin_second_device")
        {
            audit.Add(AuditStore.Entry("approval", new AuditActor("user", caller.UserId),
                "first factor approved for " + id, record.RunId, id, decision: "allow"));
            return Results.Ok(new ApprovalDecisionResponse("pending", id, null, ["second_device"]));
        }

        return Approve(approvals.Get(id)!, caller, audit, approvals);
    }

    private static IResult Approve(ApprovalRecord record, Caller caller, AuditStore audit, ApprovalStore approvals)
    {
        var grant = approvals.MintGrant(record);
        approvals.SetStatus(record.Id, "approved");
        audit.Add(AuditStore.Entry("approval", new AuditActor("user", caller.UserId),
            "approved approval " + record.Id, record.RunId, record.Id, decision: "allow"));
        return Results.Ok(new ApprovalDecisionResponse("approved", record.Id,
            new GrantView(grant.Id, grant.ExpiresAt, true), null));
    }

    private static IResult? ApplyProof(HttpContext ctx, ApprovalRecord record, ApprovalProof proof, Caller caller,
        ApprovalStore approvals)
    {
        if (record.ExpiresAt <= DateTimeOffset.UtcNow) { approvals.SetStatus(record.Id, "expired"); }
        if (record.Kind == "tap_count" && proof.SpokenCount != record.DryRun?.Count)
            return Problems.Unprocessable(ctx, "count_mismatch", "Count does not match dry run");
        if (proof.Method == "tap") return null;
        if (record.Kind is ("pin" or "pin_second_device"))
        {
            if (caller.DeviceKind != "desktop") return Problems.Forbidden(ctx, "device_not_allowed", "PIN needs a desktop");
            if (approvals.PinLocked(record.Id, out var retryAfter)) return Problems.RateLimited(ctx, retryAfter);
            if (!approvals.VerifyPin(proof.Pin))
            {
                approvals.RecordPinFailure(record.Id);
                approvals.PinLocked(record.Id, out retryAfter);
                return retryAfter > 0
                    ? Problems.RateLimited(ctx, retryAfter)
                    : Problems.Unprocessable(ctx, "pin_invalid", "PIN is invalid");
            }

            if (record.Kind == "pin_second_device") approvals.SetFirstDevice(record.Id, caller.DeviceId);
            return null;
        }

        return Problems.Validation(ctx, "proof.method", "This approval needs a supported proof");
    }

    private static IResult? StateError(HttpContext ctx, ApprovalRecord record, ApprovalStore approvals)
    {
        if (record.Status == "pending" && record.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            approvals.SetStatus(record.Id, "expired");
            return Problems.Conflict(ctx, "approval_expired", "Approval expired");
        }

        return record.Status switch
        {
            "approved" or "denied" or "cancelled" => Problems.Conflict(ctx, "approval_used", "Approval already used"),
            "expired" => Problems.Conflict(ctx, "approval_expired", "Approval expired"),
            _ => null
        };
    }

    private static Caller? Authorize(HttpContext ctx, IConfiguration config)
    {
        var caller = Caller.From(ctx, config);
        return caller is { IsDemo: false } ? caller : null;
    }

    private static IResult? Unauthorized(HttpContext ctx, IConfiguration config)
    {
        var caller = Caller.From(ctx, config);
        return caller is { IsDemo: false } ? null : Problems.Unauthenticated(ctx);
    }
}
