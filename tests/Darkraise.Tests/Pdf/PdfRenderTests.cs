using System.Runtime.InteropServices;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Rendering;

namespace Darkraise.Tests.Pdf;

/// <summary>What a page of 600 by 800 points looks like, one pixel a point; rows are counted from the top.</summary>
public class PdfRenderTests
{
    private const string Red = "FF0000",
        Green = "00FF00",
        Blue = "0000FF",
        Black = "000000",
        White = "FFFFFF";

    [Theory]
    // Areas take whole pixels, and lines are never thinner than one.
    [InlineData("1 0 0 rg 100 700 50 50 re f", 100, 50, Red)]
    [InlineData("1 0 0 rg 100 700 50 50 re f", 150, 50, White)]
    [InlineData("1 0 0 rg 100.4 700 0.2 50 re f", 100, 60, Red)]
    [InlineData("1 0 0 RG 0 w 100 700.5 m 200 700.5 l S", 150, 99, Red)]
    [InlineData("1 0 0 RG 10 w [2 1 3] 0 d 100 700 m 200 700 l S", 101, 100, Red)]
    [InlineData("1 0 0 RG 10 w [2 1 3] 0 d 100 700 m 200 700 l S", 102, 100, White)]
    // The list of three starts over with a gap.
    [InlineData("1 0 0 RG 10 w [2 1 3] 0 d 100 700 m 200 700 l S", 107, 100, White)]
    [InlineData("1 0 0 RG 10 w [2 1 3] 0 d 100 700 m 200 700 l S", 108, 100, Red)]
    // Rules, clips and states.
    [InlineData("1 0 0 rg 100 600 90 90 re 130 630 30 30 re f*", 145, 155, White)]
    [InlineData("1 0 0 rg 100 600 90 90 re 130 630 30 30 re f", 145, 155, Red)]
    [InlineData("q 100 600 50 50 re W n 1 0 0 rg 0 0 600 800 re f Q", 151, 175, White)]
    [InlineData("q 100 600 50 50 re W n Q 1 0 0 rg 0 0 600 800 re f", 151, 175, Red)]
    [InlineData("q 0 1 0 rg Q 0 0 600 800 re f", 5, 5, Black)]
    // Colours.
    [InlineData("0 0 0 0 k 0 0 600 800 re f", 5, 5, White)]
    [InlineData("/Pattern cs 0 0 600 800 re f", 5, 5, White)]
    [InlineData("[/Unknown] cs 0 0 600 800 re f", 5, 5, Black)]
    public void Shapes(string content, int x, int y, string color) => Assert.Equal(color, At(content, x, y));

    [Fact]
    public void Text_is_drawn_and_clips()
    {
        const string Text = "BT /F 400 Tf 100 300 Td ";
        Assert.Equal(Black, At(Text + "(I) Tj ET", 155, 400));
        Assert.Equal(White, At(Text + "3 Tr (I) Tj ET", 155, 400));
        Assert.Equal(White, At(Text + "1 Tr 4 w (I) Tj ET", 155, 400));
        Assert.Equal(Red, At(Text + "7 Tr (I) Tj ET 1 0 0 rg 0 0 600 800 re f", 155, 400));
        Assert.Equal(White, At(Text + "7 Tr (I) Tj ET 1 0 0 rg 0 0 600 800 re f", 90, 400));
    }

    [Theory]
    [InlineData("[/Indexed/DeviceRGB 1<FF000000FF00>]", "1", Green)]
    [InlineData("[/Separation/Any/DeviceRGB<</FunctionType 2/Domain[0 1]/C0[1 1 1]/C1[0 0 1]/N 1>>]", "1", Blue)]
    [InlineData("[/Separation/None/DeviceRGB<</FunctionType 2/Domain[0 1]/C0[1 1 1]/C1[0 0 1]/N 1>>]", "1", White)]
    [InlineData("[/DeviceN[/A/B]/DeviceRGB 5 0 R]", "0 1", Red)]
    [InlineData(
        "[/CalRGB<</WhitePoint[0.9505 1 1.089]/Matrix[0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505]>>]",
        "1 0 0",
        Red
    )]
    [InlineData("[/Lab<</WhitePoint[0.95 1 1.09]>>]", "0 0 0", Black)]
    [InlineData("[/ICCBased 6 0 R]", "0 1 0", Green)]
    public void Color_spaces(string space, string values, string color)
    {
        byte[] file = PdfFiles.Show(
            $"/S cs {values} scn 0 0 600 800 re f",
            $"/ColorSpace<</S {space}>>",
            PdfFiles.Stream("/FunctionType 4/Domain[0 1 0 1]/Range[0 1 0 1 0 1]", "{ exch pop 0 0 }"),
            PdfFiles.Stream("/N 3/Alternate/DeviceRGB", "not a profile")
        );
        Assert.Equal(color, At(file, 5, 5));
    }

