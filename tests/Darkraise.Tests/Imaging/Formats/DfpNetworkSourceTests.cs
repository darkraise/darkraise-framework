using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Tests.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>A document that names a network path for its camera raw file makes the engine contact nobody.</summary>
public sealed class DfpNetworkSourceTests
{
    private const string Share = @"\\server\share\x.nef";

    private static readonly byte[] Negative = FixtureRawDecoder.StandIn("negative");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> NetworkPaths =>
        [
            Share,
            "//server/share/x.nef",
            @"\\?\UNC\server\share\x.nef",
            @"\\.\UNC\server\share\x.nef",
            @"\??\UNC\server\share\x.nef",
            @"\\.\C:\..\UNC\server\share\x.nef",
            @"\\server@SSL\DavWWWRoot\x.nef",
            "file://server/share/x.nef",
            @"/\server/share\x.nef",
            @"\\?\GLOBALROOT\Device\Mup\server\share\x.nef",
            @"\\server. \share\x.nef. . ",
            "\\\\server\\share\\a\u0001\0\u202e\n.nef",
            @"\\server\" + new string('x', 40_000) + ".nef",
        ];

    [Theory]
    [MemberData(nameof(NetworkPaths))]
    public async Task ANetworkPath_IsNotTouched_AndTheSettingsPathAndHashStay(string path)
    {
        using var h = DocumentNaming(path);
        List<string> touched = Watch(h.Engine);
        string file = await SavedAsync(h);

        var opened = await h.OpenWithWarningsAsync(file);

        ImportWarning warning = Assert.Single(opened.Warnings);
        Assert.Equal(ImportWarningKind.DevelopSourceNotChecked, warning.Kind);
        Assert.Contains($"'{path}' was not checked", warning.Message, StringComparison.Ordinal);
        var develop = opened.Document.CurrentRevision.Develop;
        Assert.NotNull(develop);
        Assert.Equal(path, Assert.IsType<RawFileSource>(develop.Source).Path);

        string again = h.TempDfpPath();
        await h.SaveAsync(opened.Document, again);
        DfpDevelopSourceDto source = (await DevelopOfAsync(again)).Source!;
        Assert.Equal((path, NegativeHash), (source.Path, source.Sha256));
        Assert.Equal(
            ImportWarningKind.DevelopSourceNotChecked,
            Assert.Single((await h.OpenWithWarningsAsync(again)).Warnings).Kind
        );
        Assert.Empty(touched);
    }

    // A file without the camera's colour is the one that made the reader open the raw file too.
    [Theory]
    [MemberData(nameof(NetworkPaths))]
    public async Task ANetworkPath_IsNotReadForTheColour_AndTheSettingsStayInTheFile(string path)
    {
        var decoder = new FixtureRawDecoder();
        using var h = DocumentNaming(path, decoder);
        List<string> touched = Watch(h.Engine);
        string file = await SavedWithoutColourAsync(h);

        var opened = await h.OpenWithWarningsAsync(file);

        Assert.Contains(opened.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceNotChecked);
        Assert.Null(opened.Document.CurrentRevision.Develop);
        string again = h.TempDfpPath();
        await h.SaveAsync(opened.Document, again);
        DfpDevelopSourceDto source = (await DevelopOfAsync(again)).Source!;
        Assert.Equal((path, NegativeHash), (source.Path, source.Sha256));
        Assert.Empty(touched);
        Assert.Equal(0, decoder.CameraColorReads);
    }

    [Fact]
    public async Task WithTheOption_ANetworkPathIsCheckedAndReadForTheColour()
    {
        string negative = TempFile(Negative);
        try
        {
            using var h = DocumentNaming(Share, new FixtureRawDecoder(), checkNetwork: true);
            List<string> touched = Watch(h.Engine, negative);
            string file = await SavedWithoutColourAsync(h);

            var opened = await h.OpenWithWarningsAsync(file);

            Assert.Empty(opened.Warnings);
            var source = Assert.IsType<RawFileSource>(opened.Document.CurrentRevision.Develop?.Source);
            Assert.Equal(FixtureRawDecoder.Camera.Model, source.Camera.Model);
            Assert.Equal(Share, source.Path);
            Assert.All(touched, path => Assert.Equal(Share, path));
            Assert.NotEmpty(touched);

            await File.WriteAllBytesAsync(negative, FixtureRawDecoder.StandIn("another"), Ct);
            Assert.Contains(
                (await h.OpenWithWarningsAsync(file)).Warnings,
                w => w.Kind == ImportWarningKind.DevelopSourceChanged
            );
            File.Delete(negative);
            Assert.Contains(
                (await h.OpenWithWarningsAsync(file)).Warnings,
                w => w.Kind == ImportWarningKind.DevelopSourceMissing && w.Message.Contains(Share, StringComparison.Ordinal)
            );
        }
        finally
        {
            File.Delete(negative);
        }
    }

