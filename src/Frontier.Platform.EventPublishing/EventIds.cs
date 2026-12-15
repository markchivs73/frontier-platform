using System.Security.Cryptography;
using System.Text;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// Deterministic event ids. At-least-once delivery means a fact can be projected and published
/// more than once; deriving the id from the fact and the event type gives every copy the same id,
/// so consumer idempotency has something stable to key on (ADR-E17 decision 4).
/// </summary>
internal static class EventIds
{
    /// <summary>Lowercase hex SHA-256 over <paramref name="factId"/>, a newline, and <paramref name="eventType"/>.</summary>
    internal static string For(string factId, string eventType) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{factId}\n{eventType}")));

    /// <summary>True when <paramref name="value"/> is exactly 64 lowercase hex characters.</summary>
    internal static bool IsEventId(string? value) =>
        value is { Length: 64 } && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}
