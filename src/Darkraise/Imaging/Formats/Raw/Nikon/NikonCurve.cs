// Origin: https://dechifro.org/dcraw/dcraw.c (nikon_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Nikon;

/// <summary>What the maker note states of a compressed picture: how its codes and its numbers become samples.</summary>
internal sealed class NikonCurve
{
    private const int MarkerBytes = 2;
    private const int Lossy = 0x44;
    private const int Lossless = 0x46;

    private NikonCurve(ushort[] samples, int range, int split, bool isLossless, ushort[] firstSamples)
    {
        Samples = samples;
        Range = range;
        Split = split;
        IsLossless = isLossless;
        FirstSamples = firstSamples;
    }

    /// <summary>The sample of each number, for all below 2^14.</summary>
    public ushort[] Samples { get; }

    /// <summary>The number that no decoded one reaches.</summary>
    public int Range { get; }

    /// <summary>The row from which the other code is used, or 0.</summary>
    public int Split { get; }

    public bool IsLossless { get; }

    /// <summary>What the first two columns of the first even row are predicted from, then those of the first odd one.</summary>
    public ushort[] FirstSamples { get; }

    /// <param name="source">The file.</param>
    /// <param name="note">The maker note, or null.</param>
    /// <param name="bits">The bits of a sample, 12 or 14.</param>
    /// <exception cref="UnsupportedFormatException">The compression is not one of the known ones.</exception>
    /// <exception cref="MalformedFileException">The note states no compression, or a damaged one.</exception>
    public static NikonCurve Read(IByteSource source, MakerNote? note, int bits)
    {
        const ushort Current = 0x96;
        const ushort Earlier = 0x8C;
        const int LongestEntry = 40_000;
        (long offset, long length) = note?.Locate(note.Has(Current) ? Current : Earlier) ?? default;
        if (length < MarkerBytes)
            throw new MalformedFileException("The Nikon raw file does not state how its samples are compressed.");

        byte[] entry = AllocationHook.Allocate<byte>(Math.Min(length, LongestEntry));
        if (source.ReadAt(offset, entry) < entry.Length)
            throw Damaged("ends");

        (int first, int second) = (entry[0], entry[1]);
        bool isSpaced = first == 0x49 || second == 0x58;
        int quarter = (first, second) == (Lossy, 0x40) ? 4 : 1;
        bool isStepped = quarter != 1 || (first, second) == (Lossy, 0x20);
        if (!isSpaced && !isStepped && first != Lossless && (first, second) != (Lossy, 0x10))
            throw new UnsupportedFormatException($"Nikon raw compression {first:X2} {second:X2} is not read.");

        var fields = new Fields(entry, note!.LittleEndian, MarkerBytes + (isSpaced ? 2110 : 0));
        ushort[] firstSamples = [fields.Next(), fields.Next(), fields.Next(), fields.Next()];

        // Longer than any number, so that a step past the last entry has something to lead to.
        ushort[] samples = AllocationHook.Allocate<ushort>(0x1_0000);
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (ushort)i;

        int range = (1 << bits) / quarter;
        int split = 0;
        if (first != Lossless)
        {
            const int MostEntries = 0x4001;
            const int SplitPlace = 562;
            int count = fields.Next();
            int step = isStepped && count > 1 ? range / (count - 1) : 1;
            if (count is < 2 or > MostEntries || step == 0)
                throw Damaged($"has a curve of {count} entries");

            for (int i = 0; i < count; i++)
                samples[i * step] = fields.Next();
            if (isStepped)
            {
                Interpolate(samples.AsSpan(0, range + step), range, step);
                split = new Fields(entry, note.LittleEndian, SplitPlace).Next();
            }
            else
            {
                range = count;
            }
        }

        while (range > 2 && samples[range - 2] == samples[range - 1])
            range--;
        return new NikonCurve(samples, range, split, first == Lossless, firstSamples);
    }

    private static void Interpolate(Span<ushort> samples, int range, int step)
    {
        for (int i = 0; i < range; i++)
        {
            int past = i % step;
            samples[i] = (ushort)((samples[i - past] * (step - past) + samples[i - past + step] * past) / step);
        }
    }

    private static MalformedFileException Damaged(string how) => new($"The Nikon raw file's entry on its compression {how}.");

    private struct Fields(byte[] entry, bool littleEndian, int place)
    {
        public ushort Next()
        {
            if (place > entry.Length - sizeof(ushort))
                throw Damaged("is too short");

            ReadOnlySpan<byte> field = entry.AsSpan(place, sizeof(ushort));
            place += sizeof(ushort);
            return littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(field) : BinaryPrimitives.ReadUInt16BigEndian(field);
        }
    }
}
