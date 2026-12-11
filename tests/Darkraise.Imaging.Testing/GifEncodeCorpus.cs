using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using EnginePixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// One source of <c>conformance/gif-encode/encode.json</c>: its 8-bit <c>RGB_ALPHA</c> frames, their delays and the
/// optional ICC profile and XMP packet, every path relative to the corpus directory.
/// </summary>
public sealed record GifEncodeSource(
    string Name,
    IReadOnlyList<string> Frames,
    IReadOnlyList<int> DelaysMs,
    string? Icc,
    string? Xmp
);

/// <summary>
/// One case of <c>conformance/gif-encode/encode.json</c>: a source encoded with its options. <see cref="Sha256"/> is the
/// managed encoder's recorded output (<c>references/&lt;Id&gt;.gif</c>); <see cref="Exact"/> marks a case the generator
/// checked decodes to its source's thresholded frames.
/// </summary>
public sealed record GifEncodeCase(
    string Id,
    string Source,
    string Quantizer,
    string Dither,
    int MaxColors,
    int LoopCount,
    string Palette,
    string Sha256,
    bool Exact
)
{
    public string Output => $"references/{Id}.gif";
}

/// <summary>
/// The <c>gif-encode</c> corpus: its loader, and the encode the generator's host (<c>tools/conformance/gif-encode-host</c>)
/// runs, so the recorded hashes and the theory's re-encode agree.
/// </summary>
public sealed record GifEncodeCorpus(
    int SchemaVersion,
    IReadOnlyList<GifEncodeSource> Sources,
    IReadOnlyList<string> Files,
    IReadOnlyList<GifEncodeCase> Cases
)
{
    public static GifEncodeCorpus Load(string directory)
    {
        string path = Path.Combine(directory, "encode.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var sources = root.GetProperty("sources")
            .EnumerateArray()
            .Select(s => new GifEncodeSource(
                s.GetProperty("name").GetString()!,
                s.GetProperty("frames").EnumerateArray().Select(f => f.GetString()!).ToArray(),
                s.GetProperty("delaysMs").EnumerateArray().Select(d => d.GetInt32()).ToArray(),
                s.GetProperty("icc").GetString(),
                s.GetProperty("xmp").GetString()
            ))
            .ToArray();
        var files = root.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("file").GetString()!).ToArray();
        var cases = root.GetProperty("cases")
            .EnumerateArray()
            .Select(c =>
            {
                var options = c.GetProperty("options");
                return new GifEncodeCase(
                    c.GetProperty("id").GetString()!,
                    c.GetProperty("source").GetString()!,
                    options.GetProperty("quantizer").GetString()!,
                    options.GetProperty("dither").GetString()!,
                    options.GetProperty("maxColors").GetInt32(),
                    options.GetProperty("loopCount").GetInt32(),
                    options.GetProperty("palette").GetString()!,
                    c.GetProperty("sha256").GetString()!,
                    c.GetProperty("exact").GetBoolean()
                );
            })
            .ToArray();
        return new GifEncodeCorpus(root.GetProperty("schemaVersion").GetInt32(), sources, files, cases);
    }

    public GifEncodeSource SourceOf(GifEncodeCase row) =>
        Sources.FirstOrDefault(s => s.Name == row.Source) ?? throw new InvalidDataException($"{row.Id}: no source {row.Source}");

    /// <summary>The case's options as the host maps them; an unknown name throws.</summary>
    public static GifEncoderOptions Options(GifEncodeCase row, ImageMetadata? metadata) =>
        new()
        {
            Quantizer = row.Quantizer switch
            {
                "mediancut" => PaletteQuantizer.MedianCut,
                "wu" => PaletteQuantizer.Wu,
                _ => throw new InvalidDataException($"{row.Id}: unknown quantizer {row.Quantizer}"),
            },
            Dither = row.Dither switch
            {
                "none" => PaletteDither.None,
                "floydsteinberg" => PaletteDither.FloydSteinberg,
                "ordered" => PaletteDither.Ordered,
                _ => throw new InvalidDataException($"{row.Id}: unknown dither {row.Dither}"),
            },
            MaxColors = row.MaxColors,
            LoopCount = row.LoopCount,
            Palette = row.Palette switch
            {
                "local" => GifPaletteMode.Local,
                "global" => GifPaletteMode.Global,
                _ => throw new InvalidDataException($"{row.Id}: unknown palette {row.Palette}"),
            },
            Metadata = metadata,
        };

    /// <summary>Encodes the case's source frames as <c>Rgba8</c> with its options through the registry.</summary>
    public byte[] Encode(string directory, GifEncodeCase row, CodecRegistry registry)
    {
        var source = SourceOf(row);
        var metadata =
            source.Icc is null && source.Xmp is null
                ? null
                : new ImageMetadata(IccProfile: Block(directory, source.Icc), Xmp: Block(directory, source.Xmp));
        var frames = new List<EncodeFrame>();
        try
        {
            for (int k = 0; k < source.Frames.Count; k++)
                frames.Add(
                    new EncodeFrame(
                        ReadRgba8(Path.Combine(directory, source.Frames[k])),
                        TimeSpan.FromMilliseconds(source.DelaysMs[k])
                    )
                );
            using var output = new MemoryStream();
            registry.Encode("gif", frames, output, Options(row, metadata));
            return output.ToArray();
        }
        finally
        {
            foreach (var frame in frames)
                frame.Buffer.Dispose();
        }
    }

    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static byte[]? Block(string directory, string? file) =>
        file is null ? null : File.ReadAllBytes(Path.Combine(directory, file));

    // The generator's PAMs: P7, RGB_ALPHA, MAXVAL 255.
    private static EnginePixelBuffer ReadRgba8(string path)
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
        var buffer = EnginePixelBuffer.Allocate(width, height, EnginePixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            samples.Slice(y * width * 4, width * 4).CopyTo(buffer.GetRow(0, y));
        return buffer;
    }
}
