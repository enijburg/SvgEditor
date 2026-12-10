using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ToolbarComponent = global::SvgEditor.Web.Features.Canvas.CanvasPage.Toolbar;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Features.Canvas.Components;

[TestClass]
public sealed class ToolbarInteractionTests
{
    private const string SafeSvg = """<svg xmlns="http://www.w3.org/2000/svg" width="300" height="200"><rect data-element-id="new" width="30" height="40"/></svg>""";
    private const string RestrictedSvg = """<svg xmlns="http://www.w3.org/2000/svg" width="300" height="200"><rect data-element-id="new" width="30" height="40" onclick="unsafe()"/></svg>""";

    private static EditorState State()
    {
        var state = new EditorState
        {
            Document = new SvgDocument
            {
                Width = 400, Height = 300, ViewBox = "0 0 400 300",
                Elements = [new SvgRect { Id = "a", X = 10, Y = 20, Width = 40, Height = 30 }]
            }
        };
        state.Commit("Move", document => document.ReplaceElement(document.FindById("a")!.WithOffset(5, 0)));
        return state;
    }

    private static Task Open(ComponentTestHost.MountedComponent<ToolbarComponent> toolbar) =>
        toolbar.ClickWhereAsync(node => node.Attr("title") == "Open SVG file");

    private static Task Save(ComponentTestHost.MountedComponent<ToolbarComponent> toolbar) =>
        toolbar.ClickWhereAsync(node => node.Attr("title") == "Export SVG");

