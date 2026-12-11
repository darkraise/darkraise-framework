using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The bytes an sRGB document exported to before the colour engine moved onto one ICC reader, recorded from that
// engine. An sRGB export carries no profile and converts nothing, so no later change to colour may move them.
// In the VerificationHooks collection because an export is an atomic write, which an armed fault injection counts.
[Collection("VerificationHooks")]
public sealed class ExportBaselineTests
{
    private static readonly SizeI Size = new(96, 64);

    // Every format ExportSettings can name that a portable codec writes: TIFF is a Windows codec.
    private static readonly (string Name, string Format, FormatOptions Options, string Sha256)[] Pinned =
    [
        (
            "jpeg-q90-420",
            "jpeg",
            new JpegOptions(90, ChromaSubsampling.Y420),
            "59a2fcfa3628cf7bcadc2cc8609481c1a3d91f7385974c2217ad50bc79709d68"
        ),
        (
            "jpeg-q75-444",
            "jpeg",
            new JpegOptions(75, ChromaSubsampling.Y444),
            "7a88042c8ed8193fc5fe92f3edcea47f77411ba71404ff1eca55a04d5a61fc10"
        ),
        (
            "png-8-alpha",
            "png",
            new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            "618f44ce774a86605480eb773fedabde96d99f92bebd4107b48b5b2512abc162"
        ),
        (
            "png-8-opaque",
            "png",
            new PngOptions(PixelDepthOption.Bpc8, Alpha: false),
            "509f3d798e7d6ad55afb630a6f56ec9212c2a5221398d0243a987fb78a46d73f"
        ),
        (
            "png-16-alpha",
            "png",
            new PngOptions(PixelDepthOption.Bpc16, Alpha: true),
            "46d4d9f9f686770f30defc537b5d0299cbf9796ee5386de8f3f663a0ce247a72"
        ),
        (
            "webp-lossless",
            "webp",
            new WebPOptions(Lossless: true, Quality: 100),
            "53419351b29bba1bc8b59ac14938ff024ee4f4cd52aa6f70df099761140a5d42"
        ),
        (
            "webp-q80",
            "webp",
            new WebPOptions(Lossless: false, Quality: 80),
            "5a024ff473d17d6704e0447a9ae137f6d468ea50d8137f1be0fd696c83863f34"
        ),
        ("gif", "gif", new GifOptions(Dither: false), "ab063b51469630074357a907c38eabb09b12d87ecdd3a7909117b31fe7e9c9aa"),
        ("gif-dither", "gif", new GifOptions(Dither: true), "6f880966bbcbe9c15b377248891184a3c00f312d67fdb6331e6e2c8155564835"),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Two gradients, a mixed channel and a translucent band: a pixel whose channels, row or column were swapped,
    // converted or dropped changes every format's bytes.
    internal static DocumentRevision Patterned()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var baseSurface = TileSurface.CreateUniform(Size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        for (int y = 0; y < Size.Height; y++)
        {
            for (int x = 0; x < Size.Width; x++)
            {
                int o = ((y * 256) + x) * 4;
                span[o] = (byte)(x * 255 / (Size.Width - 1));
                span[o + 1] = (byte)(y * 255 / (Size.Height - 1));
                span[o + 2] = (byte)((x * 7) + (y * 13));
                span[o + 3] = y is >= 24 and < 40 ? (byte)(64 + (x * 2)) : (byte)255;
            }
        }
        var surface = writer.Complete(out var delta);
        var layer = new RasterLayer(TestDocs.Common(1, "A"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(Size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), Size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, root);
        delta.ReleaseAfters();
        delta.Dispose();
        return revision;
    }

    [Fact]
    public async Task Srgb_export_bytes_are_pinned()
    {
        var service = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        var revision = Patterned();
        var expected = new List<string>();
        var actual = new List<string>();
        try
        {
            foreach (var (name, format, options, sha256) in Pinned)
            {
                foreach (var policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
                {
                    foreach (var mode in new[] { ExportColorMode.KeepWorkingProfile, ExportColorMode.ConvertToSRgb })
                    {
                        string path = Path.Combine(Path.GetTempPath(), $"darkraise-baseline-{Guid.NewGuid():N}.{format}");
                        try
                        {
                            var settings = new ExportSettings(format, options, Resize: null, policy, mode);
                            await service.ExportAsync(revision, path, settings, null, Ct);
                            byte[] bytes = await File.ReadAllBytesAsync(path, Ct);
                            expected.Add($"{name} {policy} {mode} {sha256}");
                            actual.Add($"{name} {policy} {mode} {Convert.ToHexStringLower(SHA256.HashData(bytes))}");
                        }
                        finally
                        {
                            File.Delete(path);
                        }
                    }
                }
            }
        }
        finally
        {
            revision.Release();
        }

        Assert.Equal(expected, actual);
    }
}
