using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.IO;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using EnginePixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Testing;

/// <summary>The metadata files of a <c>conformance/webp-encode</c> case, each relative to the corpus directory.</summary>
public sealed record WebPEncodeMetadata(string? Icc, string? Exif, string? Xmp);

/// <summary>
/// One case of <c>conformance/webp-encode/encode.json</c>: its 8-bit <c>RGB_ALPHA</c> source frames, options,
/// metadata, orientation and import format, and the SHA-256 of libwebp's encode (<c>references/&lt;Id&gt;.webp</c>).
/// <see cref="Pending"/> names the task that turns the case green.
/// </summary>
public sealed record WebPEncodeCase(
    string Id,
    IReadOnlyList<string> Sources,
    IReadOnlyList<int>? DurationsMs,
    bool Lossless,
    int Quality,
    int Effort,
    bool Exact,
    int LoopCount,
    int MaxKeyframeDistance,
    WebPEncodeMetadata? Metadata,
    int Orientation,
    string Format,
    string Sha256,
    string? Pending
)
{
    public string Output => $"references/{Id}.webp";

    /// <summary>Every input file the case reads: its frames and metadata.</summary>
    public IEnumerable<string> Files =>
        Metadata is null ? Sources : [.. Sources, .. new[] { Metadata.Icc, Metadata.Exif, Metadata.Xmp }.OfType<string>()];
}

/// <summary>
/// Where a macroblock's tokens start: its token partition, its index in raster order and the bytes that partition held
/// before it, as <c>Vp8Encoder.MacroblockHook</c> reports them.
/// </summary>
public readonly record struct WebPMacroblockStart(int Partition, int Macroblock, long Offset);

