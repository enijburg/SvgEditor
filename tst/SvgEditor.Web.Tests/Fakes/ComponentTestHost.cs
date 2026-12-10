using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SvgEditor.Web.Features.Canvas.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Shared.Mediator;
using SvgEditor.Web.Shared.Storage;
using SvgEditor.Web.Shared.Validation;

namespace SvgEditor.Web.Tests.Fakes;

// The native renderer's frame inspection API is version-sensitive (BL0006).
// Confine its use to this test infrastructure; production and every other
// analyzer remain unchanged. The mandatory published WASM suite is independent.
#pragma warning disable BL0006
internal sealed class ComponentTestHost : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly TestRenderer _renderer;
    private readonly HttpClient _http;

    public EditorState State { get; }
    public ScriptedJsRuntime Js { get; } = new();
    public ScriptedHttpHandler Http { get; } = new();

    public ComponentTestHost(EditorState? state = null, IStorageService? storage = null,
        string pageOrigin = "https://localhost:7140/", string apiOrigin = "https://localhost:7079/")
    {
        State = state ?? new EditorState();
        _http = new HttpClient(Http) { BaseAddress = new Uri(apiOrigin) };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(State);
        services.AddSingleton(State.History);
        services.AddSingleton<IJSRuntime>(Js);
        services.AddSingleton<IStorageService>(storage ?? new InMemoryStorageService());
        services.AddSingleton(provider => new AutoSaveService(State,
            provider.GetRequiredService<IStorageService>(), provider.GetRequiredService<ILogger<AutoSaveService>>(),
            TimeSpan.FromHours(1)));
        services.AddSingleton<NavigationManager>(new TestNavigation(pageOrigin));
        services.AddMediator(typeof(EditorState).Assembly);
        services.AddValidators(typeof(EditorState).Assembly);
        services.AddSingleton<EditorContextBuilder>();
        services.AddScoped<CopilotCommandApplier>();
        services.AddSingleton(new CopilotApiClient(_http));
        _services = services.BuildServiceProvider();
        _renderer = new TestRenderer(_services);
    }

    public Task<MountedComponent<T>> MountAsync<T>(Dictionary<string, object?>? parameters = null) where T : IComponent =>
        _renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = (T)_renderer.Create(typeof(T));
            var id = _renderer.Attach(component);
            await _renderer.RenderAsync(id, ParameterView.FromDictionary(parameters ?? []));
            return new MountedComponent<T>(this, component, id);
        });

    public Task InvokeAsync(Action action) => _renderer.Dispatcher.InvokeAsync(action);
    public Task InvokeAsync(Func<Task> action) => _renderer.Dispatcher.InvokeAsync(action);

    public async ValueTask DisposeAsync()
    {
        try { await _renderer.DisposeAsync(); }
        finally
        {
            await _services.DisposeAsync();
            _http.Dispose();
        }
    }

    internal sealed class MountedComponent<T>(ComponentTestHost host, T component, int id) where T : IComponent
    {
        public T Instance { get; } = component;

        public Task<ComponentSnapshot> SnapshotAsync() =>
            host._renderer.Dispatcher.InvokeAsync(() => host._renderer.Snapshot(id));

        public Task DispatchAsync(Func<ComponentNode, bool> predicate, string eventName, EventArgs args) =>
            host._renderer.Dispatcher.InvokeAsync(async () =>
            {
                var node = host._renderer.Snapshot(id).AllNodes.Single(predicate);
                if (node.Has("disabled"))
                    throw new InvalidOperationException("Cannot dispatch a disabled control.");
                if (!node.Events.TryGetValue(eventName, out var handler))
                    throw new InvalidOperationException("The selected control does not expose " + eventName);
                await host._renderer.DispatchEventAsync(handler, null, args);
            });

        public Task ClickAsync(string text) => DispatchAsync(
            node => node.Tag == "button" && node.Text.Trim() == text, "onclick", new MouseEventArgs());

        public Task ClickWhereAsync(Func<ComponentNode, bool> predicate) =>
            DispatchAsync(predicate, "onclick", new MouseEventArgs());

        public Task ChangeAsync(string idOrLabel, object? value, string eventName = "onchange") => DispatchAsync(
            node => node.Attr("id") == idOrLabel || node.Attr("aria-label") == idOrLabel,
            eventName, new ChangeEventArgs { Value = value });

        public Task RemoveAsync() => host._renderer.Dispatcher.InvokeAsync(() => host._renderer.Remove(id));
    }

    private sealed class TestRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public IComponent Create(Type type) => InstantiateComponent(type);
        public int Attach(IComponent component) => AssignRootComponentId(component);
        public Task RenderAsync(int id, ParameterView parameters) => RenderRootComponentAsync(id, parameters);
        public void Remove(int id) => RemoveRootComponent(id);

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        public ComponentSnapshot Snapshot(int componentId)
        {
            var nodes = new List<ComponentNode>();
            var text = ReadComponent(componentId, nodes);
            return new ComponentSnapshot(nodes, text);
        }

        private string ReadComponent(int id, List<ComponentNode> nodes)
        {
            var frames = GetCurrentRenderTreeFrames(id);
            return ReadRange(frames.Array, 0, frames.Count, nodes);
        }

        private string ReadRange(RenderTreeFrame[] frames, int start, int end, List<ComponentNode> nodes)
        {
            var text = new StringBuilder();
            for (var index = start; index < end;)
            {
                var frame = frames[index];
                switch (frame.FrameType)
                {
                    case RenderTreeFrameType.Element:
                    {
                        var next = index + frame.ElementSubtreeLength;
                        var attributes = new Dictionary<string, object?>(StringComparer.Ordinal);
                        var events = new Dictionary<string, ulong>(StringComparer.Ordinal);
                        var child = index + 1;
                        while (child < next && frames[child].FrameType == RenderTreeFrameType.Attribute)
                        {
                            var attribute = frames[child++];
                            if (attribute.AttributeEventHandlerId != 0)
                                events[attribute.AttributeName] = attribute.AttributeEventHandlerId;
                            else
                                attributes[attribute.AttributeName] = attribute.AttributeValue;
                        }
                        var children = new List<ComponentNode>();
                        var content = ReadRange(frames, child, next, children);
                        nodes.Add(new ComponentNode(frame.ElementName, attributes, events, children, content));
                        text.Append(content);
                        index = next;
                        break;
                    }
                    case RenderTreeFrameType.Component:
                        text.Append(ReadComponent(frame.ComponentId, nodes));
                        index += frame.ComponentSubtreeLength;
                        break;
                    case RenderTreeFrameType.Region:
                    {
                        var next = index + frame.RegionSubtreeLength;
                        text.Append(ReadRange(frames, index + 1, next, nodes));
                        index = next;
                        break;
                    }
                    case RenderTreeFrameType.Text:
                        text.Append(frame.TextContent);
                        index++;
                        break;
                    case RenderTreeFrameType.Markup:
                        // Static markup frames may combine multiple literal HTML tags.
                        // Only their text is used; interactive controls are element frames.
                        text.Append(WebUtility.HtmlDecode(Regex.Replace(frame.MarkupContent, "<[^>]*>", "")));
                        index++;
                        break;
                    default:
                        index++;
                        break;
                }
            }
            return text.ToString();
        }
    }

    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation(string origin) => Initialize(origin, origin);
        protected override void NavigateToCore(string uri, bool forceLoad) =>
            throw new InvalidOperationException("Unexpected navigation.");
    }
}
#pragma warning restore BL0006

