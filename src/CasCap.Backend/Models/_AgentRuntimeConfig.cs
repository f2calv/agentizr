namespace CasCap.Models;

/// <summary>Configuration-backed bootstrap definitions for the multi-tenant agent runtime.</summary>
public sealed record AgentRuntimeConfig : IAppConfig, IValidatableObject
{
    /// <inheritdoc/>
    public static string ConfigurationSectionName => $"{nameof(CasCap)}:{nameof(AgentRuntimeConfig)}";

    /// <summary>Gets the tenant used until authenticated request claims become the tenant authority.</summary>
    [Required, MinLength(1)]
    public string DefaultTenantId { get; init; } = "default";

    /// <summary>Gets tenant definitions keyed by stable tenant identifier.</summary>
    public Dictionary<string, TenantAgentConfig> Tenants { get; init; } = [];

    /// <summary>Gets the Redis payload cache expiry in hours.</summary>
    /// <remarks>Does not expire durable PostgreSQL state or conversation history. Defaults to seven days.</remarks>
    [Range(1, 24 * 365)]
    public int StateSlidingExpirationHours { get; init; } = 24 * 7;

    /// <summary>Gets the immutable definition cache duration in minutes, measured from population.</summary>
    /// <remarks>Reads do not extend it. Used by <see cref="CasCap.Services.CachedAgentDefinitionStore"/>.</remarks>
    [Range(1, 24 * 60)]
    public int DefinitionCacheExpirationMinutes { get; init; } = 60;

    /// <summary>Gets the maximum active-definition pointer cache age; zero disables pointer caching.</summary>
    [Range(0, 60)]
    public int ActiveDefinitionCacheSeconds { get; init; } = 5;

    /// <summary>Gets whether full debugging conversation and tool history is retained in PostgreSQL.</summary>
    /// <remarks>Off by default. Content may belong to other people; retention cleanup is not yet implemented.</remarks>
    public bool ConversationHistoryEnabled { get; init; }

    /// <summary>Gets the active key identifier for new protected session writes.</summary>
    [MinLength(1)]
    public string? InstructionBindingKeyId { get; init; }

    /// <summary>Gets the server-only Base64 HMAC keys, including retained verification keys.</summary>
    public Dictionary<string, string> InstructionBindingKeys { get; init; } = [with(comparer: StringComparer.Ordinal)];

    /// <summary>
    /// Gets the maximum tool invocations, including delegations, across one run and all of its sub-agents.
    /// Further calls are refused with an error result so the model answers with what it has.
    /// </summary>
    [Range(1, 1_000)]
    public int MaximumToolInvocationsPerRun { get; init; } = 50;

    /// <summary>Gets the maximum concurrent realtime voice calls one runtime instance controls.</summary>
    /// <remarks>Each call holds a provider control connection in this instance until it ends.</remarks>
    [Range(1, 100)]
    public int MaximumRealtimeCallsPerInstance { get; init; } = 4;

    /// <summary>Gets optional token prices keyed by realtime deployment name, used to estimate call cost for debugging.</summary>
    public Dictionary<string, RealtimeTokenPricing> RealtimePricing { get; init; } = [with(comparer: StringComparer.Ordinal)];

    /// <summary>Gets session compaction policies keyed by provider name, shared by every tenant.</summary>
    /// <remarks>
    /// A tenant entry in <see cref="TenantAgentConfig.SessionCompaction"/> replaces the entry here; a
    /// provider with neither uses the <see cref="SessionCompactionConfig"/> defaults.
    /// </remarks>
    public Dictionary<string, SessionCompactionConfig> SessionCompaction { get; init; } = [];

    /// <summary>Resolves the session compaction policy for one tenant's provider.</summary>
    public SessionCompactionConfig GetSessionCompaction(string tenantId, string providerName) =>
        Tenants.TryGetValue(tenantId, out var tenant)
            && tenant.SessionCompaction.TryGetValue(providerName, out var tenantPolicy)
                ? tenantPolicy
                : SessionCompaction.GetValueOrDefault(providerName) ?? new SessionCompactionConfig();

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if ((InstructionBindingKeyId is not null || InstructionBindingKeys.Count > 0)
            && (string.IsNullOrWhiteSpace(InstructionBindingKeyId) || !InstructionBindingKeys.ContainsKey(InstructionBindingKeyId)
                || InstructionBindingKeys.Any(pair => string.IsNullOrWhiteSpace(pair.Key)
                    || !Convert.TryFromBase64String(pair.Value, new byte[32], out var length) || length != 32)))
            yield return new ValidationResult("Configure an active instruction binding key ID and Base64-encoded 32-byte keys.");

