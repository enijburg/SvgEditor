using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using SvgEditor.Api.Contracts;
using SvgEditor.Web.Features.Canvas.Models;
using CopilotComponent = global::SvgEditor.Web.Features.Copilot.CopilotPanel.CopilotPanel;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Features.Copilot.Components;

[TestClass]
public sealed class CopilotPanelInteractionTests
{
    private static readonly string Credential = new('A', 64);
    private static readonly string Ticket = new('B', 64);
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static EditorState State()
    {
        var state = new EditorState
        {
            Document = new SvgDocument
            {
                Width = 400, Height = 300, ViewBox = "0 0 400 300",
                Elements =
                [
                    new SvgRect { Id = "a", Attributes = new() { ["fill"] = "#ff0000" }, X = 30, Y = 40, Width = 60, Height = 40 },
                    new SvgRect { Id = "b", X = 150, Y = 40, Width = 60, Height = 40 }
                ]
            }
        };
        state.SelectedElementIds = ["a"];
        return state;
    }

    private static PlanResponse Plan(string fill = "#0000ff", string elementId = "a") => new()
    {
        PlanId = Ticket, Summary = "Proposed fill change",
        Commands = [new SetFillCommand { ElementId = elementId, Fill = fill }],
        Validation = new ValidationInfo { IsValid = true, Issues = [] }
    };

