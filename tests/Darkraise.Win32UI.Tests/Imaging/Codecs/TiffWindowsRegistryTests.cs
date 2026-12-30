using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs;

// The portable codec takes TIFF over on Windows, as the managed codecs took JPEG and GIF: AddWindowsCodecs skips
// WicTiffCodec because TiffCodec decodes and encodes, and a host that wants WIC adds it above the default priority.
public sealed class TiffWindowsRegistryTests
{
    private static readonly byte[] BigTiffHeader = [.. "II+\0"u8, 8, 0, 0, 0, 16, 0, 0, 0, 0, 0, 0, 0];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The built-in codecs but TiffCodec, then the Windows ones: the registry of a test about WIC's own TIFF codec.
    internal static CodecRegistry WithoutPortableTiff()
    {
        var builder = new CodecRegistryBuilder();
        foreach (IImageCodec codec in CodecRegistry.CreateDefault().Codecs)
        {
            if (codec is not TiffCodec)
                builder.Add(codec);
        }
        return builder.AddWindowsCodecs().Build();
    }

    [Fact]
    public void Windows_imaging_resolves_tiff_to_the_portable_codec()
    {
        CodecRegistry registry = new EngineOptions().UseWindowsImaging().Codecs!;

        Assert.DoesNotContain(registry.Codecs, codec => codec is WicTiffCodec);
        TiffCodec codec = Assert.IsType<TiffCodec>(registry.Find("tiff", CodecCapabilities.Decode));
        Assert.Same(codec, registry.Find("tiff", CodecCapabilities.Encode | CodecCapabilities.MultiFrameDecode));
        Assert.Same(codec.Format, registry.Detect(ByteSource.FromMemory(Classic()), ".png"));
        Assert.Same(codec.Format, registry.Detect(ByteSource.FromMemory(BigTiffHeader)));
    }

    [Fact]
    public void Wic_still_wins_when_a_host_adds_it_above_the_default_priority()
    {
        var wic = new WicTiffCodec();
        CodecRegistry registry = CodecRegistry
            .CreateDefault()
            .ToBuilder()
            .Add(wic, CodecPriority.Default + 1)
            .AddWindowsCodecs()
            .Build();
        byte[] classic = Classic();

        Assert.Same(wic, registry.Find("tiff", CodecCapabilities.Decode));
        Assert.Same(wic, registry.Find("tiff", CodecCapabilities.Encode));
        Assert.Same(wic.Format, registry.Detect(ByteSource.FromMemory(classic)));
        // WIC reads classic TIFF only, so a BigTIFF still reaches the portable codec.
        Assert.Same(registry.Codecs.OfType<TiffCodec>().Single().Format, registry.Detect(ByteSource.FromMemory(BigTiffHeader)));

        Assert.SkipUnless(OperatingSystem.IsWindows(), "WIC exists only on Windows");
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(classic), cancellationToken: Ct);
        Assert.Equal((PixelFormat.Bgra8, 4, 3), (decoded.Format, decoded.Width, decoded.Height));
    }

    // Each corpus file that WIC decodes and the portable codec refuses goes to the test's output, so a Windows run
    // lists what a host loses with WIC behind the portable codec; each must be a feature refused as unsupported, or a
    // damaged file that libtiff refuses too: WIC decodes some of those without an error.
    [Fact]
    public void Corpus_files_only_wic_decodes_are_unsupported_or_damaged()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "WIC exists only on Windows");
        CodecRegistry wic = WithoutPortableTiff();
        CodecRegistry portable = CodecRegistry.CreateDefault();
        int decodedByWic = 0;
        var unexpected = new List<string>();
        foreach (string corpus in (string[])["conformance/tiff/cases", "conformance/tiff-full/cases"])
        {
            string root = VerificationAssets.Path(corpus);
            if (!Directory.Exists(root))
                continue;
            HashSet<string> damaged =
            [
                .. SimpleCorpus
                    .LoadManifest(corpus.Split('/')[1])
                    .Cases.Where(row => row.Exception == nameof(MalformedFileException))
                    .Select(row => Path.GetFileName(row.Input)),
            ];
            foreach (string path in Directory.EnumerateFiles(root).Order(StringComparer.Ordinal))
            {
                byte[] file = File.ReadAllBytes(path);
                if (!Decodes(wic, file))
                    continue;
                decodedByWic++;
                Exception? refusal = Record.Exception(() => Decode(portable, file));
                if (refusal is null)
                    continue;
                string line = $"{corpus}/{Path.GetFileName(path)}: {refusal.GetType().Name}: {refusal.Message}";
                TestContext.Current.TestOutputHelper?.WriteLine(line);
                if (refusal is not UnsupportedFormatException && !damaged.Contains(Path.GetFileName(path)))
                    unexpected.Add(line);
            }
        }

        Assert.True(decodedByWic > 0, "WIC decoded no corpus file: the TIFF corpus is missing or still LFS pointers");
        Assert.True(unexpected.Count == 0, string.Join('\n', unexpected));
    }

    private static bool Decodes(CodecRegistry registry, byte[] file)
    {
        try
        {
            Decode(registry, file);
            return true;
        }
        catch (FileFormatException)
        {
            return false;
        }
    }

    private static void Decode(CodecRegistry registry, byte[] file)
    {
        using PixelBuffer _ = registry.DecodeToBuffer(ByteSource.FromMemory(file), cancellationToken: Ct);
    }

    private static byte[] Classic()
    {
        using PixelBuffer image = PixelBuffer.Allocate(4, 3, PixelFormat.Rgb8);
        for (int y = 0; y < 3; y++)
            image.GetRow(0, y)[..12].Fill((byte)(40 * (y + 1)));
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("tiff", [new EncodeFrame(image)], output, new TiffEncoderOptions(), Ct);
        return output.ToArray();
    }
}
