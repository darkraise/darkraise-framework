using System;
using System.Buffers.Binary;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>
/// Primitive read helpers shared between <see cref="ScrReader"/> (which builds a model from the
/// header and global-var section) and <see cref="ScrTailScanner"/> (which walks the tail
/// structurally without building one). Keeping them in one place means both walks fail the same way
/// on a truncated or corrupt file, and a fix to one applies to both.
/// </summary>
internal static class ScrCursor
{
    internal const string FormatName = "scr";

    /// <summary>
    /// Rejects a count the remaining buffer could not possibly satisfy before it is used to size an
    /// allocation or drive a loop. Untrusted mod content can carry a corrupt count near int.MaxValue;
    /// without this, that count reaches a loop or allocation and fails as
    /// <see cref="OutOfMemoryException"/> or <see cref="ArgumentOutOfRangeException"/> instead of
    /// <see cref="ResFormatException"/> — the type callers actually catch to treat one bad file as
    /// unparseable rather than fatal.
    /// </summary>
    internal static void EnsureCountFits(int count, int minElementSize, int remaining, int position, string what)
    {
        if (count < 0 || (long)count * minElementSize > remaining)
        {
            throw new ResFormatException(
                FormatName,
                position,
                $"{what} ({count}) is impossible: only {remaining} bytes remain and each element needs at least {minElementSize}."
            );
        }
    }

    /// <summary>
    /// Scans for the 0x0000 terminator and decodes only that span, rather than the whole buffer:
    /// many real .scr files have an odd total length, and a whole-buffer UTF-16 decode would turn the
    /// dangling trailing byte into a replacement character before it ever reaches the tail.
    /// </summary>
    internal static string ReadWideString(ReadOnlySpan<byte> data, ref SpanReader reader)
    {
        int start = reader.Position;
        int i = start;
        while (i + 1 < data.Length && (data[i] != 0 || data[i + 1] != 0))
        {
            i += 2;
        }
        if (i + 1 >= data.Length)
        {
            throw new ResFormatException(FormatName, start, "Unterminated wide string.");
        }

        string value = Encoding.Unicode.GetString(data[start..i]);
        reader.Seek(i + 2);
        return value;
    }

    /// <summary>Reads an 8-byte little-endian double. <see cref="SpanReader"/> has no built-in
    /// double reader, so this decodes the raw bytes directly.</summary>
    internal static double ReadFloat64(ref SpanReader reader) => BinaryPrimitives.ReadDoubleLittleEndian(reader.ReadBytes(8));
}
