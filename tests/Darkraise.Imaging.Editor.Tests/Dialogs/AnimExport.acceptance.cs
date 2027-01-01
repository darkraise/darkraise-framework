using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>Independent acceptance test A27 of the DST animation export spec: the image editor's export rows on a host with no WebP encoder.</summary>
public sealed class AnimExportFormatRowsAcceptanceTests
{
    [EditorFact]
    public async Task A27_a_host_with_no_webp_encoder_lists_webp_unsupported_gif_supported_and_keeps_jpeg_png_tiff()
    {
        var ct = TestContext.Current.CancellationToken;
        // The built-in codecs but WebP's, then the Windows ones: the host of WindowsTestBackends with no WebP encoder.
        var builder = new global::Darkraise.Imaging.Codecs.CodecRegistryBuilder();
        foreach (var codec in global::Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault().Codecs)
        {
            if (codec.Format.Id != "webp")
                builder.Add(codec);
        }
        await using var h = new EditorTestHost(codecs: builder.AddWindowsCodecs().Build());
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var rows = document.Surface.Export.Formats;

        Assert.Equal(new[] { "JPEG", "PNG", "TIFF", "GIF", "WebP" }, rows.Take(5).Select(r => r.Label).ToArray());

        var webP = rows.Single(r => r.FormatId == "webp");
        Assert.False(webP.IsSupported);
        Assert.Equal("WebP export needs a codec that encodes webp (EngineOptions.Codecs).", webP.UnsupportedNote);
        var gif = rows.Single(r => r.FormatId == "gif");
        Assert.True(gif.IsSupported);
        Assert.Null(gif.UnsupportedNote);
        foreach (var format in new[] { "jpeg", "png", "tiff" })
            Assert.True(rows.Single(r => r.FormatId == format).IsSupported, $"{format} must stay supported");

        // The three exports that existed before still write what they wrote.
        var flattened = await document.Surface.Export.FlattenToRgba8Async(ct);
        string png = Path.Combine(h.TempPath, "a27.png");
        await document.Surface.Export.ExportAsync(
            png,
            new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            ),
            null,
            ct
        );
        var decoded = Png.Decode(png);
        Assert.Equal(flattened.Size.Width, decoded.Width);
        Assert.Equal(flattened.Size.Height, decoded.Height);
        for (int y = 0; y < decoded.Height; y++)
        for (int x = 0; x < decoded.Width; x++)
        for (int c = 0; c < 4; c++)
        {
            byte want = c < decoded.Channels ? decoded.Data[(y * decoded.Stride) + (x * decoded.Channels) + c] : (byte)0xFF;
            Assert.Equal(want, flattened.Rgba[(((y * decoded.Width) + x) * 4) + c]);
        }

        string jpg = Path.Combine(h.TempPath, "a27.jpg");
        await document.Surface.Export.ExportAsync(
            jpg,
            new ExportSettings(
                "jpeg",
                new JpegOptions(90, ChromaSubsampling.Y420),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            ),
            null,
            ct
        );
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, File.ReadAllBytes(jpg).Take(3).ToArray());

        string tif = Path.Combine(h.TempPath, "a27.tif");
        await document.Surface.Export.ExportAsync(
            tif,
            new ExportSettings(
                "tiff",
                new TiffOptions(TiffCompression.None, PixelDepthOption.Bpc8),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            ),
            null,
            ct
        );
        byte[] tiff = File.ReadAllBytes(tif);
        Assert.True(
            tiff.AsSpan(0, 4).SequenceEqual(new byte[] { 0x49, 0x49, 0x2A, 0x00 })
                || tiff.AsSpan(0, 4).SequenceEqual(new byte[] { 0x4D, 0x4D, 0x00, 0x2A }),
            "the TIFF export does not start with a TIFF header"
        );

        // WebP is refused by name, not written.
        string webp = Path.Combine(h.TempPath, "a27.webp");
        var refused = await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            document.Surface.Export.ExportAsync(
                webp,
                new ExportSettings(
                    "webp",
                    new WebPOptions(Lossless: true, Quality: 90),
                    Resize: null,
                    MetadataPolicy.StripAll,
                    ExportColorMode.ConvertToSRgb
                ),
                null,
                ct
            )
        );
        Assert.Contains("WebP", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(webp));

        // The GIF row works as a still export.
        string gifPath = Path.Combine(h.TempPath, "a27.gif");
        await document.Surface.Export.ExportAsync(
            gifPath,
            new ExportSettings(
                "gif",
                new GifOptions(Dither: false),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            ),
            null,
            ct
        );
        Assert.Equal("GIF89a", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(gifPath), 0, 6));
    }
}
