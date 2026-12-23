using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

// conformance/jpeg-xl-encode: sources, libjxl's encoded files and the stages of each encode. A case's id names the
// files references/<id>.jxl and references/<id>.trace.gz.
internal static class JxlEncodeCorpus
{
    public static string Root => VerificationAssets.Path(Path.Combine("conformance", "jpeg-xl-encode"));

    public static JsonElement Case(string id)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "encode.json")));
        return document
            .RootElement.GetProperty("cases")
            .EnumerateArray()
            .Single(entry => entry.GetProperty("id").GetString() == id)
            .Clone();
    }

    public static byte[] Source(string id) =>
        File.ReadAllBytes(Path.Combine(Root, "cases", Case(id).GetProperty("source").GetString()!));

    // The ICC profile the case gives its picture; null when the picture is sRGB.
    public static byte[]? Profile(string id) =>
        Case(id).TryGetProperty("profile", out JsonElement name)
            ? File.ReadAllBytes(Path.Combine(Root, "cases", name.GetString()!))
            : null;

    public static byte[] Encoded(string id) => File.ReadAllBytes(Path.Combine(Root, "references", id + ".jxl"));

    // Writes one of our files into the folder DARKRAISE_JXL_ENCODE_DIR names, for jxl_encode_generate.py --check, whose
    // usage lists the names; nothing when it is unset.
    public static void Keep(string name, byte[] content)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_JXL_ENCODE_DIR") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name), content);
        }
    }

    // The memory and speed picture: the sixteen landscape Kodak pictures in number order, four in a row, 3072x2048 in
    // all, of which width 2048 keeps the left 4.2 megapixels.
    public static PixelBuffer Mosaic(int width)
    {
        ReadOnlySpan<int> pictures = [1, 2, 3, 5, 6, 7, 8, 11, 12, 13, 14, 15, 16, 20, 21, 22];
        var mosaic = PixelBuffer.Allocate(width, 2048, PixelFormat.Rgb8);
        for (int i = 0; i < pictures.Length; i++)
        {
            int left = i % 4 * 768;
            if (left >= width)
            {
                continue;
            }

            string path = VerificationAssets.Path($"benchmark/png/images/kodim{pictures[i]:00}.png");
            using PixelBuffer picture = CodecRegistry
                .CreateDefault()
                .DecodeToBuffer(ByteSource.FromFile(path), target: PixelFormat.Rgb8);
            int bytes = Math.Min(768, width - left) * 3;
            for (int y = 0; y < 512; y++)
            {
                picture.GetRow(0, y)[..bytes].CopyTo(mosaic.GetRow(0, (i / 4 * 512) + y)[(left * 3)..]);
            }
        }

        return mosaic;
    }

    public static JxlEncodeTrace Trace(string id)
    {
        JxlEncodeTrace? shared = Case(id).TryGetProperty("base", out JsonElement name) ? Trace(name.GetString()!) : null;
        using var file = File.OpenRead(Path.Combine(Root, "references", id + ".trace.gz"));
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        gzip.CopyTo(bytes);
        return new JxlEncodeTrace(bytes.ToArray(), shared);
    }
}

// One encode's stage values by name, as tools/conformance/jxl_encode_patches/0001-trace.patch writes them.
internal sealed class JxlEncodeTrace
{
    private readonly byte[] _bytes;
    private readonly Dictionary<string, (char Type, int[] Dims, int Offset, JxlEncodeTrace Owner)> _records = [];

    public JxlEncodeTrace(byte[] bytes, JxlEncodeTrace? shared)
    {
        _bytes = bytes;
        for (int position = 0; position < bytes.Length; )
        {
            int length = BitConverter.ToInt32(bytes, position);
            string name = Utf8.GetString(bytes, position + 4, length);
            position += 4 + length;
            char type = (char)bytes[position];
            int[] dims = new int[bytes[position + 1]];
            position += 2;
            for (int i = 0; i < dims.Length; i++, position += 4)
            {
                dims[i] = BitConverter.ToInt32(bytes, position);
            }

            if (type == '=')
            {
                _records[name] = shared!._records[name];
                continue;
            }

            _records[name] = (type, dims, position, this);
            position += dims.Aggregate(type is 'b' or 'c' ? 1 : 4, (size, dim) => size * dim);
        }
    }

    private static UTF8Encoding Utf8 { get; } = new(false);

    public bool Has(string name) => _records.ContainsKey(name);

    public int[] Dims(string name) => _records[name].Dims;

    public T[] Values<T>(string name)
        where T : unmanaged
    {
        var (type, dims, offset, owner) = _records[name];
        char expected =
            typeof(T) == typeof(float) ? 'f'
            : typeof(T) == typeof(int) ? 'i'
            : typeof(T) == typeof(uint) ? 'u'
            : typeof(T) == typeof(sbyte) ? 'c'
            : 'b';
        if (type != expected)
        {
            throw new InvalidOperationException($"The record {name} holds type '{type}', not '{expected}'.");
        }

        int count = dims.Aggregate(1, (size, dim) => size * dim);
        return MemoryMarshal.Cast<byte, T>(owner._bytes.AsSpan(offset))[..count].ToArray();
    }
}