        var policies = SessionCompaction.Select(entry => ($"{nameof(SessionCompaction)}:{entry.Key}", entry.Value))
            .Concat(Tenants.SelectMany(tenant => tenant.Value.SessionCompaction.Select(entry =>
                ($"{nameof(Tenants)}:{tenant.Key}:{nameof(TenantAgentConfig.SessionCompaction)}:{entry.Key}", entry.Value))));
        foreach (var (path, policy) in policies)
        {
            var results = new List<ValidationResult>();
            if (Validator.TryValidateObject(policy, new ValidationContext(policy), results, validateAllProperties: true))
                continue;
            foreach (var result in results)
                yield return new ValidationResult($"{path}: {result.ErrorMessage}", [path]);
        }
        foreach (var (tenantId, tenant) in Tenants)
        {
            var names = tenant.PublicAgentNames;
            if (names.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count
                || names.Any(pair => !ValidName(pair.Key) || !ValidName(pair.Value)
                    || names.Keys.Contains(pair.Value, StringComparer.OrdinalIgnoreCase)
                    || tenant.Agents.Keys.Contains(pair.Value, StringComparer.OrdinalIgnoreCase)))
                yield return new ValidationResult("Public agent names must be unique route segments distinct from storage names.");

            static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 200
                && name == name.Trim() && name is not ("." or "..") && !name.Any(char.IsControl)
                && name.IndexOfAny(['/', '\\', '?', '#', '%']) < 0;

            foreach (var (agentName, realtime) in tenant.Realtime)
            {
                var path = $"{nameof(Tenants)}:{tenantId}:{nameof(TenantAgentConfig.Realtime)}:{agentName}";
                var results = new List<ValidationResult>();
                if (Validator.TryValidateObject(realtime, new ValidationContext(realtime), results, validateAllProperties: true))
                    continue;
                foreach (var result in results)
                    yield return new ValidationResult($"{path}: {result.ErrorMessage}", [path]);
            }
        }
        foreach (var (deployment, pricing) in RealtimePricing)
        {
            var path = $"{nameof(RealtimePricing)}:{deployment}";
            var results = new List<ValidationResult>();
            if (Validator.TryValidateObject(pricing, new ValidationContext(pricing), results, validateAllProperties: true))
                continue;
            foreach (var result in results)
                yield return new ValidationResult($"{path}: {result.ErrorMessage}", [path]);
        }
    }
}

/// <summary>Versioned provider and agent definitions for one tenant.</summary>
public sealed record TenantAgentConfig
{
    /// <summary>Gets the tenant time-zone identifier used by built-in date/time tools.</summary>
    [Required, MinLength(1)]
    public string TimeZoneId { get; init; } = "UTC";

    /// <summary>
    /// Gets whether every run's user message carries the tenant-local date and time, so agents do not
    /// have to call <c>get_current_datetime_state</c> to know what day it is.
    /// </summary>
    /// <remarks>
    /// On by default. The time travels with the message rather than the instructions, which keeps the
    /// instructions identical between runs for provider prompt caching and dates each stored turn.
    /// </remarks>
    public bool CurrentTimeContextEnabled { get; init; } = true;

    /// <summary>Gets the definition version used to invalidate built-agent caches.</summary>
    [Required, MinLength(1)]
    public string DefinitionVersion { get; init; } = "1";

    /// <summary>Gets providers keyed by stable provider name.</summary>
    public Dictionary<string, ProviderConfig> Providers { get; init; } = [];

    /// <summary>Gets session compaction policies keyed by provider name, replacing the runtime-wide entry.</summary>
    public Dictionary<string, SessionCompactionConfig> SessionCompaction { get; init; } = [];

    /// <summary>
    /// Gets provider names that authenticate with the runtime's own Microsoft Entra identity instead of
    /// an API key, for Azure OpenAI resources with key authentication disabled.
    /// </summary>
    /// <remarks>Defaults to none; each tenant opts in explicitly so no tenant borrows the identity by accident.</remarks>
    public HashSet<string> EntraIdProviders { get; init; } = [with(comparer: StringComparer.Ordinal)];

    /// <summary>
    /// Gets whether execution callers may read the effective instructions of this tenant's agents.
    /// </summary>
    /// <remarks>Off by default; definition reads otherwise require the separate definition-read scope.</remarks>
    public bool InstructionsDisclosureEnabled { get; init; }

    /// <summary>Gets agents keyed by stable agent name.</summary>
    public Dictionary<string, AgentConfig> Agents { get; init; } = [];

    /// <summary>Maps stable agent keys to public HTTP names without moving definitions or sessions.</summary>
    public Dictionary<string, string> PublicAgentNames { get; init; } = [];

    /// <summary>Gets agent names offered in tenant-scoped discovery; omitted agents remain accessible by name.</summary>
    public HashSet<string> DiscoverableAgents { get; init; } = [with(comparer: StringComparer.Ordinal)];

    /// <summary>Gets realtime voice call settings keyed by agent name, for agents that offer calls.</summary>
    public Dictionary<string, AgentRealtimeConfig> Realtime { get; init; } = [];

    /// <summary>Gets remote MCP credentials keyed by logical definition reference.</summary>
    public Dictionary<string, McpCredentialConfig> McpCredentials { get; init; } = [];
}

/// <summary>Secret-backed Authorization header components for one remote MCP endpoint.</summary>
public sealed record McpCredentialConfig : IValidatableObject
{
    /// <summary>Gets the Authorization scheme, such as Bearer or Basic.</summary>
    [Required, MinLength(1), MaxLength(50)]
    public required string Scheme { get; init; }

    /// <summary>Gets the secret Authorization parameter from the private configuration chain.</summary>
    /// <remarks>
    /// Optional for <c>Basic</c>: when omitted, the parameter is built from the runtime's shared
    /// <c>CasCap:ApiAuthConfig</c> username and password.
    /// </remarks>
    public string? Parameter { get; init; }

    /// <summary>Gets whether this credential uses the Basic scheme.</summary>
    public bool IsBasic => string.Equals(Scheme, "Basic", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsBasic && string.IsNullOrWhiteSpace(Parameter))
            yield return new ValidationResult(
                $"{nameof(Parameter)} is required unless {nameof(Scheme)} is Basic.",
                [nameof(Parameter)]);
    }
}
