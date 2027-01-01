using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Kindle;
using Darkraise.Documents.Kindle.Kf8;
using Darkraise.Documents.Kindle.Mobi;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Tests.IO;

namespace Darkraise.Tests.Documents.Kindle;

// Small files that ask for much work or memory. Without the limits these run for minutes, or out of memory.
public sealed class HostileKindleTests
{
    // A control byte whose first bit says that the tag has a value.
    private static readonly byte[] s_oneTag = [1, 1, 1, 0, 0, 0, 0, 1];

    [Fact]
    public void Broken_page_breaks_are_searched_once()
    {
        string text =
            $"<p>One.</p><{new string(' ', 1_000_000)}<p>Two.</p>{string.Concat(Enumerable.Repeat("<mbp:pagebreak ", 100_000))}";

        using KindleBook book = OpenOld(text);

        Assert.Single(book.Sections);
    }

    [Fact]
    public void Page_breaks_without_text_between_them_are_searched_once()
    {
        using KindleBook book = OpenOld($"<p>One.</p>{string.Concat(Enumerable.Repeat("<mbp:pagebreak/>", 200_000))}<p>Two.</p>");

        Assert.Equal(2, book.Sections.Count);
    }

    [Fact]
    public void An_index_with_too_many_entries_is_refused()
    {
        byte[][] records = [IndexHead(10, s_oneTag), .. Enumerable.Repeat(IndexEntries(30_000, [0, 0]), 10)];

        Assert.Throws<ImageLimitExceededException>(() => new MobiIndex(Database(records), 0, 0, Encoding.UTF8));
    }

    [Fact]
    public void A_long_name_that_many_entries_share_is_refused()
    {
        byte[] name = [0x03, 0x54, 0xE0, .. new byte[60_000]];
        var index = new MobiIndex(
            Database([IndexHead(1, s_oneTag, texts: 1), IndexEntries(1, [0, 0]), name]),
            0,
            0,
            Encoding.UTF8
        );

        Assert.Equal(60_000, index.Text(0)!.Length);
        Assert.Throws<ImageLimitExceededException>(() =>
        {
            for (int i = 0; i < 300; i++)
                index.Text(0);
        });
    }

    [Fact]
    public void Documents_that_share_their_text_are_refused()
    {
        byte[][] records = Records("new-plain.azw3");
        int place = (int)BinaryPrimitives.ReadUInt32BigEndian(records[0].AsSpan(252));
        // No fragments, from the first byte on, a hundred bytes.
        records[place] = IndexHead(1, [1, 1, 1, 0, 6, 2, 2, 0, 0, 0, 0, 1]);
        records[place + 1] = IndexEntries(1000, [0, 3, 0x80, 0x80, 0x80 | 100]);

        Assert.Throws<MalformedFileException>(() =>
            KindleBook.Open(ByteSource.FromMemory(Join(records, Read("new-plain.azw3"))))
        );
    }

    [Fact]
    public void Attributes_that_would_be_repeated_too_often_are_refused()
    {
        XElement source = XElement.Parse(
            $"<div xmlns=\"http://www.w3.org/1999/xhtml\"><font title=\"{new string('a', 60_000)}\">"
                + $"{string.Concat(Enumerable.Repeat("<p>x</p>", 1000))}</font></div>"
        );
        var body = new XElement(source.Name.Namespace + "body");

        Assert.Throws<ImageLimitExceededException>(() => new MobiMarkup(_ => null, _ => null).Fill(body, source));
    }

    [Fact]
    public void A_link_to_a_name_that_is_not_plain_leads_to_it()
    {
        const string Start = "<a filepos=0000000060>Go</a>";
        using KindleBook book = OpenOld($"{Start.PadRight(60)}<p id=\"é&amp;\u0001b\">There.</p>");

        string page = Encoding.UTF8.GetString(book.ReadResource(book.Sections[0].Path));

        Assert.Contains("href=\"part0001.xhtml#é&amp;b\"", page);
        Assert.Contains("<p id=\"é&amp;b\">", page);
    }

    [Fact]
    public void The_opening_can_be_stopped()
    {
        byte[] head = new byte[78],
            first = new byte[16];
        "TEXtREAd"u8.CopyTo(head.AsSpan(60));
        first[1] = 1;
        first[9] = 3;
        byte[] file = Join([first, .. Enumerable.Repeat("Some text.\n"u8.ToArray(), 3)], head);

        // Those of the text are the last three.
        Assert.True(StoppingByteSource.CountStops(file, (source, token) => KindleBook.Open(source, null, token)) > 5);
    }

