using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Xmp;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class XmpWriterTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";
    private const string Photoshop = "http://ns.adobe.com/photoshop/1.0/";
    private const string XmpNote = "http://ns.adobe.com/xmp/note/";

    // Forms the reader test's packets do not hold: a qualified URI with a language, a qualified structure, nested
    // structures, empty arrays and structures, text needing escapes and an undeclared namespace.
    private const string Edges =
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
        + "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:my=\"urn:example:my/\""
        + " xmlns:q=\"urn:example:q/\">"
        + "<dc:relation xml:lang=\"en\" rdf:parseType=\"Resource\"><rdf:value rdf:resource=\"https://example.com/a?b=1&amp;c=2\"/>"
        + "<q:note>n</q:note></dc:relation>"
        + "<my:outer rdf:parseType=\"Resource\"><my:inner rdf:parseType=\"Resource\"><my:leaf>&lt;x&gt; &amp; \"y\"&#xD;</my:leaf>"
        + "</my:inner><my:empty rdf:parseType=\"Resource\"/></my:outer>"
        + "<my:qualified rdf:parseType=\"Resource\"><rdf:value rdf:parseType=\"Resource\"><my:f>1</my:f></rdf:value>"
        + "<q:note>m</q:note></my:qualified>"
        + "<my:list><rdf:Seq/></my:list>"
        + "<my:spaced>  two  </my:spaced>"
        + "<my:blank></my:blank>"
        + "</rdf:Description></rdf:RDF></x:xmpmeta>";

    public static TheoryData<string> Packets
    {
        get
        {
            var data = new TheoryData<string>(Edges);
            foreach (var packet in XmpReaderTests.Packets)
            {
                data.Add(packet.Data);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Packets))]
    public void Round_trips_the_model(string xml)
    {
        var packet = Read(Encoding.UTF8.GetBytes(xml))!;

        byte[] bytes = packet.ToBytes();

        string text = new UTF8Encoding(false, true).GetString(bytes);
        Assert.Equal((byte)'<', bytes[0]);
        Assert.StartsWith("<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>", text, StringComparison.Ordinal);
        Assert.EndsWith("<?xpacket end=\"w\"?>", text, StringComparison.Ordinal);
        Assert.Single(text.Split("<rdf:Description").Skip(1));
        int after = text.IndexOf("</x:xmpmeta>", StringComparison.Ordinal) + "</x:xmpmeta>".Length;
        string padding = text[after..text.IndexOf("<?xpacket end", StringComparison.Ordinal)];
        Assert.Equal(2_048, padding.Length);
        Assert.True(string.IsNullOrWhiteSpace(padding));

        var again = Read(bytes)!;

        Assert.Equal(Describe(packet), Describe(again));
        Assert.Equal(packet.About, again.About);
        Assert.Equal(Describe(again), Describe(Read(again.ToBytes(padding: 0))!));
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("1title")]
    [InlineData("title/dc:x<y")]
    public void A_path_step_that_is_no_xml_name_is_refused(string path)
    {
        Assert.Throws<ArgumentException>(() => XmpPacket.Empty.Set(Dc, path, XmpProperty.Simple("v")));
    }

    [Fact]
    public void Splits_over_65502()
    {
        var packet = XmpPacket
            .Empty.Set(Dc, "title", XmpProperty.LangAlt("T"))
            .Set(Photoshop, "History", XmpProperty.Simple(new string('h', 150_000)))
            .Set(Photoshop, "Instructions", XmpProperty.Simple(new string('i', 30_000)))
            .Set(
                Dc,
                "subject",
                XmpProperty.Array(XmpPropertyKind.Bag, [.. Enumerable.Range(0, 1_000).Select(i => XmpProperty.Simple($"k{i}"))])
            );
        Assert.InRange(packet.ToBytes().Length, 200_000, 220_000);

        var (main, chunks, guid) = ExtendedXmp.Split(packet);

        Assert.InRange(main.Length, 1, 65_502);
        Assert.True(chunks.Count >= 3);
        byte[] extension = new byte[BinaryPrimitives.ReadUInt32BigEndian(chunks[0].AsSpan(32))];
        foreach (var chunk in chunks)
        {
            Assert.Equal(guid, Encoding.ASCII.GetString(chunk, 0, 32));
            Assert.InRange(chunk.Length - 40, 1, 65_458);
            chunk.AsSpan(40).CopyTo(extension.AsSpan((int)BinaryPrimitives.ReadUInt32BigEndian(chunk.AsSpan(36))));
        }

        Assert.Equal(Convert.ToHexString(Md5(extension)), guid);
        var mainPacket = Read(main)!;
        Assert.Equal(guid, mainPacket.Get(XmpNote, "HasExtendedXMP")!.Value);
        Assert.Equal("T", mainPacket.Get(Dc, "title")!.Items[0].Value);

        var warnings = new List<MetadataWarning>();
        var joined = ExtendedXmp.Join(
            main,
            [.. chunks.Select(c => (ReadOnlyMemory<byte>)c)],
            new MetadataReadOptions(),
            warnings
        );

        Assert.Empty(warnings);
        Assert.NotNull(joined);
        Assert.False(joined.IsIncomplete);
        Assert.Equal(Describe(packet), Describe(joined));
    }

    [Fact]
    public void Small_packet_does_not_split()
    {
        var packet = XmpPacket.Empty.Set(Dc, "title", XmpProperty.LangAlt("T"));

        var (main, chunks, _) = ExtendedXmp.Split(packet);

        Assert.Empty(chunks);
        Assert.Equal(packet.ToBytes(), main);
    }

    [Theory]
    [InlineData("offset")]
    [InlineData("md5")]
    public void Bad_chunk_offset_or_md5_is_incomplete(string fault)
    {
        var packet = XmpPacket
            .Empty.Set(Dc, "title", XmpProperty.LangAlt("T"))
            .Set(Photoshop, "History", XmpProperty.Simple(new string('h', 150_000)));
        var (main, chunks, _) = ExtendedXmp.Split(packet);
        var broken = chunks.Select(c => c.ToArray()).ToList();
        if (fault == "offset")
        {
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(broken[1].AsSpan(36));
            BinaryPrimitives.WriteUInt32BigEndian(broken[1].AsSpan(36), offset + 1);
        }
        else
        {
            broken[1][^1] ^= 0x01;
        }

        var warnings = new List<MetadataWarning>();
        var joined = ExtendedXmp.Join(
            main,
            [.. broken.Select(c => (ReadOnlyMemory<byte>)c)],
            new MetadataReadOptions(),
            warnings
        );

        var warning = Assert.Single(warnings);
        Assert.Equal(MetadataWarningKind.Xmp, warning.Kind);
        Assert.NotNull(joined);
        Assert.True(joined.IsIncomplete);
        Assert.Null(joined.Get(Photoshop, "History"));
        Assert.Equal("T", joined.Get(Dc, "title")!.Items[0].Value);
        Assert.Throws<MalformedFileException>(() =>
            ExtendedXmp.Join(
                main,
                [.. broken.Select(c => (ReadOnlyMemory<byte>)c)],
                new MetadataReadOptions { Strict = true },
                []
            )
        );
    }

    private static XmpPacket? Read(byte[] bytes) => XmpReader.Read(bytes, new MetadataReadOptions(), [], CancellationToken.None);

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The extended XMP GUID is defined as an MD5 digest."
    )]
    private static byte[] Md5(byte[] bytes) => MD5.HashData(bytes);

    // Top-level property order carries no meaning in RDF; a joined packet lists the extension's properties last.
    private static string Describe(XmpPacket packet) =>
        string.Join("\n", packet.Properties.Select(Describe).Order(StringComparer.Ordinal));

    private static string Describe(XmpProperty p) =>
        $"{p.Namespace}|{p.Name}|{p.Kind}|{p.Value}|{p.IsUri}|{p.Language}"
        + $"[{string.Join(",", p.Items.Select(Describe))}]"
        + $"{{{string.Join(",", p.Fields.Select(Describe))}}}"
        + $"({string.Join(",", p.Qualifiers.Select(Describe))})";
}
