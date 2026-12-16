using Frontier.Platform.Workflow.Compiler.Storage;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>Design turns for the S13.224 persistence tests and the S13.383 archive tests.</summary>
internal static class DesignTurnFixture
{
    /// <summary>A turn on <paramref name="workflowId"/> carrying one resolved and one unresolved mention.</summary>
    public static DesignTurnDocument WithMentions(string workflowId) => new()
    {
        Id = $"{workflowId}:turn:1",
        WorkflowId = workflowId,
        DraftId = $"{workflowId}:draft",
        TurnNumber = 1,
        DesignerId = "user:mark",
        CreatedAtUtc = new DateTime(2026, 11, 5, 9, 30, 0, DateTimeKind.Utc),
        DesignerMessage = "Use @agent:drafter and @tool:missing",
        DraftRevisionAtTurn = "rev-0",
        Mentions =
        [
            new ValidatedMention { Kind = MentionKind.AgentRole, Ref = "drafter", Resolved = true },
            new ValidatedMention { Kind = MentionKind.McpTool, Ref = "missing", Resolved = false },
        ],
    };

    /// <summary>S13.383: a plain turn numbered <paramref name="number"/> on <c>wf-x</c>.</summary>
    public static DesignTurnDocument Turn(int number) => new()
    {
        Id = $"wf-x:turn:{number}",
        WorkflowId = "wf-x",
        DraftId = "wf-x:draft",
        TurnNumber = number,
        DesignerId = "user:designer",
        CreatedAtUtc = new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc),
        DesignerMessage = "add a step",
        DraftRevisionAtTurn = "rev-0",
    };

    /// <summary>S13.383: published version <paramref name="number"/> of <c>wf-x</c>, referencing no turn.</summary>
    public static DefinitionVersionDocument Version(int number) => new()
    {
        Id = $"wf-x:v{number}",
        WorkflowId = "wf-x",
        State = "published",
        DefinitionVersion = number,
        DefinitionHash = $"sha256:v{number}",
        Definition = WorkflowDefinitionFixture.MinimalDefinition(),
        ProposedBy = "user:proposer",
        ApprovedBy = "user:approver",
        ProposedUtc = new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc),
        ApprovedUtc = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc),
        ValidationReportRef = "report-1",
    };
}
