using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

// gif-encode-host --version: prints the .NET runtime version.
// gif-encode-host encode <case.json> <out.gif>: encodes the case's RGBA8 PAM frames with its options and metadata.
// gif-encode-host decode <in.gif> <out-prefix>: writes <out-prefix>-<k>.pam (RGB_ALPHA, MAXVAL 65535) for every frame
// GifCodec.DecodeFrames delivers and prints {"frames": n, "xmpSha256": s|null, "iccSha256": s|null}.
// gif-encode-host benchmark <png-dir> <out-dir>: writes the benchmark.gif files of spec Decision 13 into <out-dir> and
// prints [{"name", "derivedFrom", "frames", "disposals"}], derivedFrom a PNG file name of <png-dir> or "generated".
try
{
    switch (args)
    {
        case ["--version"]:
            Console.WriteLine(Environment.Version);
            return 0;
        case ["encode", string casePath, string output]:
            Encode(casePath, output);
            return 0;
        case ["decode", string input, string prefix]:
            Console.WriteLine(Decode(input, prefix));
            return 0;
        case ["benchmark", string pngDirectory, string outDirectory]:
            Console.WriteLine(Benchmark.Run(pngDirectory, outDirectory));
            return 0;
        default:
            Console.Error.WriteLine(
                "usage: gif-encode-host encode <case.json> <out.gif> | decode <in.gif> <out-prefix> | benchmark <png-dir> <out-dir> | --version"
            );
            return 64;
    }
}
catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or FileFormatException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static void Encode(string casePath, string output)
{
    using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(casePath));
    JsonElement root = document.RootElement;
    JsonElement options = root.GetProperty("options");
    string? icc = root.TryGetProperty("icc", out JsonElement i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
    string? xmp = root.TryGetProperty("xmp", out JsonElement x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
    var encoderOptions = new GifEncoderOptions
    {
        Quantizer = options.GetProperty("quantizer").GetString() == "wu" ? PaletteQuantizer.Wu : PaletteQuantizer.MedianCut,
        Dither = options.GetProperty("dither").GetString() switch
        {
            "floydsteinberg" => PaletteDither.FloydSteinberg,
            "ordered" => PaletteDither.Ordered,
            _ => PaletteDither.None,
        },
        MaxColors = options.GetProperty("maxColors").GetInt32(),
        LoopCount = options.GetProperty("loopCount").GetInt32(),
        Palette = options.GetProperty("palette").GetString() == "global" ? GifPaletteMode.Global : GifPaletteMode.Local,
        Metadata =
            icc is null && xmp is null
                ? null
                : new ImageMetadata(
                    IccProfile: icc is null ? null : File.ReadAllBytes(icc),
                    Xmp: xmp is null ? null : File.ReadAllBytes(xmp)
                ),
    };
    var delays = root.GetProperty("delaysMs").EnumerateArray().Select(d => d.GetInt32()).ToArray();
    var frames = root.GetProperty("frames")
        .EnumerateArray()
        .Select((f, k) => new EncodeFrame(ReadRgba8(f.GetString()!), TimeSpan.FromMilliseconds(delays[k])))
        .ToList();
    try
    {
        using FileStream stream = File.Create(output);
        new GifCodec().Encode(frames, stream, encoderOptions, CancellationToken.None);
    }
    finally
    {
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
    }
}

static string Decode(string input, string prefix)
{
    var codec = new GifCodec();
    using var frames = new Frames();
    ImageInfo info = codec.DecodeFrames(
        ByteSource.FromMemory(File.ReadAllBytes(input)),
        new DecodeRequest(),
        frames,
        CancellationToken.None
    );
    List<PixelBuffer> buffers = frames.Take();
    for (int k = 0; k < buffers.Count; k++)
        WriteRgba16(string.Create(CultureInfo.InvariantCulture, $"{prefix}-{k}.pam"), buffers[k]);
    static string Hash(byte[]? bytes) => bytes is null ? "null" : $"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))}\"";
    return string.Create(
        CultureInfo.InvariantCulture,
        $"{{\"frames\": {buffers.Count}, \"xmpSha256\": {Hash(info.Xmp)}, \"iccSha256\": {Hash(info.IccProfile)}}}"
    );
}

// The generator's own PAMs: P7, RGB_ALPHA, MAXVAL 255, one header line per field.
static PixelBuffer ReadRgba8(string path)
{
    byte[] bytes = File.ReadAllBytes(path);
    int end = bytes.AsSpan().IndexOf("ENDHDR\n"u8);
    if (end < 0)
        throw new InvalidDataException($"{path}: no ENDHDR");
    var fields = Encoding
        .ASCII.GetString(bytes, 0, end)
        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line.Split(' ', 2))
        .Where(parts => parts.Length == 2)
        .ToDictionary(parts => parts[0], parts => parts[1]);
    int width = int.Parse(fields["WIDTH"], CultureInfo.InvariantCulture),
        height = int.Parse(fields["HEIGHT"], CultureInfo.InvariantCulture);
    if (fields["DEPTH"] != "4" || fields["MAXVAL"] != "255" || fields["TUPLTYPE"] != "RGB_ALPHA")
        throw new InvalidDataException($"{path}: not an 8-bit RGB_ALPHA PAM");
    byte[] pixels = bytes[(end + 7)..];
    if (pixels.Length != width * height * 4)
        throw new InvalidDataException($"{path}: expected {width * height * 4} sample bytes, found {pixels.Length}");
    return PixelBuffer.Wrap(pixels, width, height, PixelFormat.Rgba8, width * 4);
}

