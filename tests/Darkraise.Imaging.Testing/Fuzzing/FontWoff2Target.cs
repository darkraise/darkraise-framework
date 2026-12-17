using System.Buffers.Binary;
using System.IO.Compression;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>font-woff2</c> target: the whole input is a WOFF2 font or collection, read as <see cref="FontRun"/> says. An
/// input that starts with <c>wOFu</c> is one whose tables are not compressed: <see cref="Pack"/> compresses them before
/// the run.
/// </summary>
/// <remarks>
/// Brotli turns nearly every change to a compressed font into a refusal of the whole stream, so without the second form a
/// campaign would hardly reach the transformed tables. The form is the file itself with the stream as plain bytes to its
/// end, and the header's <c>totalCompressedSize</c> holds where the stream starts.
/// </remarks>
public static class FontWoff2Target
{
    private const int HeaderBytes = 48;
    private const int LengthOffset = 8;
    private const int StreamOffset = 20;

    public static FuzzTarget Target { get; } =
        new(
            "font-woff2",
            FontRun.Prefixes,
            FontRun.Sources("FontWoff2Target.cs"),
            FontRun.Budgets,
            "font-woff2.dict",
            false,
            Run,
            FontRun.IsExpected
        );

    /// <summary>The WOFF2 font an unpacked one stands for; any other input as it is.</summary>
    internal static ReadOnlyMemory<byte> Pack(ReadOnlyMemory<byte> input)
    {
        ReadOnlySpan<byte> unpacked = input.Span;
        if (unpacked.Length < HeaderBytes || !unpacked.StartsWith("wOFu"u8))
        {
            return input;
        }

        uint start = BinaryPrimitives.ReadUInt32BigEndian(unpacked[StreamOffset..]);
        if (start < HeaderBytes || start > unpacked.Length)
        {
            return input;
        }

        ReadOnlySpan<byte> tables = unpacked[(int)start..];
        byte[] file = new byte[start + BrotliEncoder.GetMaxCompressedLength(tables.Length) + 3];
        unpacked[..(int)start].CopyTo(file);
        if (!BrotliEncoder.TryCompress(tables, file.AsSpan((int)start), out int packed, quality: 1, window: 22))
        {
            throw new InvalidOperationException("The tables do not fit the space Brotli asked for.");
        }

        int length = ((int)start + packed + 3) & ~3;
        "wOF2"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(LengthOffset), length);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(StreamOffset), packed);
        return file.AsMemory(0, length);
    }

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > FontRun.MaxFileBytes)
        {
            return;
        }

        ReadOnlyMemory<byte> font = Pack(input);
        if (font.Length <= FontRun.MaxFileBytes)
        {
            FontRun.Run(font, null, context);
        }
    }
}
