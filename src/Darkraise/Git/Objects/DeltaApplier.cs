namespace Darkraise.Git.Objects;

internal static class DeltaApplier
{
    public static byte[] Apply(ReadOnlySpan<byte> baseObject, ReadOnlySpan<byte> delta)
    {
        var position = 0;
        var baseSize = ReadSize(delta, ref position);
        if (baseSize != (ulong)baseObject.Length)
            throw new InvalidDataException($"Delta expects a {baseSize}-byte base but the base has {baseObject.Length} bytes.");

        var resultSize = ReadSize(delta, ref position);
        if (resultSize > (ulong)Array.MaxLength)
            throw new InvalidDataException($"Delta result of {resultSize} bytes is too large.");

        // The declared size is untrusted: a corrupt one must not allocate before the instructions are measured.
        var instructions = position;
        ulong produced = 0;
        while (position < delta.Length)
        {
            ReadInstruction(delta, baseObject.Length, ref position, out _, out var size);
            produced += (uint)size;
        }
        if (produced != resultSize)
            throw new InvalidDataException($"Delta produced {produced} bytes but declared {resultSize}.");

        var result = new byte[(int)resultSize];
        var written = 0;
        position = instructions;
        while (position < delta.Length)
        {
            var source = ReadInstruction(delta, baseObject.Length, ref position, out var offset, out var size)
                ? baseObject
                : delta;
            source.Slice(offset, size).CopyTo(result.AsSpan(written));
            written += size;
        }
        return result;
    }

    // Returns true for a copy from the base at offset, false for an insert of the delta's own bytes at offset.
    private static bool ReadInstruction(ReadOnlySpan<byte> delta, int baseLength, ref int position, out int offset, out int size)
    {
        var command = delta[position++];
        if ((command & 0x80) != 0)
        {
            uint copyOffset = 0;
            uint copySize = 0;
            for (var bit = 0; bit < 4; bit++)
            {
                if ((command & (1 << bit)) != 0)
                    copyOffset |= (uint)NextByte(delta, ref position) << (8 * bit);
            }
            for (var bit = 0; bit < 3; bit++)
            {
                if ((command & (0x10 << bit)) != 0)
                    copySize |= (uint)NextByte(delta, ref position) << (8 * bit);
            }
            if (copySize == 0)
                copySize = 0x10000;

            if ((ulong)copyOffset + copySize > (ulong)baseLength)
                throw new InvalidDataException($"Delta copies {copySize} bytes at {copyOffset} outside the base.");
            offset = (int)copyOffset;
            size = (int)copySize;
            return true;
        }

        if (command == 0)
            throw new InvalidDataException("Delta contains the reserved instruction 0.");
        if (command > delta.Length - position)
            throw new InvalidDataException($"Delta inserts {command} bytes past the end of the delta.");
        offset = position;
        size = command;
        position += command;
        return false;
    }

    internal static ulong ReadSize(ReadOnlySpan<byte> delta, ref int position)
    {
        ulong value = 0;
        var shift = 0;
        while (true)
        {
            var current = NextByte(delta, ref position);
            var payload = (ulong)(current & 0x7F);
            // The tenth byte lands at bit 63, so only its lowest bit fits in 64 bits.
            if (shift == 63 && payload > 1)
                throw new InvalidDataException("Delta size header overflows 64 bits.");
            value |= payload << shift;
            if ((current & 0x80) == 0)
                return value;
            shift += 7;
            if (shift > 63)
                throw new InvalidDataException("Delta size header is too long.");
        }
    }

    private static byte NextByte(ReadOnlySpan<byte> data, ref int position)
    {
        if (position >= data.Length)
            throw new InvalidDataException("Delta is truncated.");
        return data[position++];
    }
}
