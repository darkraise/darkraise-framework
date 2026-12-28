using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.WebP;

namespace Darkraise.Video.Vp8;

/// <summary>What the header of a frame says, and what stays for the frames behind it (RFC 6386, 9).</summary>
internal sealed class Vp8Header
{
    internal const int Segments = 4,
        VectorValues = 19;

    private const int KeyBytes = 7,
        TagBytes = 3;

    // How likely each bit of a movement is 0 at first, and how likely that stays as it is.
    private static readonly byte[] s_vectors =
    [
        162,
        128,
        225,
        146,
        172,
        147,
        214,
        39,
        156,
        128,
        129,
        132,
        75,
        145,
        178,
        206,
        239,
        254,
        254,
        164,
        128,
        204,
        170,
        119,
        235,
        140,
        230,
        228,
        128,
        130,
        130,
        74,
        148,
        180,
        203,
        236,
        254,
        254,
    ];

    private static readonly byte[] s_vectorChanges =
    [
        237,
        246,
        253,
        253,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        250,
        250,
        252,
        254,
        254,
        231,
        243,
        245,
        253,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        254,
        251,
        251,
        254,
        254,
        254,
    ];

    private int _version;
    private Odds? _kept;

    /// <summary>How likely each bit is 0.</summary>
    internal Odds Now { get; private set; } = new();

    internal bool IsKey { get; private set; }

    internal bool IsShown { get; private set; }

    internal int Width { get; private set; }

    internal int Height { get; private set; }

    /// <summary>Whether what lies between two pixels is found from two of them, and not six.</summary>
    internal bool IsBilinear => _version is 1 or 2 or 3;

    /// <summary>Whether the colours move by whole pixels only.</summary>
    internal bool IsWhole => _version == 3;

    internal bool HasSegments { get; private set; }

    internal bool HasMap { get; private set; }

    internal byte[] SegmentOdds { get; } = [255, 255, 255];

    internal bool IsFilterSimple { get; private set; }

    internal int Level { get; private set; }

    internal int Sharpness { get; private set; }

    internal bool HasDeltas { get; private set; }

    /// <summary>By which picture a block is made from, and by how it is made from it.</summary>
    internal int[] ReferenceDeltas { get; } = new int[4];

    internal int[] ModeDeltas { get; } = new int[4];

    internal Vp8QuantMatrix[] Steps { get; } = new Vp8QuantMatrix[Segments];

    internal int[] SegmentLevels { get; } = new int[Segments];

    /// <summary>What the picture becomes: the last one, the golden one, the alternative one.</summary>
    internal bool IsLast { get; private set; }

    internal bool IsGolden { get; private set; }

    internal bool IsAlternative { get; private set; }

    /// <summary>1 when the last picture becomes the golden one, 2 when the alternative one does.</summary>
    internal int ToGolden { get; private set; }

    /// <summary>1 when the last picture becomes the alternative one, 2 when the golden one does.</summary>
    internal int ToAlternative { get; private set; }

    /// <summary>By picture, whether movements from it go the other way.</summary>
    internal bool[] AreTurned { get; } = new bool[4];

    /// <summary>How likely a block has values, or -1 when every block has.</summary>
    internal int SkipOdds { get; private set; }

    internal int IntraOdds { get; private set; }

    internal int LastOdds { get; private set; }

    internal int GoldenOdds { get; private set; }

    /// <summary>Where the values of the rows are, which take turns.</summary>
    internal BoolReader[] Parts { get; private set; } = [];

    private bool _isAbsolute;
    private readonly int[] _segmentSteps = new int[Segments];

    internal static bool IsKeyFrame(ReadOnlySpan<byte> packet) => packet.Length >= TagBytes + KeyBytes && (packet[0] & 1) == 0;

    /// <summary>Reads the size of a key frame.</summary>
    internal static (int Width, int Height) SizeOf(ReadOnlySpan<byte> packet) =>
        ((packet[6] | packet[7] << 8) & 0x3FFF, (packet[8] | packet[9] << 8) & 0x3FFF);

