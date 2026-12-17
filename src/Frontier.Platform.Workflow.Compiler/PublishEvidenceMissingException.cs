namespace Frontier.Platform.Workflow.Compiler;

/// <summary>
/// An approval was refused because the proposed revision has no passing sandbox test run (consumer S13.316,
/// ADR-PA58; doc 13 §5 as amended by S13.244): no run of that definition that completed and succeeded, in
/// either gate mode, inside the sandbox retention window. Nothing was written: the proposal stays in review.
/// The recovery is to run the unchanged draft in the sandbox and approve again. Derives from
/// <see cref="InvalidOperationException"/>. A caller that matches the exact type to spot a lifecycle refusal must
/// map this type explicitly.
/// </summary>
public sealed class PublishEvidenceMissingException : InvalidOperationException
{
    /// <summary>Creates an empty exception (CA1032); prefer the (proposalId, definitionHash) constructor.</summary>
    public PublishEvidenceMissingException()
    {
    }

    /// <summary>Creates the exception with a free-text message (CA1032); prefer the (proposalId, definitionHash) constructor.</summary>
    public PublishEvidenceMissingException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a free-text message and inner exception (CA1032); prefer the (proposalId, definitionHash) constructor.</summary>
    public PublishEvidenceMissingException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for <paramref name="proposalId"/>, whose revision hashes to <paramref name="definitionHash"/>.</summary>
    public PublishEvidenceMissingException(string proposalId, string definitionHash)
        : base(PublishEvidenceMissingMessage.For(proposalId))
    {
        ProposalId = proposalId;
        DefinitionHash = definitionHash;
    }

    /// <summary>The refused proposal; null only for the CA1032 constructors.</summary>
    public string? ProposalId { get; }

    /// <summary>The definition hash a run had to carry to stand as evidence; null only for the CA1032 constructors.</summary>
    public string? DefinitionHash { get; }
}

/// <summary>The message a <see cref="PublishEvidenceMissingException"/> carries.</summary>
internal static class PublishEvidenceMissingMessage
{
    /// <summary>Formats the refusal for <paramref name="proposalId"/>.</summary>
    internal static string For(string proposalId) =>
        $"Proposal {proposalId} has no passing sandbox test run of its revision in the last 7 days, so it cannot be approved. Run the unchanged draft in the sandbox, then approve again.";
}
