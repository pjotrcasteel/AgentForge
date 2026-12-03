using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace AgentForge.TechnicalDebt;

internal static class TaskApi
{
    internal static async Task RunAsync(TaskLedger ledger, string tenantId, string audience)
    {
        if (!Guid.TryParse(tenantId, out var tenant))
        {
            throw new InvalidOperationException("A single Entra tenant ID is required.");
        }

        var issuer = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
        var builder = WebApplication.CreateBuilder();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.Authority = issuer;
            options.Audience = audience;
            options.MapInboundClaims = false;
            options.TokenValidationParameters.ValidIssuer = issuer;
            options.TokenValidationParameters.RoleClaimType = "roles";
        });
        builder.Services.AddAuthorizationBuilder().AddPolicy("Investigate", policy => policy.RequireAuthenticatedUser()
            .RequireRole("TechnicalDebt.Investigate")
            .RequireAssertion(context => Guid.TryParse(context.User.FindFirstValue("oid"), out _)
                && Guid.TryParse(context.User.FindFirstValue("tid"), out var tokenTenant) && tokenTenant == tenant));

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/healthz", () => Results.Ok(new { status = "alive" })).AllowAnonymous();
        var tasks = app.MapGroup("/v1/investigations").RequireAuthorization("Investigate");
        tasks.MapPut("/{id:guid}", async (Guid id, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (id == Guid.Empty)
            {
                return Results.BadRequest();
            }

            var task = await ledger.SubmitAsync(id, Owner(user), ct);
            return task is null ? Results.NotFound() : Results.Accepted($"/v1/investigations/{id}", task);
        });
        tasks.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var task = await ledger.GetAsync(id, Owner(user), ct);
            return task is null ? Results.NotFound() : Results.Ok(task);
        });
        tasks.MapPost("/{id:guid}/cancel", async (Guid id, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var task = await ledger.CancelAsync(id, Owner(user), ct);
            return task is null ? Results.NotFound() : Results.Ok(task);
        });
        await app.RunAsync();
    }

    private static Guid Owner(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("oid")!);
}
