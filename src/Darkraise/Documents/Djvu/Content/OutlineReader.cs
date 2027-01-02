using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents.Djvu.Coding;

namespace Darkraise.Documents.Djvu.Content;

/// <summary>Reads the contents of a document (NAVM).</summary>
internal static class OutlineReader
{
    private const int MaxDepth = 64;
    private const int MaxBytes = 1 << 24;

    internal static IReadOnlyList<DjvuOutlineItem> Read(DjvuDocument document, CancellationToken cancellationToken)
    {
        if (document.File.Contents is not { } part)
            return [];
        byte[] data = BzzDecoder.Decode(
            part.Read(),
            Math.Min(MaxBytes, document.File.Options.MaxPartBytes),
            cancellationToken: cancellationToken
        );
        if (data.Length < 2)
            return [];
        int left = BinaryPrimitives.ReadUInt16BigEndian(data),
            at = 2;
        var items = new List<DjvuOutlineItem>();
        while (left > 0)
            items.Add(ReadItem(0));
        return items;

        DjvuOutlineItem ReadItem(int depth)
        {
            if (depth == MaxDepth || at >= data.Length)
                throw DjvuFile.Damaged("its contents end too early");
            left--;
            int count = data[at++];
            string title = ReadText(),
                target = ReadText();
            var children = new List<DjvuOutlineItem>();
            for (; count > 0 && left > 0; count--)
                children.Add(ReadItem(depth + 1));
            return new DjvuOutlineItem(title, target, document.FindPage(target, null), children);
        }

        string ReadText()
        {
            if (data.Length - at < 3)
                throw DjvuFile.Damaged("its contents end too early");
            int length = (data[at] << 16) | (data[at + 1] << 8) | data[at + 2];
            at += 3;
            if (length > data.Length - at)
                throw DjvuFile.Damaged("its contents end too early");
            at += length;
            return Encoding.UTF8.GetString(data, at - length, length);
        }
    }
}
