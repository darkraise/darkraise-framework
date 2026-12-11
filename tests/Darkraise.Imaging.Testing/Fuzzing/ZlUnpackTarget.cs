using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>games-zl-unpack</c> target: the input is a whole ZL01 or ZL02 payload for
/// <see cref="Zlib.UnpackZL(byte[], DecodeLimits, CancellationToken)"/> under <see cref="Limits"/>. The decompressor
/// rents nothing from <c>CodecBuffers</c>, so the request budgets are 0 and the heap ceiling is the bound:
/// <see cref="DecodeLimits.MaxDecompressedBytes"/> (33,554,432) allows one output of 32 MiB, and the 64 MiB ceiling
/// leaves room above it.
/// </summary>
public static class ZlUnpackTarget
{
    /// <summary>The largest input run; a larger one returns at once.</summary>
    public const int MaxInputBytes = 1_048_576;

    internal static readonly string[] InflateSources =
    [
        "src/Darkraise/Games/SpaceRanger/Res/Compression/TokenCheckedStream.cs",
        "src/Darkraise/Helpers/InflateBuffer.cs",
    ];

    internal static readonly string[] SharedSources =
    [
        "src/Darkraise/Games/SpaceRanger/Res/ResFormatException.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "games-zl-unpack",
            Prefixes,
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/ZlUnpackTarget.cs",
                "src/Darkraise/Games/SpaceRanger/Cryptography/Zlib.cs",
                .. InflateSources,
                .. SharedSources,
            ],
            Budgets,
            null,
            false,
            Run
        );

    internal static string[] Prefixes => ["Darkraise.Games.SpaceRanger", "Darkraise.Helpers.InflateBuffer"];

    internal static FuzzBudgets Budgets => new(0, 0, 0, 67_108_864);

    public static DecodeLimits Limits => new() { MaxDecompressedBytes = 33_554_432 };

    /// <summary>One small payload of each signature.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Seeds()
    {
        byte[] small = Pattern(1_000);
        return [("zl01", Zlib.PackZL01(small)), ("zl02", Zlib.PackZL02(small))];
    }

    internal static byte[] Pattern(int length)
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
        Zlib.UnpackZL(input.ToArray(), Limits, context.CancellationToken);
    }
}
