using Darkraise.Imaging;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// A .dfp saved before the codec registry held a JPEG's EXIF with its APP1 "Exif\0\0" prefix; one saved now holds it
// from the byte-order mark. Both must reopen as the bare block a fresh open gives.
public sealed class DfpExifFormTests
{
    private static readonly byte[] Bare = [0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0, 0, 0];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExifBin_IsReadInEitherForm()
    {
        Assert.Equal(Bare, await ReopenedExif([.. "Exif\0\0"u8, .. Bare]));
        Assert.Equal(Bare, await ReopenedExif(Bare));
    }

    // Opens a PNG whose eXIf chunk holds the block as given (the PNG codec keeps it byte for byte), saves it through
    // the .dfp writer, checks the container stores it unchanged, and reopens the .dfp.
    private static async Task<byte[]> ReopenedExif(byte[] stored)
    {
        string png = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        string dfp = Path.ChangeExtension(png, ".dfp");
        await File.WriteAllBytesAsync(
            png,
            PngFixture.Encode(4, 4, 8, 6, false, PngFixture.Samples(4, 4, 8, 6), extra: [PngFixture.Chunk("eXIf", stored)]),
            Ct
        );
        try
        {
            await using (var engine = NewEngine())
            {
                var opened = await engine.Documents.OpenAsync(png, ct: Ct);
                Assert.Equal(stored, opened.Document.CurrentRevision.Metadata.ExifBlock.ToArray());
                await engine.Documents.SaveAsync(opened.Document, dfp, ct: Ct);
            }
            using (var zip = System.IO.Compression.ZipFile.OpenRead(dfp))
            {
                using var entry = zip.GetEntry("metadata/exif.bin")!.Open();
                using var copy = new MemoryStream();
                await entry.CopyToAsync(copy, Ct);
                Assert.Equal(stored, copy.ToArray());
            }

            await using var reopened = NewEngine();
            var result = await reopened.Documents.OpenAsync(dfp, ct: Ct);
            return result.Document.CurrentRevision.Metadata.ExifBlock.ToArray();
        }
        finally
        {
            File.Delete(png);
            File.Delete(dfp);
        }
    }

    private static EngineRuntime NewEngine() =>
        TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });
}
