using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>jxl-jbrd</c> target: the whole input is a JPEG XL file in the box container, rebuilt into its original JPEG
/// through <see cref="JpegXlCodec.TryReconstructJpeg"/>. A changed byte of the box's Brotli part garbles everything
/// after it, so the target also takes a test-only form: a top-level <c>jbrU</c> box holds the bundle, then the Brotli
/// part's content stored, and the target compresses that content into a <c>jbrd</c> box before the run. A rebuild
/// that returns other than ReadInfo's <see cref="JpegXlInfo.HasJpegReconstruction"/>, writes a JPEG that does not start
/// with SOI, or writes anything before it throws, ends the run with an <see cref="InvalidOperationException"/>, outside
/// the expected set.
/// </summary>
/// <remarks>
/// The limits are <c>jxl-decode</c>'s (<see cref="JxlDecodeTarget.Limits"/>), and so are the budgets: the rebuild
/// charges the box's inflated segments, the frame's coefficients, the scans' blocks and the rebuilt file to one budget
/// against the 64 MiB. Measured in Release on 2026-12-18: <c>fuzz-worst.jxl</c>, a 1024x1024 4:4:4 progressive JPEG of
/// libjpeg's ten scans at quality 98, recompressed by cjxl 0.11.2 into 997,653 bytes, rebuilt in 93 ms and requested
/// 7.0 MB (16.5 MB on the heap).
/// </remarks>
public static class JxlJbrdTarget
{
    /// <summary>The test-only box type whose Brotli part is stored.</summary>
    public const string StoredType = "jbrU";

    public static FuzzTarget Target { get; } =
        new(
            "jxl-jbrd",
            PngDecodeTarget.Prefixes,
            [
                .. JxlDecodeTarget.SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/JxlJbrdTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/JxlDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            JxlDecodeTarget.Budgets,
            "jxl-jbrd.dict",
            false,
            Run
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length > JxlDecodeTarget.MaxFileBytes)
            return;
        var codec = new JpegXlCodec();
        if (!codec.Sniff(input.Span))
            return;
        CancellationToken cancellationToken = context.CancellationToken;
        DecodeLimits limits = JxlDecodeTarget.Limits();
        byte[] file = Unstore(input.Span);
        using IByteSource source = ByteSource.FromMemory(file);
        JpegXlInfo described = codec.ReadInfo(source, limits, cancellationToken);
        context.MarkIdentifyDone();

        using var output = new MemoryStream();
        bool rebuilt;
        try
        {
            rebuilt = codec.TryReconstructJpeg(source, output, limits, cancellationToken);
        }
        catch (Exception) when (output.Length != 0)
        {
            throw new InvalidOperationException($"TryReconstructJpeg wrote {output.Length} bytes before it threw.");
        }

        if (rebuilt != described.HasJpegReconstruction)
        {
            throw new InvalidOperationException(
                $"TryReconstructJpeg returned {rebuilt} where ReadInfo gives HasJpegReconstruction {described.HasJpegReconstruction}."
            );
        }
        if (!rebuilt && output.Length != 0)
            throw new InvalidOperationException($"TryReconstructJpeg returned false after writing {output.Length} bytes.");
        if (rebuilt && (output.Length < 2 || output.GetBuffer()[0] != 0xFF || output.GetBuffer()[1] != 0xD8))
            throw new InvalidOperationException("The rebuilt JPEG does not start with SOI.");
    }

    /// <summary>The file with its first top-level <c>jbrU</c> box made a <c>jbrd</c> box: the bundle kept, the stored
    /// part compressed with Brotli. A file without one, or whose boxes do not walk, is returned unchanged.</summary>
    public static byte[] Unstore(ReadOnlySpan<byte> file)
    {
        if (FindStored(file) is not var (offset, size))
            return file.ToArray();
        ReadOnlySpan<byte> payload = file.Slice(offset + 8, size - 8);
        int bundle = BundleLength(payload);
        ReadOnlySpan<byte> stored = payload[bundle..];
        byte[] compressed = new byte[BrotliEncoder.GetMaxCompressedLength(stored.Length)];
        if (!BrotliEncoder.TryCompress(stored, compressed, out int written, quality: 9, window: 22))
            return file.ToArray();

        long boxSize = 8L + bundle + written;
        if (boxSize > uint.MaxValue)
            return file.ToArray();
        var result = new byte[file.Length - size + (int)boxSize];
        file[..offset].CopyTo(result);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(offset), (uint)boxSize);
        "jbrd"u8.CopyTo(result.AsSpan(offset + 4));
        payload[..bundle].CopyTo(result.AsSpan(offset + 8));
        compressed.AsSpan(0, written).CopyTo(result.AsSpan(offset + 8 + bundle));
        file[(offset + size)..].CopyTo(result.AsSpan(offset + (int)boxSize));
        return result;
    }

    /// <summary>The file with its first top-level <c>jbrd</c> box made a <c>jbrU</c> box, its Brotli part inflated:
    /// the form <see cref="Unstore"/> takes, for seeds.</summary>
    public static byte[] Store(ReadOnlySpan<byte> file)
    {
        if (FindBox(file, "jbrd"u8) is not var (offset, size))
            throw new ArgumentException("The file has no top-level jbrd box.", nameof(file));
        ReadOnlySpan<byte> payload = file.Slice(offset + 8, size - 8);
        int bundle = BundleLength(payload);
        using var inflated = new MemoryStream();
        using (var brotli = new BrotliStream(new MemoryStream(payload[bundle..].ToArray()), CompressionMode.Decompress))
            brotli.CopyTo(inflated);
        long boxSize = 8L + bundle + inflated.Length;
        var result = new byte[file.Length - size + (int)boxSize];
        file[..offset].CopyTo(result);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(offset), (uint)boxSize);
        "jbrU"u8.CopyTo(result.AsSpan(offset + 4));
        payload[..bundle].CopyTo(result.AsSpan(offset + 8));
        inflated.GetBuffer().AsSpan(0, (int)inflated.Length).CopyTo(result.AsSpan(offset + 8 + bundle));
        file[(offset + size)..].CopyTo(result.AsSpan(offset + (int)boxSize));
        return result;
    }

    private static (int Offset, int Size)? FindStored(ReadOnlySpan<byte> file) => FindBox(file, "jbrU"u8);

    // The bundle's length in bytes: the jbrd reader reads it, then starts the Brotli part at the next byte boundary.
    private static int BundleLength(ReadOnlySpan<byte> payload)
    {
        var reader = new JxlBitReader(payload.ToArray());
        JxlJpegData.Read(reader);
        reader.JumpToByteBoundary();
        long bytes = reader.Position >> 3;
        return (int)Math.Min(bytes, payload.Length);
    }

    // The first top-level box of the type, with 32-bit sizes only, after the 12-byte signature box.
    private static (int Offset, int Size)? FindBox(ReadOnlySpan<byte> file, ReadOnlySpan<byte> type)
    {
        int position = 12;
        while (position + 8 <= file.Length)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(file[position..]);
            if (size == 0)
                size = (uint)(file.Length - position);
            if (size < 8 || size > file.Length - position)
                return null;
            if (file.Slice(position + 4, 4).SequenceEqual(type))
                return (position, (int)size);
            position += (int)size;
        }
        return null;
    }
}
