using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Heif;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>av1-frame</c> target: a selector byte, then OBUs, each written without its <c>obu_size</c> field and
/// separated from the next by <see cref="Separator"/>. The run gives every OBU its size from the bytes up to the next
/// separator (setting <c>obu_has_size_field</c>), so a mutation that grows or shrinks a payload still reaches the frame
/// decoder, and decodes the stream as one temporal unit straight through the AV1 decoder. <c>selector % 2</c> odd skips
/// film grain; <c>(selector / 2) % 4</c> is the operating point.
/// </summary>
/// <remarks>
/// The limits are <c>avif-decode</c>'s (<see cref="AvifDecodeTarget.Limits"/>). The decoder charges each frame's working
/// memory (<c>Av1Decoder.FrameBytes</c>, about 32 bytes a pixel in 4:2:0) and the target each grain picture to one
/// <c>HeifDecodeBudget</c>, with no refund in the run, and refuses a ninth frame header, so a run decodes at most about
/// 2 million pixels:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: one plane of 16-bit samples. A frame of <c>MaxPixels</c> takes 2 MiB, but its sides
/// are aligned to 128, so one a few pixels wide and 65,536 high takes 128 x 65,536 samples.</item>
/// <item><c>IdentifyBudget</c>: the run has no identify phase and marks it done first.</item>
/// <item><c>BufferBudget</c>, 256 MiB: the 64 MiB the budget admits, with room for the requests the estimate does not
/// count.</item>
/// <item><c>HeapCeiling</c>, 512 MiB: the requests, plus the decoder's tables.</item>
/// </list>
/// Measured in Release on 2026-12-17: <c>fuzz-worst.av1</c>, eight 512x512 key frames at 12 bits in 4:2:0 with loop
/// restoration and grain parameters, behind selector 1 (grain off: the eight frames fill the 64 MiB charge, and grain
/// on is refused at the first grain picture), 101,275 bytes, ran in about 0.45 s and requested 27 MB. Two 1024x1024
/// frames, or eight 512x512 in 4:4:4, are refused at the charge in about 0.5 s.
/// </remarks>
public static class Av1FrameTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the decoder.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The marker between two OBUs.</summary>
    public static ReadOnlySpan<byte> Separator => "AV1|"u8;

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 16_777_216, IdentifyBudget: 8_388_608, BufferBudget: 268_435_456, HeapCeiling: 536_870_912);

    // Declared after Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "av1-frame",
            ["Darkraise.Imaging.Codecs.Avif", "Darkraise.Imaging.Codecs.Heif", "Darkraise.IO"],
            [
                "src/Darkraise/Imaging/Codecs/Avif/Av1",
                "src/Darkraise/Imaging/Codecs/Avif/AvifCheckpoints.cs",
                "src/Darkraise/Imaging/Codecs/Heif/HeifDecodeBudget.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs",
                "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/Av1FrameTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/AvifDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "av1-frame.dict",
            false,
            Run
        );

    /// <summary>Called with the operating point and whether grain is applied, before the decode.</summary>
    [ThreadStatic]
    internal static Action<int, bool>? RunHook;

    /// <summary>
    /// The input for a low-overhead OBU stream (an item's payload, or IVF frames joined): each OBU behind the separator,
    /// its size field dropped. Stops at the first OBU that cannot be read.
    /// </summary>
    internal static byte[] FromObus(ReadOnlySpan<byte> obus, byte selector)
    {
        using var input = new MemoryStream();
        input.WriteByte(selector);
        bool first = true;
        for (int at = 0; at < obus.Length; )
        {
            Obu obu;
            try
            {
                obu = ObuReader.Read(obus, at);
            }
            catch (FileFormatException)
            {
                break;
            }
            if (!first)
                input.Write(Separator);
            first = false;
            input.WriteByte((byte)(obus[at] & ~2));
            if (obu.HasExtension)
                input.WriteByte(obus[at + 1]);
            input.Write(obus.Slice(obu.PayloadOffset, obu.PayloadLength));
            at = obu.End;
        }
        return input.ToArray();
    }

    /// <summary>The low-overhead OBU stream an input stands for: every record with its size field written.</summary>
    internal static byte[] Obus(ReadOnlySpan<byte> records)
    {
        using var stream = new MemoryStream(records.Length + 64);
        Span<byte> leb = stackalloc byte[5];
        while (true)
        {
            int end = records.IndexOf(Separator);
            ReadOnlySpan<byte> record = end < 0 ? records : records[..end];
            if (!record.IsEmpty)
            {
                int header = (record[0] | 2) & 0xFF;
                int headerBytes = (header & 4) != 0 && record.Length > 1 ? 2 : 1;
                stream.WriteByte((byte)header);
                if (headerBytes == 2)
                    stream.WriteByte(record[1]);
                ReadOnlySpan<byte> payload = record[headerBytes..];
                int length = 0;
                uint size = (uint)payload.Length;
                do
                {
                    byte b = (byte)(size & 0x7F);
                    size >>= 7;
                    leb[length++] = size == 0 ? b : (byte)(b | 0x80);
                } while (size != 0);
                stream.Write(leb[..length]);
                stream.Write(payload);
            }
            if (end < 0)
                break;
            records = records[(end + Separator.Length)..];
        }
        return stream.ToArray();
    }

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and the decoder is instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxFileBytes)
            return;
        byte selector = input.Span[0];
        bool grain = selector % 2 == 0;
        int operatingPoint = (selector / 2) % 4;
        byte[] data = Obus(input.Span[1..]);
        context.MarkIdentifyDone();
        RunHook?.Invoke(operatingPoint, grain);

        DecodeLimits limits = AvifDecodeTarget.Limits();
        var budget = new HeifDecodeBudget(limits);
        var decoder = new Av1Decoder(operatingPoint) { Limits = limits, Charge = budget.Charge };
        foreach (Av1DecodedFrame frame in decoder.Decode(data, 0, data.Length, context.CancellationToken))
        {
            if (grain && frame.Header.FilmGrain is { ApplyGrain: true })
            {
                budget.Charge(Av1Decoder.PictureBytes(frame.Picture), "an AV1 frame's film grain");
                frame.WithFilmGrain(context.CancellationToken);
            }
        }
    }
}