    private static HttpResponseMessage Reply<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(value) };

    private static HttpResponseMessage Raw(string value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(value, Encoding.UTF8, "application/json") };

    private static ApplyResponse Approval(bool success = true) => new()
    {
        Success = success, Message = success ? "Approved" : "Plan rejected by server.", AppliedCommands = 0
    };

    private static ComponentNode Control(ComponentSnapshot snapshot, string className) =>
        snapshot.AllNodes.Single(node => node.Attr("class") == className);

    private static Task Prompt(ComponentTestHost.MountedComponent<CopilotComponent> panel, string value) =>
        panel.DispatchAsync(node => node.Attr("class") == "copilot-input", "oninput", new ChangeEventArgs { Value = value });

    private static Task Send(ComponentTestHost.MountedComponent<CopilotComponent> panel) =>
        panel.ClickWhereAsync(node => node.Attr("class") == "copilot-send-btn");

    private static Task Apply(ComponentTestHost.MountedComponent<CopilotComponent> panel) =>
        panel.ClickWhereAsync(node => node.Attr("class") == "copilot-apply-btn");

    private static async Task<ComponentTestHost.MountedComponent<CopilotComponent>> Ready(ComponentTestHost host)
    {
        var panel = await host.MountAsync<CopilotComponent>();
        await panel.ChangeAsync("copilot-credential", Credential, "oninput");
        await Prompt(panel, "Make the selected rectangle blue");
        return panel;
    }

    [TestMethod]
    [DataRow("http")]
    [DataRow("no-document")]
    [DataRow("credential")]
    [DataRow("prompt")]
    public async Task PlanControlsRequireHttpsDocumentCredentialAndNonblankPrompt(string missing)
    {
        await using var host = new ComponentTestHost(missing == "no-document" ? new EditorState() : State(),
            pageOrigin: missing == "http" ? "http://localhost:7140/" : "https://localhost:7140/");
        var panel = await host.MountAsync<CopilotComponent>();
        if (missing != "http")
            await panel.ChangeAsync("copilot-credential", missing == "credential" ? "invalid" : Credential, "oninput");
        await Prompt(panel, missing == "prompt" ? " " : "Change fill");
        var snapshot = await panel.SnapshotAsync();
        Assert.IsTrue(Control(snapshot, "copilot-send-btn").Has("disabled"));
        Assert.AreEqual(missing == "http", snapshot.Text.Contains("Open the editor over HTTPS", StringComparison.Ordinal));
        Assert.AreEqual(missing != "http", snapshot.AllNodes.Any(node => node.Attr("id") == "copilot-credential"));
        Assert.IsEmpty(host.Http.Calls);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PreviewAndApproval_ApplyExactCommandsInOneTransactionOrReportNoOp(bool noChange)
    {
        var state = State();
        var original = state.Document!.DeepClone();
        var revision = state.Revision;
        var plan = Plan(noChange ? "#ff0000" : "#0000ff");
        await using var host = new ComponentTestHost(state);
        host.Http.Handler = (call, _) => Task.FromResult(call.Path == "/api/copilot/plan" ? Reply(plan) : Reply(Approval()));
        var panel = await Ready(host);
        await panel.DispatchAsync(node => node.Attr("class") == "copilot-input", "onkeydown", new KeyboardEventArgs { Key = "Escape" });
        Assert.IsEmpty(host.Http.Calls);
        await panel.DispatchAsync(node => node.Attr("class") == "copilot-input", "onkeydown", new KeyboardEventArgs { Key = "Enter" });

        var snapshot = await panel.SnapshotAsync();
        Assert.Contains("Simulated against the current document. No changes have been applied.", snapshot.Text);
        Assert.Contains(plan.Commands.OfType<SetFillCommand>().Single().Fill, snapshot.Text);
        Assert.IsFalse(Control(snapshot, "copilot-apply-btn").Has("disabled"));
        Assert.IsTrue(original.ContentEquals(state.Document!));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
        var planCall = host.Http.Calls.Single();
        Assert.AreEqual("/api/copilot/plan", planCall.Path);
        Assert.AreEqual(Credential, planCall.Credential);
        var requested = JsonSerializer.Deserialize<PlanRequest>(planCall.Body, Wire);
        Assert.IsNotNull(requested);
        Assert.AreEqual("Make the selected rectangle blue", requested.Prompt);
        CollectionAssert.AreEqual(new[] { "a" }, requested.Context.Selection.ToArray());

        await Apply(panel);
        Assert.HasCount(2, host.Http.Calls);
        var applyCall = host.Http.Calls[1];
        Assert.AreEqual("/api/copilot/apply", applyCall.Path);
        Assert.AreEqual(Credential, applyCall.Credential);
        var approved = JsonSerializer.Deserialize<ApplyRequest>(applyCall.Body, Wire);
        Assert.IsNotNull(approved);
        Assert.AreEqual(Ticket, approved.PlanId);
        Assert.AreEqual(requested.Context.DocumentVersion, approved.DocumentVersion);
        Assert.AreEqual(JsonSerializer.Serialize(requested.Context, Wire), JsonSerializer.Serialize(approved.Context, Wire));
        CollectionAssert.AreEqual(plan.Commands.ToArray(), approved.Commands.ToArray());
        Assert.AreEqual(noChange ? 0 : 1, state.History.UndoCount);
        Assert.AreEqual(noChange ? revision : revision + 1, state.Revision);
        Assert.AreEqual(noChange ? "#ff0000" : "#0000ff", state.Document!.FindById("a")!.Attributes["fill"]);
        snapshot = await panel.SnapshotAsync();
        Assert.Contains(noChange ? "Plan made no document changes." : "Plan applied.", snapshot.Text);
        Assert.IsFalse(snapshot.AllNodes.Any(node => node.Attr("class") == "copilot-apply-btn"));
        Assert.IsTrue(Control(snapshot, "copilot-send-btn").Has("disabled"));
    }

    [TestMethod]
    [DataRow("dismiss")]
    [DataRow("clear")]
    public async Task DismissAndClearDiscardPreviewWithoutDocumentMutation(string action)
    {
        var state = State();
        await using var host = new ComponentTestHost(state);
        host.Http.Handler = (_, _) => Task.FromResult(Reply(Plan()));
        var panel = await Ready(host);
        await Send(panel);
        await panel.ClickAsync(action == "clear" ? "Clear" : "Dismiss");
        var snapshot = await panel.SnapshotAsync();
        Assert.IsFalse(snapshot.AllNodes.Any(node => node.Attr("class") == "copilot-apply-btn"));
        Assert.DoesNotContain("Simulated against", snapshot.Text);
        Assert.AreEqual(action == "clear", Control(snapshot, "copilot-send-btn").Has("disabled"));
        Assert.IsFalse(state.History.CanUndo);
        Assert.HasCount(1, host.Http.Calls);
    }

    [TestMethod]
    [DataRow("rejected")]
    [DataRow("missing-ticket")]
    [DataRow("invalid-command")]
    [DataRow("empty-commands")]
    [DataRow("null-response")]
    [DataRow("malformed-json")]
    public async Task InvalidPlanNeverExposesApplyControl(string outcome)
    {
        var state = State();
        var before = state.Document!.DeepClone();
        await using var host = new ComponentTestHost(state);
        host.Http.Handler = (_, _) => Task.FromResult(outcome switch
        {
            "rejected" => Reply(Plan() with { Validation = new ValidationInfo { IsValid = false, Issues = ["Invalid proposal"] } }),
            "missing-ticket" => Reply(Plan() with { PlanId = null }),
            "invalid-command" => Reply(Plan(elementId: "b")),
            "empty-commands" => Reply(Plan() with { Commands = [] }),
            "null-response" => Raw("null"),
            _ => Raw("{broken")
        });
        var panel = await Ready(host);
        await Send(panel);
        var snapshot = await panel.SnapshotAsync();
        Assert.IsFalse(snapshot.AllNodes.Any(node => node.Attr("class") == "copilot-apply-btn"));
        Assert.DoesNotContain("Simulated against", snapshot.Text);
        Assert.IsTrue(before.ContentEquals(state.Document!));
        Assert.IsFalse(state.History.CanUndo);
        Assert.HasCount(1, host.Http.Calls);
        if (outcome == "rejected")
            Assert.Contains("Invalid proposal", snapshot.Text);
        if (outcome is "invalid-command" or "empty-commands")
            Assert.Contains("not valid for the selected elements", snapshot.Text);
        if (outcome == "malformed-json")
            Assert.Contains("Unable to generate or simulate the plan.", snapshot.Text);
    }

    [TestMethod]
    [DataRow(401, "The operator credential was rejected.")]
    [DataRow(403, "Copilot access is forbidden.")]
    [DataRow(503, "Copilot is disabled or not configured on the local API.")]
    [DataRow(429, "Copilot request limit reached.")]
    [DataRow(413, "The Copilot request is too large.")]
    [DataRow(400, "The Copilot request is invalid.")]
    [DataRow(500, "The Copilot API request failed.")]
    public async Task PlanHttpFailure_ShowsSafeErrorWithoutServerBody(int status, string message)
    {
        await using var host = new ComponentTestHost(State());
        host.Http.Handler = (_, _) => Task.FromResult(Raw("""{"private":"sensitive diagnostic"}""", (HttpStatusCode)status));
        var panel = await Ready(host);
        await Send(panel);
        var snapshot = await panel.SnapshotAsync();
        Assert.Contains(message, snapshot.Text);
        Assert.DoesNotContain("sensitive diagnostic", snapshot.Text);
        Assert.IsFalse(Control(snapshot, "copilot-send-btn").Has("disabled"));
        Assert.IsFalse(host.State.History.CanUndo);
    }

    [TestMethod]
    [DataRow("rejected")]
    [DataRow("null")]
    [DataRow("invalid-conflict")]
    [DataRow("http-failure")]
    [DataRow("malformed-json")]
    public async Task RejectedApprovalNeverMutatesDocumentAndRequiresReplanning(string outcome)
    {
        var state = State();
        var original = state.Document!.DeepClone();
        await using var host = new ComponentTestHost(state);
        host.Http.Handler = (call, _) => Task.FromResult(call.Path == "/api/copilot/plan" ? Reply(Plan()) : outcome switch
        {
            "rejected" => Reply(Approval(false), HttpStatusCode.Conflict),
            "null" => Raw("null"),
            "invalid-conflict" => Raw("not-json", HttpStatusCode.Conflict),
            "http-failure" => Raw("{}", HttpStatusCode.ServiceUnavailable),
            _ => Raw("{broken")
        });
        var panel = await Ready(host);
        await Send(panel);
        await Apply(panel);
        var snapshot = await panel.SnapshotAsync();
        Assert.IsTrue(original.ContentEquals(state.Document!));
        Assert.IsFalse(state.History.CanUndo);
        Assert.IsFalse(snapshot.AllNodes.Any(node => node.Attr("class") == "copilot-apply-btn"));
        Assert.IsFalse(Control(snapshot, "copilot-send-btn").Has("disabled"));
        Assert.HasCount(2, host.Http.Calls);
        Assert.Contains(outcome switch
        {
            "rejected" => "Plan rejected by server.",
            "null" => "Server returned an empty response.",
            "invalid-conflict" => "Plan rejected. Request a new plan.",
            "http-failure" => "Copilot is disabled or not configured on the local API.",
            _ => "Unable to apply the plan."
        }, snapshot.Text);
    }

    [TestMethod]
    public async Task SelectionChangeDisablesPreviouslyValidApproval()
    {
        var state = State();
        await using var host = new ComponentTestHost(state);
        host.Http.Handler = (_, _) => Task.FromResult(Reply(Plan()));
        var panel = await Ready(host);
        await Send(panel);
        await host.InvokeAsync(() =>
        {
            state.SelectedElementIds = ["b"];
            state.NotifyStateChanged();
        });
        Assert.IsTrue(Control(await panel.SnapshotAsync(), "copilot-apply-btn").Has("disabled"));
        Assert.HasCount(1, host.Http.Calls);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task InFlightPlanOrApprovalCannotCommitAgainstChangedDocument(bool applying)
    {
        var state = State();
        await using var host = new ComponentTestHost(state);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Http.Handler = (call, _) =>
        {
            if (applying && call.Path == "/api/copilot/plan")
                return Task.FromResult(Reply(Plan()));
            entered.TrySetResult();
            return response.Task;
        };
        var panel = await Ready(host);
        if (applying)
            await Send(panel);
        var pending = applying ? Apply(panel) : Send(panel);
        try
        {
            await entered.Task.WaitAsync(Bound);
            var busy = await panel.SnapshotAsync();
            Assert.IsTrue(Control(busy, "copilot-send-btn").Has("disabled"));
            Assert.IsTrue(busy.AllNodes.Single(node => node.Attr("id") == "copilot-credential").Has("disabled"));
            if (applying)
                Assert.IsTrue(Control(busy, "copilot-apply-btn").Has("disabled"));
            await host.InvokeAsync(() =>
            {
                state.Commit("Independent edit", doc => doc.ReplaceElement(doc.FindById("b")!.WithOffset(1, 0)));
            });
        }
        finally
        {
            response.TrySetResult(applying ? Reply(Approval()) : Reply(Plan()));
        }
        await pending.WaitAsync(Bound);
        var snapshot = await panel.SnapshotAsync();
        Assert.Contains("document or selection has changed", snapshot.Text);
        Assert.IsFalse(snapshot.AllNodes.Any(node => node.Attr("class") == "copilot-apply-btn"));
        Assert.AreEqual("#ff0000", state.Document!.FindById("a")!.Attributes["fill"]);
        Assert.AreEqual(151d, ((SvgRect)state.Document!.FindById("b")!).X);
        Assert.AreEqual(1, state.History.UndoCount);
    }
}
