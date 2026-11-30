namespace Darkraise.Tests.Data.Guards.Acceptance.Compiler;

// Code that makes the compiler define its own types in this assembly: nullable annotations, a u8 literal and
// collection expressions.
internal static class Holder
{
    internal static string? Name(string? value) => value;

    internal static ReadOnlySpan<byte> Bytes() => "abc"u8;

    internal static IEnumerable<int> Sequence() => [1, 2, 3];

    internal static List<string?> Names() => ["a", null];
}
