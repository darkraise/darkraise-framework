using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Video.H264;

/// <summary>What holds for a sequence of pictures (ITU-T H.264, 7.3.2.1.1).</summary>
internal sealed class H264Sequence
{
    internal const int MostSets = 32;

    // What the levels allow the decoder to hold, in macroblocks (table A-1).
    private static readonly (int Level, int Macroblocks)[] s_buffers =
    [
        (10, 396),
        (11, 900),
        (20, 2376),
        (21, 4752),
        (30, 8100),
        (31, 18000),
        (32, 20480),
        (41, 32768),
        (42, 34816),
        (50, 110400),
        (52, 184320),
        (62, 696320),
    ];

    private const int MostFrames = 16;

    private H264Sequence() { }

    internal int Id { get; private init; }

    /// <summary>How many colours are sampled: 0 for none, 1 to 3 for 4:2:0, 4:2:2 and 4:4:4.</summary>
    internal int Chroma { get; private set; } = 1;

    internal int Depth { get; private set; } = 8;

    /// <summary>Whether macroblocks with the finest quantizer are kept without loss.</summary>
    internal bool CanBypass { get; private set; }

    /// <summary>The weights of the coefficients, row by row: six of 16 and six of 64.</summary>
    internal byte[]?[] Scales { get; private set; } = new byte[12][];

    internal int FrameNumberBits { get; private set; }

    internal int OrderKind { get; private set; }

    internal int OrderBits { get; private set; }

    internal bool HasNoOrderDeltas { get; private set; }

    internal int OrderOfOthers { get; private set; }

    internal int OrderFromTopToBottom { get; private set; }

    internal int[] OrderOfReferences { get; private set; } = [];

    internal int References { get; private set; }

    internal bool MayLeaveFramesOut { get; private set; }

    /// <summary>How many macroblocks a row has.</summary>
    internal int Columns { get; private set; }

    /// <summary>How many rows of macroblocks a frame has.</summary>
    internal int Rows { get; private set; }

    internal bool HasOnlyFrames { get; private set; }

    /// <summary>Whether each pair of macroblocks may be one of fields.</summary>
    internal bool IsAdaptive { get; private set; }

    /// <summary>Whether motion that is not told is the same for all of 8 by 8 pixels.</summary>
    internal bool HasCoarseDirect { get; private set; }

    internal int CropLeft { get; private set; }

    internal int CropTop { get; private set; }

    internal int Width { get; private set; }

    internal int Height { get; private set; }

    internal CicpColour? Color { get; private set; }

    /// <summary>How many frames are held for others or until they are shown.</summary>
    internal int Held { get; private set; }

    /// <summary>How many frames at most come before one that is shown earlier.</summary>
    internal int Reordered { get; private set; }

    internal bool IsPictureLike(H264Sequence other) =>
        (Chroma, Depth, Columns, Rows, Width, Height, CropLeft, CropTop, Held)
        == (
            other.Chroma,
            other.Depth,
            other.Columns,
            other.Rows,
            other.Width,
            other.Height,
            other.CropLeft,
            other.CropTop,
            other.Held
        );

