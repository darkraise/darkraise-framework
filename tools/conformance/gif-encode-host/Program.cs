using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

// gif-encode-host --version: prints the .NET runtime version.
// gif-encode-host encode <case.json> <out.gif>: encodes the case's RGBA8 PAM frames with its options and metadata.
// gif-encode-host decode <in.gif> <out-prefix>: writes <out-prefix>-<k>.pam (RGB_ALPHA, MAXVAL 65535) for every frame
// GifCodec.DecodeFrames delivers and prints {"frames": n, "xmpSha256": s|null, "iccSha256": s|null}.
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
        default:
            Console.Error.WriteLine(
                "usage: gif-encode-host encode <case.json> <out.gif> | decode <in.gif> <out-prefix> | --version"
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
        Quantizer = options.GetProperty("quantizer").GetString() == "wu" ? GifQuantizerKind.Wu : GifQuantizerKind.MedianCut,
        Dither = options.GetProperty("dither").GetString() switch
        {
            "floydsteinberg" => GifDither.FloydSteinberg,
            "ordered" => GifDither.Ordered,
            _ => GifDither.None,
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
