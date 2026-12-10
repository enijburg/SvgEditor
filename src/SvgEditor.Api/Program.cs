using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using SvgEditor.Api.Contracts;
using SvgEditor.Api.Security;
using SvgEditor.Api.Services;
using SvgEditor.Api.Telemetry;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.MaxDepth = 32);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = CopilotRequestPolicy.MaximumBodyBytes);
builder.Services.AddOptions<CopilotAccessOptions>().BindConfiguration("Copilot");
builder.Services.AddAuthentication(CopilotOperatorAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, CopilotOperatorAuthenticationHandler>(
        CopilotOperatorAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<PlanTicketStore>();
builder.Services.AddSingleton<CommandValidationService>();
builder.Services.AddSingleton<CopilotPlanningService>();

builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    var origins = builder.Configuration.GetSection("Copilot:AllowedOrigins").Get<string[]>() ?? [];
    var allowed = origins.Where(CopilotAccessOptions.IsHttpsOrigin).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    if (allowed.Length > 0)
        policy.WithOrigins(allowed).WithMethods("POST").WithHeaders("Authorization", "Content-Type");
}));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("copilot-plan", limiter =>
    {
        limiter.PermitLimit = 8;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
    });
    options.AddFixedWindowLimiter("copilot-apply", limiter =>
    {
        limiter.PermitLimit = 32;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
    });
});

var app = builder.Build();
app.UseExceptionHandler();
app.MapDefaultEndpoints();
app.UseCors();

// The runtime uses the host's Copilot identity. Do not expose it as a production
// multi-user service until identity delegation and OS-level isolation are designed.
app.UseWhen(context => context.Request.Path.StartsWithSegments("/api/copilot"), branch =>
{
    branch.Use(async (context, next) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        var access = context.RequestServices.GetRequiredService<IOptions<CopilotAccessOptions>>().Value;
        if (!app.Environment.IsDevelopment() || !access.IsConfigured)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        if (!context.Request.IsHttps)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (context.Request.ContentLength > CopilotRequestPolicy.MaximumBodyBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
            feature.MaxRequestBodySize = CopilotRequestPolicy.MaximumBodyBytes;

        await next(context);
    });
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

var copilot = app.MapGroup("/api/copilot").RequireAuthorization();

copilot.MapPost("/plan", async (PlanRequest request, CopilotPlanningService planner,
    PlanTicketStore tickets, CancellationToken cancellationToken) =>
{
    using var activity = TelemetryConstants.ActivitySource.StartActivity("CopilotPlan");
    if (!CopilotRequestPolicy.ValidatePlanRequest(request))
        return Results.BadRequest();

    activity?.SetTag("copilot.selection_count", request.Context.Selection.Count);
    var response = await planner.PlanAsync(request, cancellationToken);
    activity?.SetTag("copilot.command_count", response.Commands.Count);
    activity?.SetTag("copilot.validation_valid", response.Validation.IsValid);

    if (response.Validation.IsValid)
        response = response with { PlanId = tickets.Issue(request.Context, response.Commands) };

    return Results.Ok(response);
}).RequireRateLimiting("copilot-plan");

copilot.MapPost("/apply", (ApplyRequest request, CommandValidationService validator, PlanTicketStore tickets) =>
{
    using var activity = TelemetryConstants.ActivitySource.StartActivity("CopilotApply");

    if (!CopilotRequestPolicy.ValidateContext(request.Context))
        return Results.BadRequest(Rejected("Invalid document context."));

    if (request.DocumentVersion != request.Context.DocumentVersion)
        return Results.Conflict(Rejected("Document has changed since planning. Please re-plan."));

    var validation = validator.Validate(request.Commands, request.Context);
    if (!validation.IsValid)
        return Results.BadRequest(Rejected("Invalid commands."));

    if (!tickets.TryConsume(request.PlanId, request.Context, request.Commands))
        return Results.Conflict(Rejected("Plan is missing, expired, changed or already approved. Please re-plan."));

    activity?.SetTag("copilot.command_count", request.Commands.Count);
    activity?.SetTag("copilot.apply_result", "approved");
    // The browser is authoritative for its document. Approval does not apply edits.
    return Results.Ok(new ApplyResponse
    {
        Success = true,
        Message = "Plan approved for local application.",
        AppliedCommands = 0
    });
}).RequireRateLimiting("copilot-apply");

app.Run();

static ApplyResponse Rejected(string message) => new() { Success = false, Message = message, AppliedCommands = 0 };

public partial class Program;
