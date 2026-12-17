using Frontier.Platform.Resilience;
using Frontier.Platform.Workflow.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Frontier.Platform.Workflow.Orchestration.Tests;

/// <summary>
/// The engine registers its own internals so none of them has to be public merely to be
/// constructed from outside. These tests pin that: what the consumer must supply is the ports,
/// and nothing else.
/// </summary>
public sealed class OrchestrationServiceCollectionExtensionsTests
{
    private static IConfiguration Configuration() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{OrchestrationOptions.ArtifactName}:SandboxMode"] = "false",
        }).Build();

    [Fact]
    public void AddFrontierWorkflowOrchestration_NullServices_Throws() =>
        Assert.Throws<ArgumentNullException>(() =>
            OrchestrationServiceCollectionExtensions.AddFrontierWorkflowOrchestration(null!, Configuration()));

    [Fact]
    public void AddFrontierWorkflowOrchestration_NullConfiguration_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddFrontierWorkflowOrchestration(null!));

    [Fact]
    public void AddFrontierWorkflowOrchestration_RegistersTheInterpretersOwnParts()
    {
        var services = new ServiceCollection().AddFrontierWorkflowOrchestration(Configuration());

        var registered = services.Select(d => d.ServiceType).ToHashSet();

        Assert.Contains(typeof(GraphOrchestrator), registered);
        Assert.Contains(typeof(DispatcherOrchestrator), registered);
        Assert.Contains(typeof(AgentTaskActivity), registered);
        Assert.Contains(typeof(ConsolidateAuditActivity), registered);
        Assert.Contains(typeof(PinMappingsActivity), registered);
        Assert.Contains(typeof(IAuditConsolidator), registered);
        Assert.Contains(typeof(IAgentTaskActivityPipeline), registered);
        Assert.Contains(typeof(IContractTypeRegistry), registered);
    }

    /// <summary>S13.247: <see cref="DispatcherOrchestrator"/> now takes <see cref="IResiliencePolicyProvider"/>, and resolves from the two registrations a host already makes.</summary>
    [Fact]
    public void AddFrontierWorkflowOrchestration_WithResilience_ResolvesTheDispatcherOrchestrator()
    {
        using var provider = new ServiceCollection()
            .AddFrontierResilience()
            .AddFrontierWorkflowOrchestration(Configuration())
            .BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<DispatcherOrchestrator>());
    }

    [Fact]
    public void AddFrontierWorkflowOrchestration_RegistersNoPortImplementation()
    {
        // The engine must never quietly supply a default for something that names a vendor or a
        // deployment fact — a default here would mean a misconfigured deployment silently runs
        // with the wrong adapter instead of failing to start.
        var services = new ServiceCollection().AddFrontierWorkflowOrchestration(Configuration());

        var registered = services.Select(d => d.ServiceType).ToHashSet();

        Assert.DoesNotContain(typeof(IAgentInvoker), registered);
        Assert.DoesNotContain(typeof(IInstructionsResolver), registered);
        Assert.DoesNotContain(typeof(IMcpToolCatalog), registered);
        Assert.DoesNotContain(typeof(IMcpEndpointResolver), registered);
        Assert.DoesNotContain(typeof(IMcpWriteClassifier), registered);
        Assert.DoesNotContain(typeof(IExecutionSnapshotReader), registered);
        Assert.DoesNotContain(typeof(IEntryPayloadBuilder), registered);
        Assert.DoesNotContain(typeof(IContractTypeSet), registered);
        Assert.DoesNotContain(typeof(IHostBuildStamp), registered);   // S13.182: a platform default stamped the platform's build, not the worker's
    }

    /// <summary>S13.245: <see cref="EscalateApprovalActivity"/> stamps the escalation time, so the engine supplies the system clock when the host has none.</summary>
    [Fact]
    public void AddFrontierWorkflowOrchestration_NoTimeProvider_RegistersTheSystemClock()
    {
        using var provider = new ServiceCollection().AddFrontierWorkflowOrchestration(Configuration()).BuildServiceProvider();

        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AddFrontierWorkflowOrchestration_HostsTimeProvider_IsKept()
    {
        var hosts = new HostClock();
        using var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(hosts)
            .AddFrontierWorkflowOrchestration(Configuration())
            .BuildServiceProvider();

        Assert.Same(hosts, provider.GetRequiredService<TimeProvider>());
    }

    /// <summary>S13.245: the escalation activity resolves from the store, the route port and the clock.</summary>
    [Fact]
    public void AddFrontierWorkflowOrchestration_WithTheHitlPorts_ResolvesTheEscalationActivity()
    {
        using var provider = new ServiceCollection()
            .AddSingleton<Frontier.Platform.Hitl.IApprovalStore>(new FakeApprovalStore())
            .AddSingleton<Frontier.Platform.Hitl.IEscalationRouteResolver>(new NoRoute())
            .AddFrontierWorkflowOrchestration(Configuration())
            .BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<EscalateApprovalActivity>());
    }

    [Fact]
    public void AddFrontierWorkflowOrchestration_BindsOrchestrationOptions()
    {
        var provider = new ServiceCollection()
            .AddFrontierWorkflowOrchestration(Configuration())
            .BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<OrchestrationOptions>>().Value);
    }

    /// <summary>A host's own clock, recognisable by identity.</summary>
    private sealed class HostClock : TimeProvider;

    /// <summary>A route port answering no route.</summary>
    private sealed class NoRoute : Frontier.Platform.Hitl.IEscalationRouteResolver
    {
        public Task<IReadOnlyList<string>> ResolveAsync(Frontier.Platform.Hitl.ApprovalRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }
}
