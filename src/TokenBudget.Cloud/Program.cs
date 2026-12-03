using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using TokenBudget.Application;
using TokenBudget.Cloud;
using TokenBudget.Cloud.Gateway;
using TokenBudget.Cloud.Persistence;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
string Required(string key) => builder.Configuration[key] is { Length: > 0 } value
    ? value : throw new InvalidOperationException("Missing cloud configuration: " + key);

string tenant = Required("Identity:TenantId");
string audience = Required("Identity:Audience");
string role = Required("Identity:RequiredRole");
if (!Guid.TryParse(tenant, out Guid tenantId) || tenantId == Guid.Empty)
{
    throw new InvalidOperationException("Identity:TenantId must identify one explicit tenant.");
}

var gateway = new GatewayOptions(new Uri(Required("Gateway:Endpoint")), Required("Gateway:Scope"),
    Required("Gateway:ManagedIdentityClientId"), Required("Gateway:Model"),
    builder.Configuration.GetValue("Gateway:MaxOutputTokens", 800));
gateway.Validate();
var ledger = SqlCloudForecastLedger.ForManagedIdentity(Required("Persistence:Server"),
    Required("Persistence:Database"), Required("Persistence:ManagedIdentityClientId"));

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 256 * 1024);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.Authority = "https://login.microsoftonline.com/" + tenant + "/v2.0";
    options.Audience = audience;
    options.MapInboundClaims = false;
    options.RequireHttpsMetadata = true;
    options.TokenValidationParameters.RoleClaimType = "roles";
});
builder.Services.AddAuthorizationBuilder().AddPolicy("AbiAccess", policy =>
    policy.RequireAuthenticatedUser().RequireRole(role).RequireClaim("tid", tenant).RequireClaim("oid")
        .RequireAssertion(context => Guid.TryParse(context.User.FindFirstValue("oid"), out Guid oid) && oid != Guid.Empty));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        context.Request.Path == "/health"
            ? RateLimitPartition.GetNoLimiter("health")
            : RateLimitPartition.GetFixedWindowLimiter("abi-instance", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
            }));
});
builder.Services.AddSingleton(gateway);
builder.Services.AddSingleton<ICloudForecastLedger>(ledger);
builder.Services.AddSingleton<TokenCredential>(_ => new ManagedIdentityCredential(
    ManagedIdentityId.FromUserAssignedClientId(gateway.ManagedIdentityClientId)));
builder.Services.AddHttpClient<IGatewayReviewer, ResponsesGatewayReviewer>(client => client.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton(AnalyzePlanService.CreateDefault());
builder.Services.AddScoped<CloudBudgetService>();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

WebApplication app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapPost("/v1/budget/preflight", async (CloudBudgetRequest request, ClaimsPrincipal user, CloudBudgetService service, CancellationToken token) =>
{
    try
    {
        var caller = new CloudCaller(tenantId, Guid.Parse(user.FindFirstValue("oid")!));
        return Results.Ok(await service.AnalyzeAsync(request, caller, token));
    }
    catch (ArgumentException)
    {
        return Results.BadRequest(new { error = "Invalid or incompatible budget scenario." });
    }
    catch (CloudLedgerException)
    {
        return Results.Problem(title: "Forecast ledger unavailable", statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch (OverflowException)
    {
        return Results.BadRequest(new { error = "Budget scenario exceeds numerical limits." });
    }
}).RequireAuthorization("AbiAccess");
app.MapGet("/v1/budget/forecasts/{estimateId:guid}", async (Guid estimateId, ClaimsPrincipal user, ICloudForecastLedger store,
    CancellationToken token) =>
{
    if (estimateId == Guid.Empty)
    {
        return Results.BadRequest();
    }

    try
    {
        var caller = new CloudCaller(tenantId, Guid.Parse(user.FindFirstValue("oid")!));
        CloudForecastEntry? entry = await store.ReadAsync(caller, estimateId, token);
        return entry is null ? Results.NotFound() : Results.Ok(entry);
    }
    catch (CloudLedgerException)
    {
        return Results.Problem(title: "Forecast ledger unavailable", statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization("AbiAccess");
app.Run();
