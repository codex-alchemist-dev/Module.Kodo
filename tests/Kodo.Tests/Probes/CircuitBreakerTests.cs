using Cdax.Kodo.Probes;
using Microsoft.Extensions.Time.Testing;

namespace Cdax.Kodo.Tests.Probes;

public sealed class CircuitBreakerTests
{
    [Fact]
    public void OpensAfterFiveConsecutiveFailures()
    {
        var breaker = new CircuitBreaker(timeProvider: new FakeTimeProvider());

        for (var i = 0; i < 4; i++)
        {
            Assert.True(breaker.TryEnter(out BreakerTicket ticket));
            breaker.Record(ticket, failed: true);
        }

        Assert.Equal(BreakerState.Closed, breaker.State);

        Assert.True(breaker.TryEnter(out BreakerTicket fifth));
        breaker.Record(fifth, failed: true);

        Assert.Equal(BreakerState.Open, breaker.State);
        Assert.False(breaker.TryEnter(out _));
    }

    [Fact]
    public void SuccessResetsTheConsecutiveFailureCount()
    {
        var breaker = new CircuitBreaker(timeProvider: new FakeTimeProvider());

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 4; i++)
            {
                Assert.True(breaker.TryEnter(out BreakerTicket ticket));
                breaker.Record(ticket, failed: true);
            }

