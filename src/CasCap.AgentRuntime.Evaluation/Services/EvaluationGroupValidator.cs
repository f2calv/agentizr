using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Validates group definitions and resolves case-wide check identities before inference.</summary>
public static class EvaluationGroupValidator
{
    /// <summary>Returns a redacted validation failure, or null for an unambiguous selection.</summary>
    public static string? Validate(IReadOnlyList<EvaluationBehaviorGroup> groups, EvaluationPack pack)
    {
        var checks = pack.Cases.SelectMany(c => c.Turns.SelectMany(t => t.Checks.Select(k => (c.Id, k.Id))))
            .ToLookup(key => key);
        return Validate(groups, member => checks[(member.CaseId, member.CheckId)].Count() == 1);
    }

    /// <summary>Shares rule validation between pack resolution and offline report projection.</summary>
    internal static string? Validate(IReadOnlyList<EvaluationBehaviorGroup> groups, Func<EvaluationGroupMember, bool> resolves)
    {
        const int limit = EvaluationPackValidator.MaximumItems;
        if (groups is null || groups.Count > limit)
            return "Expected at most 50 groups.";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in groups)
        {
            if (g is null || string.IsNullOrWhiteSpace(g.Id) || g.Id.Length > 100 || !ids.Add(g.Id)
                || string.IsNullOrWhiteSpace(g.Name) || g.Name.Length > 200 || !names.Add(g.Name))
                return "Invalid or duplicate group identity.";
            if (g.Rule is not ({ ZeroTolerance: true, MinimumPassRate: null }
                or { ZeroTolerance: null, MinimumPassRate: >= 0 and <= 1 }))
                return "Expected one acceptance rule per group.";
            if (g.Members is not { Count: >= 1 and <= limit })
                return "Expected 1 to 50 members per group.";
            if (!ValidMembers(g.Members, resolves))
                return "Duplicate case or unresolved group check.";
        }
        return null;
    }

    private static bool ValidMembers(IReadOnlyList<EvaluationGroupMember> members, Func<EvaluationGroupMember, bool> resolves)
    {
        var cases = new HashSet<string>(StringComparer.Ordinal);
        return members.All(member => member is not null && !string.IsNullOrWhiteSpace(member.CaseId)
            && !string.IsNullOrWhiteSpace(member.CheckId) && cases.Add(member.CaseId) && resolves(member));
    }
}
