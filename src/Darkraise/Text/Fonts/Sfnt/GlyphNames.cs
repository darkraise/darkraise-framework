// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/post.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Sfnt;

// The glyph names of a post table, kept as offsets and decoded when asked for. Versions 1, 2 and 2.5 hold names; 3 and
// 4 hold none this module reads.
internal sealed class GlyphNames
{
    private const uint Version1 = 0x00010000;
    private const uint Version2 = 0x00020000;
    private const uint Version25 = 0x00025000;
    private const int Entries = PostTable.HeaderBytes + 2;
    private const int EntriesPerTokenCheck = 1_024;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly uint _version;
    private readonly int _count;
    private readonly int[] _strings;

    private GlyphNames(ReadOnlyMemory<byte> data, uint version, int count, int[] strings)
    {
        _data = data;
        _version = version;
        _count = count;
        _strings = strings;
    }

    public static GlyphNames Parse(ReadOnlyMemory<byte> data, LoadContext context)
    {
        var reader = new FontReader(data.Span, "post table");
        uint version = reader.ReadUInt32();
        if (version is not (Version2 or Version25))
        {
            return new GlyphNames(data, version, 0, []);
        }

        reader.Skip(PostTable.HeaderBytes - 4);
        int count = reader.ReadUInt16();
        int entryBytes = version == Version2 ? 2 : 1;
        if (reader.Remaining / entryBytes < count)
        {
            throw new MalformedFileException(
                $"The post table declares {count} glyphs and holds {reader.Remaining / entryBytes}."
            );
        }

        context.Charge((long)entryBytes * count, "post table");
        int last = -1;
        for (int glyph = 0; glyph < count; glyph++)
        {
            CheckToken(glyph, context);
            int index = version == Version2 ? Index(data.Span, glyph) : OffsetIndex(data.Span, glyph);
            if (version == Version25 && (index < 0 || index >= MacintoshGlyphNames.All.Length))
            {
                throw new MalformedFileException($"The post table gives glyph {glyph} the standard name {index}.");
            }

            last = Math.Max(last, index);
        }

        int strings = Math.Max(0, last + 1 - MacintoshGlyphNames.All.Length);
        return new GlyphNames(data, version, count, FindStrings(data.Span, Entries + (entryBytes * count), strings, context));
    }

    // Null when the table gives the glyph no name.
    public string? GetName(int glyphId)
    {
        ReadOnlySpan<byte> data = _data.Span;
        int index = _version switch
        {
            Version1 => glyphId,
            Version2 when glyphId < _count => Index(data, glyphId),
            Version25 when glyphId < _count => OffsetIndex(data, glyphId),
            _ => -1,
        };
        if (index < 0)
        {
            return null;
        }

        if (index < MacintoshGlyphNames.All.Length)
        {
            return MacintoshGlyphNames.All[index];
        }

        index -= MacintoshGlyphNames.All.Length;
        if (index >= _strings.Length)
        {
            return null;
        }

        int start = _strings[index];
        return data[start] == 0 ? null : Encoding.Latin1.GetString(data.Slice(start + 1, data[start]));
    }

    // Where each string starts, at its length byte. Only as many are sought as the glyphs ask for, so a table padded with
    // empty strings costs no more.
    private static int[] FindStrings(ReadOnlySpan<byte> data, int position, int count, LoadContext context)
    {
        context.Charge((long)sizeof(int) * count, "post table");
        int[] strings = AllocationHook.Allocate<int>(count);
        for (int i = 0; i < strings.Length; i++)
        {
            CheckToken(i, context);
            if (position >= data.Length || data[position] >= data.Length - position)
            {
                throw new MalformedFileException($"The post table names glyphs after {count} strings and holds {i}.");
            }

            strings[i] = position;
            position += 1 + data[position];
        }

        return strings;
    }

    private static int Index(ReadOnlySpan<byte> data, int glyph) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[(Entries + (2 * glyph))..]);

    private static int OffsetIndex(ReadOnlySpan<byte> data, int glyph) => glyph + (sbyte)data[Entries + glyph];

    private static void CheckToken(int step, LoadContext context)
    {
        if (step % EntriesPerTokenCheck == 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
        }
    }
}
