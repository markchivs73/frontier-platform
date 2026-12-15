using System.Text.Json;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>
/// The field projection: renames out of what was recorded, and only that — the inline payload or
/// the facts beside a ref, never the staged bytes (ADR-E17 drift guard 2).
/// </summary>
public sealed class FactProjectionTests
{
    [Fact]
    public void SourceOf_InlineOutput_IsThePayload() =>
        Assert.Equal("product_upload", FactProjection.SourceOf(EventSamples.InlineOutput())!.Value.GetProperty("category").GetString());

    [Fact]
    public void SourceOf_ByRefOutput_IsTheFactsBesideTheRef() =>
        Assert.Equal(4812, FactProjection.SourceOf(EventSamples.ByRefOutput())!.Value.GetProperty("row_count").GetInt32());

    [Fact]
    public void SourceOf_NoOutput_IsNull() => Assert.Null(FactProjection.SourceOf(null));

    [Fact]
    public void Project_RenamesNestedValues_InOrdinalFieldOrder()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["rows"] = "row_count", ["rejected_count"] = "rejected.count" };

        var projected = FactProjection.Project(FactProjection.SourceOf(EventSamples.ByRefOutput()), fields);

        Assert.Equal("""{"rejected_count":3,"rows":4812}""", projected!.Value.GetRawText());
    }

    [Fact]
    public void Project_MissingPath_IsLeftOut()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["rows"] = "row_count", ["supplier"] = "supplier.name" };

        var projected = FactProjection.Project(FactProjection.SourceOf(EventSamples.ByRefOutput()), fields);

        Assert.Equal("""{"rows":4812}""", projected!.Value.GetRawText());
    }

    [Fact]
    public void Project_NothingResolves_IsNull()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["supplier"] = "supplier" };

        Assert.Null(FactProjection.Project(null, fields));
    }

    [Fact]
    public void Resolve_ThroughANonObject_IsNull() =>
        Assert.Null(FactProjection.Resolve(EventSamples.Json("""{"row_count":4812}"""), "row_count.value"));

    [Fact]
    public void Resolve_AnObjectValue_IsNull_SoNoSubtreeIsCopied() =>
        Assert.Null(FactProjection.Resolve(FactProjection.SourceOf(EventSamples.ByRefOutput()), "rejected"));

    [Fact]
    public void Resolve_AnArrayValue_IsNull_SoNoSubtreeIsCopied() =>
        Assert.Null(FactProjection.Resolve(EventSamples.Json("""{"rows":[{"sku":"A-1"}]}"""), "rows"));

    [Theory]
    [InlineData("""{"v":"text"}""", JsonValueKind.String)]
    [InlineData("""{"v":4812}""", JsonValueKind.Number)]
    [InlineData("""{"v":true}""", JsonValueKind.True)]
    [InlineData("""{"v":null}""", JsonValueKind.Null)]
    public void Resolve_AScalarValue_ReturnsIt(string json, JsonValueKind expected) =>
        Assert.Equal(expected, FactProjection.Resolve(EventSamples.Json(json), "v")!.Value.ValueKind);

    [Fact]
    public void Project_InlinePayloadSubtree_IsNotCopiedIntoTheEvent()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["rows"] = "rows", ["count"] = "count" };

        var projected = FactProjection.Project(EventSamples.Json("""{"count":2,"rows":[{"sku":"A-1"},{"sku":"B-2"}]}"""), fields);

        Assert.Equal("""{"count":2}""", projected!.Value.GetRawText());
    }
}
