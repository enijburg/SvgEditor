using System.Net;
using System.Net.Http.Json;
using SvgEditor.Api.Contracts;
using SvgEditor.Web.Features.Copilot.Services;

namespace SvgEditor.Web.Tests.Features.Copilot.Services;

[TestClass]
public sealed class CopilotApiClientTests
{
    private static string Credential => new('A', 64);

    private static PlanRequest Request() => new()
    {
        Prompt = "Move selection",
        Context = new EditorContext
        {
            DocumentId = "doc", DocumentVersion = "1",
            Canvas = new CanvasSize { Width = 100, Height = 100 }, Selection = [], Elements = []
        }
    };

    private sealed class RecordingHandler(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? Scheme { get; private set; }
        public string? Parameter { get; private set; }
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Scheme = request.Headers.Authorization?.Scheme;
            Parameter = request.Headers.Authorization?.Parameter;
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = JsonContent.Create(new PlanResponse
                {
                    Summary = "test", Commands = [], Validation = new ValidationInfo { IsValid = false, Issues = [] }
                })
            });
        }
    }

    [TestMethod]
    public async Task Plan_AttachesCredentialOnlyToHttpsRequest()
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7079") };
        var client = new CopilotApiClient(http);
        var plan = await client.PlanAsync(Request(), Credential);
        Assert.IsNotNull(plan);
        Assert.AreEqual("Bearer", handler.Scheme);
        Assert.AreEqual(Credential, handler.Parameter);
        Assert.AreEqual(new Uri("https://localhost:7079/api/copilot/plan"), handler.RequestUri);
        Assert.IsNull(http.DefaultRequestHeaders.Authorization);
    }

    [TestMethod]
    public async Task Plan_RefusesInsecureEndpointBeforeSendingCredential()
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5205") };
        var client = new CopilotApiClient(http);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => client.PlanAsync(Request(), Credential));
        Assert.AreEqual(0, handler.Calls);
    }

    [TestMethod]
    public async Task Plan_InvalidCredentialDoesNotSendRequest()
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7079") };
        var client = new CopilotApiClient(http);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => client.PlanAsync(Request(), "invalid"));
        Assert.AreEqual(0, handler.Calls);
    }

    [TestMethod]
    public async Task Plan_UnauthorizedResponseReportsControlledError()
    {
        using var handler = new RecordingHandler(HttpStatusCode.Unauthorized);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7079") };
        var exception = await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            new CopilotApiClient(http).PlanAsync(Request(), Credential));
        Assert.AreEqual("The operator credential was rejected.", exception.Message);
    }

    [TestMethod]
    [DataRow((string?)null)]
    [DataRow("https://operator@localhost:7079")]
    public async Task Plan_RejectsMissingEndpointOrUserInfoBeforeSendingCredential(string? endpoint)
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = endpoint is null ? null : new Uri(endpoint) };
        var client = new CopilotApiClient(http);
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            client.PlanAsync(Request(), Credential));
        Assert.AreEqual("Copilot requires a configured HTTPS API endpoint.", exception.Message);
        Assert.AreEqual(0, handler.Calls);
    }

    [TestMethod]
    public async Task Plan_RejectsNonHexCredentialOfCorrectLength()
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7079") };
        var client = new CopilotApiClient(http);
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            client.PlanAsync(Request(), new string('Z', 64)));
        Assert.AreEqual("Enter a valid local operator credential.", exception.Message);
        Assert.AreEqual(0, handler.Calls);
    }
}
