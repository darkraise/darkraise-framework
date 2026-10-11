using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// An embedded profile has to survive a .dfp round trip (FR-COLR-02). Identity is a content hash of the
// ICC bytes, so a container that stored the reference without the bytes left a document pointing at a
// profile nothing could resolve — and the canvas silently fell back to sRGB, rendering and exporting
// every wide-gamut document desaturated with no warning.
// In the VerificationHooks collection for the save-path reason given on DfpMetadataRoundTripTests: the
// fault-injection hit counter is process-global, so an unserialized save can steal an armed injection.
[Collection("VerificationHooks")]
public sealed class DfpProfileRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Fact]
    public async Task AnEmbeddedProfile_SurvivesASaveAndReopen()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        ColorProfileId saved;
        try
        {
            await using (var engine = NewEngine())
            {
                var doc = await engine.Documents.CreateAsync(
                    new SizeI(32, 32),
                    72,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    BackgroundFill.White,
                    Ct
                );
                var embedded = engine.Color.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(2.6));
                var assign = await doc.ExecuteAsync(new AssignProfileCommand(embedded), null, Ct);
                Assert.True(assign.Succeeded, assign.Failure?.Message);
                saved = doc.CurrentRevision.Profile;
                Assert.Equal(embedded.Id, saved);
                await engine.Documents.SaveAsync(doc, path, ct: Ct);
            }

            // A NEW runtime, so nothing is left in the registry from the session that wrote the file.
            // This is the whole point: the bytes have to come back out of the container.
            await using var reopened = NewEngine();
            var result = await reopened.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(saved, result.Document.CurrentRevision.Profile);
            Assert.True(reopened.Color.TryGetProfile(result.Document.CurrentRevision.Profile, out var got));
            Assert.False(got.IccBytes.IsEmpty); // the real profile, not the sRGB fallback
            Assert.NotEqual(ColorProfile.SRgb.Id, got.Id);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