            Assert.True(breaker.TryEnter(out BreakerTicket ok));
            breaker.Record(ok, failed: false);
        }

        Assert.Equal(BreakerState.Closed, breaker.State);
    }

    [Fact]
    public void AWallClockStepDoesNotChangeTheCooldown()
    {
        var time = new SteppableWallClock();
        var breaker = OpenBreaker(time);

        // The wall clock jumps an hour forward (NTP step, resume from sleep); no monotonic time has passed.
        time.StepWall(TimeSpan.FromHours(1));
        Assert.Equal(BreakerState.Open, breaker.State);

        time.Tick(TimeSpan.FromSeconds(60));
        Assert.Equal(BreakerState.HalfOpen, breaker.State);
    }

    [Fact]
    public void CooldownMovesOpenToHalfOpen()
    {
        var time = new FakeTimeProvider();
        var breaker = OpenBreaker(time);

        time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(BreakerState.Open, breaker.State);
        Assert.False(breaker.TryEnter(out _));

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(BreakerState.HalfOpen, breaker.State);
    }

    [Fact]
    public void PassingTrialClosesTheBreaker()
    {
        var time = new FakeTimeProvider();
        var breaker = OpenBreaker(time);
        time.Advance(TimeSpan.FromSeconds(60));

        Assert.True(breaker.TryEnter(out BreakerTicket trial));
        Assert.True(trial.IsTrial);
        breaker.Record(trial, failed: false);

        Assert.Equal(BreakerState.Closed, breaker.State);
        Assert.True(breaker.TryEnter(out _));
    }

    [Fact]
    public void FailingTrialReopensWithAFreshCooldown()
    {
        var time = new FakeTimeProvider();
        var breaker = OpenBreaker(time);
        time.Advance(TimeSpan.FromSeconds(60));

        Assert.True(breaker.TryEnter(out BreakerTicket trial));
        breaker.Record(trial, failed: true);
        Assert.Equal(BreakerState.Open, breaker.State);

        time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(BreakerState.Open, breaker.State);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(BreakerState.HalfOpen, breaker.State);
    }

    [Fact]
    public async Task ExactlyOneTrialIsAllowedWhenTwentyCallersRace()
    {
        var time = new FakeTimeProvider();
        var breaker = OpenBreaker(time);
        time.Advance(TimeSpan.FromSeconds(60));

        // All 20 tasks wait on one gate, then call TryEnter together. The first trial stays in flight
        // (it is not recorded), so every other caller must be refused.
        using var gate = new ManualResetEventSlim(initialState: false);
        Task<bool>[] callers = Enumerable.Range(0, 20)
            .Select(i => Task.Run(() =>
            {
                gate.Wait();
                return breaker.TryEnter(out _);
            }))
            .ToArray();

        gate.Set();
        bool[] admitted = await Task.WhenAll(callers);

        Assert.Equal(1, admitted.Count(a => a));
        Assert.Equal(BreakerState.HalfOpen, breaker.State);
    }

    [Fact]
    public void ReleasedTrialLetsAnotherCallerTry()
    {
        var time = new FakeTimeProvider();
        var breaker = OpenBreaker(time);
        time.Advance(TimeSpan.FromSeconds(60));

        Assert.True(breaker.TryEnter(out BreakerTicket first));
        Assert.False(breaker.TryEnter(out _));

        breaker.ReleaseTrial(first);

        Assert.Equal(BreakerState.HalfOpen, breaker.State);
        Assert.True(breaker.TryEnter(out BreakerTicket second));
        Assert.True(second.IsTrial);
    }

    [Fact]
    public void StaleTicketCannotChangeANewerState()
    {
        var breaker = new CircuitBreaker(failureThreshold: 1, timeProvider: new FakeTimeProvider());

        Assert.True(breaker.TryEnter(out BreakerTicket slowClosedCall));
        Assert.True(breaker.TryEnter(out BreakerTicket fastCall));
        breaker.Record(fastCall, failed: true);
        Assert.Equal(BreakerState.Open, breaker.State);

        // The slow call succeeds after the breaker opened. Its ticket is stale, so the breaker stays open.
        breaker.Record(slowClosedCall, failed: false);

        Assert.Equal(BreakerState.Open, breaker.State);
    }

    private static CircuitBreaker OpenBreaker(TimeProvider time)
    {
        var breaker = new CircuitBreaker(timeProvider: time);
        for (var i = 0; i < CircuitBreaker.DefaultFailureThreshold; i++)
        {
            Assert.True(breaker.TryEnter(out BreakerTicket ticket));
            breaker.Record(ticket, failed: true);
        }

        Assert.Equal(BreakerState.Open, breaker.State);
        return breaker;
    }

    private static CircuitBreaker HalfOpen(FakeTimeProvider time, int maxTrials, int successesToClose)
    {
        var breaker = new CircuitBreaker(
            new CircuitBreakerOptions { FailureThreshold = 1, Cooldown = TimeSpan.FromSeconds(10), HalfOpenMaxTrials = maxTrials, SuccessesToClose = successesToClose },
            time);
        Assert.True(breaker.TryEnter(out BreakerTicket first));
        breaker.Record(first, failed: true);
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(BreakerState.HalfOpen, breaker.State);
        return breaker;
    }

    [Fact]
    public void HalfOpenAdmitsUpToTheConfiguredNumberOfTrials()
    {
        var breaker = HalfOpen(new FakeTimeProvider(), maxTrials: 2, successesToClose: 1);

        Assert.True(breaker.WouldAllow());
        Assert.True(breaker.TryEnter(out BreakerTicket a));
        Assert.True(breaker.TryEnter(out BreakerTicket b));
        Assert.True(a.IsTrial && b.IsTrial);
        Assert.False(breaker.WouldAllow());
        Assert.False(breaker.TryEnter(out _));
    }

    [Fact]
    public void ClosesOnlyAfterTheConfiguredNumberOfPassingTrials()
    {
        var breaker = HalfOpen(new FakeTimeProvider(), maxTrials: 1, successesToClose: 2);

        Assert.True(breaker.TryEnter(out BreakerTicket a));
        breaker.Record(a, failed: false);
        Assert.Equal(BreakerState.HalfOpen, breaker.State);

        Assert.True(breaker.TryEnter(out BreakerTicket b));
        breaker.Record(b, failed: false);
        Assert.Equal(BreakerState.Closed, breaker.State);
    }

    [Fact]
    public void AFailingTrialReopensEvenWhenMoreSuccessesAreNeeded()
    {
        var breaker = HalfOpen(new FakeTimeProvider(), maxTrials: 2, successesToClose: 2);

        Assert.True(breaker.TryEnter(out BreakerTicket a));
        Assert.True(breaker.TryEnter(out BreakerTicket b));
        breaker.Record(a, failed: false);
        breaker.Record(b, failed: true);

        Assert.Equal(BreakerState.Open, breaker.State);
        Assert.False(breaker.WouldAllow());
    }

    [Fact]
    public void RejectsInvalidOptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircuitBreaker(new CircuitBreakerOptions { HalfOpenMaxTrials = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircuitBreaker(new CircuitBreakerOptions { SuccessesToClose = 0 }));
    }

    [Fact]
    public void SnapshotReportsFailuresAndWhenTheStateChanged()
    {
        var time = new FakeTimeProvider();
        var breaker = new CircuitBreaker(failureThreshold: 2, cooldown: TimeSpan.FromSeconds(10), timeProvider: time);
        var start = time.GetUtcNow();

        Assert.Equal((BreakerState.Closed, 0, start), breaker.Snapshot());

        Assert.True(breaker.TryEnter(out BreakerTicket a));
        breaker.Record(a, failed: true);
        Assert.Equal(1, breaker.Snapshot().ConsecutiveFailures);

        time.Advance(TimeSpan.FromSeconds(3));
        Assert.True(breaker.TryEnter(out BreakerTicket b));
        breaker.Record(b, failed: true);
        var opened = time.GetUtcNow();
        Assert.Equal((BreakerState.Open, 2, opened), breaker.Snapshot());

        time.Advance(TimeSpan.FromSeconds(25));
        Assert.Equal((BreakerState.HalfOpen, 2, opened + TimeSpan.FromSeconds(10)), breaker.Snapshot());

        Assert.True(breaker.TryEnter(out BreakerTicket trial));
        breaker.Record(trial, failed: false);
        var snapshot = breaker.Snapshot();
        Assert.Equal(BreakerState.Closed, snapshot.State);
        Assert.Equal(0, snapshot.ConsecutiveFailures);
        Assert.Equal(time.GetUtcNow(), snapshot.LastChangedAt);
    }

    private static CircuitBreaker RatioBreaker(FakeTimeProvider time) => new(
        new CircuitBreakerOptions
        {
            Cooldown = TimeSpan.FromSeconds(10),
            RatioWindow = new FailureRatioWindow(FailureRatio: 0.5, MinimumThroughput: 4, SamplingDuration: TimeSpan.FromSeconds(30)),
        },
        time);

    private static void Run(CircuitBreaker breaker, bool failed)
    {
        Assert.True(breaker.TryEnter(out BreakerTicket ticket));
        breaker.Record(ticket, failed);
    }

    [Fact]
    public void RatioModeNeedsTheMinimumThroughputBeforeOpening()
    {
        var breaker = RatioBreaker(new FakeTimeProvider());

        Run(breaker, failed: true);
        Run(breaker, failed: true);
        Run(breaker, failed: true);
        Assert.Equal(BreakerState.Closed, breaker.State);

        Run(breaker, failed: false);
        Assert.Equal(BreakerState.Open, breaker.State);
    }

    [Fact]
    public void RatioModeStaysClosedBelowTheRatio()
    {
        var breaker = RatioBreaker(new FakeTimeProvider());

        Run(breaker, failed: false);
        Run(breaker, failed: false);
        Run(breaker, failed: false);
        Run(breaker, failed: true);

        Assert.Equal(BreakerState.Closed, breaker.State);
    }

    [Fact]
    public void RatioModeForgetsSamplesOlderThanTheWindow()
    {
        var time = new FakeTimeProvider();
        var breaker = RatioBreaker(time);

        Run(breaker, failed: true);
        Run(breaker, failed: true);
        Run(breaker, failed: true);
        time.Advance(TimeSpan.FromSeconds(31));
        Run(breaker, failed: false);

        Assert.Equal(BreakerState.Closed, breaker.State);
    }

    [Fact]
    public void RatioModeHalfOpenTrialDecidesThenTheWindowStartsEmpty()
    {
        var time = new FakeTimeProvider();
        var breaker = RatioBreaker(time);
        for (var i = 0; i < 4; i++)
        {
            Run(breaker, failed: true);
        }

        Assert.Equal(BreakerState.Open, breaker.State);
        time.Advance(TimeSpan.FromSeconds(10));
        Run(breaker, failed: false);
        Assert.Equal(BreakerState.Closed, breaker.State);

        Run(breaker, failed: true);
        Assert.Equal(BreakerState.Closed, breaker.State);
    }

    [Fact]
    public void RejectsAnInvalidRatioWindow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircuitBreaker(new CircuitBreakerOptions { RatioWindow = new FailureRatioWindow(0, 1, TimeSpan.FromSeconds(1)) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircuitBreaker(new CircuitBreakerOptions { RatioWindow = new FailureRatioWindow(0.5, 0, TimeSpan.FromSeconds(1)) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircuitBreaker(new CircuitBreakerOptions { RatioWindow = new FailureRatioWindow(0.5, 1, TimeSpan.Zero) }));
    }

    /// <summary>A clock whose wall time can step without the monotonic timestamp moving, which FakeTimeProvider cannot model.</summary>
    private sealed class SteppableWallClock : TimeProvider
    {
        private long _ticks;
        private TimeSpan _wallOffset;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero) + TimeSpan.FromTicks(_ticks) + _wallOffset;

        public void StepWall(TimeSpan by) => _wallOffset += by;

        public void Tick(TimeSpan by) => _ticks += by.Ticks;
    }
}
