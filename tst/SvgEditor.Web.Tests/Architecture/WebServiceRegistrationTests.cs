using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using SvgEditor.Web;
using SvgEditor.Web.Features.Canvas.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Features.History.Models;
using SvgEditor.Web.Features.History.UndoRedo;
using SvgEditor.Web.Shared.Mediator;
using SvgEditor.Web.Shared.Storage;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Architecture;

[TestClass]
public sealed class WebServiceRegistrationTests
{
    private static ServiceCollection Services(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IJSRuntime>(new ScriptedJsRuntime());
        services.AddSvgEditorServices(configuration);
        return services;
    }

    [TestMethod]
    public async Task ProductionComposition_SharesSessionAndHistoryAcrossScopes()
    {
        var services = Services(new ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var state = first.ServiceProvider.GetRequiredService<EditorState>();
        var history = first.ServiceProvider.GetRequiredService<HistoryStack>();
        var context = first.ServiceProvider.GetRequiredService<EditorContextBuilder>();
        var mediator = first.ServiceProvider.GetRequiredService<IMediator>();
        Assert.AreSame(state, second.ServiceProvider.GetRequiredService<EditorState>());
        Assert.AreSame(state.History, history);
        Assert.AreSame(history, second.ServiceProvider.GetRequiredService<HistoryStack>());
        Assert.AreSame(context, second.ServiceProvider.GetRequiredService<EditorContextBuilder>());
        Assert.AreSame(mediator, first.ServiceProvider.GetRequiredService<IMediator>());
        Assert.AreNotSame(mediator, second.ServiceProvider.GetRequiredService<IMediator>());
        Assert.AreNotSame(first.ServiceProvider.GetRequiredService<CopilotCommandApplier>(),
            second.ServiceProvider.GetRequiredService<CopilotCommandApplier>());

        state.LoadDocument(new SvgDocument
        {
            Width = 400, Height = 300, ViewBox = "0 0 400 300",
            Elements = [new SvgRect { Id = "a", X = 10, Y = 20, Width = 40, Height = 30 }]
        });
        await mediator.Send(new UpdateElementCommand("a", 5, 6));
        Assert.AreEqual(15d, ((SvgRect)state.Document!.FindById("a")!).X);
        Assert.AreEqual(1, history.UndoCount);
        await second.ServiceProvider.GetRequiredService<IMediator>().Send(new UndoCommand());
        Assert.AreEqual(10d, ((SvgRect)state.Document!.FindById("a")!).X);
        Assert.IsFalse(history.CanUndo);
        Assert.IsTrue(history.CanRedo);
        Assert.IsInstanceOfType<BrowserStorageService>(first.ServiceProvider.GetRequiredService<IStorageService>());
        Assert.AreSame(first.ServiceProvider.GetRequiredService<IStorageService>(),
            second.ServiceProvider.GetRequiredService<IStorageService>());
        Assert.AreSame(first.ServiceProvider.GetRequiredService<AutoSaveService>(),
            second.ServiceProvider.GetRequiredService<AutoSaveService>());
        Assert.IsNotNull(first.ServiceProvider.GetRequiredService<CopilotApiClient>());
    }

    [TestMethod]
    [DataRow("https://localhost:8443", "http://localhost:8080", "https://localhost:8443/")]
    [DataRow("https://localhost:8443", null, "https://localhost:8443/")]
    [DataRow(null, "http://localhost:8080", "http://localhost:8080/")]
    [DataRow(null, null, "https://localhost:7079/")]
    public async Task ProductionComposition_PrefersAspireHttpsAndRedactsAllHeaders(
        string? https, string? http, string expected)
    {
        var settings = new Dictionary<string, string?>();
        if (https is not null)
            settings["services:svgeditor-api:https:0"] = https;
        if (http is not null)
            settings["services:svgeditor-api:http:0"] = http;

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        await using var provider = Services(configuration).BuildServiceProvider();
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(CopilotApiClient));
        Assert.AreEqual(new Uri(expected), client.BaseAddress);
        Assert.IsNull(client.DefaultRequestHeaders.Authorization);
        var options = provider.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>().Get(nameof(CopilotApiClient));
        Assert.IsTrue(options.ShouldRedactHeaderValue("Authorization"));
        Assert.IsTrue(options.ShouldRedactHeaderValue("Cookie"));
        Assert.IsTrue(options.ShouldRedactHeaderValue("X-Unknown-Header"));
    }
}
