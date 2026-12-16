using System.Diagnostics.CodeAnalysis;

namespace Frontier.Platform.EventPublishing;

/// <summary>A recorded fact the sink skipped, with the violations that made it unprojectable.</summary>
[ExcludeFromCodeCoverage(Justification = "Plain data shape; built and asserted through FactTriage tests.")]
internal sealed record RejectedFact(RecordedFact Fact, IReadOnlyList<string> Violations);
