using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>How a slice is made.</summary>
internal enum H264SliceKind
{
    P = 0,
    B = 1,
    I = 2,
}

/// <summary>What a slice says before its macroblocks (ITU-T H.264, 7.3.3).</summary>
internal sealed class H264Slice
{
    private const int KeyUnit = 5;

    /// <summary>A change of the order of references, or of what is held for later pictures.</summary>
    internal readonly record struct Command(int Kind, int First, int Second);

    /// <summary>What a reference is multiplied with, and what is added.</summary>
    internal readonly record struct Weight(int Factor, int Offset);

    internal required H264Sequence Sequence { get; init; }

    internal required H264PictureSet Set { get; init; }

    internal int SetId { get; private set; }

    internal bool IsKey { get; private set; }

    /// <summary>Whether others may be made from the picture.</summary>
    internal bool IsReference { get; private set; }

    internal int First { get; private set; }

    internal H264SliceKind Kind { get; private set; }

    internal int FrameNumber { get; private set; }

    /// <summary>Whether the picture is one of the two fields of a frame.</summary>
    internal bool IsField { get; private set; }

    internal bool IsBottom { get; private set; }

    /// <summary>Whether each pair of macroblocks of the frame may be one of fields.</summary>
    internal bool IsAdaptive => Sequence.IsAdaptive && !IsField;

    internal int KeyId { get; private set; }

    internal int Order { get; private set; }

    internal int OrderFromTopToBottom { get; private set; }

    internal int OrderDelta { get; private set; }

    internal bool IsSpare { get; private set; }

    /// <summary>Whether motion that is not told follows from that beside it, and not from that of another picture.</summary>
    internal bool IsDirectSpatial { get; private set; }

    internal int[] References { get; } = [0, 0];

    internal List<Command>[] Orders { get; } =
    [
        [],
        [],
    ];

    /// <summary>Whether the slice tells the weights of its references.</summary>
    internal bool HasWeights { get; private set; }

    /// <summary>By how many bits what was weighted is shifted, for the brightness and for the colours.</summary>
    internal int[] WeightShifts { get; } = [0, 0];

    /// <summary>For both lists the weights of each reference, three for each.</summary>
    internal Weight[][] Weights { get; } =
    [
        [],
        [],
    ];

    /// <summary>Whether a key picture stays as one of the long term.</summary>
    internal bool IsKeyLongTerm { get; private set; }

    /// <summary>What is done with the pictures that are held; null when the oldest one goes.</summary>
    internal List<Command>? Marks { get; private set; }

    internal int Contexts { get; private set; }

    internal int Quantizer { get; private set; }

    /// <summary>1 when no edge is smoothed, 2 when those between slices are not.</summary>
    internal int Smoothing { get; private set; }

    internal int AlphaOffset { get; private set; }

    internal int BetaOffset { get; private set; }

    internal uint GroupCycle { get; private set; }

    /// <summary>Reads what stands before the macroblocks; the kind of the unit says whether it is a key picture.</summary>
    internal static H264Slice Read(H264Bits bits, int unitKind, int importance, H264Sequence?[] sequences, H264PictureSet?[] sets)
    {
        const int SwitchingP = 3,
            SwitchingI = 4;
        int first = bits.ReadUnsigned(int.MaxValue - 1),
            kind = bits.ReadUnsigned(9) % 5,
            setId = bits.ReadUnsigned(H264PictureSet.MostSets - 1);
        if (sets[setId] is not { } set || sequences[set.SequenceId] is not { } sequence)
            throw new MalformedFileException("A slice of H.264 comes without the sets that describe it.");
        if (kind is SwitchingP or SwitchingI)
            throw new UnsupportedFormatException("H.264 with pictures for switching between streams is not supported.");
        var slice = new H264Slice
        {
            Sequence = sequence,
            Set = set,
            SetId = setId,
            First = first,
            Kind = (H264SliceKind)kind,
            IsKey = unitKind == KeyUnit,
            IsReference = importance != 0,
            FrameNumber = (int)bits.Read(sequence.FrameNumberBits),
        };
        if (!sequence.HasOnlyFrames)
        {
            slice.IsField = bits.ReadFlag();
            slice.IsBottom = slice.IsField && bits.ReadFlag();
        }

        if (slice.IsKey)
            slice.KeyId = bits.ReadUnsigned(65535);
        bool hasDeltas = set.HasOrderDeltas && !slice.IsField;
        if (sequence.OrderKind == 0)
        {
            slice.Order = (int)bits.Read(sequence.OrderBits);
            slice.OrderFromTopToBottom = hasDeltas ? bits.ReadSigned() : 0;
        }
        else if (sequence.OrderKind == 1 && !sequence.HasNoOrderDeltas)
        {
            slice.OrderDelta = bits.ReadSigned();
            slice.OrderFromTopToBottom = hasDeltas ? bits.ReadSigned() : 0;
        }

        slice.IsSpare = set.TellsLeftOut && bits.ReadUnsigned(127) > 0;
        if (slice.Kind == H264SliceKind.B)
            slice.IsDirectSpatial = bits.ReadFlag();
        slice.ReadReferences(bits);
        if (slice.IsReference)
            slice.ReadMarks(bits);
        if (set.IsArithmetic && slice.Kind != H264SliceKind.I)
            slice.Contexts = bits.ReadUnsigned(2) + 1;
        slice.Quantizer = set.Quantizer + bits.ReadSigned();
        if (slice.Quantizer is > 51 || slice.Quantizer < -6 * (sequence.Depth - 8))
            throw new MalformedFileException("The quantizer of a slice of H.264 is out of its range.");
        if (set.TellsSmoothing)
        {
            slice.Smoothing = bits.ReadUnsigned(2);
            if (slice.Smoothing != 1)
                (slice.AlphaOffset, slice.BetaOffset) = (bits.ReadSigned(-6, 6) * 2, bits.ReadSigned(-6, 6) * 2);
        }

        int units = sequence.Columns * (sequence.HasOnlyFrames ? sequence.Rows : sequence.Rows / 2);
        slice.GroupCycle = set.Groups is null ? 0 : bits.Read(set.Groups.CycleBits(units));
        return slice;
    }

