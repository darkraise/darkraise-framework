using Darkraise.Win32UI.Graphics;

namespace Darkraise.Tests.Win32UI;

public class ImageDecoderTests
{
    private static string WritePng(byte[] rgb, int w, int h)
    {
        var png = PngEncoder.EncodeRgb(rgb, w, h);
        var path = Path.Combine(Path.GetTempPath(), "drui_dec_" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, png);
        return path;
    }

    [Fact]
    public void Decode_Png_ReturnsTightlyPackedBgraAtSourceSize()
    {
        const int w = 10,
            h = 6;
        var rgb = new byte[w * h * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = 200;
            rgb[i + 1] = 100;
            rgb[i + 2] = 50;
        }
        var path = WritePng(rgb, w, h);
        try
        {
            var decoded = ImageDecoder.Decode(path, 512);
            Assert.NotNull(decoded);
            Assert.Equal(w, decoded!.Value.Width);
            Assert.Equal(h, decoded.Value.Height);
            Assert.Equal(w * h * 4, decoded.Value.Bgra.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Decode_LargeImage_DownscalesToMaxDim()
    {
        const int w = 1000,
            h = 400;
        var path = WritePng(new byte[w * h * 3], w, h);
        try
        {
            var decoded = ImageDecoder.Decode(path, 256);
            Assert.NotNull(decoded);
            Assert.Equal(256, decoded!.Value.Width); // longest side capped
            Assert.Equal(102, decoded.Value.Height); // 400 * 256/1000 = 102.4 -> 102
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Decode_NonImageFile_ReturnsNull()
    {
        var path = Path.Combine(Path.GetTempPath(), "drui_dec_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "definitely not an image");
        try
        {
            Assert.Null(ImageDecoder.Decode(path, 512));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Decode_MissingFile_ReturnsNull() =>
        Assert.Null(
            ImageDecoder.Decode(Path.Combine(Path.GetTempPath(), "drui_missing_" + Guid.NewGuid().ToString("N") + ".png"), 512)
        );
}
