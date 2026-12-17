using Frontier.Platform.Workflow.Compiler.Storage;
using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>S13.316 (ADR-PA58): the rule that picks the sandbox run standing as a revision's publish evidence.</summary>
public sealed class PublishTestRunEvidenceTests
{
    private const string Revision = "rev-1";
    private const string Hash = "sha256:draft";
    private static readonly DateTime Now = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    private static TestRunDocument Run(DateTime? completedAtUtc, string? hash = Hash) =>
        PassingTestRun.Of("wf", Revision, hash) with { CompletedAtUtc = completedAtUtc };

    [Fact]
    public void Select_SeveralPassingRuns_PicksTheLatestByCompletionTime()
    {
        var older = Run(Now.AddDays(-2));
        var newer = Run(Now.AddHours(-1));

        Assert.Same(newer, PublishTestRunEvidence.Select([older, newer], Revision, Hash, Now));
    }

    [Fact]
    public void Select_RunCompletedExactlyAtTheWindowEdge_Counts_AndOneMillisecondEarlier_DoesNot()
    {
        var edge = Run(Now - PublishTestRunEvidence.Window);
        var outside = Run(Now - PublishTestRunEvidence.Window - TimeSpan.FromMilliseconds(1));

        Assert.Same(edge, PublishTestRunEvidence.Select([edge], Revision, Hash, Now));
        Assert.Null(PublishTestRunEvidence.Select([outside], Revision, Hash, Now));
    }

    [Fact]
    public void Select_PassingRunWithNoCompletionTime_IsNotEvidence()
    {
        Assert.Null(PublishTestRunEvidence.Select([Run(null)], Revision, Hash, Now));
    }

    [Fact]
    public void Window_IsTheSandboxRetention_SevenDays()
    {
        Assert.Equal(TimeSpan.FromDays(7), PublishTestRunEvidence.Window);
    }

    [Theory]
    [InlineData(Hash, "rev-other", true)]
    [InlineData("sha256:other", Revision, false)]
    [InlineData(null, Revision, true)]
    [InlineData(null, "rev-other", false)]
    public void BindsTo_HashWhenStamped_ElseRevision(string? runHash, string runRevision, bool binds)
    {
        var run = PassingTestRun.Of("wf", runRevision, runHash);

        Assert.Equal(binds, PublishTestRunEvidence.BindsTo(run, Revision, Hash));
    }

    [Theory]
    [InlineData(TestRunStatus.Completed, true, true)]
    [InlineData(TestRunStatus.Completed, false, false)]
    [InlineData(TestRunStatus.Failed, true, false)]
    [InlineData(null, true, false)]
    public void Passes_OnlyCompletedAndSucceeded(string? status, bool success, bool passes)
    {
        var run = PassingTestRun.Of("wf", Revision) with { Status = status, Success = success };

        Assert.Equal(passes, PublishTestRunEvidence.Passes(run));
    }
}
