using System.Text.Json.Serialization;

namespace Frontier.Platform.Audit;

/// <summary>
/// The conditional-append half of the <c>audit-records</c> container (ADR-PA31), kept behind an
/// internal port so the append and retry logic is unit-tested without the Cosmos SDK.
/// <see cref="CosmosAuditRecordStore"/> is the adapter, and it implements this alongside
/// <see cref="IAuditRecordStore"/>.
///
/// <para>
/// It is deliberately <em>not</em> on the public <see cref="IAuditRecordStore"/>. That interface is
/// shipped and implemented by consumers (the recovery sweeper's test doubles among them); adding
/// members to it would be a source break for every implementor, and the head is platform
/// bookkeeping no consumer needs to write.
/// </para>
/// </summary>
internal interface IAuditChainHeadStore
{
    /// <summary>
    /// The engagement's chain head and its concurrency token, or <see langword="null"/> when no head
    /// document exists — either the engagement has no records at all, or its chain predates ADR-PA31
    /// and has not yet been appended to since the upgrade.
    /// </summary>
    Task<AuditChainHeadState?> ReadHeadAsync(string engagementId, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically creates <paramref name="record"/>'s <c>{executionId}:audit</c> document and writes
    /// <paramref name="head"/>, on the condition that the head still carries
    /// <paramref name="expectedHeadETag"/> (or does not exist, when it is <see langword="null"/>).
    /// Returns <see langword="false"/> on a concurrency conflict, so the caller re-reads and re-hashes.
    /// </summary>
    Task<bool> TryAppendAsync(SignedAuditRecord record, AuditChainHead head, string? expectedHeadETag, CancellationToken cancellationToken);

    /// <summary>
    /// The engagement's records as <see cref="AuditChainLink"/>s only, in <c>closed_at_utc</c> order, as
    /// <see cref="IAuditRecordStore.GetChainAsync"/> orders whole records (S13.334 item 6). The headless append's
    /// anchor needs only the tail's hash and the record count, so it no longer loads every record body in the
    /// partition. A link whose schema major this build cannot read is refused exactly as a whole record is
    /// (<see cref="AuditRecordSchemaGuard"/>), so an unreadable record never becomes a silent predecessor.
    /// </summary>
    Task<IReadOnlyList<AuditChainLink>> GetChainLinksAsync(string engagementId, CancellationToken cancellationToken);
}

/// <summary>
/// The hash-link fields of one stored audit record, projected without its body (S13.334 item 6). The wire names are
/// the signed record's own, so the Cosmos projection deserializes straight into this shape. It carries only what the
/// anchor reads (the tail's hash) and what the schema guard reads; the proposal's fuller field list served a projected
/// verify, which is not built. It is only ever read: no store method takes it, so it is never stored or signed.
/// </summary>
/// <param name="ExecutionId">The record's execution id (<c>execution_id</c>).</param>
/// <param name="RecordHash">The record's own hash (<c>record_hash</c>).</param>
/// <param name="SchemaVersion">The schema the record was written under (<c>schema_version</c>).</param>
internal sealed record AuditChainLink(
    [property: JsonPropertyOrder(0), JsonPropertyName("execution_id")] string ExecutionId,
    [property: JsonPropertyOrder(1), JsonPropertyName("record_hash")] string RecordHash,
    [property: JsonPropertyOrder(2), JsonPropertyName("schema_version")] string SchemaVersion)
{
    /// <summary>The projection of <paramref name="record"/>'s hash-link fields.</summary>
    internal static AuditChainLink Of(SignedAuditRecord record) =>
        new(record.ExecutionId, record.RecordHash, record.SchemaVersion);
}

/// <summary>
/// An engagement's chain head: what the next append must chain from (ADR-PA31). It is mutable
/// bookkeeping, not evidence — it is never signed, and the signed records remain the truth.
/// </summary>
/// <param name="EngagementId">The engagement whose chain this heads.</param>
/// <param name="Sequence">How many records the chain holds, the one this head names included.</param>
/// <param name="RecordHash">The latest record's hash — the next record's <c>previous_record_hash</c>.</param>
/// <param name="LastExecutionId">The execution whose record this head names.</param>
/// <param name="UnguardedRecordCount">
/// How many records already existed when this head was first created — the records that were written
/// before the guard and so could have forked. It is fixed at head creation and never moves again.
/// </param>
internal sealed record AuditChainHead(
    string EngagementId,
    long Sequence,
    string RecordHash,
    string LastExecutionId,
    long UnguardedRecordCount);

/// <summary>A chain head as read, with the concurrency token the next append must match.</summary>
internal sealed record AuditChainHeadState(AuditChainHead Head, string ETag);
