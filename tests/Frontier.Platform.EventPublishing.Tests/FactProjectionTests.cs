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
    public void Resolve_AnObjectValue_ReturnsItWhole() =>
        Assert.Equal(JsonValueKind.Object, FactProjection.Resolve(FactProjection.SourceOf(EventSamples.ByRefOutput()), "rejected")!.Value.ValueKind);
}
