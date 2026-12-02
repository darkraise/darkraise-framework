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
    public const string FramesPendingReason = "frames case: per-frame comparison not yet implemented";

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
            string[] files = [row.Input, .. row.Reference is null ? [] : new[] { row.Reference }, .. row.Frames ?? []];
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

            if (row.Frames is not null)
                return new ConformanceVerdict.Skip(FramesPendingReason);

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
        FileFormatException? refusal = null;
        try
        {
            decoded = DecodeRow(registry, source, denominator, cmyk);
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
            return Compare(ToTesting(decoded!), reference!.Value, tolerance);
        }
    }

    // A CMYK reference holds the stored values, so a CMYK row decodes to the codec's native format.
    private static EnginePixelBuffer DecodeRow(CodecRegistry registry, IByteSource source, int? denominator, bool cmyk)
    {
        PixelFormat? target = cmyk ? null : PixelFormat.Rgba16;
        if (denominator is not { } d)
            return registry.DecodeToBuffer(source, target: target);
        ImageInfo info = registry.Identify(source);
        var request = new DecodeRequest { TargetSize = new SizeI(CeilDiv(info.Width, d), CeilDiv(info.Height, d)) };
        using var buffer = new BufferSink();
        registry.Decode(source, request, target is { } format ? new ConvertingSink(buffer, format) : buffer);
        return buffer.TakeBuffer();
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
