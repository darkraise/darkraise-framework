using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Testing;

public abstract record ConformanceVerdict
{
    private ConformanceVerdict() { }

    public sealed record Pass : ConformanceVerdict;

    public sealed record Skip(string Reason) : ConformanceVerdict;

    public sealed record Fail(string Message) : ConformanceVerdict;
}

public static class ConformanceRunner
{
    private static ReadOnlySpan<byte> PointerPrefix => "version https://git-lfs.github.com/spec/v1"u8;

    public static ConformanceVerdict Evaluate(
        CodecRegistry registry,
        ConformanceCase row,
        string formatDirectory,
        ToleranceTable tolerances,
        AssetGate gate,
        ConformanceGates gates
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(formatDirectory);
        ArgumentNullException.ThrowIfNull(tolerances);
        ArgumentNullException.ThrowIfNull(gates);

        if (gates is ConformanceGates.Unknown unknown)
            return new ConformanceVerdict.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(gate))
            return new ConformanceVerdict.Skip($"gate {ConformanceGates.GateName(gate)} not selected");

        try
        {
            string[] files =
            [
                row.Input,
                .. row.Reference is null ? [] : new[] { row.Reference },
                .. row.Frames ?? [],
                .. row.SubImages ?? [],
            ];
            foreach (var file in files)
            {
                string path = Path.Combine(formatDirectory, file);
                if (!File.Exists(path))
                    return gates is ConformanceGates.Only
                        ? new ConformanceVerdict.Fail($"corpus not generated: {file}")
                        : new ConformanceVerdict.Skip($"corpus not generated: {file}");
                if (IsPointer(path))
                    return gates is ConformanceGates.Only
                        ? new ConformanceVerdict.Fail($"LFS object missing: {file}")
                        : new ConformanceVerdict.Skip($"LFS object not fetched: {file}");
            }

            // A row with a reference hash may come from a generated corpus, whose local files nothing else checks: a
            // stale or edited input or reference would otherwise pass or fail the row silently.
            if (row.ReferenceSha256 is { } referenceSha256)
                foreach (var (file, expected) in new[] { (row.Input, row.Sha256), (row.Reference!, referenceSha256) })
                {
                    string actual = Convert.ToHexStringLower(
                        SHA256.HashData(File.ReadAllBytes(Path.Combine(formatDirectory, file)))
                    );
                    if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                        return new ConformanceVerdict.Fail($"{file} does not match its manifest hash: regenerate the corpus");
                }

            string? disagreement = Disagreement(registry, row, formatDirectory, tolerances);
            if (disagreement is null)
                return row.Pending is null
                    ? new ConformanceVerdict.Pass()
                    : new ConformanceVerdict.Fail(
                        $"{row.Id} now matches the reference: remove its pending mark and close {row.Pending}"
                    );
            return row.Pending is null
                ? new ConformanceVerdict.Fail(disagreement)
                : new ConformanceVerdict.Skip($"pending {row.Pending}: {disagreement}");
        }
        catch (Exception ex)
        {
            return new ConformanceVerdict.Fail($"{row.Id}: {ex}");
        }
    }

    // The registry refuses a file no codec's sniff accepts as an unknown format, whatever the file is. The exception a
    // row names is then the one the decoder of the row's extension gives the file; null when a codec took the file,
    // no decoder has the extension or that decoder does not refuse.
    private static FileFormatException? DecoderRefusal(CodecRegistry registry, IByteSource source, string extension)
    {
        if (registry.Detect(source, extension) is not null)
            return null;
        IImageCodec? decoder = registry.Codecs.FirstOrDefault(codec =>
            codec.Capabilities.HasFlag(CodecCapabilities.Decode)
            && codec.Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
        );
        try
        {
            decoder?.Identify(source, DecodeLimits.Default, CancellationToken.None);
        }
        catch (FileFormatException ex) when (ex is not CodecFaultException)
        {
            return ex;
        }
        return null;
    }

    // Returns null when the engine agrees with the reference. Only the decode call is classified: a typed refusal
    // is a disagreement to compare against the reference, and every other exception propagates to a Fail.
    private static string? Disagreement(
        CodecRegistry registry,
        ConformanceCase row,
        string formatDirectory,
        ToleranceTable tolerances
    )
    {
        bool decodeRow = row.Outcome switch
        {
            "decode" => true,
            "refuse" => false,
            _ => throw new InvalidDataException($"case {row.Id} has outcome '{row.Outcome}'"),
        };
        var tolerance = ToleranceFor(tolerances, row.ToleranceId);
        if (decodeRow && row.Frames is not null)
        {
            using var frameSource = ByteSource.FromFile(Path.Combine(formatDirectory, row.Input));
            return FramesDisagreement(registry, frameSource, row, formatDirectory, tolerance);
        }
        if (decodeRow && row.SubImages is not null)
        {
            using var subSource = ByteSource.FromFile(Path.Combine(formatDirectory, row.Input));
            return SubImagesDisagreement(registry, subSource, row, formatDirectory, tolerance);
        }
        string? tupleType = null;
        string? referencePath = decodeRow
            ? Path.Combine(
                formatDirectory,
                row.Reference ?? throw new InvalidDataException($"decode row {row.Id} has no reference")
            )
            : null;
        bool floatRow = referencePath?.EndsWith(".f32", StringComparison.Ordinal) == true;
        float[]? floats = floatRow
            ? FloatRowsFile.Read(
                referencePath!,
                row.Width ?? throw new InvalidDataException($"float row {row.Id} has no width"),
                row.Height ?? throw new InvalidDataException($"float row {row.Id} has no height"),
                row.Channels ?? throw new InvalidDataException($"float row {row.Id} has no channels")
            )
            : null;
        PixelBuffer? reference = decodeRow && !floatRow ? PamFile.Read(referencePath!, out tupleType) : null;
        bool cmyk = tupleType == "CMYK";
        bool lab = tupleType == "LAB";
        int? denominator = row.Decode is null ? null : Denominator(row);

        using var source = ByteSource.FromFile(Path.Combine(formatDirectory, row.Input));
        // A TGA has no signature, so every registry call takes the row's extension as its hint.
        string extension = Path.GetExtension(row.Input);
        EnginePixelBuffer? decoded = null;
        ImageInfo? info = null;
        FileFormatException? refusal = null;
        try
        {
            (decoded, info) = DecodeRow(registry, source, extension, denominator, native: cmyk || lab || floatRow);
        }
        catch (FileFormatException ex) when (ex is not CodecFaultException)
        {
            refusal = ex;
        }

        using (decoded)
        {
            if (!decodeRow)
            {
                if (refusal is null)
                    return $"decoded where the reference refused: {row.ReferenceMessage}";
                if (row.Exception is null)
                    return null;
                // A row that names its exception is refused with that type and no other.
                refusal = DecoderRefusal(registry, source, extension) ?? refusal;
                return refusal.GetType().Name == row.Exception
                    ? null
                    : $"refused with {refusal.GetType().Name} where the manifest records {row.Exception}: {refusal.Message}";
            }
            if (refusal is not null)
                return $"refused where the reference decoded: {refusal.GetType().Name}: {refusal.Message}";
            if (cmyk && decoded!.Format.ColorModel != ColorModel.Cmyk)
                return $"decoded {decoded.Format} where the reference is CMYK";
            if (lab && (decoded!.Format.ColorModel != ColorModel.Lab || decoded.Format.ChannelCount != 3))
                return $"decoded {decoded.Format} where the reference is Lab";
            return FormatDisagreement(row, info!)
                ?? (
                    floatRow ? CompareFloats(decoded!, floats!, row)
                    : lab ? CompareLab(decoded!, reference!.Value, tolerance)
                    : Compare(ToTesting(decoded!), reference!.Value, tolerance)
                )
                ?? WarningsDisagreement(row, info!)
                ?? InfoDisagreement(registry, source, extension, info!);
        }
    }

    // Every frame against its reference, the loop count and delays, and Decode of each frame index against the frame
    // DecodeFrames delivered.
    private static string? FramesDisagreement(
        CodecRegistry registry,
        IByteSource source,
        ConformanceCase row,
        string formatDirectory,
        ToleranceSpec tolerance
    )
    {
        var frames = new FrameCollector();
        string extension = Path.GetExtension(row.Input);
        try
        {
            ImageInfo info;
            try
            {
                info = registry.DecodeFrames(source, new DecodeRequest(), frames, extension);
            }
            catch (FileFormatException ex) when (ex is not CodecFaultException)
            {
                return $"refused where the reference decoded: {ex.GetType().Name}: {ex.Message}";
            }
            frames.Finish();
            if (frames.Buffers.Count != row.Frames!.Count)
                return $"decoded {frames.Buffers.Count} frames where the reference has {row.Frames.Count}";
            if (FormatDisagreement(row, info) is { } format)
                return format;
            if (FrameSizesDisagreement(registry, source, row, frames.Sizes) is { } sizes)
                return sizes;
            for (int i = 0; i < row.Frames.Count; i++)
            {
                var reference = PamFile.Read(Path.Combine(formatDirectory, row.Frames[i]), out _);
                if (Compare(ToTesting(frames.Buffers[i]), reference, tolerance) is { } frameDiff)
                    return $"frame {i}: {frameDiff}";
            }
            if (info.Animation?.LoopCount != row.LoopCount)
                return $"loop count {info.Animation?.LoopCount} differs from the reference's {row.LoopCount}";
            long[] delays = [.. info.Animation?.FrameDelays.Select(d => d.Ticks) ?? []];
            if (row.DelayTicks is not null && !delays.SequenceEqual(row.DelayTicks))
                return $"delays [{string.Join(", ", delays)}] differ from the reference's [{string.Join(", ", row.DelayTicks)}]";
            if (WarningsDisagreement(row, info) is { } warnings)
                return warnings;
            for (int n = 0; n < frames.Buffers.Count; n++)
            {
                using var buffer = new BufferSink();
                ImageInfo single = registry.Decode(
                    source,
                    new DecodeRequest { Frame = n },
                    new ConvertingSink(buffer, PixelFormat.Rgba16),
                    extension
                );
                using var decoded = buffer.TakeBuffer();
                if (Compare(ToTesting(decoded), ToTesting(frames.Buffers[n]), tolerance) is { } singleDiff)
                    return $"Decode of frame {n} differs from DecodeFrames' frame {n}: {singleDiff}";
                if (
                    Agreement(registry.Identify(source, extensionHint: extension), single, $"Decode of frame {n}") is
                    { } decodeInfo
                )
                    return decodeInfo;
            }
            return Agreement(registry.Identify(source, extensionHint: extension), info, "DecodeFrames");
        }
        finally
        {
            frames.Dispose();
        }
    }

    // Frame i decoded alone through Decode against SubImages[i], and Identify's frame count against the list's.
    private static string? SubImagesDisagreement(
        CodecRegistry registry,
        IByteSource source,
        ConformanceCase row,
        string formatDirectory,
        ToleranceSpec tolerance
    )
    {
        ImageInfo identified;
        try
        {
            identified = registry.Identify(source);
        }
        catch (FileFormatException ex) when (ex is not CodecFaultException)
        {
            return $"refused where the reference decoded: {ex.GetType().Name}: {ex.Message}";
        }
        if (identified.FrameCount != row.SubImages!.Count)
            return $"Identify reports {identified.FrameCount} frames where the reference has {row.SubImages.Count} sub-images";
        for (int i = 0; i < row.SubImages.Count; i++)
        {
            using var buffer = new BufferSink();
            ImageInfo info = registry.Decode(
                source,
                new DecodeRequest { Frame = i },
                new ConvertingSink(buffer, PixelFormat.Rgba16)
            );
            using var decoded = buffer.TakeBuffer();
            var reference = PamFile.Read(Path.Combine(formatDirectory, row.SubImages[i]), out _);
            if (Compare(ToTesting(decoded), reference, tolerance) is { } diff)
                return $"sub-image {i}: {diff}";
            if (Agreement(identified, info, $"Decode of frame {i}") is { } disagreement)
                return disagreement;
        }
        return null;
    }

    private static string? FormatDisagreement(ConformanceCase row, ImageInfo info)
    {
        if (row.PixelFormat is null)
            return null;
        if (!ConformancePixelFormats.TryParse(row.PixelFormat, out var expected))
            throw new InvalidDataException($"case {row.Id} has pixelFormat '{row.PixelFormat}'");
        return info.PixelFormat == expected
            ? null
            : $"pixel format: expected {row.PixelFormat}, decoded {ConformancePixelFormats.Name(info.PixelFormat)}";
    }

    // Each frame's stored size in frame order, and Identify's size against frame 0's.
    private static string? FrameSizesDisagreement(
        CodecRegistry registry,
        IByteSource source,
        ConformanceCase row,
        List<SizeI> decoded
    )
    {
        if (row.FrameSizes is not { } expected)
            return null;
        string extension = Path.GetExtension(row.Input);
        for (int i = 0; i < expected.Count; i++)
            if (decoded[i] != expected[i])
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"frame {i}: expected {expected[i].Width}x{expected[i].Height}, decoded {decoded[i].Width}x{decoded[i].Height}"
                );
        ImageInfo identified = registry.Identify(source, extensionHint: extension);
        return identified.Width == expected[0].Width && identified.Height == expected[0].Height
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Identify reports {identified.Width}x{identified.Height} where frame 0 is {expected[0].Width}x{expected[0].Height}"
            );
    }

    // A float reference: every float compared by its bits, so -0 differs from 0 and each NaN payload counts. Float16
    // samples widen to Float32 first, which is exact.
    private static string? CompareFloats(EnginePixelBuffer decoded, float[] reference, ConformanceCase row)
    {
        bool half = decoded.Format.SampleType == SampleType.Float16;
        if ((decoded.Format.SampleType != SampleType.Float32 && !half) || decoded.Format.ChannelCount != row.Channels)
            return $"decoded {decoded.Format} where the reference has {row.Channels} float channels";
        if (decoded.Width != row.Width || decoded.Height != row.Height)
            return string.Create(
                CultureInfo.InvariantCulture,
                $"size {decoded.Width}x{decoded.Height} differs from the reference's {row.Width}x{row.Height}"
            );
        int perRow = decoded.Width * row.Channels!.Value;
        for (int y = 0; y < decoded.Height; y++)
        {
            ReadOnlySpan<byte> line = decoded.GetRow(0, y);
            for (int i = 0; i < perRow; i++)
            {
                float sample = half
                    ? (float)MemoryMarshal.Read<Half>(line[(i * 2)..])
                    : MemoryMarshal.Read<float>(line[(i * 4)..]);
                int index = y * perRow + i;
                int a = BitConverter.SingleToInt32Bits(sample),
                    e = BitConverter.SingleToInt32Bits(reference[index]);
                if (a != e)
                    return string.Create(
                        CultureInfo.InvariantCulture,
                        $"sample {index} differs: {sample:R} (0x{a:X8}) vs {reference[index]:R} (0x{e:X8})"
                    );
            }
        }
        return null;
    }

    // A Lab reference holds L, a and b as the codec's Lab format of the reference's depth holds them.
    private static string? CompareLab(EnginePixelBuffer decoded, PixelBuffer reference, ToleranceSpec tolerance)
    {
        bool wide = decoded.Format.SampleType == SampleType.UInt16;
        if ((reference.Depth == BitDepth.Sixteen) != wide)
            return $"decoded {decoded.Format} where the reference has {(reference.Depth == BitDepth.Sixteen ? 16 : 8)}-bit Lab samples";
        var buffer = PixelBuffer.Allocate(decoded.Width, decoded.Height, 3, reference.Depth);
        for (int y = 0; y < decoded.Height; y++)
        {
            ReadOnlySpan<byte> row = decoded.GetRow(0, y);
            for (int i = 0; i < decoded.Width * 3; i++)
                buffer.SetSample(i / 3, y, i % 3, wide ? MemoryMarshal.Read<ushort>(row[(i * 2)..]) : row[i]);
        }
        return Compare(buffer, reference, tolerance);
    }

    private static string? WarningsDisagreement(ConformanceCase row, ImageInfo info)
    {
        if (row.Warnings is null)
            return null;
        string[] codes = [.. info.Warnings.Select(w => w.Code)];
        return codes.SequenceEqual(row.Warnings)
            ? null
            : $"warnings [{string.Join(", ", codes)}] differ from the expected [{string.Join(", ", row.Warnings)}]";
    }

    // A29: Identify, Decode and DecodeFrames describe the same frame count, animation and pixel format. A sink that
    // declines frame 0 makes DecodeFrames describe the file without decoding it again.
    private static string? InfoDisagreement(CodecRegistry registry, IByteSource source, string extension, ImageInfo decoded)
    {
        ImageInfo identified = registry.Identify(source, extensionHint: extension);
        return Agreement(identified, decoded, "Decode")
            ?? Agreement(
                identified,
                registry.DecodeFrames(source, new DecodeRequest(), new DecliningFrames(), extension),
                "DecodeFrames"
            );
    }

    private static string? Agreement(ImageInfo identified, ImageInfo other, string call) =>
        identified.FrameCount == other.FrameCount
        && Equals(identified.Animation, other.Animation)
        && identified.PixelFormat == other.PixelFormat
            ? null
            : $"{call} reports {other.FrameCount} frames, animation {other.Animation}, {other.PixelFormat} where Identify reports "
                + $"{identified.FrameCount} frames, animation {identified.Animation}, {identified.PixelFormat}";

    private sealed class DecliningFrames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => null;
    }

    // Gathers each delivered frame as Rgba16, and the size its header gave.
    private sealed class FrameCollector : IFrameSink, IDisposable
    {
        private readonly List<BufferSink> _sinks = [];

        public List<EnginePixelBuffer> Buffers { get; } = [];

        public List<SizeI> Sizes { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            TakeLast();
            var sink = new BufferSink();
            _sinks.Add(sink);
            return new SizeRecorder(new ConvertingSink(sink, PixelFormat.Rgba16), Sizes);
        }

        public void Dispose()
        {
            foreach (var buffer in Buffers)
                buffer.Dispose();
            foreach (var sink in _sinks)
                sink.Dispose();
        }

        // A frame's buffer is taken once its rows are all written: when the next frame begins, or at Finish.
        private void TakeLast()
        {
            if (_sinks.Count > Buffers.Count)
                Buffers.Add(_sinks[^1].TakeBuffer());
        }

        public void Finish() => TakeLast();
    }

    private sealed class SizeRecorder(IPixelSink inner, List<SizeI> sizes) : IPixelSink
    {
        public void Begin(ImageHeader header)
        {
            sizes.Add(header.Size);
            inner.Begin(header);
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            inner.WriteRows(plane, y, rowCount, rows, stride);
    }

    // A CMYK reference holds the stored values and a PFM reference the floats, so those rows decode to the codec's
    // native format.
    private static (EnginePixelBuffer Buffer, ImageInfo Info) DecodeRow(
        CodecRegistry registry,
        IByteSource source,
        string extension,
        int? denominator,
        bool native
    )
    {
        PixelFormat? target = native ? null : PixelFormat.Rgba16;
        var request = new DecodeRequest();
        if (denominator is { } d)
        {
            ImageInfo identified = registry.Identify(source, extensionHint: extension);
            request = new DecodeRequest { TargetSize = new SizeI(CeilDiv(identified.Width, d), CeilDiv(identified.Height, d)) };
        }
        using var buffer = new BufferSink();
        ImageInfo info = registry.Decode(
            source,
            request,
            target is { } format ? new ConvertingSink(buffer, format) : buffer,
            extension
        );
        return (buffer.TakeBuffer(), info);
    }

    private static int CeilDiv(int value, int d) => (value + d - 1) / d;

    private static int Denominator(ConformanceCase row) =>
        row.Decode!.Scale switch
        {
            "1/2" => 2,
            "1/4" => 4,
            "1/8" => 8,
            _ => throw new InvalidDataException($"case {row.Id} has decode scale '{row.Decode.Scale}'"),
        };

    private static ToleranceSpec ToleranceFor(ToleranceTable tolerances, string toleranceId)
    {
        int slash = toleranceId.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0)
            throw new InvalidDataException($"toleranceId '{toleranceId}' has no '/'");
        return tolerances.For(toleranceId[..slash], toleranceId[(slash + 1)..], BitDepth.Sixteen);
    }

    private static bool IsPointer(string path)
    {
        using var stream = File.OpenRead(path);
        var prefix = new byte[PointerPrefix.Length];
        int read = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        return read == prefix.Length && prefix.AsSpan().SequenceEqual(PointerPrefix);
    }

    // Rgba16 or CMYK; 8-bit samples widen to 16 bits by bit replication (v * 257), as the references do.
    private static PixelBuffer ToTesting(EnginePixelBuffer decoded)
    {
        bool wide = decoded.Format.SampleType == SampleType.UInt16;
        var buffer = PixelBuffer.Allocate(decoded.Width, decoded.Height, 4, BitDepth.Sixteen);
        for (int y = 0; y < decoded.Height; y++)
        {
            ReadOnlySpan<byte> row = decoded.GetRow(0, y);
            for (int i = 0; i < decoded.Width * 4; i++)
                buffer.SetSample(i / 4, y, i % 4, wide ? MemoryMarshal.Read<ushort>(row[(i * 2)..]) : row[i] * 257);
        }
        return buffer;
    }

    private static string? Compare(PixelBuffer actual, PixelBuffer reference, ToleranceSpec tolerance)
    {
        if (actual.Width != reference.Width || actual.Height != reference.Height)
            return string.Create(
                CultureInfo.InvariantCulture,
                $"size {actual.Width}x{actual.Height} differs from the reference's {reference.Width}x{reference.Height}"
            );
        var result = ImageCompare.Diff(actual, reference, tolerance);
        if (result.Pass)
            return null;
        for (int y = 0; y < actual.Height; y++)
        for (int x = 0; x < actual.Width; x++)
        for (int c = 0; c < actual.Channels; c++)
        {
            int a = actual.SampleAt(x, y, c),
                e = reference.SampleAt(x, y, c);
            if (a != e)
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"sample differs at ({x}, {y}) channel {c}: {a} vs {e}; max delta {result.MaxDelta}, mean delta {result.MeanDelta}"
                );
        }
        throw new UnreachableException("ImageCompare failed two identical images.");
    }
}