    /// <summary>Reads the header of a frame; false when it is damaged.</summary>
    /// <param name="data">What holds the frame.</param>
    /// <param name="length">How long it is.</param>
    /// <param name="bits">The bits behind the header.</param>
    internal bool TryRead(byte[] data, int length, out BoolReader bits)
    {
        bits = default;
        if (length < TagBytes)
            return false;
        int tag = data[0] | data[1] << 8 | data[2] << 16,
            first = tag >> 5,
            at = TagBytes;
        IsKey = (tag & 1) == 0;
        _version = tag >> 1 & 7;
        IsShown = (tag >> 4 & 1) != 0;
        if (IsKey)
        {
            if (length < TagBytes + KeyBytes || data[3] != 0x9D || data[4] != 0x01 || data[5] != 0x2A)
                return false;
            (Width, Height) = SizeOf(data);
            at += KeyBytes;
            Restart();
        }

        if (Width == 0 || Height == 0 || first > length - at)
            return false;
        bits = new BoolReader(data, at, first);
        if (IsKey)
        {
            // The space of the colours, and whether values may pass what a pixel can have. No decoder heeds them.
            bits.ReadNumber(2);
        }

        ReadSegments(ref bits);
        ReadFilter(ref bits);
        if (!TryFindParts(data, at + first, length, 1 << bits.ReadNumber(2)))
            return false;
        ReadSteps(ref bits);
        ReadPictures(ref bits);
        _kept = bits.Read() ? null : Now.Copy();
        IsLast = IsKey || bits.Read();
        for (int i = 0; i < Now.Values.Length; i++)
        {
            if (bits.Read(Vp8Tables.CoefficientUpdateProbabilities[i]))
                Now.Values[i] = (byte)bits.ReadNumber(8);
        }

        SkipOdds = bits.Read() ? bits.ReadNumber(8) : -1;
        if (!IsKey)
            ReadOdds(ref bits);
        return !bits.IsOver;
    }

    /// <summary>Ends a frame, whose changes may be for itself only.</summary>
    internal void Finish()
    {
        Now = _kept ?? Now;
        _kept = null;
    }

    private void Restart()
    {
        Now = new Odds();
        _isAbsolute = false;
        Array.Clear(_segmentSteps);
        Array.Clear(SegmentLevels);
        Array.Clear(ReferenceDeltas);
        Array.Clear(ModeDeltas);
        Array.Clear(AreTurned);
    }

    private void ReadSegments(ref BoolReader bits)
    {
        HasMap = false;
        HasSegments = bits.Read();
        if (!HasSegments)
            return;
        HasMap = bits.Read();
        if (bits.Read())
        {
            _isAbsolute = bits.Read();
            for (int i = 0; i < Segments; i++)
                _segmentSteps[i] = bits.Read() ? bits.ReadSigned(7) : 0;
            for (int i = 0; i < Segments; i++)
                SegmentLevels[i] = bits.Read() ? bits.ReadSigned(6) : 0;
        }

        for (int i = 0; HasMap && i < SegmentOdds.Length; i++)
            SegmentOdds[i] = bits.Read() ? (byte)bits.ReadNumber(8) : (byte)255;
    }

    private void ReadFilter(ref BoolReader bits)
    {
        IsFilterSimple = bits.Read();
        Level = bits.ReadNumber(6);
        Sharpness = bits.ReadNumber(3);
        HasDeltas = bits.Read();
        if (!HasDeltas || !bits.Read())
            return;
        foreach (int[] deltas in (int[][])[ReferenceDeltas, ModeDeltas])
        {
            for (int i = 0; i < deltas.Length; i++)
                deltas[i] = bits.Read() ? bits.ReadSigned(6) : deltas[i];
        }
    }

    /// <summary>Tells how strongly the edges of a block are smoothed.</summary>
    /// <param name="segment">Its segment.</param>
    /// <param name="reference">Which picture it is made from; 0 for none.</param>
    /// <param name="mode">0 for a block made of parts within the picture, 1 to 3 for a movement of none, of one and of several.</param>
    internal int LevelOf(int segment, int reference, int mode)
    {
        int level = Level;
        if (HasSegments)
            level = Math.Clamp(_isAbsolute ? SegmentLevels[segment] : level + SegmentLevels[segment], 0, 63);
        if (!HasDeltas)
            return level;
        level += ReferenceDeltas[reference];
        if (reference != 0 || mode == 0)
            level += ModeDeltas[mode];
        return Math.Clamp(level, 0, 63);
    }

