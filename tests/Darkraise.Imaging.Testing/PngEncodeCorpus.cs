using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using EnginePixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// One case of <c>conformance/png-encode/encode.json</c>. <see cref="Source"/> is a prefix: the frames are
/// <c>&lt;Source&gt;-&lt;i&gt;.pam</c>, 8- or 16-bit <c>RGB_ALPHA</c>. <see cref="Sha256"/> and <see cref="HashMode"/> are null
/// only in the generator's first pass, before the encoder host wrote the outputs, and so is <see cref="Written"/>.
/// <see cref="Output"/> (<c>expected</c>) is the managed encoder's recorded output.
/// </summary>
public sealed record PngEncodeCase(
    string Id,
    string Source,
    string Format,
    PngColorType? ColorType,
    int? BitDepth,
    bool Interlace,
    int? LoopCount,
    IReadOnlyList<int>? DelaysMs,
    string? Icc,
    string? Exif,
    string? Xmp,
    int Orientation,
    string? Sha256,
    string? HashMode,
    PngWrittenForm? Written,
    string Output
);

/// <summary>The form the recorded output is written in, read from its IHDR and tRNS by the generator.</summary>
public sealed record PngWrittenForm(PngColorType ColorType, int BitDepth, bool Trns);

/// <summary>
/// The <c>png-encode</c> corpus: its loader, and the one encode path both the encode theory and the generator's encoder
/// host (<c>tools/conformance/png-encode-host</c>) run, so libpng's check of the recorded outputs covers the theory's.
/// </summary>
public sealed record PngEncodeCorpus(int SchemaVersion, IReadOnlyList<string> Sources, IReadOnlyList<PngEncodeCase> Cases)
{
    private static readonly string[] Formats =
    [
        "Gray8",
        "Gray16",
        "GrayAlpha8",
        "GrayAlpha16",
        "Rgb8",
        "Rgb16",
        "Rgba8",
        "Rgba16",
        "Bgra8",
        "Bgra16",
    ];

    public static PngEncodeCorpus Load(string directory)
    {
        string path = Path.Combine(directory, "encode.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var sources = root.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("file").GetString()!).ToArray();
        var cases = root.GetProperty("cases").EnumerateArray().Select(c => ReadCase(c, path)).ToArray();
        return new PngEncodeCorpus(root.GetProperty("schemaVersion").GetInt32(), sources, cases);
    }

    /// <summary>The frame files of a case's source, in order, relative to the corpus directory.</summary>
    public static IReadOnlyList<string> FrameFiles(string directory, string source)
    {
        var files = new List<string>();
        while (File.Exists(Path.Combine(directory, $"{source}-{files.Count}.pam")))
            files.Add($"{source}-{files.Count}.pam");
        return files;
    }

    /// <summary>Encodes the case's frames, read as its format, with its options, through the default registry.</summary>
    public static byte[] Encode(string directory, PngEncodeCase row, CodecRegistry registry)
    {
        var format = FormatOf(row.Format);
        var frames = new List<EncodeFrame>();
        try
        {
            var files = FrameFiles(directory, row.Source);
            if (files.Count == 0)
                throw new InvalidDataException($"{row.Id}: no frame {row.Source}-0.pam");
            for (int i = 0; i < files.Count; i++)
            {
                var buffer = ReadFrame(Path.Combine(directory, files[i]), format);
                buffer.Orientation = row.Orientation;
                var delay = row.DelaysMs is { } delays ? TimeSpan.FromMilliseconds(delays[i]) : TimeSpan.Zero;
                frames.Add(new EncodeFrame(buffer, delay));
            }
            var options = new PngEncoderOptions
            {
                ColorType = row.ColorType,
                BitDepth = row.BitDepth,
                Interlace = row.Interlace,
                LoopCount = row.LoopCount ?? 0,
                Metadata =
                    row.Icc is null && row.Exif is null && row.Xmp is null
                        ? null
                        : new ImageMetadata(
                            IccProfile: Block(directory, row.Icc),
                            Exif: Block(directory, row.Exif),
                            Xmp: Block(directory, row.Xmp)
                        ),
            };
            using var output = new MemoryStream();
            registry.Encode("png", frames, output, options);
            return output.ToArray();
        }
        finally
        {
            foreach (var frame in frames)
                frame.Buffer.Dispose();
        }
    }

    /// <summary>
    /// The case hash: <c>file</c> is the SHA-256 of the bytes; <c>inflated</c> hashes the signature, every chunk but
    /// <c>IDAT</c> and <c>fdAT</c> whole, and each run of consecutive <c>IDAT</c> (or <c>fdAT</c>) chunks as its type
    /// followed by the inflated data (sequence numbers dropped), so a different deflate output hashes the same.
    /// </summary>
    public static string Hash(ReadOnlySpan<byte> png, string mode)
    {
        if (mode == "file")
            return Convert.ToHexStringLower(SHA256.HashData(png));
        if (mode != "inflated")
            throw new ArgumentException($"unknown hash mode {mode}", nameof(mode));
        using var canonical = new MemoryStream();
        canonical.Write(png[..8]);
        using var run = new MemoryStream();
        string? runType = null;
        int at = 8;
        while (at + 12 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png[at..]);
            string type = Encoding.ASCII.GetString(png.Slice(at + 4, 4));
            var body = png.Slice(at + 8, length);
            if (type != runType && runType is not null)
                Flush(canonical, run, ref runType);
            if (type is "IDAT" or "fdAT")
            {
                runType = type;
                run.Write(type == "fdAT" ? body[4..] : body);
            }
            else
            {
                canonical.Write(png.Slice(at, length + 12));
            }
            at += length + 12;
        }
        if (runType is not null)
            Flush(canonical, run, ref runType);
        return Convert.ToHexStringLower(SHA256.HashData(canonical.GetBuffer().AsSpan(0, (int)canonical.Length)));
    }

