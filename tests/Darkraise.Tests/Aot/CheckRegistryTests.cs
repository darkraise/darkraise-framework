using Darkraise.AotTests;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Aot;

public sealed class CheckRegistryTests
{
    private static readonly string[] RequiredModules =
    [
        "IO",
        "IO/Bits",
        "IO/Compression",
        "IO/Containers",
        "Imaging/Codecs",
        "Imaging/Codecs/Png",
        "Imaging/Codecs/Bmp",
        "Imaging/Codecs/Gif",
        "Imaging/Codecs/Ico",
        "Imaging/Codecs/Jpeg",
        "Imaging/Codecs/Pnm",
        "Imaging/Codecs/Qoi",
        "Imaging/Codecs/Tga",
        "Imaging/Pixels",
        "Imaging",
        "Text/Fonts",
        "Text/Fonts/Cff",
        "Text/Fonts/Sfnt",
        "Text/Fonts/TrueType",
        "Text/Fonts/Type1",
        "Text/Fonts/Variations",
        "Text/Unicode",
        "Text/Unicode/Data",
        "Settings",
        "Configurations",
        "Net/Http",
        "Extensions",
        "Business/Cqrs",
        "Business/Actions",
        "Jobs",
        "Remote",
        "Remote/Cryptography",
    ];

