using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using static CasCap.TestData.EvaluationEvidenceTestData;

namespace CasCap.Tests.Unit;

/// <summary>Evidence orchestration with a controllable clock and conditional write boundary.</summary>
[Trait("Category", "Evaluation")]
public sealed class EvaluationEvidenceTests
{
    private readonly FakeTimeProvider _clock = new();
    private readonly EvaluationScope _scope = new("tenant", "app", "agent");
    private readonly Store _store = new();
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    private EvaluationEvidenceService Service => new(Options.Create(new OperationalEvaluationOptions
    {
        HistoryEnabled = true,
        RetentionDays = 2,
    }), _clock, _store);

    [Fact]
    public async Task Maintenance_StartupAndCoalescing()
    {
        var schedule = new ScheduleClock(_clock);
        using var worker = new EvaluationEvidenceMaintenanceService(
            NullLogger<EvaluationEvidenceMaintenanceService>.Instance, schedule, _store);
        await worker.StartAsync(_token);
        try
        {
            await _store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), _token);
            _clock.Advance(TimeSpan.FromHours(1));
            Assert.Equal(1, _store.Passes);
            _store.Resume.SetResult();
            await schedule.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(5), _token);
            _clock.Advance(TimeSpan.FromMinutes(15));
            await _store.Next.Task.WaitAsync(TimeSpan.FromSeconds(5), _token);
            Assert.Equal(2, _store.Passes);
        }
        finally
        {
            await worker.StopAsync(_token);
        }
    }

    [Fact]
    public async Task CompleteAsync_ImmutableAndPinned()
    {
        var reservation = await AcceptAsync();
        _clock.Advance(TimeSpan.FromSeconds(10));
        var report = await Service.CompleteAsync(reservation, Result(), _token);
        Assert.Equal(reservation.AcceptedAt.AddDays(2), report.ExpiresAt);
        Assert.Null(report.Usage);
        Assert.Equal(10000, report.ElapsedMilliseconds);
        Assert.Equal(EvaluationRetentionStatus.Retained, report.RetentionStatus);
        foreach (var duplicate in new[] { Result(), Result() with { ExecutionStatus = EvaluationExecutionStatus.Partial } })
            Assert.Equal(EvaluationRetentionStatus.Failed, (await Service.CompleteAsync(reservation, duplicate, _token)).RetentionStatus);
        Assert.Same(report, _store.Saved);
    }

    [Fact]
    public async Task CompleteAsync_FailureDoesNotRetry()
    {
        _store.Fail = true;
        var report = await Service.CompleteAsync(await AcceptAsync(), Result(), _token);
        Assert.Equal(EvaluationRetentionStatus.Failed, report.RetentionStatus);
        Assert.Equal(EvaluationExecutionStatus.Complete, report.ExecutionStatus);
        Assert.Equal(1, _store.Writes);
    }

    [Fact]
    public async Task CompleteAsync_TransientAndExpired()
    {
        var transient = await Service.CompleteAsync(await AcceptAsync(false), Result(), _token);
        Assert.Null(transient.ExpiresAt);
        Assert.Equal(EvaluationRetentionStatus.NotRequested, transient.RetentionStatus);
        var reservation = await AcceptAsync();
        _clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(EvaluationRetentionStatus.Expired, (await Service.CompleteAsync(reservation, Result(), _token)).RetentionStatus);
        Assert.Equal(0, _store.Writes);
    }

    [Fact]
    public async Task DeleteAsync_LateResult()
    {
        var reservation = await AcceptAsync();
        Assert.True(await Service.DeleteAsync(_scope, reservation.RunId, _token));
        Assert.Equal(EvaluationRetentionStatus.Failed, (await Service.CompleteAsync(reservation, Result(), _token)).RetentionStatus);
        Assert.Null(_store.Saved);
    }

    [Theory]
    [InlineData("raw transcript")]
    [InlineData("https://example.com")]
    [InlineData("Bearer sample")]
    public async Task CompleteAsync_UnsafeProjection(string reason)
    {
        var report = await Service.CompleteAsync(await AcceptAsync(), Result(reason), _token);
        Assert.Equal(EvaluationRetentionStatus.Failed, report.RetentionStatus);
        Assert.Empty(report.Checks);
        Assert.Null(_store.Saved);
    }

    [Fact]
    public async Task AcceptAsync_RequiresLiveClaimAndOptIn()
    {
        var preview = Preview(_clock);
        var config = Options.Create(new OperationalEvaluationOptions());
        var disabled = new EvaluationEvidenceService(config, _clock, _store);
        var offline = new EvaluationEvidenceService(config, _clock);
        Assert.Null(await offline.AcceptAsync(_scope, "owner", preview, EvaluationSelectionKind.Full, false, _token));
        Assert.Null(await disabled.AcceptAsync(_scope, "owner", preview, EvaluationSelectionKind.Full, true, _token));
        var transient = await disabled.AcceptAsync(_scope, "owner", preview, EvaluationSelectionKind.Full, false, _token);
        Assert.NotNull(transient);
        Assert.Null(transient.ExpiresAt);
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(await Service.AcceptAsync(_scope, "owner", preview, EvaluationSelectionKind.Full, true, _token));
        Assert.False(await Service.CanDispatchAsync(transient, _token));
    }

    [Fact]
    public async Task AcceptAsync_UnsafeConditions()
    {
        var preview = Preview(_clock);
        var conditions = preview.Conditions;
        var unsafePreview = preview with
        {
            Conditions = conditions with { Candidate = conditions.Candidate with { Model = "https://example.com" } },
        };
        Assert.Null(await Service.AcceptAsync(_scope, "owner", unsafePreview, EvaluationSelectionKind.Full, true, _token));
    }

    [Theory]
    [InlineData(true, "missingModel")]
    [InlineData(false, "missingGrader")]
    public async Task CompleteAsync_IncompleteIdentity(bool model, string reason)
    {
        var preview = Preview(_clock);
        var conditions = preview.Conditions;
        var incomplete = model
            ? conditions with { Candidate = conditions.Candidate with { Model = null } }
            : conditions with { GraderRevision = "" };
        var reservation = await AcceptAsync(preview: preview with { Conditions = incomplete });
        var report = await Service.CompleteAsync(reservation, Result(), _token);
        Assert.Contains(reason, report.Conditions.ConditionDifferences);
        Assert.False(report.Conditions.Compatible);
        Assert.False(EvaluationEvidenceService.IsEligibleForPolicyReview(report, _clock.GetUtcNow()));
        Assert.False(EvaluationEvidenceService.Matches(report, report));
    }

    private async Task<EvaluationReservation> AcceptAsync(bool retention = true, EvaluationPreview? preview = null) =>
        Assert.IsType<EvaluationReservation>(await Service.AcceptAsync(
            _scope, "owner", preview ?? Preview(_clock), EvaluationSelectionKind.Full, retention, _token));

    private sealed class ScheduleClock(FakeTimeProvider clock) : TimeProvider
    {
        internal TaskCompletionSource Scheduled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = clock.CreateTimer(callback, state, dueTime, period);
            Scheduled.TrySetResult();
            return timer;
        }
    }

    internal sealed class Store : IEvaluationEvidenceStore
    {
        private bool _deleted;
        private bool _cancelled;
        private EvaluationReservation? _claim;
        internal bool Fail { get; set; }

        internal int Writes { get; private set; }

        internal EvaluationEvidence? Saved { get; private set; }

        public Task<EvaluationReservation?> AcceptAsync(EvaluationAdmission admission, CancellationToken token)
        {
            if (_claim?.Admission.ApprovalDigest == admission.ApprovalDigest)
                return Task.FromResult<EvaluationReservation?>(null);
            _claim = admission.Reserve(admission.ApprovalExpiresAt.AddMinutes(-5), 1);
            return Task.FromResult<EvaluationReservation?>(_claim);
        }

        public Task<bool> CompleteAsync(EvaluationReservation reservation, EvaluationEvidence report, CancellationToken token)
        {
            Writes++;
            if (Fail)
                throw new TimeoutException();
            if (_deleted || Saved is not null)
                return Task.FromResult(false);
            if (report.RetentionStatus == EvaluationRetentionStatus.Retained)
                Saved = report;
            return Task.FromResult(true);
        }

        public Task<bool> DeleteAsync(EvaluationScope scope, string runId, CancellationToken token) =>
            Task.FromResult(_deleted = true);

        public Task<bool> CancelAsync(EvaluationScope scope, string ownerId, string runId, CancellationToken token) =>
            Task.FromResult(_claim?.RunId == runId && _claim.Admission.Scope == scope
                && _claim.Admission.OwnerId == ownerId && (_cancelled = true));

        public Task<bool> CanDispatchAsync(EvaluationReservation reservation, CancellationToken token) =>
            Task.FromResult(_claim == reservation && !_cancelled && !_deleted);

        public Task<EvaluationHistoryPage> ListAsync(EvaluationScope scope, long? before, int pageSize, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<EvaluationEvidence?> GetAsync(EvaluationScope scope, string runId, CancellationToken token) =>
            throw new NotSupportedException();

        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Resume { get; } = new();

        internal TaskCompletionSource Next { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal int Passes { get; private set; }

        public async Task MaintainAsync(CancellationToken token)
        {
            if (++Passes == 1)
            {
                Started.SetResult();
                await Resume.Task.WaitAsync(token);
            }
            else
            {
                Next.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
        }
    }
}
