using Frontier.Platform.Workflow.Compiler.Storage;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>S13.316: sandbox run documents for approval tests, passing unless a test changes them.</summary>
internal static class PassingTestRun
{
    /// <summary>
    /// A run of <paramref name="draftRevision"/> that completed and succeeded an hour ago. With no
    /// <paramref name="definitionHash"/> it binds by revision, as a run started before the hash was stamped does.
    /// </summary>
    internal static TestRunDocument Of(string workflowId, string draftRevision, string? definitionHash = null) => new()
    {
        Id = $"{workflowId}:testrun:{Guid.NewGuid()}",
        WorkflowId = workflowId,
        TestRunId = $"run-{Guid.NewGuid():N}",
        EngagementId = "SANDBOX-test",
        DraftRevision = draftRevision,
        DefinitionHash = definitionHash,
        StartedAtUtc = DateTime.UtcNow.AddHours(-2),
        CompletedAtUtc = DateTime.UtcNow.AddHours(-1),
        GateMode = nameof(TestRunGateMode.AutoApprove),
        Status = TestRunStatus.Completed,
        Success = true,
        NodeSteps = [],
        ValidatorFindings = [],
        CostMetrics = new Dictionary<string, string>(),
        GateDecisions = [],
        Ttl = TestRunDocument.SandboxRetentionSeconds,
    };
}