static void WriteRgba16(string path, PixelBuffer buffer)
{
    using FileStream stream = File.Create(path);
    stream.Write(
        Encoding.ASCII.GetBytes(
            string.Create(
                CultureInfo.InvariantCulture,
                $"P7\nWIDTH {buffer.Width}\nHEIGHT {buffer.Height}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n"
            )
        )
    );
    for (int y = 0; y < buffer.Height; y++)
    {
        ReadOnlySpan<byte> row = buffer.GetRow(0, y);
        var be = new byte[buffer.Width * 8];
        // Rgba16 rows hold native-endian 16-bit samples; a PAM stores them big-endian.
        for (int s = 0; s < buffer.Width * 4; s++)
        {
            ushort v = BitConverter.ToUInt16(row.Slice(s * 2, 2));
            be[s * 2] = (byte)(v >> 8);
            be[(s * 2) + 1] = (byte)v;
        }
        stream.Write(be);
    }
}

// Gathers each delivered frame as Rgba16; a frame's buffer is taken when the next begins or at the end.
internal sealed class Frames : IFrameSink, IDisposable
{
    private readonly List<BufferSink> _sinks = [];
    private readonly List<PixelBuffer> _buffers = [];

    public IPixelSink? BeginFrame(int index, TimeSpan delay)
    {
        TakeLast();
        var sink = new BufferSink();
        _sinks.Add(sink);
        return new ConvertingSink(sink, PixelFormat.Rgba16);
    }

    public List<PixelBuffer> Take()
    {
        TakeLast();
        return _buffers;
    }

    private void TakeLast()
    {
        if (_sinks.Count > _buffers.Count)
            _buffers.Add(_sinks[^1].TakeBuffer());
    }

    public void Dispose()
    {
        foreach (PixelBuffer buffer in _buffers)
            buffer.Dispose();
        foreach (BufferSink sink in _sinks)
            sink.Dispose();
    }
}

// The benchmark.gif corpus (spec Decision 13): every photograph as a still, three pans over a photograph's centre crop
// and one generated sprite animation, all written with Wu at 256 colours and no dither.
internal static class Benchmark
{
    private static readonly string[] PanSources = ["kodim03.png", "kodim13.png", "kodim23.png"];
    private const int Crop = 512,
        Window = 384,
        PanFrames = 8,
        SpriteFrames = 60;

    private static readonly GifEncoderOptions Options = new()
    {
        Quantizer = PaletteQuantizer.Wu,
        Dither = PaletteDither.None,
        MaxColors = 256,
    };

    public static string Run(string pngDirectory, string outDirectory)
    {
        Directory.CreateDirectory(outDirectory);
        var entries = new List<string>();
        var photographs = Directory
            .EnumerateFiles(pngDirectory, "*.png")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (photographs.Length == 0)
            throw new IOException($"{pngDirectory}: no PNG file");
        foreach (string name in photographs)
        {
            using PixelBuffer photograph = DecodeRgba8(File.ReadAllBytes(Path.Combine(pngDirectory, name)));
            string output = Path.ChangeExtension(name, ".gif");
            Write(outDirectory, output, [new EncodeFrame(photograph)]);
            entries.Add(Entry(output, name, Path.Combine(outDirectory, output)));
        }
        foreach (string name in PanSources)
        {
            if (!photographs.Contains(name, StringComparer.Ordinal))
                throw new IOException($"{pngDirectory}: no {name} for a pan");
            using PixelBuffer photograph = DecodeRgba8(File.ReadAllBytes(Path.Combine(pngDirectory, name)));
            using PixelBuffer reduced = Reduce(photograph);
            var frames = new List<EncodeFrame>();
            try
            {
                for (int k = 0; k < PanFrames; k++)
                {
                    int offset = k * (Crop - Window) / (PanFrames - 1);
                    frames.Add(new EncodeFrame(Copy(reduced, offset, offset, Window, Window), TimeSpan.FromMilliseconds(100)));
                }
                string output = $"pan-{Path.GetFileNameWithoutExtension(name)}.gif";
                Write(outDirectory, output, frames);
                entries.Add(Entry(output, name, Path.Combine(outDirectory, output)));
            }
            finally
            {
                foreach (EncodeFrame frame in frames)
                    frame.Buffer.Dispose();
            }
        }
        {
            var frames = Sprite();
            try
            {
                Write(outDirectory, "sprite.gif", frames);
            }
            finally
            {
                foreach (EncodeFrame frame in frames)
                    frame.Buffer.Dispose();
            }
            string entry = Entry("sprite.gif", "generated", Path.Combine(outDirectory, "sprite.gif"));
            GifListing listing = GifTestReader.List(File.ReadAllBytes(Path.Combine(outDirectory, "sprite.gif")));
            int[] disposals = listing.Frames.Skip(1).Select(f => f.Disposal).Distinct().Order().ToArray();
            if (!disposals.SequenceEqual([1, 2]))
                throw new InvalidDataException(
                    $"sprite.gif: later frames use disposals {string.Join(", ", disposals)}, not 1 and 2"
                );
            if (!listing.Frames.Any(f => f.Width < listing.Screen.Width || f.Height < listing.Screen.Height))
                throw new InvalidDataException("sprite.gif: no frame is a sub-region");
            entries.Add(entry);
        }
        return $"[{string.Join(", ", entries)}]";
    }

