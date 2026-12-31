using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Pdf;
using Xunit;

namespace Darkraise.Tests.Pdf;

/// <summary>What the pool of large arrays holds is the same for the whole process, so nothing else may run.</summary>
[CollectionDefinition(nameof(PdfPooledPictureTests), DisableParallelization = true)]
public sealed class PdfPooledPictureCollection;

[Collection(nameof(PdfPooledPictureTests))]
public sealed class PdfPooledPictureTests
{
    // The tile has 640,000 bytes, and arrays of more than 512 KiB are counted.
    private static readonly byte[] s_file = PdfFiles.Show(
        "/Pattern cs /A scn 0 0 600 800 re f",
        "/Pattern<</A 5 0 R>>",
        PdfFiles.Stream(
            "/PatternType 1/PaintType 1/TilingType 1/BBox[0 0 400 400]/XStep 400/YStep 400/Resources<<>>",
            "1 0 0 rg 0 0 300 300 re f"
        )
    );

    [Fact]
    public void A_page_with_tiles_gives_all_its_pictures_back()
    {
        using PdfDocument document = PdfDocument.Open(s_file);
        long before = Fill();

        document.Pages[0].Render(null, TestContext.Current.CancellationToken).Dispose();

        Assert.Equal(before, CodecBuffers.LargeBytesForTest);
    }

    [Fact]
    public void Drawing_that_is_stopped_gives_its_picture_back()
    {
        using PdfDocument document = PdfDocument.Open(s_file);
        long before = Fill();

        Assert.ThrowsAny<OperationCanceledException>(() => document.Pages[0].Render(null, new CancellationToken(true)));

        Assert.Equal(before, CodecBuffers.LargeBytesForTest);
    }

    // The pool then has an array for the page and one for the tile.
    private static long Fill()
    {
        using (PixelBuffer.Allocate(600, 800, PixelFormat.Rgba8))
        using (PixelBuffer.Allocate(400, 400, PixelFormat.Rgba8)) { }
        return CodecBuffers.LargeBytesForTest;
    }
}
