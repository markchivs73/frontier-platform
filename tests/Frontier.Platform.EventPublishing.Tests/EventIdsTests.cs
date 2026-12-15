namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>At-least-once delivery needs ids a redelivered copy repeats exactly.</summary>
public sealed class EventIdsTests
{
    [Fact]
    public void For_SameFactAndType_IsTheSameId() =>
        Assert.Equal(EventIds.For("fact-1", "supplier.upload.validated"), EventIds.For("fact-1", "supplier.upload.validated"));

    [Fact]
    public void For_OneFactTwoEventTypes_AreDifferentIds() =>
        Assert.NotEqual(EventIds.For("fact-1", "a.b"), EventIds.For("fact-1", "a.c"));

    [Fact]
    public void For_IsLowercaseHexSha256() =>
        Assert.True(EventIds.IsEventId(EventIds.For("fact-1", "a.b")));

    [Theory]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("3A7375C98DFDDAE4A198C22BFF826FD62B55D3270592D13CF5EE951E6383F01D")]
    [InlineData("3a7375c98dfddae4a198c22bff826fd62b55d3270592d13cf5ee951e6383f0zz")]
    public void IsEventId_RejectsAnythingButLowercaseHex64(string? value) =>
        Assert.False(EventIds.IsEventId(value));
}
