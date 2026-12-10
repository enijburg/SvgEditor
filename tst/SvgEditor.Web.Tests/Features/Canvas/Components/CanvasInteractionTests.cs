using Microsoft.JSInterop;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Core.Layers;
using CanvasComponent = global::SvgEditor.Web.Features.Canvas.CanvasPage.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Storage;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Features.Canvas.Components;

[TestClass]
public sealed class CanvasInteractionTests
{
    private static SvgRect Rect(string id, double x = 30) =>
        new() { Id = id, X = x, Y = 40, Width = 60, Height = 40 };

    private static SvgDocument Document(params SvgElement[] elements) => new()
    {
        Width = 400, Height = 300, ViewBox = "0 0 400 300", Elements = [.. elements]
    };

    private static EditorState State(params SvgElement[] elements) => new() { Document = Document(elements) };
    private static BoundingBox Bounds(EditorState state, string id = "a") => SvgGeometry.Bounds(state.Document!, id)!;

    private static int Initializations(ComponentTestHost host) =>
        host.Js.Calls.Count(call => call.Identifier == "svgEditorCanvas.initCanvas");

    private static DotNetObjectReference<CanvasComponent> LastReference(ComponentTestHost host) =>
        (DotNetObjectReference<CanvasComponent>)host.Js.Calls.Last(call => call.Identifier == "svgEditorCanvas.initCanvas").Arguments[0]!;

