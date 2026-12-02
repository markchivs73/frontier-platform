using Frontier.Platform.Abstractions;
using Frontier.Platform.Audit;
using Frontier.Platform.ContextAssembly;
using Frontier.Platform.Hitl;
using Frontier.Platform.ModelRoleConfig;
using Frontier.Platform.Resilience;
using Frontier.Platform.Serialization;
using Microsoft.DurableTask;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.Workflow.Orchestration;

/// <summary>
/// The deterministic step logic behind <see cref="GraphOrchestrator"/> (doc 00 §4, S2.2):
/// an initial topological walk over every <see cref="AgentTaskNode"/>, followed by one
/// bounded wait for a <c>ArtifactUpdated</c> external event that, if received, triggers a
/// cascade evaluation and a topological re-walk of the affected sections. Extracted from
/// <see cref="GraphOrchestrator"/> so the orchestrator class itself stays a thin
/// <c>[DurableTask]</c> entry point (engineering-standards: no private methods, small
/// internal helpers).
/// </summary>
internal static class GraphOrchestratorSteps
{
    /// <summary>External event name a running execution listens for once its initial walk completes (S2.2 PoC; doc 03 §9 cascade re-trigger).</summary>
    internal const string ArtifactUpdatedEventName = "ArtifactUpdated";

    /// <summary>
    /// How long a run waits for <see cref="ArtifactUpdatedEventName"/> after its last node before
    /// completing: <b>zero, for every run</b> (ADR-PA35). It was five minutes (S2.2 PoC placeholder)
    /// and zero for sandbox runs only (S13.99); nothing in a deployment raises the event, so every
    /// real run idled for nothing while holding its one-live-run claim (K9). Changes to a run's
    /// contractual data happen only through its nodes. The wait is shortened, not removed: the SDK
    /// still records its timer, so a run whose history already holds the five-minute timer replays
    /// against the same action shape (ADR-E15) — DTF checks the action type at that sequence
    /// number, never its fire time. An event already buffered before the wait is still consumed.
    /// </summary>
    internal static readonly TimeSpan CascadeWaitWindow = TimeSpan.Zero;

    /// <summary>The Resilience profile (doc 10 §4) for an <see cref="AgentTaskNode"/> that specifies no <see cref="RetryPolicySpec"/>.</summary>
    internal const string LlmDefaultProfile = "llm-default";

    /// <summary>The Resilience profile (doc 10 §4) for an <see cref="McpToolNode"/> read call with no <see cref="RetryPolicySpec"/> (S13.7c).</summary>
    internal const string McpReadProfile = "mcp-read";

    /// <summary>The Resilience profile (doc 10 §4) for an <see cref="McpToolNode"/> write call with no <see cref="RetryPolicySpec"/> (S13.7c).</summary>
    internal const string McpWriteProfile = "mcp-write";

    /// <summary>The Resilience profile (doc 10 §4, ADR-S3) for <see cref="WorkflowActivityNames.SnapshotStateActivity"/> calls.</summary>
    internal const string SnapshotPersistenceProfile = "snapshot-persistence";

    /// <summary>
    /// The Resilience profile (doc 10 §4) for the store-backed engine activities: saving an artifact
    /// version, restoring one, opening and escalating an approval, and the dispatcher's version
    /// lookup (S13.247). A passing store fault re-runs the activity with the request built before the
    /// call; a permanent cause still fails at once (invariant 7). The approval activities converge on
    /// a re-run (their tests pin it); the artifact activities' stores are consumer ports, so their
    /// convergence is the consumer store's to keep.
    /// </summary>
    internal const string StorageProfile = "storage";

    /// <summary>
    /// The Resilience profile (doc 10 §4: "cascade evaluation gets <c>none</c>") for
    /// <see cref="WorkflowActivityNames.EvaluateCascadeActivity"/>: the evaluation is pure and does no
    /// I/O, so a fault is deterministic and a re-run would fail the same way (S13.247).
    /// </summary>
    internal const string PureActivityProfile = "none";

    /// <summary>Prefix for a <see cref="HumanGateNode"/>'s decision external event name (doc 06 §3).</summary>
    internal const string GateEventNamePrefix = "Gate:";

    /// <summary>
    /// The ADR-CR1 refresh signal's external event name (S13.62). A contract shared with the
    /// ingest surface that raises it, so it is a constant rather than a literal in the walk. Doc 04
    /// §8's code block spells it <c>...Needed</c> while constructing a <c>...Required</c> payload on
    /// the next line; doc 04's own prose, doc 16 §4 and doc 18 §3 all say <c>Required</c>.
    /// </summary>
    internal const string DynamicContextRefreshEventName = "DynamicContextRefreshRequired";

