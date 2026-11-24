using System.IO.Compression;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// A document's IPTC-IIM block survives a .dfp save and reopen, so a later Preserve export still has it to write.
public sealed class DfpIptcRoundTripTests
{
    private static readonly byte[] Iptc = [0x1C, 0x02, 0x05, 0x00, 0x05, (byte)'T', (byte)'i', (byte)'t', (byte)'l', (byte)'e'];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task IptcBin_IsReadBackAndWrittenAgain()
    {
        string png = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        string first = Path.ChangeExtension(png, ".dfp");
        string second = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        await File.WriteAllBytesAsync(png, PngFixture.Encode(4, 4, 8, 6, false, PngFixture.Samples(4, 4, 8, 6)), Ct);
        try
        {
            await using (var engine = NewEngine())
            {
                var opened = await engine.Documents.OpenAsync(png, ct: Ct);
                await engine.Documents.SaveAsync(opened.Document, first, ct: Ct);
            }
            using (var zip = ZipFile.Open(first, ZipArchiveMode.Update))
            {
                await using var entry = zip.CreateEntry("metadata/iptc.bin", CompressionLevel.NoCompression).Open();
                await entry.WriteAsync(Iptc, Ct);
            }

            await using (var engine = NewEngine())
            {
                var reopened = await engine.Documents.OpenAsync(first, ct: Ct);
                Assert.Equal(Iptc, reopened.Document.CurrentRevision.Metadata.IptcBlock.ToArray());
                await engine.Documents.SaveAsync(reopened.Document, second, ct: Ct);
            }
            using var saved = ZipFile.OpenRead(second);
            await using var stored = saved.GetEntry("metadata/iptc.bin")!.Open();
            using var copy = new MemoryStream();
            await stored.CopyToAsync(copy, Ct);
            Assert.Equal(Iptc, copy.ToArray());
        }
        finally
        {
            File.Delete(png);
            File.Delete(first);
            File.Delete(second);
        }
    }

    private static EngineRuntime NewEngine() =>
        TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });
}
