namespace Darkraise.Imaging.Formats.Gif;

/// <summary>GIF's variable-width LZW, written as data sub-blocks and their zero terminator.</summary>
internal static class GifLzw
{
    private const int MaxCodes = 4096;
    private const int MaxCodeSize = 12;

    /// <summary>
    /// Encodes <paramref name="indices"/> (at least one) into <paramref name="output"/>; the caller has already
    /// written the minimum code size byte.
    /// </summary>
    public static void Encode(ReadOnlySpan<byte> indices, int minCodeSize, Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        int clear = 1 << minCodeSize,
            end = clear + 1;
        int next = end + 1,
            codeSize = minCodeSize + 1;
        var table = new Dictionary<int, int>();
        var bits = new BitPacker(output);

        bits.Write(clear, codeSize);
        int current = indices[0];
        for (int i = 1; i < indices.Length; i++)
        {
            int index = indices[i];
            int key = (current << 8) | index;
            if (table.TryGetValue(key, out int extended))
            {
                current = extended;
                continue;
            }
            bits.Write(current, codeSize);
            if (next == MaxCodes)
            {
                bits.Write(clear, codeSize);
                table.Clear();
                next = end + 1;
                codeSize = minCodeSize + 1;
            }
            else
            {
                table[key] = next;
                // The entry added here is one ahead of a decoder's table, so the width grows when it equals
                // 1 << codeSize, not when it is the last code that fits.
                if (next == (1 << codeSize) && codeSize < MaxCodeSize)
                    codeSize++;
                next++;
            }
            current = index;
        }
        bits.Write(current, codeSize);
        bits.Write(end, codeSize);
        bits.Finish();
    }

    private sealed class BitPacker(Stream output)
    {
        private readonly byte[] _block = new byte[256];
        private int _blockLength;
        private int _buffer;
        private int _count;

        public void Write(int code, int size)
        {
            _buffer |= code << _count;
            _count += size;
            while (_count >= 8)
            {
                Put((byte)_buffer);
                _buffer >>= 8;
                _count -= 8;
            }
        }

        public void Finish()
        {
            if (_count > 0)
                Put((byte)_buffer);
            FlushBlock();
            output.WriteByte(0);
        }

        private void Put(byte value)
        {
            _block[1 + _blockLength++] = value;
            if (_blockLength == 255)
                FlushBlock();
        }

        private void FlushBlock()
        {
            if (_blockLength == 0)
                return;
            _block[0] = (byte)_blockLength;
            output.Write(_block, 0, 1 + _blockLength);
            _blockLength = 0;
        }
    }
}
