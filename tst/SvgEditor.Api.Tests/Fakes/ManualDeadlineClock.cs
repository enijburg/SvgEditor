namespace SvgEditor.Api.Tests.Fakes;

/// <summary>Single active, manually triggered deadline. Tests advance the
/// cancellation timer only after the operation has reached the intended boundary.</summary>
internal sealed class ManualDeadlineClock : TimeProvider
{
    private ManualTimer? _timer;

    public TimeSpan DueTime { get; private set; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        DueTime = dueTime;
        var timer = new ManualTimer(callback, state);
        _timer = timer;
        return timer;
    }

    public void Expire() => (_timer ?? throw new InvalidOperationException("No deadline was scheduled.")).Fire();

    private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
    {
        private TimerCallback? _callback = callback;

        public bool Change(TimeSpan dueTime, TimeSpan period) => Volatile.Read(ref _callback) is not null;

        public void Fire()
        {
            var action = Interlocked.Exchange(ref _callback, null) ??
                throw new InvalidOperationException("Deadline is no longer active.");
            action(state);
        }

        public void Dispose() => Interlocked.Exchange(ref _callback, null);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
