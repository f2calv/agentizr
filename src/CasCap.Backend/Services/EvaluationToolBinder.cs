using CasCap.Common.Extensions;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Composes the runtime surface before any evaluation agent is created.</summary>
internal sealed class EvaluationToolBinder(
    IServiceProvider serviceProvider,
    IAgentDefinitionStore definitionStore,
    AgentRuntimeBuiltInTools builtInTools,
    IMcpCredentialStore mcpCredentialStore,
    ILogger<EvaluationToolBinder> logger)
{
    internal sealed record Binding(
        AIFunction Tool, ToolDisposition Disposition, bool Deferred = false, int? DiscoverySource = null, bool BuiltIn = false)
    {
        public bool ExecutesBuiltInRead => BuiltIn && Disposition == ToolDisposition.Delegation;
    }

    private static void ValidateSources(ToolSource[] sources, EvaluationPack.Manifest? manifest)
    {
        if (manifest is null && !sources.Any(s => s.Endpoint is not null))
            return;
        if (!EvaluationPackValidator.ValidManifest(manifest)
            || manifest!.Declarations.Any(d => d.SourceIndex > sources.Length || sources[d.SourceIndex - 1].Endpoint is null))
            throw new ArgumentException("Missing or invalid remote tool manifest.");
    }

    private static Binding[] SelectSnapshot(
        ToolSource source, int index, EvaluationPack.Manifest manifest, List<AITool> composed, ILogger logger)
    {
        if (source.CallerIdentityEnabled)
            throw new ArgumentException("A caller-qualified remote source is unavailable without a delegated identity.");
        var declared = manifest.Declarations.Where(d => d.SourceIndex == index)
            .ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
        if (declared.Count == 0)
            throw new ArgumentException("Missing remote source declarations.");
        var selected = CommonAgentExecutor.SelectRemoteTools(
            declared.Values.Select(d => new SnapshotFunction(d)), source, composed,
            tool => declared[tool.Name].ReadOnly == true, logger);
        return selected.Cast<AIFunction>().Select(tool => new Binding(tool,
            declared[tool.Name].ReadOnly == true ? ToolDisposition.Query : ToolDisposition.SideEffect,
            declared[tool.Name].Availability == "deferred")).ToArray();
    }

    private sealed class SnapshotFunction(EvaluationPack.Declaration declaration) : AIFunction
    {
        public override string Name => declaration.Name;
        public override string Description => declaration.Description;
        public override JsonElement JsonSchema => declaration.InputSchema;

        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An offline declaration cannot execute.");
    }

    internal async ValueTask<IReadOnlyList<Binding>> BindAsync(
        AgentDefinition definition,
        List<IAsyncDisposable> leases,
        CancellationToken cancellationToken,
        EvaluationPack? offlinePack = null,
        IReadOnlySet<int>? allowedDiscovery = null,
        bool legacy = false)
    {
        var sources = definition.Agent.Tools;
        var manifest = offlinePack?.ToolSurfaces?.GetValueOrDefault(definition.Version);
        if (offlinePack is not null)
            ValidateSources(sources, manifest);
        else if (!legacy && sources.Where((s, i) => s.Endpoint is not null && allowedDiscovery?.Contains(i + 1) != true).Any())
            throw new ArgumentException("Remote tool discovery was not authorized.");

        var tools = new List<AITool>();
        var bindings = new List<Binding>();
        void Add(IEnumerable<Binding> candidates, string source)
        {
            foreach (var binding in candidates)
            {
                if (!legacy && tools.Any(t => string.Equals(t.Name, binding.Tool.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("Ambiguous tool declaration.");
                CommonAgentExecutor.AddUniqueTools(tools, [binding.Tool], source, logger);
                if (tools.Count > bindings.Count)
                    bindings.Add(binding);
            }
        }

        if (definition.Agent.IncludeRuntimeContext)
        {
            var builtIns = await builtInTools.CreateAsync(definition, cancellationToken);
            Add(builtIns.OfType<AIFunction>().Select(t => new Binding(t,
                legacy ? ToolDisposition.Delegation : ToolDisposition.Query, BuiltIn: true)),
                "runtime built-ins");
        }
        for (var i = 0; i < sources.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = sources[i];
            if (source.Service is not null)
            {
                var local = AgentExtensions.CreateToolsForAgent(serviceProvider, definition.Agent with { Tools = [source] },
                    deferResolution: true, logger: logger);
                Add(local.OfType<AIFunction>().Select(t => new Binding(t, ToolDisposition.Query)), "service tools");
            }
            else if (source.Endpoint is not null)
            {
                if (offlinePack is not null)
                    Add(SelectSnapshot(source, i + 1, manifest!, tools, logger), "offline MCP tools");
                else
                {
                    var leaseCount = leases.Count;
                    var remote = await CommonAgentExecutor.CreateRemoteToolsAsync(
                        definition.Agent.Name, source, tools, mcpCredentialStore, leases, logger, cancellationToken);
                    if (!legacy && leases.Count == leaseCount)
                        throw new InvalidOperationException("Remote tool discovery did not establish a usable source.");
                    Add(remote.OfType<AIFunction>().Select(t => new Binding(t,
                        CommonAgentExecutor.IsReadOnlyRemoteTool(t) ? ToolDisposition.Query : ToolDisposition.SideEffect,
                        DiscoverySource: i + 1)), "remote MCP tools");
                }
            }
            else if (source.Agent is { } agentName)
            {
                var delegated = await definitionStore.GetAsync(agentName, cancellationToken)
                    ?? throw new InvalidOperationException($"Delegated agent '{agentName}' is not available to the current tenant.");
                var declaration = AIFunctionFactory.Create(
                    ([Description("The task or question to pass to this specialist agent.")] string task) => string.Empty,
                    new AIFunctionFactoryOptions
                    {
                        Name = $"invoke_{agentName.ToSnakeCase()}",
                        Description = delegated.Agent.Description,
                    });
                Add(AgentExtensions.FilterTools([declaration], source, logger).Cast<AIFunction>()
                    .Select(t => new Binding(t, ToolDisposition.Query)), "delegation");
            }
        }
        return bindings;
    }
}
