using Frontier.Platform.Abstractions;
using Frontier.Platform.Audit;
using Frontier.Platform.ContextAssembly;
using Frontier.Platform.Contracts;
using Frontier.Platform.EventPublishing;
using Frontier.Platform.Guardrails;
using Frontier.Platform.Hitl;
using Frontier.Platform.ModelRoleConfig;
using Frontier.Platform.Observability;
using Frontier.Platform.Resilience;
using Frontier.Platform.Serialization;
using Frontier.Platform.SmokeConsumer;
using Frontier.Platform.Workflow.Model;
using Frontier.Platform.Workflow.Compiler;
using Frontier.Platform.Workflow.Orchestration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Consumer smoke test. Compiles and runs against the packed .nupkg files rather than
// project references, so it catches the failures packing alone cannot: a dependency
// missing from a nuspec, a type that is internal but needed, or a registration extension
// that cannot be reached from outside the assembly.
//
// It deliberately does no I/O. Nothing here should need an emulator, a network or a key.

Console.WriteLine("Frontier.Platform consumer smoke test");
Console.WriteLine(new string('-', 38));

// 1. The kernel types are reachable, and the canonical profile actually works.
var engagementId = new EngagementId("eng-smoke-001");
var bytes = CanonicalProfile.SerializeCanonical(engagementId);
var hash = CanonicalProfile.Hash(engagementId);

Console.WriteLine($"  canonical bytes : {System.Text.Encoding.UTF8.GetString(bytes)}");
Console.WriteLine($"  canonical hash  : {hash}");

if (bytes.Length == 0 || string.IsNullOrWhiteSpace(hash))
{
    throw new InvalidOperationException("Canonical serialization produced no output.");
}

// Byte stability is the property everything else depends on — assert it survives packaging.
if (!CanonicalProfile.SerializeCanonical(new EngagementId("eng-smoke-001")).SequenceEqual(bytes))
{
    throw new InvalidOperationException("Canonical serialization is not byte-stable across calls.");
}

Console.WriteLine("  byte stability  : ok");

// 2. Every library's registration extension is reachable and runs. Configuration values are
//    syntactically valid placeholders; nothing connects to anything.
var configuration = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Cosmos:Endpoint"] = "https://localhost:8081",
        ["Cosmos:Database"] = "frontier-platform-smoke",
        ["Cosmos:Key"] = "c21vaGUtc21va2UtdGVzdC1wbGFjZWhvbGRlci1rZXktdmFsdWU=",
    })
    .Build();

var services = new ServiceCollection();
services.AddFrontierSerialization();
services.AddFrontierResilience();
services.AddFrontierGuardrails();
services.AddFrontierContextAssembly();
services.AddFrontierAudit(configuration);
services.AddFrontierHitl(configuration);
services.AddFrontierModelRoleConfig(configuration);
services.AddFrontierObservability(configuration);

Console.WriteLine($"  registrations   : {services.Count} services across 8 libraries");

if (services.Count == 0)
{
    throw new InvalidOperationException("No services were registered.");
}

// 3. The container builds. This is where a missing transitive dependency surfaces as a
//    TypeLoadException or FileNotFoundException rather than a quiet no-op.
using var provider = services.BuildServiceProvider();
var options = provider.GetRequiredService<System.Text.Json.JsonSerializerOptions>();

Console.WriteLine($"  resolved profile: {options.PropertyNamingPolicy?.GetType().Name ?? "default"}");

// 4. The workflow model has no registration extension — it is types only — so what needs
//    proving is different: that its canonical wire shape survives packaging, and that the
//    XML documentation ships *inside* the package. The second matters because the design
//    agent is handed these summaries as its schema descriptions, and a missing doc file is
//    silent: descriptions simply become empty.
var definition = new WorkflowDefinition
{
    WorkflowId = "wf-smoke",
    DefinitionVersion = 1,
    EngagementType = "smoke",
    Name = "Smoke",
    Nodes = [],
    Edges = [],
    DefinitionHash = "sha256:smoke",
    Mode = ExecutionMode.OneShot,
};

