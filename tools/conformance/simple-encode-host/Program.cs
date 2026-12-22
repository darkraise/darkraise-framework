using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

// simple-encode-host --version: prints the .NET runtime version.
// simple-encode-host <format> <cases.json> <out-dir>: <format> is bmp, ico, tga, pnm, qoi or tiff, and <cases.json> an
// encode.json of its corpus (recorded hashes are not read), whose sources are found beside it. For every case it writes
// <out-dir>/<id>.<ext>, the managed encoder's output, and that output as the managed decoder reads it back:
// <id>-managed-<k>.pam (RGB_ALPHA, MAXVAL 65535; k is 0, or for an icon or cursor the directory entry's index), or
// <id>-managed.f32 (raw little-endian float rows, top-down) for a float frame.
// simple-encode-host benchmark <png-dir> <out-dir>: writes the benchmark.simple files of spec section 8 into <out-dir>
// (every PNG of <png-dir> as <name>.bmp, <name>.tga, <name>.ppm and <name>.qoi) and prints their listing as one JSON
// array of {"name", "derivedFrom", "format"}.
try
{
    switch (args)
    {
        case ["--version"]:
            Console.WriteLine(Environment.Version);
            return 0;
        case ["benchmark", string pngDirectory, string outDirectory]:
            Console.WriteLine(Benchmark(pngDirectory, outDirectory));
            return 0;
        case [string format, string casesPath, string outDirectory]:
            return Run(format, casesPath, outDirectory);
        default:
            Console.Error.WriteLine(
                "usage: simple-encode-host <bmp|ico|tga|pnm|qoi|tiff> <cases.json> <out-dir> | benchmark <png-dir> <out-dir> | --version"
            );
            return 64;
    }
}
catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or FileFormatException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static int Run(string format, string casesPath, string outDirectory)
{
    string directory = Path.GetDirectoryName(Path.GetFullPath(casesPath))!;
    SimpleEncodeCorpus corpus = SimpleEncodeCorpus.Load(directory, Path.GetFileName(casesPath));
    if (corpus.Format != $"{format}-encode")
        throw new InvalidDataException($"{casesPath} holds the {corpus.Format} cases, not {format}-encode");
    Directory.CreateDirectory(outDirectory);
    CodecRegistry registry = CodecRegistry.CreateDefault();
    foreach (SimpleEncodeCase row in corpus.Cases)
    {
        try
        {
            byte[] encoded = corpus.Encode(directory, row, registry);
            File.WriteAllBytes(Path.Combine(outDirectory, row.Id + row.Extension), encoded);
            Decode(registry, row, encoded, Path.Combine(outDirectory, $"{row.Id}-managed"));
        }
        catch (Exception error) when (error is ArgumentException or InvalidDataException or FileFormatException)
        {
            throw new InvalidDataException($"{row.Id}: {error.Message}", error);
        }
    }
    return 0;
}

// The benchmark.simple corpus: each photograph as a 24-bit BMP, a 24-bit run-length TGA with a top-left origin, a raw
// PPM and a 3-channel sRGB QOI, the settings the bench rows encode with.
static string Benchmark(string pngDirectory, string outDirectory)
{
    Directory.CreateDirectory(outDirectory);
    string[] photographs =
    [
        .. Directory
            .EnumerateFiles(pngDirectory, "*.png")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal),
    ];
    if (photographs.Length == 0)
        throw new IOException($"{pngDirectory}: no PNG file");
    CodecRegistry registry = CodecRegistry.CreateDefault();
    var entries = new List<string>();
    foreach (string name in photographs)
    {
        IByteSource png = ByteSource.FromMemory(File.ReadAllBytes(Path.Combine(pngDirectory, name)));
        using PixelBuffer rgb = registry.DecodeToBuffer(png);
        // A 24-bit file holds no alpha and 8 bits a sample, so only such a photograph is stored exactly.
        if (rgb.Format != PixelFormat.Rgb8)
            throw new InvalidDataException($"{name} decodes as {rgb.Format}, not as Rgb8");
        using PixelBuffer rgba = registry.DecodeToBuffer(png, target: PixelFormat.Rgba8);
        (string Extension, string Format, PixelBuffer Frame, EncoderOptions Options)[] outputs =
        [
            (".bmp", "bmp", rgba, new BmpEncoderOptions { Depth = BmpDepth.Rgb24 }),
            (".tga", "tga", rgba, new TgaEncoderOptions { Kind = TgaKind.TrueColor24, Rle = true }),
            (".ppm", "pnm", rgb, new PnmEncoderOptions { Format = PnmFormat.Ppm }),
            (".qoi", "qoi", rgb, new QoiEncoderOptions()),
        ];
        foreach (var output in outputs)
        {
            string file = Path.ChangeExtension(name, output.Extension);
            using (FileStream stream = File.Create(Path.Combine(outDirectory, file)))
                registry.Encode(output.Format, [new EncodeFrame(output.Frame)], stream, output.Options);
            entries.Add($"{{\"name\": \"{file}\", \"derivedFrom\": \"{name}\", \"format\": \"{output.Format}\"}}");
        }
    }
    return $"[{string.Join(", ", entries)}]";
}