    private static void Flush(MemoryStream canonical, MemoryStream run, ref string? runType)
    {
        canonical.Write(Encoding.ASCII.GetBytes(runType!));
        run.Position = 0;
        using (var zlib = new ZLibStream(run, CompressionMode.Decompress, leaveOpen: true))
            zlib.CopyTo(canonical);
        run.SetLength(0);
        runType = null;
    }

    private static PngEncodeCase ReadCase(JsonElement c, string path)
    {
        var options = c.GetProperty("options");
        string format = c.GetProperty("format").GetString()!;
        if (!Formats.Contains(format))
            throw new InvalidDataException($"{path}: unknown format {format}");
        var metadata = c.TryGetProperty("metadata", out var m) ? m : (JsonElement?)null;
        return new PngEncodeCase(
            c.GetProperty("id").GetString()!,
            c.GetProperty("source").GetString()!,
            format,
            options.TryGetProperty("colorType", out var type) ? Enum.Parse<PngColorType>(type.GetString()!) : null,
            options.TryGetProperty("bitDepth", out var depth) ? depth.GetInt32() : null,
            options.GetProperty("interlace").GetBoolean(),
            options.TryGetProperty("loopCount", out var loop) ? loop.GetInt32() : null,
            c.TryGetProperty("delaysMs", out var delays) ? delays.EnumerateArray().Select(d => d.GetInt32()).ToArray() : null,
            Optional(metadata, "icc"),
            Optional(metadata, "exif"),
            Optional(metadata, "xmp"),
            c.TryGetProperty("orientation", out var orientation) ? orientation.GetInt32() : 1,
            c.TryGetProperty("sha256", out var sha) ? sha.GetString() : null,
            c.TryGetProperty("hashMode", out var mode) ? mode.GetString() : null,
            c.TryGetProperty("written", out var written)
                ? new PngWrittenForm(
                    Enum.Parse<PngColorType>(written.GetProperty("colorType").GetString()!),
                    written.GetProperty("bitDepth").GetInt32(),
                    written.GetProperty("trns").GetBoolean()
                )
                : null,
            c.GetProperty("expected").GetString()!
        );
    }

