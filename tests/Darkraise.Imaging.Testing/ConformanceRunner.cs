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
        PixelBuffer? reference = decodeRow
            ? PamFile.Read(
                Path.Combine(
                    formatDirectory,
                    row.Reference ?? throw new InvalidDataException($"decode row {row.Id} has no reference")
                ),
                out tupleType
            )
            : null;
        bool cmyk = tupleType == "CMYK";
        int? denominator = row.Decode is null ? null : Denominator(row);

        using var source = ByteSource.FromFile(Path.Combine(formatDirectory, row.Input));
        EnginePixelBuffer? decoded = null;
        ImageInfo? info = null;
        FileFormatException? refusal = null;
        try
        {
            (decoded, info) = DecodeRow(registry, source, denominator, cmyk);
        }
        catch (FileFormatException ex) when (ex is not CodecFaultException)
        {
            refusal = ex;
        }

        using (decoded)
        {
            if (!decodeRow)
                return refusal is null ? $"decoded where the reference refused: {row.ReferenceMessage}" : null;
            if (refusal is not null)
                return $"refused where the reference decoded: {refusal.GetType().Name}: {refusal.Message}";
            if (cmyk && decoded!.Format.ColorModel != ColorModel.Cmyk)
                return $"decoded {decoded.Format} where the reference is CMYK";
            return Compare(ToTesting(decoded!), reference!.Value, tolerance)
                ?? WarningsDisagreement(row, info!)
                ?? InfoDisagreement(registry, source, info!);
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
        try
        {
            ImageInfo info;
            try
            {
                info = registry.DecodeFrames(source, new DecodeRequest(), frames);
            }
            catch (FileFormatException ex) when (ex is not CodecFaultException)
            {
                return $"refused where the reference decoded: {ex.GetType().Name}: {ex.Message}";
            }
            frames.Finish();
            if (frames.Buffers.Count != row.Frames!.Count)
                return $"decoded {frames.Buffers.Count} frames where the reference has {row.Frames.Count}";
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
                    new ConvertingSink(buffer, PixelFormat.Rgba16)
                );
                using var decoded = buffer.TakeBuffer();
                if (Compare(ToTesting(decoded), ToTesting(frames.Buffers[n]), tolerance) is { } singleDiff)
                    return $"Decode of frame {n} differs from DecodeFrames' frame {n}: {singleDiff}";
                if (Agreement(registry.Identify(source), single, $"Decode of frame {n}") is { } decodeInfo)
                    return decodeInfo;
            }
            return Agreement(registry.Identify(source), info, "DecodeFrames");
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
    private static string? InfoDisagreement(CodecRegistry registry, IByteSource source, ImageInfo decoded)
    {
        ImageInfo identified = registry.Identify(source);
        return Agreement(identified, decoded, "Decode")
            ?? Agreement(identified, registry.DecodeFrames(source, new DecodeRequest(), new DecliningFrames()), "DecodeFrames");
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

    // Gathers each delivered frame as Rgba16.
    private sealed class FrameCollector : IFrameSink, IDisposable
    {
        private readonly List<BufferSink> _sinks = [];

        public List<EnginePixelBuffer> Buffers { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            TakeLast();
            var sink = new BufferSink();
            _sinks.Add(sink);
            return new ConvertingSink(sink, PixelFormat.Rgba16);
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

    // A CMYK reference holds the stored values, so a CMYK row decodes to the codec's native format.
    private static (EnginePixelBuffer Buffer, ImageInfo Info) DecodeRow(
        CodecRegistry registry,
        IByteSource source,
        int? denominator,
        bool cmyk
    )
    {
        PixelFormat? target = cmyk ? null : PixelFormat.Rgba16;
        var request = new DecodeRequest();
        if (denominator is { } d)
        {
            ImageInfo identified = registry.Identify(source);
            request = new DecodeRequest { TargetSize = new SizeI(CeilDiv(identified.Width, d), CeilDiv(identified.Height, d)) };
        }
        using var buffer = new BufferSink();
        ImageInfo info = registry.Decode(source, request, target is { } format ? new ConvertingSink(buffer, format) : buffer);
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
        for (int c = 0; c < 4; c++)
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