    private void ReadReferences(H264Bits bits)
    {
        if (Kind == H264SliceKind.I)
            return;
        int lists = Kind == H264SliceKind.B ? 2 : 1,
            most = IsField ? 32 : 16;
        bool isTold = bits.ReadFlag();
        for (int list = 0; list < lists; list++)
            References[list] = isTold ? bits.ReadUnsigned(most - 1) + 1 : Math.Min(Set.References[list], most);
        for (int list = 0; list < lists; list++)
        {
            if (!bits.ReadFlag())
                continue;
            const int End = 3;
            for (int kind = bits.ReadUnsigned(End); kind != End; kind = bits.ReadUnsigned(End))
            {
                if (Orders[list].Count > most)
                    throw new MalformedFileException("A slice of H.264 orders more references than it has.");
                Orders[list].Add(new Command(kind, bits.ReadUnsigned(int.MaxValue - 1), 0));
            }
        }

        if (Kind == H264SliceKind.B ? Set.WeightsOfBoth == 1 : Set.HasWeights)
            ReadWeights(bits, lists);
    }

    private void ReadWeights(H264Bits bits, int lists)
    {
        HasWeights = true;
        bool hasColors = Sequence.Chroma != 0;
        int scale = Sequence.Depth - 8;
        WeightShifts[0] = bits.ReadUnsigned(7);
        WeightShifts[1] = hasColors ? bits.ReadUnsigned(7) : 0;
        for (int list = 0; list < lists; list++)
        {
            Weights[list] = new Weight[References[list] * 3];
            for (int i = 0; i < References[list]; i++)
            {
                bool isTold = bits.ReadFlag();
                Weights[list][i * 3] = isTold ? Read() : new Weight(1 << WeightShifts[0], 0);
                isTold = hasColors && bits.ReadFlag();
                for (int color = 1; color <= 2; color++)
                    Weights[list][i * 3 + color] = isTold ? Read() : new Weight(1 << WeightShifts[1], 0);
            }
        }

        Weight Read() => new(bits.ReadSigned(-128, 127), bits.ReadSigned(-128, 127) << scale);
    }

    private void ReadMarks(H264Bits bits)
    {
        const int MostMarks = 66;
        if (IsKey)
        {
            bits.Skip(1);
            IsKeyLongTerm = bits.ReadFlag();
            return;
        }

        if (!bits.ReadFlag())
            return;
        Marks = [];
        for (int kind = bits.ReadUnsigned(6); kind != 0; kind = bits.ReadUnsigned(6))
        {
            if (Marks.Count > MostMarks)
                throw new MalformedFileException("A picture of H.264 has too many commands for the ones that are held.");
            int one = kind is 1 or 2 or 3 or 4 or 6 ? bits.ReadUnsigned(int.MaxValue - 1) : 0,
                two = kind == 3 ? bits.ReadUnsigned(int.MaxValue - 1) : 0;
            Marks.Add(new Command(kind, one, two));
        }
    }
}
