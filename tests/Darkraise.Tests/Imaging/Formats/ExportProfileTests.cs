using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// An export whose pixels are not sRGB carries their profile, whatever the metadata policy says: without it a
// reader takes the file for sRGB. In the VerificationHooks collection because an export is an atomic write, which
// an armed fault injection counts.
[Collection("VerificationHooks")]
public sealed class ExportProfileTests
{
    private static readonly SizeI Size = new(8, 8);

    // sRGB's primaries with a 1.8 gamma: a matrix profile no built-in equals.
    private static readonly byte[] EmbeddedProfile = IccProfileBuilder
        .Matrix(4, curve: IccProfileBuilder.GammaCurveTag(1.8))
        .Build();

    private static readonly string[] Formats = ["jpeg", "png", "webp", "gif", "tiff"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, MetadataPolicy, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, MetadataPolicy, bool>();
            foreach (string format in Formats)
            {
                foreach (var policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
                {
                    cases.Add(format, policy, false);
                    cases.Add(format, policy, true);
                }
            }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_non_srgb_export_carries_its_profile(string format, MetadataPolicy policy, bool embedded)
    {
        var engine = new ColorEngine();
        ColorProfile profile = embedded ? engine.RegisterProfile(EmbeddedProfile) : ColorProfile.DisplayP3;

        var (result, info) = await ExportAsync(engine, profile.Id, format, policy, ExportColorMode.KeepWorkingProfile);

        Assert.Empty(result.Warnings);
        ColorProfile written = ColorProfile.Parse(Assert.IsType<byte[]>(info.IccProfile), cancellationToken: Ct);
        Assert.Equal(profile.Id, written.Id);
        if (!embedded)
        {
            Assert.Same(ColorProfile.DisplayP3, written);
            return;
        }
        Assert.Equal(EmbeddedProfile, info.IccProfile);
        foreach (var (r, g, b) in new[] { (1f, 0f, 0f), (0f, 1f, 0f), (0f, 0f, 1f) })
        {
            profile.RgbToXyz.Apply(r, g, b, out float ex, out float ey, out float ez);
            written.RgbToXyz.Apply(r, g, b, out float ax, out float ay, out float az);
            Assert.Equal((ex, ey, ez), (ax, ay, az));
        }
        foreach (float value in new[] { 0f, 0.25f, 0.5f, 1f })
        {
            Assert.Equal(profile.Trc.Red.ToLinear(value), written.Trc.Red.ToLinear(value));
            Assert.Equal(profile.Trc.Green.ToLinear(value), written.Trc.Green.ToLinear(value));
            Assert.Equal(profile.Trc.Blue.ToLinear(value), written.Trc.Blue.ToLinear(value));
        }
    }

    [Fact]
    public async Task The_other_cases()
    {
        var engine = new ColorEngine();
        // Parsed but never registered, so the engine cannot resolve its id and treats the document as sRGB.
        ColorProfileId unknown = ColorEngine.LoadProfile(EmbeddedProfile).Id;
        Assert.False(engine.TryGetProfile(unknown, out _));

        foreach (string format in Formats)
        {
            foreach (var policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
            {
                var converted = await ExportAsync(
                    engine,
                    ColorProfile.DisplayP3.Id,
                    format,
                    policy,
                    ExportColorMode.ConvertToSRgb
                );
                Assert.Null(converted.Info.IccProfile);
                Assert.Empty(converted.Result.Warnings);

                var unresolved = await ExportAsync(engine, unknown, format, policy, ExportColorMode.KeepWorkingProfile);
                Assert.Null(unresolved.Info.IccProfile);
                Assert.Empty(unresolved.Result.Warnings);

                var srgb = await ExportAsync(engine, ColorProfile.SRgb.Id, format, policy, ExportColorMode.KeepWorkingProfile);
                Assert.Null(srgb.Info.IccProfile);
                Assert.Empty(srgb.Result.Warnings);
            }
        }
    }

    [Fact]
    public async Task A_profile_too_large_for_the_container_warns_once()
    {
        // A JPEG holds a profile of at most 255 APP2 chunks; an unread tag pads this one past that.
        const int JpegLimit = 16_707_345;
        byte[] large = IccProfileBuilder
            .Matrix(4, curve: IccProfileBuilder.GammaCurveTag(1.8))
            .WithTag("zzzz", new byte[JpegLimit])
            .Build();
        var engine = new ColorEngine();
        ColorProfile profile = engine.RegisterProfile(large);

        var jpeg = await ExportAsync(engine, profile.Id, "jpeg", MetadataPolicy.StripAll, ExportColorMode.KeepWorkingProfile);

        Assert.Null(jpeg.Info.IccProfile);
        OperationWarning warning = Assert.Single(jpeg.Result.Warnings);
        Assert.Equal("export.metadata-not-carried", warning.Code);
        Assert.Contains("ICC profile", warning.Message, StringComparison.Ordinal);
        Assert.Contains(large.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), warning.Message);
    }

    private static FormatOptions OptionsFor(string format) =>
        format switch
        {
            "jpeg" => new JpegOptions(90, ChromaSubsampling.Y444),
            "png" => new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            "webp" => new WebPOptions(Lossless: true, Quality: 100),
            "gif" => new GifOptions(Dither: false),
            "tiff" => new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };

    private static async Task<(ExportResult Result, ImageInfo Info)> ExportAsync(
        ColorEngine engine,
        ColorProfileId profile,
        string format,
        MetadataPolicy policy,
        ExportColorMode mode
    )
    {
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            Size,
            72,
            ColorDepth.Bpc8,
            profile,
            GroupLayer.NewRoot(Size)
        );
        var service = new ExportService(TestEngines.Registry, engine, TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-export-profile-{Guid.NewGuid():N}.{format}");
        try
        {
            var settings = new ExportSettings(format, OptionsFor(format), Resize: null, policy, mode);
            ExportResult result = await service.ExportAsync(revision, path, settings, null, Ct);
            using IByteSource written = ByteSource.FromMemory(await File.ReadAllBytesAsync(path, Ct));
            return (result, TestEngines.Registry.Identify(written, cancellationToken: Ct));
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }
}
