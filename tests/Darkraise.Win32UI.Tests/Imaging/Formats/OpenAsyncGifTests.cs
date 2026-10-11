using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The GIF half of OpenAsyncTests: a multi-frame GIF opens through the system codec backend, so it runs where
// one is registered.
public sealed class OpenAsyncGifTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // OpenAsync: multi-frame source warns and uses frame 0 (FR-FILE-14).
    [Fact]
    public async Task OpenAsync_MultiFrameGif_WarnsFirstFrameOnly()
    {
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.gif");
        await File.WriteAllBytesAsync(path, GifBuilder.TwoFrame1x1(), Ct);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Single(result.Warnings);
            Assert.Equal(ImportWarningKind.FirstFrameOnly, result.Warnings[0].Kind);
            Assert.Single(result.Document.CurrentRevision.Root.Children); // frame 0 => one layer
        }
        finally
        {
            File.Delete(path);
        }
    }
}

// Minimal two-frame GIF89a (two 1x1 image blocks) — WIC reports GetFrameCount == 2, exercising the
// FR-FILE-14 first-frame-only import warning. Each frame's LZW payload is the canonical single-pixel
// (Clear, index 0, End) sequence.
internal static class GifBuilder
{
    public static byte[] TwoFrame1x1()
    {
        var s = new List<byte>();
        s.AddRange("GIF89a"u8.ToArray());
        s.AddRange([0x01, 0x00, 0x01, 0x00]); // logical screen 1x1
        s.Add(0x80); // global colour table present, 2 entries
        s.Add(0x00); // background colour index
        s.Add(0x00); // pixel aspect ratio
        s.AddRange([0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00]); // 2-entry global colour table
        s.AddRange([0x21, 0xFF, 0x0B]); // application extension
        s.AddRange("NETSCAPE2.0"u8.ToArray());
        s.AddRange([0x03, 0x01, 0x00, 0x00, 0x00]); // loop forever
        AddFrame(s);
        AddFrame(s);
        s.Add(0x3B); // trailer
        return s.ToArray();

        static void AddFrame(List<byte> s)
        {
            s.AddRange([0x21, 0xF9, 0x04, 0x00, 0x0A, 0x00, 0x00, 0x00]); // graphic control ext, delay 10
            s.AddRange([0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]); // 1x1 image descriptor
            s.Add(0x02); // LZW minimum code size
            s.AddRange([0x02, 0x44, 0x01]); // sub-block: Clear, index 0, End
            s.Add(0x00); // block terminator
        }
    }
}
