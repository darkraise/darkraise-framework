using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Svg;

public sealed class SvgDocumentTests
{
    [Theory]
    [InlineData("width=\"40\" height=\"20\"", 40, 20)]
    [InlineData("width=\"40px\" height=\"20px\"", 40, 20)]
    [InlineData("width=\"1in\" height=\"72pt\"", 96, 96)]
    [InlineData("width=\"2.54cm\" height=\"25.4mm\"", 96, 96)]
    [InlineData("width=\"1pc\" height=\"3\"", 16, 3)]
    [InlineData("viewBox=\"0 0 64 32\"", 64, 32)]
    [InlineData("width=\"128\" viewBox=\"0,0,64,32\"", 128, 64)]
    [InlineData("height=\"16\" viewBox=\"0 0 64 32\"", 32, 16)]
    [InlineData("width=\"100%\" height=\"100%\" viewBox=\"0 0 24 24\"", 24, 24)]
    [InlineData("width=\"2em\" height=\"2em\" viewBox=\"0 0 24 12\"", 24, 12)]
    [InlineData("", 300, 150)]
    [InlineData("width=\"50\"", 50, 150)]
    [InlineData("width=\"0\" height=\"-4\" viewBox=\"0 0 0 10\"", 300, 150)]
    [InlineData("width=\"1e9\" height=\"0.001\"", SvgRasterRequest.MaxSide, 1)]
    public void TheIntrinsicSize_ComesFromAbsoluteLengths_ThenTheViewBox_ThenTheDefault(
        string attributes,
        double width,
        double height
    )
    {
        SvgDocumentInfo info = Read($"<svg xmlns=\"http://www.w3.org/2000/svg\" {attributes}/>");

        Assert.Equal(width, info.Width, 6);
        Assert.Equal(height, info.Height, 6);
    }

