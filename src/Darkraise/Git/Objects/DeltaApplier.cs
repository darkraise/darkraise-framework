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

        var result = new byte[(int)resultSize];
        var written = 0;
        while (position < delta.Length)
        {
            var command = delta[position++];
            if ((command & 0x80) != 0)
            {
                uint offset = 0;
                uint size = 0;
                for (var bit = 0; bit < 4; bit++)
                {
                    if ((command & (1 << bit)) != 0)
                        offset |= (uint)NextByte(delta, ref position) << (8 * bit);
                }
                for (var bit = 0; bit < 3; bit++)
                {
                    if ((command & (0x10 << bit)) != 0)
                        size |= (uint)NextByte(delta, ref position) << (8 * bit);
                }
                if (size == 0)
                    size = 0x10000;

                if ((ulong)offset + size > (ulong)baseObject.Length || size > (uint)(result.Length - written))
                    throw new InvalidDataException($"Delta copies {size} bytes at {offset} outside the base or result.");
                baseObject.Slice((int)offset, (int)size).CopyTo(result.AsSpan(written));
                written += (int)size;
            }
            else if (command != 0)
            {
                if (command > delta.Length - position || command > result.Length - written)
                    throw new InvalidDataException($"Delta inserts {command} bytes past the end of the delta or result.");
                delta.Slice(position, command).CopyTo(result.AsSpan(written));
                position += command;
                written += command;
            }
            else
            {
                throw new InvalidDataException("Delta contains the reserved instruction 0.");
            }
        }

        if (written != result.Length)
            throw new InvalidDataException($"Delta produced {written} bytes but declared {result.Length}.");
        return result;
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
