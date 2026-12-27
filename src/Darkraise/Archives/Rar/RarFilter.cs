using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Archives.Rar;

internal enum RarFilterKind
{
    Delta,
    Calls,
    CallsAndJumps,
    Arm,
    Rgb,
    Audio,
}

/// <summary>What is done to a part of the unpacked data, after libarchive (BSD; Andres Mejia, Grzegorz Antoniak).</summary>
/// <remarks>
/// The start counts from the start of the dictionary. The channels are the values that lie next to each other, and the
/// bytes of a line for <see cref="RarFilterKind.Rgb"/>, whose first red is at the last number. Calls count their place
/// from every 16 MiB on in RAR 5, which makes them repeated.
/// </remarks>
internal readonly record struct RarFilter(
    RarFilterKind Kind,
    long Start,
    int Length,
    int Channels = 0,
    int Red = 0,
    bool IsRepeated = false
)
{
    internal long End => Start + Length;

    /// <summary>Gives the filtered bytes, in the given array or in one of their own.</summary>
    /// <param name="data">The bytes of the part.</param>
    /// <param name="offset">Where the part lies in its file.</param>
    internal byte[] Run(byte[] data, long offset)
    {
        switch (Kind)
        {
            case RarFilterKind.Calls:
            case RarFilterKind.CallsAndJumps:
                UndoCalls(data, (uint)offset);
                return data;
            case RarFilterKind.Arm:
                for (int i = 0; i + 4 <= Length; i += 4)
                {
                    if (data[i + 3] != 0xEB)
                        continue;
                    uint target = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i)) - (uint)((offset + i) / 4);
                    BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i), (target & 0xFFFFFF) | 0xEB000000);
                }

                return data;
            case RarFilterKind.Delta:
                return UndoDelta(data);
            case RarFilterKind.Rgb:
                return UndoRgb(data);
            default:
                return UndoAudio(data);
        }
    }

    private void UndoCalls(byte[] data, uint offset)
    {
        const uint Size = 0x1000000;
        byte jump = Kind == RarFilterKind.CallsAndJumps ? (byte)0xE9 : (byte)0xE8;
        for (int i = 0; i + 5 <= Length; i++)
        {
            if (data[i] != 0xE8 && data[i] != jump)
                continue;
            uint from = (offset + (uint)i + 1) & (IsRepeated ? Size - 1 : uint.MaxValue),
                target = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i + 1));
            if (target >= 0x80000000 && target + from < 0x80000000)
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i + 1), target + Size);
            else if (target < Size)
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i + 1), target - from);
            i += 4;
        }
    }

    private byte[] UndoDelta(byte[] data)
    {
        byte[] result = new byte[Length];
        int from = 0;
        for (int channel = 0; channel < Channels; channel++)
        {
            byte last = 0;
            for (int to = channel; to < Length; to += Channels)
                result[to] = last -= data[from++];
        }

        return result;
    }

    private byte[] UndoRgb(byte[] data)
    {
        byte[] result = new byte[Length];
        int from = 0;
        for (int channel = 0; channel < 3; channel++)
        {
            byte value = 0;
            for (int to = channel; to < Length; to += 3)
            {
                int above = to - Channels;
                if (above >= 0)
                {
                    int up = result[above + 3],
                        corner = result[above],
                        left = Math.Abs(up - corner),
                        over = Math.Abs(value - corner),
                        both = Math.Abs(up - corner + value - corner);
                    if (left > over || left > both)
                        value = (byte)(over <= both ? up : corner);
                }

                result[to] = value -= data[from++];
            }
        }

        for (int i = Red; i < Length - 2; i += 3)
        {
            result[i] += result[i + 1];
            result[i + 2] += result[i + 1];
        }

        return result;
    }

    private byte[] UndoAudio(byte[] data)
    {
        byte[] result = new byte[Length];
        int from = 0;
        Span<int> weights = stackalloc int[3],
            deltas = stackalloc int[3],
            errors = stackalloc int[7];
        for (int channel = 0; channel < Channels; channel++)
        {
            weights.Clear();
            deltas.Clear();
            errors.Clear();
            byte last = 0;
            int lastDelta = 0,
                count = 0;
            for (int to = channel; to < Length; to += Channels)
            {
                int delta = (sbyte)data[from++];
                deltas[2] = deltas[1];
                deltas[1] = lastDelta - deltas[0];
                deltas[0] = lastDelta;
                int guess = ((8 * last) + (weights[0] * deltas[0]) + (weights[1] * deltas[1]) + (weights[2] * deltas[2])) >> 3;
                byte value = (byte)(guess - delta);
                int error = delta * 8;
                errors[0] += Math.Abs(error);
                for (int i = 0; i < 3; i++)
                {
                    errors[(2 * i) + 1] += Math.Abs(error - deltas[i]);
                    errors[(2 * i) + 2] += Math.Abs(error + deltas[i]);
                }

                lastDelta = (sbyte)(value - last);
                result[to] = last = value;
                if ((count++ & 0x1F) == 0)
                    Adapt(errors, weights);
            }
        }

        return result;
    }

    private static void Adapt(Span<int> errors, Span<int> weights)
    {
        int best = 0;
        for (int i = 1; i < errors.Length; i++)
        {
            if (errors[i] < errors[best])
                best = i;
        }

        errors.Clear();
        if (best == 0)
            return;
        ref int weight = ref weights[(best - 1) / 2];
        if ((best & 1) != 0)
            weight -= weight >= -16 ? 1 : 0;
        else
            weight += weight < 16 ? 1 : 0;
    }

    internal static MalformedFileException Damaged() => new("The RAR data has a filter that is not possible.");
}