var definitionJson = System.Text.Encoding.UTF8.GetString(CanonicalProfile.SerializeCanonical(definition));
Console.WriteLine($"  workflow model  : {definitionJson}");

if (!definitionJson.Contains("\"workflow_id\"", StringComparison.Ordinal))
{
    throw new InvalidOperationException("Workflow model did not serialize to canonical snake_case wire names.");
}

var modelXml = Path.ChangeExtension(typeof(WorkflowDefinition).Assembly.Location, ".xml");

if (!File.Exists(modelXml))
{
    throw new InvalidOperationException(
        $"The workflow model's XML documentation is missing from the package ({modelXml}). "
        + "The design-language schema generator reads it for node and field descriptions, "
        + "and its absence is silent — descriptions become empty rather than failing.");
}

Console.WriteLine("  model xml docs  : shipped in package");
Console.WriteLine();
// 5. The interpreter is reachable and, more importantly, vendor-neutral: its assembly must
//    not drag a model provider or tool transport into a consumer's graph. Asserting the
//    absence is the point — a stray PackageReference would restore silently and only show up
//    as an unexpected dependency in someone else's build.
var engineRefs = typeof(GraphOrchestrator).Assembly.GetReferencedAssemblies()
    .Select(a => a.Name ?? string.Empty)
    .ToList();

var vendorRefs = engineRefs
    .Where(n => n.StartsWith("Anthropic", StringComparison.Ordinal)
             || n.StartsWith("Microsoft.Agents.AI", StringComparison.Ordinal)
             || n.StartsWith("ModelContextProtocol", StringComparison.Ordinal))
    .ToList();

if (vendorRefs.Count > 0)
{
    throw new InvalidOperationException(
        $"The interpreter must stay vendor-neutral, but references: {string.Join(", ", vendorRefs)}.");
}

Console.WriteLine($"  interpreter     : {engineRefs.Count} assembly refs, no vendor SDK");

// 6. The interpreter registers and *resolves* as a consumer wires it: engine internals from
//    AddFrontierWorkflowOrchestration, every port supplied from outside. This is the check that
//    would have caught the ports shipping internal — the package compiled and packed perfectly,
//    and only a consumer implementing IAgentInvoker could discover it could not.
var engineServices = new ServiceCollection();
engineServices.AddFrontierSerialization();
engineServices.AddFrontierResilience();
engineServices.AddFrontierGuardrails();
engineServices.AddFrontierContextAssembly();
engineServices.AddFrontierAudit(configuration);
engineServices.AddFrontierHitl(configuration);
engineServices.AddFrontierModelRoleConfig(configuration);
engineServices.AddFrontierWorkflowOrchestration(configuration);
// ADR-E27 D8: the engine validates every agent and MCP boundary with the one contract validator.
engineServices.AddFrontierContracts(configuration);
engineServices.AddSingleton<IAgentInvoker, SmokeAgentInvoker>();
engineServices.AddSingleton<IInstructionsResolver, SmokeInstructionsResolver>();
engineServices.AddSingleton<IMcpToolCatalog, SmokeToolCatalog>();
engineServices.AddSingleton<IMcpEndpointResolver, SmokeEndpointResolver>();
engineServices.AddSingleton<IMcpWriteClassifier, SmokeWriteClassifier>();
engineServices.AddSingleton<IExecutionSnapshotReader, SmokeSnapshotReader>();
engineServices.AddSingleton<IEntryPayloadBuilder, SmokeEntryPayloadBuilder>();
// S13.146: the dispatcher's two generation-boundary ports; the DispatcherPorts boot check refuses a host without them.
engineServices.AddSingleton<IDispatcherVersionResolver, SmokeVersionResolver>();
engineServices.AddSingleton<IDispatcherGenerationSettingsResolver, SmokeGenerationSettingsResolver>();
engineServices.AddSingleton<IContractTypeSet>(new ContractTypeSet([typeof(WorkflowDefinition)]));
// S13.182: the stamp names the worker's own build, so the consumer passes its entry assembly.
engineServices.AddSingleton(HostBuildStamp.FromAssembly(typeof(SmokeAgentInvoker).Assembly));

