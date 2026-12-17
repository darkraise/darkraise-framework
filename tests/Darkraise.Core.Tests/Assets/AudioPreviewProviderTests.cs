using System.Buffers.Binary;
using Darkraise.Assets;
using Darkraise.Audio;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Tests.Audio;

namespace Darkraise.Tests.Assets;

public sealed class AudioPreviewProviderTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly AudioPreviewProvider _provider = new(AudioDecoderRegistry.CreateDefault());

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(AssetKind.Audio, true)]
    [InlineData(AssetKind.Image, false)]
    [InlineData(AssetKind.Other, false)]
    public void CanPreview_AudioOnly(AssetKind kind, bool expected)
    {
        Assert.Equal(expected, _provider.CanPreview(new AssetEntry("a.wav", "a.wav", kind, 0, default)));
    }

    [Fact]
    public void APreview_IsTwiceAsWideAsItIsHigh()
    {
        using PixelBuffer pixels = _provider.CreatePreview(WriteWav("a.wav", 1, new short[100]), 64);

        Assert.Equal((64, 32), (pixels.Width, pixels.Height));
        Assert.Equal(AssetPreview.Format, pixels.Format);
    }

    [Fact]
    public void ASilentFile_IsALineThroughTheMiddle_OnTransparent()
    {
        using PixelBuffer pixels = _provider.CreatePreview(WriteWav("a.wav", 1, new short[100]), 64);

        for (int y = 0; y < 32; y++)
        {
            bool drawn = y == 16;
            Assert.All(Enumerable.Range(0, 64), x => Assert.Equal(drawn ? 255 : 0, Alpha(pixels, x, y)));
        }
        Assert.Equal(AudioPreviewProvider.WaveColor, Pixel(pixels, 10, 16));
    }

    [Fact]
    public void AFullScaleFile_FillsItsLaneTopToBottom()
    {
        short[] samples = new short[200];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = i % 2 == 0 ? short.MaxValue : short.MinValue;

        using PixelBuffer pixels = _provider.CreatePreview(WriteWav("a.wav", 1, samples), 64);

        Assert.All(Enumerable.Range(0, 32), y => Assert.Equal(255, Alpha(pixels, 20, y)));
    }

    [Fact]
    public void AStereoFile_HasALanePerChannel()
    {
        // Left loud, right silent: the top half is filled, the bottom half is its centre line only.
        short[] samples = new short[2 * 100];
        for (int f = 0; f < 100; f++)
            samples[2 * f] = f % 2 == 0 ? short.MaxValue : short.MinValue;

        using PixelBuffer pixels = _provider.CreatePreview(WriteWav("a.wav", 2, samples), 64);

        Assert.Equal(255, Alpha(pixels, 5, 2));
        Assert.Equal(255, Alpha(pixels, 5, 24));
        Assert.Equal(0, Alpha(pixels, 5, 20));
        Assert.Equal(0, Alpha(pixels, 5, 30));
    }

    [Fact]
    public void AFileNoDecoderReads_FailsAsUnsupported()
    {
        AssetEntry entry = _folder.Write("a.mp3", [1, 2, 3, 4], AssetKind.Audio);

        Assert.ThrowsAny<FileFormatException>(() => _provider.CreatePreview(entry, 64));
    }

    [Fact]
    public void AddAssets_PreviewsAudioThroughTheGivenDecoders()
    {
        var options = new ThumbnailServiceOptions();

        Assert.Equal(AudioDecoderRegistry.CreateDefault().Decoders.Count, options.AudioDecoders.Decoders.Count);
    }

    private AssetEntry WriteWav(string name, int channels, short[] samples)
    {
        byte[] data = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2 * i), samples[i]);
        return _folder.Write(name, AudioTestFiles.Wav(AudioTestFiles.Fmt(1, channels, 8000, 16), data), AssetKind.Audio);
    }

    private static int Alpha(PixelBuffer pixels, int x, int y) => pixels.GetRow(0, y)[4 * x + 3];

    private static (byte B, byte G, byte R, byte A) Pixel(PixelBuffer pixels, int x, int y)
    {
        Span<byte> row = pixels.GetRow(0, y);
        return (row[4 * x], row[4 * x + 1], row[4 * x + 2], row[4 * x + 3]);
    }
}
