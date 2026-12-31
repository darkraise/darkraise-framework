// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/cmaps/fpdf_cmaps.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.IO.Compression;
using System.Text;

namespace Darkraise.Pdf.Fonts;

/// <summary>The sets of characters that Adobe numbered for the fonts of East Asia.</summary>
internal enum CharacterSet
{
    None,
    GB1,
    CNS1,
    Japan1,
    Korea1,
}

/// <summary>What is known of a character set: the character of each CID, and the CMaps that lead to them.</summary>
internal sealed class CharacterCollection
{
    private static readonly Lazy<CharacterCollection>[] Known =
    [
        .. Enum.GetValues<CharacterSet>()
            .Where(set => set != CharacterSet.None)
            .Select(set => new Lazy<CharacterCollection>(() => Load(set))),
    ];

    private readonly char[] _characters;
    private readonly Dictionary<string, PackedCMap> _maps = [];

    private CharacterCollection(char[] characters) => _characters = characters;

    internal static CharacterCollection? Get(CharacterSet set) => set == CharacterSet.None ? null : Known[(int)set - 1].Value;

    /// <summary>The set that a font's <c>Ordering</c> names.</summary>
    internal static CharacterSet FromOrdering(string? ordering) =>
        ordering switch
        {
            "GB1" => CharacterSet.GB1,
            "CNS1" => CharacterSet.CNS1,
            "Japan1" => CharacterSet.Japan1,
            "Korea1" => CharacterSet.Korea1,
            _ => CharacterSet.None,
        };

    /// <summary>The character of a CID, or U+0000.</summary>
    internal char GetCharacter(int cid) => (uint)cid < (uint)_characters.Length ? _characters[cid] : '\0';

    internal PackedCMap? FindMap(string name) => _maps.GetValueOrDefault(name);

    private static CharacterCollection Load(CharacterSet set)
    {
        using Stream resource = typeof(CharacterCollection).Assembly.GetManifestResourceStream($"Darkraise.Pdf.Fonts.{set}.bin")!;
        using var reader = new BinaryReader(new ZLibStream(resource, CompressionMode.Decompress));
        var characters = Array.ConvertAll(ReadColumns(reader, reader.ReadUInt16(), 1), value => (char)value);
        var collection = new CharacterCollection(characters);
        var maps = new List<PackedCMap>();
        for (int count = reader.ReadByte(); count > 0; count--)
        {
            string name = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
            int size = reader.ReadByte(),
                next = reader.ReadSByte(),
                words = reader.ReadUInt16(),
                pairs = reader.ReadUInt16();
            // One that adds to another comes after it.
            var map = new PackedCMap(
                size,
                ReadColumns(reader, words, size),
                ReadColumns(reader, pairs, 4),
                next == 0 ? null : maps[maps.Count + next]
            );
            maps.Add(map);
            collection._maps.Add(name, map);
        }

        return collection;
    }

    // Written by tools/pdf/fonts_generate.py: a column after the other, each as differences, low bytes first.
    private static ushort[] ReadColumns(BinaryReader reader, int count, int size)
    {
        var values = new ushort[count * size];
        byte[] part = new byte[count * 2];
        for (int column = 0; column < size; column++)
        {
            reader.BaseStream.ReadExactly(part);
            ushort last = 0;
            for (int i = 0; i < count; i++)
            {
                last += (ushort)(part[i] | (part[count + i] << 8));
                values[(i * size) + column] = last;
            }
        }

        return values;
    }
}

/// <summary>A CMap in sorted tables.</summary>
/// <param name="size">2 for entries of a code and its CID, 3 for a first and a last code and the first one's CID.</param>
/// <param name="words">The entries for codes of up to two bytes.</param>
/// <param name="pairs">Those of longer codes: the upper half, the first and last lower half, the CID.</param>
/// <param name="next">Where codes are looked for that are not in this one.</param>
internal sealed class PackedCMap(int size, ushort[] words, ushort[] pairs, PackedCMap? next)
{
    /// <summary>The CID of a code, or 0.</summary>
    internal int GetCid(uint code)
    {
        for (PackedCMap? map = this; map is not null; map = map.Next)
        {
            int cid = code > 0xFFFF ? map.FindLong(code) : map.Find((int)code);
            if (cid >= 0)
                return cid;
        }

        return 0;
    }

    private PackedCMap? Next => next;

    private int Find(int code)
    {
        int low = 0,
            high = (words.Length / size) - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ReadOnlySpan<ushort> entry = words.AsSpan(middle * size, size);
            if (code < entry[0])
                high = middle - 1;
            else if (code > entry[size - 2])
                low = middle + 1;
            else
                return (ushort)(entry[^1] + code - entry[0]);
        }

        return -1;
    }

    private int FindLong(uint code)
    {
        int low = 0,
            high = (pairs.Length / 4) - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ReadOnlySpan<ushort> entry = pairs.AsSpan(middle * 4, 4);
            uint first = ((uint)entry[0] << 16) | entry[1];
            if (code < first)
                high = middle - 1;
            else if (code > (((uint)entry[0] << 16) | entry[2]))
                low = middle + 1;
            else
                return (ushort)(entry[3] + (code - first));
        }

        return -1;
    }
}
