using Frontier.Platform.Workflow.Compiler.Storage;

namespace Frontier.Platform.Workflow.Compiler;

/// <summary>
/// Consumer S13.316 (ADR-PA58; the S13.244 brief's D1, D3 and D4, decided by Mark 2026-12-16): the sandbox
/// test run that lets <see cref="DefinitionLifecycleService.ApproveAsync"/> publish a revision. A run stands
/// as evidence when it completed and succeeded in either gate mode (a null, pre-S9.85 status never passes),
/// it ran the proposed definition, and it completed inside the sandbox retention window.
/// </summary>
internal static class PublishTestRunEvidence
{
    /// <summary>The window a run can stand as evidence: the sandbox retention (doc 13 §5, 7 days).</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromSeconds(TestRunDocument.SandboxRetentionSeconds);

    /// <summary>The latest run, by completion time, that passes, binds and completed inside <see cref="Window"/>; null when none does.</summary>
    internal static TestRunDocument? Select(
        IEnumerable<TestRunDocument> runs, string draftRevision, string definitionHash, DateTime nowUtc)
    {
        var cutoff = nowUtc - Window;
        return runs
            .Where(run => Passes(run) && BindsTo(run, draftRevision, definitionHash) && run.CompletedAtUtc >= cutoff)
            .MaxBy(run => run.CompletedAtUtc);
    }

    /// <summary>A run passes only when its status is <c>completed</c> and it succeeded.</summary>
    internal static bool Passes(TestRunDocument run) =>
        string.Equals(run.Status, TestRunStatus.Completed, StringComparison.Ordinal) && run.Success;

    /// <summary>
    /// A run stamped with a definition hash binds when the hash matches. One started before the stamp binds by
    /// draft revision, which is exact because every save mints a new revision.
    /// </summary>
    internal static bool BindsTo(TestRunDocument run, string draftRevision, string definitionHash) =>
        run.DefinitionHash is { } hash
            ? string.Equals(hash, definitionHash, StringComparison.Ordinal)
            : string.Equals(run.DraftRevision, draftRevision, StringComparison.Ordinal);
}