static void Decode(CodecRegistry registry, SimpleEncodeCase row, byte[] encoded, string prefix)
{
    IByteSource source = ByteSource.FromMemory(encoded.AsMemory());
    if (row.FrameFormat.EndsWith("Float32", StringComparison.Ordinal))
    {
        using var floats = new BufferSink();
        ImageInfo read = registry.Decode(source, new DecodeRequest(), floats, row.Extension);
        if (read.Warnings.Count != 0)
            throw new InvalidDataException($"the output decodes with a warning: {read.Warnings[0].Message}");
        using PixelBuffer buffer = floats.TakeBuffer();
        if (buffer.Format.SampleType != SampleType.Float32)
            throw new InvalidDataException($"the output decodes as {buffer.Format}, not as floats");
        WriteFloats($"{prefix}.f32", buffer);
        return;
    }
    int[] frames = [0];
    if (row.Codec is "ico" or "cur")
    {
        IconDirectory icon = IconDirectory.Read(source, DecodeLimits.Default, CancellationToken.None);
        frames = [.. icon.Entries.Select(entry => entry.Frame)];
    }
    for (int k = 0; k < frames.Length; k++)
    {
        if (frames[k] < 0)
            throw new InvalidDataException($"the decoder keeps no frame for directory entry {k}");
        using var sink = new BufferSink();
        ImageInfo info = registry.Decode(
            source,
            new DecodeRequest { Frame = frames[k] },
            new ConvertingSink(sink, PixelFormat.Rgba16),
            row.Extension
        );
        if (info.Warnings.Count != 0)
            throw new InvalidDataException($"the output decodes with a warning: {info.Warnings[0].Message}");
        using PixelBuffer buffer = sink.TakeBuffer();
        WriteRgba16(string.Create(CultureInfo.InvariantCulture, $"{prefix}-{k}.pam"), buffer);
    }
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
    var row = new byte[buffer.Width * 8];
    for (int y = 0; y < buffer.Height; y++)
    {
        // Rgba16 rows hold native-endian 16-bit samples; a PAM stores them big-endian.
        ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<byte, ushort>(buffer.GetRow(0, y))[..(buffer.Width * 4)];
        for (int s = 0; s < samples.Length; s++)
            BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(s * 2), samples[s]);
        stream.Write(row);
    }
}

static void WriteFloats(string path, PixelBuffer buffer)
{
    using FileStream stream = File.Create(path);
    int perRow = buffer.Width * buffer.Format.ChannelCount;
    var row = new byte[perRow * sizeof(float)];
    for (int y = 0; y < buffer.Height; y++)
    {
        ReadOnlySpan<float> samples = MemoryMarshal.Cast<byte, float>(buffer.GetRow(0, y))[..perRow];
        for (int s = 0; s < perRow; s++)
            BinaryPrimitives.WriteSingleLittleEndian(row.AsSpan(s * sizeof(float)), samples[s]);
        stream.Write(row);
    }
}
