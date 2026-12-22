using CasCap.AgentRuntime.Contracts.V1;
using System.Reflection;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Runs an approved pair sequentially. No active pointer, history or persistent session participates.</summary>
internal sealed class AgentDefinitionComparisonService(EvaluationPreviewService previews, EvaluationTrialRunner runner,
    EvaluationAgentFactory factory, IOptions<EvaluationComparisonOptions> options, TimeProvider clock, IHostApplicationLifetime lifetime)
{
    private static readonly string SourceRevision = typeof(AgentDefinitionComparisonService).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GitCommit")?.Value ?? "unknown";

    internal async Task<(ComparisonReport? Report, string? Error, bool Unsupported, bool Missing)> ExecuteAsync(
        string agentName, bool administration, RunComparisonRequest approval, CancellationToken disconnected,
        CancellationToken stop = default)
    {
        disconnected.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(approval.PreviewDigest))
            return (null, "A preview digest is required.", false, false);
        var request = new ComparisonRequest(approval.BaselineVersion, approval.CandidateVersion, approval.Pack,
            approval.Limits, approval.TrialsPerCase, approval.CommonProfile, approval.AllowedDiscovery);
        EvaluationPreviewService.Approved? approved;
        try
        {
            approved = await previews.RevalidateAsync(agentName, administration, request, approval.PreviewDigest, disconnected);
        }
        catch (KeyNotFoundException)
        {
            return (null, null, false, true);
        }
        catch (Exception ex) when (ex is OptionsValidationException or NotSupportedException or HttpRequestException)
        {
            return (null, null, true, false);
        }
        catch (Exception ex) when (ex is ValidationException or ArgumentException or JsonException or OverflowException)
        {
            return (null, null, false, false);
        }
        if (approved is null)
            return (null, null, false, false);
        using var cooperative = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping, stop);
        using var budget = approved.StartBudget(clock, disconnected, cooperative.Token);
        var start = clock.GetTimestamp();
        var resolved = approved.Resolution;
        var trials = new List<EvaluationTrial>();
        var charges = new List<EvaluationReportBuilder.Charge>();
        var status = "complete";
        EvaluationJudge? judge = null;
        EvaluationAgentFactory.ComparisonClient? judgeLease = null;
        Dictionary<EvaluationCheck.Rubric, string?>? calibration = null;
        var judgeProfile = resolved.Rubrics is { } catalog ? options.Value.Profiles[catalog.Options.Judge] : null;
        try
        {
            if (resolved.Rubrics is not null && judgeProfile is not null)
            {
                (judge, judgeLease) = await EvaluationJudge.CreateComparisonAsync(
                    resolved.Rubrics, factory, judgeProfile, budget, budget.Token);
                calibration = await judge.CalibrateAsync(resolved.Pack, budget.Token);
            }
            foreach (var revision in resolved.Revisions)
            {
                var cost = 0m;
                try
                {
                    foreach (var item in resolved.Pack.Cases)
                    {
                        for (var i = 1; i <= resolved.Plan.TrialsPerCase; i++)
                        {
                            disconnected.ThrowIfCancellationRequested();
                            if (!budget.CanStart(revision.Profile.MaximumCost!.Value))
                                break;
                            var before = budget.ReservedSpend;
                            EvaluationTrial trial;
                            try
                            {
                                trial = await runner.RunAsync(revision.Definition, item, i, revision.Bindings,
                                    TimeSpan.FromSeconds(resolved.Plan.MaximumElapsedSeconds), budget.Token,
                                    comparisonFactory: factory, profile: revision.Profile, budget: budget);
                            }
                            finally
                            {
                                cost += budget.ReservedSpend - before;
                            }
                            var graded = await EvaluationTrialRunner.GradeAsync(item, trial, judge, calibration, disconnected, budget);
                            trials.Add(graded);
                            if (trial.Status is "unsupported" or "unavailable" or "timed-out" or "budget-limited" or "cancelled")
                            {
                                status = trial.Status;
                                break;
                            }
                            if (graded.Status == "incomplete")
                                status = "partial";
                        }
                        if (budget.StopReason is not null || status is not ("complete" or "partial"))
                            break;
                    }
                }
                finally
                {
                    charges.Add(new(revision.Definition.Version, revision.Profile.Type.ToString(), cost, revision.Profile.PricingRevision));
                }
                if (budget.StopReason is not null || status is not ("complete" or "partial"))
                    break;
            }
        }
        catch (Exception ex) when (!disconnected.IsCancellationRequested && budget.StopReason is not null
            && ex is OperationCanceledException or TimeoutException or InvalidOperationException or HttpRequestException)
        {
            status = budget.StopReason!;
        }
        finally
        {
            judgeLease?.Dispose();
        }
        disconnected.ThrowIfCancellationRequested();
        if (judgeProfile is not null)
        {
            var label = "judge";
            while (resolved.Plan.Conditions.Any(c => c.Revision == label))
                label += "-shared";
            charges.Add(new(label, judgeProfile.Type.ToString(), budget.ReservedSpend - charges.Sum(c => c.Estimate),
                judgeProfile.PricingRevision));
        }
        var report = EvaluationReportBuilder.Build(SourceRevision, resolved.Pack, resolved.Plan, trials,
            budget.StopReason ?? status, clock.GetElapsedTime(start), charges);
        return (report, null, false, false);
    }
}
