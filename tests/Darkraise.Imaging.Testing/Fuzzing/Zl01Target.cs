using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>games-zl01</c> target: the input is a whole ZL01 payload for
/// <see cref="Zl01Stream.Decompress(ReadOnlySpan{byte}, DecodeLimits, CancellationToken)"/> under
/// <see cref="Limits"/>. The request budgets are 0 and the heap ceiling is the bound, as for
/// <see cref="ZlUnpackTarget"/>.
/// </summary>
public static class Zl01Target
{
    /// <summary>The largest input run; a larger one returns at once.</summary>
    public const int MaxInputBytes = 1_048_576;

    public static FuzzTarget Target { get; } =
        new(
            "games-zl01",
            ZlUnpackTarget.Prefixes,
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/Zl01Target.cs",
                "src/Darkraise/Games/SpaceRanger/Res/Compression/Zl01Stream.cs",
                .. ZlUnpackTarget.InflateSources,
                .. ZlUnpackTarget.SharedSources,
            ],
            ZlUnpackTarget.Budgets,
            null,
            false,
            Run
        );

    public static DecodeLimits Limits => ZlUnpackTarget.Limits;

    /// <summary>One small payload.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Seeds() =>
        [("zl01", Zl01Stream.Compress(ZlUnpackTarget.Pattern(1_000)))];

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxInputBytes)
            return;
        Zl01Stream.Decompress(input.Span, Limits, context.CancellationToken);
    }
}
