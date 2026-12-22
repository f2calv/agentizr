using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using static CasCap.TestData.EvaluationEvidenceTestData;

namespace CasCap.Tests.Integration;

/// <summary>Two recovering replicas must agree on the exact stale-run boundary.</summary>
[Trait("Category", "Integration")]
[Trait("Category", "PostgreSQL")]
public sealed class EvaluationEvidenceMaintenanceTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task MaintainAsync_DrainsBacklog()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = TimeProvider.System;
        var scope = new EvaluationScope("sample", "sample", "backlog");
        var store = new PostgresEvaluationEvidenceStore(clock, fixture.DbContextFactory);
        var service = new EvaluationEvidenceService(Options.Create(new OperationalEvaluationOptions { HistoryEnabled = true }), clock, store);
        for (var i = 0; i < 501; i++)
        {
            var run = await service.AcceptAsync(scope, "owner", Preview(clock), EvaluationSelectionKind.Full, true, token);
            Assert.True(await service.DeleteAsync(scope, run!.RunId, token));
        }
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(token);
        Assert.Equal(501, await db.EvaluationRuns.CountAsync(r => r.AgentName == "backlog", token));
        await store.MaintainAsync(token);
        Assert.False(await db.EvaluationRuns.AnyAsync(r => r.AgentName == "backlog", token));
    }

    [Fact]
    public async Task MaintainAsync_RecoveryBoundary()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        var scope = new EvaluationScope("sample", "sample", "recovery");
        var store = new PostgresEvaluationEvidenceStore(clock, fixture.DbContextFactory);
        var replica = new PostgresEvaluationEvidenceStore(clock, fixture.DbContextFactory);
        var service = new EvaluationEvidenceService(Options.Create(new OperationalEvaluationOptions { HistoryEnabled = true }), clock, store);
        async Task<EvaluationReservation> AcceptAsync() => Assert.IsType<EvaluationReservation>(
            await service.AcceptAsync(scope, "owner", Preview(clock), EvaluationSelectionKind.Full, true, token));

        var pending = await AcceptAsync();
        var completed = await AcceptAsync();
        var deleted = await AcceptAsync();
        Assert.Equal(EvaluationRetentionStatus.Retained, (await service.CompleteAsync(completed, Result(), token)).RetentionStatus);
        Assert.True(await service.DeleteAsync(scope, deleted.RunId, token));
        clock.SetUtcNow(pending.ExecutionDeadline.AddMinutes(5).AddMilliseconds(-1));
        await replica.MaintainAsync(token);
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(token);
        Assert.True(await db.EvaluationRuns.AnyAsync(r => r.RunId == pending.RunId && r.TerminalAtUtc == null, token));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await Task.WhenAll(replica.MaintainAsync(token), store.MaintainAsync(token));
        Assert.True(await db.EvaluationRuns.AnyAsync(r => r.RunId == pending.RunId
            && r.ExecutionStatus == EvaluationExecutionStatus.Interrupted, token));
        Assert.Equal(EvaluationRetentionStatus.Failed, (await service.CompleteAsync(pending, Result(), token)).RetentionStatus);
        Assert.Null(await service.GetAsync(scope, deleted.RunId, token));
        Assert.Equal(EvaluationExecutionStatus.Complete, (await service.GetAsync(scope, completed.RunId, token))!.ExecutionStatus);
    }
}
