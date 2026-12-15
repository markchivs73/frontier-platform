using System.Buffers;
using System.Text.Json;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The field projection (ADR-E17 decision 3): copies named scalar values out of a recorded output
/// into a new object under new names. It reads only what was recorded — the inline payload, or the facts
/// beside a ref — and never the staged bytes a ref points to (drift guard 2: never dereference).
/// </summary>
internal static class FactProjection
{
    /// <summary>The recorded values a projection may read: the inline payload, else the facts beside a ref.</summary>
    internal static JsonElement? SourceOf(TypedPayload? output) => output?.Payload ?? output?.Facts;

    /// <summary>
    /// Projects <paramref name="fields"/> out of <paramref name="source"/>, written in ordinal order
    /// of the event field name so the bytes never depend on configuration order. A path that resolves
    /// to nothing is left out; <see langword="null"/> when nothing resolved.
    /// </summary>
    internal static JsonElement? Project(JsonElement? source, IDictionary<string, string> fields)
    {
        var resolved = fields
            .Select(field => (Name: field.Key, Value: Resolve(source, field.Value)))
            .Where(field => field.Value is not null)
            .OrderBy(field => field.Name, StringComparer.Ordinal)
            .ToList();

        return resolved.Count == 0 ? null : Write(resolved);
    }

    /// <summary>
    /// Walks <paramref name="path"/>'s dotted property names to one scalar value; <see langword="null"/>
    /// when any step is missing or not an object, or when the path ends on an object or array. A
    /// projection copies named facts, one value each, never a recorded subtree (ADR-E17 decision 4:
    /// facts and refs, never content).
    /// </summary>
    internal static JsonElement? Resolve(JsonElement? source, string path)
    {
        var current = source;

        foreach (var segment in path.Split('.'))
        {
            current = current is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(segment, out var next) ? next : null;
        }

        return current is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Array) } ? current : null;
    }

    /// <summary>Writes the resolved fields as one JSON object.</summary>
    internal static JsonElement Write(IEnumerable<(string Name, JsonElement? Value)> fields)
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in fields)
            {
                writer.WritePropertyName(name);
                value!.Value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }
}
