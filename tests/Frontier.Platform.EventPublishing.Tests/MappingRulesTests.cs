namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>
/// ADR-E17 drift guard 1 made structural: every mapping value is a name or a dotted path of names,
/// so there is no syntax a condition, filter or expression could be written in.
/// </summary>
public sealed class MappingRulesTests
{
    [Theory]
    [InlineData("supplier.upload.validated", true)]
    [InlineData("approval_recorded", true)]
    [InlineData("frontier.execution.completed", false)]
    [InlineData("Supplier.Upload", false)]
    [InlineData("supplier..upload", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsEventName_AcceptsDottedLowercaseOutsideTheReservedPrefix(string? value, bool expected) =>
        Assert.Equal(expected, MappingRules.IsEventName(value));

    [Theory]
    [InlineData("rows", true)]
    [InlineData("rejected_count", true)]
    [InlineData("rejected.count", false)]
    [InlineData("Rows", false)]
    [InlineData(null, false)]
    public void IsFieldName_AcceptsOneSnakeCaseSegment(string? value, bool expected) =>
        Assert.Equal(expected, MappingRules.IsFieldName(value));

    [Theory]
    [InlineData("row_count", true)]
    [InlineData("rejected.count", true)]
    [InlineData("supplierId", true)]
    [InlineData("supplier-id", true)]
    [InlineData("row count", false)]
    [InlineData("items[0].sku", false)]
    [InlineData("status == 'rejected' ? reason : null", false)]
    [InlineData("$.rows", false)]
    [InlineData("rows.*", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSourcePath_AcceptsPropertyNamesOnly(string? value, bool expected) =>
        Assert.Equal(expected, MappingRules.IsSourcePath(value));

    [Theory]
    [InlineData("events/supplier-upload-validated/1.0", true)]
    [InlineData("schemas/record-batch/12.3", true)]
    [InlineData("supplier-upload-validated/1", false)]
    [InlineData("events/Upload/1.0", false)]
    [InlineData("1.0", false)]
    [InlineData("events/upload/1", false)]
    [InlineData("events/upload/1.0.0", false)]
    [InlineData("events//1.0", false)]
    [InlineData("events/upload/1.x", false)]
    [InlineData("events/up_load.v-2/1.0", true)]
    [InlineData("events/up!load/1.0", false)]
    [InlineData(null, false)]
    public void IsSchemaRef_AcceptsTheAdrE2Convention(string? value, bool expected) =>
        Assert.Equal(expected, MappingRules.IsSchemaRef(value));
}