internal sealed record ComponentSnapshot(IReadOnlyList<ComponentNode> Nodes, string Text)
{
    public IEnumerable<ComponentNode> AllNodes => Nodes.SelectMany(node => node.SelfAndDescendants());
}

internal sealed record ComponentNode(string Tag, IReadOnlyDictionary<string, object?> Attributes,
    IReadOnlyDictionary<string, ulong> Events, IReadOnlyList<ComponentNode> Children, string Text)
{
    public string? Attr(string name) => Attributes.TryGetValue(name, out var value)
        ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;

    public bool Has(string name) => Attributes.TryGetValue(name, out var value) && value is not false and not null;

    public IEnumerable<ComponentNode> SelfAndDescendants()
    {
        yield return this;
        foreach (var child in Children.SelectMany(node => node.SelfAndDescendants()))
            yield return child;
    }
}

internal sealed record JsInvocation(string Identifier, object?[] Arguments);

internal sealed class ScriptedJsRuntime : IJSRuntime
{
    public List<JsInvocation> Calls { get; } = [];
    public Func<JsInvocation, Task<object?>> Handler { get; set; } = _ => Task.FromResult<object?>(null);

    public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        var call = new JsInvocation(identifier, args ?? []);
        Calls.Add(call);
        var result = await Handler(call);
        return result is null ? default! : (TValue)result;
    }

    public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var call = new JsInvocation(identifier, args ?? []);
        Calls.Add(call);
        var result = await Handler(call);
        return result is null ? default! : (TValue)result;
    }
}

internal sealed record HttpInvocation(string Path, string? Credential, string Body);

internal sealed class ScriptedHttpHandler : HttpMessageHandler
{
    public List<HttpInvocation> Calls { get; } = [];
    public Func<HttpInvocation, CancellationToken, Task<HttpResponseMessage>> Handler { get; set; } =
        (_, _) => throw new InvalidOperationException("Unexpected HTTP request.");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var call = new HttpInvocation(request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Parameter, body);
        Calls.Add(call);
        return await Handler(call, cancellationToken);
    }
}
