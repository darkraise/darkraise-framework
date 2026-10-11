using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class EmbeddedIccTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<string> WriteAsync(byte[] png)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, png, Ct);
        return path;
    }

    [Fact]
    public async Task OpenAsync_OfAnUntaggedImage_LeavesTheDocumentSRgb()
    {
        await using var engine = NewEngine();
        var size = new SizeI(8, 8);
        byte[] png = PngBuilder.FromBgra8(SyntheticImage.Bgra8(8, 8, seed: 5), size);
        string path = await WriteAsync(png);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(ColorProfileId.SRgb, result.Document.CurrentRevision.Profile);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_OfATaggedImage_AdoptsTheEmbeddedProfile()
    {
        // The discriminator does not need a wide-gamut profile. LoadProfile derives the id from the
        // profile's own description, so an embedded sRGB profile yields an id distinct from the
        // built-in ColorProfileId.SRgb ("sRGB"). If extraction silently failed the document would
        // carry the built-in id, so the two are never confusable.
        await using var engine = NewEngine();
        var size = new SizeI(8, 8);
        byte[] png = PngBuilder.FromBgra8WithIcc(SyntheticImage.Bgra8(8, 8, seed: 5), size, IccTestProfiles.SRgb());
        string path = await WriteAsync(png);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            var id = result.Document.CurrentRevision.Profile;

            Assert.NotEqual(ColorProfileId.SRgb, id);
            Assert.True(engine.Color.TryGetProfile(id, out var registered));
            Assert.False(registered.IccBytes.IsEmpty); // came from the file, not the built-in table
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_OfAnImageWithAGarbageIccChunk_StillOpensAsSRgb()
    {
        // A readable image with a suspect colour tag is still worth opening. ⚠ Proven by neutering:
        // this passes because WIC declines to surface a context for the malformed chunk at all, so
        // ResolveEmbeddedProfile's FileFormatException guard is NOT exercised here. That guard covers
        // the different case where WIC hands back a context whose bytes lcms2 then rejects, which no
        // headless fixture currently reaches. Do not read this test as covering it.
        await using var engine = NewEngine();
        var size = new SizeI(8, 8);
        byte[] png = PngBuilder.FromBgra8WithIcc(
            SyntheticImage.Bgra8(8, 8, seed: 5),
            size,
            new byte[256] // not an ICC profile
        );
        string path = await WriteAsync(png);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(size, result.Document.CurrentRevision.CanvasSize);
            Assert.Equal(ColorProfileId.SRgb, result.Document.CurrentRevision.Profile);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
