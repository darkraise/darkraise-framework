using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Tests.Color;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// A .dfp is a ZIP, so every entry the reader materializes is an inflate an attacker controls. The manifest
// and mimetype have always been read through ReadEntryCapped; the profile and metadata entries were added
// later and read with a bare CopyTo, which is unbounded — a few KB of stored zeros inflate to gigabytes.
// doc 10 §Error handling: a violated cap is MalformedFileException naming the cap, not a silent drop.
//
// These stuff a real saved container rather than hand-building one, so the bytes reach the reader through
// the same path a genuine file would. All-zero payloads compress to ~KB on disk.
[Collection("VerificationHooks")]
public sealed class DfpEntryCapTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static readonly Guid Jpeg = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");

    // Replaces (or adds) one entry with `bytes` zeros, written in chunks so the test never holds the
    // oversized payload in memory itself.
    private static void StuffEntry(string dfp, string entryName, long bytes)
    {
        using var zip = ZipFile.Open(dfp, ZipArchiveMode.Update);
        zip.GetEntry(entryName)?.Delete();
        using var stream = zip.CreateEntry(entryName).Open();
        byte[] chunk = new byte[64 * 1024];
        for (long written = 0; written < bytes; written += chunk.Length)
            stream.Write(chunk, 0, (int)Math.Min(chunk.Length, bytes - written));
    }

    private static async Task<string> SaveJpegBackedDfp(EngineRuntime engine, string dfp)
    {
        var size = new SizeI(16, 16);
        byte[] jpeg = new WicEncoder(new WicFactory()).EncodeWithExifTags(
            SyntheticImage.Bgra8(size.Width, size.Height, seed: 41),
            size,
            TileFormat.Bgra8,
            Jpeg,
            [(274, 3)]
        );
        string source = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.jpg");
        await File.WriteAllBytesAsync(source, jpeg, Ct);
        try
        {
            var opened = await engine.Documents.OpenAsync(source, ct: Ct);
            await engine.Documents.SaveAsync(opened.Document, dfp, ct: Ct);
        }
        finally
        {
            File.Delete(source);
        }
        return dfp;
    }

    [Theory]
    [InlineData("metadata/exif.bin")]
    [InlineData("metadata/xmp.xml")]
    public async Task AnOversizedMetadataEntry_IsRejectedByItsCap(string entryName)
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var engine = NewEngine())
                await SaveJpegBackedDfp(engine, dfp);

            StuffEntry(dfp, entryName, FormatCaps.XmpPacketBytes + (1L << 20));

            await using var reopened = NewEngine();
            var ex = await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await reopened.Documents.OpenAsync(dfp, ct: Ct)
            );
            Assert.Contains("cap", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(dfp);
        }
    }

    [Fact]
    public async Task AnOversizedEmbeddedProfile_IsRejectedByTheIccCap()
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.dfp");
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
                var embedded = engine.Color.RegisterProfile(
                    IccTestProfiles.SRgbPrimariesWithGamma(2.6)
                );
                var assign = await doc.ExecuteAsync(new AssignProfileCommand(embedded), null, Ct);
                Assert.True(assign.Succeeded, assign.Failure?.Message);
                await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
            }

            string profileEntry;
            using (var zip = ZipFile.OpenRead(dfp))
            {
                profileEntry = Assert
                    .Single(
                        zip.Entries,
                        e => e.FullName.StartsWith("profiles/", StringComparison.Ordinal)
                    )
                    .FullName;
            }
            StuffEntry(dfp, profileEntry, FormatCaps.IccBytes + (1L << 20));

            await using var reopened = NewEngine();
            var ex = await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await reopened.Documents.OpenAsync(dfp, ct: Ct)
            );
            Assert.Contains("cap", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(dfp);
        }
    }
}
