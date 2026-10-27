namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class AtlasXmlTests
{
    private const string OneLine =
        "<Atlas><Texture filename=\"a.tex\" /><Elements><Element name=\"x.tex\" u1=\"0.1\" u2=\"0.2\" v1=\"0.3\" v2=\"0.4\" /><Element name=\"y.tex\" u1=\"0.5\" u2=\"0.6\" v1=\"0.7\" v2=\"0.8\" variant=\"2\" /></Elements><StraightAlpha /></Atlas>";
    private const string MultiLine =
        "﻿<?xml version=\"1.0\"?>\r\n<Atlas>\r\n\t<Texture filename=\"a.tex\"/>\r\n\t<Elements>\r\n\t\t<Element name=\"x.tex\" v2=\"0.4\" v1=\"0.3\" u1=\"0.1\" u2=\"0.2\"/>\r\n\t\t<Element name=\"y.tex\" u1=\"0.5\" u2=\"0.6\" v1=\"0.7\" v2=\"0.8\"/>\r\n\t</Elements>\r\n</Atlas>\r\n";

    private static byte[] Bytes(string s) =>
        s.StartsWith('﻿') ? [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(s[1..])] : Encoding.UTF8.GetBytes(s);

    [Theory]
    [InlineData(OneLine)]
    [InlineData(MultiLine)]
    public void UneditedFile_RoundTripsByteIdentical(string text)
    {
        var atlas = AtlasXml.Parse(Bytes(text));
        Assert.Equal(2, atlas.Count);
        Assert.Equal("a.tex", atlas.TextureFilename);
        Assert.Equal(new AtlasUv(0.1, 0.2, 0.3, 0.4), atlas.UvAt(0));
        Assert.Equal(Bytes(text), atlas.ToBytes());
    }

    [Fact]
    public void Set_ChangesOnlyThatElementsValues()
    {
        var atlas = AtlasXml.Parse(Bytes(OneLine));
        atlas.Set(1, new AtlasUv(0.25, 0.5, 0.75, 1));
        Assert.Equal(
            OneLine.Replace(
                "u1=\"0.5\" u2=\"0.6\" v1=\"0.7\" v2=\"0.8\"",
                "u1=\"0.25\" u2=\"0.5\" v1=\"0.75\" v2=\"1\"",
                StringComparison.Ordinal
            ),
            Encoding.UTF8.GetString(atlas.ToBytes())
        );
    }

    [Fact]
    public void AddRemoveRename_KeepTheFilesLayout()
    {
        var atlas = AtlasXml.Parse(Bytes(MultiLine));
        atlas.Remove(0);
        atlas.Rename(0, "a&b.tex");
        atlas.Add("z.tex", new AtlasUv(0, 1, 0, 1));
        string text = Encoding.UTF8.GetString(atlas.ToBytes()[3..]);
        Assert.Equal(
            MultiLine[1..]
                .Replace(
                    "\r\n\t\t<Element name=\"x.tex\" v2=\"0.4\" v1=\"0.3\" u1=\"0.1\" u2=\"0.2\"/>",
                    "",
                    StringComparison.Ordinal
                )
                .Replace("name=\"y.tex\"", "name=\"a&amp;b.tex\"", StringComparison.Ordinal)
                .Replace(
                    "v2=\"0.8\"/>",
                    "v2=\"0.8\"/>\r\n\t\t<Element name=\"z.tex\" u1=\"0\" u2=\"1\" v1=\"0\" v2=\"1\" />",
                    StringComparison.Ordinal
                ),
            text
        );
        Assert.Equal("a&b.tex", atlas.NameAt(0));
    }

    [Fact]
    public void DuplicatesAreReported_MalformedIsRejected()
    {
        Assert.Single(AtlasXml.Parse(Bytes(OneLine.Replace("y.tex", "x.tex", StringComparison.Ordinal))).Diagnostics);
        Assert.Throws<DstFormatException>(() => AtlasXml.Parse(Bytes("<Atlas><Elements>")));
        Assert.Throws<DstFormatException>(() => AtlasXml.Parse(Bytes("<Other />")));
    }

    [Fact]
    public void Create_ThenParse_RoundTrips()
    {
        byte[] bytes = AtlasXml.Create("p.tex", [("q.tex", new AtlasUv(0.125, 0.25, 0.5, 0.75))]);
        Assert.StartsWith(
            "<Atlas><Texture filename=\"p.tex\" /><Elements><Element name=\"q.tex\" u1=\"0.125\"",
            Encoding.UTF8.GetString(bytes),
            StringComparison.Ordinal
        );
        Assert.Equal(new AtlasUv(0.125, 0.25, 0.5, 0.75), AtlasXml.Parse(bytes).UvAt(0));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.0)]
    public void Region_UvRoundTrip_AndInsetDetection(double inset)
    {
        AtlasRect[] rects = [new(0, 0, 64, 32), new(68, 4, 13, 7), new(200, 100, 56, 156)];
        var uvs = rects.Select(r => AtlasRegion.ToUv(r, 512, 256, inset)).ToArray();
        Assert.Equal(inset, AtlasRegion.DetectInset(uvs, 512, 256));
        for (int i = 0; i < rects.Length; i++)
            Assert.Equal(rects[i], AtlasRegion.FromUv(uvs[i], 512, 256, inset));
    }
}
