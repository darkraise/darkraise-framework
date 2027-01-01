using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.Tokenization;

/// <summary>The rules by which a SentencePiece model rewrites characters, such as full-width letters to plain ones.</summary>
internal sealed class CharacterMap
{
    private const int UnitBytes = sizeof(uint);
    private const int BlockBytes = 1024;

    // The longest rule in use has 33 bytes. The bounds keep a made-up file from turning a short text into gigabytes, and
    // from reading on through the whole text at every character.
    private const int MaxReplacementBytes = 256;
    private const int MaxKeyBytes = 256;

    // A double array: the unit that a byte leads to is found by exclusive or, and says itself which byte leads to it.
    private readonly uint[] _units;

    // Each ends at a zero byte.
    private readonly byte[] _replacements;

    private CharacterMap(uint[] units, byte[] replacements)
    {
        _units = units;
        _replacements = replacements;
    }

    /// <summary>Reads the <c>precompiled_charsmap</c> of a model.</summary>
    /// <exception cref="MalformedFileException">The sizes do not fit, or a replacement has no sensible length.</exception>
    internal static CharacterMap Read(ReadOnlySpan<byte> data)
    {
        if (data.Length <= UnitBytes)
            throw new MalformedFileException("The character map is damaged: it has no size.");
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(data);
        ReadOnlySpan<byte> body = data[UnitBytes..];
        if (size < BlockBytes || size % BlockBytes != 0 || size >= (uint)body.Length)
            throw new MalformedFileException(
                $"The character map is damaged: its table has {size} bytes, and {body.Length} bytes are left."
            );

        uint[] units = AllocationHook.Allocate<uint>(size / UnitBytes);
        for (int i = 0; i < units.Length; i++)
            units[i] = BinaryPrimitives.ReadUInt32LittleEndian(body[(i * UnitBytes)..]);

        ReadOnlySpan<byte> replacements = body[(int)size..];
        foreach (Range range in replacements.Split((byte)0))
        {
            int length = replacements[range].Length;
            if (length > MaxReplacementBytes)
                throw new MalformedFileException(
                    $"The character map is damaged: a replacement has {length} bytes, more than {MaxReplacementBytes}."
                );
        }

        byte[] copy = AllocationHook.Allocate<byte>(replacements.Length);
        replacements.CopyTo(copy);
        return new CharacterMap(units, copy);
    }

    /// <summary>The length of the longest rule that the text begins with, or 0, and what stands in its place.</summary>
    internal int LongestPrefix(ReadOnlySpan<byte> text, out ReadOnlySpan<byte> replacement) =>
        FindPrefix(text, takesFirst: false, out replacement);

    /// <summary>Whether the text begins with a rule, and what stands in the place of the shortest one.</summary>
    internal bool StartsWithRule(ReadOnlySpan<byte> text, out ReadOnlySpan<byte> replacement) =>
        FindPrefix(text, takesFirst: true, out replacement) > 0;

    private int FindPrefix(ReadOnlySpan<byte> text, bool takesFirst, out ReadOnlySpan<byte> replacement)
    {
        int length = 0;
        uint found = 0;
        uint position = Offset(_units[0]);
        for (int i = 0; i < Math.Min(text.Length, MaxKeyBytes); i++)
        {
            position ^= text[i];
            if (position >= (uint)_units.Length)
                break;
            uint unit = _units[position];
            if ((unit & 0x800000FF) != text[i])
                break;
            position ^= Offset(unit);
            if ((unit & 0x100) == 0)
                continue;
            if (position >= (uint)_units.Length)
                break;
            length = i + 1;
            found = _units[position] & 0x7FFFFFFF;
            if (takesFirst)
                break;
        }

        replacement = default;
        if (length == 0 || found >= (uint)_replacements.Length)
            return 0;
        ReadOnlySpan<byte> rest = _replacements.AsSpan((int)found);
        int end = rest.IndexOf((byte)0);
        replacement = end < 0 ? rest : rest[..end];
        return length;
    }

    private static uint Offset(uint unit) => (unit >> 10) << (int)((unit & 0x200) >> 6);
}
