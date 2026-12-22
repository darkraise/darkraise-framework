using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Textures;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class TextureEncodingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Encode_dds_stores_the_levels_mip_chain_makes()
    {
        // Thin opaque lines: only coverage-preserving levels keep any pixel above the alpha test.
        using PixelBuffer source = TextureImages.Make(16, 16, (x, _) => (20, 200, 20, x % 4 == 0 ? 255 : 0));
        var options = new DdsEncoderOptions
        {
            Format = DdsTextureFormat.Rgba8,
            Mipmaps = DdsMipmaps.Count,
            MipCount = 3,
        };
        using var plain = new MemoryStream();
        using var kept = new MemoryStream();

        TextureEncoding.EncodeDds(source, plain, options, null, Ct);
        TextureEncoding.EncodeDds(source, kept, options, new MipOptions { PreserveAlphaCoverage = true }, Ct);

        using var plainSource = ByteSource.FromMemory(plain.ToArray());
        DdsTextureInfo texture = DdsCodec.Describe(plainSource, DecodeLimits.Default, Ct);
        Assert.Equal((3, DdsDimension.Texture2D), (texture.MipCount, texture.Dimension));
        using PixelBuffer plainLevel = Level(plain.ToArray(), 2);
        using PixelBuffer keptLevel = Level(kept.ToArray(), 2);
        Assert.Equal(64, plainLevel.GetRow(0, 0)[3]);
        Assert.True(keptLevel.GetRow(0, 0)[3] > 127);

        using var none = new MemoryStream();
        TextureEncoding.EncodeDds(source, none, null, null, Ct);
        using var noneSource = ByteSource.FromMemory(none.ToArray());
        Assert.Equal(("BC7_UNORM", 1), (DdsCodec.Describe(noneSource, DecodeLimits.Default, Ct).FormatName, 1));
        Assert.Throws<ArgumentException>(() =>
            TextureEncoding.EncodeDds(source, none, new DdsEncoderOptions { MipCount = 0 }, null, Ct)
        );
    }

    private static PixelBuffer Level(byte[] file, int frame)
    {
        using var source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        new DdsCodec().Decode(source, new DecodeRequest { Frame = frame }, sink, Ct);
        return sink.TakeBuffer();
    }
}
