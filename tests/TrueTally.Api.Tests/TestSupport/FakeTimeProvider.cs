namespace TrueTally.Api.Tests.TestSupport;

public sealed class FakeTimeProvider : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<FakeTimer> _timers = [];
    private DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTimeOffset? startUtc = null)
    {
        _utcNow = startUtc ?? new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _utcNow;
        }
    }

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");

    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), "Cannot advance backwards.");
        }

        List<FakeTimer> dueTimers = [];
        DateTimeOffset target;

        lock (_lock)
        {
            _utcNow += delta;
            target = _utcNow;
            for (var i = _timers.Count - 1; i >= 0; i--)
            {
                var timer = _timers[i];
                if (timer.Disposed)
                {
                    _timers.RemoveAt(i);
                    continue;
                }

                if (timer.NextFireUtc is { } fireAt && fireAt <= target)
                {
                    dueTimers.Add(timer);
                    if (timer.Period > TimeSpan.Zero && timer.Period != Timeout.InfiniteTimeSpan)
                    {
                        timer.NextFireUtc = fireAt + timer.Period;
                        while (timer.NextFireUtc <= target)
                        {
                            timer.NextFireUtc += timer.Period;
                        }
                    }
                    else
                    {
                        timer.NextFireUtc = null;
                    }
                }
            }
        }

        foreach (var timer in dueTimers)
        {
            timer.Invoke();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        DateTimeOffset? nextFire;
        lock (_lock)
        {
            nextFire = dueTime == Timeout.InfiniteTimeSpan ? null : _utcNow + dueTime;
            var timer = new FakeTimer(this, callback, state, nextFire, period);
            _timers.Add(timer);

            if (dueTime == TimeSpan.Zero)
            {
                timer.NextFireUtc = period > TimeSpan.Zero && period != Timeout.InfiniteTimeSpan
                    ? _utcNow + period
                    : null;
                Task.Run(timer.Invoke);
            }

            return timer;
        }
    }

    private void RemoveTimer(FakeTimer timer)
    {
        lock (_lock)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class FakeTimer(
        FakeTimeProvider owner,
        TimerCallback callback,
        object? state,
        DateTimeOffset? nextFireUtc,
        TimeSpan period) : ITimer
    {
        public DateTimeOffset? NextFireUtc { get; set; } = nextFireUtc;

        public TimeSpan Period { get; private set; } = period;

        public bool Disposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._lock)
            {
                if (Disposed)
                {
                    return false;
                }

                Period = period;
                NextFireUtc = dueTime == Timeout.InfiniteTimeSpan ? null : owner._utcNow + dueTime;
                return true;
            }
        }

        public void Invoke()
        {
            if (!Disposed)
            {
                callback(state);
            }
        }

        public void Dispose()
        {
            Disposed = true;
            owner.RemoveTimer(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
