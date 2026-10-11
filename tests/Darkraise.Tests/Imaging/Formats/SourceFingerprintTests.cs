using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The fingerprint on open (modder-adoption spec §3.2, D-MA6): file provenance read once from the .dfp,
// never part of a revision, dropped by a save that supplies none.
public sealed class SourceFingerprintTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDocumentAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(64, 64), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static string TempFile(string extension) =>
        Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");

    private static DfpSaveOptions Fingerprinting(string fingerprint) => new() { WriteFlattened = (_, _) => fingerprint };

    [Fact]
    public async Task AFingerprint_RoundTrips_ThroughSaveAndOpen()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string path = TempFile(".dfp");
        try
        {
            await engine.Documents.SaveAsync(doc, path, Fingerprinting("sha256:feed"), ct: Ct);

            Assert.Null(doc.SourceFingerprint);
            Assert.Equal("sha256:feed", (await engine.Documents.OpenDfpAsync(path, ct: Ct)).Document.SourceFingerprint);
            Assert.Equal("sha256:feed", (await engine.Documents.OpenAsync(path, ct: Ct)).Document.SourceFingerprint);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ADocumentOpenedFromAnythingElse_HasNone()
    {
        await using var engine = NewEngine();
        var created = await NewDocumentAsync(engine);
        string plain = TempFile(".dfp");
        string png = TempFile(".png");
        try
        {
            await engine.Documents.SaveAsync(created, plain, ct: Ct);
            var size = new SizeI(8, 8);
            await File.WriteAllBytesAsync(png, PngBuilder.FromBgra8(SyntheticImage.Gradient(size.Width, size.Height), size), Ct);

            Assert.Null(created.SourceFingerprint);
            Assert.Null((await engine.Documents.OpenDfpAsync(plain, ct: Ct)).Document.SourceFingerprint);
            Assert.Null((await engine.Documents.OpenAsync(png, ct: Ct)).Document.SourceFingerprint);
        }
        finally
        {
            File.Delete(plain);
            File.Delete(png);
        }
    }

    [Fact]
    public async Task AReSaveWithoutACallback_DropsTheFingerprint()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string first = TempFile(".dfp");
        string second = TempFile(".dfp");
        try
        {
            await engine.Documents.SaveAsync(doc, first, Fingerprinting("fp-1"), ct: Ct);
            var reopened = (await engine.Documents.OpenDfpAsync(first, ct: Ct)).Document;
            Assert.Equal("fp-1", reopened.SourceFingerprint);

            await engine.Documents.SaveAsync(reopened, second, ct: Ct);

            Assert.Equal("fp-1", reopened.SourceFingerprint); // provenance of the file it came from, unchanged by a save
            Assert.Null((await engine.Documents.OpenDfpAsync(second, ct: Ct)).Document.SourceFingerprint);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }
}
