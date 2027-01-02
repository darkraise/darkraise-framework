using System.Buffers.Binary;
using System.Text;
using Darkraise.Pdf;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Objects;
using Darkraise.Tests.Fonts;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.GlyphBuilder;

namespace Darkraise.Tests.Pdf;

public sealed class PdfFontTests
{
    [Fact]
    public void A_map_of_codes_has_codes_of_several_lengths()
    {
        CMap map = ReadMap(
            "2 begincodespacerange <00> <7F> <8000> <FFFF> endcodespacerange "
                + "2 begincidrange <20> <7E> 1 <8140> <8150> 200 endcidrange 1 begincidchar <9000> 900 endcidchar"
        );

        int at = 0;
        byte[] text = [0x21, 0x81, 0x42, 0x90, 0x00];
        Assert.Equal(
            [0x21u, 0x8142u, 0x9000u],
            [map.ReadCode(text, ref at), map.ReadCode(text, ref at), map.ReadCode(text, ref at)]
        );
        Assert.Equal(text.Length, at);
        Assert.Equal([2, 202, 900, 0], new uint[] { 0x21, 0x8142, 0x9000, 0x9001 }.Select(map.GetCid));
        Assert.False(map.IsVertical);
    }

    [Theory]
    [InlineData("<00> <FF> <8100> <9F00>", 0x8142u)]
    [InlineData("<8100> <9F00> <00> <FF>", 0x81u)]
    [InlineData("<00> <7F> <C1000000> <C2000000>", 0u)]
    public void The_last_range_that_has_the_first_byte_decides(string ranges, uint expected)
    {
        CMap map = ReadMap($"2 begincodespacerange {ranges} endcodespacerange");

        int at = 0;
        Assert.Equal(expected, map.ReadCode([0x81, 0x42], ref at));
    }

    [Theory]
    [InlineData("Identity-H", 0x1234u, 0x1234, false)]
    [InlineData("Identity-V", 0x1234u, 0x1234, true)]
    [InlineData("UniJIS-UTF16-H", 0x3042u, 843, false)]
    [InlineData("90ms-RKSJ-H", 0x82A0u, 843, false)]
    [InlineData("GBK-EUC-H", 0xB0A1u, 940, false)]
    // The vertical map falls back on the horizontal one.
    [InlineData("UniJIS-UTF16-V", 0x3042u, 843, true)]
    public void Adobes_maps_are_known(string name, uint code, int cid, bool isVertical)
    {
        CMap map = CMap.Find(name);

        Assert.Equal(cid, map.GetCid(code));
        Assert.Equal(isVertical, map.IsVertical);
    }

    [Fact]
    public void A_map_to_characters_has_ranges_lists_and_single_codes()
    {
        ToUnicodeMap map = Read(
            "1 beginbfchar <01> <0041> endbfchar 2 beginbfrange <02> <04> <0061> <05> <06> [<0078> <00790079>] endbfrange",
            ToUnicodeMap.Read
        );

        Assert.Equal(["A", "a", "b", "c", "x", "yy", ""], Enumerable.Range(1, 7).Select(code => map.Find((uint)code)));
    }

    [Theory]
    [InlineData("A", "A")]
    [InlineData("eacute", "\u00E9")]
    [InlineData("uni05D0", "\u05D0")]
    [InlineData("u1F600", "\U0001F600")]
    [InlineData("f_i.alt", "fi")]
    [InlineData("nothing at all", "")]
    public void Glyph_names_give_characters(string name, string expected) => Assert.Equal(expected, FontEncodings.GetText(name));

    [Theory]
    [InlineData("Helvetica", "Helvetica")]
    [InlineData("ArialMT", "Helvetica")]
    [InlineData("Arial,Bold", "Helvetica-Bold")]
    [InlineData("TimesNewRomanPS-BoldItalicMT", "Times-BoldItalic")]
    [InlineData("CourierNew", "Courier")]
    public void Fonts_every_program_has_are_known_by_their_other_names(string name, string expected)
    {
        StandardFont? font = StandardFonts.Find(name);

        Assert.NotNull(font);
        Assert.Equal(expected, StandardFonts.GetName(font.Value));
        Assert.True(StandardFonts.Get(font.Value).GetWidth('A') >= 0);
    }