    [Theory]
    [InlineData("<</FunctionType 2/Domain[0 1]/C0[1 0 0]/C1[0 0 1]/N 1>>")]
    [InlineData(
        "<</FunctionType 3/Domain[0 1]/Bounds[0.5]/Encode[0 1 0 1]/Functions["
            + "<</FunctionType 2/Domain[0 1]/C0[1 0 0]/C1[0.5 0 0.5]/N 1>><</FunctionType 2/Domain[0 1]/C0[0.5 0 0.5]/C1[0 0 1]/N 1>>]>>"
    )]
    [InlineData("5 0 R")]
    [InlineData("6 0 R")]
    [InlineData("[7 0 R 8 0 R 9 0 R]")]
    public void Functions(string function)
    {
        const string One = "/FunctionType 4/Domain[0 1]/Range[0 1]";
        byte[] file = PdfFiles.Show(
            "/S sh",
            $"/Shading<</S<</ShadingType 2/ColorSpace/DeviceRGB/Coords[100 0 500 0]/Function {function}>>>>",
            PdfFiles.Stream("/FunctionType 0/Domain[0 1]/Range[0 1 0 1 0 1]/Size[2]/BitsPerSample 8", "\xFF\0\0\0\0\xFF"),
            PdfFiles.Stream("/FunctionType 4/Domain[0 1]/Range[0 1 0 1 0 1]", "{ dup 1 exch sub exch 0 exch }"),
            PdfFiles.Stream(One, "{ 1 exch sub }"),
            PdfFiles.Stream(One, "{ 2 lt { 0 } { 1 } ifelse }"),
            PdfFiles.Stream(One, "{ }")
        );
        using PdfDocument document = PdfDocument.Open(file);
        PixelBuffer picture = document.Pages[0].Render();
        Assert.Equal(White, Get(picture, 99, 5));
        AssertNear((255, 0, 0), picture, 101, 5);
        AssertNear((128, 0, 128), picture, 300, 5);
        AssertNear((0, 0, 255), picture, 498, 5);
        Assert.Equal(White, Get(picture, 501, 5));
    }

    [Fact]
    public void Circles_and_meshes()
    {
        const string Function = "/Function<</FunctionType 2/Domain[0 1]/C0[1 0 0]/C1[0 0 1]/N 1>>";
        PixelBuffer circle = Draw(
            "/S sh",
            $"/Shading<</S<</ShadingType 3/ColorSpace/DeviceRGB/Coords[300 400 0 300 400 100]/Extend[false true]{Function}>>>>"
        );
        AssertNear((255, 0, 0), circle, 300, 400);
        AssertNear((128, 0, 128), circle, 350, 400);
        Assert.Equal(Blue, Get(circle, 5, 5));

        // One triangle with a corner of each colour, whose places are a byte each.
        PixelBuffer mesh = Draw(
            "/S sh",
            "/Shading<</S 5 0 R>>",
            PdfFiles.Stream(
                "/ShadingType 4/ColorSpace/DeviceRGB/BitsPerCoordinate 8/BitsPerComponent 8/BitsPerFlag 8/Decode[0 510 0 510 0 1 0 1 0 1]",
                "\0\0\0\xFF\0\0" + "\0\xFF\0\0\xFF\0" + "\0\0\xFF\0\0\xFF"
            )
        );
        AssertNear((253, 1, 1), mesh, 1, 798);
        AssertNear((85, 85, 85), mesh, 170, 629);
        Assert.Equal(White, Get(mesh, 400, 400));
    }