/// <summary>
/// The <c>webp-encode</c> corpus: its loader, the case-to-options mapping and the encode both the theory and
/// <c>tools/conformance/webp-encode-host</c> run, and the mismatch report.
/// </summary>
public sealed record WebPEncodeCorpus(int SchemaVersion, IReadOnlyList<string> Files, IReadOnlyList<WebPEncodeCase> Cases)
{
    public static WebPEncodeCorpus Load(string directory)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "encode.json")));
        var root = document.RootElement;
        var files = root.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("file").GetString()!).ToArray();
        var cases = root.GetProperty("cases").EnumerateArray().Select(ReadCase).ToArray();
        return new WebPEncodeCorpus(root.GetProperty("schemaVersion").GetInt32(), files, cases);
    }

    /// <summary>
    /// Reads one case file of <c>generate.py</c>'s form (every path relative to the file) and returns the case with the
    /// directory its paths are relative to.
    /// </summary>
    public static (WebPEncodeCase Case, string Directory) LoadCase(string caseFile)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(caseFile));
        return (ReadCase(document.RootElement), Path.GetDirectoryName(Path.GetFullPath(caseFile))!);
    }

    private static WebPEncodeCase ReadCase(JsonElement c)
    {
        var options = c.GetProperty("options");
        var source = c.GetProperty("source");
        string[] sources =
            source.ValueKind == JsonValueKind.Array
                ? source.EnumerateArray().Select(s => s.GetString()!).ToArray()
                : [source.GetString()!];
        var durations = c.GetProperty("durationsMs");
        var metadata = c.GetProperty("metadata");
        return new WebPEncodeCase(
            c.GetProperty("id").GetString()!,
            sources,
            durations.ValueKind == JsonValueKind.Array ? durations.EnumerateArray().Select(d => d.GetInt32()).ToArray() : null,
            options.GetProperty("lossless").GetBoolean(),
            options.GetProperty("quality").GetInt32(),
            options.GetProperty("effort").GetInt32(),
            options.GetProperty("exact").GetBoolean(),
            options.GetProperty("loopCount").GetInt32(),
            options.GetProperty("maxKeyframeDistance").GetInt32(),
            metadata.ValueKind == JsonValueKind.Object
                ? new WebPEncodeMetadata(Text(metadata, "icc"), Text(metadata, "exif"), Text(metadata, "xmp"))
                : null,
            c.GetProperty("orientation").GetInt32(),
            c.GetProperty("format").GetString()!,
            c.TryGetProperty("sha256", out var sha) ? sha.GetString()! : "",
            c.TryGetProperty("pending", out var pending) ? pending.GetString() : null
        );
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The EXIF a managed encode of <paramref name="orientation"/> writes: <c>ExifOrientation.Stamp</c>.</summary>
    public static byte[]? StampExif(byte[]? exif, int orientation) => ExifOrientation.Stamp(exif, orientation);

    /// <summary>The case's metadata as the encoder receives it, read from <paramref name="directory"/>; null without any.</summary>
    public static ImageMetadata? ReadMetadata(string directory, WebPEncodeCase row) =>
        row.Metadata is not { } files
            ? null
            : new ImageMetadata(
                IccProfile: Block(directory, files.Icc),
                Exif: Block(directory, files.Exif),
                Xmp: Block(directory, files.Xmp)
            );

    /// <summary>The case's options, each mapped onto its <see cref="WebPEncoderOptions"/> property.</summary>
    public static WebPEncoderOptions Options(WebPEncodeCase row, ImageMetadata? metadata) =>
        new()
        {
            Lossless = row.Lossless,
            Quality = row.Quality,
            Effort = row.Effort,
            Exact = row.Exact,
            LoopCount = row.LoopCount,
            MaxKeyframeDistance = row.MaxKeyframeDistance,
            Metadata = metadata,
        };

    /// <summary>Encodes the case's frames, in its import format and orientation, through <see cref="WebPCodec.Encode"/>.</summary>
    public static byte[] Encode(string directory, WebPEncodeCase row, CancellationToken cancellationToken = default)
    {
        var format = row.Format switch
        {
            "Rgba8" => EnginePixelFormat.Rgba8,
            "Bgra8" => EnginePixelFormat.Bgra8,
            _ => throw new InvalidDataException($"{row.Id}: unknown format {row.Format}"),
        };
        var frames = new List<EncodeFrame>();
        try
        {
            for (int k = 0; k < row.Sources.Count; k++)
            {
                var buffer = ReadRgba8(Path.Combine(directory, row.Sources[k]), format);
                buffer.Orientation = row.Orientation;
                frames.Add(new EncodeFrame(buffer, TimeSpan.FromMilliseconds(row.DurationsMs?[k] ?? 0)));
            }
            using var output = new MemoryStream();
            new WebPCodec().Encode(frames, output, Options(row, ReadMetadata(directory, row)), cancellationToken);
            return output.ToArray();
        }
        finally
        {
            foreach (var frame in frames)
                frame.Buffer.Dispose();
        }
    }

    /// <summary>Runs <paramref name="encode"/> with every VP8 macroblock start it codes added to <paramref name="macroblocks"/>.</summary>
    public static byte[] WithMacroblocks(Func<byte[]> encode, List<WebPMacroblockStart> macroblocks)
    {
        ArgumentNullException.ThrowIfNull(encode);
        ArgumentNullException.ThrowIfNull(macroblocks);
        Action<int, int, long>? previous = Vp8Encoder.MacroblockHook;
        Vp8Encoder.MacroblockHook = (partition, macroblock, offset) =>
            macroblocks.Add(new WebPMacroblockStart(partition, macroblock, offset));
        try
        {
            return encode();
        }
        finally
        {
            Vp8Encoder.MacroblockHook = previous;
        }
    }

    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>
    /// Writes <c>&lt;id&gt;.managed.webp</c> and <c>&lt;id&gt;.expected.webp</c> under <paramref name="artifacts"/> and
    /// returns <c>first difference at byte &lt;n&gt; in chunk &lt;fourcc&gt; at &lt;offset&gt;</c>: the first byte where
    /// the two differ (the shorter length when one is a prefix of the other) and the innermost chunk of the expected
    /// file's structure listing that holds it (<c>RIFF</c> at 0 inside the file header). Inside a VP8 token partition,
    /// with the <paramref name="macroblocks"/> the managed encode reported, it adds <c>, partition &lt;p&gt;, macroblock
    /// &lt;m&gt;</c>: the last macroblock of that partition to start at or before the byte.
    /// </summary>
    public static string MismatchReport(
        string id,
        byte[] expected,
        byte[] actual,
        string artifacts,
        IReadOnlyList<WebPMacroblockStart>? macroblocks = null
    )
    {
        Directory.CreateDirectory(artifacts);
        File.WriteAllBytes(Path.Combine(artifacts, $"{id}.managed.webp"), actual);
        File.WriteAllBytes(Path.Combine(artifacts, $"{id}.expected.webp"), expected);
        int length = Math.Min(expected.Length, actual.Length);
        int at = expected.AsSpan(0, length).CommonPrefixLength(actual.AsSpan(0, length));
        string fourCc = "RIFF";
        long offset = 0;
        long size = 0;
        try
        {
            var file = WebPChunkWalker.Walk(ByteSource.FromMemory(expected), new DecodeLimits(), CancellationToken.None);
            foreach (var chunk in file.Chunks)
            {
                if (at >= chunk.Offset && at < chunk.Offset + 8 + chunk.Size + (chunk.Size & 1))
                    (fourCc, offset, size) = (chunk.FourCc, chunk.Offset, chunk.Size);
            }
        }
        catch (Exception error) when (error is MalformedFileException or UnsupportedFormatException)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"first difference at byte {at} (the expected file does not walk)"
            );
        }
        string report = string.Create(
            CultureInfo.InvariantCulture,
            $"first difference at byte {at} in chunk {fourCc} at {offset}"
        );
        if (
            fourCc == "VP8 "
            && macroblocks is { Count: > 0 }
            && TokenPartition(expected, offset + 8, size, at, macroblocks) is { } where
        )
            report += string.Create(
                CultureInfo.InvariantCulture,
                $", partition {where.Partition}, macroblock {where.Macroblock}"
            );
        return report;
    }

    // The token partition holding byte at of the VP8 payload at data (the bytes before at are the managed encode's, so
    // its partition count applies), and the last of its macroblocks to start at or before it.
    private static (int Partition, int Macroblock)? TokenPartition(
        byte[] file,
        long data,
        long size,
        long at,
        IReadOnlyList<WebPMacroblockStart> macroblocks
    )
    {
        const int FrameHeaderSize = 10;
        if (at < data + FrameHeaderSize)
            return null;
        int size0 = (int)((file[data] | (uint)file[data + 1] << 8 | (uint)file[data + 2] << 16) >> 5 & 0x7ffff);
        int parts = macroblocks.Max(m => m.Partition) + 1;
        long table = data + FrameHeaderSize + size0;
        long start = table + 3L * (parts - 1);
        for (int p = 0; p < parts; p++)
        {
            long end =
                p < parts - 1
                    ? start + (file[table + 3 * p] | file[table + 3 * p + 1] << 8 | file[table + 3 * p + 2] << 16)
                    : data + size;
            if (at >= start && at < end)
            {
                long within = at - start;
                WebPMacroblockStart? covering = null;
                foreach (WebPMacroblockStart m in macroblocks)
                {
                    if (m.Partition == p && m.Offset <= within)
                        covering = m;
                }
                return covering is { } found ? (p, found.Macroblock) : null;
            }
            start = end;
        }
        return null;
    }

    private static byte[]? Block(string directory, string? file) =>
        file is null ? null : File.ReadAllBytes(Path.Combine(directory, file));

    // The generator's PAMs: P7, RGB_ALPHA, MAXVAL 255; Bgra8 swaps red and blue.
    public static EnginePixelBuffer ReadRgba8(string path, EnginePixelFormat format)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int end = bytes.AsSpan().IndexOf("ENDHDR\n"u8);
        if (!bytes.AsSpan().StartsWith("P7\n"u8) || end < 0)
            throw new InvalidDataException($"{path}: not a PAM");
        var fields = Encoding
            .ASCII.GetString(bytes, 3, end - 3)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2))
            .ToDictionary(p => p[0], p => p[1]);
        int width = int.Parse(fields["WIDTH"], CultureInfo.InvariantCulture);
        int height = int.Parse(fields["HEIGHT"], CultureInfo.InvariantCulture);
        if (fields["DEPTH"] != "4" || fields["MAXVAL"] != "255" || fields["TUPLTYPE"] != "RGB_ALPHA")
            throw new InvalidDataException($"{path}: not an 8-bit RGB_ALPHA PAM");
        var samples = bytes.AsSpan(end + 7);
        if (samples.Length != width * height * 4)
            throw new InvalidDataException($"{path}: {samples.Length} sample bytes for {width}x{height}");
        var buffer = EnginePixelBuffer.Allocate(width, height, format);
        for (int y = 0; y < height; y++)
        {
            var row = buffer.GetRow(0, y);
            samples.Slice(y * width * 4, width * 4).CopyTo(row);
            if (format == EnginePixelFormat.Bgra8)
            {
                for (int x = 0; x < width * 4; x += 4)
                    (row[x], row[x + 2]) = (row[x + 2], row[x]);
            }
        }
        return buffer;
    }
}
