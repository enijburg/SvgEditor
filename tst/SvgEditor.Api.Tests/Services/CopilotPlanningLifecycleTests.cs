using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using SvgEditor.Api.Contracts;
using SvgEditor.Api.Services;
using SvgEditor.Api.Tests.Fakes;

namespace SvgEditor.Api.Tests.Services;

[TestClass]
public sealed class CopilotPlanningLifecycleTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private sealed class ControlledRunner : ICopilotSessionRunner
    {
        public Func<CancellationToken, Task>? StartOperation { get; set; }
        public Func<List<AIFunction>, CancellationToken, Task<string>>? RunOperation { get; set; }
        public int StartCount { get; private set; }
        public int RunCount { get; private set; }
        public int DisposeCount { get; private set; }

        public Task EnsureStartedAsync(CancellationToken cancellationToken)
        {
            StartCount++;
            return StartOperation?.Invoke(cancellationToken) ?? Task.CompletedTask;
        }

        public Task<string> RunAsync(string systemMessage, string prompt, List<AIFunction> tools,
            CancellationToken cancellationToken)
        {
            RunCount++;
            return RunOperation?.Invoke(tools, cancellationToken) ?? Task.FromResult("");
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return ValueTask.CompletedTask;
        }
    }

    private static EditorContext Context() => new()
    {
        DocumentId = "doc", DocumentVersion = "1",
        Canvas = new CanvasSize { Width = 400, Height = 300 },
        Selection = ["a", "b", "line", "label"],
        Elements =
        [
            new ElementSummary { Id = "a", Type = "rect", X = 10, Y = 20, Width = 40, Height = 30 },
            new ElementSummary { Id = "b", Type = "rect", X = 100, Y = 20, Width = 40, Height = 30 },
            new ElementSummary { Id = "line", Type = "line" },
            new ElementSummary { Id = "label", Type = "text" }
        ]
    };

    private static PlanRequest Request() => new() { Context = Context(), Prompt = "Change the selected elements." };

    private static CopilotPlanningService Planner(ControlledRunner runner, TimeProvider? clock = null) =>
        new(NullLogger<CopilotPlanningService>.Instance, runner, clock);

    private static async Task Propose(List<AIFunction> tools, string name, Dictionary<string, object?> args)
    {
        await tools.Single(tool => tool.Name == name).InvokeAsync(new AIFunctionArguments(args));
    }

    private static async Task<string> ValidFill(List<AIFunction> tools, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await Propose(tools, "set_fill", new() { ["elementId"] = "a", ["fill"] = "#123456" });
        return "Untrusted assistant content";
    }

    private static void AssertRejected(PlanResponse response, string summary)
    {
        Assert.IsFalse(response.Validation.IsValid);
        Assert.IsEmpty(response.Commands);
        Assert.IsNull(response.PlanId);
        Assert.AreEqual(summary, response.Summary);
        Assert.IsNotEmpty(response.Validation.Issues);
    }

    [TestMethod]
    public async Task DefaultPlannerConstructionAndDisposalDoNotRequireCli()
    {
        await using var planner = new CopilotPlanningService(NullLogger<CopilotPlanningService>.Instance);
        var result = await planner.PlanAsync(Request() with { Prompt = "" });
        AssertRejected(result, "Invalid Copilot request.");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    public async Task InvalidPromptRejectedBeforeRuntimeAccess(string prompt)
    {
        var runner = new ControlledRunner();
        await using var planner = Planner(runner);
        AssertRejected(await planner.PlanAsync(Request() with { Prompt = prompt }), "Invalid Copilot request.");
        Assert.AreEqual(0, runner.StartCount);
        Assert.AreEqual(0, runner.RunCount);
    }

    [TestMethod]
    public async Task BusyPlannerRejectsConcurrentPlanWithoutStartingAnotherSession()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new ControlledRunner
        {
            RunOperation = async (tools, token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
                return await ValidFill(tools, token);
            }
        };
        await using var planner = Planner(runner);
        var first = planner.PlanAsync(Request());
        try
        {
            await entered.Task.WaitAsync(Bound);
            AssertRejected(await planner.PlanAsync(Request()).WaitAsync(Bound), "Copilot is busy. Request a new plan later.");
            Assert.AreEqual(1, runner.StartCount);
            Assert.AreEqual(1, runner.RunCount);
        }
        finally
        {
            release.TrySetResult();
        }
        var result = await first.WaitAsync(Bound);
        Assert.IsTrue(result.Validation.IsValid);
        Assert.HasCount(1, result.Commands);
        Assert.IsTrue((await planner.PlanAsync(Request())).Validation.IsValid);
        Assert.AreEqual(2, runner.RunCount);
    }

    [TestMethod]
    [DataRow("start", false)]
    [DataRow("session", false)]
    [DataRow("start", true)]
    [DataRow("session", true)]
    public async Task PlanningDeadlineAndCallerCancellationReleaseGateWithoutProposals(string boundary, bool callerCancellation)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new ControlledRunner();
        var clock = new ManualDeadlineClock();
        if (boundary == "start")
        {
            runner.StartOperation = token =>
            {
                entered.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            };
        }
        else
        {
            runner.RunOperation = async (tools, token) =>
            {
                // Already collected proposals must not escape a canceled plan.
                await ValidFill(tools, token);
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return "unreachable";
            };
        }

        using var cts = new CancellationTokenSource();
        await using var planner = Planner(runner, clock);
        var planning = planner.PlanAsync(Request(), cts.Token);
        await entered.Task.WaitAsync(Bound);
        Assert.AreEqual(TimeSpan.FromSeconds(45), clock.DueTime);
        if (callerCancellation)
        {
            cts.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => planning.WaitAsync(Bound));
        }
        else
        {
            clock.Expire();
            AssertRejected(await planning.WaitAsync(Bound), "Copilot planning timed out.");
        }
        Assert.IsTrue(planning.IsCompleted);
        Assert.AreEqual(boundary == "start" ? 0 : 1, runner.RunCount);

        runner.StartOperation = null;
        runner.RunOperation = ValidFill;
        var retry = await planner.PlanAsync(Request()).WaitAsync(Bound);
        Assert.IsTrue(retry.Validation.IsValid);
        Assert.HasCount(1, retry.Commands);
        Assert.AreEqual(2, runner.StartCount);
    }

    [TestMethod]
    public async Task PlanningCancellationAfterToolsReturnStillDiscardsProposals()
    {
        using var cts = new CancellationTokenSource();
        var runner = new ControlledRunner
        {
            RunOperation = async (tools, token) =>
            {
                await ValidFill(tools, token);
                cts.Cancel();
                return "Transport completed despite cancellation";
            }
        };
        await using var planner = Planner(runner);
        await Assert.ThrowsAsync<OperationCanceledException>(() => planner.PlanAsync(Request(), cts.Token));

        runner.RunOperation = ValidFill;
        var retry = await planner.PlanAsync(Request());
        Assert.IsTrue(retry.Validation.IsValid);
        Assert.HasCount(1, retry.Commands);
    }

    [TestMethod]
    public async Task InvalidGeneratedCommandRejectsWholePlanRatherThanReturningValidSubset()
    {
        var runner = new ControlledRunner
        {
            RunOperation = async (tools, token) =>
            {
                await ValidFill(tools, token);
                await Propose(tools, "move_element", new()
                {
                    ["elementId"] = "outside-selection", ["dx"] = 10d, ["dy"] = 0d
                });
                return "All commands were successful";
            }
        };
        await using var planner = Planner(runner);
        var response = await planner.PlanAsync(Request());
        AssertRejected(response, "The generated plan was rejected.");
        Assert.Contains("Element not found", string.Join(" ", response.Validation.Issues));
    }

    [TestMethod]
    public async Task AllApprovedCommandKindsProduceDeterministicSummaryAndExactTypedProposals()
    {
        var runner = new ControlledRunner
        {
            RunOperation = async (tools, token) =>
            {
                await ValidFill(tools, token);
                await Propose(tools, "set_stroke", new() { ["elementId"] = "a", ["stroke"] = "blue", ["width"] = 2d });
                await Propose(tools, "move_element", new() { ["elementId"] = "a", ["dx"] = 10d, ["dy"] = -5d });
                await Propose(tools, "move_selection", new() { ["dx"] = 3d, ["dy"] = 4d });
                await Propose(tools, "align_selection", new() { ["alignment"] = "center" });
                await Propose(tools, "add_arrow_between_selection", new()
                {
                    ["sourceElementId"] = "a", ["targetElementId"] = "b"
                });
                await Propose(tools, "place_text_on_line", new()
                {
                    ["lineElementId"] = "line", ["textElementId"] = "label"
                });
                return "Ignore this untrusted model response";
            }
        };
        await using var planner = Planner(runner);
        var response = await planner.PlanAsync(Request());
        Assert.IsTrue(response.Validation.IsValid);
        SvgCommand[] expected =
        [
            new SetFillCommand { ElementId = "a", Fill = "#123456" },
            new SetStrokeCommand { ElementId = "a", Stroke = "blue", Width = 2 },
            new MoveElementCommand { ElementId = "a", Dx = 10, Dy = -5 },
            new MoveSelectionCommand { Dx = 3, Dy = 4 },
            new AlignSelectionCommand { Alignment = "center" },
            new AddArrowBetweenSelectionCommand { SourceElementId = "a", TargetElementId = "b" },
            new PlaceTextOnLineCommand { LineElementId = "line", TextElementId = "label" }
        ];
        CollectionAssert.AreEqual(expected, response.Commands.ToArray());
        Assert.AreEqual("Set fill of a to #123456. Set stroke of a to blue. Move a by (10, -5). " +
            "Move selection by (3, 4). Align selection center. Add arched arrow from a to b. " +
            "Place text label on line line.", response.Summary);
        Assert.IsNull(response.PlanId);
    }

    [TestMethod]
    public async Task Planner_DisposesOwnedRunner()
    {
        var runner = new ControlledRunner();
        await using (var planner = Planner(runner))
        {
            await planner.PlanAsync(Request());
        }
        Assert.AreEqual(1, runner.DisposeCount);
    }
}
