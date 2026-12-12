using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

// webp-encode-host --version: prints the .NET runtime version.
// webp-encode-host stamp <case.json> <exif-out>: writes the EXIF a managed encode of the case writes
// (ExifOrientation.Stamp of its EXIF and orientation); writes nothing when the encode writes no EXIF.
// webp-encode-host encode <case.json> <out.webp>: encodes the case through WebPCodec.Encode.
// webp-encode-host decode <in.webp> <out-prefix>: writes <out-prefix>-<k>.pam (RGB_ALPHA, MAXVAL 65535) for every frame
// WebPCodec.DecodeFrames delivers and prints {"frames": n, "iccSha256": s|null, "exifSha256": s|null, "xmpSha256": s|null}.
// A case file is generate.py's: every path in it relative to the file.
try
{
    switch (args)
    {
        case ["--version"]:
            Console.WriteLine(Environment.Version);
            return 0;
        case ["stamp", string casePath, string output]:
            Stamp(casePath, output);
            return 0;
        case ["encode", string casePath, string output]:
            var (row, directory) = WebPEncodeCorpus.LoadCase(casePath);
            File.WriteAllBytes(output, WebPEncodeCorpus.Encode(directory, row));
            return 0;
        case ["decode", string input, string prefix]:
            Console.WriteLine(Decode(input, prefix));
            return 0;
        default:
            Console.Error.WriteLine(
                "usage: webp-encode-host stamp <case.json> <exif-out> | encode <case.json> <out.webp> | decode <in.webp> <out-prefix> | --version"
            );
            return 64;
    }
}
catch (Exception error)
    when (error is ArgumentException or IOException or InvalidDataException or FileFormatException or NotSupportedException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static void Stamp(string casePath, string output)
{
    var (row, directory) = WebPEncodeCorpus.LoadCase(casePath);
    byte[]? exif = row.Metadata?.Exif is { } file ? File.ReadAllBytes(Path.Combine(directory, file)) : null;
    byte[]? stamped = WebPEncodeCorpus.StampExif(exif, row.Orientation);
    if (stamped is not null)
        File.WriteAllBytes(output, stamped);
}

static string Decode(string input, string prefix)
{
    using var frames = new Frames();
    ImageInfo info = new WebPCodec().DecodeFrames(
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
        $"{{\"frames\": {buffers.Count}, \"iccSha256\": {Hash(info.IccProfile)}, \"exifSha256\": {Hash(info.Exif)}, \"xmpSha256\": {Hash(info.Xmp)}}}"
    );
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
    var be = new byte[buffer.Width * 8];
    for (int y = 0; y < buffer.Height; y++)
    {
        ReadOnlySpan<byte> row = buffer.GetRow(0, y);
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
