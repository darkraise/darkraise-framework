using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents.Kindle;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Tests.Documents.Kindle;

// Small files that ask for much work or memory. Without the limits these run for minutes, or out of memory.
public sealed class HostileKfxTests
{
    private const int Story = 900,
        Shared = 901,
        Texts = 902;

    [Fact]
    public void A_part_in_itself_is_shown_once()
    {
        byte[] again = List(Enumerable.Repeat(Symbol(Shared), 1000));

        using KindleBook book = Open(List([Symbol(Shared)]), (608, Shared, Struct((159, Symbol(270)), (146, again))));

        Assert.Contains("<body><div /></body>", Page(book));
    }

    [Fact]
    public void Elements_that_stand_too_deep_are_refused()
    {
        byte[] element = Struct((159, Symbol(270)));
        for (int i = 0; i < 1000; i++)
            element = Struct((159, Symbol(270)), (146, List([element])));

        Assert.Throws<MalformedFileException>(() => Open(List([element])));
    }

    [Fact]
    public void A_long_text_that_many_elements_share_is_refused()
    {
        byte[] element = Struct((159, Symbol(269)), (145, Struct((4, Symbol(Texts)), (403, Integer(0)))));

        Assert.Throws<ImageLimitExceededException>(() =>
            Open(List(Enumerable.Repeat(element, 10_000)), (145, Texts, Struct((146, List([Text(new string('a', 100_000))])))))
        );
    }

    [Fact]
    public void Looks_that_overlap_without_end_make_a_document_of_a_bounded_length()
    {
        IEnumerable<byte[]> looks = Enumerable
            .Range(0, 10_000)
            .Select(i => Struct((143, Integer(i)), (144, Integer(9_000)), (756, Text("r"))));

        using KindleBook book = Open(
            List([Struct((159, Symbol(269)), (145, Text(new string('a', 20_000))), (142, List(looks)))])
        );

        Assert.InRange(Page(book).Length, 20_000, 4_000_000);
    }

    private static string Page(KindleBook book) => Encoding.UTF8.GetString(book.ReadResource(book.Sections[0].Path));

    private static KindleBook Open(byte[] elements, params (int Kind, int Name, byte[] Value)[] more)
    {
        (int Kind, int Name, byte[] Value)[] parts =
        [
            (260, 899, Struct((141, List([Struct((159, Symbol(269)), (176, Symbol(Story)))])))),
            (259, Story, Struct((146, elements))),
            .. more,
        ];
        var bodies = new MemoryStream();
        byte[] index = new byte[parts.Length * 24];
        for (int i = 0; i < parts.Length; i++)
        {
            (int kind, int name, byte[] value) = parts[i];
            Span<byte> entry = index.AsSpan(i * 24);
            BinaryPrimitives.WriteInt32LittleEndian(entry, name);
            BinaryPrimitives.WriteInt32LittleEndian(entry[4..], kind);
            BinaryPrimitives.WriteInt64LittleEndian(entry[8..], bodies.Length);
            BinaryPrimitives.WriteInt64LittleEndian(entry[16..], value.Length + 10);
            bodies.Write([.. "ENTY"u8, 1, 0, 10, 0, 0, 0, .. value]);
        }

        byte[] info = Struct((413, Integer(18)), (414, Integer(index.Length)));
        byte[] header = [.. "CONT"u8, 2, 0, .. new byte[12]];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(6), 18 + index.Length + info.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(10), 18 + index.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(14), info.Length);
        return KindleBook.Open(ByteSource.FromMemory((byte[])[.. header, .. index, .. info, .. bodies.ToArray()]));
    }

    private static byte[] Struct(params (int Name, byte[] Value)[] fields) =>
        Tagged(13, [.. fields.SelectMany(field => Number(field.Name).Concat(field.Value))]);

    private static byte[] List(IEnumerable<byte[]> items) => Tagged(11, [.. items.SelectMany(item => item)]);

    private static byte[] Text(string text) => Tagged(8, Encoding.UTF8.GetBytes(text));

    private static byte[] Symbol(int number) => Tagged(7, [(byte)(number >> 8), (byte)number]);

    private static byte[] Integer(int number) => Tagged(2, [(byte)(number >> 16), (byte)(number >> 8), (byte)number]);

    private static byte[] Tagged(int kind, byte[] body) => [(byte)(kind << 4 | 14), .. Number(body.Length), .. body];

    private static byte[] Number(int number) =>
        [(byte)(number >> 21 & 127), (byte)(number >> 14 & 127), (byte)(number >> 7 & 127), (byte)(number & 127 | 128)];
}