    [Fact]
    public async Task ALocalPath_IsStillChecked()
    {
        string negative = TempFile(Negative);
        try
        {
            using var h = DocumentNaming(negative);
            List<string> touched = Watch(h.Engine);
            string file = await SavedAsync(h);

            Assert.Empty((await h.OpenWithWarningsAsync(file)).Warnings);
            Assert.Equal([negative], touched);

            File.Delete(negative);
            Assert.Equal(
                ImportWarningKind.DevelopSourceMissing,
                Assert.Single((await h.OpenWithWarningsAsync(file)).Warnings).Kind
            );
        }
        finally
        {
            File.Delete(negative);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecoveredDocument_TouchesANetworkPathOnlyWithTheOption(bool checkNetwork)
    {
        string negative = TempFile(Negative);
        string session = Directory.CreateTempSubdirectory("darkraise-imaging-netsource-").FullName;
        try
        {
            using var h = DocumentNaming(Share, new FixtureRawDecoder(), checkNetwork);
            List<string> touched = Watch(h.Engine, negative);
            var id = Guid.NewGuid();
            int generation = new RecoveryStore(session, id).WriteSnapshot(h.Document.CurrentRevision, lastSnapshotted: null);
            string path = Directory
                .EnumerateFiles(session, $"manifest-g{generation:D4}.json", SearchOption.AllDirectories)
                .Single();
            DfpManifest manifest = JsonSerializer.Deserialize(File.ReadAllBytes(path), DfpJsonContext.Default.DfpManifest)!;
            File.WriteAllBytes(
                path,
                JsonSerializer.SerializeToUtf8Bytes(
                    manifest with
                    {
                        Develop = WithoutColour(manifest.Develop!),
                    },
                    DfpJsonContext.Default.DfpManifest
                )
            );

            DocumentRevision loaded = new RecoveryStore(session, id).Load(h.Engine, out _, out var kept);

            Assert.Equal(checkNetwork, loaded.Develop is not null);
            Assert.Equal(checkNetwork, touched.Count > 0);
            if (!checkNetwork)
                Assert.Equal(Share, kept.PreservedDevelop?.Source?.Path);
            loaded.Release();
        }
        finally
        {
            File.Delete(negative);
            Directory.Delete(session, recursive: true);
        }
    }

    // Two slashes at the front mean nothing to Linux and macOS, so the file is there to be opened.
    [Fact]
    public async Task ARawFileTheApplicationOpens_MayLieOnANetworkPath()
    {
        if (OperatingSystem.IsWindows())
            return;
        string negative = TempFile(Negative);
        try
        {
            using var h = DocumentNaming("/photos/x.nef");
            string path = "/" + negative;

            var opened = await h.Engine.Documents.OpenRawAsync(path, ct: Ct);

            Assert.Equal(path, Assert.IsType<RawFileSource>(opened.Document.CurrentRevision.Develop?.Source).Path);
            await h.Engine.Documents.CloseAsync(opened.Document.Id);
        }
        finally
        {
            File.Delete(negative);
        }
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData(" ")]
    public void APathThatNoFileCanHave_IsMissing(string path) =>
        Assert.Equal(DevelopSourceState.Missing, new DevelopSourceFiles().Check(path, NegativeHash, Ct));

    private static string NegativeHash => Convert.ToHexStringLower(SHA256.HashData(Negative));

    private static DevelopTestHarness DocumentNaming(string path, FixtureRawDecoder? decoder = null, bool checkNetwork = false)
    {
        var h = DevelopTestHarness.SingleLayerDocumentWithRawDecoder(512, 512, decoder ?? new FixtureRawDecoder(), checkNetwork);
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource(path, NegativeHash, h.Document.BaseRasterForTests(), FixtureRawDecoder.Camera)
        );
        return h;
    }

    // Collects every path the engine asks the file system for, and answers with another file when one is given.
    private static List<string> Watch(EngineRuntime engine, string? answer = null)
    {
        var touched = new List<string>();
        engine.DevelopSources.FileAt = path =>
        {
            touched.Add(path);
            return new FileInfo(answer ?? path);
        };
        return touched;
    }

    private static async Task<string> SavedAsync(DevelopTestHarness h)
    {
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        return path;
    }

    private static async Task<string> SavedWithoutColourAsync(DevelopTestHarness h)
    {
        string path = await SavedAsync(h);
        await DevelopTestHarness.SetManifestDevelopAsync(
            path,
            JsonSerializer.Serialize(WithoutColour(await DevelopOfAsync(path)), DfpJsonContext.Default.DfpDevelopDto)
        );
        return path;
    }

    private static DfpDevelopDto WithoutColour(DfpDevelopDto develop) =>
        develop with
        {
            Source = develop.Source! with { Camera = null },
        };

    private static async Task<DfpDevelopDto> DevelopOfAsync(string path) =>
        JsonSerializer.Deserialize(
            (await DevelopTestHarness.ReadManifestDevelopAsync(path))!,
            DfpJsonContext.Default.DfpDevelopDto
        )!;

    private static string TempFile(byte[] content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-netsource-{Guid.NewGuid():N}.nef");
        File.WriteAllBytes(path, content);
        return path;
    }
}
