using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heif;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>hevc-stream</c> target: a selector byte, then NAL units, each led by its length in big-endian bytes, as a
/// HEIF sample holds them, decoded straight through the HEVC decoder (a mutated HEIF box breaks the file long before
/// the slice data). <c>selector % 3</c> is the length's size, 4, 2 or 1 bytes; <c>(selector / 3) % 2</c> even decodes
/// the units as one picture, as an item's data is decoded, odd as consecutive pictures through one decoder, a picture
/// starting at each slice segment with <c>first_slice_segment_in_pic_flag</c>, at most <see cref="MaxPictures"/>.
/// </summary>
/// <remarks>
/// The limits are <c>heic-decode</c>'s (<see cref="HeicDecodeTarget.Limits"/>). The decoder charges each picture's
/// planes, coding maps and SAO copy to one <c>HeifDecodeBudget</c>, with no refund in the run, so a run holds at most
/// 64 MiB of pictures:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 8 MiB: the decoder's requests are its input-sized buffers; its pictures are its own
/// arrays.</item>
/// <item><c>IdentifyBudget</c>: the run has no identify phase and marks it done first.</item>
/// <item><c>BufferBudget</c>, 256 MiB: the 64 MiB the budget admits, with room for the requests the charge does not
/// count.</item>
/// <item><c>HeapCeiling</c>, 512 MiB: the pictures, plus the decoder's tables and the split units.</item>
/// </list>
/// Measured in Release on 2026-12-18: <c>fuzz-worst.hevc</c>, one 1024x1024 10-bit 4:2:0 picture of HM noise at QP 40
/// (253,802 bytes of slice data) four times behind selector 3, 1,015,284 bytes, ran in 0.74 s with the four pictures
/// decoded and requested 28 MB (28 MB on the heap).
/// </remarks>
public static class HevcStreamTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the decoder.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The most pictures a run decodes.</summary>
    public const int MaxPictures = 4;

    private static readonly int[] LengthSizes = [4, 2, 1];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 8_388_608, IdentifyBudget: 8_388_608, BufferBudget: 268_435_456, HeapCeiling: 536_870_912);

    // Declared after Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "hevc-stream",
            ["Darkraise.Imaging.Codecs.Heic", "Darkraise.Imaging.Codecs.Heif", "Darkraise.IO"],
            [
                "src/Darkraise/Imaging/Codecs/Heic/Hevc",
                "src/Darkraise/Imaging/Codecs/Heic/HeicCheckpoints.cs",
                "src/Darkraise/Imaging/Codecs/Heif/HeifDecodeBudget.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs",
                "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/HevcStreamTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/HeicDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "hevc-stream.dict",
            false,
            Run
        );

    /// <summary>Called with the length size and whether the run decodes several pictures, before the decode.</summary>
    [ThreadStatic]
    internal static Action<int, bool>? RunHook;

    /// <summary>The input for NAL units (an Annex B stream's, start codes dropped) behind <paramref name="selector"/>.</summary>
    internal static byte[] FromUnits(IEnumerable<byte[]> units, byte selector)
    {
        int lengthSize = LengthSizes[selector % 3];
        using var input = new MemoryStream();
        input.WriteByte(selector);
        foreach (byte[] unit in units)
        {
            if ((long)unit.Length >> (8 * lengthSize) != 0)
                throw new ArgumentException($"A {unit.Length}-byte NAL unit does not fit a {lengthSize}-byte length.");
            for (int shift = 8 * (lengthSize - 1); shift >= 0; shift -= 8)
                input.WriteByte((byte)(unit.Length >> shift));
            input.Write(unit);
        }
        return input.ToArray();
    }

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and the decoder is instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxFileBytes)
            return;
        byte selector = input.Span[0];
        int lengthSize = LengthSizes[selector % 3];
        bool pictures = (selector / 3) % 2 == 1;
        context.MarkIdentifyDone();
        RunHook?.Invoke(lengthSize, pictures);

        DecodeLimits limits = HeicDecodeTarget.Limits();
        var budget = new HeifDecodeBudget(limits);
        var decoder = new HevcDecoder { Limits = limits, Charge = budget.Charge };
        ReadOnlyMemory<byte> sample = input[1..];
        if (!pictures)
        {
            decoder.DecodeSample(sample, lengthSize, context.CancellationToken);
            return;
        }

        int decoded = 0;
        foreach (List<ReadOnlyMemory<byte>> picture in Pictures(HevcDecoder.SplitSample(sample, lengthSize)))
        {
            decoder.DecodePicture(picture, context.CancellationToken);
            if (++decoded == MaxPictures)
                break;
        }
    }

    // A picture's units run from a slice segment with first_slice_segment_in_pic_flag up to the next one; units
    // before the first such segment lead the first picture.
    private static IEnumerable<List<ReadOnlyMemory<byte>>> Pictures(IEnumerable<ReadOnlyMemory<byte>> units)
    {
        var current = new List<ReadOnlyMemory<byte>>();
        bool sliceSeen = false;
        foreach (ReadOnlyMemory<byte> unit in units)
        {
            ReadOnlySpan<byte> bytes = unit.Span;
            bool slice = bytes.Length >= 3 && ((bytes[0] >> 1) & 63) < 32;
            if (slice && (bytes[2] & 0x80) != 0 && sliceSeen)
            {
                yield return current;
                current = [];
            }
            sliceSeen |= slice;
            current.Add(unit);
        }
        if (current.Count > 0)
            yield return current;
    }
}
