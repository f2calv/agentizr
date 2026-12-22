using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using System.ComponentModel.DataAnnotations;
using static CasCap.TestData.EvaluationActivationPolicyTestData;

namespace CasCap.Tests.Integration;

/// <summary>Activation and projection across independent connections to one disposable migrated authority.</summary>
[Trait("Category", "Integration")]
[Trait("Category", "PostgreSQL")]
public sealed class PostgresEvaluationActivationPolicyTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly FixedTenantContext _tenant = new("app");
    private readonly string _agent = Guid.NewGuid().ToString("N");
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    private EvaluationScope Scope => new("app", "app", _agent);

    private EvaluationEvidenceService Evidence => new(Options.Create(new OperationalEvaluationOptions { HistoryEnabled = true }),
        _clock, new PostgresEvaluationEvidenceStore(_clock, fixture.DbContextFactory));

    private EvaluationActivationPolicyProjectionService Projection(params EvaluationActivationPolicyConfig[] policies)
    {
        var config = Options.Create(new OperationalEvaluationOptions { HistoryEnabled = true, ActivationPolicies = policies });
        return new(config, _clock, new ApprovedEvaluationSuiteCatalog(config), fixture.DbContextFactory);
    }

    private PostgresAgentDefinitionStore Store(EvaluationActivationPolicyProjectionService projection) =>
        new(fixture.DbContextFactory, _tenant, _clock, projection);

    private EvaluationActivationEligibilityService Review(EvaluationActivationPolicyProjectionService projection) =>
        new(_tenant, Store(projection), projection);

    [Theory]
    [InlineData("pending")]
    [InlineData("transient")]
    [InlineData("interrupted")]
    [InlineData("deleted")]
    [InlineData("expired")]
    public async Task ActivateAsync_NewerBarrier(string state)
    {
        var projection = await InitializeAsync();
        var store = Store(projection);
        var first = await AcceptAsync();
        var second = await AcceptAsync();
        await CompleteAsync(second);
        await CompleteAsync(first);
        await AcceptAsync(selection: EvaluationSelectionKind.ExploratorySubset);
        Assert.True((await Review(projection).GetEligibilityAsync(_agent, "v2", _token))!.Eligible);
        var latest = await AcceptAsync(state != "transient");
        if (state == "interrupted")
            await CompleteAsync(latest, EvaluationExecutionStatus.Interrupted);
        if (state is "deleted" or "expired")
        {
            await CompleteAsync(latest);
            if (state == "deleted")
                Assert.True(await Evidence.DeleteAsync(Scope, latest.RunId, _token));
            else
                _clock.Advance(TimeSpan.FromDays(31));
        }
        Assert.False((await Review(projection).GetEligibilityAsync(_agent, "v2", _token))!.Eligible);
        await Assert.ThrowsAsync<ValidationException>(() => ActivateAsync(store));
        Assert.Equal("v1", await store.GetActiveVersionAsync(_agent, _token));
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        var decision = await db.EvaluationDecisions.SingleAsync(x => x.AgentName == _agent, _token);
        Assert.False(decision.Activated);
        Assert.Equal(1, decision.PolicyVersion);
        Assert.DoesNotContain(second.RunId, decision.EvidenceRunIdsJson);
    }

    [Fact]
    public async Task ActivateAsync_AuditConflictAndRollback()
    {
        var projection = await InitializeAsync();
        var store = Store(projection);
        var run = await AcceptAsync();
        await CompleteAsync(run);
        await Assert.ThrowsAsync<AgentDefinitionActiveVersionConflictException>(() => ActivateAsync(store, "v2", "other"));
        Assert.True(await ActivateAsync(store));
        await Assert.ThrowsAsync<ValidationException>(() => ActivateAsync(store, "v1", "v2"));
        Assert.Equal("v2", await store.GetActiveVersionAsync(_agent, _token));
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        var row = await db.EvaluationDecisions.SingleAsync(x => x.AgentName == _agent && x.Activated, _token);
        Assert.Contains(run.RunId, row.EvidenceRunIdsJson);
        Assert.Equal("v1", row.ObservedActiveVersion);
        Assert.Equal("reviewer", row.DecisionActor);
        Assert.Equal(2, await db.AgentDefinitionActivations.CountAsync(x => x.AgentName == _agent, _token));
    }

    [Fact]
    public async Task ProjectAsync_SerializedHistoryAndReplicaDrift()
    {
        var first = await InitializeAsync();
        var change = Policy(_agent) with { PolicyVersion = 2, ChangeKind = "update" };
        var next = Projection(change);
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        await using (var transaction = await db.Database.BeginTransactionAsync(_token))
        {
            await PostgresEvaluationEvidenceStore.LockAgentAsync(db, Scope, _token);
            var blocked = next.StartAsync(_token);
            await fixture.WaitForBlockedAdvisoryLockAsync(_token);
            await transaction.CommitAsync(_token);
            await blocked;
        }
        await next.StartAsync(_token);
        await Assert.ThrowsAsync<ValidationException>(() => Projection(change with { Reason = "different" }).StartAsync(_token));
        await Assert.ThrowsAsync<ValidationException>(() => first.StartAsync(_token));
        await CompleteAsync(await AcceptAsync());
        foreach (var replica in new[] { first, Projection() })
        {
            Assert.False((await Review(replica).GetEligibilityAsync(_agent, "v2", _token))!.Eligible);
            await Assert.ThrowsAsync<ValidationException>(() => ActivateAsync(Store(replica)));
        }
        var removal = Projection(change with { PolicyVersion = 3, ChangeKind = "remove", FreshnessDays = null, RequiredSuites = [] });
        await removal.StartAsync(_token);
        var state = await Review(removal).GetPolicyAsync(_agent, _token);
        Assert.False(state.Configured);
        Assert.Equal(3, state.PolicyVersion);
        Assert.True(await ActivateAsync(Store(removal)));
        await Projection(change with { PolicyVersion = 4, ChangeKind = "recover" }).StartAsync(_token);
        Assert.Equal(new long?[] { null, 1, 2, 3 }, await db.EvaluationActivationPolicies.Where(x => x.AgentName == _agent)
            .OrderBy(x => x.PolicyVersion).Select(x => x.PreviousVersion).ToListAsync(_token));
    }

    [Fact]
    public async Task ActivateAsync_RecheckAfterConcurrentWithdrawal()
    {
        var projection = await InitializeAsync();
        var run = await AcceptAsync();
        await CompleteAsync(run);
        await using var db = await fixture.DbContextFactory.CreateDbContextAsync(_token);
        await using var transaction = await db.Database.BeginTransactionAsync(_token);
        await PostgresEvaluationEvidenceStore.LockAgentAsync(db, Scope, _token);
        var activation = ActivateAsync(Store(projection));
        await fixture.WaitForBlockedAdvisoryLockAsync(_token);
        var now = _clock.GetUtcNow();
        await db.EvaluationRuns.Where(x => x.RunId == run.RunId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.DeletedAtUtc, now)
                .SetProperty(x => x.RetentionStatus, EvaluationRetentionStatus.Deleted), _token);
        await transaction.CommitAsync(_token);
        await Assert.ThrowsAsync<ValidationException>(() => activation);
        Assert.Equal("v1", await Store(projection).GetActiveVersionAsync(_agent, _token));
    }

    private async Task<EvaluationActivationPolicyProjectionService> InitializeAsync()
    {
        var store = Store(Projection());
        foreach (var version in new[] { "v1", "v2" })
            await store.PublishAsync(new()
            {
                Name = _agent,
                Version = version,
                Agent = new() { Provider = "provider", Name = _agent, Description = "Sample", Prompt = "Hello" },
                Provider = new() { Type = AgentType.Ollama, ModelName = "sample", Endpoint = new("https://example.com") },
            }, 1, "author", "publish", _token);
        Assert.True(await ActivateAsync(store, "v1", null));
        var projection = Projection(Policy(_agent));
        await projection.StartAsync(_token);
        return projection;
    }

    private Task<bool> ActivateAsync(PostgresAgentDefinitionStore store, string candidate = "v2", string? expected = "v1") =>
        store.ActivateAsync(_agent, candidate, "reviewer", "reviewed", _token, new(expected)).AsTask();

    private async Task<EvaluationReservation> AcceptAsync(bool retain = true, string selection = EvaluationSelectionKind.Full) =>
        Assert.IsType<EvaluationReservation>(await Evidence.AcceptAsync(Scope, "owner", Preview(_clock), selection, retain, _token));

    private async Task CompleteAsync(EvaluationReservation run, string status = EvaluationExecutionStatus.Complete) =>
        Assert.Equal(EvaluationRetentionStatus.Retained,
            (await Evidence.CompleteAsync(run, Result() with { ExecutionStatus = status }, _token)).RetentionStatus);
}