using var engineProvider = engineServices.BuildServiceProvider();
var orchestrator = engineProvider.GetRequiredService<GraphOrchestrator>();
var pipeline = engineProvider.GetRequiredService<IAgentTaskActivityPipeline>();
var consolidator = engineProvider.GetRequiredService<IAuditConsolidator>();
_ = engineProvider.GetRequiredService<ResolveDispatcherVersionActivity>();

Console.WriteLine($"  engine resolves : {orchestrator.GetType().Name}, {pipeline.GetType().Name}, {consolidator.GetType().Name}");

// 7. The encodings a vendor adapter needs are reachable and agree with each other: the response
//    format that tells a model which contract to return, and the tool-name round trip. An
//    adapter that had to reimplement either would become a second source of truth for bytes the
//    engine already defines.
_ = CanonicalOutputSchema.For<GateDecision>();
await engineProvider.GetRequiredService<IMcpToolCatalog>()
    .ResolveAsync(["com.example.crm/tickets/get_ticket"], [new McpToolPin { ToolRef = "com.example.crm/tickets/get_ticket", Writes = false }], "eng-smoke-001", CancellationToken.None);

Console.WriteLine("  adapter surface : output schema + tool-name round trip reachable");

// 8. The compiler registers and resolves the same way, with the consumer supplying every
//    catalogue port. This is the check that cost three round trips when the interpreter moved
//    without it: a package can be complete, packed and green and still be unimplementable from
//    another assembly.
engineServices.AddFrontierWorkflowCompiler(configuration);
engineServices.AddSingleton<IAgentRoleCatalog, SmokeCatalogues>();
engineServices.AddSingleton<IApproverRoleCatalog, SmokeCatalogues>();
engineServices.AddSingleton<IInstructionCatalog, SmokeCatalogues>();
engineServices.AddSingleton<IContextComponentCatalog, SmokeCatalogues>();
engineServices.AddSingleton<IRetryProfileCatalog, SmokeCatalogues>();
engineServices.AddSingleton<IDesignerToolCatalog, SmokeCatalogues>();
engineServices.AddSingleton<ICascadeGraphChecker, SmokeCatalogues>();
engineServices.AddSingleton<IContractSnapshotCatalog, SmokeCatalogues>();
// The structure.entry-input-contract rule (S13.209) reads the entry convention, so the compiler
// needs it as well as the design agent below.
engineServices.AddSingleton<IEntryContractCatalog, SmokeEntryContract>();

using var compilerProvider = engineServices.BuildServiceProvider();
var compiler = compilerProvider.GetRequiredService<IDefinitionCompiler>();
var rules = compilerProvider.GetServices<IDefinitionValidationRule>().Count();

Console.WriteLine($"  compiler        : {compiler.GetType().Name}, {rules} validation rules registered");

// ADR-PA39: publish pins the contracts a definition names, through a catalog the consumer supplies.
// A definition naming only the engine's own gate-decision contract embeds it without the registry.
using (var scope = compilerProvider.CreateScope())
{
    var embedder = scope.ServiceProvider.GetRequiredService<IDefinitionContractEmbedder>();
    var pinned = await embedder.EmbedAsync(
        definition with
        {
            Edges = [new WorkflowEdge { FromNodeId = "gate", ToNodeId = "next", Kind = EdgeKind.Data, ContractType = GateDecision.ContractRef }],
        },
        CancellationToken.None);
    Console.WriteLine($"  contracts pinned: {string.Join(", ", pinned.Contracts!.Select(c => c.ContractRef))}");
}

