using System.Buffers.Binary;

namespace Darkraise.Archives.Compression;

internal enum BranchKind
{
    X86,
    PowerPc,
    Itanium,
    Arm,
    Thumb,
    Sparc,
    Arm64,
    RiscV,
}

/// <summary>
/// The filters of 7z that turn the absolute targets of jumps back into relative ones, after the LZMA SDK's
/// <c>Bra.c</c> and <c>Bra86.c</c>.
/// </summary>
internal sealed class BranchFilter(BranchKind kind, uint start = 0)
{
    private uint _position = start;
    private uint _mask;

    /// <summary>Decodes the start of some bytes in place, and tells how many are done.</summary>
    internal int Decode(Span<byte> data)
    {
        int done = kind switch
        {
            BranchKind.X86 => X86(data),
            BranchKind.PowerPc => PowerPc(data),
            BranchKind.Itanium => Itanium(data),
            BranchKind.Arm => Arm(data),
            BranchKind.Thumb => Thumb(data),
            BranchKind.Sparc => Sparc(data),
            BranchKind.Arm64 => Arm64(data),
            _ => RiscV(data),
        };
        _position += (uint)done;
        return done;
    }

    private static uint Little(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    private static void SetLittle(Span<byte> data, int at, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data[at..], value);

    private static uint Big(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data[at..]);

    private static void SetBig(Span<byte> data, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(data[at..], value);

    private static bool IsEdge(byte value) => value is 0 or 0xFF;

    // The mask holds which of the last bytes before the next one looked like an operation.
    private int X86(Span<byte> data)
    {
        if (data.Length < 5)
            return 0;
        int at = 0,
            last = -1;
        uint mask = _mask & 7;
        uint ip = _position + 5;
        int limit = data.Length - 4;
        while (true)
        {
            // A call that was changed may reach over the limit.
            int found = at < limit ? data[at..limit].IndexOfAny((byte)0xE8, (byte)0xE9) : -1;
            int next = found < 0 ? Math.Max(at, limit) : at + found;
            int gap = next - last - 1;
            // `last` is the place before which nothing is known any more.
            mask = gap > 2 ? 0 : mask >> gap;
            at = next;
            if (at >= limit)
            {
                _mask = mask;
                return at;
            }

            if (mask != 0 && (mask is not (1 or 2 or 4) || IsEdge(data[at + (int)(mask >> 1) + 1])))
            {
                mask = (mask >> 1) | 4;
                last = at++;
                continue;
            }

            if (IsEdge(data[at + 4]))
            {
                uint source = Little(data, at + 1);
                uint current = ip + (uint)at;
                uint target = source - current;
                if (mask != 0)
                {
                    int shift = (int)(mask & 6) << 2;
                    if (IsEdge((byte)(target >> shift)))
                    {
                        target ^= (0x100u << shift) - 1;
                        target -= current;
                    }

                    mask = 0;
                }

                target &= 0x1FFFFFF;
                target |= 0 - (target & 0x1000000);
                SetLittle(data, at + 1, target);
                at += 5;
                last = at - 1;
                continue;
            }

            mask = (mask >> 1) | 4;
            last = at++;
        }
    }

    private int PowerPc(Span<byte> data)
    {
        int at = 0;
        for (; at + 4 <= data.Length; at += 4)
        {
            uint value = Big(data, at);
            if ((value & 0xFC000003) == 0x48000001)
                SetBig(data, at, ((value - (_position + (uint)at)) & 0x03FFFFFF) | 0x48000000);
        }

        return at;
    }

    private int Arm(Span<byte> data)
    {
        int at = 0;
        for (; at + 4 <= data.Length; at += 4)
        {
            if (data[at + 3] == 0xEB)
            {
                uint value = Little(data, at) - ((_position + (uint)at + 8) >> 2);
                SetLittle(data, at, (value & 0x00FFFFFF) | 0xEB000000);
            }
        }

        return at;
    }

    private int Thumb(Span<byte> data)
    {
        int at = 0;
        while (at + 4 <= data.Length)
        {
            uint high = BinaryPrimitives.ReadUInt16LittleEndian(data[at..]),
                low = BinaryPrimitives.ReadUInt16LittleEndian(data[(at + 2)..]);
            if ((high & 0xF800) != 0xF000 || (low & 0xF800) != 0xF800)
            {
                at += 2;
                continue;
            }

            uint value = (((high & 0x7FF) << 11) | (low & 0x7FF)) - ((_position + (uint)at + 4) >> 1);
            BinaryPrimitives.WriteUInt16LittleEndian(data[at..], (ushort)(0xF000 | ((value >> 11) & 0x7FF)));
            BinaryPrimitives.WriteUInt16LittleEndian(data[(at + 2)..], (ushort)(0xF800 | (value & 0x7FF)));
            at += 4;
        }

        return at;
    }

    private int Sparc(Span<byte> data)
    {
        int at = 0;
        for (; at + 4 <= data.Length; at += 4)
        {
            uint value = Big(data, at);
            if ((value & 0xFFC00000) is not (0x40000000 or 0x7FC00000))
                continue;
            value = ((value << 2) - (_position + (uint)at)) >> 2;
            value = ((0 - ((value >> 22) & 1)) << 22 & 0x3FFFFFFF) | (value & 0x3FFFFF) | 0x40000000;
            SetBig(data, at, value);
        }

        return at;
    }

    private int Itanium(Span<byte> data)
    {
        int at = 0;
        for (; at + 16 <= data.Length; at += 16)
        {
            int slots = (int)((0x334B0000u >> (data[at] & 0x1E)) & 3);
            if (slots == 0)
                continue;
            for (int slot = slots; slot < 4; slot++)
            {
                int place = at + ((slot - 1) * 5),
                    shift = slot + 4;
                ulong word = Little(data, place) | ((ulong)BinaryPrimitives.ReadUInt16LittleEndian(data[(place + 4)..]) << 32);
                ulong instruction = word >> shift;
                if (((instruction >> 37) & 0xF) != 5 || ((instruction >> 9) & 7) != 0)
                    continue;
                uint source = (uint)((instruction >> 13) & 0xFFFFF) | ((uint)(instruction >> 36) & 1) << 20;
                uint target = ((source << 4) - (_position + (uint)at)) >> 4;
                instruction &= ~(0x8FFFFFUL << 13);
                instruction |= (ulong)(target & 0xFFFFF) << 13;
                instruction |= (ulong)(target & 0x100000) << (36 - 20);
                word = (word & ((1UL << shift) - 1)) | (instruction << shift);
                SetLittle(data, place, (uint)word);
                BinaryPrimitives.WriteUInt16LittleEndian(data[(place + 4)..], (ushort)(word >> 32));
            }
        }

        return at;
    }

    private int Arm64(Span<byte> data)
    {
        const uint Flag = 1 << 20;
        const uint Mask = (1 << 24) - (Flag << 1);
        int at = 0;
        for (; at + 4 <= data.Length; at += 4)
        {
            uint value = Little(data, at),
                place = _position + (uint)at;
            if ((value & 0xFC000000) == 0x94000000)
            {
                SetLittle(data, at, ((value - (place >> 2)) & 0x03FFFFFF) | 0x94000000);
                continue;
            }

            value -= 0x90000000;
            if ((value & 0x9F000000) != 0)
                continue;
            value += Flag;
            if ((value & Mask) != 0)
                continue;
            uint page = ((value & 0xFFFFFFE0) | (value >> 26)) - ((place >> 9) & ~7u);
            SetLittle(data, at, (value & 0x1F) | 0x90000000 | (page << 26) | (0x00FFFFE0 & ((page & ((Flag << 1) - 1)) - Flag)));
        }

        return at;
    }

    private int RiscV(Span<byte> data)
    {
        int at = 0,
            limit = (data.Length & ~1) - 6;
        while (at < limit)
        {
            uint first = BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
            uint kind = (first ^ 0x10) + 1;
            if ((kind & 0x77) != 0)
            {
                at += 2;
                continue;
            }

            uint value = Little(data, at);
            if ((kind & 8) == 0)
            {
                // A jump with a link, whose register is 1 or 5.
                if (((kind - 0x100) & 0xD80) != 0)
                {
                    at += 2;
                    continue;
                }

                uint target = ((uint)data[at + 3] << 1) | ((uint)data[at + 2] << 9) | ((value & 0xF000) << 5);
                target -= _position + (uint)at;
                value =
                    (value & 0xFFF)
                    | ((target << 11) & (1u << 31))
                    | ((target << 20) & (0x3FFu << 21))
                    | ((target << 9) & (1u << 20))
                    | (target & (0xFFu << 12));
                SetLittle(data, at, value);
                at += 4;
                continue;
            }

            uint next = Little(data, at + 4);
            if ((kind & 0xE80) == 0)
            {
                uint register = value >> 27;
                if (((kind - ((3u << 12) | (2 << 7) | 8)) << 18) >= (register & 0x1D))
                {
                    at += 4;
                    continue;
                }

                uint target = Big(data, at + 4) - (_position + (uint)at);
                SetLittle(data, at, (register << 7) + 0x17 + ((target + 0x800) & 0xFFFFF000));
                SetLittle(data, at + 4, (value >> 12) | (target << 20));
                at += 8;
            }
            else if ((((next - 3) ^ (kind << 8)) & (0xF8000 + 3)) == 0)
            {
                SetLittle(data, at, (next << 12) | (0x17 + (2 << 7)));
                SetLittle(data, at + 4, (value & 0xFFFFF000) | (next >> 20));
                at += 8;
            }
            else
            {
                at += 6;
            }
        }

        return Math.Max(at, 0);
    }
}