    private static readonly (string Module, string Name)[] PrimitiveSimdChecks =
    [
        ("Imaging/Codecs/Dct", "simd JpegIdct.Islow8x8"),
        ("Imaging/Codecs/Dct", "simd JpegFdct.Islow8x8"),
        ("Imaging/Codecs/Dct", "simd JpegFdct.Quantize"),
        ("Imaging/Codecs/Dct", "simd JpegFdct.Transform"),
        ("Imaging/Codecs/Jpeg", "simd HuffmanScanEncoder.NonZeroAc"),
        ("Imaging/Codecs/WebP", "simd Vp8Dsp.Transform"),
        ("Imaging/Codecs/WebP", "simd Vp8Dsp.SimpleVFilter16"),
        ("Imaging/Codecs/WebP", "simd Vp8Dsp.FilterLoop26"),
        ("Imaging/Codecs/WebP", "simd Vp8Dsp.FilterLoop24"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.ITransform"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.FTransform"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.TDisto4x4"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.GetSSE"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.NonZero"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.QuantizeBlock"),
        ("Imaging/Codecs/WebP", "simd Vp8LTransforms.PredictRun"),
        ("Imaging/Codecs/WebP", "simd Vp8LTransforms.AddGreenToBlueAndRed"),
        ("Imaging/Codecs/WebP", "simd Vp8LTransforms.ColorRun"),
        ("Imaging/Codecs/WebP", "simd Vp8Upsampler.UpsampleLinePair"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.FTransform2"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.ITransform2"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.TryPair"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.Texture"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.ClippedLevels"),
        ("Imaging/Codecs/WebP", "simd Vp8EncDsp.TrueMotion"),
        ("Imaging/Codecs/WebP", "simd Vp8LPredictorEncoder.PredictorSub"),
        ("Imaging/Codecs/WebP", "simd Vp8LPredictorEncoder.CountTransformed"),
        ("Imaging/Codecs/WebP", "simd Vp8LEntropy.CombinedShannonEntropy"),
        ("Imaging/Codecs/WebP", "simd Vp8LEntropy.GetEntropyUnrefined"),
        ("Imaging/Codecs/WebP", "simd Vp8LEntropy.AddVector"),
        ("Imaging/Pixels", "simd JpegColor.YCbCrToRgb"),
        ("Imaging/Pixels", "simd JpegColor.RgbToYCbCr"),
        ("Imaging/Pixels", "simd JpegResample.UpsampleH2V1Fancy"),
        ("Imaging/Pixels", "simd JpegResample.UpsampleH2V2Fancy"),
        ("Imaging/Pixels", "simd JpegResample.DownsampleH2V1"),
        ("Imaging/Pixels", "simd JpegResample.DownsampleH2V2"),
        ("Imaging/Pixels", "simd YCbCrMatrix.Convert"),
        ("Imaging/Pixels", "simd PixelConverter.ConvertRows"),
        ("Imaging/Pixels", "simd SimdOps.MultiplyAddAdjacent"),
        ("Imaging/Pixels", "simd SimdOps.MultiplyEvenShift"),
        ("Imaging/Pixels", "simd SimdOps.Shuffle"),
        ("Imaging/Pixels", "simd SimdOps.MultiplyHigh"),
        ("Imaging/Kernels", "simd InvertKernel.ProcessRow"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.Clamp"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.Gather"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.SampleUnitLut"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.PerLane"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.Decode"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.Encode"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.Max"),
        ("Imaging/Develop/Pipeline", "simd ColorRows.Min"),
        ("Imaging/Color", "simd Matrix3.Apply"),
        ("Imaging/Compositing", "simd CompositeKernels.Quantize"),
        ("Imaging/Compositing", "simd PyramidMath.Downsample2x2"),
        ("Imaging/Compositing", "simd CompositeKernels.OverNormal8"),
        ("Imaging/Compositing", "simd CompositeKernels.OverNormal16"),
        ("Imaging/Compositing", "simd CompositeKernels.OverNormalUniform"),
        ("Imaging/Develop/Pipeline", "simd CompiledDevelopPlan.FrontRow"),
        ("Imaging/Develop/Pipeline", "simd CompiledDevelopPlan.BackRow"),
        ("Imaging/Develop/Pipeline/Spatial", "simd SpatialKernels.B3Smooth"),
        ("Imaging/Develop/Pipeline/Spatial", "simd SpatialKernels.Gaussian"),
        ("Imaging/Develop/Pipeline/Spatial", "simd SpatialKernels.Range3x3"),
        ("Imaging/Develop/Pipeline/Spatial", "simd Sharpening.Apply"),
        ("Imaging/Develop/Pipeline/Spatial", "simd NoiseReduction.Apply"),
        ("Imaging/Develop/Pipeline/Spatial", "simd PixelPack.Bgra8"),
        ("Imaging/Develop/Pipeline/Spatial", "simd CoefficientMap.SampleRow"),
        ("Imaging/Develop/Pipeline/Spatial", "simd DehazeOp.ApplyRow"),
        ("Remote/Cryptography", "simd ChaCha20.Xor"),
        ("Remote/Cryptography", "simd Poly1305.Blocks"),
    ];

    private static readonly string[] JpegChecks =
    [
        "baseline decode matches its checksum",
        "progressive decode matches its checksum",
        "arithmetic decode matches its checksum",
        "lossless decode matches its checksum",
        "12-bit decode matches its checksum",
        "baseline encode matches its checksum",
        "progressive encode matches its checksum",
    ];

    private static readonly string[] PngChecks =
    [
        "APNG frames decode composited",
        "automatic encode writes a palette",
        "PNG encode hashes match the corpus",
    ];

    private static readonly string[] GifChecks = ["GIF frames decode composited", "GIF encode round-trips every option"];

    private static readonly string[] WebPChecks =
    [
        "WebP identify reads a still and an animation",
        "WebP lossy, alpha, lossless and animated decode",
        "WebP encodes give pinned hashes",
    ];

    internal static readonly (string Module, string Name)[] SimpleChecks =
    [
        ("Imaging/Codecs/Bmp", "BMP variants decode and round-trip"),
        ("Imaging/Codecs/Ico", "icons decode and round-trip"),
        ("Imaging/Codecs/Tga", "TGA variants decode and round-trip"),
        ("Imaging/Codecs/Pnm", "PNM variants decode and round-trip"),
        ("Imaging/Codecs/Qoi", "QOI decodes and round-trips"),
    ];

    internal static readonly (string Module, string Name)[] ResamplingColourChecks =
    [
        ("Imaging/Resampling", "resizes match pinned bytes"),
        ("Imaging/Color", "profiles parse, convert and write"),
        ("Imaging/Color/Icc", "table profiles link and interpolate"),
    ];

    // Every kernel of the Remote module that has no vector form, OpenSSH's cipher over the two that have one, and the probe
    // these two choose their path by. ModuleGuard is content with one check of their folder.
    private static readonly string[] KernelChecks =
    [
        "X25519 agrees on a secret",
        "Ed25519 signs and verifies",
        "OpenSSH ChaCha20-Poly1305 seals and opens packets",
        "AES-CTR encrypts and decrypts in parts",
        "Keccak reads SHAKE128 past its first block",
        "ML-KEM-768 from its seeds to both secrets",
        "ML-KEM-768 key pairs, managed and the system's",
        "bcrypt-pbkdf derives a key",
        "BLAKE2b hashes",
        "Argon2 derives each kind's tag",
        "Finite-field Diffie-Hellman in groups 14, 16 and 18",
        "KernelAcceleration finds this build's vectors",
    ];

    private static readonly string[] BmpFileChecks = ["24-bit file decodes", "32-bit BI_BITFIELDS file decodes"];

    // The PNG, GIF, WebP, simple format, resampling and colour checks are listed by name too, so a missing one fails
    // under its own name.
    public static TheoryData<string, string> Checks()
    {
        TheoryData<string, string> data = [];
        foreach (Check check in CheckRegistry.All)
            data.Add(check.Module, check.Name);
        foreach (string name in PngChecks)
        {
            if (!CheckRegistry.All.Any(c => c.Module == "Imaging/Codecs/Png" && c.Name == name))
                data.Add("Imaging/Codecs/Png", name);
        }
        foreach (string name in GifChecks)
        {
            if (!CheckRegistry.All.Any(c => c.Module == "Imaging/Codecs/Gif" && c.Name == name))
                data.Add("Imaging/Codecs/Gif", name);
        }
        foreach (string name in WebPChecks)
        {
            if (!CheckRegistry.All.Any(c => c.Module == "Imaging/Codecs/WebP" && c.Name == name))
                data.Add("Imaging/Codecs/WebP", name);
        }
        foreach ((string module, string name) in SimpleChecks.Concat(ResamplingColourChecks))
        {
            if (!CheckRegistry.All.Any(c => c.Module == module && c.Name == name))
                data.Add(module, name);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Checks))]
    public void Every_check_passes_under_the_jit(string module, string name)
    {
        Check check = CheckRegistry.All.Single(c => c.Module == module && c.Name == name);
        using StringWriter output = new();
        using StringWriter error = new();

        int exit = CheckHost.Run([], [check], Platform.Current(), output, error, () => DateTimeOffset.UtcNow);

        Assert.True(exit == 0, output.ToString());
    }

    [Fact]
    public void The_module_checks_exist()
    {
        foreach (string module in RequiredModules)
            Assert.Contains(CheckRegistry.All, c => c.Module == module);

        foreach ((string module, string name) in PrimitiveSimdChecks)
            Assert.True(CheckRegistry.All.Any(c => c.Module == module && c.Name == name), $"no check {module} {name}");

        foreach (string name in JpegChecks)
            Assert.True(CheckRegistry.All.Any(c => c.Module == "Imaging/Codecs/Jpeg" && c.Name == name), $"no jpeg check {name}");

        foreach ((string module, string name) in SimpleChecks)
        {
            string[] expected = module == "Imaging/Codecs/Bmp" ? [.. BmpFileChecks, name] : [name];
            Assert.Equal(expected, CheckRegistry.All.Where(c => c.Module == module).Select(c => c.Name));
        }

        foreach (string name in (string[])["simd ResamplePasses.Horizontal", "simd ResamplePasses.Vertical"])
            Assert.True(CheckRegistry.All.Any(c => c.Module == "Imaging/Resampling" && c.Name == name), $"no check {name}");

        foreach ((string module, string name) in ResamplingColourChecks)
            Assert.True(CheckRegistry.All.Any(c => c.Module == module && c.Name == name), $"no check {module} {name}");

        foreach (string name in KernelChecks)
            Assert.True(CheckRegistry.All.Any(c => c.Module == "Remote/Cryptography" && c.Name == name), $"no check {name}");

        Assert.Equal(491, CheckRegistry.All.Count);
        Assert.Equal(CheckRegistry.All.Count, CheckRegistry.All.Select(c => (c.Module, c.Name)).Distinct().Count());

        string source = Path.Combine(RepositoryRoot(), "src", "Darkraise");
        foreach (string module in CheckRegistry.All.Select(c => c.Module).Distinct())
            Assert.True(Directory.Exists(Path.Combine(source, module)), $"no folder src/Darkraise/{module}");
    }

    [Fact]
    public void A_wrong_expectation_fails_its_check()
    {
        Check wrong = new(
            "Imaging/Codecs/Png",
            "a changed pixel",
            c =>
            {
                using PixelBuffer source = PixelBuffer.Allocate(37, 23, PixelFormat.Rgba8);
                Random random = new(1);
                for (int y = 0; y < source.Height; y++)
                    random.NextBytes(source.GetRow(0, y));
                CodecChecks.RoundTrip(c, source, decoded => decoded.GetRow(0, 0)[0] ^= 0xFF);
            }
        );
        using StringWriter output = new();
        using StringWriter error = new();

        int exit = CheckHost.Run([], [wrong], Platform.Current(), output, error, () => DateTimeOffset.UtcNow);

        Assert.Equal(1, exit);
        Assert.Contains("FAIL Imaging/Codecs/Png a changed pixel", output.ToString(), StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