    // The lengths of all parts but the last stand before the first.
    private bool TryFindParts(byte[] data, int at, int end, int count)
    {
        const int LengthBytes = 3;
        int next = at + LengthBytes * (count - 1);
        if (next > end)
            return false;
        Parts = new BoolReader[count];
        for (int i = 0; i < count; i++, at += LengthBytes)
        {
            int length = i == count - 1 ? end - next : data[at] | data[at + 1] << 8 | data[at + 2] << 16;
            if (length > end - next)
                return false;
            Parts[i] = new BoolReader(data, next, length);
            next += length;
        }

        return true;
    }

    private void ReadSteps(ref BoolReader bits)
    {
        const int Most = 127,
            MostOfColour = 117;
        int step = bits.ReadNumber(7);
        Span<int> deltas = stackalloc int[5];
        for (int i = 0; i < deltas.Length; i++)
            deltas[i] = bits.Read() ? bits.ReadSigned(4) : 0;
        for (int i = 0; i < Segments; i++)
        {
            int own =
                !HasSegments ? step
                : _isAbsolute ? _segmentSteps[i]
                : step + _segmentSteps[i];
            own = Math.Clamp(own, 0, Most);
            Steps[i] = new Vp8QuantMatrix(
                Vp8Tables.DcTable[Math.Clamp(own + deltas[0], 0, Most)],
                Vp8Tables.AcTable[own],
                2 * Vp8Tables.DcTable[Math.Clamp(own + deltas[1], 0, Most)],
                Math.Max(Vp8Tables.AcTable[Math.Clamp(own + deltas[2], 0, Most)] * 155 / 100, 8),
                Vp8Tables.DcTable[Math.Clamp(own + deltas[3], 0, MostOfColour)],
                Vp8Tables.AcTable[Math.Clamp(own + deltas[4], 0, Most)],
                0
            );
        }
    }

    private void ReadPictures(ref BoolReader bits)
    {
        (IsGolden, IsAlternative, ToGolden, ToAlternative) = (true, true, 0, 0);
        if (IsKey)
            return;
        (IsGolden, IsAlternative) = (bits.Read(), bits.Read());
        if (!IsGolden)
            ToGolden = bits.ReadNumber(2);
        if (!IsAlternative)
            ToAlternative = bits.ReadNumber(2);
        (AreTurned[2], AreTurned[3]) = (bits.Read(), bits.Read());
    }

    private void ReadOdds(ref BoolReader bits)
    {
        (IntraOdds, LastOdds, GoldenOdds) = (bits.ReadNumber(8), bits.ReadNumber(8), bits.ReadNumber(8));
        foreach (byte[] odds in (byte[][])[Now.Modes, Now.ColourModes])
        {
            bool isNew = bits.Read();
            for (int i = 0; isNew && i < odds.Length; i++)
                odds[i] = (byte)bits.ReadNumber(8);
        }

        for (int i = 0; i < s_vectorChanges.Length; i++)
        {
            if (bits.Read(s_vectorChanges[i]))
                Now.Vectors[i] = (byte)Math.Max(bits.ReadNumber(7) << 1, 1);
        }
    }

    /// <summary>How likely bits are 0, of 256.</summary>
    internal sealed class Odds
    {
        internal byte[] Values { get; private init; } = Vp8Tables.CoefficientProbabilities.ToArray();

        internal byte[] Vectors { get; private init; } = [.. s_vectors];

        internal byte[] Modes { get; private init; } = [112, 86, 140, 37];

        internal byte[] ColourModes { get; private init; } = [162, 101, 204];

        internal Odds Copy() =>
            new()
            {
                Values = [.. Values],
                Vectors = [.. Vectors],
                Modes = [.. Modes],
                ColourModes = [.. ColourModes],
            };
    }
}
