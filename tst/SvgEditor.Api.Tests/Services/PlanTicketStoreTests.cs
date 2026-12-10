using SvgEditor.Api.Contracts;
using SvgEditor.Api.Security;

namespace SvgEditor.Api.Tests.Services;

[TestClass]
public sealed class PlanTicketStoreTests
{
    private static EditorContext Context() => new()
    {
        DocumentId = "doc", DocumentVersion = "1", Canvas = new CanvasSize { Width = 100, Height = 100 },
        Selection = ["rect"], Elements = [new ElementSummary { Id = "rect", Type = "rect" }]
    };

    private static SvgCommand[] Commands() => [new SetFillCommand { ElementId = "rect", Fill = "red" }];

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now += duration;
    }

    [TestMethod]
    public void Ticket_BindsToCommandsContextAndOrder()
    {
        var store = new PlanTicketStore(new ManualClock());
        var context = Context();
        SvgCommand[] commands = [new SetFillCommand { ElementId = "rect", Fill = "red" },
            new MoveElementCommand { ElementId = "rect", Dx = 1, Dy = 0 }];
        var id = store.Issue(context, commands);
        Assert.IsFalse(store.TryConsume(id, context with { DocumentId = "other" }, commands));
        Assert.IsFalse(store.TryConsume(id, context, commands.Reverse().ToArray()));
        Assert.IsFalse(store.TryConsume(id, context, Commands()));
        Assert.IsTrue(store.TryConsume(id, context, commands));
        Assert.IsFalse(store.TryConsume(id, context, commands));
    }

    [TestMethod]
    public void Ticket_ExpiresAtDeadline()
    {
        var clock = new ManualClock();
        var store = new PlanTicketStore(clock);
        var id = store.Issue(Context(), Commands());
        clock.Advance(PlanTicketStore.Lifetime);
        Assert.IsFalse(store.TryConsume(id, Context(), Commands()));
    }

    [TestMethod]
    public void Store_EvictsOldestWhenCapacityIsReached()
    {
        var clock = new ManualClock();
        var store = new PlanTicketStore(clock);
        var oldest = store.Issue(Context(), Commands());
        string newest = oldest;
        for (var index = 0; index < PlanTicketStore.Capacity; index++)
        {
            clock.Advance(TimeSpan.FromTicks(1));
            newest = store.Issue(Context(), Commands());
        }

        Assert.IsFalse(store.TryConsume(oldest, Context(), Commands()));
        Assert.IsTrue(store.TryConsume(newest, Context(), Commands()));
    }

    [TestMethod]
    public async Task Ticket_ConcurrentApprovalSucceedsExactlyOnce()
    {
        var store = new PlanTicketStore(new ManualClock());
        var id = store.Issue(Context(), Commands());
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => store.TryConsume(id, Context(), Commands()))));
        Assert.HasCount(1, results.Where(result => result));
    }
}
