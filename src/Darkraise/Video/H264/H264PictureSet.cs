using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>What holds for some pictures of a sequence (ITU-T H.264, 7.3.2.2).</summary>
internal sealed class H264PictureSet
{
    internal const int MostSets = 256;
    internal const int MostReferences = 32;

    private volatile Scaled? _scaled;
    private byte[]?[]? _told;

    internal int SequenceId { get; private set; }

    /// <summary>Whether numbers are coded by arithmetic.</summary>
    internal bool IsArithmetic { get; private set; }

    internal bool HasOrderDeltas { get; private set; }

    /// <summary>How the macroblocks are shared out among groups of slices; null when there is one group.</summary>
    internal H264Groups? Groups { get; private set; }

    internal int[] References { get; } = [1, 1];

    internal bool HasWeights { get; private set; }

    /// <summary>How pictures that go both ways are weighted: 0 evenly, 1 as told, 2 by the time.</summary>
    internal int WeightsOfBoth { get; private set; }

    internal int Quantizer { get; private set; }

    /// <summary>How much finer or coarser the quantizers of the two colours are.</summary>
    internal int[] ColorOffsets { get; } = [0, 0];

    internal bool TellsSmoothing { get; private set; }

    /// <summary>Whether intra macroblocks are not made from inter ones.</summary>
    internal bool KeepsIntraApart { get; private set; }

    internal bool TellsLeftOut { get; private set; }

    internal bool HasLargeTransforms { get; private set; }

    internal static H264PictureSet Read(H264Bits bits, H264Sequence?[] sequences, out int id)
    {
        id = bits.ReadUnsigned(MostSets - 1);
        var set = new H264PictureSet
        {
            SequenceId = bits.ReadUnsigned(H264Sequence.MostSets - 1),
            IsArithmetic = bits.ReadFlag(),
            HasOrderDeltas = bits.ReadFlag(),
        };
        int groups = bits.ReadUnsigned(7) + 1;
        if (groups > 1)
            set.Groups = H264Groups.Read(bits, groups);
        set.References[0] = bits.ReadUnsigned(MostReferences - 1) + 1;
        set.References[1] = bits.ReadUnsigned(MostReferences - 1) + 1;
        set.HasWeights = bits.ReadFlag();
        set.WeightsOfBoth = (int)bits.Read(2);
        set.Quantizer = 26 + bits.ReadSigned(-26 - 36, 25);
        bits.ReadSigned(-26, 25);
        set.ColorOffsets[0] = set.ColorOffsets[1] = bits.ReadSigned(-12, 12);
        set.TellsSmoothing = bits.ReadFlag();
        set.KeepsIntraApart = bits.ReadFlag();
        set.TellsLeftOut = bits.ReadFlag();
        if (!bits.HasMore)
            return set;
        set.HasLargeTransforms = bits.ReadFlag();
        if (bits.ReadFlag())
        {
            H264Sequence? sequence = sequences[set.SequenceId];
            int large =
                !set.HasLargeTransforms ? 0
                : sequence?.Chroma == 3 ? 6
                : 2;
            set._told = H264Sequence.ReadScales(bits, 6 + large, sequence?.Scales);
        }

        set.ColorOffsets[1] = bits.ReadSigned(-12, 12);
        return set;
    }

    /// <summary>
    /// The factors of the coefficients of a block of 4 by 4, row by row. The lists are those of intra brightness and its two
    /// colours, and then of inter ones; each has 16 factors for every quantizer.
    /// </summary>
    internal int[][] ScalesOf4(H264Sequence sequence) => ScalesOf(sequence).Fours;

    /// <summary>The same for 8 by 8, where intra and inter lists take turns.</summary>
    internal int[][] ScalesOf8(H264Sequence sequence) => ScalesOf(sequence).Eights;

    // An encoder asks from several threads: the lists are seen only when they are whole.
    private Scaled ScalesOf(H264Sequence sequence)
    {
        if (_scaled is { } ready && ready.Sequence == sequence)
            return ready;
        // The first coefficients of colours that are as high as the brightness take a quantizer that is three coarser.
        int quantizers = 55 + 6 * (sequence.Depth - 8);
        // Equations 8-313 to 8-320.
        ReadOnlySpan<byte> small = [10, 16, 13, 11, 18, 14, 13, 20, 16, 14, 23, 18, 16, 25, 20, 18, 29, 23],
            large =

            [
                20,
                18,
                32,
                19,
                25,
                24,
                22,
                19,
                35,
                21,
                28,
                26,
                26,
                23,
                42,
                24,
                33,
                31,
                28,
                25,
                45,
                26,
                35,
                33,
                32,
                28,
                51,
                30,
                40,
                38,
                36,
                32,
                58,
                34,
                46,
                43,
            ];
        var scaled = new Scaled(sequence, new int[6][], new int[6][]);
        for (int list = 0; list < 6; list++)
        {
            int[] fours = scaled.Fours[list] = new int[quantizers * 16],
                eights = scaled.Eights[list] = new int[quantizers * 64];
            byte[]? told4 = (_told ?? sequence.Scales)[list],
                told8 = (_told ?? sequence.Scales)[list + 6];
            for (int quantizer = 0; quantizer < quantizers; quantizer++)
            {
                int kind = quantizer % 6,
                    shift = quantizer / 6;
                for (int i = 0; i < 16; i++)
                {
                    int place = H264Tables.ZigZag4[i],
                        x = place & 3,
                        y = place >> 2,
                        norm =
                            small[
                                kind * 3
                                    + (
                                        (x | y) % 2 == 0 ? 0
                                        : (x & y) % 2 == 1 ? 1
                                        : 2
                                    )
                            ];
                    fours[quantizer * 16 + place] = (told4?[i] ?? 16) * norm << shift;
                }

                for (int i = 0; i < 64; i++)
                {
                    int place = H264Tables.ZigZag8[i],
                        x = place & 7,
                        y = place >> 3,
                        norm =
                            large[
                                kind * 6
                                    + (
                                        x % 4 == 0 && y % 4 == 0 ? 0
                                        : x % 2 == 1 && y % 2 == 1 ? 1
                                        : x % 4 == 2 && y % 4 == 2 ? 2
                                        : (x % 4 == 0 && y % 2 == 1) || (x % 2 == 1 && y % 4 == 0) ? 3
                                        : (x % 4 == 0 && y % 4 == 2) || (x % 4 == 2 && y % 4 == 0) ? 4
                                        : 5
                                    )
                            ];
                    eights[quantizer * 64 + place] = (told8?[i] ?? 16) * norm << shift;
                }
            }
        }

        return _scaled = scaled;
    }

    private sealed record Scaled(H264Sequence Sequence, int[][] Fours, int[][] Eights);
}
