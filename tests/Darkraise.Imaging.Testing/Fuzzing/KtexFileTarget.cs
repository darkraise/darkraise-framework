using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>games-ktex-file</c> target: the input is a whole KTEX file for <see cref="KtexFile.Parse"/>, and every level
/// it lists is decoded with
/// <see cref="KtexFile.Decode(int, KtexAlpha, DecodeLimits, CancellationToken)"/> under <see cref="Limits"/>. A level
/// decodes only when it holds at least half of its bytes, so the levels of one input together stay near the 16 MiB of
/// <see cref="DecodeLimits.MaxPixels"/> (4,194,304), under the 64 MiB heap ceiling.
/// </summary>
public static class KtexFileTarget
{
    /// <summary>The largest input run; a larger one returns at once.</summary>
    public const int MaxInputBytes = 1_048_576;

    public static FuzzTarget Target { get; } =
        new(
            "games-ktex-file",
            [KtexDecodeTarget.Prefix],
            ["tests/Darkraise.Imaging.Testing/Fuzzing/KtexFileTarget.cs", .. KtexDecodeTarget.SharedSources],
            KtexDecodeTarget.Budgets,
            null,
            false,
            Run
        );

    public static DecodeLimits Limits => KtexDecodeTarget.Limits;

    /// <summary>The seeds of <see cref="KtexDecodeTarget.Seeds"/>.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Seeds() => KtexDecodeTarget.Seeds();

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxInputBytes)
            return;
        KtexFile file = KtexFile.Parse(input.ToArray());
        DecodeLimits limits = Limits;
        for (int level = 0; level < file.Mips.Count; level++)
            file.Decode(level, KtexAlpha.Straight, limits, context.CancellationToken);
    }
}
