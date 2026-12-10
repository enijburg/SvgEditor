using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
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
    private static WebApplicationFactory<Program>? _factory;
    private static HttpClient? _client;

    [ClassInitialize]
    public static void ClassInit(TestContext _)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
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
                            return "Set rectangle fill to blue.";
                        }
                    }));
            }));
        _client = _factory.CreateClient();
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        _client?.Dispose();
        _factory?.Dispose();
    }

    private static EditorContext CreateContext(params string[] elementIds) => new()
    {
        DocumentId = "test-doc",
        DocumentVersion = "1",
        Canvas = new CanvasSize { Width = 1024, Height = 768 },
        Selection = elementIds,
        Elements = elementIds.Select(id => new ElementSummary
        {
            Id = id,
            Type = "rect",
            X = 100,
            Y = 80,
            Width = 200,
            Height = 60,
            Fill = "#cccccc",
            Stroke = "#222222"
        }).ToList()
    };

    [TestMethod]
    public async Task Plan_ReturnsOkWithPlanResponse()
    {
        var request = new PlanRequest
        {
            Prompt = "Make the selected rectangle blue",
            Context = CreateContext("rect-12")
        };

        var response = await _client!.PostAsJsonAsync("/api/copilot/plan", request);

        // Exercise the real planner and HTTP serialization without launching the external CLI.
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<PlanResponse>();
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Validation.IsValid);
        Assert.HasCount(1, result.Commands);
        var command = result.Commands[0] as SetFillCommand;
        Assert.IsNotNull(command);
        Assert.AreEqual("rect-12", command.ElementId);
        Assert.AreEqual("#0000FF", command.Fill);
        Assert.AreEqual("Set rectangle fill to blue.", result.Summary);
    }

    [TestMethod]
    public async Task Apply_ValidRequest_ReturnsOkWithSuccess()
    {
        var context = CreateContext("rect-1");
        var request = new ApplyRequest
        {
            Commands = [new SetFillCommand { ElementId = "rect-1", Fill = "#0000FF" }],
            DocumentVersion = "1",
            Context = context
        };

        var response = await _client!.PostAsJsonAsync("/api/copilot/apply", request);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<ApplyResponse>();
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Success);
        Assert.AreEqual(1, result.AppliedCommands);
    }

    [TestMethod]
    public async Task Apply_StaleVersion_ReturnsConflict()
    {
        var context = new EditorContext
        {
            DocumentId = "test-doc",
            DocumentVersion = "2",
            Canvas = new CanvasSize { Width = 1024, Height = 768 },
            Selection = ["rect-1"],
            Elements = [new ElementSummary { Id = "rect-1", Type = "rect" }]
        };

        var request = new ApplyRequest
        {
            Commands = [new SetFillCommand { ElementId = "rect-1", Fill = "#0000FF" }],
            DocumentVersion = "1",
            Context = context
        };

        var response = await _client!.PostAsJsonAsync("/api/copilot/apply", request);

        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<ApplyResponse>();
        Assert.IsNotNull(result);
        Assert.IsFalse(result.Success);
        Assert.Contains("changed", result.Message);
    }

    [TestMethod]
    public async Task Apply_InvalidCommand_ReturnsBadRequest()
    {
        var context = CreateContext("rect-1");
        var request = new ApplyRequest
        {
            Commands = [new SetFillCommand { ElementId = "nonexistent", Fill = "#0000FF" }],
            DocumentVersion = "1",
            Context = context
        };

        var response = await _client!.PostAsJsonAsync("/api/copilot/apply", request);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<ApplyResponse>();
        Assert.IsNotNull(result);
        Assert.IsFalse(result.Success);
    }

    [TestMethod]
    public async Task Apply_InvalidColorValue_ReturnsBadRequest()
    {
        var context = CreateContext("rect-1");
        var request = new ApplyRequest
        {
            Commands = [new SetFillCommand { ElementId = "rect-1", Fill = "<script>alert(1)</script>" }],
            DocumentVersion = "1",
            Context = context
        };

        var response = await _client!.PostAsJsonAsync("/api/copilot/apply", request);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