    [TestMethod]
    public async Task EmptyToolbar_DisablesExportHistoryAndInspector()
    {
        await using var host = new ComponentTestHost();
        var toolbar = await host.MountAsync<ToolbarComponent>();
        var nodes = (await toolbar.SnapshotAsync()).AllNodes.ToArray();
        foreach (var title in new[] { "Export SVG", "Undo", "Redo" })
            Assert.IsTrue(nodes.Single(node => node.Attr("title") == title).Has("disabled"));
        Assert.IsTrue(nodes.Single(node => node.Tag == "button" && node.Text.Trim() == "Layers & style").Has("disabled"));
        Assert.IsFalse(nodes.Single(node => node.Attr("title") == "Open SVG file").Has("disabled"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Open_ReplacesDocumentAndHistoryAndWarnsForRestrictedSource(bool restricted)
    {
        var state = State();
        var oldId = state.DocumentId;
        await using var host = new ComponentTestHost(state);
        host.Js.Handler = _ => Task.FromResult<object?>(restricted ? RestrictedSvg : SafeSvg);
        var toolbar = await host.MountAsync<ToolbarComponent>();
        await Open(toolbar);

        Assert.AreNotEqual(oldId, state.DocumentId);
        Assert.IsNotNull(state.Document!.FindById("new"));
        Assert.IsNull(state.Document!.FindById("a"));
        Assert.AreEqual(300d, state.Document!.Width);
        Assert.IsFalse(state.History.CanUndo);
        var snapshot = await toolbar.SnapshotAsync();
        Assert.AreEqual(restricted, snapshot.Text.Contains("Some SVG content is restricted", StringComparison.Ordinal));
        Assert.AreEqual("false", snapshot.AllNodes.Single(node => node.Attr("class") == "toolbar").Attr("aria-busy"));
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("malformed")]
    [DataRow("unsupported")]
    [DataRow("js")]
    [DataRow("canceled")]
    [DataRow("invalid")]
    public async Task Open_CanceledOrFailedImportPreservesDocumentAndHistory(string outcome)
    {
        var state = State();
        var original = state.Document!.DeepClone();
        var revision = state.Revision;
        var id = state.DocumentId;
        await using var host = new ComponentTestHost(state);
        host.Js.Handler = _ => outcome switch
        {
            "cancel" => Task.FromResult<object?>(null),
            "malformed" => Task.FromResult<object?>("<svg><rect>"),
            "unsupported" => Task.FromResult<object?>("<html/>"),
            "js" => Task.FromException<object?>(new JSException("file picker failed")),
            "canceled" => Task.FromException<object?>(new OperationCanceledException()),
            _ => Task.FromException<object?>(new InvalidOperationException("file picker unavailable"))
        };
        var toolbar = await host.MountAsync<ToolbarComponent>();
        await Open(toolbar);
        Assert.IsTrue(original.ContentEquals(state.Document!));
        Assert.AreEqual(id, state.DocumentId);
        Assert.AreEqual(revision, state.Revision);
        Assert.AreEqual(1, state.History.UndoCount);
        var snapshot = await toolbar.SnapshotAsync();
        Assert.AreEqual(outcome != "cancel", snapshot.Text.Contains("Unable to open the SVG:", StringComparison.Ordinal));
        Assert.AreEqual("false", snapshot.AllNodes.Single(node => node.Attr("class") == "toolbar").Attr("aria-busy"));
        Assert.IsFalse(snapshot.AllNodes.Single(node => node.Attr("title") == "Open SVG file").Has("disabled"));
    }

    [TestMethod]
    public async Task Open_DisablesCompetingFileOperationsUntilPickerCompletes()
    {
        var state = State();
        await using var host = new ComponentTestHost(state);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Js.Handler = _ => { entered.TrySetResult(); return response.Task; };
        var toolbar = await host.MountAsync<ToolbarComponent>();
        var opening = Open(toolbar);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var snapshot = await toolbar.SnapshotAsync();
            Assert.AreEqual("true", snapshot.AllNodes.Single(node => node.Attr("class") == "toolbar").Attr("aria-busy"));
            foreach (var title in new[] { "New SVG document", "Open SVG file", "Export SVG" })
                Assert.IsTrue(snapshot.AllNodes.Single(node => node.Attr("title") == title).Has("disabled"));
        }
        finally
        {
            response.TrySetResult(null);
        }
        await opening.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.HasCount(1, host.Js.Calls);
        Assert.IsFalse((await toolbar.SnapshotAsync()).AllNodes.Single(node => node.Attr("title") == "Open SVG file").Has("disabled"));
    }

    [TestMethod]
    [DataRow("safe")]
    [DataRow("accept")]
    [DataRow("decline")]
    [DataRow("confirm-failure")]
    [DataRow("download-failure")]
    public async Task Save_RequiresRestrictedSourceApprovalAndReportsFailures(string scenario)
    {
        var state = State();
        if (scenario != "safe" && scenario != "download-failure")
            state.Commit("Restricted content", document =>
            {
                document.FindById("a")!.Attributes["onclick"] = "unsafe()";
                return document;
            });
        var before = state.Document!.DeepClone();
        var revision = state.Revision;
        await using var host = new ComponentTestHost(state);
        host.Js.Handler = call => call.Identifier switch
        {
            "svgEditorFile.confirmSourceExport" when scenario == "confirm-failure" =>
                Task.FromException<object?>(new JSException("confirmation failed")),
            "svgEditorFile.confirmSourceExport" => Task.FromResult<object?>(scenario == "accept"),
            "svgEditorFile.downloadFile" when scenario == "download-failure" =>
                Task.FromException<object?>(new JSException("download failed")),
            _ => Task.FromResult<object?>(null)
        };
        var toolbar = await host.MountAsync<ToolbarComponent>();
        await Save(toolbar);
        var expectedConfirmation = scenario is "accept" or "decline" or "confirm-failure";
        var expectedDownload = scenario is "safe" or "accept" or "download-failure";
        Assert.AreEqual(expectedConfirmation, host.Js.Calls.Any(call => call.Identifier == "svgEditorFile.confirmSourceExport"));
        Assert.AreEqual(expectedDownload, host.Js.Calls.Any(call => call.Identifier == "svgEditorFile.downloadFile"));
        if (expectedDownload)
        {
            var download = host.Js.Calls.Single(call => call.Identifier == "svgEditorFile.downloadFile");
            Assert.AreEqual("export.svg", download.Arguments[0] as string);
            var xml = System.Xml.Linq.XElement.Parse((string)download.Arguments[1]!);
            Assert.AreEqual("svg", xml.Name.LocalName);
            Assert.AreEqual(scenario == "accept", xml.Descendants().Any(node => node.Attribute("onclick") is not null));
        }
        Assert.AreEqual(scenario is "confirm-failure" or "download-failure",
            (await toolbar.SnapshotAsync()).Text.Contains("Unable to export the SVG:", StringComparison.Ordinal));
        Assert.IsTrue(before.ContentEquals(state.Document!));
        Assert.AreEqual(revision, state.Revision);
    }

    [TestMethod]
    public async Task NewDocument_CancelAndInvalidDimensionsPreserveSessionThenValidInputReplacesIt()
    {
        var state = State();
        var original = state.Document!.DeepClone();
        var id = state.DocumentId;
        var inspectorChanges = new List<bool>();
        await using var host = new ComponentTestHost(state);
        var toolbar = await host.MountAsync<ToolbarComponent>(new()
        {
            [nameof(ToolbarComponent.InspectorOpenChanged)] = EventCallback.Factory.Create<bool>(this, (bool open) => inspectorChanges.Add(open))
        });

        await toolbar.ClickAsync("New");
        Assert.Contains("Replaces the current document and history.", (await toolbar.SnapshotAsync()).Text);
        await toolbar.ClickAsync("Cancel");
        Assert.AreEqual(id, state.DocumentId);
        Assert.IsTrue(original.ContentEquals(state.Document!));
        Assert.IsFalse((await toolbar.SnapshotAsync()).AllNodes.Any(node => node.Attr("aria-label") == "Canvas width"));

        await toolbar.ClickAsync("New");
        await toolbar.ChangeAsync("Canvas width", "0");
        await toolbar.ClickAsync("Create blank document");
        Assert.AreEqual(id, state.DocumentId);
        Assert.Contains("Canvas dimensions must be", (await toolbar.SnapshotAsync()).Text);
        await toolbar.ChangeAsync("Canvas width", "640");
        await toolbar.ChangeAsync("Canvas height", "480");
        await toolbar.ClickAsync("Create blank document");
        Assert.AreNotEqual(id, state.DocumentId);
        Assert.AreEqual("0 0 640 480", state.Document!.ViewBox);
        Assert.IsEmpty(state.Document!.Elements);
        Assert.IsFalse(state.History.CanUndo);
        CollectionAssert.AreEqual(new[] { true }, inspectorChanges.ToArray());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task InspectorToggle_ReportsOppositeVisibility(bool initiallyOpen)
    {
        var values = new List<bool>();
        await using var host = new ComponentTestHost(State());
        var toolbar = await host.MountAsync<ToolbarComponent>(new()
        {
            [nameof(ToolbarComponent.InspectorOpen)] = initiallyOpen,
            [nameof(ToolbarComponent.InspectorOpenChanged)] = EventCallback.Factory.Create<bool>(this, (bool open) => values.Add(open))
        });
        await toolbar.ClickAsync("Layers & style");
        CollectionAssert.AreEqual(new[] { !initiallyOpen }, values.ToArray());
    }

    [TestMethod]
    public async Task UndoRedo_UsesSessionHistoryAndUpdatesButtonState()
    {
        var state = State();
        await using var host = new ComponentTestHost(state);
        var toolbar = await host.MountAsync<ToolbarComponent>();
        await toolbar.ClickWhereAsync(node => node.Attr("title") == "Undo");
        Assert.AreEqual(10d, ((SvgRect)state.Document!.FindById("a")!).X);
        var snapshot = await toolbar.SnapshotAsync();
        Assert.IsTrue(snapshot.AllNodes.Single(node => node.Attr("title") == "Undo").Has("disabled"));
        Assert.IsFalse(snapshot.AllNodes.Single(node => node.Attr("title") == "Redo").Has("disabled"));
        await toolbar.ClickWhereAsync(node => node.Attr("title") == "Redo");
        Assert.AreEqual(15d, ((SvgRect)state.Document!.FindById("a")!).X);
    }
}