    private static string? Optional(JsonElement? element, string name) =>
        element is { } e && e.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static byte[]? Block(string directory, string? file) =>
        file is null ? null : File.ReadAllBytes(Path.Combine(directory, file));

    private static EnginePixelFormat FormatOf(string name) =>
        name switch
        {
            "Gray8" => EnginePixelFormat.Gray8,
            "Gray16" => EnginePixelFormat.Gray16,
            "GrayAlpha8" => EnginePixelFormat.GrayAlpha8,
            "GrayAlpha16" => EnginePixelFormat.GrayAlpha16,
            "Rgb8" => EnginePixelFormat.Rgb8,
            "Rgb16" => EnginePixelFormat.Rgb16,
            "Rgba8" => EnginePixelFormat.Rgba8,
            "Rgba16" => EnginePixelFormat.Rgba16,
            "Bgra8" => EnginePixelFormat.Bgra8,
            _ => EnginePixelFormat.Bgra16,
        };

    // Reads an 8- or 16-bit RGB_ALPHA PAM into the format: gray takes R, an 8-bit format takes a 16-bit sample / 257
    // (the generator only pairs a format with a source it holds exactly), a 16-bit one an 8-bit sample * 257.
    private static EnginePixelBuffer ReadFrame(string path, EnginePixelFormat format)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int end = bytes.AsSpan().IndexOf("ENDHDR\n"u8);
        if (bytes.AsSpan(0, 3).SequenceEqual("P7\n"u8) is false || end < 0)
            throw new InvalidDataException($"{path}: not a PAM");
        var fields = Encoding
            .ASCII.GetString(bytes, 3, end - 3)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2))
            .ToDictionary(p => p[0], p => p[1]);
        int width = int.Parse(fields["WIDTH"], CultureInfo.InvariantCulture);
        int height = int.Parse(fields["HEIGHT"], CultureInfo.InvariantCulture);
        int maxVal = int.Parse(fields["MAXVAL"], CultureInfo.InvariantCulture);
        if (fields["DEPTH"] != "4" || fields["TUPLTYPE"] != "RGB_ALPHA" || maxVal is not (255 or 65535))
            throw new InvalidDataException($"{path}: not an 8- or 16-bit RGB_ALPHA PAM");
        bool sourceWide = maxVal == 65535;
        var samples = bytes.AsSpan(end + 7);
        if (samples.Length != width * height * 4 * (sourceWide ? 2 : 1))
            throw new InvalidDataException($"{path}: {samples.Length} sample bytes for {width}x{height}");

        bool gray = format == EnginePixelFormat.Gray8 || format == EnginePixelFormat.Gray16;
        bool grayAlpha = format == EnginePixelFormat.GrayAlpha8 || format == EnginePixelFormat.GrayAlpha16;
        bool rgb = format == EnginePixelFormat.Rgb8 || format == EnginePixelFormat.Rgb16;
        bool bgr = format == EnginePixelFormat.Bgra8 || format == EnginePixelFormat.Bgra16;
        bool wide = format.SampleType == Darkraise.Imaging.Pixels.SampleType.UInt16;
        int[] order =
            gray ? [0]
            : grayAlpha ? [0, 3]
            : rgb ? [0, 1, 2]
            : bgr ? [2, 1, 0, 3]
            : [0, 1, 2, 3];

        var buffer = EnginePixelBuffer.Allocate(width, height, format);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            Span<ushort> wideRow = wide ? MemoryMarshal.Cast<byte, ushort>(row) : default;
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < order.Length; c++)
                {
                    int index = (((y * width) + x) * 4) + order[c];
                    int sample = sourceWide ? BinaryPrimitives.ReadUInt16BigEndian(samples[(index * 2)..]) : samples[index];
                    if (wide)
                        wideRow[(x * order.Length) + c] = (ushort)(sourceWide ? sample : sample * 257);
                    else
                        row[(x * order.Length) + c] = (byte)(sourceWide ? sample / 257 : sample);
                }
            }
        }
        return buffer;
    }
}