    [Fact]
    public void A_font_whose_glyph_places_run_backwards_is_repaired()
    {
        byte[] font = new SfntBuilder().Glyphs([], Square(10), Square(20)).Build();
        Span<byte> places = FindTable(font, "loca");
        bool isLong = FindTable(font, "head")[51] == 1;
        int end = places.Length - (isLong ? 4 : 2);
        places[end..].Clear();

        byte[]? repaired = FontRepair.Repair(font);

        Assert.NotNull(repaired);
        FontInstance read = FontFile.Read(repaired).Faces[0].DefaultInstance;
        Assert.Equal(3, read.Face.GlyphCount);
        Assert.True(
            FontProgram.Load(repaired, new PdfWork(1 << 20, "fonts"), CancellationToken.None)?.GetBox(1, default) is not null
        );
    }

    [Fact]
    public void Glyphs_that_lie_in_any_order_all_stay()
    {
        const int Count = 40;
        byte[] font = new SfntBuilder()
            .Glyphs([
                [],
                .. Enumerable.Range(1, Count).Select(size => Square(10 * size)),
            ])
            .Build();
        Span<byte> places = FindTable(font, "loca");
        int size = FindTable(font, "head")[51] == 1 ? 4 : 2;
        // The first glyph of the table, the last, the second, the last but one, and so on.
        byte[] ordered = places.ToArray();
        for (int i = 1; i <= Count; i++)
            ordered.AsSpan((i % 2 == 1 ? (i + 1) / 2 : Count + 1 - (i / 2)) * size, size).CopyTo(places[(i * size)..]);

        FontProgram read = FontProgram.Load(FontRepair.Repair(font)!, new PdfWork(1 << 20, "fonts"), CancellationToken.None)!;

        for (int i = 1; i <= Count; i++)
            Assert.True(read.GetBox(i, default) is { Right: > 0 }, $"glyph {i}");
    }

    [Fact]
    public void A_font_that_is_cut_off_keeps_the_glyphs_it_has()
    {
        byte[] font = new SfntBuilder().Glyphs([], Square(10), Square(20)).Set("zzzz", new byte[64]).Build();

        Assert.NotNull(FontRepair.Repair(font.AsSpan(0, font.Length - 32)));
        Assert.Null(FontRepair.Repair(font.AsSpan(0, 40)));
        Assert.Null(FontRepair.Repair("no font at all"u8));
    }

    private static byte[] Square(int size) => Simple([3], (0, 0, true), (0, size, true), (size, size, true), (size, 0, true));

    private static Span<byte> FindTable(byte[] font, string tag)
    {
        for (int record = 12; ; record += 16)
        {
            if (Encoding.ASCII.GetString(font, record, 4) == tag)
            {
                return font.AsSpan(
                    BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(record + 8)),
                    BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(record + 12))
                );
            }
        }
    }

    private static CMap ReadMap(string text) => Read(text, CMap.Read);

    [Fact]
    public void What_stops_one_reader_of_a_font_does_not_stop_another()
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Show("", null, PdfFiles.Stream("", "font")));
        var data = (PdfStream)document.File.Load(5);
        FontProgram program = StandardFonts.Get(0);
        FontProgram? found = null;
        var other = new Thread(() => found = document.File.Fonts.GetProgram(data, _ => program, CancellationToken.None));

        Assert.Throws<OperationCanceledException>(() => document.File.Fonts.GetProgram(data, Stop, CancellationToken.None));

        Assert.True(other.Join(TimeSpan.FromSeconds(30)));
        Assert.Same(program, found);

        FontProgram Stop(PdfStream stream)
        {
            other.Start();
            SpinWait.SpinUntil(() => other.ThreadState.HasFlag(ThreadState.WaitSleepJoin), TimeSpan.FromSeconds(30));
            throw new OperationCanceledException();
        }
    }

    private static T Read<T>(string text, Func<ReadOnlyMemory<byte>, PdfFile, PdfWork, T> read)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create());
        return read(Encoding.Latin1.GetBytes(text), document.File, new PdfWork(1 << 20, "maps"));
    }
}