    internal static H264Sequence Read(H264Bits bits)
    {
        const int MostSide = 4096;
        int profile = (int)bits.Read(8),
            rules = (int)bits.Read(8),
            level = (int)bits.Read(8);
        var sequence = new H264Sequence { Id = bits.ReadUnsigned(MostSets - 1) };
        if (profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
            sequence.ReadHigh(bits);
        sequence.FrameNumberBits = bits.ReadUnsigned(12) + 4;
        sequence.ReadOrder(bits);
        sequence.References = bits.ReadUnsigned(MostFrames);
        sequence.MayLeaveFramesOut = bits.ReadFlag();
        sequence.Columns = bits.ReadUnsigned(MostSide - 1) + 1;
        int rows = bits.ReadUnsigned(MostSide - 1) + 1;
        sequence.HasOnlyFrames = bits.ReadFlag();
        sequence.Rows = sequence.HasOnlyFrames ? rows : rows * 2;
        sequence.IsAdaptive = !sequence.HasOnlyFrames && bits.ReadFlag();
        sequence.HasCoarseDirect = bits.ReadFlag();
        sequence.ReadCrop(bits);

        // The level 1b is told by a flag in the older profiles.
        bool isLevel1b = level == 11 && (rules & 0x10) != 0 && profile is 66 or 77 or 88;
        int macroblocks = s_buffers[^1].Macroblocks;
        foreach ((int next, int count) in s_buffers)
        {
            if (level > next && !isLevel1b)
                continue;
            macroblocks = count;
            break;
        }

        int held = Math.Min(macroblocks / (sequence.Columns * sequence.Rows), MostFrames);
        bool hasOnlyIntra = (rules & 0x10) != 0 && profile is 44 or 86 or 100 or 110 or 122 or 244;
        if (hasOnlyIntra)
            held = 0;
        (sequence.Held, sequence.Reordered) = (held, sequence.OrderKind == 2 ? 0 : held);
        if (bits.ReadFlag())
            sequence.ReadUsability(bits);
        // Not even the highest level allows more.
        int most = Math.Clamp(s_buffers[^1].Macroblocks / (sequence.Columns * sequence.Rows), 1, MostFrames);
        sequence.References = Math.Min(sequence.References, most);
        sequence.Held = Math.Min(Math.Max(sequence.Held, Math.Max(sequence.References, 1)), most);
        sequence.Reordered = Math.Min(sequence.Reordered, sequence.Held);
        return sequence;
    }

    private void ReadHigh(H264Bits bits)
    {
        Chroma = bits.ReadUnsigned(3);
        if (Chroma == 3 && bits.ReadFlag())
            throw new UnsupportedFormatException("H.264 whose colours are pictures of their own is not supported.");
        int luma = bits.ReadUnsigned(6) + 8,
            chroma = bits.ReadUnsigned(6) + 8;
        if (luma != chroma && Chroma != 0)
            throw new UnsupportedFormatException("H.264 whose colours have other depths than the brightness is not supported.");
        Depth = luma;
        CanBypass = bits.ReadFlag();
        if (bits.ReadFlag())
            Scales = ReadScales(bits, Chroma == 3 ? 12 : 8, null);
    }

    /// <summary>
    /// Reads the weights that a set tells. A list that it leaves out is like the one before it of the same kind; the first of each
    /// kind is that of the sequence, or the usual one.
    /// </summary>
    internal static byte[]?[] ReadScales(H264Bits bits, int count, byte[]?[]? sequence)
    {
        var scales = new byte[]?[12];
        for (int i = 0; i < 12; i++)
        {
            bool isLarge = i >= 6;
            byte[]? told = i < count && bits.ReadFlag() ? ReadScale(bits, isLarge ? 64 : 16) : null;
            bool isFirst = isLarge ? i < 8 : i % 3 == 0;
            byte[] usual = Usual(i);
            // An empty list says that the usual one is meant.
            scales[i] = told is null
                ? isFirst
                    ? sequence?[i] ?? usual
                    : scales[isLarge ? i - 2 : i - 1]
                : told.Length == 0
                    ? usual
                    : told;
        }

        return scales;
    }

    private static byte[] Usual(int list) =>
        (
            list < 3 ? H264Tables.IntraScale4
            : list < 6 ? H264Tables.InterScale4
            : list % 2 == 0 ? H264Tables.IntraScale8
            : H264Tables.InterScale8
        ).ToArray();

    private static byte[] ReadScale(H264Bits bits, int size)
    {
        var scale = new byte[size];
        int last = 8,
            next = 8;
        for (int i = 0; i < size; i++)
        {
            if (next != 0)
            {
                next = (last + bits.ReadSigned(-128, 127) + 256) % 256;
                if (i == 0 && next == 0)
                    return [];
            }

            last = next == 0 ? last : next;
            scale[i] = (byte)last;
        }

        return scale;
    }

    private void ReadOrder(H264Bits bits)
    {
        OrderKind = bits.ReadUnsigned(2);
        if (OrderKind == 0)
        {
            OrderBits = bits.ReadUnsigned(12) + 4;
            return;
        }

        if (OrderKind == 2)
            return;
        HasNoOrderDeltas = bits.ReadFlag();
        OrderOfOthers = bits.ReadSigned();
        OrderFromTopToBottom = bits.ReadSigned();
        OrderOfReferences = new int[bits.ReadUnsigned(255)];
        for (int i = 0; i < OrderOfReferences.Length; i++)
            OrderOfReferences[i] = bits.ReadSigned();
    }

    private void ReadCrop(H264Bits bits)
    {
        long width = Columns * 16L,
            height = Rows * 16L;
        if (bits.ReadFlag())
        {
            int across = Chroma is 1 or 2 ? 2 : 1,
                down = (Chroma == 1 ? 2 : 1) * (HasOnlyFrames ? 1 : 2);
            long left = (long)bits.ReadUnsigned() * across,
                right = (long)bits.ReadUnsigned() * across,
                top = (long)bits.ReadUnsigned() * down,
                bottom = (long)bits.ReadUnsigned() * down;
            if (left + right >= width || top + bottom >= height)
                throw new MalformedFileException("Nothing of the pictures of H.264 is shown.");
            (CropLeft, CropTop) = ((int)left, (int)top);
            (width, height) = (width - left - right, height - top - bottom);
        }

        (Width, Height) = ((int)width, (int)height);
    }

    // What the set tells for showing the pictures (E.1.1).
    private void ReadUsability(H264Bits bits)
    {
        const uint OwnShape = 255;
        const int Untold = 2;
        if (bits.ReadFlag() && bits.Read(8) == OwnShape)
            bits.Skip(32);
        if (bits.ReadFlag())
            bits.Skip(1);
        if (bits.ReadFlag())
        {
            bits.Skip(3);
            bool isFull = bits.ReadFlag();
            bool isTold = bits.ReadFlag();
            if (isTold)
                Color = new CicpColour((int)bits.Read(8), (int)bits.Read(8), (int)bits.Read(8), isFull);
            else if (isFull)
                Color = new CicpColour(Untold, Untold, Untold, true);
        }

        if (bits.ReadFlag())
        {
            bits.ReadUnsigned();
            bits.ReadUnsigned();
        }

        if (bits.ReadFlag())
            bits.Skip(65);
        bool hasFirstRate = SkipRates(bits),
            hasSecondRate = SkipRates(bits);
        if (hasFirstRate || hasSecondRate)
            bits.Skip(1);
        bits.Skip(1);
        // Some sets end before what they announce; what was read holds.
        if (!bits.HasMore || !bits.ReadFlag())
            return;
        bits.Skip(1);
        for (int i = 0; i < 4; i++)
            bits.ReadUnsigned();
        int reordered = (int)Math.Min(bits.ReadUnsigned(), MostFrames),
            held = (int)Math.Min(bits.ReadUnsigned(), MostFrames);
        (Held, Reordered) = (Math.Max(held, reordered), reordered);
    }

    private static bool SkipRates(H264Bits bits)
    {
        if (!bits.ReadFlag())
            return false;
        int count = bits.ReadUnsigned(31) + 1;
        bits.Skip(8);
        for (int i = 0; i < count; i++)
        {
            bits.ReadUnsigned();
            bits.ReadUnsigned();
            bits.Skip(1);
        }

        bits.Skip(20);
        return true;
    }
}
