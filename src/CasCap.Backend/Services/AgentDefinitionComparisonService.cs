using CasCap.AgentRuntime.Contracts.V1;
using System.Reflection;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Runs approved cells sequentially. No active pointer, history or persistent session participates.</summary>
internal sealed class AgentDefinitionComparisonService(EvaluationPreviewService previews, EvaluationTrialRunner runner,
    EvaluationAgentFactory factory, IOptions<EvaluationComparisonOptions> options, TimeProvider clock, IHostApplicationLifetime lifetime)
{
    private static readonly string SourceRevision = typeof(AgentDefinitionComparisonService).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GitCommit")?.Value ?? "unknown";

    /// <summary>Revalidates an experiment before starting the shared comparison loop.</summary>
    internal async Task<(ExperimentReport? Report, string? Error, bool Unsupported, bool Missing)> ExecuteExperimentAsync(
        string agentName, bool administration, RunExperimentRequest approval, CancellationToken disconnected,
        CancellationToken stop = default, List<ExperimentInspection.Answer>? inspection = null)
    {
        disconnected.ThrowIfCancellationRequested();
        if (approval?.Request is null || string.IsNullOrWhiteSpace(approval.PreviewDigest))
            return (null, "The request and preview digest are required.", false, false);
        if (approval.Request.InspectSyntheticAnswers != (inspection is not null)
            || inspection is not null && (administration || !options.Value.AllowSyntheticAnswerInspection
                || approval.Request.Factor?.Kind != ExperimentFactor.Instructions))
            return (null, "Inspection requires an opted-in machine draft and the inspection endpoint.", false, false);
        (EvaluationPreviewService.Approved Plan, ExperimentPreview Preview)? checkedPlan;
        try
        {
            checkedPlan = await previews.RevalidateExperimentAsync(agentName, administration, approval, disconnected);
        }
        catch (KeyNotFoundException)
        {
            return (null, null, false, true);
        }
        catch (Exception ex) when (ex is OptionsValidationException or NotSupportedException or HttpRequestException
            or ValidationException or ArgumentException or JsonException or OverflowException)
        {
            return (null, null, false, false);
        }
        if (checkedPlan is not { } plan)
            return (null, null, false, false);
        var evidence = await RunCellsAsync(plan.Plan, disconnected, stop);
        if (evidence is null)
            return (null, null, false, false);
        if (inspection is not null)
            inspection.AddRange(FailedAnswers(plan.Preview, evidence));
        return (EvaluationReportBuilder.BuildExperiment(plan.Plan.Resolution.Pack, plan.Preview,
            approval.Request.Factor, approval.Request.Groups, evidence), null, false, false);
    }

    private static IEnumerable<ExperimentInspection.Answer> FailedAnswers(ExperimentPreview preview,
        EvaluationReportBuilder.ExperimentEvidence evidence)
    {
        foreach (var (index, cell) in evidence.Cells.Index())
            foreach (var trial in cell.Trials)
                foreach (var turn in trial.Observations)
                    if (turn.Error is null && !turn.AwaitingFollowUp && trial.Checks.Any(check =>
                        check.TurnIndex == turn.TurnIndex && check.Verdict == "fail" && check.Reason == "answer-mismatch"))
                        yield return new(preview.Cells[index].Id, trial.CaseId, trial.Repetition, turn.TurnIndex, turn.Answer);
    }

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
        var evidence = await RunCellsAsync(approved, disconnected, stop);
        if (evidence is null)
            return (null, null, false, false);
        return (BuildReport(approved.Resolution, evidence), null, false, false);
    }

    /// <summary>Run previously admitted cells using a guarded transport, without issuing another approval.</summary>
    internal async Task<(ComparisonReport Report, int Attempts)?> RunConnectedAsync(
        EvaluationPreviewService.Approved approved, OperationalEvaluationDispatch dispatch, CancellationToken stop)
    {
        var evidence = await RunCellsAsync(approved, CancellationToken.None, stop, dispatch);
        return evidence is null ? null : (BuildReport(approved.Resolution, evidence), evidence.Attempts);
    }

    private static ComparisonReport BuildReport(EvaluationComparisonPlanner.Resolution resolved,
        EvaluationReportBuilder.ExperimentEvidence evidence)
    {
        var charges = new List<EvaluationReportBuilder.Charge>();
        foreach (var (index, cell) in evidence.Cells.Index())
        {
            if (!cell.Started)
                continue;
            var revision = resolved.Revisions[index];
            charges.Add(new(revision.Definition.Version, resolved.Plan.Conditions[index].Provider, cell.Cost,
                revision.ChatProfile?.PricingRevision ?? resolved.Plan.PricingRevision));
        }
        if (evidence.Judge is { } shared)
            charges.Add(shared);
        return EvaluationReportBuilder.Build(SourceRevision, resolved.Pack, resolved.Plan,
            [.. evidence.Cells.SelectMany(c => c.Trials)], evidence.Status, evidence.Elapsed, charges);
    }

    private async Task<EvaluationReportBuilder.ExperimentEvidence?> RunCellsAsync(
        EvaluationPreviewService.Approved approved, CancellationToken disconnected, CancellationToken stop,
        OperationalEvaluationDispatch? dispatch = null)
    {
        using var cooperative = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping, stop);
        using var budget = TryStartBudget(approved, dispatch, disconnected, cooperative.Token);
        if (budget is null)
            return null;
        var clients = dispatch is null ? factory : factory.ForRun(dispatch);
        var start = clock.GetTimestamp();
        var resolved = approved.Resolution;
        var cells = new List<EvaluationReportBuilder.CellEvidence>();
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
                    resolved.Rubrics, clients, judgeProfile, budget, budget.Token);
                calibration = await judge.CalibrateAsync(resolved.Pack, budget.Token);
            }
            foreach (var revision in resolved.Revisions)
            {
                var outcome = await RunCellAsync(resolved, revision, budget, judge, calibration, cells, disconnected, clients, dispatch);
                if (outcome != "complete")
                    status = outcome;
                if (budget.StopReason is not null || status is not ("complete" or "partial"))
                    break;
            }
        }
        catch (Exception ex) when (IsBudgetStop(ex, budget, disconnected))
        {
            status = budget.StopReason!;
        }
        finally
        {
            judgeLease?.Dispose();
        }
        disconnected.ThrowIfCancellationRequested();
        var shared = JudgeCharge(resolved, judgeProfile, judge, budget, cells);
        while (cells.Count < resolved.Revisions.Count)
            cells.Add(new([], 0, 0, Started: false));
        return new(SourceRevision, resolved.Plan.PackDigest, resolved.Plan.TrialsPerCase, budget.StopReason ?? status,
            clock.GetElapsedTime(start), budget.Attempts, cells, shared);
    }

    private EvaluationBudget? TryStartBudget(
        EvaluationPreviewService.Approved approved,
        OperationalEvaluationDispatch? dispatch,
        CancellationToken disconnected,
        CancellationToken cooperative
    )
    {
        try
        {
            return approved.StartBudget(clock, dispatch is null ? disconnected : cooperative, cooperative);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private static bool IsBudgetStop(Exception error, EvaluationBudget budget, CancellationToken disconnected) =>
        !disconnected.IsCancellationRequested && budget.StopReason is not null
        && error is OperationCanceledException or TimeoutException or InvalidOperationException or HttpRequestException;

    private static EvaluationReportBuilder.Charge? JudgeCharge(EvaluationComparisonPlanner.Resolution resolved,
        EvaluationComparisonOptions.Profile? profile, EvaluationJudge? judge, EvaluationBudget budget,
        List<EvaluationReportBuilder.CellEvidence> cells)
    {
        if (profile is null)
            return null;
        var label = "judge";
        while (resolved.Plan.Conditions.Any(c => c.Revision == label))
            label += "-shared";
        return new(label, profile.Type.ToString(), budget.ReservedSpend - cells.Sum(c => c.Cost),
            profile.PricingRevision, judge?.Tokens?.Input, judge?.Tokens?.Output);
    }

    private static IEnumerable<(EvaluationCase Case, int Repetition)> PlannedTrials(EvaluationComparisonPlanner.Resolution resolved)
    {
        foreach (var item in resolved.Pack.Cases)
            for (var i = 1; i <= resolved.Plan.TrialsPerCase; i++)
                yield return (item, i);
    }

    private async Task<string> RunCellAsync(EvaluationComparisonPlanner.Resolution resolved,
        EvaluationComparisonPlanner.Revision revision, EvaluationBudget budget, EvaluationJudge? judge,
        IReadOnlyDictionary<EvaluationCheck.Rubric, string?>? calibration,
        List<EvaluationReportBuilder.CellEvidence> cells, CancellationToken disconnected, EvaluationAgentFactory clients,
        OperationalEvaluationDispatch? dispatch)
    {
        var start = clock.GetTimestamp();
        var trials = new List<EvaluationTrial>();
        var cost = 0m;
        var status = "complete";
        try
        {
            foreach (var (item, repetition) in PlannedTrials(resolved))
            {
                disconnected.ThrowIfCancellationRequested();
                if (!budget.CanStart(revision.ChatProfile?.MaximumCost ?? 0))
                    return status;
                if (resolved.Replay is { } replay)
                {
                    trials.Add(await replay.RunAsync(revision.Definition.Version, item, repetition, budget,
                        dispatch ?? throw new InvalidOperationException("Replay requires a connected claim.")));
                    continue;
                }
                var before = budget.ReservedSpend;
                EvaluationTrial trial;
                try
                {
                    trial = await runner.RunAsync(revision.Definition, item, repetition, revision.Bindings,
                        TimeSpan.FromSeconds(resolved.Plan.MaximumElapsedSeconds), budget.Token,
                        comparisonFactory: clients, profile: revision.Profile, budget: budget);
                }
                finally
                {
                    cost += budget.ReservedSpend - before;
                }
                var graded = await EvaluationTrialRunner.GradeAsync(item, trial, judge, calibration, disconnected, budget);
                trials.Add(graded);
                if (trial.Status is "unsupported" or "unavailable" or "timed-out" or "budget-limited" or "cancelled")
                    return trial.Status;
                if (graded.Status == "incomplete")
                    status = "partial";
            }
            return status;
        }
        finally
        {
            cells.Add(new(trials, cost, (long)clock.GetElapsedTime(start).TotalMilliseconds));
        }
    }
}
