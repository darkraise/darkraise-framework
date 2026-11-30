namespace Darkraise.Tests.Data.Guards.Fixtures.CompilerOwn;

// Each member makes the compiler emit a helper type into this assembly (nullable attributes, the data of a UTF-8
// literal, a synthesized read-only list): none of them is a reference this code wrote.
internal static class Uses
{
    internal static string? Name { get; set; }

    internal static ReadOnlySpan<byte> Bytes => "abc"u8;

    internal static IReadOnlyList<int> Numbers => [1, 2, 3];

    internal static ReadOnlySpan<int> Table => [1, 2, 3, 4, 5, 6, 7, 8, 9];
}
