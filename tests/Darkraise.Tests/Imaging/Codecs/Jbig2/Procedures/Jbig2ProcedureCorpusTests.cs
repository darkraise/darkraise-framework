using Darkraise.Imaging.Codecs.Jbig2;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

// The corpus files that try the decoding procedures, through a walker in place of the codec's segment layer. Each page's
// hash is the one the reference decoders and the file's source bitmap agree on.
[Trait("Category", "Conformance")]
public sealed class Jbig2ProcedureCorpusTests
{
    public static TheoryData<string, int, int, string> Rows =>
        [
            .. Jbig2Walker
                .Cases(
                    "generic-",
                    "refine-",
                    "halftone-",
                    "clip-",
                    "suite-bitmap-composite",
                    "suite-bitmap-customat",
                    "suite-bitmap-halftone",
                    "suite-bitmap-mmr",
                    "suite-bitmap-refine",
                    "suite-bitmap-symbol",
                    "suite-bitmap-template",
                    "suite-bitmap-tpgdon"
                )
                .Select(row => new TheoryDataRow<string, int, int, string>(row.Id, row.Width, row.Height, row.Sha256)),
        ];

    public static TheoryData<string, int, int, string> RefinedHuffmanRows =>
        [
            .. Jbig2Walker
                .Cases("text-huffman-refine-")
                .Select(row => new TheoryDataRow<string, int, int, string>(row.Id, row.Width, row.Height, row.Sha256)),
        ];

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_page_equals_the_reference_decoders(string id, int width, int height, string sha256)
    {
        Jbig2Bitmap page = Jbig2Walker.DecodePage(Jbig2Walker.ReadCase(id));

        Assert.Equal((width, height, sha256), (page.Width, page.Height, Jbig2Walker.Hash(page)));
    }

    // T.88 Table 12. PDFium takes a quarter of the growth in Huffman regions, which five of these rows show.
    [Theory]
    [MemberData(nameof(RefinedHuffmanRows))]
    public void A_refined_Huffman_symbol_lies_half_its_growth_from_the_corner(string id, int width, int height, string sha256)
    {
        Jbig2Bitmap page = Jbig2Walker.DecodePage(Jbig2Walker.ReadCase(id));

        Assert.Equal((width, height, sha256), (page.Width, page.Height, Jbig2Walker.Hash(page)));
    }
}
