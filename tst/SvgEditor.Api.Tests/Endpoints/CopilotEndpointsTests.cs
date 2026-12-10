using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using SvgEditor.Api.Contracts;
using SvgEditor.Api.Services;
using SvgEditor.Api.Tests.Fakes;

namespace SvgEditor.Api.Tests.Endpoints;

[TestClass]
public sealed class CopilotEndpointsTests
{
    private static readonly string TestCredential = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private const string AllowedOrigin = "https://localhost:7140";
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    private static WebApplicationFactory<Program> CreateFactory(bool enabled = true, string environment = "Development") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Copilot:Enabled"] = enabled.ToString(),
                    ["Copilot:AccessToken"] = TestCredential,
                    ["Copilot:AllowedOrigins:0"] = AllowedOrigin
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<CopilotPlanningService>();
                services.AddSingleton(_ => new CopilotPlanningService(
                    NullLogger<CopilotPlanningService>.Instance,
                    new FakeCopilotSessionRunner
                    {
                        Execute = async tools =>
                        {
                            await tools.Single(t => t.Name == "set_fill").InvokeAsync(
                                new AIFunctionArguments(new Dictionary<string, object?>
                                {
                                    ["elementId"] = "rect-12",
                                    ["fill"] = "#0000FF"
                                }));
                            return "Untrusted model summary, never authoritative.";
                        }
                    }));
            });
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, bool authenticated = true, bool https = true)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(https ? "https://localhost" : "http://localhost"),
            AllowAutoRedirect = false
        });
        if (authenticated)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestCredential);
        return client;
    }

    [TestInitialize]
    public void Initialize()
    {
        _factory = CreateFactory();
        _client = CreateClient(_factory);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private static EditorContext CreateContext(params string[] elementIds) => new()
    {
        DocumentId = "test-doc",
        DocumentVersion = "1",
        Canvas = new CanvasSize { Width = 1024, Height = 768 },
        Selection = elementIds,
        Elements = elementIds.Select(id => new ElementSummary
        {
            Id = id, Type = "rect", X = 100, Y = 80, Width = 200, Height = 60,
            Fill = "#cccccc", Stroke = "#222222"
        }).ToList()
    };

    private static PlanRequest Request() => new()
    {
        Prompt = "Make the selected rectangle blue",
        Context = CreateContext("rect-12")
    };

    private async Task<ApplyRequest> PlanForApply()
    {
        var request = Request();
        using var response = await _client.PostAsJsonAsync("/api/copilot/plan", request);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var plan = await response.Content.ReadFromJsonAsync<PlanResponse>();
        Assert.IsNotNull(plan);
        Assert.IsTrue(plan.Validation.IsValid);
        Assert.IsNotNull(plan.PlanId);
        return new ApplyRequest
        {
            PlanId = plan.PlanId, Commands = plan.Commands,
            DocumentVersion = request.Context.DocumentVersion, Context = request.Context
        };
    }

    private static ApplyRequest Unapproved() => new()
    {
        Commands = [new SetFillCommand { ElementId = "rect-12", Fill = "#0000FF" }],
        Context = CreateContext("rect-12"),
        DocumentVersion = "1"
    };

    [TestMethod]
    public async Task Plan_ReturnsBoundPlanAndDeterministicSummary()
    {
        using var response = await _client.PostAsJsonAsync("/api/copilot/plan", Request());
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var cacheControl = response.Headers.CacheControl;
        Assert.IsNotNull(cacheControl);
        Assert.IsTrue(cacheControl.NoStore);
        var result = await response.Content.ReadFromJsonAsync<PlanResponse>();
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Validation.IsValid);
        Assert.HasCount(1, result.Commands);
        Assert.IsTrue(result.PlanId is { Length: 64 });
        var command = result.Commands[0] as SetFillCommand;
        Assert.IsNotNull(command);
        Assert.AreEqual("rect-12", command.ElementId);
        Assert.AreEqual("#0000FF", command.Fill);
        Assert.AreEqual("Set fill of rect-12 to #0000FF.", result.Summary);
    }

    [TestMethod]
    public async Task Apply_ValidRequest_ApprovesButDoesNotClaimDocumentMutation()
    {
        var request = await PlanForApply();
        using var response = await _client.PostAsJsonAsync("/api/copilot/apply", request);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApplyResponse>();
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Success);
        Assert.AreEqual(0, result.AppliedCommands);
    }

    [TestMethod]
    public async Task Apply_StaleVersion_ReturnsConflict()
    {
        var request = await PlanForApply();
        using var response = await _client.PostAsJsonAsync("/api/copilot/apply", request with { DocumentVersion = "2" });
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApplyResponse>();
        Assert.IsNotNull(result);
        Assert.IsFalse(result.Success);
        Assert.Contains("changed", result.Message);
    }

    [TestMethod]
    public async Task Apply_InvalidCommand_ReturnsBadRequest()
    {
        using var response = await _client.PostAsJsonAsync("/api/copilot/apply", Unapproved() with
        {
            Commands = [new SetFillCommand { ElementId = "nonexistent", Fill = "#0000FF" }]
        });
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApplyResponse>();
        Assert.IsNotNull(result);
        Assert.IsFalse(result.Success);
    }

    [TestMethod]
    public async Task Apply_InvalidColorValue_ReturnsBadRequest()
    {
        using var response = await _client.PostAsJsonAsync("/api/copilot/apply", Unapproved() with
        {
            Commands = [new SetFillCommand { ElementId = "rect-12", Fill = "<script>alert(1)</script>" }]
        });
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    [DataRow("plan", false)]
    [DataRow("apply", false)]
    [DataRow("plan", true)]
    [DataRow("apply", true)]
    public async Task Copilot_MissingOrIncorrectCredential_IsUnauthorized(string endpoint, bool incorrect)
    {
        using var client = CreateClient(_factory, authenticated: false);
        if (incorrect)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

        using var response = await client.PostAsJsonAsync("/api/copilot/" + endpoint, Request());
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.IsTrue(response.Headers.WwwAuthenticate.Any(header => header.Scheme == "Bearer"));
    }

    [TestMethod]
    [DataRow(false, "Development")]
    [DataRow(true, "Production")]
    public async Task Copilot_DisabledOrProduction_IsUnavailableEvenWithCredential(bool enabled, string environment)
    {
        await using var factory = CreateFactory(enabled, environment);
        using var client = CreateClient(factory);
        using var response = await client.PostAsJsonAsync("/api/copilot/plan", Request());
        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [TestMethod]
    public async Task Copilot_PlainHttp_IsForbidden()
    {
        using var client = CreateClient(_factory, https: false);
        using var response = await client.PostAsJsonAsync("/api/copilot/plan", Request());
        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    public async Task Apply_ValidButUnplannedCommands_AreRejected()
    {
        using var response = await _client.PostAsJsonAsync("/api/copilot/apply", Unapproved());
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
    }

    [TestMethod]
    public async Task Apply_ChangedCommands_AreRejectedWithoutConsumingOriginalTicket()
    {
        var approved = await PlanForApply();
        using var changed = await _client.PostAsJsonAsync("/api/copilot/apply", approved with
        {
            Commands = [new SetFillCommand { ElementId = "rect-12", Fill = "red" }]
        });
        Assert.AreEqual(HttpStatusCode.Conflict, changed.StatusCode);
        using var original = await _client.PostAsJsonAsync("/api/copilot/apply", approved);
        Assert.AreEqual(HttpStatusCode.OK, original.StatusCode);
    }

    [TestMethod]
    public async Task Apply_ChangedDocumentContext_IsRejectedEvenWithMatchingVersions()
    {
        var approved = await PlanForApply();
        using var response = await _client.PostAsJsonAsync("/api/copilot/apply", approved with
        {
            DocumentVersion = "2",
            Context = approved.Context with { DocumentVersion = "2" }
        });
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
    }

    [TestMethod]
    public async Task Apply_ReplayedTicket_IsRejected()
    {
        var approved = await PlanForApply();
        using var first = await _client.PostAsJsonAsync("/api/copilot/apply", approved);
        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        using var second = await _client.PostAsJsonAsync("/api/copilot/apply", approved);
        Assert.AreEqual(HttpStatusCode.Conflict, second.StatusCode);
    }

    [TestMethod]
    public async Task Plan_OversizedPrompt_IsRejected()
    {
        using var response = await _client.PostAsJsonAsync("/api/copilot/plan", Request() with
        {
            Prompt = new string('x', CopilotRequestPolicy.MaximumPromptLength + 1)
        });
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task Plan_NullContext_IsRejected()
    {
        using var response = await _client.PostAsJsonAsync("/api/copilot/plan", Request() with { Context = null! });
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task Plan_OversizedBody_IsRejectedBeforeParsing()
    {
        using var body = new StringContent(new string('x', CopilotRequestPolicy.MaximumBodyBytes + 1),
            Encoding.UTF8, "application/json");
        body.Headers.ContentLength = CopilotRequestPolicy.MaximumBodyBytes + 1;
        using var response = await _client.PostAsync("/api/copilot/plan", body);
        Assert.AreEqual(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [TestMethod]
    [DataRow(AllowedOrigin, true)]
    [DataRow("https://untrusted.example", false)]
    [DataRow("http://localhost:7140", false)]
    public async Task Cors_AllowsOnlyConfiguredHttpsOrigins(string origin, bool allowed)
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/copilot/plan");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        using var response = await _client.SendAsync(request);
        var hasOrigin = response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values);
        Assert.AreEqual(allowed, hasOrigin);
        if (allowed)
            Assert.AreEqual(origin, values!.Single());
    }

    [TestMethod]
    public async Task Plan_AuthenticatedRequestsAreRateLimited()
    {
        for (var index = 0; index < 8; index++)
        {
            using var invalid = await _client.PostAsJsonAsync("/api/copilot/plan", Request() with { Prompt = "" });
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using var response = await _client.PostAsJsonAsync("/api/copilot/plan", Request());
        Assert.AreEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
    }
}
