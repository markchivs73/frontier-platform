namespace Frontier.Platform.Audit.Tests;

/// <summary>S13.334 item 5: the typed not-found verify throws in place of a bare <see cref="InvalidOperationException"/>.</summary>
public sealed class AuditRecordNotFoundExceptionTests
{
    [Fact]
    public void For_NamesTheExecutionAndEngagement()
    {
        var ex = AuditRecordNotFoundException.For("eng-1::wf-1", "eng-1");

        Assert.Equal("eng-1::wf-1", ex.ExecutionId);
        Assert.Equal("eng-1", ex.EngagementId);
        Assert.Contains("'eng-1::wf-1'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("'eng-1'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCa1032Constructors_LeaveTheIdsEmpty()
    {
        var inner = new InvalidOperationException("inner");
        AuditRecordNotFoundException[] built = [new(), new("message"), new("message", inner)];

        Assert.All(built, ex => Assert.Equal((string.Empty, string.Empty), (ex.ExecutionId, ex.EngagementId)));
        Assert.Equal("message", built[1].Message);
        Assert.Same(inner, built[2].InnerException);
    }
}
