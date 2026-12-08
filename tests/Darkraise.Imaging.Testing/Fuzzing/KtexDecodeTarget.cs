using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>games-ktex-decode</c> target: the input is a whole KTEX file for
/// <see cref="KtexDecoder.TryDecode(ReadOnlySpan{byte}, out KtexImage, DecodeLimits, CancellationToken)"/> under
/// <see cref="Limits"/>. The decoder rents nothing from <c>CodecBuffers</c>, so the request budgets are 0 and the heap
/// ceiling is the bound: <see cref="DecodeLimits.MaxPixels"/> (4,194,304) allows one pixel buffer of 16 MiB, and the
/// 64 MiB ceiling leaves room above it.
/// </summary>
public static class KtexDecodeTarget
{
    /// <summary>The largest input run; a larger one returns at once.</summary>
    public const int MaxInputBytes = 1_048_576;

    internal const string Prefix = "Darkraise.Games.DontStarve";

    internal static readonly string[] SharedSources =
    [
        "src/Darkraise/Games/DontStarve/Formats/Ktex.cs",
        "src/Darkraise/Games/DontStarve/Formats/KtexFile.cs",
        "src/Darkraise/Games/DontStarve/Formats/BlockCompression.cs",
        "src/Darkraise/Games/DontStarve/Anim/KleiBinary.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "games-ktex-decode",
            [Prefix],
            ["tests/Darkraise.Imaging.Testing/Fuzzing/KtexDecodeTarget.cs", .. SharedSources],
            Budgets,
            null,
            false,
            Run
        );

    internal static FuzzBudgets Budgets => new(0, 0, 0, 67_108_864);

    public static DecodeLimits Limits =>
        new()
        {
            MaxWidth = 4_096,
            MaxHeight = 4_096,
            MaxPixels = 4_194_304,
        };

    /// <summary>One small texture of each format that decodes, and one with two levels.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Seeds()
    {
        byte[] small = Pattern(8 * 8 * 4);
        return
        [
            ("dxt1", KtexEncoder.Encode(small, 8, 8, KtexPixelFormat.Dxt1)),
            ("dxt3", KtexEncoder.Encode(small, 8, 8, KtexPixelFormat.Dxt3)),
            ("dxt5", KtexEncoder.Encode(small, 8, 8, KtexPixelFormat.Dxt5)),
            ("rgba", KtexEncoder.Encode(small, 8, 8, KtexPixelFormat.Rgba)),
            ("chain", KtexEncoder.Encode(Pattern(16 * 16 * 4), 16, 16, KtexPixelFormat.Dxt5, mipCount: 2)),
            ("rgb", KtexFile.FromLevels(KtexPixelFormat.Rgb, [new KtexLevel(8, 8, small)]).ToBytes()),
        ];
    }

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxInputBytes)
            return;
        KtexDecoder.TryDecode(input.Span, out _, Limits, context.CancellationToken);
    }
}