    [Fact]
    public void Links_that_lead_nowhere_are_taken_out_in_linear_time()
    {
        const int Count = 200_000;
        string many = string.Concat(Enumerable.Repeat("<b/>", Count)),
            text =
                $"<html><head>{many}{string.Concat(Enumerable.Repeat("<meta charset='x'/>", Count))}</head>"
                + $"<body>{many}{string.Concat(Enumerable.Repeat("<link href='x'/><img src='kindle:embed:0001'/>", Count))}</body></html>";
        long start = Stopwatch.GetTimestamp();

        string page = ReadNew(text);

        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(20));
        XElement root = XDocument.Parse(page[page.IndexOf("<html", StringComparison.Ordinal)..]).Root!;
        Assert.Equal(["meta", "title", "b"], root.Elements().First().Elements().Select(one => one.Name.LocalName).Distinct());
        Assert.Equal(2 * Count, root.Descendants().Count(one => one.Name.LocalName == "b"));
        Assert.DoesNotContain(root.Descendants(), one => one.Name.LocalName is "link" or "img");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" xmlns=\"http://www.w3.org/1999/xhtml\"")]
    public void A_page_is_XHTML_whether_it_says_so_or_not(string names) =>
        Assert.Equal(
            "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><meta charset=\"utf-8\" /><title>Mine</title></head>"
                + "<body><a id=\"x\">q</a></body></html>",
            ReadNew($"<html{names}><head><title>Mine</title></head><body><a name=\"x\">q</a></body></html>").Split('\n')[2]
        );

    // The one page of a small file of the new kind.
    private static string ReadNew(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text),
            first = new byte[264];
        "MOBI"u8.CopyTo(first.AsSpan(16));
        first.AsSpan(20).Fill(0xFF);
        BinaryPrimitives.WriteInt32BigEndian(first.AsSpan(20), 248);
        BinaryPrimitives.WriteInt32BigEndian(first.AsSpan(28), 65001);
        BinaryPrimitives.WriteInt32BigEndian(first.AsSpan(128), 0);
        BinaryPrimitives.WriteInt32BigEndian(first.AsSpan(252), 1);
        byte[] length =
        [
            (byte)((bytes.Length >> 21) & 0x7F),
            (byte)((bytes.Length >> 14) & 0x7F),
            (byte)((bytes.Length >> 7) & 0x7F),
            (byte)(bytes.Length & 0x7F | 0x80),
        ];
        PalmDatabase database = Database([
            first,
            IndexHead(1, [1, 1, 1, 0, 6, 2, 2, 0, 0, 0, 0, 1]),
            IndexEntries(1, [0, 3, 0x80, 0x80, .. length]),
        ]);
        var header = new MobiHeader(first);
        var pages = new Kf8Pages(
            bytes,
            database,
            0,
            header,
            new MobiFiles(database, header, new KindleOptions()),
            null,
            "The Book",
            TestContext.Current.CancellationToken
        );
        return Encoding.UTF8.GetString(pages.Read(pages.Sections[0].Path)!);
    }

    private static KindleBook OpenOld(string text)
    {
        byte[][] records = Records("old.mobi");
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int old = BinaryPrimitives.ReadUInt16BigEndian(records[0].AsSpan(8));
        // The text as it is, in one record; the others stay, empty, so that the numbers of the files are still right.
        BinaryPrimitives.WriteUInt16BigEndian(records[0], 1);
        BinaryPrimitives.WriteUInt32BigEndian(records[0].AsSpan(4), (uint)bytes.Length);
        BinaryPrimitives.WriteUInt16BigEndian(records[0].AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32BigEndian(records[0].AsSpan(28), 65001);
        BinaryPrimitives.WriteUInt32BigEndian(records[0].AsSpan(240), 0);
        for (int i = 1; i <= old; i++)
            records[i] = i == 1 ? bytes : [];
        return KindleBook.Open(ByteSource.FromMemory(Join(records, Read("old.mobi"))));
    }

    private static byte[] IndexHead(int records, byte[] table, int texts = 0)
    {
        byte[] record = new byte[192 + 12 + table.Length];
        "INDX"u8.CopyTo(record);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(4), 192);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(24), records);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(52), texts);
        "TAGX"u8.CopyTo(record.AsSpan(192));
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(196), 12 + table.Length);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(200), 1);
        table.CopyTo(record, 204);
        return record;
    }

    // Every place in the list leads to the same entry.
    private static byte[] IndexEntries(int count, byte[] entry)
    {
        int places = 192 + entry.Length;
        byte[] record = new byte[places + 4 + (count * 2)];
        "INDX"u8.CopyTo(record);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(20), places);
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(24), count);
        entry.CopyTo(record, 192);
        "IDXT"u8.CopyTo(record.AsSpan(places));
        for (int i = 0; i < count; i++)
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(places + 4 + (i * 2)), 192);
        return record;
    }

    private static PalmDatabase Database(byte[][] records) => new(ByteSource.FromMemory(Join(records, new byte[78])));

    private static byte[] Join(byte[][] records, byte[] head)
    {
        var file = new MemoryStream();
        file.Write(head.AsSpan(0, 76));
        Span<byte> number = stackalloc byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(number, (ushort)records.Length);
        file.Write(number[..2]);
        int at = 78 + (records.Length * 8);
        foreach (byte[] record in records)
        {
            BinaryPrimitives.WriteInt32BigEndian(number, at);
            file.Write(number);
            at += record.Length;
        }

        foreach (byte[] record in records)
            file.Write(record);
        return file.ToArray();
    }

    private static byte[][] Records(string name)
    {
        var database = new PalmDatabase(ByteSource.FromMemory(Read(name)));
        return [.. Enumerable.Range(0, database.Count).Select(database.Record)];
    }

    private static byte[] Read(string name) =>
        File.ReadAllBytes(RepositoryFiles.Path($"tests/assets/verification/fuzz/kindle-read/seeds/{name}"));
}
