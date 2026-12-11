using System.Text;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Xmp;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class XmpReaderTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";
    private const string Xmp = "http://ns.adobe.com/xap/1.0/";
    private const string Rights = "http://ns.adobe.com/xap/1.0/rights/";
    private const string Iptc = "http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/";
    private const string Idq = "http://ns.adobe.com/xmp/Identifier/qual/1.0/";

    private const string Head =
        "<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>"
        + "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">"
        + "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">";

    private const string Tail = "</rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";

    private const string Ns =
        " xmlns:dc=\""
        + Dc
        + "\" xmlns:xmp=\""
        + Xmp
        + "\" xmlns:xmpRights=\""
        + Rights
        + "\" xmlns:Iptc4xmpCore=\""
        + Iptc
        + "\" xmlns:xmpidq=\""
        + Idq
        + "\"";

    internal const string EveryForm =
        Head
        + "<rdf:Description rdf:about=\"uuid:abc\""
        + Ns
        + " xmp:Rating=\"4\" xmp:CreatorTool=\"Tool\">"
        + "<xmp:CreateDate>2024-05-01T10:00:00</xmp:CreateDate>"
        + "<dc:creator><rdf:Seq><rdf:li>Ann</rdf:li><rdf:li>Bob</rdf:li></rdf:Seq></dc:creator>"
        + "<dc:subject><rdf:Bag><rdf:li>a</rdf:li><rdf:li>b</rdf:li></rdf:Bag></dc:subject>"
        + "<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">Hello</rdf:li>"
        + "<rdf:li xml:lang=\"fr-FR\">Bonjour</rdf:li></rdf:Alt></dc:title>"
        + "<Iptc4xmpCore:CreatorContactInfo rdf:parseType=\"Resource\">"
        + "<Iptc4xmpCore:CiAdrCity>Paris</Iptc4xmpCore:CiAdrCity></Iptc4xmpCore:CreatorContactInfo>"
        + "<dc:source rdf:parseType=\"Resource\"><rdf:value>Scan 12</rdf:value>"
        + "<xmpidq:Scheme>ISBN</xmpidq:Scheme></dc:source>"
        + "</rdf:Description>"
        + "<rdf:Description rdf:about=\"uuid:abc\""
        + Ns
        + ">"
        + "<xmpRights:WebStatement rdf:resource=\"https://example.com/rights\"/>"
        + "</rdf:Description>"
        + Tail;

    internal const string Rated = Head + "<rdf:Description rdf:about=\"\"" + Ns + " xmp:Rating=\"2\"/>" + Tail;

    // x:xmpmeta, rdf:RDF and rdf:Description plus eight properties: eleven elements.
    internal const string ElevenElements =
        Head
        + "<rdf:Description rdf:about=\"\""
        + Ns
        + "><dc:p0>v</dc:p0><dc:p1>v</dc:p1><dc:p2>v</dc:p2><dc:p3>v</dc:p3>"
        + "<dc:p4>v</dc:p4><dc:p5>v</dc:p5><dc:p6>v</dc:p6><dc:p7>v</dc:p7></rdf:Description>"
        + Tail;

    public static TheoryData<string> Packets => new() { EveryForm, Rated, ElevenElements };

    [Fact]
    public void Reads_every_supported_form()
    {
        string xml = EveryForm;
        var warnings = new List<MetadataWarning>();

        var packet = Read(xml, new MetadataReadOptions(), warnings);

        Assert.NotNull(packet);
        Assert.Empty(warnings);
        Assert.False(packet.IsIncomplete);
        Assert.Equal("uuid:abc", packet.About);
        Assert.Equal("dc", packet.Namespaces[Dc]);

        var rating = packet.Get(Xmp, "Rating")!;
        Assert.Equal((XmpPropertyKind.Simple, "4", Xmp, "Rating"), (rating.Kind, rating.Value, rating.Namespace, rating.Name));
        Assert.Equal("Tool", packet.Get(Xmp, "CreatorTool")!.Value);
        Assert.Equal("2024-05-01T10:00:00", packet.Get(Xmp, "CreateDate")!.Value);

        var creator = packet.Get(Dc, "creator")!;
        Assert.Equal(XmpPropertyKind.Seq, creator.Kind);
        Assert.Equal(["Ann", "Bob"], creator.Items.Select(i => i.Value));

        var subject = packet.Get(Dc, "subject")!;
        Assert.Equal(XmpPropertyKind.Bag, subject.Kind);
        Assert.Equal(["a", "b"], subject.Items.Select(i => i.Value));

        var title = packet.Get(Dc, "title")!;
        Assert.Equal(XmpPropertyKind.Alt, title.Kind);
        Assert.Equal([("x-default", "Hello"), ("fr-FR", "Bonjour")], title.Items.Select(i => (i.Language, i.Value)));

        var contact = packet.Get(Iptc, "CreatorContactInfo")!;
        Assert.Equal(XmpPropertyKind.Struct, contact.Kind);
        Assert.Equal("Paris", packet.Get(Iptc, "CreatorContactInfo/Iptc4xmpCore:CiAdrCity")!.Value);

        var source = packet.Get(Dc, "source")!;
        Assert.Equal((XmpPropertyKind.Simple, "Scan 12"), (source.Kind, source.Value));
        var scheme = Assert.Single(source.Qualifiers);
        Assert.Equal((Idq, "Scheme", "ISBN"), (scheme.Namespace, scheme.Name, scheme.Value));

        var statement = packet.Get(Rights, "WebStatement")!;
        Assert.Equal(("https://example.com/rights", true), (statement.Value, statement.IsUri));
        Assert.False(rating.IsUri);
        Assert.Null(packet.Get(Dc, "description"));
    }

    [Theory]
    [InlineData(
        "<rdf:Description rdf:about=\"\""
            + Ns
            + "><dc:description rdf:parseType=\"Literal\"><b>x</b></dc:description></rdf:Description>"
    )]
    [InlineData(
        "<rdf:Description rdf:about=\"\""
            + Ns
            + "><xmp:Rating rdf:datatype=\"http://www.w3.org/2001/XMLSchema#integer\">3</xmp:Rating></rdf:Description>"
    )]
    [InlineData("<rdf:Description rdf:nodeID=\"n1\"" + Ns + "><xmp:Rating>3</xmp:Rating></rdf:Description>")]
    [InlineData("<rdf:Description rdf:about=\"\"" + Ns + "><xmp:Rating rdf:ID=\"r1\">3</xmp:Rating></rdf:Description>")]
    [InlineData("<rdf:Description rdf:about=\"\" rdf:bagID=\"b1\"" + Ns + "><xmp:Rating>3</xmp:Rating></rdf:Description>")]
    [InlineData("<rdf:Description rdf:aboutEach=\"#bag\"" + Ns + "><xmp:Rating>3</xmp:Rating></rdf:Description>")]
    public void Unsupported_forms_mark_unparsed_for_edits(string description)
    {
        string xml = Head + description + Tail;
        var warnings = new List<MetadataWarning>();

        var packet = Read(xml, new MetadataReadOptions(), warnings);

        Assert.Null(packet);
        var warning = Assert.Single(warnings);
        Assert.Equal((MetadataWarningKind.Xmp, nameof(MalformedFileException)), (warning.Kind, warning.ExceptionType));
        Assert.Throws<MalformedFileException>(() => Read(xml, new MetadataReadOptions { Strict = true }, []));
    }

    [Fact]
    public void Dtd_is_refused()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmp-dtd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string secret = Path.Combine(directory, "secret.txt");
            File.WriteAllText(secret, "LEAK");
            string xml =
                "<?xml version=\"1.0\"?><!DOCTYPE x:xmpmeta [<!ENTITY ext SYSTEM \""
                + new Uri(secret).AbsoluteUri
                + "\">]>"
                + "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + "<rdf:Description rdf:about=\"\""
                + Ns
                + "><dc:title><rdf:Alt>"
                + "<rdf:li xml:lang=\"x-default\">&ext;</rdf:li></rdf:Alt></dc:title></rdf:Description>"
                + Tail;

            var strict = Assert.Throws<MalformedFileException>(() => Read(xml, new MetadataReadOptions { Strict = true }, []));
            Assert.DoesNotContain("LEAK", strict.ToString(), StringComparison.Ordinal);

            var warnings = new List<MetadataWarning>();
            Assert.Null(Read(xml, new MetadataReadOptions(), warnings));
            var warning = Assert.Single(warnings);
            Assert.Equal(MetadataWarningKind.Xmp, warning.Kind);
            Assert.DoesNotContain("LEAK", warning.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Set_and_remove_return_new_packets()
    {
        string xml = Rated;
        var source = Read(xml, new MetadataReadOptions(), [])!;

        var titled = source.Set(Dc, "title", XmpProperty.LangAlt("T"));

        var title = titled.Get(Dc, "title")!;
        Assert.Equal((XmpPropertyKind.Alt, Dc, "title"), (title.Kind, title.Namespace, title.Name));
        var item = Assert.Single(title.Items);
        Assert.Equal(("x-default", "T"), (item.Language, item.Value));
        Assert.Equal("2", titled.Get(Xmp, "Rating")!.Value);
        Assert.Null(source.Get(Dc, "title"));

        var unrated = titled.Remove(Xmp, "Rating");

        Assert.Null(unrated.Get(Xmp, "Rating"));
        Assert.NotNull(unrated.Get(Dc, "title"));
        Assert.Equal("2", titled.Get(Xmp, "Rating")!.Value);

        var city = unrated.Set(Iptc, "CreatorContactInfo/Iptc4xmpCore:CiAdrCity", XmpProperty.Simple("Oslo"));
        Assert.Equal(XmpPropertyKind.Struct, city.Get(Iptc, "CreatorContactInfo")!.Kind);
        Assert.Equal("Oslo", city.Get(Iptc, "CreatorContactInfo/Iptc4xmpCore:CiAdrCity")!.Value);
        Assert.Null(unrated.Get(Iptc, "CreatorContactInfo"));
    }

    [Fact]
    public void Element_cap()
    {
        string xml = ElevenElements;
        var limits = new MetadataLimits { MaxXmpElements = 10 };
        var warnings = new List<MetadataWarning>();

        Assert.Null(Read(xml, new MetadataReadOptions { Limits = limits }, warnings));
        var warning = Assert.Single(warnings);
        Assert.Equal((MetadataWarningKind.Xmp, nameof(ImageLimitExceededException)), (warning.Kind, warning.ExceptionType));
        Assert.Throws<ImageLimitExceededException>(() =>
            Read(xml, new MetadataReadOptions { Limits = limits, Strict = true }, [])
        );

        Assert.NotNull(Read(xml, new MetadataReadOptions { Limits = limits with { MaxXmpElements = 11 } }, []));
    }

    // Property attributes count against the same cap as elements, each on its own count.
    [Fact]
    public void Attribute_cap()
    {
        string attributes = string.Concat(Enumerable.Range(0, 11).Select(i => $" dc:p{i}=\"v\""));
        string xml = Head + "<rdf:Description" + Ns + attributes + "/>" + Tail;
        var limits = new MetadataLimits { MaxXmpElements = 10 };

        Assert.Throws<ImageLimitExceededException>(() =>
            Read(xml, new MetadataReadOptions { Limits = limits, Strict = true }, [])
        );
        Assert.Equal(
            11,
            Read(xml, new MetadataReadOptions { Limits = limits with { MaxXmpElements = 11 } }, [])!.Properties.Count
        );
    }

    [Fact]
    public void Depth_cap()
    {
        string xml =
            Head
            + "<rdf:Description rdf:about=\"\""
            + Ns
            + "><dc:creator><rdf:Seq><rdf:li>a</rdf:li></rdf:Seq></dc:creator>"
            + "</rdf:Description>"
            + Tail;

        Assert.Throws<ImageLimitExceededException>(() =>
            Read(
                xml,
                new MetadataReadOptions
                {
                    Limits = new MetadataLimits { MaxXmpDepth = 5 },
                    Strict = true,
                },
                []
            )
        );
        Assert.NotNull(Read(xml, new MetadataReadOptions { Limits = new MetadataLimits { MaxXmpDepth = 6 } }, []));
    }

    private static XmpPacket? Read(string xml, MetadataReadOptions options, List<MetadataWarning> warnings) =>
        XmpReader.Read(Encoding.UTF8.GetBytes(xml), options, warnings, CancellationToken.None);
}
