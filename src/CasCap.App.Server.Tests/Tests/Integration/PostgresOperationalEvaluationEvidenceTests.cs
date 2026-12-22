using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using static CasCap.TestData.EvaluationEvidenceTestData;

namespace CasCap.Tests.Integration;

/// <summary>Conditional evidence transitions across independent replicas against the migrated schema.</summary>
[Trait("Category", "PostgreSQL")]
[Trait("Category", "Integration")]
public sealed class PostgresOperationalEvaluationEvidenceTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    private readonly EvaluationScope _scope = new("tenant", "app", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    private PostgresEvaluationEvidenceStore Store => new(_clock, fixture.DbContextFactory);

    private EvaluationEvidenceService Replica => new(Options.Create(new OperationalEvaluationOptions
    {
        HistoryEnabled = true,
        RetentionDays = 1,
    }), _clock, Store);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcceptAsync_ClaimAndCancellation(bool retain)
    {
        var preview = Preview(_clock);
        var attempts = await Task.WhenAll(
            Replica.AcceptAsync(_scope, "owner", preview, EvaluationSelectionKind.Full, retain, _token),
            Replica.AcceptAsync(_scope, "owner", preview, EvaluationSelectionKind.Full, retain, _token));
        var run = Assert.Single(attempts.OfType<EvaluationReservation>());
        Assert.True(await Replica.CanDispatchAsync(run, _token));
        Assert.False(await Replica.CancelAsync(_scope, "other", run.RunId, _token));
        Assert.True(await Replica.CancelAsync(_scope, "owner", run.RunId, _token));
        Assert.False(await Replica.CanDispatchAsync(run, _token));
        if (retain)
        {
            var rejected = await Replica.CompleteAsync(run, Result(), _token);
            Assert.Equal(EvaluationRetentionStatus.Failed, rejected.RetentionStatus);
            var cancelled = await Replica.CompleteAsync(run, Result() with { ExecutionStatus = EvaluationExecutionStatus.Cancelled }, _token);
            Assert.Equal(EvaluationRetentionStatus.Retained, cancelled.RetentionStatus);
        }
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        Assert.Equal(retain, await db.EvaluationRuns.AnyAsync(x => x.RunId == run.RunId, _token));
        Assert.Equal(run.AcceptanceSequence, (await db.EvaluationAttemptBarriers.SingleAsync(
            x => x.AgentName == _scope.AgentName, _token)).AcceptanceSequence);
        Assert.NotNull(await Replica.AcceptAsync(_scope with { AppId = "other" }, "owner", preview,
            EvaluationSelectionKind.Full, retain, _token));
    }

    [Fact]
    public async Task AcceptAsync_ActivationLockAndBarrier()
    {
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        await using var transaction = await db.Database.BeginTransactionAsync(_token);
        var key = $"{_scope.TenantId.Length}:{_scope.TenantId}{_scope.AgentName.Length}:{_scope.AgentName}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", _token);
        var pending = AcceptAsync();
        await fixture.WaitForBlockedAdvisoryLockAsync(_token);
        await transaction.CommitAsync(_token);
        var older = await pending;
        var latest = await AcceptAsync(false);
        await AcceptAsync(true, EvaluationSelectionKind.ExploratorySubset);
        await Replica.CompleteAsync(older, Result(), _token);
        Assert.Equal(latest.AcceptanceSequence, (await db.EvaluationAttemptBarriers.SingleAsync(
            x => x.AgentName == _scope.AgentName, _token)).AcceptanceSequence);
    }

    [Fact]
    public async Task CompleteAsync_ConcurrentWritersAndPaging()
    {
        var first = await AcceptAsync();
        var last = await AcceptAsync();
        await Replica.CompleteAsync(last, Result(), _token);
        var writes = await Task.WhenAll(
            Replica.CompleteAsync(first, Result(), _token),
            Replica.CompleteAsync(first, Result() with { ExecutionStatus = EvaluationExecutionStatus.Partial }, _token));
        var winner = Assert.Single(writes, x => x.RetentionStatus == EvaluationRetentionStatus.Retained);
        var page = await Replica.ListAsync(_scope, null, 1, _token);
        Assert.Equal(last.RunId, Assert.Single(page.Items).RunId);
        Assert.NotNull(page.NextCursor);
        var next = await Replica.ListAsync(_scope, page.NextCursor, 1, _token);
        Assert.Equal(winner.ExecutionStatus, Assert.Single(next.Items).ExecutionStatus);
        Assert.Null(next.NextCursor);
        foreach (var scope in new[] { _scope with { TenantId = "other" }, _scope with { AppId = "other" }, _scope with { AgentName = "other" } })
        {
            Assert.Empty((await Replica.ListAsync(scope, null, 25, _token)).Items);
            Assert.Null(await Replica.GetAsync(scope, first.RunId, _token));
            Assert.False(await Replica.DeleteAsync(scope, first.RunId, _token));
        }
    }

    [Fact]
    public async Task CompleteAsync_ExpiredClaimCannotBecomePassingEvidence()
    {
        var run = await AcceptAsync();
        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.False(await Replica.CanDispatchAsync(run, _token));
        Assert.Equal(EvaluationRetentionStatus.Failed, (await Replica.CompleteAsync(run, Result(), _token)).RetentionStatus);
        Assert.Null(await Replica.GetAsync(_scope, run.RunId, _token));
    }

    [Fact]
    public async Task DeleteAsync_ConcurrentCompletionAndPurge()
    {
        var run = await AcceptAsync();
        var deletion = Replica.DeleteAsync(_scope, run.RunId, _token);
        await Replica.CompleteAsync(run, Result(), _token);
        Assert.True(await deletion);
        await AssertUnavailableAsync(run);
        await Store.MaintainAsync(_token);
        await AssertUnavailableAsync(run);
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        Assert.False(await db.EvaluationRuns.AnyAsync(x => x.RunId == run.RunId, _token));
    }

    [Fact]
    public async Task MaintainAsync_StaleAndExpired()
    {
        var complete = await AcceptAsync();
        await Replica.CompleteAsync(complete, Result(), _token);
        var stale = await AcceptAsync();
        _clock.Advance(TimeSpan.FromMinutes(15));
        await Task.WhenAll(Store.MaintainAsync(_token), Store.MaintainAsync(_token));
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        var row = await db.EvaluationRuns.SingleAsync(x => x.RunId == stale.RunId, _token);
        Assert.Equal(EvaluationExecutionStatus.Interrupted, row.ExecutionStatus);
        Assert.Equal(EvaluationRetentionStatus.Failed, (await Replica.CompleteAsync(stale, Result(), _token)).RetentionStatus);
        Assert.NotNull(await Replica.GetAsync(_scope, complete.RunId, _token));
        _clock.Advance(TimeSpan.FromDays(1));
        await AssertUnavailableAsync(complete);
    }

    private async Task AssertUnavailableAsync(EvaluationReservation run)
    {
        Assert.Null(await Replica.GetAsync(_scope, run.RunId, _token));
        Assert.Empty((await Replica.ListAsync(_scope, null, 25, _token)).Items);
        Assert.NotEqual(EvaluationRetentionStatus.Retained, (await Replica.CompleteAsync(run, Result(), _token)).RetentionStatus);
    }

    private async Task<EvaluationReservation> AcceptAsync(bool retain = true, string kind = EvaluationSelectionKind.Full) =>
        Assert.IsType<EvaluationReservation>(await Replica.AcceptAsync(_scope, "owner", Preview(_clock), kind, retain, _token));
}
