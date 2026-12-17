using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>S13.316 (ADR-PA58): the typed refusal a consumer maps to its 409.</summary>
public sealed class PublishEvidenceMissingExceptionTests
{
    [Fact]
    public void Constructor_ProposalAndHash_CarriesBoth_AndSaysHowToRecover()
    {
        var ex = new PublishEvidenceMissingException("prop-1", "sha256:abc");

        Assert.Equal("prop-1", ex.ProposalId);
        Assert.Equal("sha256:abc", ex.DefinitionHash);
        Assert.Equal(
            "Proposal prop-1 has no passing sandbox test run of its revision in the last 7 days, so it cannot be approved. Run the unchanged draft in the sandbox, then approve again.",
            ex.Message);
    }

    [Fact]
    public void IsAnInvalidOperationException_SoExistingRefusalMappingsStillCatchIt()
    {
        Assert.IsAssignableFrom<InvalidOperationException>(new PublishEvidenceMissingException("prop-1", "sha256:abc"));
    }

    [Fact]
    public void Ca1032Constructors_CarryNoProposalOrHash()
    {
        var inner = new InvalidOperationException("inner");
        PublishEvidenceMissingException[] all = [new(), new("message"), new("message", inner)];

        Assert.All(all, ex => Assert.Null(ex.ProposalId ?? ex.DefinitionHash));
        Assert.Equal("message", all[1].Message);
        Assert.Same(inner, all[2].InnerException);
    }
}
