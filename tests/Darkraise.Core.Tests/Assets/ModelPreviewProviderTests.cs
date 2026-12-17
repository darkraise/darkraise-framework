using System.Globalization;
using Darkraise.Assets;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

public sealed class ModelPreviewProviderTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly ModelPreviewProvider _provider = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(AssetKind.Model, true)]
    [InlineData(AssetKind.Image, false)]
    [InlineData(AssetKind.Other, false)]
    public void CanPreview_OnlyModels(AssetKind kind, bool expected) =>
        Assert.Equal(expected, _provider.CanPreview(new AssetEntry("a", "a", kind, 0, default)));

    // A square far from the origin and a thousand units wide still fills the middle of the picture: it is framed.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(5000, 1000)]
    public void CreatePreview_FramesTheModel_SquareAtTheRequestedSize_OnATransparentBackground(float offset, float size)
    {
        AssetEntry entry = WriteSquare("square.obj", offset, size);

        using PixelBuffer preview = _provider.CreatePreview(entry, 48);

        Assert.Equal((48, 48), (preview.Width, preview.Height));
        Assert.Equal(AssetPreview.Format, preview.Format);
        Assert.Equal(255, Pixel(preview, 24, 24)[3]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(preview, 0, 0));
    }

    [Fact]
    public void CreatePreview_IsPremultiplied()
    {
        AssetEntry entry = WriteSquare("square.obj", 0, 1);

        using PixelBuffer preview = _provider.CreatePreview(entry, 48);

        int partial = 0;
        for (int y = 0; y < preview.Height; y++)
        {
            for (int x = 0; x < preview.Width; x++)
            {
                byte[] pixel = Pixel(preview, x, y);
                Assert.True(
                    pixel[0] <= pixel[3] && pixel[1] <= pixel[3] && pixel[2] <= pixel[3],
                    $"({x}, {y}) is not premultiplied"
                );
                if (pixel[3] is > 0 and < 255 && pixel[0] > 0)
                    partial++;
            }
        }

        Assert.True(partial > 0, "the square's edge is anti-aliased");
    }

    [Fact]
    public void CreatePreview_AFileNoReaderRecognises_Throws()
    {
        AssetEntry entry = _folder.Write("a.blend", [1, 2, 3, 4], AssetKind.Model);

        Assert.Throws<UnsupportedFormatException>(() => _provider.CreatePreview(entry, 16));
    }

    private AssetEntry WriteSquare(string name, float offset, float size)
    {
        string Number(float value) => value.ToString(CultureInfo.InvariantCulture);
        string low = Number(offset);
        string high = Number(offset + size);
        string text = $"v {low} {low} {low}\nv {high} {low} {low}\nv {high} {high} {low}\nv {low} {high} {low}\nf 1 2 3 4\n";
        return _folder.Write(name, System.Text.Encoding.UTF8.GetBytes(text), AssetKind.Model);
    }

    private static byte[] Pixel(PixelBuffer buffer, int x, int y) => buffer.GetRow(0, y).Slice(x * 4, 4).ToArray();
}
