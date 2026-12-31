using Darkraise.AotTests;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Xunit;

namespace Darkraise.Tests.Aot;

public sealed class ModuleGuardTests
{
    private const string HevcStage = "an HEVC stage: HeicChecks decodes through it end to end (HEIC D16)";
    private const string Av1Stage = "an AV1 stage: AvifChecks' pinned encodes and decodes run it end to end at every width";
    private const string JxlStage = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end";
    private const string RawStage = "a stage of the camera raw decoder: RawChecks' decodes run it end to end";
    private const string JxlEncoderStage = "a JPEG XL encoder stage: JpegXlEncodeChecks' encodes run it end to end";
    private const string NativeTests = "its tests run natively in darkraise-core-tests";

    private static readonly Dictionary<string, string> Allowlist = new()
    {
        ["Data"] = "the data module's own app",
        ["Jobs/Storage/Database"] = "the data module's own app",
        ["Remote/Connections"] = NativeTests,
        ["Remote/Sftp"] = NativeTests,
        ["Remote/Ssh"] = NativeTests,
        ["Remote/Telnet"] = NativeTests,
        ["Imaging/Codecs/Avif/Av1/Bitstream"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Coefficients"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Entropy"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Filters"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Intra"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Quant"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Rd"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Search"] = Av1Stage,
        ["Imaging/Codecs/Avif/Av1/Transform"] = Av1Stage,
        ["Imaging/Codecs/Avif/Container"] = Av1Stage,
        ["Imaging/Codecs/Heic/Hevc/Bitstream"] = HevcStage,
        ["Imaging/Codecs/Heic/Hevc/Entropy"] = HevcStage,
        ["Imaging/Codecs/Heic/Hevc/Filters"] = HevcStage,
        ["Imaging/Codecs/Heic/Hevc/Inter"] = "the motion of HEVC as video: the native check Video/Hevc decodes through it",
        ["Imaging/Codecs/Heic/Hevc/Intra"] = HevcStage,
        ["Imaging/Codecs/Heic/Hevc/Syntax"] = HevcStage,
        ["Imaging/Codecs/Heic/Hevc/Transform"] = HevcStage,
        ["Imaging/Codecs/JpegXl/Bitstream"] = JxlStage,
        ["Imaging/Codecs/JpegXl/Color"] = JxlStage,
        ["Imaging/Codecs/JpegXl/Container"] = JxlStage,
        ["Imaging/Codecs/JpegXl/Encoding/Bitstream"] = JxlEncoderStage,
        ["Imaging/Codecs/JpegXl/Encoding/Simd"] = JxlEncoderStage,
        ["Imaging/Codecs/JpegXl/Frames"] = JxlStage,
        ["Imaging/Codecs/JpegXl/Jpeg"] = JxlStage,
        ["Imaging/Codecs/JpegXl/Modular"] = JxlStage,
        ["Imaging/Codecs/JpegXl/Render"] = JxlStage,
        ["Imaging/Codecs/JpegXl/VarDct"] = JxlStage,
        ["Imaging/Formats/Raw/Cameras"] = RawStage,
        ["Imaging/Formats/Raw/Compression"] = RawStage,
        ["Imaging/Formats/Raw/Correction"] = RawStage,
        ["Imaging/Formats/Raw/Demosaic"] = RawStage,
        ["Imaging/Formats/Raw/Dng"] = RawStage,
    };

    [Fact]
    public void Every_module_folder_has_a_check()
    {
        IReadOnlyList<string> folders = ModuleGuard.Folders(Path.Combine(RepositoryRoot(), "src", "Darkraise"));
        string[] modules = [.. CheckRegistry.All.Select(c => c.Module).Distinct()];

        Assert.Empty(ModuleGuard.Problems(folders, modules, Allowlist));
        string[] expected =
        [
            "IO",
            "IO/Bits",
            "IO/Compression",
            "IO/Containers",
            "Imaging/Codecs",
            "Imaging/Codecs/Dct",
            "Imaging/Codecs/Png",
            "Imaging/Formats/Raw",
            "Imaging/Pixels",
            "Imaging",
            "Remote",
            "Remote/Cryptography",
        ];
        Assert.All(expected, folder => Assert.Contains(folder, folders));
    }

    [Fact]
    public void Fixed_folders_need_a_check()
    {
        string[] fixedFolders =
        [
            "Business/Cqrs",
            "Business/Actions",
            "Jobs",
            "Net/Http",
            "Configurations",
            "Extensions",
            "Settings",
        ];
        IReadOnlyList<string> folders = ModuleGuard.Folders(Path.Combine(RepositoryRoot(), "src", "Darkraise"));

        Assert.All(fixedFolders, folder => Assert.Contains(folder, folders));
        Assert.DoesNotContain("Jobs/Server", folders);
        string[] withoutJobs = [.. fixedFolders.Where(folder => folder != "Jobs")];
        Assert.Equal(["Jobs: no check covers this folder"], ModuleGuard.Problems(fixedFolders, withoutJobs, NoAllowlist()));
    }

    [Fact]
    public void An_uncovered_folder_is_named()
    {
        Assert.Equal(["IO/Bits: no check covers this folder"], ModuleGuard.Problems(["IO", "IO/Bits"], ["IO"], NoAllowlist()));
        Assert.Equal(
            ["Imaging: no check covers this folder"],
            ModuleGuard.Problems(["Imaging"], ["Imaging/Codecs/Png"], NoAllowlist())
        );
        Assert.Empty(ModuleGuard.Problems(["IO/Bits"], ["IO/Bits/Lsb"], NoAllowlist()));
        Assert.Equal(
            ["Imaging/Codecs/Jpeg: covered by a check, remove its allowlist entry"],
            ModuleGuard.Problems(
                ["Imaging/Codecs/Jpeg"],
                ["Imaging/Codecs/Jpeg"],
                new Dictionary<string, string> { ["Imaging/Codecs/Jpeg"] = "r" }
            )
        );
    }

    [Fact]
    public void Every_codec_in_core_is_checked()
    {
        Type[] codecs =
        [
            .. typeof(IImageCodec)
                .Assembly.GetTypes()
                .Where(t => !t.IsAbstract && !t.IsInterface && typeof(IImageCodec).IsAssignableFrom(t)),
        ];

        Assert.Empty(ModuleGuard.UnlistedCodecs(codecs, CodecChecks.Codecs));
        string[] expected =
        [
            "Darkraise.Imaging.Codecs.Avif.AvifCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Gif.GifCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Heic.HeicCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Ico.CurCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Ico.IcoCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Jbig2.Jbig2Codec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Jpeg2000.Jpeg2000Codec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.JpegXl.JpegXlCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Pnm.PnmCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Qoi.QoiCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Tga.TgaCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.Tiff.TiffCodec: no codec check lists this codec",
            "Darkraise.Imaging.Codecs.WebP.WebPCodec: no codec check lists this codec",
        ];
        Assert.Equal(
            expected,
            ModuleGuard
                .UnlistedCodecs(codecs, [typeof(PngCodec), typeof(BmpCodec), typeof(JpegCodec), typeof(DdsCodec)])
                .Order(StringComparer.Ordinal)
        );
    }

    private static Dictionary<string, string> NoAllowlist() => [];

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