if (rules < 20)
{
    throw new InvalidOperationException($"Expected the structural rule set to register, got {rules} rules.");
}

// 9. The designer-host surface. A consumer hosting the design agent parses the agent's proposal
//    and builds the change set it shows the user — both from the compiler, so its view of "what
//    changed" cannot disagree with the merge and diff services'. The designer itself stays in the
//    consuming solution until E3b step 5, which is exactly why this has to be reachable now.
if (AgentProposalParser.TryParse("not a proposal", out _))
{
    throw new InvalidOperationException("Malformed proposal text should not parse.");
}

Console.WriteLine("  designer host   : proposal parser + change-set builder reachable");

// 10. The design agent itself now lives here, so a consumer must be able to resolve it with the
//     entry convention supplied from outside. IEntryContractCatalog is the port that made this
//     possible: the prompt used to name one workload's contract in a string literal, where no
//     type-level guard could see it. It is registered with the compiler in step 8.
engineServices.AddSingleton<IChatClient, SmokeChatClient>();
engineServices.AddSingleton<IDesignerModelProvider, SmokeDesignerModel>();

using var designerProvider = engineServices.BuildServiceProvider();
var designer = designerProvider.GetRequiredService<IChatDesignerService>();

Console.WriteLine($"  design agent    : {designer.GetType().Name} resolves with a supplied entry contract");

// 11. Contracts as data (ADR-PA38). A contract registers and validates through the package, which
//     proves the JSON Schema engine ships with it and runs offline. The TryGetProperty call with a
//     string literal is the other half: Corvus.Text.Json's analyzers would flag it (CTJ001) and,
//     with warnings as errors, fail this build. The package's buildTransitive target removes them,
//     and this sample, which does not import the repository's build files, is where that shows.
var contractServices = new ServiceCollection().AddFrontierContracts(configuration);
using var contractProvider = contractServices.BuildServiceProvider();
using var contractSchema = System.Text.Json.JsonDocument.Parse("""
    {
      "description": "A smoke-test contract.",
      "type": "object",
      "properties": { "total": { "description": "A count.", "type": "integer" } },
      "additionalProperties": false,
      "examples": [ { "total": 1 } ]
    }
    """);
var registration = contractProvider.GetRequiredService<IContractRegistrationCheck>().Check(
    new ContractRegistrationRequest
    {
        ContractRef = "smoke/count/1.0",
        Schema = contractSchema.RootElement,
        Rules = [new ContractRule { Rule = "self.total < 10.0", Message = "Under ten." }],
        Provenance = ContractProvenance.Authored,
    }, []);
if (!registration.IsAccepted || !contractSchema.RootElement.TryGetProperty("examples", out _))
{
    throw new InvalidOperationException($"The smoke contract was refused: {string.Join("; ", registration.Findings.Select(f => f.Code))}");
}

var contractValidator = contractProvider.GetRequiredService<IContractValidator>();
using var wrongShape = System.Text.Json.JsonDocument.Parse("""{ "total": "one" }""");
using var breaksRule = System.Text.Json.JsonDocument.Parse("""{ "total": 12 }""");
if (contractValidator.Validate(registration.Snapshot!, wrongShape.RootElement).IsValid
    || contractValidator.Validate(registration.Snapshot!, breaksRule.RootElement).IsValid)
{
    throw new InvalidOperationException("A payload breaking its contract validated.");
}

// ADR-PA43: a run's pinned budgets reach the validator through the public overload.
if (contractValidator.Validate(registration.Snapshot!, breaksRule.RootElement, ContractBudgets.Default with { MaxViolations = 1 }).IsValid)
{
    throw new InvalidOperationException("A payload breaking its contract validated under pinned budgets.");
}

