using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Frontier.Platform.Serialization;

namespace Frontier.Platform.Audit.Tests;

/// <summary>S13.334 item 6: the hash-link projection the headless append's anchor reads instead of whole records.</summary>
public sealed class AuditChainLinkTests
{
    [Fact]
    public void Of_CarriesTheRecordsHashLinkFields()
    {
        var record = AuditContractSamples.SignedAuditRecord();

        var link = AuditChainLink.Of(record);

        Assert.Equal(
            (record.ExecutionId, record.PreviousRecordHash, record.RecordHash, record.SchemaVersion),
            (link.ExecutionId, link.PreviousRecordHash, link.RecordHash, link.SchemaVersion));
    }

    [Fact]
    public void AStoredRecordsCanonicalBytes_DeserializeIntoItsLink()
    {
        // The Cosmos projection returns the record's own wire names, so the link must read them unchanged.
        var record = AuditContractSamples.SignedAuditRecord();
        var json = JsonSerializer.Serialize(record, CanonicalProfile.Options);

        var link = JsonSerializer.Deserialize<AuditChainLink>(json, CanonicalProfile.Options);

        Assert.Equal(AuditChainLink.Of(record), link);
    }

    [Fact]
    public void TheCosmosProjection_SelectsEveryLinkFieldFromTheRecordAndNothingElse()
    {
        string[] wireNames =
        [
            .. typeof(AuditChainLink).GetProperties()
                .Select(property => property.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name),
        ];
        var select = CosmosAuditRecordStore.ChainLinksQuery[..CosmosAuditRecordStore.ChainLinksQuery.IndexOf(" FROM ", StringComparison.Ordinal)];

        Assert.Equal($"SELECT {string.Join(", ", wireNames.Select(name => $"c.record.{name}"))}", select);
        Assert.Contains(AuditRecordDocumentId.RecordDocumentPredicate, CosmosAuditRecordStore.ChainLinksQuery, StringComparison.Ordinal);
        Assert.EndsWith("ORDER BY c.record.closed_at_utc ASC", CosmosAuditRecordStore.ChainLinksQuery, StringComparison.Ordinal);
    }
}
