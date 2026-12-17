namespace Frontier.Platform.Audit;

/// <summary>
/// <see cref="IAuditSigner.VerifyAsync"/> found no signed record for the execution in its engagement's
/// <c>audit-records</c> chain (doc 05 §6 expects one <c>{executionId}:audit</c> document per closed execution;
/// S13.334 item 5). Before this type it was a bare <see cref="InvalidOperationException"/>, so a caller mapping
/// "not found" to a 404 also mapped every other invalid-operation failure under verify to one. Derives from
/// <see cref="InvalidOperationException"/>, so a caller that already catches that keeps working and can narrow
/// its catch to this type.
/// </summary>
public sealed class AuditRecordNotFoundException : InvalidOperationException
{
    /// <summary>Creates an empty exception (CA1032); prefer the (executionId, engagementId) factory.</summary>
    public AuditRecordNotFoundException()
    {
    }

    /// <summary>Creates the exception with a free-text message (CA1032); prefer <see cref="For"/>.</summary>
    public AuditRecordNotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a free-text message and inner exception (CA1032); prefer <see cref="For"/>.</summary>
    public AuditRecordNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>The execution whose record was looked for; empty only for the CA1032 constructors.</summary>
    public string ExecutionId { get; private init; } = string.Empty;

    /// <summary>The engagement whose chain was searched; empty only for the CA1032 constructors.</summary>
    public string EngagementId { get; private init; } = string.Empty;

    /// <summary>The exception for <paramref name="executionId"/>'s missing record in <paramref name="engagementId"/>'s chain.</summary>
    public static AuditRecordNotFoundException For(string executionId, string engagementId) =>
        new($"No audit record found for '{executionId}' in engagement '{engagementId}' (doc 05 §6 expects one '{{executionId}}:audit' document per execution).")
        {
            ExecutionId = executionId,
            EngagementId = engagementId,
        };
}
