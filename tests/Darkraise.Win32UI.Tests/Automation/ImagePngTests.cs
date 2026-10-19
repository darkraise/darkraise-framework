using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class ImagePngTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "darkraise-png-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void SaveAsPng_CreatesTheFolderAndRoundTripsThroughImageLoader()
    {
        var path = Path.Combine(_folder, "nested", "image.png");
        var image = TestImages.Noise(13, 7, seed: 21);
        image.SaveAsPng(path);
        var loaded = ImageLoader.LoadFromFile(path);
        Assert.Equal(13, loaded.Width);
        Assert.Equal(7, loaded.Height);
        Assert.Equal(image.Pixels, loaded.Pixels);
    }

    [Fact]
    public void EncodePng_WritesACompleteZlibStream()
    {
        var zlib = IdatData(ImageEncoder.EncodePng(TestImages.Noise(17, 9, seed: 5)));
        Assert.Equal(0x78, zlib[0]);
        using var compressed = new MemoryStream(zlib, 2, zlib.Length - 6);
        using var inflater = new DeflateStream(compressed, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflater.CopyTo(raw);
        Assert.Equal(9 * (1 + 17 * 4), raw.Length);
        Assert.Equal(Adler32(raw.ToArray()), BinaryPrimitives.ReadUInt32BigEndian(zlib.AsSpan(zlib.Length - 4)));
    }

    [Fact]
    public void SaveAsPng_OfAnEmptyImage_Throws() =>
        Assert.Throws<InvalidOperationException>(() => ImageData.Empty.SaveAsPng(Path.Combine(_folder, "empty.png")));

    static byte[] IdatData(byte[] png)
    {
        using var data = new MemoryStream();
        var i = 8;
        while (i < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i));
            if (Encoding.ASCII.GetString(png, i + 4, 4) == "IDAT")
                data.Write(png, i + 8, length);
            i += 12 + length;
        }
        return data.ToArray();
    }

    static uint Adler32(byte[] data)
    {
        uint a = 1,
            b = 0;
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        return (b << 16) | a;
    }
}
