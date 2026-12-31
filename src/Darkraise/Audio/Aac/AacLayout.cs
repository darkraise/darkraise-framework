using Darkraise.Audio.Mpeg;
using Darkraise.Imaging;

namespace Darkraise.Audio.Aac;

/// <summary>The parts of a packet that hold channels.</summary>
internal enum AacPart
{
    Single = 0,
    Pair = 1,
    Coupling = 2,
    Low = 3,
    Data = 4,
    Program = 5,
    Fill = 6,
    End = 7,
}

/// <summary>A part of every packet.</summary>
/// <param name="Part">One channel, two, or the low one.</param>
/// <param name="Tag">What it is called; -1 when parts of a kind only follow each other.</param>
/// <param name="First">The place of its first channel among those of the sound.</param>
/// <param name="Second">The place of its second channel.</param>
internal readonly record struct AacSlot(AacPart Part, int Tag, int First, int Second);

/// <summary>Which channels there are, in the order of WAVE files.</summary>
internal sealed class AacLayout
{
    // The order of WAVE files. What has no place in it comes after.
    private const int FrontLeft = 0,
        FrontCentre = 2,
        Low = 3,
        BackLeft = 4,
        NearLeft = 6,
        BackCentre = 8,
        SideLeft = 9,
        More = 16;

    private AacLayout(List<(AacPart Part, int Tag, int Place, int Second)> parts)
    {
        // With one behind it, a pair at the back is at the sides.
        if (parts.Exists(part => part.Place == BackCentre) && !parts.Exists(part => part.Place == SideLeft))
        {
            for (int i = 0; i < parts.Count; i++)
            {
                (AacPart kind, int tag, int place, int second) = parts[i];
                if (place is BackLeft or BackLeft + 1)
                    parts[i] = (kind, tag, place - BackLeft + SideLeft, second < 0 ? second : SideLeft + 1);
            }
        }

        int[] places =
        [
            .. parts.SelectMany(part => part.Part == AacPart.Pair ? (int[])[part.Place, part.Second] : [part.Place]).Order(),
        ];
        Channels = places.Length;
        Slots =
        [
            .. parts.Select(part => new AacSlot(
                part.Part,
                part.Tag,
                Array.IndexOf(places, part.Place),
                Array.IndexOf(places, part.Second)
            )),
        ];
    }

    internal int Channels { get; }

    internal AacSlot[] Slots { get; }

    /// <summary>One of the arrangements that have a number.</summary>
    internal static AacLayout Of(int number)
    {
        (AacPart, int, int, int) centre = (AacPart.Single, -1, FrontCentre, -1),
            front = Pair(FrontLeft),
            back = Pair(BackLeft),
            low = (AacPart.Low, -1, Low, -1),
            backCentre = (AacPart.Single, -1, BackCentre, -1);
        return new AacLayout(
            number switch
            {
                1 => [centre],
                2 => [front],
                3 => [centre, front],
                4 => [centre, front, backCentre],
                5 => [centre, front, back],
                6 => [centre, front, back, low],
                // The standard has the first pair between the centre and the others. Encoders write 7.1 like this.
                7 => [centre, front, Pair(SideLeft), back, low],
                11 => [centre, front, back, backCentre, low],
                12 => [centre, front, Pair(SideLeft), back, low],
                14 => [centre, front, back, low, Pair(More)],
                _ => throw new UnsupportedFormatException($"The AAC sound has the arrangement of channels {number}."),
            }
        );

        static (AacPart, int, int, int) Pair(int left) => (AacPart.Pair, -1, left, left + 1);
    }

    /// <summary>Reads an arrangement that a head or a packet spells out; null when it is damaged.</summary>
    internal static AacLayout? TryRead(ref MpegBits bits)
    {
        bits.Position += 4 + 2 + 4;
        int front = bits.Read(4),
            side = bits.Read(4),
            back = bits.Read(4),
            low = bits.Read(2),
            data = bits.Read(3),
            coupling = bits.Read(4);
        for (int i = 0; i < 2; i++)
        {
            if (bits.Read(1) != 0)
                bits.Position += 4;
        }

        if (bits.Read(1) != 0)
            bits.Position += 3;
        var parts = new List<(AacPart, int, int, int)>();
        int more = More;
        // From the middle outwards, so that the last pair is the one that all have.
        Add(ref bits, front, FrontCentre, [NearLeft, FrontLeft], true);
        Add(ref bits, side, -1, [SideLeft], true);
        Add(ref bits, back, BackCentre, [BackLeft], false);
        for (int i = 0; i < low; i++)
            parts.Add((AacPart.Low, bits.Read(4), i == 0 ? Low : more++, -1));
        bits.Position += 4 * data + 5 * coupling;
        bits.Position = (bits.Position + 7) & ~7;
        bits.Position += 8 * bits.Read(8);
        return bits.IsOver || parts.Count == 0 ? null : new AacLayout(parts);

        void Add(ref MpegBits bits, int count, int centre, ReadOnlySpan<int> pairs, bool isCentreFirst)
        {
            Span<(bool IsPair, int Tag)> read = stackalloc (bool, int)[15];
            int singles = 0;
            for (int i = 0; i < count; i++)
            {
                read[i] = (bits.Read(1) != 0, bits.Read(4));
                singles += read[i].IsPair ? 0 : 1;
            }

            int lefts = count - singles + singles / 2,
                pair = 0,
                single = 0,
                singleLeft = 0;
            foreach ((bool isPair, int tag) in read[..count])
            {
                if (isPair)
                {
                    int left = NextPair(pairs, lefts - ++pair);
                    parts.Add((AacPart.Pair, tag, left, left + 1));
                    continue;
                }

                bool isCentre = singles % 2 != 0 && single == (isCentreFirst ? 0 : singles - 1);
                if (isCentre)
                {
                    parts.Add((AacPart.Single, tag, centre >= 0 ? centre : more++, -1));
                }
                else if ((single - (singles % 2 != 0 && isCentreFirst ? 1 : 0)) % 2 == 0)
                {
                    singleLeft = NextPair(pairs, lefts - ++pair);
                    parts.Add((AacPart.Single, tag, singleLeft, -1));
                }
                else
                {
                    parts.Add((AacPart.Single, tag, singleLeft + 1, -1));
                }

                single++;
            }
        }

        int NextPair(ReadOnlySpan<int> pairs, int behind)
        {
            if (behind < pairs.Length)
                return pairs[pairs.Length - 1 - behind];
            more += 2;
            return more - 2;
        }
    }
}