    [TestMethod]
    public async Task EmptyCanvas_InitializesOnlyWhenDocumentArrives()
    {
        await using var host = new ComponentTestHost();
        var canvas = await host.MountAsync<CanvasComponent>();
        Assert.Contains("No SVG document loaded.", (await canvas.SnapshotAsync()).Text);
        Assert.AreEqual(0, Initializations(host));

        await host.InvokeAsync(() => host.State.LoadDocument(Document(Rect("a"))));
        var snapshot = await canvas.SnapshotAsync();
        var svg = snapshot.AllNodes.Single(node => node.Attr("id") == "canvas-svg");
        Assert.AreEqual("0 0 400 300", svg.Attr("viewBox"));
        Assert.AreEqual("400", svg.Attr("width"));
        Assert.AreEqual("300", svg.Attr("height"));
        Assert.AreEqual(1, Initializations(host));
        Assert.AreSame(canvas.Instance, LastReference(host).Value);
        await host.InvokeAsync(host.State.NotifyStateChanged);
        Assert.AreEqual(1, Initializations(host));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Restore_DoesNotReplaceDocumentAlreadyLoaded(bool alreadyLoaded)
    {
        var storage = new InMemoryStorageService();
        await storage.SetAsync(StorageKeys.ActiveDocument, Document(Rect("saved")));
        var state = alreadyLoaded ? State(Rect("current")) : new EditorState();

        await using var host = new ComponentTestHost(state, storage);
        var canvas = await host.MountAsync<CanvasComponent>();
        Assert.IsNotNull(state.Document);
        Assert.IsNotNull(state.Document!.FindById(alreadyLoaded ? "current" : "saved"));
        Assert.IsNull(state.Document!.FindById(alreadyLoaded ? "saved" : "current"));
        Assert.AreEqual(1, Initializations(host));
        Assert.IsFalse(state.History.CanUndo);
        Assert.DoesNotContain("Unable to restore", (await canvas.SnapshotAsync()).Text);
    }

    private sealed class FailedStorage(Exception failure) : IStorageService
    {
        public int Writes { get; private set; }
        public Task<T?> GetAsync<T>(string key) => Task.FromException<T?>(failure);
        public Task SetAsync<T>(string key, T value) { Writes++; return Task.CompletedTask; }
        public Task RemoveAsync(string key) => throw new InvalidOperationException("The saved data must be retained.");
    }

    [TestMethod]
    [DataRow("json")]
    [DataRow("js")]
    [DataRow("storage")]
    public async Task Restore_FailureReportsRecoveryWithoutOverwritingSavedValue(string failure)
    {
        var storage = new FailedStorage(failure switch
        {
            "json" => new System.Text.Json.JsonException("invalid JSON"),
            "js" => new JSException("unavailable"),
            _ => new InvalidOperationException("unavailable")
        });
        await using var host = new ComponentTestHost(storage: storage);
        var canvas = await host.MountAsync<CanvasComponent>();

        Assert.Contains("Unable to restore the saved SVG document", (await canvas.SnapshotAsync()).Text);
        Assert.IsNull(host.State.Document);
        Assert.AreEqual(0, storage.Writes);
        Assert.AreEqual(0, Initializations(host));
        await host.InvokeAsync(() => host.State.LoadDocument(Document(Rect("a"))));
        Assert.DoesNotContain("Unable to restore the saved SVG document", (await canvas.SnapshotAsync()).Text);
        Assert.AreEqual(1, Initializations(host));
    }

    [TestMethod]
    [DataRow("js")]
    [DataRow("canceled")]
    [DataRow("invalid")]
    public async Task Initialization_FailureReleasesReferenceAndRequiresExplicitRetry(string failure)
    {
        var state = State(Rect("a"));
        var revision = state.Revision;
        await using var host = new ComponentTestHost(state);
        host.Js.Handler = call => call.Identifier == "svgEditorCanvas.initCanvas" && Initializations(host) == 1
            ? Task.FromException<object?>(failure switch
            {
                "js" => new JSException("synthetic failure"),
                "canceled" => new OperationCanceledException(),
                _ => new InvalidOperationException("synthetic failure")
            })
            : Task.FromResult<object?>(null);

        var canvas = await host.MountAsync<CanvasComponent>();
        var failed = LastReference(host);
        Assert.Contains("Unable to initialize canvas interaction.", (await canvas.SnapshotAsync()).Text);
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = failed.Value);
        await host.InvokeAsync(state.NotifyStateChanged);
        Assert.AreEqual(1, Initializations(host));

        await canvas.ClickAsync("Retry canvas interaction");
        Assert.AreEqual(2, Initializations(host));
        var successful = LastReference(host);
        Assert.AreSame(canvas.Instance, successful.Value);
        Assert.DoesNotContain("Unable to initialize canvas interaction.", (await canvas.SnapshotAsync()).Text);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Disposal_EndsGestureAndReleasesCallbackEvenWhenJsIsUnavailable(bool fail)
    {
        var state = State(Rect("a"));
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        var reference = LastReference(host);
        await host.InvokeAsync(() => canvas.Instance.OnElementMouseDown("a", 30, 40, false));
        await host.InvokeAsync(() => canvas.Instance.OnMouseMove(5, 0, 35, 40));
        var before = state.Revision;
        if (fail)
            host.Js.Handler = _ => Task.FromException<object?>(new JSException("disconnected"));

        await canvas.RemoveAsync();
        await host.InvokeAsync(state.NotifyStateChanged);
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = reference.Value);
        Assert.AreEqual(1, host.Js.Calls.Count(call => call.Identifier == "svgEditorCanvas.dispose"));
        Assert.AreEqual(before, state.Revision);
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Drag_AccumulatesOneHistoryEntryForSingleAndMultipleSelection(bool multiple)
    {
        var state = State(Rect("a"), Rect("b", 150));
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        var component = canvas.Instance;
        await host.InvokeAsync(() => component.OnElementMouseDown("a", 30, 40, false));
        await host.InvokeAsync(() => component.OnMouseUp(30, 40));
        if (multiple)
        {
            await host.InvokeAsync(() => component.OnElementMouseDown("b", 150, 40, true));
            await host.InvokeAsync(() => component.OnMouseUp(150, 40));
        }
        await host.InvokeAsync(() => component.OnElementMouseDown("a", 30, 40, false));
        await host.InvokeAsync(() => component.OnMouseMove(0, 0, 30, 40));
        Assert.IsFalse(state.History.CanUndo);
        await host.InvokeAsync(() => component.OnMouseMove(5, -2, 35, 38));
        await host.InvokeAsync(() => component.OnMouseMove(10, 4, 45, 42));
        await host.InvokeAsync(() => component.OnMouseUp(45, 42));

        Assert.AreEqual(new BoundingBox(45, 42, 60, 40), Bounds(state));
        Assert.AreEqual(new BoundingBox(multiple ? 165 : 150, multiple ? 42 : 40, 60, 40), Bounds(state, "b"));
        Assert.AreEqual(1, state.History.UndoCount);
        var revision = state.Revision;
        await host.InvokeAsync(() => component.OnMouseMove(10, 10, 55, 52));
        Assert.AreEqual(revision, state.Revision);
        await host.InvokeAsync(() => component.OnKeyDown("undo"));
        Assert.AreEqual(new BoundingBox(30, 40, 60, 40), Bounds(state));
        await host.InvokeAsync(() => component.OnKeyDown("redo"));
        Assert.AreEqual(new BoundingBox(45, 42, 60, 40), Bounds(state));
    }

    [TestMethod]
    public async Task ProtectedOrMissingElementCannotStartDrag()
    {
        var layer = new SvgGroup
        {
            Id = "layer", Children = [Rect("a")],
            Attributes = new()
            {
                [LayerPolicy.LayerAttribute] = "1",
                [LayerPolicy.LockedAttribute] = "true"
            }
        };
        var state = State(layer, Rect("b"));
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnElementMouseDown("a", 30, 40, false));
        await host.InvokeAsync(() => canvas.Instance.OnMouseMove(10, 10, 40, 50));
        await host.InvokeAsync(() => canvas.Instance.OnElementMouseDown("missing", 30, 40, false));
        await host.InvokeAsync(() => canvas.Instance.OnMouseMove(10, 10, 40, 50));
        Assert.IsEmpty(state.SelectedElementIds);
        Assert.AreEqual(new BoundingBox(30, 40, 60, 40), Bounds(state));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Fence_HandlesReverseDirectionAndClearsDecorationOnRelease(bool ctrl)
    {
        var state = State(Rect("a"), Rect("b", 150));
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnCanvasMouseDown(220, 100, ctrl));
        await host.InvokeAsync(() => canvas.Instance.OnMouseMove(-210, -90, 10, 10));
        var fence = (await canvas.SnapshotAsync()).AllNodes.Single(node => node.Attr("stroke-dasharray") == "4,2");
        Assert.AreEqual("10", fence.Attr("x"));
        Assert.AreEqual("10", fence.Attr("y"));
        Assert.AreEqual("210", fence.Attr("width"));
        Assert.AreEqual("90", fence.Attr("height"));
        await host.InvokeAsync(() => canvas.Instance.OnMouseUp(10, 10));
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, state.SelectedElementIds.ToArray());
        Assert.IsFalse((await canvas.SnapshotAsync()).AllNodes.Any(node => node.Attr("stroke-dasharray") == "4,2"));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task TinyFenceDoesNotReplaceControlClickSelection()
    {
        var state = State(Rect("a"), Rect("b", 150));
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnElementMouseDown("a", 30, 40, true));
        await host.InvokeAsync(() => canvas.Instance.OnMouseMove(1, 1, 31, 41));
        await host.InvokeAsync(() => canvas.Instance.OnMouseUp(31, 41));
        CollectionAssert.AreEqual(new[] { "a" }, state.SelectedElementIds.ToArray());
        Assert.IsFalse(state.History.CanUndo);
        await host.InvokeAsync(() => canvas.Instance.OnCanvasMouseDown(5, 5, false));
        await host.InvokeAsync(() => canvas.Instance.OnMouseUp(5, 5));
        Assert.IsEmpty(state.SelectedElementIds);
    }

    [TestMethod]
    [DataRow("nw", 35d, 47d, 55d, 33d)]
    [DataRow("n", 30d, 47d, 60d, 33d)]
    [DataRow("ne", 30d, 47d, 65d, 33d)]
    [DataRow("e", 30d, 40d, 65d, 40d)]
    [DataRow("se", 30d, 40d, 65d, 47d)]
    [DataRow("s", 30d, 40d, 60d, 47d)]
    [DataRow("sw", 35d, 40d, 55d, 47d)]
    [DataRow("w", 35d, 40d, 55d, 40d)]
    public async Task Resize_EachHandleUsesCorrectEdges(string handle, double x, double y, double w, double h)
    {
        var state = State(Rect("a"));
        state.SelectedElementIds = ["a"];
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnResizeHandleMouseDown(handle, 0, 0));
        await host.InvokeAsync(() => canvas.Instance.OnResizeMouseMove(0, 0, 0, 0));
        Assert.IsFalse(state.History.CanUndo);
        await host.InvokeAsync(() => canvas.Instance.OnResizeMouseMove(5, 7, 5, 7));
        await host.InvokeAsync(canvas.Instance.OnResizeMouseUp);
        var actual = Bounds(state);
        Assert.AreEqual(x, actual.X, 0.00001);
        Assert.AreEqual(y, actual.Y, 0.00001);
        Assert.AreEqual(w, actual.Width, 0.00001);
        Assert.AreEqual(h, actual.Height, 0.00001);
        Assert.AreEqual(1, state.History.UndoCount);
        var revision = state.Revision;
        await host.InvokeAsync(() => canvas.Instance.OnResizeMouseMove(10, 10, 15, 17));
        Assert.AreEqual(revision, state.Revision);
    }

    [TestMethod]
    public async Task Resize_ClampsMinimumSizeAndIgnoresInvalidatedGesture()
    {
        var state = State(Rect("a"));
        state.SelectedElementIds = ["a"];
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnResizeHandleMouseDown("se", 90, 80));
        await host.InvokeAsync(() => canvas.Instance.OnResizeMouseMove(-100, -100, -10, -20));
        var actual = Bounds(state);
        Assert.AreEqual(30d, actual.X, 0.00001);
        Assert.AreEqual(40d, actual.Y, 0.00001);
        Assert.AreEqual(1d, actual.Width, 0.00001);
        Assert.AreEqual(1d, actual.Height, 0.00001);
        var revision = state.Revision;
        await host.InvokeAsync(state.NotifyStateChanged);
        await host.InvokeAsync(() => canvas.Instance.OnResizeMouseMove(10, 10, 0, 0));
        Assert.AreEqual(revision, state.Revision);
        await host.InvokeAsync(canvas.Instance.OnResizeMouseUp);
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    [DataRow("none")]
    [DataRow("opaque")]
    [DataRow("managed")]
    public async Task Resize_SelectionWithoutEditableBoundsDoesNotCreateHistory(string selection)
    {
        var connector = new SvgPath { Id = "route" };
        ConnectorMetadata.WriteConnector(connector, new ConnectorDefinition("a", "b"));
        var state = State(Rect("a"), Rect("b", 150), connector, new SvgUnknown("defs") { Id = "opaque" });
        state.SelectedElementIds = selection switch
        {
            "opaque" => ["opaque"],
            "managed" => ["route"],
            _ => []
        };
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnResizeHandleMouseDown("se", 90, 80));
        await host.InvokeAsync(() => canvas.Instance.OnResizeMouseMove(5, 5, 95, 85));
        await host.InvokeAsync(canvas.Instance.OnResizeMouseUp);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow("arrowup", 0d, -1d)]
    [DataRow("arrowdown", 0d, 1d)]
    [DataRow("arrowleft", -1d, 0d)]
    [DataRow("arrowright", 1d, 0d)]
    public async Task Keyboard_MovesSelectionInDocumentUnits(string action, double dx, double dy)
    {
        var state = State(Rect("a"), Rect("b", 150));
        state.SelectedElementIds = ["a", "b"];
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnKeyDown(action));
        Assert.AreEqual(new BoundingBox(30 + dx, 40 + dy, 60, 40), Bounds(state));
        Assert.AreEqual(new BoundingBox(150 + dx, 40 + dy, 60, 40), Bounds(state, "b"));
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    public async Task Keyboard_DeletesSelectedElementAndIgnoresActionsWithoutSelection()
    {
        var state = State(Rect("a"));
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        await host.InvokeAsync(() => canvas.Instance.OnKeyDown("delete"));
        await host.InvokeAsync(() => canvas.Instance.OnKeyDown("arrowleft"));
        await host.InvokeAsync(() => canvas.Instance.OnKeyDown("unrecognized"));
        Assert.IsFalse(state.History.CanUndo);
        await host.InvokeAsync(() => canvas.Instance.OnElementMouseDown("a", 30, 40, false));
        await host.InvokeAsync(() => canvas.Instance.OnMouseUp(30, 40));
        await host.InvokeAsync(() => canvas.Instance.OnKeyDown("arrowright"));
        Assert.AreEqual(31d, Bounds(state).X);
        await host.InvokeAsync(() => canvas.Instance.OnKeyDown("delete"));
        Assert.IsNull(state.Document!.FindById("a"));
        Assert.IsEmpty(state.SelectedElementIds);
        Assert.AreEqual(2, state.History.UndoCount);
        await host.InvokeAsync(() => canvas.Instance.OnKeyDown("undo"));
        Assert.AreEqual(31d, Bounds(state).X);
    }
}
