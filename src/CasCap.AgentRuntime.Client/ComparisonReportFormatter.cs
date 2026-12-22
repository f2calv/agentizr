using System.Globalization;
using System.Net;
using System.Text;

namespace CasCap.AgentRuntime.Client;

/// <summary>Formats the server's verdicts without regrading or writing files.</summary>
public static class ComparisonReportFormatter
{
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
        text.AppendLine().AppendLine("## Behaviour summaries").AppendLine();
        Row("Revision", "Provider", "Case", "Turn", "Check", "Importance", "Threshold", "Verdict", "Pass/planned",
            "Fail", "Incomplete", "Unrun", "Violations", "Unresolved", "Observed rate", "Wilson 95%");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var s in report.Summaries)
            Row(s.Revision, s.Provider, s.CaseId, s.TurnIndex, s.CheckId, s.Importance, s.MinimumPassRate, s.Verdict,
                $"{s.Passed}/{s.Trials}", s.Failed, s.Incomplete, s.Unrun, s.MandatoryViolations, s.Unresolved, s.ObservedPassRate,
                s.Wilson95 is { } ci ? FormattableString.Invariant($"{ci.Lower} to {ci.Upper}") : null);
        text.AppendLine().AppendLine("## Usage and cost").AppendLine();
        Row("Revision", "Provider", "Input", "Output", "Estimate", "Currency", "Pricing");
        text.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var u in report.UsageAndCost)
            Row(u.Revision, u.Provider, u.InputTokens, u.OutputTokens, u.EstimatedCost, u.Currency, u.PricingRevision);
        return text.AppendLine().AppendLine("Unknown is not zero. Estimates are conservative reservations, not invoices. Intervals exclude missing evidence. Unmatched pairs cannot establish improvement.").ToString();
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
