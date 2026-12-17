namespace Frontier.Platform.Workflow.Compiler.Storage;

/// <summary>
/// Which design turns a publish archives (consumer S13.383, doc 14 §2 and §9, ADR-CD1): every turn of the draft
/// that no existing version references. The version's <see cref="DefinitionVersionDocument.DesignTurnIds"/>,
/// written in the same store operation as the version, is what attributes a turn to a version; a turn's
/// <see cref="DesignTurnDocument.PublishedVersion"/> stamp is written before it and is a marker only. Selecting by
/// reference, not by stamp, is what lets an approval whose publish write failed archive the same turns again.
/// </summary>
internal static class DesignTurnArchive
{
    /// <summary>
    /// The ids of <paramref name="turns"/> that none of <paramref name="existingVersions"/> references, in turn
    /// order; <see langword="null"/> when there are none, so a version with no conversation omits the key.
    /// </summary>
    internal static IReadOnlyList<string>? Unarchived(
        IReadOnlyList<DesignTurnDocument> turns,
        IReadOnlyList<DefinitionVersionDocument> existingVersions)
    {
        var referenced = existingVersions.SelectMany(v => v.DesignTurnIds ?? []).ToHashSet(StringComparer.Ordinal);
        List<string> ids = [.. turns.Where(t => !referenced.Contains(t.Id)).OrderBy(t => t.TurnNumber).Select(t => t.Id)];
        return ids.Count == 0 ? null : ids;
    }
}
