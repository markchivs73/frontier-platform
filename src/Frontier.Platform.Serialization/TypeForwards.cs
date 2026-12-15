using System.Runtime.CompilerServices;
using Frontier.Platform.Workflow.Model;

// ADR-E17 decision 5 (the kernel promotion): the ADR-E2 envelope moved again, from this assembly
// down to Frontier.Platform.Abstractions, when Frontier.Platform.EventPublishing became its first
// platform consumer outside the engine and audit tiers. The full type names are unchanged, so an
// assembly compiled against this package still binds through these forwards, and source that
// references this package still compiles because it references Abstractions transitively.
[assembly: TypeForwardedTo(typeof(TypedPayload))]
[assembly: TypeForwardedTo(typeof(PayloadRef))]
