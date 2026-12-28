using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using EnginePixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// One source of a simple format's <c>encode.json</c>: an <c>RGB_ALPHA</c> PAM (<c>MAXVAL</c> 255 or 65535), or raw
/// little-endian float rows (<c>.f32</c>) with <see cref="Channels"/> samples a pixel. <see cref="File"/> is relative to
/// the corpus directory.
/// </summary>
public sealed record SimpleEncodeSource(string Name, string File, int Width, int Height, int? Channels);

/// <summary>
/// One case of a simple format's <c>encode.json</c>: its sources (one frame each; several only for an icon) converted
/// to <see cref="FrameFormat"/> and encoded by <see cref="Codec"/> with <see cref="Options"/>. <see cref="Sha256"/> is
/// the managed encoder's recorded output, absent in the case list the generator hands its host, hashed as
/// <see cref="HashMode"/> says (<see cref="SimpleEncodeCorpus.Hash(ReadOnlySpan{byte}, string)"/>); <see cref="Exact"/>
/// marks a case whose output decodes back to its frames; <see cref="Pending"/> is the register reference of a case
/// the generator carried without checking it.
/// </summary>
public sealed record SimpleEncodeCase(
    string Id,
    string Codec,
    IReadOnlyList<string> Sources,
    string FrameFormat,
    IReadOnlyDictionary<string, JsonElement> Options,
    string? Icc,
    string? Sha256,
    bool Exact,
    string? Pending = null,
    string HashMode = "file"
)
{
    /// <summary>The extension the codec's files take, with its dot.</summary>
    public string Extension => $".{Codec}";
}