    private static void Write(string directory, string name, List<EncodeFrame> frames)
    {
        using FileStream stream = File.Create(Path.Combine(directory, name));
        new GifCodec().Encode(frames, stream, Options, CancellationToken.None);
    }

    private static string Entry(string name, string derivedFrom, string path)
    {
        GifListing listing = GifTestReader.List(File.ReadAllBytes(path));
        string disposals = string.Join(", ", listing.Frames.Skip(1).Select(f => f.Disposal).Distinct().Order());
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"name\": \"{name}\", \"derivedFrom\": \"{derivedFrom}\", \"frames\": {listing.Frames.Count}, \"disposals\": [{disposals}]}}"
        );
    }

    private static PixelBuffer DecodeRgba8(byte[] bytes)
    {
        using var sink = new BufferSink();
        CodecRegistry
            .CreateDefault()
            .Decode(ByteSource.FromMemory(bytes), new DecodeRequest(), new ConvertingSink(sink, PixelFormat.Rgba8));
        return sink.TakeBuffer();
    }

    // The centre crop written as a still GIF (Wu, 256 colours, no dither) and decoded back: at most 256 colours, so every
    // window of the pan fits one exact table.
    private static PixelBuffer Reduce(PixelBuffer photograph)
    {
        using PixelBuffer crop = Copy(photograph, (photograph.Width - Crop) / 2, (photograph.Height - Crop) / 2, Crop, Crop);
        using var stream = new MemoryStream();
        new GifCodec().Encode([new EncodeFrame(crop)], stream, Options, CancellationToken.None);
        return DecodeRgba8(stream.ToArray());
    }

    private static PixelBuffer Copy(PixelBuffer source, int x, int y, int width, int height)
    {
        PixelBuffer copy = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int row = 0; row < height; row++)
            source.GetRow(0, y + row).Slice(x * 4, width * 4).CopyTo(copy.GetRow(0, row));
        return copy;
    }

    // A 192x128 background of 8x8 tiles in 32 seeded colours with a transparent 64x64 hole, and a 16x16 sprite of 8
    // colours crossing it: frames where the sprite leaves the hole clear pixels to transparent (disposal 2), the others
    // draw only the changed region (disposal 1).
    private static List<EncodeFrame> Sprite()
    {
        const int width = 192,
            height = 128,
            size = 16;
        uint state = 0x2545F491;
        uint Next()
        {
            state = (state * 1_664_525) + 1_013_904_223;
            return state >> 8;
        }
        var palette = new uint[32];
        for (int i = 0; i < palette.Length; i++)
            palette[i] = Next() & 0xFFFFFF;
        var background = new uint[width * height];
        for (int ty = 0; ty < height / 8; ty++)
        for (int tx = 0; tx < width / 8; tx++)
        {
            uint colour = palette[Next() % (uint)palette.Length];
            for (int y = ty * 8; y < (ty + 1) * 8; y++)
            for (int x = tx * 8; x < (tx + 1) * 8; x++)
                background[(y * width) + x] = x is >= 64 and < 128 && y is >= 32 and < 96 ? 0 : colour | 0xFF000000;
        }
        var sprite = new uint[size * size];
        for (int i = 0; i < sprite.Length; i++)
            sprite[i] = 0xFF000000 | ((Next() % 8) * 0x1F1F1F);
        var frames = new List<EncodeFrame>();
        for (int k = 0; k < SpriteFrames; k++)
        {
            int sx = 8 + (k * (width - size - 16) / (SpriteFrames - 1)),
                sy = 56;
            PixelBuffer buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
            for (int y = 0; y < height; y++)
            {
                Span<byte> row = buffer.GetRow(0, y);
                for (int x = 0; x < width; x++)
                {
                    bool inSprite = x >= sx && x < sx + size && y >= sy && y < sy + size;
                    uint pixel = inSprite ? sprite[((y - sy) * size) + x - sx] : background[(y * width) + x];
                    row[x * 4] = (byte)(pixel >> 16);
                    row[(x * 4) + 1] = (byte)(pixel >> 8);
                    row[(x * 4) + 2] = (byte)pixel;
                    row[(x * 4) + 3] = (byte)(pixel >> 24);
                }
            }
            frames.Add(new EncodeFrame(buffer, TimeSpan.FromMilliseconds(40)));
        }
        return frames;
    }
}