    /// <summary>
    /// Runs every <see cref="AgentTaskNode"/>/<see cref="HumanGateNode"/> once via the
    /// ADR-5 ready-set scheduler (S13.7i): all ready non-gate nodes are scheduled
    /// concurrently (the DTF fan-out pattern — the orchestrator's single-threaded event
    /// loop keeps each synchronous state mutation race-free, but not a read-then-write that
    /// spans an await, which siblings can interleave; history order keeps replay deterministic),
    /// gates run only at full quiescence (Decision 2), and a permanent failure lets
    /// in-flight siblings finish before the walk ends failed, attributed (Decision 4, ADR-PA47).
    /// <paramref name="runStartedAtUtc"/> is the orchestration's own start, which a failed run's audit
    /// record carries as the completed run's does (S13.240); absent, the walk's start stands in.
    /// </summary>
    internal static async Task<GraphExecutionState> RunInitialWalkAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, IRollbackPlanner rollbackPlanner, IResiliencePolicyProvider policyProvider, IMcpWriteClassifier mcpWriteClassifier, IReadOnlyList<ModelRolePin>? pins = null, DateTime? runStartedAtUtc = null)
    {
        EnsureSupported(input.Definition, input.WorkItemId);

        var state = new GraphExecutionState
        {
            StartedAtUtc = context.CurrentUtcDateTime,
            DynamicContextEpoch = input.DynamicContextEpoch,
            DynamicContextHash = input.DynamicContextHash,
            PinnedMappings = pins?.ToDictionary(pin => pin.RoleId, StringComparer.Ordinal),
        };
        var walk = GraphWalk.Create(input.Definition);

        // ADR-CR1/ADR-PA24. Created ONCE, outside the loop, and deliberately kept out of
        // walk.Running: re-creating it per iteration writes a new subscription into history on
        // every pass and consumes buffered events out of order, and parking it in walk.Running
        // would make the loop count it as outstanding work — so every ordinary run (almost none
        // ever receive a signal) would hang at the point the graph is otherwise finished. Leaving
        // it dangling when the walk ends is correct; DTF discards it with the instance.
        var refreshWait = context.WaitForExternalEvent<DynamicContextRefreshRequired>(DynamicContextRefreshEventName);
        var pendingRefreshes = new Queue<DynamicContextRefreshRequired>();

        while (walk.HasWork)
        {
            // Drain every delivered signal, pending or not (review-01 ENG-01). A completed wait left
            // undrained makes the WhenAny below return synchronously on every pass, so the body
            // never yields and the in-flight nodes' results can never be applied. Each signal is
            // kept whole, in arrival order, so every refresh still carries its own reason (ADR-CR1).
            while (refreshWait.IsCompleted)
            {
                pendingRefreshes.Enqueue(await refreshWait);
                refreshWait = context.WaitForExternalEvent<DynamicContextRefreshRequired>(DynamicContextRefreshEventName);
            }

            // Refresh at quiescence only. Moving the run's pin while activities scheduled against
            // the old epoch are still in flight would leave the snapshot attesting to an epoch half
            // the completed steps never read; doc 04 §8's "queue for next checkpoint" is this.
            while (pendingRefreshes.Count > 0 && walk.Running.Count == 0)
            {
                await RefreshDynamicContextAsync(context, input, state, pendingRefreshes.Dequeue(), policyProvider);
            }

            if (walk.FirstFailure is null && await TryScheduleAsync(context, input, walk, state, rollbackPlanner, policyProvider, mcpWriteClassifier))
            {
                continue;
            }

            if (walk.Running.Count == 0)
            {
                break;
            }

            await Task.WhenAny([.. walk.Running.Values, refreshWait]);
            ObserveFinished(walk);
        }

        await ThrowIfFailedAsync(context, input, state, walk, policyProvider, runStartedAtUtc ?? state.StartedAtUtc);
        walk.ThrowIfIncomplete();
        return state;
    }

    /// <summary>
    /// Pins every role the definition's agent nodes use (doc 08 §5, ADR-PA29) — the orchestrator's
    /// first action, and only when <see cref="GraphOrchestratorInput.PinModelRoles"/> is
    /// <see langword="true"/>. The gate is a replay contract, not a preference: history recorded
    /// without the flag holds no pin action at sequence 0, so scheduling one there would fail replay.
    /// The roles are collected from the inline definition (hard invariant 2); the store read is the
    /// activity's. Reuses <see cref="SnapshotPersistenceProfile"/> — a Cosmos read with the same retry
    /// characteristics — and an unmapped role is a contract violation that profile never retries.
    /// </summary>
    internal static async Task<IReadOnlyList<ModelRolePin>?> PinModelRolesAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, IResiliencePolicyProvider policyProvider)
    {
        if (input.PinModelRoles != true)
        {
            return null;
        }

        var request = new PinMappingsRequest { EngagementId = input.EngagementId, RoleIds = RolesUsed(input.Definition) };
        var taskOptions = policyProvider.GetTaskOptions(SnapshotPersistenceProfile);
        return await context.CallActivityAsync<IReadOnlyList<ModelRolePin>>(WorkflowActivityNames.PinMappingsActivity, request, taskOptions);
    }

    /// <summary>
    /// Every role the definition's <see cref="AgentTaskNode"/>s use, deduplicated and ordinally sorted
    /// so the pin request's bytes are canonical. Nodes are a flat list — parallel and loop nodes refer
    /// to other nodes by id and contain none — so this sees every agent node.
    /// </summary>
    internal static IReadOnlyList<string> RolesUsed(WorkflowDefinition definition) =>
        [.. definition.Nodes.OfType<AgentTaskNode>().Select(node => node.Role).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Applies one consumed ADR-CR1 refresh signal (S13.62, doc 04 §8): calls
    /// <see cref="WorkflowActivityNames.RefreshDynamicContextActivity"/> — the decision is the
    /// body's, the work is the activity's (hard invariant 2) — and moves the run's pin onto the
    /// epoch it reports. Every node scheduled after this point carries the new epoch; nodes
    /// already in <c>walk.Running</c> keep the one they were scheduled with, which is the entire
    /// point of pinning at schedule time.
    /// <para>
    /// Reuses <see cref="SnapshotPersistenceProfile"/>: the refresh is a Cosmos read-merge-write
    /// with the same retry characteristics as the snapshot writer.
    /// </para>
    /// </summary>
    internal static async Task RefreshDynamicContextAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, DynamicContextRefreshRequired signal, IResiliencePolicyProvider policyProvider)
    {
        var request = new RefreshDynamicContextRequest
        {
            EngagementId = input.EngagementId,
            Reason = signal.Reason,
            ChangedFields = signal.ChangedFields,
            Components = signal.Components,
        };

        var taskOptions = policyProvider.GetTaskOptions(SnapshotPersistenceProfile);
        var result = await context.CallActivityAsync<DynamicContextRefreshResult>(WorkflowActivityNames.RefreshDynamicContextActivity, request, taskOptions);

        state.DynamicContextEpoch = result.Epoch;
        state.DynamicContextHash = result.ContentHash;
    }

    /// <summary>
    /// Schedules the ready frontier: every ready non-gate node starts concurrently; a
    /// gate runs inline (and returns <see langword="true"/> so the loop re-enters
    /// scheduling) only once the walk has quiesced (ADR-5 Decisions 1–2).
    /// </summary>
    internal static async Task<bool> TryScheduleAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphWalk walk, GraphExecutionState state, IRollbackPlanner rollbackPlanner, IResiliencePolicyProvider policyProvider, IMcpWriteClassifier mcpWriteClassifier)
    {
        while (walk.TakeReadyDecision() is { } decisionId)
        {
            await RunDecisionAsync(context, input, (DecisionNode)walk.NodesById[decisionId], walk, state, policyProvider);
        }

        foreach (var nodeId in walk.TakeReadyAgentNodes())
        {
            walk.Running[nodeId] = walk.NodesById[nodeId] switch
            {
                McpToolNode toolNode => RunMcpToolNodeAsync(context, input, toolNode, state, policyProvider, mcpWriteClassifier),
                var node => RunNodeAsync(context, input, (AgentTaskNode)node, state, policyProvider),
            };
        }

        var gateId = walk.TakeReadyGateWhenQuiesced();
        if (gateId is null)
        {
            return false;
        }

        await RunGateAsync(context, input, (HumanGateNode)walk.NodesById[gateId], state, rollbackPlanner, policyProvider);
        walk.Complete(gateId);
        return true;
    }

    /// <summary>
    /// Runs one <see cref="McpToolNode"/> via <see cref="WorkflowActivityNames.InvokeMcpToolActivity"/>
    /// (S13.7c): a deterministic tool call — no agent, no model. The retry profile defaults
    /// to doc 10 §4's <c>mcp-write</c>/<c>mcp-read</c> by the tool's write classification
    /// (a node <see cref="RetryPolicySpec"/> overrides). The classification is the node's pinned
    /// <see cref="McpToolNode.Writes"/> (ADR-PA41), or the classifier's answer for a definition
    /// published without it, so a recorded run replays as it ran. A write's idempotency key is the
    /// step's correlation id, so activity retries provably reuse it. The result records,
    /// checkpoints, and feeds Data edges/predicates exactly like an agent step.
    /// </summary>
    internal static async Task RunMcpToolNodeAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, McpToolNode node, GraphExecutionState state, IResiliencePolicyProvider policyProvider, IMcpWriteClassifier mcpWriteClassifier)
    {
        var occurrence = state.NodeOccurrences.GetValueOrDefault(node.NodeId);
        state.NodeOccurrences[node.NodeId] = occurrence + 1;
        var correlationId = $"{context.InstanceId}::{node.NodeId}::{occurrence}";
        var isWrite = node.Writes ?? mcpWriteClassifier.IsWrite(McpToolRef.Parse(node.ToolRef));

        var activityInput = new McpToolActivityInput
        {
            NodeId = node.NodeId,
            ArtifactKey = node.ArtifactKey,
            ToolRef = node.ToolRef,
            TimeoutSeconds = node.TimeoutSeconds,
            IdempotencyKey = isWrite ? correlationId : null,
            CorrelationId = correlationId,
            ExecutionId = context.InstanceId,
            EngagementId = input.EngagementId,
            InputPayload = ResolveUpstreamPayloadForNode(input.Definition, node.NodeId, state),
            InputContract = PinnedContract(input.Definition, node.InputContractType),
            OutputContract = PinnedContract(input.Definition, node.OutputContractType),
            Writes = node.Writes,
            ContractBudgets = input.ContractBudgets,
        };

        var taskOptions = policyProvider.GetTaskOptions(node.Retry?.ProfileName ?? (isWrite ? McpWriteProfile : McpReadProfile));
        var result = await context.CallActivityAsync<McpToolActivityResult>(WorkflowActivityNames.InvokeMcpToolActivity, activityInput, taskOptions);

        state.NodeOutputPayloads[node.NodeId] = result.OutputPayload;
        state.CompletedSteps.Add(new StepCompletion
        {
            NodeId = node.NodeId,
            NodeType = NodeType.McpTool,
            ArtifactKey = node.ArtifactKey,
            CorrelationId = correlationId,
            OutputContractType = node.OutputContractType ?? string.Empty,
            OutputHash = result.OutputHash,
            RetryCount = 0,
            CompletedAtUtc = context.CurrentUtcDateTime,
            HostBuild = result.HostBuild,
            InputContractHash = result.InputContractHash,
            OutputContractHash = result.OutputContractHash,
            ToolRef = node.ToolRef,
            InputContractType = node.InputContractType,
            InputHash = result.InputHash,
            Simulated = result.Simulated ? true : null,
        });

        if (node.ArtifactKey is not null)
        {
            state.ArtifactStatuses[node.ArtifactKey] = ArtifactStatus.Draft;
            await WriteArtifactVersionAsync(context, input, state, node.ArtifactKey, result.OutputPayload, result.OutputHash, policyProvider);
        }

        await WriteSnapshotAsync(context, input, state, ExecutionStatus.Running, node.NodeId, policyProvider);
    }

    /// <summary>
    /// Resolves any node's single upstream Data-edge payload by node id (the S13.7c generalisation of
    /// <see cref="ResolveUpstreamPayload"/>; one inbound Data edge per node, ADR-5 D3). An edge that
    /// declares a projection hands the node the projected input instead (ADR-E27 D14).
    /// </summary>
    internal static string? ResolveUpstreamPayloadForNode(WorkflowDefinition definition, string nodeId, GraphExecutionState state)
    {
        var predecessor = definition.Edges.FirstOrDefault(edge => edge.Kind == EdgeKind.Data && edge.ToNodeId == nodeId);
        if (predecessor is null)
        {
            return null;
        }

        var payload = state.NodeOutputPayloads[predecessor.FromNodeId];
        return predecessor.Projection is { } projection ? EdgeProjector.Apply(payload, projection) : payload;
    }

    /// <summary>
    /// Runs one <see cref="DecisionNode"/> purely in the body (ADR-CD4/ADR-5 Decision 6,
    /// S13.7j): evaluates the branch predicates over recorded section outputs, records
    /// the routing fact as a <see cref="StepCompletion"/> (no activity — decisions have
    /// no output contract), kills the unselected subtrees, syncs any resulting skips
    /// into <see cref="GraphExecutionState.SkippedNodeIds"/>, and checkpoints.
    /// </summary>
    internal static async Task RunDecisionAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, DecisionNode decision, GraphWalk walk, GraphExecutionState state, IResiliencePolicyProvider policyProvider)
    {
        var occurrence = state.NodeOccurrences.GetValueOrDefault(decision.NodeId);
        state.NodeOccurrences[decision.NodeId] = occurrence + 1;
        var selectedTargetId = PredicateEvaluator.SelectBranch(decision, input.Definition, state);

        state.CompletedSteps.Add(new StepCompletion
        {
            NodeId = decision.NodeId,
            NodeType = NodeType.Decision,
            ArtifactKey = null,
            CorrelationId = $"{context.InstanceId}::{decision.NodeId}::{occurrence}",
            OutputContractType = string.Empty,
            OutputHash = string.Empty,
            RetryCount = 0,
            CompletedAtUtc = context.CurrentUtcDateTime,
            SelectedBranchNodeId = selectedTargetId,
        });

        walk.CompleteDecision(decision.NodeId, selectedTargetId);
        SyncSkips(walk, state);
        await WriteSnapshotAsync(context, input, state, ExecutionStatus.Running, decision.NodeId, policyProvider);
    }

    /// <summary>Copies newly-skipped node ids from the walk into the snapshot-visible state, in skip order.</summary>
    internal static void SyncSkips(GraphWalk walk, GraphExecutionState state)
    {
        for (var next = state.SkippedNodeIds.Count; next < walk.SkippedNodeIds.Count; next++)
        {
            state.SkippedNodeIds.Add(walk.SkippedNodeIds[next]);
        }
    }

    /// <summary>Drains finished node tasks: completions release successors; the first fault is recorded for attributed pausing (ADR-5 Decision 4), later sibling faults are absorbed.</summary>
    internal static void ObserveFinished(GraphWalk walk)
    {
        foreach (var (nodeId, task) in walk.DrainFinished())
        {
            if (task.IsFaulted)
            {
                walk.Fail(nodeId, UnwrapTaskException(task.Exception!));
            }
            else
            {
                walk.Complete(nodeId);
            }
        }
    }

    /// <summary>
    /// After a failure drain (ADR-5 Decision 4, revised by ADR-PA47): writes the final
    /// <see cref="ExecutionStatus.Failed"/> checkpoint carrying the actually
    /// failing node id, its doc 10 §3 classification — the real-execution half of the
    /// C-35 attribution fix — and, since S13.120, the failure itself (type and bounded
    /// message, <see cref="FailureDetailSummary"/>), consolidates and signs the run's
    /// <see cref="ExecutionStatus.Failed"/> audit record from it (S13.240,
    /// <see cref="ConsolidateFailedAuditAsync"/>), then rethrows the original failure so DTF records it.
    /// </summary>
    internal static async Task ThrowIfFailedAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, GraphWalk walk, IResiliencePolicyProvider policyProvider, DateTime runStartedAtUtc)
    {
        if (walk.FirstFailure is not { } failure)
        {
            return;
        }

        var detail = FailureDetailSummary.Describe(walk.FailedNodeId!, failure);
        await WriteSnapshotAsync(context, input, state, ExecutionStatus.Failed, walk.FailedNodeId, policyProvider, failureClassification: ClassifyFailure(failure), failureDetail: detail);
        await ConsolidateFailedAuditAsync(context, input, runStartedAtUtc, policyProvider);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>
    /// The failure path's <see cref="WorkflowActivityNames.ConsolidateAuditActivity"/> call (S13.240,
    /// ADR-PA46): the same activity the completed path ends with, attesting
    /// <see cref="ExecutionStatus.Failed"/> from the failed checkpoint just written, so the record chains through the engagement's guarded append (ADR-PA31).
    /// An audit activity that fails after its retries is swallowed: the run failed because of its node,
    /// and that is the failure DTF must record and the consumer classifies. The missing record is not
    /// hidden — the run's projection is terminal and has no <c>audit-records</c> entry, which is what a
    /// missing-audit sweep looks for.
    /// </summary>
    internal static async Task ConsolidateFailedAuditAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, DateTime runStartedAtUtc, IResiliencePolicyProvider policyProvider)
    {
        try
        {
            await ConsolidateAuditAsync(context, input, runStartedAtUtc, policyProvider, ExecutionStatus.Failed);
        }
        catch (TaskFailedException)
        {
            // Deliberately empty: the node's failure, rethrown by the caller, is the run's outcome.
        }
    }

    /// <summary>Unwraps the single inner exception a faulted node task carries.</summary>
    internal static Exception UnwrapTaskException(AggregateException aggregate) => aggregate.InnerException ?? aggregate;

    /// <summary>
    /// Doc 10 §3 reason code for a failed node task, mirroring the Host's
    /// <c>OrchestrationFactory.ClassifyFailure</c> vocabulary: activity failures cross
    /// the DTF boundary as <see cref="TaskFailedException"/>, so the chain of
    /// <see cref="TaskFailureDetails"/> is walked; in-body exceptions match directly.
    /// </summary>
    internal static string ClassifyFailure(Exception exception) => exception switch
    {
        ContractViolationException => "contract_violation",
        BudgetExceededException or GuardrailsSuspendedException => "guardrail",
        NetworkPolicyRefusedException => "policy_refused",
        TaskFailedException failed => ClassifyFailureDetails(failed.FailureDetails),
        _ => "unclassified",
    };

    /// <summary>
    /// Walks a <see cref="TaskFailureDetails"/> chain for the doc 10 §3 reason code (each level checks only itself, so
    /// recurse). Types match by exact name (<see cref="FailureTypeName"/>), so the walk is replay-safe and answers for an
    /// <c>HttpRequestException</c>; a network policy refusal is found as that exception's inner failure (ADR-PA48, amended 2026-11-17).
    /// </summary>
    internal static string ClassifyFailureDetails(TaskFailureDetails? details) => details switch
    {
        null => "unclassified",
        { } d when FailureTypeName.Is<ContractViolationException>(d) => "contract_violation",
        { } d when FailureTypeName.Is<BudgetExceededException>(d) || FailureTypeName.Is<GuardrailsSuspendedException>(d) => "guardrail",
        { } d when FailureTypeName.Is<NetworkPolicyRefusedException>(d) => "policy_refused",
        _ => ClassifyFailureDetails(details.InnerFailure),
    };

    /// <summary>Waits for <see cref="ArtifactUpdatedEventName"/>; on receipt, evaluates the cascade and re-walks the downstream sections it returns.</summary>
    internal static async Task RunCascadeWalkAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, IResiliencePolicyProvider policyProvider, IMcpWriteClassifier mcpWriteClassifier)
    {
        var changedArtifact = await TryWaitForArtifactUpdateAsync(context, CascadeWaitWindow);
        if (changedArtifact is null)
        {
            return;
        }

        var cascade = await EvaluateCascadeAsync(context, input.Definition, state, changedArtifact, policyProvider);
        await RegenerateDownstreamAsync(context, input, state, cascade.DownstreamArtifacts, policyProvider);
    }

    /// <summary>Writes the final <see cref="ExecutionStatus.Completed"/> checkpoint once the initial and cascade walks have finished (doc 02 §5).</summary>
    internal static Task WriteFinalSnapshotAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, IResiliencePolicyProvider policyProvider) =>
        WriteSnapshotAsync(context, input, state, ExecutionStatus.Completed, currentNodeId: null, policyProvider);

    /// <summary>
    /// Calls <see cref="WorkflowActivityNames.ConsolidateAuditActivity"/> after the final
    /// snapshot write (doc 05 §8): the orchestrator's last activity on full-graph
    /// completion, consolidating this execution's evidence into a signed, chained
    /// <c>audit-records</c> entry. Reuses the <see cref="SnapshotPersistenceProfile"/> retry
    /// profile (S4.4) — the same Cosmos-write characteristics as the snapshot writer it
    /// follows. <paramref name="startedAtUtc"/> is <c>context.CurrentUtcDateTime</c> captured
    /// once at orchestration start (deterministic, ADR-2). <paramref name="finalStatus"/> is the status
    /// the record attests when it is not the final snapshot's: the failure path's
    /// <see cref="ExecutionStatus.Failed"/> (S13.240); the completed path leaves it null, so its input's
    /// recorded bytes are unchanged.
    /// </summary>
    internal static Task ConsolidateAuditAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, DateTime startedAtUtc, IResiliencePolicyProvider policyProvider, ExecutionStatus? finalStatus = null)
    {
        var request = new ConsolidateAuditInput
        {
            ExecutionId = context.InstanceId,
            EngagementId = input.EngagementId,
            WorkflowId = input.Definition.WorkflowId,
            DefinitionHash = input.Definition.DefinitionHash,
            StartedAtUtc = startedAtUtc,
            RunId = input.RunId,
            FinalStatus = finalStatus,
        };

        var taskOptions = policyProvider.GetTaskOptions(SnapshotPersistenceProfile);
        return context.CallActivityAsync<SignedAuditRecord>(WorkflowActivityNames.ConsolidateAuditActivity, request, taskOptions);
    }

    /// <summary>
    /// Throws if <paramref name="definition"/> uses anything beyond the S2.2 PoC's supported shape:
    /// <see cref="ExecutionMode.OneShot"/>, all <see cref="AgentTaskNode"/>.
    /// <para>
    /// <b>The dispatcher-child carve-out (S13.22).</b> A dispatcher hands its child its <em>own</em>
    /// pinned definition, whose mode is <c>dispatcher</c>, so before this every spawned child died
    /// here on a permanent contract violation. A non-null <paramref name="workItemId"/> is what
    /// distinguishes the two callers: a child of a dispatcher carries one, a top-level execution
    /// never does. The child runs the graph, which is what this orchestrator is for.
    /// </para>
    /// <para>
    /// The rejected alternative, recorded so it is not retried: rewriting the child's definition to
    /// <see cref="ExecutionMode.OneShot"/> before spawning would mutate a pinned definition and
    /// change its <c>definition_hash</c> — a K3/ADR-2 breach, and the hash is what the signed audit
    /// record pins to prove which graph version produced the output. The mode guard gives, not the
    /// definition.
    /// </para>
    /// </summary>
    /// <param name="definition">The pinned definition about to be walked.</param>
    /// <param name="workItemId">The dispatcher work item this execution is a child of, or null for a top-level execution.</param>
    internal static void EnsureSupported(WorkflowDefinition definition, string? workItemId = null)
    {
        var isDispatcherChild = definition.Mode == ExecutionMode.Dispatcher && !string.IsNullOrWhiteSpace(workItemId);

        if (definition.Mode != ExecutionMode.OneShot && !isDispatcherChild)
        {
            throw new ContractViolationException(nameof(WorkflowDefinition), [$"GraphOrchestrator (S2.2 PoC) supports only '{ExecutionMode.OneShot.Name}' definitions; got '{definition.Mode.Name}'."]);
        }

        // S13.7h: the supported set lives in OrchestratorCapabilities so the designer's schema
        // advertises exactly what this check enforces — they cannot drift apart.
        var unsupported = definition.Nodes.Where(node => !OrchestratorCapabilities.Supports(node.NodeType)).Select(node => node.NodeId).ToList();
        if (unsupported.Count > 0)
        {
            var supported = string.Join("'/'", OrchestratorCapabilities.SupportedNodeTypes.Select(t => t.Name));
            throw new ContractViolationException(nameof(WorkflowDefinition), [$"GraphOrchestrator (S4.6 PoC) supports only '{supported}' nodes; unsupported node(s): {string.Join(", ", unsupported)}."]);
        }
    }

    /// <summary>
    /// Runs one <see cref="AgentTaskNode"/> via <see cref="AgentTaskActivity"/>, recording
    /// its <see cref="StepCompletion"/>, advancing its section to <see cref="ArtifactStatus.Draft"/>
    /// and appending its new <c>artifact-state</c> version via <see cref="WriteArtifactVersionAsync"/>,
    /// then writing the resulting checkpoint via <see cref="WriteSnapshotAsync"/> (doc 02 §5:
    /// one snapshot write per node completion).
    /// </summary>
    internal static async Task RunNodeAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, AgentTaskNode node, GraphExecutionState state, IResiliencePolicyProvider policyProvider, string? revisionNote = null)
    {
        var occurrence = state.NodeOccurrences.GetValueOrDefault(node.NodeId);
        state.NodeOccurrences[node.NodeId] = occurrence + 1;
        var correlationId = $"{context.InstanceId}::{node.NodeId}::{occurrence}";
        var taskOptions = policyProvider.GetTaskOptions(node.Retry?.ProfileName ?? LlmDefaultProfile);
        var activityInput = BuildActivityInput(input, node, correlationId, context.InstanceId, state, revisionNote);
        var result = await context.CallActivityAsync<AgentTaskActivityResult>(WorkflowActivityNames.AgentTaskActivity, activityInput, taskOptions);

        state.NodeOutputPayloads[node.NodeId] = result.OutputPayload;
        state.CompletedSteps.Add(BuildStepCompletion(context, node, correlationId, result));

        if (node.ArtifactKey is not null)
        {
            state.ArtifactStatuses[node.ArtifactKey] = ArtifactStatus.Draft;
            await WriteArtifactVersionAsync(context, input, state, node.ArtifactKey, result.OutputPayload, result.OutputHash, policyProvider);
        }

        await WriteSnapshotAsync(context, input, state, ExecutionStatus.Running, node.NodeId, policyProvider);
    }

    /// <summary>Projects an <see cref="AgentTaskNode"/> and its minted <paramref name="correlationId"/> into <see cref="AgentTaskActivity"/>'s input shape.</summary>
    internal static AgentTaskActivityInput BuildActivityInput(GraphOrchestratorInput input, AgentTaskNode node, string correlationId, string executionId, GraphExecutionState state, string? revisionNote = null) => new()
    {
        NodeId = node.NodeId,
        ArtifactKey = node.ArtifactKey,
        Role = node.Role,
        InstructionsRef = node.InstructionsRef,
        InputContractType = node.InputContractType,
        OutputContractType = node.OutputContractType,
        // S9.28: a published definition runs across many engagements (ADR-2), so the chat
        // designer cannot author a real engagement id at design time into
        // AgentTaskNode.ContextRequest.EngagementId — the orchestrator substitutes the real
        // running engagement here, the same way it already does for the sibling EngagementId
        // field below. Never caught before S9.28 because every gate/demo fixture runs the
        // single seeded ENGAGEMENT-12345 that happens to match whatever placeholder a node's
        // authored ContextRequest carried.
        ContextRequest = node.ContextRequest with { EngagementId = input.EngagementId },
        CorrelationId = correlationId,
        EngagementId = input.EngagementId,
        ExecutionId = executionId,
        UpstreamPayload = ResolveUpstreamPayload(input.Definition, node, state),
        RevisionNote = revisionNote,
        ToolRefs = node.ToolRefs,
        DynamicContextEpoch = state.DynamicContextEpoch,
        PinnedMapping = state.PinnedMappings?.GetValueOrDefault(node.Role),
        InputContract = PinnedContract(input.Definition, node.InputContractType),
        OutputContract = PinnedContract(input.Definition, node.OutputContractType),
        ToolPins = ToolPins(input.Definition, node),
        ContractBudgets = input.ContractBudgets,
        RetryProfile = node.Retry?.ProfileName,
    };

    /// <summary>
    /// What <paramref name="node"/> pins for its tools (ADR-PA42): each <see cref="AgentTaskNode.ToolContracts"/>
    /// entry with its contract refs resolved through <see cref="PinnedContract"/>, or null when the node pins
    /// none (a definition published before the pins). Read from the orchestration input, so it is replay-safe.
    /// </summary>
    internal static IReadOnlyList<McpToolPin>? ToolPins(WorkflowDefinition definition, AgentTaskNode node) =>
        node.ToolContracts?.Select(pin => new McpToolPin
        {
            ToolRef = pin.ToolRef,
            InputContract = PinnedContract(definition, pin.InputContractType),
            OutputContract = PinnedContract(definition, pin.OutputContractType),
            Writes = pin.Writes,
        }).ToList();

    /// <summary>
    /// The definition's pinned snapshot of <paramref name="contractRef"/> (ADR-E27 D15), or null when
    /// the definition embeds none under that ref: a CLR contract name, or a definition published before
    /// contracts were data. Read from the orchestration input, so it is replay-safe.
    /// </summary>
    internal static ContractSnapshot? PinnedContract(WorkflowDefinition definition, string? contractRef) =>
        contractRef is null ? null : definition.Contracts?.FirstOrDefault(c => string.Equals(c.ContractRef, contractRef, StringComparison.Ordinal));

    /// <summary>
    /// Resolves <paramref name="node"/>'s upstream Data-edge payload from
    /// <see cref="GraphExecutionState.NodeOutputPayloads"/>, or <see langword="null"/> if
    /// <paramref name="node"/> has no Data-edge predecessor (e.g. <c>gen-scope</c>, S4.1).
    /// </summary>
    internal static string? ResolveUpstreamPayload(WorkflowDefinition definition, AgentTaskNode node, GraphExecutionState state) =>
        ResolveUpstreamPayloadForNode(definition, node.NodeId, state);

    /// <summary>Builds the <see cref="StepCompletion"/> record for a finished <see cref="AgentTaskNode"/> invocation.</summary>
    internal static StepCompletion BuildStepCompletion(TaskOrchestrationContext context, AgentTaskNode node, string correlationId, AgentTaskActivityResult result) => new()
    {
        NodeId = node.NodeId,
        NodeType = node.NodeType,
        ArtifactKey = node.ArtifactKey,
        CorrelationId = correlationId,
        OutputContractType = result.OutputContractType,
        OutputHash = result.OutputHash,
        RetryCount = 0,
        CompletedAtUtc = context.CurrentUtcDateTime,
        ResolvedModel = result.ResolvedModel,
        HostBuild = result.HostBuild,
        InputContractHash = result.InputContractHash,
        OutputContractHash = result.OutputContractHash,
    };

    /// <summary>
    /// Waits up to <paramref name="window"/> (see <see cref="CascadeWaitWindow"/>) for <see cref="ArtifactUpdatedEventName"/>
    /// via the SDK's built-in <c>WaitForExternalEvent(name, timeout)</c> overload, which manages
    /// its own internal <c>CreateTimer</c>/cancellation pairing (a hand-rolled
    /// <c>Task.WhenAny</c> + <c>CreateTimer</c> + <c>CancellationTokenSource.Cancel</c> races a
    /// <c>TimerFired</c> history replay against the already-cancelled timer task and throws
    /// <see cref="InvalidOperationException"/>). Returns the changed section key, or
    /// <c>null</c> if the window elapses first.
    /// </summary>
    internal static async Task<string?> TryWaitForArtifactUpdateAsync(TaskOrchestrationContext context, TimeSpan window)
    {
        try
        {
            return await context.WaitForExternalEvent<string>(ArtifactUpdatedEventName, window);
        }
        catch (TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>Calls <see cref="WorkflowActivityNames.EvaluateCascadeActivity"/> for <paramref name="changedArtifact"/> against the execution's current section statuses, under <see cref="PureActivityProfile"/>.</summary>
    internal static Task<CascadeActivityResponse> EvaluateCascadeAsync(TaskOrchestrationContext context, WorkflowDefinition definition, GraphExecutionState state, string changedArtifact, IResiliencePolicyProvider policyProvider)
    {
        var request = new CascadeActivityRequest
        {
            Definition = definition,
            Request = new CascadeEvalRequestPayload
            {
                ExecutionId = context.InstanceId,
                ChangedArtifact = changedArtifact,
                CurrentArtifactStatuses = state.ArtifactStatuses,
            },
        };

        return context.CallActivityAsync<CascadeActivityResponse>(WorkflowActivityNames.EvaluateCascadeActivity, request, policyProvider.GetTaskOptions(PureActivityProfile));
    }

    /// <summary>
    /// Re-runs every <see cref="AgentTaskNode"/> whose section appears in
    /// <paramref name="downstreamArtifacts"/>, in the order given (already topological per
    /// doc 03 §3). <paramref name="revisionNote"/> threads a gate rejection's note (doc 06
    /// §13, S4.6) onto each regenerated node's <see cref="AgentTaskActivityInput.RevisionNote"/>.
    /// </summary>
    internal static async Task RegenerateDownstreamAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, IReadOnlyList<string> downstreamArtifacts, IResiliencePolicyProvider policyProvider, string? revisionNote = null)
    {
        var nodesByArtifact = input.Definition.Nodes
            .OfType<AgentTaskNode>()
            .Where(node => node.ArtifactKey is not null)
            .ToDictionary(node => node.ArtifactKey!, StringComparer.Ordinal);

        foreach (var section in downstreamArtifacts.Where(nodesByArtifact.ContainsKey))
        {
            await RunNodeAsync(context, input, nodesByArtifact[section], state, policyProvider, revisionNote);
        }
    }

    /// <summary>
    /// Calls <see cref="WorkflowActivityNames.ArtifactStateActivity"/> to append
    /// <paramref name="sectionKey"/>'s next version (doc 02 §2-3), advancing
    /// <see cref="GraphExecutionState.ArtifactVersions"/> from 0 so the first write for a
    /// section is version 1, never derived from wall-clock time. Records the written
    /// version's ref in <see cref="GraphExecutionState.SectionRefs"/> (S4.6, doc 06 §9). The write
    /// runs under <see cref="StorageProfile"/>: a retry re-writes the same version, so it converges.
    /// </summary>
    internal static async Task WriteArtifactVersionAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, string sectionKey, string content, string contentHash, IResiliencePolicyProvider policyProvider)
    {
        var version = (state.ArtifactVersions.GetValueOrDefault(sectionKey)) + 1;
        state.ArtifactVersions[sectionKey] = version;

        var request = new ArtifactStateActivityRequest
        {
            ExecutionId = context.InstanceId,
            EngagementId = input.EngagementId,
            ArtifactKey = sectionKey,
            Version = version,
            Content = content,
            ContentHash = contentHash,
            UpdatedAtUtc = context.CurrentUtcDateTime,
        };

        var response = await context.CallActivityAsync<ArtifactStateActivityResponse>(WorkflowActivityNames.ArtifactStateActivity, request, policyProvider.GetTaskOptions(StorageProfile));
        state.SectionRefs[sectionKey] = response.SectionRef;
    }

    /// <summary>
    /// Calls <see cref="WorkflowActivityNames.SnapshotStateActivity"/> with the
    /// <see cref="ExecutionSnapshot"/> built from <paramref name="state"/> at its current
    /// <see cref="GraphExecutionState.Sequence"/>, advancing the counter <b>before</b> the write is
    /// awaited (doc 02 §5: sequence is the orchestrator's own checkpoint counter, never wall-clock).
    /// Under fan-out a sibling node can complete while this write is in flight; reserving the number
    /// synchronously gives it the next one instead of this one (review-01 ENG-02).
    /// </summary>
    internal static async Task WriteSnapshotAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, ExecutionStatus status, string? currentNodeId, IResiliencePolicyProvider policyProvider, string? pausedAtGateId = null, string? failureClassification = null, ExecutionFailureDetail? failureDetail = null)
    {
        var snapshot = BuildSnapshot(context, input, state, status, currentNodeId, pausedAtGateId, failureClassification, failureDetail);
        state.Sequence++;
        var taskOptions = policyProvider.GetTaskOptions(SnapshotPersistenceProfile);
        await context.CallActivityAsync<SnapshotActivityResponse>(WorkflowActivityNames.SnapshotStateActivity, snapshot, taskOptions);
    }

    /// <summary>Projects <paramref name="state"/> into the <see cref="ExecutionSnapshot"/> for the current checkpoint (doc 02 §2, §5).</summary>
    internal static ExecutionSnapshot BuildSnapshot(TaskOrchestrationContext context, GraphOrchestratorInput input, GraphExecutionState state, ExecutionStatus status, string? currentNodeId, string? pausedAtGateId = null, string? failureClassification = null, ExecutionFailureDetail? failureDetail = null) => new()
    {
        ExecutionId = context.InstanceId,
        EngagementId = input.EngagementId,
        WorkflowId = input.Definition.WorkflowId,
        DefinitionVersion = input.Definition.DefinitionVersion,
        Sequence = state.Sequence,
        Status = status,
        CurrentNodeId = currentNodeId,
        PausedAtGateId = pausedAtGateId,
        FailureClassification = failureClassification,
        FailureDetail = failureDetail,
        SkippedNodeIds = state.SkippedNodeIds.Count > 0 ? [.. state.SkippedNodeIds] : null,
        Artifacts = new Dictionary<string, ArtifactStatus>(state.ArtifactStatuses),
        CompletedSteps = [.. state.CompletedSteps],
        Decisions = [.. state.Decisions],
        ApprovedSnapshotRefs = new Dictionary<string, string>(state.ApprovedSnapshotRefs),
        CheckpointedAtUtc = context.CurrentUtcDateTime,
        InitiatedBy = input.InitiatedBy,
        RunId = input.RunId,
        StartedAtUtc = state.StartedAtUtc,
        DynamicContextEpoch = state.DynamicContextEpoch,
        DynamicContextHash = state.DynamicContextHash,
        ExecutionMode = input.Definition.Mode,
        WorkItemId = input.WorkItemId,
        ContractBudgetsVersion = input.ContractBudgetsVersion,
    };

    /// <summary>
    /// Writes a dispatcher child's <b>sequence-0</b> snapshot before its walk begins (ADR-PA26), and
    /// does nothing for any other execution.
    /// <para>
    /// Sequence 0 is the pre-start projection slot, and for a normal run the Host's
    /// <c>OrchestrationFactory</c> fills it (S4.7a, doc 02 §5) — which is why
    /// <see cref="GraphExecutionState.Sequence"/> starts at 1. A dispatcher child bypasses that
    /// factory entirely: it is spawned by <see cref="DispatcherOrchestrator"/>, so nothing wrote its
    /// slot and the child stayed invisible in the projection until its first node completed — the
    /// S13.70 shape, a run that exists but cannot be seen. This fills the same slot by the same
    /// path: <see cref="WorkflowActivityNames.SnapshotStateActivity"/>, from an activity, never
    /// orchestrator-body I/O.
    /// </para>
    /// <para>
    /// A non-blank <see cref="GraphOrchestratorInput.WorkItemId"/> is what identifies a child —
    /// the same discriminator <see cref="EnsureSupported"/> already uses, so the two cannot drift.
    /// </para>
    /// </summary>
    internal static async Task WriteChildStartSnapshotAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, DateTime startedAtUtc, IResiliencePolicyProvider policyProvider)
    {
        if (string.IsNullOrWhiteSpace(input.WorkItemId))
        {
            return;
        }

        var state = new GraphExecutionState
        {
            StartedAtUtc = startedAtUtc,
            DynamicContextEpoch = input.DynamicContextEpoch,
            DynamicContextHash = input.DynamicContextHash,
            Sequence = 0,
        };

        await WriteSnapshotAsync(context, input, state, ExecutionStatus.Running, currentNodeId: null, policyProvider);
    }

    /// <summary>
    /// Runs a <see cref="HumanGateNode"/> to completion (doc 06 §3-§7, §13, S4.6): opens
    /// an approval request, checkpoints <see cref="ExecutionStatus.PausedAtGate"/>, waits
    /// for the decision, then either records approvals or runs the rejection's
    /// rollback/regeneration cascade. If <see cref="HumanGateNode.ReapproveOnCascade"/> is
    /// <see langword="true"/> (the default), a rejection loops back to re-open the same
    /// gate for the regenerated sections; otherwise the gate exits without re-approval
    /// (a PoC interpretation — doc 06 does not fully specify this case).
    /// </summary>
    internal static async Task RunGateAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, HumanGateNode gate, GraphExecutionState state, IRollbackPlanner rollbackPlanner, IResiliencePolicyProvider policyProvider)
    {
        while (true)
        {
            var approvalRequest = await OpenGateAsync(context, input, gate, state, policyProvider);
            await WriteSnapshotAsync(context, input, state, ExecutionStatus.PausedAtGate, gate.NodeId, policyProvider, gate.NodeId);

            var decision = await DecideAsync(context, gate, approvalRequest, policyProvider);
            state.Decisions.Add(decision);
            state.NodeOutputPayloads[gate.NodeId] = GateOutput(decision);

            if (decision.Kind == DecisionKind.Approve)
            {
                RecordApprovals(state);
                await WriteSnapshotAsync(context, input, state, ExecutionStatus.Running, gate.NodeId, policyProvider);
                return;
            }

            await HandleRejectionAsync(context, input, gate, decision, state, rollbackPlanner, policyProvider);

            if (!gate.ReapproveOnCascade)
            {
                await WriteSnapshotAsync(context, input, state, ExecutionStatus.Running, gate.NodeId, policyProvider);
                return;
            }
        }
    }

    /// <summary>
    /// The gate's node output (ADR-E27 D13): its latest decision as <c>frontier/gate-decision/1.0</c>,
    /// so a data edge from the gate carries who decided what. Built from the decision event, so it is
    /// replay-safe.
    /// </summary>
    internal static string GateOutput(HitlDecision decision) =>
        System.Text.Encoding.UTF8.GetString(CanonicalProfile.SerializeCanonical(GateDecision.From(decision)));

    /// <summary>
    /// Calls <see cref="WorkflowActivityNames.RequestApprovalActivity"/> to open
    /// <paramref name="gate"/>'s approval request at its current
    /// <see cref="GraphExecutionState.GateOccurrences"/> count, then increments it for any
    /// re-entry after rollback (doc 06 §4, §9, §13). The open is an upsert of the same request, so it
    /// runs under <see cref="StorageProfile"/>.
    /// </summary>
    internal static Task<ApprovalRequest> OpenGateAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, HumanGateNode gate, GraphExecutionState state, IResiliencePolicyProvider policyProvider)
    {
        var occurrence = state.GateOccurrences.GetValueOrDefault(gate.NodeId);
        state.GateOccurrences[gate.NodeId] = occurrence + 1;

        var request = new GateOpenRequest
        {
            ExecutionId = context.InstanceId,
            EngagementId = input.EngagementId,
            GateId = gate.NodeId,
            GateKind = gate.GateKind,
            ApproverRoles = gate.ApproverRoles,
            SectionRefs = new Dictionary<string, string>(state.SectionRefs),
            Occurrence = occurrence,
            TimeoutMinutes = gate.TimeoutMinutes,
            RequestedAtUtc = context.CurrentUtcDateTime,
        };

        return context.CallActivityAsync<ApprovalRequest>(WorkflowActivityNames.RequestApprovalActivity, request, policyProvider.GetTaskOptions(StorageProfile));
    }

    /// <summary>
    /// Waits for <paramref name="gate"/>'s decision (doc 06 §3, §7), looping past any
    /// <see cref="DecisionKind.Escalate"/> the approver themselves submits — escalation
    /// re-routes and reminds, it never auto-decides, so the gate keeps waiting on the
    /// same decision task.
    /// </summary>
    internal static async Task<HitlDecision> DecideAsync(TaskOrchestrationContext context, HumanGateNode gate, ApprovalRequest approvalRequest, IResiliencePolicyProvider policyProvider)
    {
        var eventName = GateEventName(gate.NodeId);
        var decision = await WaitForGateDecisionAsync(context, gate, eventName, approvalRequest, policyProvider);

        while (true)
        {
            if (IsStale(decision, approvalRequest))
            {
                decision = await context.WaitForExternalEvent<HitlDecision>(eventName);
                continue;
            }

            if (decision.Kind != DecisionKind.Escalate)
            {
                return decision;
            }

            await EscalateAsync(context, approvalRequest, policyProvider);
            decision = await context.WaitForExternalEvent<HitlDecision>(eventName);
        }
    }

    /// <summary>
    /// Whether <paramref name="decision"/> answers a different visit of this gate. A decision
    /// names its request (<see cref="HitlDecision.RequestId"/>, doc 06 §9) but the event name
    /// carries only the gate id, so doc 12 §8's re-raise of an earlier visit's decision can
    /// reach a later visit's wait — it must never satisfy it (K5: every visit is decided on
    /// its own). Pure comparison, so replay-safe: no activity, no history.
    /// </summary>
    internal static bool IsStale(HitlDecision decision, ApprovalRequest approvalRequest) =>
        !string.Equals(decision.RequestId, approvalRequest.Id, StringComparison.Ordinal);

    /// <summary>
    /// Waits for <paramref name="eventName"/> up to <see cref="HumanGateNode.TimeoutMinutes"/>
    /// (<c>0</c> = no escalation, doc 06 §3); on timeout, calls
    /// <see cref="WorkflowActivityNames.EscalateApprovalActivity"/> (doc 06 §7) and then
    /// waits indefinitely for the same decision task.
    /// </summary>
    internal static async Task<HitlDecision> WaitForGateDecisionAsync(TaskOrchestrationContext context, HumanGateNode gate, string eventName, ApprovalRequest approvalRequest, IResiliencePolicyProvider policyProvider)
    {
        if (gate.TimeoutMinutes <= 0)
        {
            return await context.WaitForExternalEvent<HitlDecision>(eventName);
        }

        try
        {
            return await context.WaitForExternalEvent<HitlDecision>(eventName, TimeSpan.FromMinutes(gate.TimeoutMinutes));
        }
        catch (TaskCanceledException)
        {
            await EscalateAsync(context, approvalRequest, policyProvider);
            return await context.WaitForExternalEvent<HitlDecision>(eventName);
        }
    }

    /// <summary>Calls <see cref="WorkflowActivityNames.EscalateApprovalActivity"/> to mark <paramref name="approvalRequest"/> escalated (doc 06 §7), under <see cref="StorageProfile"/>: the escalation is a guarded transition, so a re-run converges.</summary>
    internal static Task<ApprovalRequest> EscalateAsync(TaskOrchestrationContext context, ApprovalRequest approvalRequest, IResiliencePolicyProvider policyProvider) =>
        context.CallActivityAsync<ApprovalRequest>(WorkflowActivityNames.EscalateApprovalActivity, approvalRequest, policyProvider.GetTaskOptions(StorageProfile));

    /// <summary>Builds a <see cref="HumanGateNode"/>'s decision external event name (doc 06 §3): <c>Gate:{gateId}</c>.</summary>
    internal static string GateEventName(string gateId) => $"{GateEventNamePrefix}{gateId}";

    /// <summary>On <see cref="DecisionKind.Approve"/> (doc 06 §3): every <see cref="ArtifactStatus.Draft"/> section becomes <see cref="ArtifactStatus.Approved"/> and its current ref is captured into <see cref="GraphExecutionState.ApprovedSnapshotRefs"/>.</summary>
    internal static void RecordApprovals(GraphExecutionState state)
    {
        foreach (var section in state.ArtifactStatuses.Keys.Where(section => state.ArtifactStatuses[section] == ArtifactStatus.Draft).ToList())
        {
            state.ArtifactStatuses[section] = ArtifactStatus.Approved;
            state.ApprovedSnapshotRefs[section] = state.SectionRefs[section];
        }
    }

    /// <summary>
    /// On <see cref="DecisionKind.Reject"/> (doc 06 §6, §13): plans the restore/regenerate
    /// split via <see cref="IRollbackPlanner"/>, repoints the restore set's section
    /// pointers, marks the invalid set <see cref="ArtifactStatus.Regenerating"/>, and
    /// regenerates it with the rejection's note threaded onto each agent's
    /// <see cref="AgentTaskActivityInput.RevisionNote"/>.
    /// </summary>
    internal static async Task HandleRejectionAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, HumanGateNode gate, HitlDecision decision, GraphExecutionState state, IRollbackPlanner rollbackPlanner, IResiliencePolicyProvider policyProvider)
    {
        var rollbackTargetArtifact = ResolveRollbackTargetArtifact(input.Definition, gate);
        var cascade = await EvaluateCascadeAsync(context, input.Definition, state, rollbackTargetArtifact, policyProvider);
        var plan = rollbackPlanner.Plan(rollbackTargetArtifact, cascade.DownstreamArtifacts, state.ApprovedSnapshotRefs);

        await RestoreArtifactsAsync(context, input, plan.RestoreSet, state, policyProvider);
        MarkInvalidSetRegenerating(state, plan.InvalidSet);
        await RegenerateDownstreamAsync(context, input, state, plan.InvalidSet, policyProvider, decision.Notes);
    }

    /// <summary>Resolves <paramref name="gate"/>'s <see cref="HumanGateNode.RollbackToNodeId"/> to its <see cref="WorkflowNode.ArtifactKey"/> (doc 06 §6); reject-in-place (<see langword="null"/>) is unsupported by the PoC orchestrator.</summary>
    internal static string ResolveRollbackTargetArtifact(WorkflowDefinition definition, HumanGateNode gate)
    {
        var targetNode = gate.RollbackToNodeId is null
            ? null
            : definition.Nodes.FirstOrDefault(node => node.NodeId == gate.RollbackToNodeId);

        return targetNode?.ArtifactKey
            ?? throw new ContractViolationException(nameof(HumanGateNode), [$"Gate '{gate.NodeId}' rejected with no resolvable RollbackToNodeId/ArtifactKey; reject-in-place is unsupported by the PoC orchestrator."]);
    }

    /// <summary>Calls <see cref="WorkflowActivityNames.RestoreArtifactsActivity"/> for every section in <paramref name="restoreSet"/>, updating <see cref="GraphExecutionState.SectionRefs"/> from the response (doc 06 §6), under <see cref="StorageProfile"/>: a restore repoints at the same version, so a re-run converges.</summary>
    internal static async Task RestoreArtifactsAsync(TaskOrchestrationContext context, GraphOrchestratorInput input, IReadOnlyDictionary<string, string> restoreSet, GraphExecutionState state, IResiliencePolicyProvider policyProvider)
    {
        foreach (var (section, restoreRef) in restoreSet)
        {
            var request = new ArtifactRestoreActivityRequest
            {
                EngagementId = input.EngagementId,
                RestoreRef = restoreRef,
                RestoredAtUtc = context.CurrentUtcDateTime,
            };

            var response = await context.CallActivityAsync<ArtifactStateActivityResponse>(WorkflowActivityNames.RestoreArtifactsActivity, request, policyProvider.GetTaskOptions(StorageProfile));
            state.SectionRefs[section] = response.SectionRef;
        }
    }

    /// <summary>Marks every section in <paramref name="invalidSet"/> <see cref="ArtifactStatus.Regenerating"/> (doc 03 §9, doc 06 §6) ahead of <see cref="RegenerateDownstreamAsync"/>.</summary>
    internal static void MarkInvalidSetRegenerating(GraphExecutionState state, IReadOnlyList<string> invalidSet)
    {
        foreach (var section in invalidSet)
        {
            state.ArtifactStatuses[section] = ArtifactStatus.Regenerating;
        }
    }
}