    [Fact]
    public void Triangles_over_each_other_are_work()
    {
        const int Triangles = 200;
        byte[] file = PdfFiles.Show(
            "/S sh",
            "/Shading<</S 5 0 R>>",
            PdfFiles.Stream(
                "/ShadingType 4/ColorSpace/DeviceGray/BitsPerCoordinate 8/BitsPerComponent 8/BitsPerFlag 8/Decode[0 2000 0 2000 0 1]",
                string.Concat(Enumerable.Repeat("\0\0\0\0" + "\0\xFF\0\0" + "\0\0\xFF\0", Triangles))
            )
        );

        // The page has 480,000 pixels.
        Render(120_000_000).Dispose();
        Assert.Throws<ImageLimitExceededException>(() => Render(90_000_000));

        PixelBuffer Render(long work)
        {
            using PdfDocument document = PdfDocument.Open(
                file,
                new PdfOpenOptions { Limits = new PdfLimits { MaxDrawingWork = work } }
            );
            return document.Pages[0].Render(null, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void Tiles_can_be_far_higher_than_the_page()
    {
        PixelBuffer picture = Draw(
            "/Pattern cs /A scn 0 0 600 800 re f",
            "/Pattern<</A 5 0 R>>",
            PdfFiles.Stream(
                "/PatternType 1/PaintType 1/TilingType 1/BBox[0 0 2 50000]/XStep 2/YStep 50000/Resources<<>>",
                "1 0 0 rg 0 0 2 50000 re f"
            )
        );
        Assert.Equal(Red, Get(picture, 300, 400));
    }

    [Fact]
    public void Tiles_repeat()
    {
        const string Tiling = "/PatternType 1/TilingType 1/BBox[0 0 10 10]/XStep 20/YStep 20/Resources<<>>";
        byte[] file = PdfFiles.Show(
            "/Pattern cs /A scn 0 400 600 400 re f /U cs 0 0 1 /B scn 0 0 600 400 re f",
            "/ColorSpace<</U[/Pattern/DeviceRGB]>>/Pattern<</A 5 0 R/B 6 0 R>>",
            PdfFiles.Stream($"/PaintType 1{Tiling}", "1 0 0 rg 0 0 10 10 re f"),
            PdfFiles.Stream($"/PaintType 2{Tiling}", "1 0 0 rg 0 0 10 10 re f")
        );
        using PdfDocument document = PdfDocument.Open(file);
        PixelBuffer picture = document.Pages[0].Render();
        Assert.Equal(Red, Get(picture, 105, 795 - 500));
        Assert.Equal(White, Get(picture, 115, 795 - 500));
        Assert.Equal(White, Get(picture, 105, 785 - 500));
        Assert.Equal(Blue, Get(picture, 105, 795 - 100));
    }

    [Fact]
    public void Transparency()
    {
        const string States =
            "/ExtGState<</H<</ca 0.5/CA 0.5>>/M<</BM/Multiply>>/S<</SMask<</S/Luminosity/G 5 0 R>>>>/A<</SMask<</S/Alpha/G 5 0 R>>>>"
            + "/T<</TR 6 0 R>>>>";
        string[] objects =
        [
            PdfFiles.Stream("/Subtype/Form/BBox[0 0 300 800]/Group<</S/Transparency/CS/DeviceRGB>>", "0.5 g 0 0 300 800 re f"),
            PdfFiles.Stream("/FunctionType 4/Domain[0 1]/Range[0 1]", "{ 1 exch sub }"),
        ];
        const string Page = "0 0 600 800 re f ";
        AssertNear((255, 128, 128), Draw("/H gs 1 0 0 rg " + Page, States, objects), 5, 5);
        Assert.Equal(Black, Get(Draw($"1 0 0 rg {Page}/M gs 0 1 0 rg {Page}", States, objects), 5, 5));
        PixelBuffer light = Draw("/S gs 1 0 0 rg " + Page, States, objects),
            opaque = Draw("/A gs 1 0 0 rg " + Page, States, objects);
        AssertNear((255, 128, 128), light, 5, 5);
        Assert.Equal((White, Red, White), (Get(light, 400, 5), Get(opaque, 5, 5), Get(opaque, 400, 5)));
        Assert.Equal("00FFFF", Get(Draw("/T gs 1 0 0 rg " + Page, States, objects), 5, 5));

        // The area does not shine through the line around it.
        PixelBuffer both = Draw("/H gs 1 0 0 rg 0 0 1 RG 100 w 200 200 200 400 re B", States, objects);
        AssertNear((128, 128, 255), both, 220, 400);
        AssertNear((255, 128, 128), both, 300, 400);
    }

    [Theory]
    // Two by two pixels: red, green, blue and white, from the top.
    [InlineData("/ColorSpace/DeviceRGB/BitsPerComponent 8", "\xFF\0\0\0\xFF\0\0\0\xFF\xFF\xFF\xFF", Red, Green, Blue, White)]
    [InlineData("/ColorSpace/DeviceGray/BitsPerComponent 1", "\x40\x80", Black, White, White, Black)]
    [InlineData("/ColorSpace/DeviceGray/BitsPerComponent 1/Decode[1 0]", "\x40\x80", White, Black, Black, White)]
    [InlineData(
        "/ColorSpace[/Indexed/DeviceRGB 3<FF000000FF000000FF000000>]/BitsPerComponent 2",
        "\x10\xB0",
        Red,
        Green,
        Blue,
        Black
    )]
    [InlineData("/ColorSpace/DeviceGray/BitsPerComponent 8/Mask[0 10]", "\0\0\xFF\0", White, White, White, White)]
    [InlineData("/ColorSpace/DeviceGray/BitsPerComponent 8/SMask 6 0 R", "\0\0\0\0", White, Black, Black, White)]
    [InlineData("/ColorSpace/DeviceGray/BitsPerComponent 8/Mask 7 0 R", "\0\0\0\0", White, Black, Black, White)]
    [InlineData("/ImageMask true", "\x40\x80", Red, White, White, Red)]
    [InlineData(
        "/ColorSpace/DeviceGray/BitsPerComponent 1/Filter/CCITTFaxDecode/DecodeParms<</K 0/Columns 2/Rows 2>>",
        "\x73\x5C\x00\x40\x04\x00\x40\x04\x00\x40\x04",
        White,
        White,
        Black,
        Black
    )]
    public void Pictures(string entries, string data, string first, string second, string third, string fourth)
    {
        PixelBuffer picture = Draw(
            "1 0 0 rg q 200 0 0 200 100 500 cm /I Do Q",
            "/XObject<</I 5 0 R>>",
            PdfFiles.Stream($"/Subtype/Image/Width 2/Height 2{entries}", data),
            PdfFiles.Stream("/Subtype/Image/Width 2/Height 2/ColorSpace/DeviceGray/BitsPerComponent 8", "\0\xFF\xFF\0"),
            PdfFiles.Stream("/Subtype/Image/Width 2/Height 2/ImageMask true", "\x80\x40")
        );
        Assert.Equal(
            (first, second, third, fourth),
            (Get(picture, 110, 110), Get(picture, 290, 110), Get(picture, 110, 290), Get(picture, 290, 290))
        );
        Assert.Equal(White, Get(picture, 95, 110));
    }

    [Fact]
    public void Glyphs_a_file_draws_itself()
    {
        const string Font =
            "/Font<</F<</Type/Font/Subtype/Type3/FontBBox[0 0 1 1]/FontMatrix[1 0 0 1 0 0]/FirstChar 97/LastChar 98/Widths[1 1]"
            + "/Encoding<</Differences[97/a/b]>>/CharProcs<</a 5 0 R/b 6 0 R>>>>>>";
        PixelBuffer picture = Draw(
            "0 0 1 rg BT /F 100 Tf 100 600 Td (ab) Tj ET",
            Font,
            PdfFiles.Stream("", "1 0 0 0 1 1 d1 1 0 0 rg 0 0 1 1 re f"),
            PdfFiles.Stream("", "1 0 d0 1 0 0 rg 0 0 1 1 re f")
        );
        Assert.Equal((Blue, Red, White), (Get(picture, 150, 150), Get(picture, 250, 150), Get(picture, 350, 150)));
    }

    [Theory]
    [InlineData("/OC/Shown BDC", Red)]
    [InlineData("/OC/Hidden BDC", White)]
    [InlineData("/OC/Any BDC", Red)]
    [InlineData("/OC/All BDC", White)]
    [InlineData("/OC/Not BDC", White)]
    [InlineData("/Other/Hidden BDC", Red)]
    [InlineData("/OC/Hidden BDC /OC/Shown BDC /a BMC", White)]
    [InlineData("/OC/Shown BDC /OC/Hidden BDC /OC/Shown BDC 0 0 9 9 re f EMC 0 0 9 9 re f EMC", Red)]
    public void Layers(string mark, string color)
    {
        const string Layers = "[6 0 R 7 0 R]";
        byte[] file = PdfFiles.Write(
            $"<</Type/Catalog/Pages 2 0 R/OCProperties<</OCGs{Layers}/D<</OFF[7 0 R]>>>>>>",
            PdfFiles.Pages,
            $"<</Type/Page/Parent 2 0 R/Contents 4 0 R/Resources<</Properties<</Shown 6 0 R/Hidden 7 0 R/Any<</Type/OCMD/OCGs{Layers}>>"
                + $"/All<</Type/OCMD/P/AllOn/OCGs{Layers}>>/Not<</Type/OCMD/VE[/Not 6 0 R]>>>>>>>>",
            PdfFiles.Stream("", $"{mark} 1 0 0 rg 0 0 200 100 re f EMC"),
            "null",
            "<</Type/OCG/Name(A)>>",
            "<</Type/OCG/Name(B)>>"
        );
        Assert.Equal(color, At(file, 5, 5));
    }

    [Theory]
    [InlineData(0, 100, 50, 0, 49)]
    [InlineData(90, 50, 100, 0, 0)]
    [InlineData(180, 100, 50, 99, 0)]
    [InlineData(270, 50, 100, 49, 99)]
    public void Turned_and_cropped_pages(int rotation, int width, int height, int x, int y)
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            $"<</Type/Page/Parent 2 0 R/Contents 4 0 R/CropBox[100 50 200 100]/Rotate {rotation}>>",
            PdfFiles.Stream("", "1 0 0 rg 0 0 101 51 re f")
        );
        using PdfDocument document = PdfDocument.Open(file);
        PdfPage page = document.Pages[0];
        Assert.Equal((width, height), (page.Width, page.Height));
        PixelBuffer picture = page.Render();
        Assert.Equal((width, height), (picture.Width, picture.Height));
        Assert.Equal(Red, Get(picture, x, y));
        Assert.Equal(White, Get(picture, width - 1 - x, height - 1 - y));
        PixelBuffer large = page.Render(new PdfRenderOptions { Scale = 2.5, Background = null });
        Assert.Equal(
            ((int)(width * 2.5), (int)(height * 2.5), 0),
            (large.Width, large.Height, large.GetRow(0, 60)[(4 * 60) + 3])
        );
    }

    [Theory]
    [InlineData("/Subtype/Stamp/AP<</N 5 0 R>>", Red)]
    [InlineData("/Subtype/Stamp/F 2/AP<</N 5 0 R>>", White)]
    [InlineData("/Subtype/Popup/AP<</N 5 0 R>>", White)]
    [InlineData("/Subtype/Widget/AS/On/AP<</N<</On 5 0 R>>>>", Red)]
    [InlineData("/Subtype/Widget/AS/Off/AP<</N<</On 5 0 R>>>>", White)]
    public void Annotations(string entries, string color)
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/Annots[4 0 R]>>",
            $"<</Type/Annot/Rect[100 20 120 60]{entries}>>",
            PdfFiles.Stream("/Subtype/Form/BBox[0 0 1 1]", "1 0 0 rg 0 0 1 1 re f")
        );
        using PdfDocument document = PdfDocument.Open(file);
        PixelBuffer picture = document.Pages[0].Render();
        Assert.Equal((color, color), (Get(picture, 100, 40), Get(picture, 119, 79)));
        Assert.Equal((White, White), (Get(picture, 99, 40), Get(picture, 119, 80)));
        PixelBuffer bare = document.Pages[0].Render(new PdfRenderOptions { IncludesAnnotations = false });
        Assert.Equal(White, Get(bare, 110, 50));
    }

    [Theory]
    [InlineData(90, 40, 100)]
    [InlineData(180, 100, 40)]
    [InlineData(270, 60, 100)]
    public void A_note_can_stay_upright_on_a_turned_page(int rotation, int x, int y)
    {
        // Its upper half is red, and its upper left corner is where the page has it.
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            $"<</Type/Page/Parent 2 0 R/Rotate {rotation}/Annots[4 0 R]>>",
            $"<</Type/Annot/Subtype/Stamp/F 16/Rect[100 20 110 40]/AP<</N 5 0 R>>>>",
            PdfFiles.Stream("/Subtype/Form/BBox[0 0 10 20]", "0 0 1 rg 0 0 10 20 re f 1 0 0 rg 0 10 10 10 re f")
        );
        using PdfDocument document = PdfDocument.Open(file);
        PixelBuffer picture = document.Pages[0].Render();

        Assert.Equal((x, y), FindCorner(picture));
        Assert.Equal((Red, Blue), (Get(picture, x + 9, y + 9), Get(picture, x + 9, y + 19)));
        Assert.Equal((White, White), (Get(picture, x + 10, y + 9), Get(picture, x + 9, y + 20)));

        static (int X, int Y) FindCorner(PixelBuffer picture)
        {
            for (int y = 0; y < picture.Height; y++)
            {
                for (int x = 0; x < picture.Width; x++)
                {
                    if (Get(picture, x, y) == Red)
                        return (x, y);
                }
            }

            return (-1, -1);
        }
    }

    [Theory]
    [InlineData("/Subtype/Highlight/C[1 0 0]/QuadPoints[100 60 120 60 100 20 120 20]", 110, 60, Red)]
    [InlineData("/Subtype/Underline/C[1 0 0]/QuadPoints[100 60 120 60 100 20 120 20]", 110, 78, "FF7F7F")]
    [InlineData("/Subtype/Underline/C[1 0 0]/QuadPoints[100 60 120 60 100 20 120 20]", 110, 60, White)]
    [InlineData("/Subtype/StrikeOut/C[1 0 0]/QuadPoints[100 60 120 60 100 20 120 20]", 110, 45, White)]
    [InlineData("/Subtype/Square/IC[1 0 0]", 110, 60, Red)]
    [InlineData("/Subtype/Circle/IC[1 0 0]", 110, 60, Red)]
    [InlineData("/Subtype/Circle/IC[1 0 0]", 101, 41, White)]
    [InlineData("/Subtype/Ink/C[1 0 0]/BS<</W 10>>/InkList[[100 40 120 40]]", 110, 60, Red)]
    [InlineData("/Subtype/Ink/C[1 0 0]/InkList[[100 40]]", 110, 60, White)]
    [InlineData("/Subtype/Line/C[1 0 0]/L[100 40 120 40]", 110, 60, White)]
    public void Notes_without_a_picture_of_their_own(string entries, int x, int y, string color)
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/Annots[4 0 R]>>",
            $"<</Type/Annot/Rect[100 20 120 60]{entries}>>"
        );

        Assert.Equal(color, At(file, x, y));
    }

    [Fact]
    public void A_host_draws_on_its_own_canvas()
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Show("1 0 0 rg 0 0 300 800 re f 0 1 0 rg 100 0 100 800 re f"));
        PixelBuffer target = PixelBuffer.Allocate(100, 100, PixelFormat.Rgba8);
        var canvas = new Canvas(target);
        canvas.Matrix = new Matrix3x2D(0.1, 0, 0, 0.1, 20, 10);
        canvas.Opacity = 0.5;
        document.Pages[0].Render(canvas);
        Assert.Equal((0.5, 0.1, PaintBlend.Normal), (canvas.Opacity, canvas.Matrix.M11, canvas.Blend));
        Assert.Equal([255, 0, 0, 128], target.GetRow(0, 50).Slice(4 * 25, 4).ToArray());
        // One part does not shine through another.
        Assert.Equal([0, 255, 0, 128], target.GetRow(0, 50).Slice(4 * 35, 4).ToArray());
        Assert.Equal(0, target.GetRow(0, 50)[(4 * 55) + 3]);
        Assert.Equal(0, target.GetRow(0, 5)[(4 * 25) + 3]);
    }

    [Fact]
    public void Patches_count_as_what_they_are_cut_into()
    {
        const string Edge = "\0\0" + "\0U" + "\0ª" + "\0ÿ" + "Uÿ" + "ªÿ" + "ÿÿ" + "ÿª" + "ÿU" + "ÿ\0" + "ª\0" + "U\0";
        byte[] file = PdfFiles.Show(
            "0 0 1 1 re W n " + string.Concat(Enumerable.Repeat("/S sh ", 100)),
            "/Shading<</S 5 0 R>>",
            PdfFiles.Stream(
                "/ShadingType 6/ColorSpace/DeviceRGB/BitsPerCoordinate 8/BitsPerComponent 8/BitsPerFlag 8/Decode[0 510 0 510 0 1 0 1 0 1]",
                "\0" + Edge + new string('\0', 12)
            )
        );
        using PdfDocument document = PdfDocument.Open(
            file,
            new PdfOpenOptions { Limits = new PdfLimits { MaxContentBytes = 10_000_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render());
    }

    [Fact]
    public void Dashes_count_against_the_work_of_a_page()
    {
        string lines = string.Concat(Enumerable.Repeat("0 400 m 600 400 l S ", 200));
        var options = new PdfOpenOptions { Limits = new PdfLimits { MaxDrawingWork = 10_000_000 } };

        using (PdfDocument plain = PdfDocument.Open(PdfFiles.Show(lines), options))
            plain.Pages[0].Render().Dispose();
        using PdfDocument dashed = PdfDocument.Open(PdfFiles.Show("[0.2] 0 d " + lines), options);
        Assert.Throws<ImageLimitExceededException>(() => dashed.Pages[0].Render());
    }

    [Fact]
    public void Dashes_count_each_time_they_are_set()
    {
        string dashes = string.Concat(Enumerable.Repeat("1 ", 20_000));
        using PdfDocument set = PdfDocument.Open(
            PdfFiles.Show(string.Concat(Enumerable.Repeat("q /G gs ", 1000)), $"/ExtGState<</G<</D[[{dashes}] 0]>>>>"),
            new PdfOpenOptions { Limits = new PdfLimits { MaxContentBytes = 20_000_000 } }
        );
        using PdfDocument drawn = PdfDocument.Open(
            PdfFiles.Show($"[{dashes}] 0 d " + string.Concat(Enumerable.Repeat("0 0 m 9 0 l S ", 1000))),
            new PdfOpenOptions { Limits = new PdfLimits { MaxDrawingWork = 10_000_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => set.Pages[0].Render());
        Assert.Throws<ImageLimitExceededException>(() => drawn.Pages[0].Render());
    }

    [Fact]
    public void Glyphs_without_an_outline_count_too()
    {
        string content =
            $"0 0 2 2 re W n BT /F 1 Tf 7 Tr ({new string(' ', 10_000)}) Tj ET "
            + string.Concat(Enumerable.Repeat("q 0 0 9 9 re W n 0 0 5 5 re f Q ", 1000));
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show(content),
            new PdfOpenOptions { Limits = new PdfLimits { MaxDrawingWork = 20_000_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render());
    }

    [Theory]
    [InlineData("0 0 m ", "0 0 l ", 500_000, "W n ", "q 0 0 9 9 re W n Q ")]
    [InlineData("", "/a BMC ", 100_000, "", "0 0 1 1 re f ")]
    [InlineData("", "/OC/L BDC ", 100_000, "", "0 0 1 1 re f ")]
    public void What_lies_around_many_objects_is_gone_through_once(
        string start,
        string around,
        int count,
        string end,
        string inside
    )
    {
        const int Objects = 40_000;
        string content =
            start + string.Concat(Enumerable.Repeat(around, count)) + end + string.Concat(Enumerable.Repeat(inside, Objects));
        using PdfDocument document = PdfDocument.Open(PdfFiles.Show(content, "/Properties<</L<</Type/OCG>>>>"));

        // Each object by itself goes through all of it in a minute or more.
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        document.Pages[0].Render(null, stop.Token).Dispose();
    }

    [Fact]
    public void Rows_that_a_picture_does_not_have_take_no_memory()
    {
        const int Count = 20,
            Inks = 64;
        string names = string.Concat(Enumerable.Range(0, Inks).Select(i => $"/I{i} ")),
            domain = string.Concat(Enumerable.Repeat("0 1 ", Inks)),
            pictures = string.Concat(Enumerable.Range(0, Count).Select(i => $"/X{i} {i + 7} 0 R "));
        string picture = PdfFiles.Stream("/Subtype/Image/Width 131071/Height 1/BitsPerComponent 16/ColorSpace 5 0 R", "ab");
        long before = GC.GetAllocatedBytesForCurrentThread();

        Draw(
            string.Concat(Enumerable.Range(0, Count).Select(i => $"/X{i} Do ")),
            $"/XObject<<{pictures}>>",
            [
                $"[/DeviceN[{names}]/DeviceGray 6 0 R]",
                PdfFiles.Stream(
                    $"/FunctionType 4/Domain[{domain}]/Range[0 1]",
                    $"{{{string.Concat(Enumerable.Repeat("pop ", Inks - 1))}}}"
                ),
                .. Enumerable.Repeat(picture, Count),
            ]
        );

        // A row of one of them would be 16 MiB.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 96 << 20);
    }

    [Fact]
    public void A_fax_that_ends_early_keeps_the_rows_it_has()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Create(PdfFiles.Stream("/Filter/CCITTFaxDecode/DecodeParms<</K -1/Columns 8000>>", "\u00FF"))
        );
        var work = new PdfWork(1 << 24, "test");
        var stream = Assert.IsType<PdfStream>(document.File.Load(4));

        ImageSamples samples = ImageSamples.Unpack(
            stream.Decode(work, 1 << 24, cancellationToken),
            8000,
            4000,
            false,
            new SizeI(1, 1),
            work,
            1 << 24,
            cancellationToken
        );

        Assert.InRange(samples.Bytes.Length, 1, 16_000);
        Assert.True(MemoryMarshal.TryGetArray(samples.Bytes, out ArraySegment<byte> kept));
        Assert.Equal(samples.Bytes.Length, kept.Array!.Length);
    }

    [Fact]
    public void Limits_and_endless_files()
    {
        byte[] file = PdfFiles.Show(string.Concat(Enumerable.Repeat("0 0 600 800 re f ", 100)));
        using (
            PdfDocument document = PdfDocument.Open(
                file,
                new PdfOpenOptions { Limits = new PdfLimits { MaxDrawingWork = 10_000_000 } }
            )
        )
            Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render());
        using (PdfDocument document = PdfDocument.Open(file))
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                document.Pages[0].Render(new PdfRenderOptions { MaxPixels = 479_999 })
            );
            Assert.Throws<OperationCanceledException>(() => document.Pages[0].Render(null, new CancellationToken(true)));
        }

        // A tile filled with itself, a glyph that shows itself, and a mask that is its own.
        const string Resources = "/Pattern<</P 5 0 R>>/Font<</F 6 0 R>>/ExtGState<</S<</SMask<</S/Alpha/G 8 0 R>>>>>>";
        Draw(
            "/Pattern cs /P scn 0 0 600 800 re f BT /F 100 Tf (a) Tj ET /S gs 0 0 600 800 re f",
            Resources,
            PdfFiles.Stream(
                "/PatternType 1/PaintType 1/BBox[0 0 100 100]/XStep 50/YStep 50/Resources<</Pattern<</P 5 0 R>>>>",
                "/Pattern cs /P scn 0 0 100 100 re f"
            ),
            "<</Type/Font/Subtype/Type3/FontBBox[0 0 1 1]/FontMatrix[1 0 0 1 0 0]/FirstChar 97/LastChar 97/Widths[1]"
                + "/Encoding<</Differences[97/a]>>/CharProcs<</a 7 0 R>>/Resources<</Font<</F 6 0 R>>>>>>",
            PdfFiles.Stream("", "1 0 d0 BT /F 1 Tf (a) Tj ET"),
            PdfFiles.Stream(
                "/Subtype/Form/BBox[0 0 600 800]/Resources<</ExtGState<</S<</SMask<</S/Alpha/G 8 0 R>>>>>>>>",
                "/S gs 0 0 600 800 re f"
            )
        );
    }

    [Fact]
    public void Layers_that_depend_on_themselves_or_on_many_are_found_out_once()
    {
        const int Deep = 40;
        string[] expressions =
        [
            .. Enumerable.Range(7, Deep).Select(i => $"[/Or {string.Concat(Enumerable.Repeat($"{i + 1} 0 R ", 30))}]"),
            "[/Not<</Type/OCG>>]",
        ];
        Draw(
            "/OC /Loop BDC 0 0 9 9 re f EMC /OC /Many BDC 0 0 9 9 re f EMC",
            "/Properties<</Loop 5 0 R/Many 6 0 R>>",
            ["<</Type/OCMD/OCGs 5 0 R>>", "<</Type/OCMD/VE 7 0 R>>", .. expressions]
        );
    }

    [Fact]
    public void Tiles_too_far_out_and_pictures_pressed_to_a_line_take_little()
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        Draw(
            "/Pattern cs /P scn 0 0 600 800 re f q 30000 30000 29999 30000 -9000 -9000 cm /I Do Q",
            "/Pattern<</P 5 0 R>>/XObject<</I 6 0 R>>",
            PdfFiles.Stream(
                "/PatternType 1/PaintType 1/BBox[0 0 1 1]/XStep 1/YStep 1/Matrix[1 0 0 1 1000000000000 0]/Resources<<>>",
                "0 0 1 1 re f"
            ),
            PdfFiles.Stream("/Subtype/Image/Width 2/Height 2/ColorSpace/DeviceGray/BitsPerComponent 8", "\0\xFF\xFF\0")
        );

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64 << 20);
    }

    private static PixelBuffer Draw(string content, string? resources = null, params string[] objects)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Show(content, resources, objects));
        return document.Pages[0].Render();
    }

    private static string At(string content, int x, int y) => Get(Draw(content), x, y);

    private static string At(byte[] file, int x, int y)
    {
        using PdfDocument document = PdfDocument.Open(file);
        return Get(document.Pages[0].Render(), x, y);
    }

    private static string Get(PixelBuffer picture, int x, int y) => Convert.ToHexString(picture.GetRow(0, y).Slice(4 * x, 3));

    private static void AssertNear((int Red, int Green, int Blue) expected, PixelBuffer picture, int x, int y)
    {
        ReadOnlySpan<byte> pixel = picture.GetRow(0, y).Slice(4 * x, 3);
        int most = Math.Max(
            Math.Abs(pixel[0] - expected.Red),
            Math.Max(Math.Abs(pixel[1] - expected.Green), Math.Abs(pixel[2] - expected.Blue))
        );
        Assert.True(most <= 3, $"The pixel at {x}, {y} is {Convert.ToHexString(pixel)}, not {expected}.");
    }
}