/// <summary>
/// The encode corpora <c>bmp-encode</c>, <c>ico-encode</c>, <c>tga-encode</c>, <c>pnm-encode</c>, <c>qoi-encode</c> and
/// <c>tiff-encode</c>:
/// their loader, and the encode the generator's host (<c>tools/conformance/simple-encode-host</c>) runs, so the recorded
/// hashes and the theory's re-encode agree.
/// </summary>
public sealed record SimpleEncodeCorpus(
    string Format,
    int SchemaVersion,
    IReadOnlyList<SimpleEncodeSource> Sources,
    IReadOnlyList<SimpleEncodeCase> Cases
)
{
    public static SimpleEncodeCorpus Load(string directory, string file = "encode.json")
    {
        using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(Path.Combine(directory, file)));
        var root = document.RootElement;
        string format = root.GetProperty("format").GetString()!;
        string codec = format.EndsWith("-encode", StringComparison.Ordinal) ? format[..^"-encode".Length] : format;
        var sources = root.GetProperty("sources")
            .EnumerateArray()
            .Select(s => new SimpleEncodeSource(
                s.GetProperty("name").GetString()!,
                s.GetProperty("file").GetString()!,
                s.GetProperty("width").GetInt32(),
                s.GetProperty("height").GetInt32(),
                s.TryGetProperty("channels", out var channels) ? channels.GetInt32() : null
            ))
            .ToArray();
        var cases = root.GetProperty("cases")
            .EnumerateArray()
            .Select(c => new SimpleEncodeCase(
                c.GetProperty("id").GetString()!,
                c.TryGetProperty("codec", out var named) ? named.GetString()! : codec,
                c.GetProperty("sources").EnumerateArray().Select(s => s.GetString()!).ToArray(),
                c.GetProperty("frameFormat").GetString()!,
                c.GetProperty("options").EnumerateObject().ToDictionary(o => o.Name, o => o.Value.Clone()),
                c.TryGetProperty("icc", out var icc) ? icc.GetString() : null,
                c.TryGetProperty("sha256", out var hash) ? hash.GetString() : null,
                c.GetProperty("exact").GetBoolean(),
                c.TryGetProperty("pending", out var pending) ? pending.GetString() : null,
                c.TryGetProperty("hashMode", out var mode) ? mode.GetString()! : "file"
            ))
            .ToArray();
        return new SimpleEncodeCorpus(format, root.GetProperty("schemaVersion").GetInt32(), sources, cases);
    }

    public SimpleEncodeSource SourceOf(SimpleEncodeCase row, int index) =>
        Sources.FirstOrDefault(s => s.Name == row.Sources[index])
        ?? throw new InvalidDataException($"{row.Id}: no source {row.Sources[index]}");

    /// <summary>The files the case reads, relative to the corpus directory.</summary>
    public IReadOnlyList<string> Files(SimpleEncodeCase row) =>
        [.. row.Sources.Select((_, k) => SourceOf(row, k).File), .. row.Icc is null ? [] : new[] { row.Icc }];

    /// <summary>The case's options as the host maps them; an unknown codec, option or enum name throws.</summary>
    public static EncoderOptions Options(SimpleEncodeCase row, ImageMetadata? metadata)
    {
        Expect(
            row,
            row.Codec switch
            {
                "bmp" => ["depth", "rle", "quantizer", "dither"],
                "ico" or "cur" => ["depth", "pngThreshold", "quantizer", "dither", "hotspots"],
                "tga" => ["kind", "rle", "bottomUp", "quantizer", "dither"],
                "pnm" => ["format", "plain"],
                "qoi" => ["linearColorspace"],
                "tiff" => ["compression"],
                _ => throw new InvalidDataException($"{row.Id}: unknown codec {row.Codec}"),
            }
        );
        switch (row.Codec)
        {
            case "bmp":
                return new BmpEncoderOptions
                {
                    Depth = Name<BmpDepth>(row, "depth"),
                    Rle = Flag(row, "rle"),
                    Quantizer = Name<PaletteQuantizer>(row, "quantizer"),
                    Dither = Name<PaletteDither>(row, "dither"),
                    Metadata = metadata,
                };
            case "ico":
                if (row.Options["hotspots"].GetArrayLength() != 0)
                    throw new InvalidDataException($"{row.Id}: an icon has no hotspots");
                return new IcoEncoderOptions
                {
                    Depth = Name<IconDepth>(row, "depth"),
                    PngThreshold = Threshold(row),
                    Quantizer = Name<PaletteQuantizer>(row, "quantizer"),
                    Dither = Name<PaletteDither>(row, "dither"),
                };
            case "cur":
                return new CurEncoderOptions
                {
                    Depth = Name<IconDepth>(row, "depth"),
                    PngThreshold = Threshold(row),
                    Quantizer = Name<PaletteQuantizer>(row, "quantizer"),
                    Dither = Name<PaletteDither>(row, "dither"),
                    Hotspots =
                    [
                        .. row.Options["hotspots"]
                            .EnumerateArray()
                            .Select(point => new PointI(point[0].GetInt32(), point[1].GetInt32())),
                    ],
                };
            case "tga":
                return new TgaEncoderOptions
                {
                    Kind = Name<TgaKind>(row, "kind"),
                    Rle = Flag(row, "rle"),
                    BottomUp = Flag(row, "bottomUp"),
                    Quantizer = Name<PaletteQuantizer>(row, "quantizer"),
                    Dither = Name<PaletteDither>(row, "dither"),
                };
            case "pnm":
                return new PnmEncoderOptions { Format = Name<PnmFormat>(row, "format"), Plain = Flag(row, "plain") };
            case "tiff":
                return new TiffEncoderOptions { Compression = Name<TiffCompression>(row, "compression"), Metadata = metadata };
            default:
                return new QoiEncoderOptions { LinearColorspace = Flag(row, "linearColorspace") };
        }
    }

    /// <summary>Encodes the case's sources as <see cref="SimpleEncodeCase.FrameFormat"/> frames through the registry.</summary>
    public byte[] Encode(string directory, SimpleEncodeCase row, CodecRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(registry);
        var metadata = row.Icc is null
            ? null
            : new ImageMetadata(IccProfile: System.IO.File.ReadAllBytes(Path.Combine(directory, row.Icc)));
        var frames = new List<EncodeFrame>();
        try
        {
            for (int k = 0; k < row.Sources.Count; k++)
                frames.Add(new EncodeFrame(Frame(directory, SourceOf(row, k), row.FrameFormat)));
            using var output = new MemoryStream();
            registry.Encode(row.Codec, frames, output, Options(row, metadata));
            return output.ToArray();
        }
        finally
        {
            foreach (var frame in frames)
                frame.Buffer.Dispose();
        }
    }

    /// <summary>
    /// A source as a frame of the named format. An integer format takes the PAM's samples at its own depth (an 8-bit
    /// sample widens as <c>v * 257</c>, a 16-bit one narrows to its high byte); a gray format takes the red channel; a
    /// float format takes the <c>.f32</c> rows, whose channel count must be its own.
    /// </summary>
    public static EnginePixelBuffer Frame(string directory, SimpleEncodeSource source, string formatName)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!ConformancePixelFormats.TryParse(formatName, out EnginePixelFormat format))
            throw new InvalidDataException($"{source.Name}: unknown frame format {formatName}");
        string path = Path.Combine(directory, source.File);
        var buffer = EnginePixelBuffer.Allocate(source.Width, source.Height, format);
        try
        {
            if (format.SampleType == SampleType.Float32)
            {
                if (source.Channels != format.ChannelCount)
                    throw new InvalidDataException($"{source.Name}: {source.Channels} float channels for {formatName}");
                float[] samples = FloatRowsFile.Read(path, source.Width, source.Height, format.ChannelCount);
                int perRow = source.Width * format.ChannelCount;
                for (int y = 0; y < source.Height; y++)
                    samples.AsSpan(y * perRow, perRow).CopyTo(MemoryMarshal.Cast<byte, float>(buffer.GetRow(0, y)));
                return buffer;
            }
            ushort[] rgba = ReadPam(path, source.Width, source.Height);
            bool wide = format.SampleType == SampleType.UInt16;
            bool gray = format.ColorModel == ColorModel.Gray;
            bool alpha = format.AlphaMode != AlphaMode.None;
            bool bgr = format.ChannelOrder == ChannelOrder.Bgr;
            Span<ushort> pixel = stackalloc ushort[4];
            for (int y = 0; y < source.Height; y++)
            {
                Span<byte> row = buffer.GetRow(0, y);
                int at = 0;
                for (int x = 0; x < source.Width; x++)
                {
                    ReadOnlySpan<ushort> from = rgba.AsSpan(((y * source.Width) + x) * 4, 4);
                    int count = 0;
                    if (gray)
                        pixel[count++] = from[0];
                    else
                    {
                        pixel[count++] = from[bgr ? 2 : 0];
                        pixel[count++] = from[1];
                        pixel[count++] = from[bgr ? 0 : 2];
                    }
                    if (alpha)
                        pixel[count++] = from[3];
                    for (int c = 0; c < count; c++)
                    {
                        if (wide)
                        {
                            MemoryMarshal.Write(row[at..], in pixel[c]);
                            at += 2;
                        }
                        else
                            row[at++] = (byte)(pixel[c] >> 8);
                    }
                }
            }
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>
    /// The case hash: <c>file</c> is the SHA-256 of the bytes; <c>inflated</c>, for a Deflate TIFF, hashes its strips
    /// inflated, in order, so a different zlib's output of the same rows hashes the same.
    /// </summary>
    public static string Hash(ReadOnlySpan<byte> bytes, string mode)
    {
        if (mode == "file")
            return Hash(bytes);
        if (mode != "inflated")
            throw new ArgumentException($"unknown hash mode {mode}", nameof(mode));
        byte[] file = bytes.ToArray();
        using IByteSource source = ByteSource.FromMemory(file);
        TiffReader reader = TiffReader.Open(
            source,
            0,
            new ContainerLimits(1, 1, long.MaxValue, long.MaxValue),
            TiffHeaderRules.Tiff
        );
        TiffIfd page = reader.ReadIfd(reader.FirstIfdOffset);
        long[] offsets = reader.ReadInt64s(page.Find(273) ?? throw new InvalidDataException("no StripOffsets"));
        long[] counts = reader.ReadInt64s(page.Find(279) ?? throw new InvalidDataException("no StripByteCounts"));
        using var inflated = new MemoryStream();
        for (int i = 0; i < offsets.Length; i++)
        {
            using var strip = new MemoryStream(file, (int)offsets[i], (int)counts[i]);
            using var zlib = new System.IO.Compression.ZLibStream(strip, System.IO.Compression.CompressionMode.Decompress);
            zlib.CopyTo(inflated);
        }
        return Convert.ToHexStringLower(SHA256.HashData(inflated.GetBuffer().AsSpan(0, (int)inflated.Length)));
    }

    private static void Expect(SimpleEncodeCase row, string[] names)
    {
        if (!row.Options.Keys.Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal)))
            throw new InvalidDataException($"{row.Id}: its options must be {string.Join(", ", names)}");
    }

    private static bool Flag(SimpleEncodeCase row, string name) => row.Options[name].GetBoolean();

    private static int? Threshold(SimpleEncodeCase row) =>
        row.Options["pngThreshold"].ValueKind == JsonValueKind.Null ? null : row.Options["pngThreshold"].GetInt32();

    private static T Name<T>(SimpleEncodeCase row, string name)
        where T : struct, Enum
    {
        string? text = row.Options[name].GetString();
        return text is not null && !char.IsAsciiDigit(text[0]) && Enum.TryParse(text, out T value) && Enum.IsDefined(value)
            ? value
            : throw new InvalidDataException($"{row.Id}: unknown {name} {text}");
    }

    // The generator's PAMs: P7, RGB_ALPHA, MAXVAL 255 or 65535 (big-endian); returned as 16-bit samples.
    private static ushort[] ReadPam(string path, int width, int height)
    {
        byte[] bytes = System.IO.File.ReadAllBytes(path);
        int end = bytes.AsSpan().IndexOf("ENDHDR\n"u8);
        if (!bytes.AsSpan().StartsWith("P7\n"u8) || end < 0)
            throw new InvalidDataException($"{path}: not a PAM");
        var fields = Encoding
            .ASCII.GetString(bytes, 3, end - 3)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2))
            .ToDictionary(p => p[0], p => p[1]);
        bool wide = fields["MAXVAL"] == "65535";
        if (fields["DEPTH"] != "4" || fields["TUPLTYPE"] != "RGB_ALPHA" || (!wide && fields["MAXVAL"] != "255"))
            throw new InvalidDataException($"{path}: not an 8-bit or 16-bit RGB_ALPHA PAM");
        if (
            int.Parse(fields["WIDTH"], CultureInfo.InvariantCulture) != width
            || int.Parse(fields["HEIGHT"], CultureInfo.InvariantCulture) != height
        )
            throw new InvalidDataException($"{path}: not the {width}x{height} its source entry states");
        var data = bytes.AsSpan(end + 7);
        var samples = new ushort[width * height * 4];
        if (data.Length != samples.Length * (wide ? 2 : 1))
            throw new InvalidDataException($"{path}: {data.Length} sample bytes for {width}x{height}");
        for (int i = 0; i < samples.Length; i++)
            samples[i] = wide ? BinaryPrimitives.ReadUInt16BigEndian(data[(i * 2)..]) : (ushort)(data[i] * 257);
        return samples;
    }
}