    [Theory]
    [InlineData("utf-8-bom")]
    [InlineData("utf-16le-bom")]
    [InlineData("latin-1-declared")]
    [InlineData("unknown-declared")]
    public void TheSize_IsRead_WhateverTheDocumentsEncoding(string encoding)
    {
        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"20\"><!-- café --><rect/></svg>";
        byte[] bytes = encoding switch
        {
            "utf-8-bom" => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(svg)],
            "utf-16le-bom" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(svg)],
            "latin-1-declared" => Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>" + svg),
            _ => Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"x-no-such-encoding\"?>" + svg),
        };

        SvgDocumentInfo info = SvgDocument.Read(bytes);

        Assert.Equal((40.0, 20.0), (info.Width, info.Height));
        Assert.Equal(["svg", "rect"], info.ElementNames);
    }

    [Fact]
    public void TheViewBox_IsKept()
    {
        SvgDocumentInfo info = Read("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"-1 2 10 20\"/>");

        Assert.Equal(new RectD(-1, 2, 10, 20), info.ViewBox);
    }

    [Fact]
    public void ElementNames_AreTheSvgOnes_EachOnce_InDocumentOrder()
    {
        SvgDocumentInfo info = Read(
            """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:inkscape="http://www.inkscape.org/namespaces/inkscape"
                 xmlns:sodipodi="http://sodipodi.sourceforge.net/DTD/sodipodi-0.dtd">
              <sodipodi:namedview/>
              <g inkscape:label="Layer 1"><rect/><text>a<tspan>b</tspan></text><rect/></g>
              <!-- <filter/> -->
              <foreignObject><div xmlns="http://www.w3.org/1999/xhtml"/></foreignObject>
            </svg>
            """
        );

        Assert.Equal(["svg", "g", "rect", "text", "tspan", "foreignObject"], info.ElementNames);
    }

    [Fact]
    public void ARootWithoutTheNamespace_IsReadAsSvg()
    {
        SvgDocumentInfo info = Read("<svg width=\"8\" height=\"8\"><circle/></svg>");

        Assert.Equal(["svg", "circle"], info.ElementNames);
    }

    [Fact]
    public void ADocumentType_IsSkipped()
    {
        SvgDocumentInfo info = Read(
            """
            <?xml version="1.0"?>
            <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" width="8" height="8"><rect/></svg>
            """
        );

        Assert.Equal(["svg", "rect"], info.ElementNames);
    }

    [Fact]
    public void EntitiesThatGrowWithoutEnd_FailTheDocument()
    {
        string bomb = """
            <?xml version="1.0"?>
            <!DOCTYPE svg [
              <!ENTITY a "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa">
              <!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">
              <!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;">
              <!ENTITY d "&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;">
            ]>
            <svg xmlns="http://www.w3.org/2000/svg"><text>&d;&d;&d;&d;&d;&d;&d;&d;</text></svg>
            """;

        Assert.Throws<MalformedFileException>(() => Read(bomb));
    }

    [Fact]
    public void AnEntityTheDocumentDefines_StandsForItsText()
    {
        SvgDocumentInfo info = Read(
            """
            <!DOCTYPE svg [ <!ENTITY size "30"> <!ENTITY ns "http://www.w3.org/2000/svg"> ]>
            <svg xmlns="&ns;" width="&size;" height="&size;0"/>
            """
        );

        Assert.Equal((30, 300), (info.Width, info.Height));
    }

    [Fact]
    public void AnEntityInAFile_IsNotRead()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "<rect/>");
            string document =
                $"<!DOCTYPE svg [ <!ENTITY a SYSTEM \"{new Uri(path)}\"> ]><svg xmlns=\"http://www.w3.org/2000/svg\">&a;</svg>";

            Assert.Throws<MalformedFileException>(() => Read(document));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("<!DOCTYPE svg SYSTEM \"file:///none.dtd\">")]
    [InlineData("<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\">")]
    [InlineData("<!DOCTYPE svg [ <!ENTITY % a SYSTEM \"file:///none.dtd\"> %a; ]>")]
    public void ADocumentTypeInAFile_IsPassedOver(string type) =>
        Assert.Equal(["svg", "g"], Read(type + "<svg xmlns=\"http://www.w3.org/2000/svg\"><g/></svg>").ElementNames);

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect>")]
    [InlineData("<html xmlns=\"http://www.w3.org/2000/svg\"/>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/1999/xhtml\"/>")]
    public void ADocumentThatIsNotSvg_FailsAsMalformed(string text) => Assert.Throws<MalformedFileException>(() => Read(text));

    [Fact]
    public void ADocumentPastTheLimit_IsRefusedUnread()
    {
        var bytes = new byte[SvgDocument.MaxBytes + 1];

        Assert.Throws<LimitExceededException>(() => SvgDocument.Read(bytes));
    }

    [Fact]
    public void ADocumentInTheMiddleOfAnArray_IsReadFromItsSlice()
    {
        byte[] padded = Encoding.UTF8.GetBytes("xx<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"3\" height=\"4\"/>yy");

        SvgDocumentInfo info = SvgDocument.Read(padded.AsMemory(2, padded.Length - 4));

        Assert.Equal((3d, 4d), (info.Width, info.Height));
    }

    [Theory]
    [InlineData(200, 100, 50, 50, 25)]
    [InlineData(100, 200, 50, 25, 50)]
    [InlineData(20, 10, 64, 20, 10)]
    [InlineData(1000, 1, 10, 10, 1)]
    public void AWholeRequest_FitsTheLongerSide_NeverEnlarging(
        double width,
        double height,
        int max,
        int expectedWidth,
        int expectedHeight
    )
    {
        var info = new SvgDocumentInfo(width, height, null, ["svg"]);

        SvgRasterRequest request = SvgRasterRequest.Whole(info, max);

        Assert.Equal(new SvgRasterRequest(new RectD(0, 0, width, height), expectedWidth, expectedHeight), request);
    }

    [Theory]
    [InlineData(0, 10, 1, 1)]
    [InlineData(10, SvgRasterRequest.MaxSide + 1, 1, 1)]
    [InlineData(10_000, 10_000, 1, 1)]
    [InlineData(10, 10, 0, 1)]
    [InlineData(10, 10, double.PositiveInfinity, 1)]
    [InlineData(10, 10, 1, double.NaN)]
    public void ARequestWithoutAreaOrTooLarge_IsRefused(int width, int height, double regionWidth, double regionHeight)
    {
        var request = new SvgRasterRequest(new RectD(0, 0, regionWidth, regionHeight), width, height);

        Assert.Throws<ArgumentOutOfRangeException>(request.Validate);
    }

    private static SvgDocumentInfo Read(string text) => SvgDocument.Read(Encoding.UTF8.GetBytes(text));
}
