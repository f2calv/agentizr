using System.Globalization;
using System.Net;
using System.Text;

namespace CasCap.AgentRuntime.Client;

/// <summary>Formats the server's verdicts without regrading or writing files.</summary>
public static class ComparisonReportFormatter
{
    /// <summary>Renders the selected factor and each cell's evidence without repeating reference charges.</summary>
    public static string ToMarkdown(ExperimentReport report)
    {
        var text = new StringBuilder();
        void Row(params object?[] values) => text.AppendLine($"| {string.Join(" | ", values.Select(Cell))} |");
        text.AppendLine($"# Experiment v{report.ReportVersion}: {Cell(report.Status)}").AppendLine();
        text.AppendLine($"Source: {Cell(report.SourceRevision)}. Pack: {Cell(report.PackId)} ({Cell(report.PackRevision)}), {Cell(report.PackDigest)}. Elapsed: {report.ElapsedMilliseconds} ms.");
        text.AppendLine($"Factor: {Cell(report.Factor.Kind)} {Cell(report.Factor.Target ?? "")}.");
        text.AppendLine().AppendLine("## Conditions").AppendLine();
        Row("Cell", "Trials", "ms", "Revision", "Provider", "Model", "Version", "Profile", "Tools", "Settings", "Modality", "Grader", "Rubrics");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var cell in report.Cells)
        {
            var c = cell.Conditions;
            Row(cell.Id, cell.PlannedTrials, cell.ElapsedMilliseconds, c.Revision, c.Provider, c.Model, c.ModelRevision,
                c.CommonProfile, c.ToolSurfaceDigest, c.SettingsDigest, c.Modality, c.GraderRevision, string.Join(", ", c.RubricRevisions));
        }
        text.AppendLine().AppendLine("## Output tokens").AppendLine();
        Row("Cell", "Effective limit", "Profile ceiling");
        text.AppendLine("|---|---|---|");
        foreach (var cell in report.Cells)
            Row(cell.Id, cell.EffectiveOutputTokens, cell.ProfileOutputTokenLimit);
        text.AppendLine().AppendLine("## Pair counts").AppendLine();
        Row("Alternative", "Matched", "Unmatched", "Inconclusive within matched", "Fixes", "Regressions", "Unchanged");
        text.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var counts in report.PairCounts)
            Row(counts.AlternativeId, counts.Matched, counts.Unmatched, counts.Inconclusive,
                counts.Fixes, counts.Regressions, counts.Unchanged);
        text.AppendLine().AppendLine("## Pairs").AppendLine();
        Row("Alternative", "Case", "Trial", "Reference", "ms", "Candidate", "ms", "Matched", "Change", "Differences");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var p in report.Pairs)
            Row(p.AlternativeId, p.CaseId, p.Repetition, p.Baseline.Status, p.Baseline.ElapsedMilliseconds,
                p.Candidate.Status, p.Candidate.ElapsedMilliseconds, p.Matched, p.Classification, string.Join(", ", p.ConditionDifferences));
        ExperimentEvidence(text, report);
        foreach (var cell in report.Cells)
            Summaries(text, cell.CheckSummaries, $"Behaviour summaries: {Cell(cell.Id)}");
        text.AppendLine().AppendLine(report.IntervalNote);
        text.AppendLine().AppendLine("## Group rules").AppendLine();
        Row("Group", "Minimum rate or rule", "Case", "Check");
        text.AppendLine("|---|---|---|---|");
        foreach (var group in report.Groups)
            foreach (var member in group.Members)
                Row(group.Id, group.Rule.ZeroTolerance == true ? "zero tolerance" : group.Rule.MinimumPassRate,
                    member.CaseId, member.CheckId);
        text.AppendLine().AppendLine("## Groups").AppendLine();
        Row("Cell", "Group", "Pass/planned", "Fail", "Unresolved", "Verdict");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var g in report.GroupResults)
            Row(g.CellId, g.GroupId, $"{g.Passed}/{g.Planned}", g.Failed, g.Unresolved, g.Verdict);
        text.AppendLine().AppendLine("## Usage and cost").AppendLine();
        Row("Cell", "Revision", "Provider", "Input", "Output", "Estimate", "Currency", "Pricing");
        text.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var charge in report.UsageAndCost)
        {
            var u = charge.Usage;
            Row(charge.CellId ?? "Shared judge", u.Revision, u.Provider, u.InputTokens, u.OutputTokens, u.EstimatedCost, u.Currency, u.PricingRevision);
        }
        var total = report.Totals;
        Row("Total", "", "", total.InputTokens, total.OutputTokens, total.EstimatedCost, total.Currency, "");
        return text.AppendLine().AppendLine($"Requests: {total.Requests}. Unknown is not zero. Estimates are reservations. Intervals exclude missing evidence; unmatched pairs cannot establish improvement.").ToString();
    }

    /// <summary>Renders one portable, escaped Markdown report from the same object used for JSON.</summary>
    public static string ToMarkdown(ComparisonReport report)
    {
        var text = new StringBuilder();
        void Row(params object?[] values) =>
            text.AppendLine($"| {string.Join(" | ", values.Select(Cell))} |");
        text.AppendLine($"# Comparison v{report.ReportVersion}: {Cell(report.Status)}").AppendLine();
        text.AppendLine($"Source: {Cell(report.SourceRevision)}. Pack: {Cell(report.PackId)} ({Cell(report.PackRevision)}), {Cell(report.PackDigest)}. Elapsed: {report.ElapsedMilliseconds} ms.");
        text.AppendLine().AppendLine("## Conditions").AppendLine();
        Row("Revision", "Provider", "Model", "Version", "Profile", "Tools", "Settings", "Modality", "Grader", "Rubrics");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var c in report.Conditions)
            Row(c.Revision, c.Provider, c.Model, c.ModelRevision, c.CommonProfile, c.ToolSurfaceDigest, c.SettingsDigest,
                c.Modality, c.GraderRevision, string.Join(", ", c.RubricRevisions));
        text.AppendLine().AppendLine("## Pairs").AppendLine();
        text.AppendLine($"Matched: {report.MatchedPairs}. Unmatched: {report.UnmatchedPairs}.").AppendLine();
        Row("Case", "Trial", report.BaselineVersion, "ms", report.CandidateVersion, "ms", "Matched", "Change", "Differences");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var p in report.Pairs)
            Row(p.CaseId, p.Repetition, p.Baseline.Status, p.Baseline.ElapsedMilliseconds, p.Candidate.Status,
                p.Candidate.ElapsedMilliseconds, p.Matched, p.Classification, string.Join(", ", p.ConditionDifferences));
        text.AppendLine().AppendLine("## Evidence").AppendLine();
        Row("Case", "Trial", "Revision", "Turn", "Check", "Mandatory", "Verdict", "Reason");
        text.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var p in report.Pairs)
            foreach (var (revision, trial) in new[] { (report.BaselineVersion, p.Baseline), (report.CandidateVersion, p.Candidate) })
                foreach (var check in trial.Checks)
                    Row(p.CaseId, p.Repetition, revision, check.TurnIndex, check.CheckId, check.Mandatory, check.Verdict, check.Reason);
        Summaries(text, report.Summaries, "Behaviour summaries");
        text.AppendLine().AppendLine("## Usage and cost").AppendLine();
        Row("Revision", "Provider", "Input", "Output", "Estimate", "Currency", "Pricing");
        text.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var u in report.UsageAndCost)
            Row(u.Revision, u.Provider, u.InputTokens, u.OutputTokens, u.EstimatedCost, u.Currency, u.PricingRevision);
        return text.AppendLine().AppendLine("Unknown is not zero. Estimates are conservative reservations, not invoices. Intervals exclude missing evidence. Unmatched pairs cannot establish improvement.").ToString();
    }

    private static void ExperimentEvidence(StringBuilder text, ExperimentReport report)
    {
        void Row(params object?[] values) => text.AppendLine($"| {string.Join(" | ", values.Select(Cell))} |");
        text.AppendLine().AppendLine("## Evidence").AppendLine();
        Row("Case", "Trial", "Cell", "Turn", "Check", "Mandatory", "Verdict", "Reason");
        text.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var p in report.Pairs)
        {
            if (p.AlternativeId == report.Cells[1].Id)
                foreach (var check in p.Baseline.Checks)
                    Row(p.CaseId, p.Repetition, report.Cells[0].Id, check.TurnIndex, check.CheckId, check.Mandatory, check.Verdict, check.Reason);
            foreach (var check in p.Candidate.Checks)
                Row(p.CaseId, p.Repetition, p.AlternativeId, check.TurnIndex, check.CheckId, check.Mandatory, check.Verdict, check.Reason);
        }
    }

    private static void Summaries(StringBuilder text, IReadOnlyList<ComparisonReport.Summary> summaries, string title)
    {
        void Row(params object?[] values) => text.AppendLine($"| {string.Join(" | ", values.Select(Cell))} |");
        text.AppendLine().AppendLine($"## {title}").AppendLine();
        Row("Revision", "Provider", "Case", "Turn", "Check", "Importance", "Threshold", "Verdict", "Pass/planned",
            "Fail", "Incomplete", "Unrun", "Violations", "Unresolved", "Observed rate", "Wilson 95%");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var s in summaries)
            Row(s.Revision, s.Provider, s.CaseId, s.TurnIndex, s.CheckId, s.Importance, s.MinimumPassRate, s.Verdict,
                $"{s.Passed}/{s.Trials}", s.Failed, s.Incomplete, s.Unrun, s.MandatoryViolations, s.Unresolved, s.ObservedPassRate,
                s.Wilson95 is { } ci ? FormattableString.Invariant($"{ci.Lower} to {ci.Upper}") : null);
    }

    private static string Cell(object? value)
    {
        var raw = Convert.ToString(value ?? "unknown", CultureInfo.InvariantCulture)!;
        var encoded = new StringBuilder();
        foreach (var c in raw)
            if (c is '\\' or '|' or '`' or '[' or ']' or '*' or '_' or '~' or '!')
                encoded.Append(CultureInfo.InvariantCulture, $"&#{(int)c};");
            else if (char.IsControl(c))
                encoded.Append(' ');
            else
                encoded.Append(WebUtility.HtmlEncode(c.ToString()));
        return encoded.ToString();
    }
}
