namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The grammar the mapping config is held to. Every accepted value is a name or a dotted path of
/// names, which is how "renames + field projections only" (ADR-E17 drift guard 1) is made
/// structural rather than a review convention: there is nothing a condition could be written in.
/// </summary>
internal static class MappingRules
{
    /// <summary>The event-type prefix reserved for the lifecycle pass-through class.</summary>
    internal const string ReservedPrefix = "frontier.";

    /// <summary>A business event name: dotted lowercase segments, outside the reserved prefix.</summary>
    internal static bool IsEventName(string? value) =>
        IsDotted(value, '.', IsLower, IsLowerSnake) && !value!.StartsWith(ReservedPrefix, StringComparison.Ordinal);

    /// <summary>An event field name: one snake_case segment.</summary>
    internal static bool IsFieldName(string? value) => value is not null && IsSegment(value, IsLower, IsLowerSnake);

    /// <summary>A projection source: a dotted path of property names, with no index, wildcard or operator.</summary>
    internal static bool IsSourcePath(string? value) => IsDotted(value, '.', IsNameStart, IsNamePart);

    /// <summary>An ADR-E2 schema reference, <c>{namespace}/{name}/{major}.{minor}</c> (the namespace may span segments).</summary>
    internal static bool IsSchemaRef(string? value)
    {
        var parts = value?.Split('/');
        return parts is { Length: >= 3 }
            && parts[..^1].All(part => IsSegment(part, IsLowerOrDigit, IsSchemaPart))
            && IsVersion(parts[^1]);
    }

    /// <summary>True when every <paramref name="separator"/>-delimited segment of <paramref name="value"/> is a non-empty valid segment.</summary>
    internal static bool IsDotted(string? value, char separator, Func<char, bool> first, Func<char, bool> rest) =>
        value is not null && value.Split(separator).All(segment => IsSegment(segment, first, rest));

    /// <summary>True when <paramref name="segment"/> is non-empty, starts with a <paramref name="first"/> character and continues with <paramref name="rest"/> ones.</summary>
    internal static bool IsSegment(string segment, Func<char, bool> first, Func<char, bool> rest) =>
        segment.Length > 0 && first(segment[0]) && segment.Skip(1).All(rest);

    /// <summary><c>{major}.{minor}</c>, both decimal digits.</summary>
    internal static bool IsVersion(string value) => IsDotted(value, '.', char.IsAsciiDigit, char.IsAsciiDigit) && value.Count(c => c == '.') == 1;

    private static bool IsLower(char c) => char.IsAsciiLetterLower(c);

    private static bool IsLowerSnake(char c) => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_';

    private static bool IsLowerOrDigit(char c) => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c);

    private static bool IsSchemaPart(char c) => IsLowerOrDigit(c) || c is '.' or '_' or '-';

    private static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_';

    private static bool IsNamePart(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-';
}
