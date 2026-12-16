namespace Frontier.Platform.Hitl;

/// <summary>
/// Every <see cref="ApprovalRequest"/> written to the <c>approvals</c> container from the moment the stream is read
/// (consumer S13.245 D4). An escalation happens in the worker and writes only this document, so the feed is how a
/// process that hosts live connections learns of it: an <see cref="ApprovalRequestStatus.Escalated"/> request with
/// its <see cref="ApprovalRequest.EscalatedAtUtc"/> is the escalation. It carries every other write too (opened,
/// decided, withdrawn), so a reader picks the changes it announces. Read-only, and a read-optimised projection, never
/// orchestration truth (doc 06 §9).
/// </summary>
public interface IApprovalChangeFeed
{
    /// <summary>
    /// Yields newly written approval requests, each in its current version, from about now until
    /// <paramref name="cancellationToken"/> is cancelled. It keeps no leases, so every reader sees every change and
    /// each process can notify its own connections. It is a notification, not a log: a change made just before
    /// reading began may also arrive, writes to one request in quick succession may arrive as only the newest, and a
    /// write that changes nothing (a retried escalation replacing an identical record) may arrive again. A reader that
    /// announces escalations keys them on the request id and <see cref="ApprovalRequest.EscalatedAtUtc"/>.
    /// </summary>
    IAsyncEnumerable<ApprovalRequest> ReadChangesAsync(CancellationToken cancellationToken);
}
