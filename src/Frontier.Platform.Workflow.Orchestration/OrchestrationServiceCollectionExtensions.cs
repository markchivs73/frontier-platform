using Frontier.Platform.Serialization;
using Frontier.Platform.Workflow.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frontier.Platform.Workflow.Orchestration;

/// <summary>
/// DI registration for the interpreter. The engine registers its **own** internals — the
/// orchestrators, the activity shells, the pipelines and the consolidator — so none of them has
/// to be public merely to be constructed from outside. What the consumer supplies is the ports.
/// </summary>
public static class OrchestrationServiceCollectionExtensions
{
    /// <summary>
    /// Registers the interpreter: <see cref="GraphOrchestrator"/>, <see cref="DispatcherOrchestrator"/>,
    /// the activity shells, the agent and tool pipelines, contract resolution and audit
    /// consolidation, plus the <see cref="OrchestrationOptions"/> binding.
    ///
    /// <para>The consumer's composition root must additionally register: the governance
    /// libraries this composes (<c>AddFrontierContextAssembly</c>, <c>AddFrontierModelRoleConfig</c>,
    /// <c>AddFrontierGuardrails</c>, <c>AddFrontierAudit</c>, <c>AddFrontierHitl</c>,
    /// <c>AddFrontierResilience</c>, <c>AddFrontierContracts</c>), and an implementation of every port the engine cannot
    /// supply for itself — <see cref="IAgentInvoker"/>, <see cref="IInstructionsResolver"/>,
    /// <see cref="IMcpToolCatalog"/>, <see cref="IMcpEndpointResolver"/>,
    /// <see cref="IMcpWriteClassifier"/>, <see cref="IExecutionSnapshotReader"/>,
    /// <see cref="IEntryPayloadBuilder"/>, <see cref="IHostBuildStamp"/> and <see cref="IContractTypeSet"/>. Each of those names
    /// a vendor or a deployment fact; the engine asks and does not decide. The same is true of
    /// <see cref="IDynamicContextContentProducer"/> and <see cref="IDispatcherVersionResolver"/>:
    /// their activities are registered here, the ports behind them deliberately are not.</para>
    ///
    /// <para>An activity needs <b>two</b> registrations to work: this one, and an entry in the
    /// consumer's DTF task registry. Missing either resolves cleanly and fails only at runtime —
    /// the <see cref="RefreshDynamicContextActivity"/> lesson (S10.4). The dispatcher's two ports are the exception:
    /// since consumer S13.146 a boot check (<c>DispatcherPorts</c>) fails startup unless both
    /// <see cref="IDispatcherVersionResolver"/> and <see cref="IDispatcherGenerationSettingsResolver"/> are registered.</para>
    /// </summary>
    public static IServiceCollection AddFrontierWorkflowOrchestration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<OrchestrationOptions>()
            .Bind(configuration.GetSection(OrchestrationOptions.ArtifactName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // TryAdd so a consumer that already registered a TimeProvider keeps theirs (EscalateApprovalActivity stamps its time).
        services.TryAddSingleton(TimeProvider.System);

        return services
            .AddTransient<GraphOrchestrator>()
            .AddTransient<DispatcherOrchestrator>()
            .AddTransient<AgentTaskActivity>()
            .AddTransient<AssembleContextActivity>()
            .AddTransient<ConsolidateAuditActivity>()
            .AddTransient<RequestApprovalActivity>()
            .AddTransient<EscalateApprovalActivity>()
            .AddTransient<InvokeMcpToolActivity>()
            .AddTransient<RefreshDynamicContextActivity>()
            .AddTransient<ResolveDispatcherVersionActivity>()
            .AddTransient<PinMappingsActivity>()
            .AddSingleton<IStartupCheck, DispatcherPortsCheck>()
            .AddSingleton<IAuditConsolidator, AuditConsolidator>()
            .AddTransient<IAgentTaskActivityPipeline, AgentTaskActivityPipeline>()
            .AddTransient<IMcpToolInvocationPipeline, McpToolInvocationPipeline>()
            .AddSingleton<AgentInvocationDispatcher>()
            .AddSingleton<IContractTypeRegistry, ContractTypeRegistry>()
            .AddSingleton<IContextContentComposer, ContextContentComposer>();
    }
}