Console.WriteLine($"  contracts       : registered {registration.Snapshot!.ContractRef} ({registration.Snapshot.Hash[..19]}…), refused a bad shape and a broken rule, with and without pinned budgets");
// 12. Closing a run that did not complete (ADR-PA46). A consumer's terminate route writes the record
//     itself, through the consolidator's input and the audit record's outcome members, so both must be
//     constructible from outside and the input must carry the status it attests on the wire.
var terminatedClose = new ConsolidateAuditInput
{
    ExecutionId = "run-smoke-001",
    EngagementId = "eng-smoke-001",
    WorkflowId = "wf-smoke",
    DefinitionHash = new string('0', 64),
    StartedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    FinalStatus = ExecutionStatus.Terminated,
};
_ = new TerminationRecord { TerminatedBy = "system:smoke", Reason = "smoke", TerminatedAtUtc = terminatedClose.StartedAtUtc };
_ = new FailureRecord { Classification = "contract_violation" };
if (!System.Text.Encoding.UTF8.GetString(CanonicalProfile.SerializeCanonical(terminatedClose)).Contains("\"final_status\":\"terminated\"", StringComparison.Ordinal))
{
    throw new InvalidOperationException("ConsolidateAuditInput did not carry final_status on the wire.");
}

Console.WriteLine("  run outcomes    : terminated close input + failure/termination records reachable");

// 13. Derived eventing (ADR-E17). The ADR-E2 envelope now lives in the kernel (decision 5) and the
//     tenth governance library projects recorded facts into events through a port the consumer may
//     replace. The consumer's publisher is registered first, so no Azure credential is ever built.
if (typeof(TypedPayload).Assembly.GetName().Name != "Frontier.Platform.Abstractions")
{
    throw new InvalidOperationException($"TypedPayload should be compiled into the kernel, but lives in {typeof(TypedPayload).Assembly.GetName().Name}.");
}

var eventConfiguration = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["EventPublishing:PublishWorkflowStatusEvents"] = "true",
        ["EventPublishing:EventGridTopicEndpoint"] = "https://frontier-smoke.westeurope-1.eventgrid.azure.net/api/events",
        ["EventPublishing:EventSource"] = "/frontier/smoke",
    })
    .Build();
var smokePublisher = new SmokeEventPublisher();
var smokeDeadLetter = new SmokeDeadLetter();
using var eventProvider = new ServiceCollection()
    .AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>))
    .AddSingleton<IPlatformEventPublisher>(smokePublisher)
    .AddSingleton<IRecordedFactDeadLetter>(smokeDeadLetter)
    .AddFrontierEventPublishing(eventConfiguration)
    .BuildServiceProvider();
await eventProvider.GetRequiredService<IRecordedFactSink>().AcceptAsync(
    [new RecordedFact
    {
        FactId = "smoke-fact-1",
        Kind = RecordedFactKind.ExecutionStatus,
        EngagementId = "eng-smoke-001",
        OccurredAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        ExecutionId = "run-smoke-001",
        WorkflowId = "wf-smoke",
        DefinitionVersion = 1,
        DefinitionHash = "sha256:smoke",
        Status = ExecutionStatus.Completed,
    },
    new RecordedFact
    {
        FactId = "smoke-fact-malformed",
        Kind = RecordedFactKind.ExecutionStatus,
        OccurredAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    }],
    CancellationToken.None);
if (smokePublisher.Published is not [{ EventType: "frontier.execution.completed" }])
{
    throw new InvalidOperationException("The recorded completion did not publish exactly one frontier.execution.completed event.");
}

if (smokeDeadLetter.FactIds is not ["smoke-fact-malformed"])
{
    throw new InvalidOperationException("The malformed fact was not dead-lettered through the consumer-supplied port.");
}

Console.WriteLine($"  event publishing: {smokePublisher.Published[0].EventType} through a consumer-supplied publisher, a malformed fact dead-lettered; envelope in the kernel");
Console.WriteLine();
Console.WriteLine("PASS - all fourteen packages restored, loaded and registered.");
