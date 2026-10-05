using System.IO;
using System.Security.Cryptography;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Tests.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

/// <summary>
/// The preview and the commit must render a profile-backed document through the SAME colour. A commit
/// rewrites the base layer, so this is the one divergence in the develop stack that cannot be undone
/// after the fact: a preview shown through the profile and pixels baked through the camera's embedded
/// matrix would leave the person a file that does not match what they approved, with no diagnostic and
/// no way back.
/// </summary>
public sealed class DevelopProfileCommitTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        $"df-commit-profiles-{Guid.NewGuid():N}"
    );

    private (CameraProfileStore Store, string Sha256, long Bytes) ScannedCorpus()
    {
        string dir = Path.Combine(_root, "Camera", "Sony ILCE-6400");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "sony-ilce6400-adobe-standard.dcp");
        File.Copy(DcpTestCorpus.SonyAdobeStandardPath(), path);
        var store = new CameraProfileStore(new[] { _root });
        store.Scan();
        byte[] bytes = File.ReadAllBytes(path);
        return (store, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.LongLength);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private static void SeedRawSource(DevelopTestHarness h) =>
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource(
                "C:/photos/IMG_0001.ARW",
                new string('a', 64),
                h.Document.BaseRasterForTests(),
                RawColorMathTests.SonyCamera()
            )
        );

    private static async Task<(byte[] Preview, byte[] Baked)> PreviewAndBake(
        DevelopTestHarness h,
        DevelopParameters parameters
    )
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = await h.Document.BeginDevelopAsync(ct);
        await session.UpdateAsync(parameters, ct);
        byte[] preview = DevelopTestHarness.PreviewTileOf(h.Document);
        var result = await session.CommitAsync(ct);
        Assert.True(result.Succeeded, result.Failure?.Message ?? "the develop commit failed");
        return (preview, DevelopTestHarness.SampleBaseTileOf(h.Document));
    }

    /// <summary>
    /// The commit bakes what the preview showed, with a profile chosen. Byte equality, because the two
    /// run the same compiled program over the same pixels and any difference at all means they
    /// resolved different colour.
    /// </summary>
    [Fact]
    public async Task ACommitBakesWhatThePreviewShowed_ThroughTheChosenProfile()
    {
        var (store, sha256, bytes) = ScannedCorpus();
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        h.Engine.CameraProfiles = store;
        SeedRawSource(h);
        var withProfile = DevelopParameters.Defaults with
        {
            CameraProfileId = sha256,
            CameraProfileBytes = bytes,
        };

        var (preview, baked) = await PreviewAndBake(h, withProfile);

        Assert.Equal(preview, baked);
    }

    /// <summary>
    /// SENSITIVITY CONTROL for the test above, and the assertion that actually catches either side
    /// dropping the profile: the profile has to MOVE the pixels, or "preview equals baked" would hold
    /// just as well with both rendering through the embedded matrix.
    /// </summary>
    [Fact]
    public async Task TheChosenProfile_MovesThePixels_AwayFromTheEmbeddedMatrix()
    {
        var (store, sha256, bytes) = ScannedCorpus();
        using var withProfile = DevelopTestHarness.SingleLayerDocument(512, 512);
        withProfile.Engine.CameraProfiles = store;
        SeedRawSource(withProfile);
        using var embedded = DevelopTestHarness.SingleLayerDocument(512, 512);
        embedded.Engine.CameraProfiles = store;
        SeedRawSource(embedded);

        var (profilePreview, profileBaked) = await PreviewAndBake(
            withProfile,
            DevelopParameters.Defaults with
            {
                CameraProfileId = sha256,
                CameraProfileBytes = bytes,
            }
        );
        var (embeddedPreview, embeddedBaked) = await PreviewAndBake(
            embedded,
            DevelopParameters.Defaults
        );

        Assert.NotEqual(embeddedPreview, profilePreview);
        Assert.NotEqual(embeddedBaked, profileBaked);
        // ... and the embedded pair agrees with itself, so the inequalities above are the profile and
        // not two documents that were never going to match.
        Assert.Equal(embeddedPreview, embeddedBaked);
    }
}
