using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Video.Vp9;

/// <summary>What stands before the values of a frame, and what of it stays for those behind.</summary>
/// <remarks>After vp9_decodeframe.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9Header
{
    internal const int Segments = 8,
        ChosenFilter = 4,
        ChosenTransform = 4;

    /// <summary>What a segment can have of its own, as <see cref="ValueOf"/> takes it.</summary>
    internal const int OwnStep = 0,
        OwnLevel = 1,
        OwnReference = 2,
        IsLeftOut = 3;

    private readonly int[] _segmentValues = new int[Segments * 4];
    private readonly bool[] _hasSegmentValue = new bool[Segments * 4];

    /// <summary>Which of the pictures that are kept is only shown again; -1 when a frame follows.</summary>
    internal int Shown { get; set; }

    internal bool IsKey { get; set; }

    internal bool IsShown { get; set; }

    /// <summary>Whether the frame needs nothing that was learned from those before.</summary>
    internal bool IsResilient { get; set; }

    /// <summary>Whether the frame needs no other, though it is no key frame.</summary>
    internal bool IsWithinOnly { get; set; }

    /// <summary>Whether the frame needs no other.</summary>
    internal bool IsStill => IsKey || IsWithinOnly;

    internal bool WasKey { get; set; }

    internal bool WasWithinOnly { get; set; }

    internal int Width { get; set; }

    internal int Height { get; set; }

    internal Vp9Format Format { get; set; } = new(8, true, true);

    internal CicpColour? Color { get; set; }

    /// <summary>Which of the kept pictures become this one, a bit for each.</summary>
    internal int Kept { get; set; }

    /// <summary>Which of the kept pictures the frame is made from: the last, the golden and the alternative one.</summary>
    internal int[] References { get; } = new int[3];

    /// <summary>Whether a picture is shown later than this one, by the number of the reference; the first stands for none.</summary>
    internal bool[] IsLater { get; } = new bool[4];

    internal bool HasFinePrecision { get; set; }

    /// <summary>The filter between samples: 0 usual, 1 smooth, 2 sharp, 3 bilinear; 4 when each block says.</summary>
    internal int Filter { get; set; }

    internal bool KeepsOdds { get; set; }

    internal bool Learns { get; set; }

    /// <summary>Which odds the frame begins with.</summary>
    internal int Odds { get; set; }

    /// <summary>Whether all odds are as at the beginning (3), or those of <see cref="OddsToReset"/> (2).</summary>
    internal int Reset { get; set; }

    internal int OddsToReset { get; set; }

    /// <summary>Whether what was learned before does not count for this frame.</summary>
    internal bool IsFresh => IsStill || IsResilient;

    internal int Level { get; set; }

    internal int Sharpness { get; set; }

    internal bool HasLevelChanges { get; set; }

    internal int[] ReferenceLevels { get; } = new int[4];

    internal int[] ModeLevels { get; } = new int[2];

    internal int Step { get; set; }

    internal int MeanStep { get; set; }

    internal int ColourMeanStep { get; set; }

    internal int ColourStep { get; set; }

    internal bool IsLossless => (Step | MeanStep | ColourMeanStep | ColourStep) == 0;

    internal bool HasSegments { get; set; }

    internal bool ChangesSegments { get; set; }

    internal bool GuessesSegments { get; set; }

    internal byte[] SegmentOdds { get; } = new byte[7];

    internal byte[] GuessOdds { get; } = new byte[3];

    internal bool AreSegmentValuesWhole { get; set; }

    /// <summary>How often the picture is halved into tiles beside each other.</summary>
    internal int TileColumns { get; set; }

    internal int TileRows { get; set; }

    /// <summary>How many bytes the odds of the frame take.</summary>
    internal int OddsLength { get; set; }

    internal int Columns => (Width + 7) / 8;

    internal int Rows => (Height + 7) / 8;

    /// <summary>Reads the beginning of a frame.</summary>
    /// <param name="bits">The frame.</param>
    /// <param name="kept">The pictures that are kept, of which it may name some.</param>
    /// <param name="limits">Which sizes are refused.</param>
    /// <param name="isLost">Whether frames before are missing.</param>
    /// <exception cref="MalformedFileException">The header is damaged, or needs a picture that is missing.</exception>
    internal void Read(ref HeaderBits bits, Vp9Reference?[] kept, VideoLimits limits, bool isLost)
    {
        (WasKey, WasWithinOnly) = (IsKey, IsWithinOnly);
        if (bits.Read(2) != 2)
            throw Damaged();
        int profile = bits.Read(1);
        profile |= bits.Read(1) << 1;
        if (profile == 3 && bits.Read())
            throw Damaged();
        Shown = -1;
        if (bits.Read())
        {
            Shown = bits.Read(3);
            return;
        }

        IsKey = !bits.Read();
        IsShown = bits.Read();
        IsResilient = bits.Read();
        if (IsKey)
        {
            ReadMark(ref bits);
            ReadFormat(ref bits, profile);
            Kept = 0xFF;
            ReadSize(ref bits, limits);
        }
        else
        {
            IsWithinOnly = !IsShown && bits.Read();
            Reset = IsResilient ? 0 : bits.Read(2);
            if (IsWithinOnly)
            {
                ReadMark(ref bits);
                if (profile > 0)
                {
                    ReadFormat(ref bits, profile);
                }
                else
                {
                    Format = new Vp9Format(8, true, true);
                    // Red, green and blue would need as many samples each.
                    if (Color?.Matrix == 0)
                        Color = null;
                }

                Kept = bits.Read(8);
                ReadSize(ref bits, limits);
            }
            else
            {
                if (isLost)
                    throw Damaged();
                Kept = bits.Read(8);
                for (int i = 0; i < 3; i++)
                    (References[i], IsLater[i + 1]) = (bits.Read(3), bits.Read());
                ReadSize(ref bits, kept, limits);
                HasFinePrecision = bits.Read();
                Filter = bits.Read()
                    ? ChosenFilter
                    : bits.Read(2) switch
                    {
                        0 => 1,
                        1 => 0,
                        int other => other,
                    };
            }
        }

        KeepsOdds = !IsResilient && bits.Read();
        Learns = !IsResilient && !bits.Read();
        Odds = OddsToReset = bits.Read(2);
        if (IsFresh)
            Forget();
        ReadLevels(ref bits);
        Step = bits.Read(8);
        MeanStep = ReadChange(ref bits);
        ColourMeanStep = ReadChange(ref bits);
        ColourStep = ReadChange(ref bits);
        ReadSegments(ref bits);
        ReadTiles(ref bits);
        OddsLength = bits.Read(16);
        if (OddsLength == 0)
            throw Damaged();
    }

    /// <summary>Gives a segment a value of its own, or takes it away.</summary>
    internal void SetValue(int segment, int what, int? value)
    {
        _hasSegmentValue[4 * segment + what] = value is not null;
        _segmentValues[4 * segment + what] = value ?? 0;
    }

    internal bool Has(int segment, int what) => HasSegments && _hasSegmentValue[4 * segment + what];

    internal int ValueOf(int segment, int what) => _segmentValues[4 * segment + what];

    /// <summary>The step of a segment, before the changes for its kinds of values.</summary>
    internal int StepOf(int segment)
    {
        if (!Has(segment, OwnStep))
            return Step;
        int value = ValueOf(segment, OwnStep);
        return Math.Clamp(AreSegmentValuesWhole ? value : Step + value, 0, 255);
    }

    private static MalformedFileException Damaged() => new("The header of a frame is damaged.");

    private static int ReadChange(ref HeaderBits bits) => bits.Read() ? bits.ReadSigned(4) : 0;

    private static void ReadMark(ref HeaderBits bits)
    {
        if (bits.Read(24) != 0x498342)
            throw Damaged();
    }

    internal void Forget()
    {
        Array.Clear(_hasSegmentValue);
        Array.Clear(_segmentValues);
        AreSegmentValuesWhole = false;
        ((ReadOnlySpan<int>)[1, 0, -1, -1]).CopyTo(ReferenceLevels);
        Array.Clear(ModeLevels);
        Array.Clear(IsLater);
        Odds = 0;
    }

    private void ReadFormat(ref HeaderBits bits, int profile)
    {
        int depth =
            profile < 2 ? 8
            : bits.Read() ? 12
            : 10;
        int space = bits.Read(3);
        bool isFull = true,
            isHalfWide = false,
            isHalfHigh = false;
        if (space == 7)
        {
            // Red, green and blue have as many samples each.
            if ((profile & 1) == 0 || bits.Read())
                throw Damaged();
        }
        else
        {
            isFull = bits.Read();
            isHalfWide = isHalfHigh = true;
            if ((profile & 1) != 0)
            {
                (isHalfWide, isHalfHigh) = (bits.Read(), bits.Read());
                if (isHalfWide && isHalfHigh || bits.Read())
                    throw Damaged();
            }
        }

        Format = new Vp9Format(depth, isHalfWide, isHalfHigh);
        // The numbers of ITU-T H.273.
        Color = space switch
        {
            1 or 3 => new CicpColour(6, 6, 6, isFull),
            2 => new CicpColour(1, 1, 1, isFull),
            4 => new CicpColour(7, 7, 7, isFull),
            5 => new CicpColour(9, 14, 9, isFull),
            7 => new CicpColour(1, 13, 0, isFull),
            _ => isFull ? new CicpColour(2, 2, 2, true) : null,
        };
    }

    private void ReadSize(ref HeaderBits bits, VideoLimits limits)
    {
        (int width, int height) = (bits.Read(16) + 1, bits.Read(16) + 1);
        limits.Check(width, height);
        (Width, Height) = (width, height);
        SkipShownSize(ref bits);
    }

    private void ReadSize(ref HeaderBits bits, Vp9Reference?[] kept, VideoLimits limits)
    {
        int same = 0;
        while (same < 3 && !bits.Read())
            same++;
        (int width, int height) =
            same < 3 && kept[References[same]] is { } other ? (other.Width, other.Height)
            : same < 3 ? throw Damaged()
            : (bits.Read(16) + 1, bits.Read(16) + 1);
        limits.Check(width, height);
        bool fits = false;
        foreach (int reference in References)
        {
            if (kept[reference] is not { } picture || picture.Format != Format)
                throw Damaged();
            fits |= Fits(picture, width, height);
        }

        if (!fits)
            throw Damaged();
        (Width, Height) = (width, height);
        SkipShownSize(ref bits);
    }

    /// <summary>Whether a picture of a size can be made from another, which may be twice as large or a sixteenth.</summary>
    internal static bool Fits(Vp9Reference picture, int width, int height) =>
        2 * width >= picture.Width
        && 2 * height >= picture.Height
        && width <= 16 * picture.Width
        && height <= 16 * picture.Height;

    // For which size a picture was meant says nothing of its samples.
    private static void SkipShownSize(ref HeaderBits bits)
    {
        if (bits.Read())
            bits.Read(32);
    }

    private void ReadLevels(ref HeaderBits bits)
    {
        Level = bits.Read(6);
        Sharpness = bits.Read(3);
        HasLevelChanges = bits.Read();
        if (!HasLevelChanges || !bits.Read())
            return;
        foreach (int[] levels in (int[][])[ReferenceLevels, ModeLevels])
        {
            for (int i = 0; i < levels.Length; i++)
            {
                if (bits.Read())
                    levels[i] = bits.ReadSigned(6);
            }
        }
    }

    private void ReadSegments(ref HeaderBits bits)
    {
        ChangesSegments = false;
        HasSegments = bits.Read();
        if (!HasSegments)
            return;
        ChangesSegments = bits.Read();
        if (ChangesSegments)
        {
            for (int i = 0; i < SegmentOdds.Length; i++)
                SegmentOdds[i] = ReadOdds(ref bits);
            GuessesSegments = bits.Read();
            for (int i = 0; i < GuessOdds.Length; i++)
                GuessOdds[i] = GuessesSegments ? ReadOdds(ref bits) : (byte)255;
        }

        if (!bits.Read())
            return;
        AreSegmentValuesWhole = bits.Read();
        for (int i = 0; i < _segmentValues.Length; i++)
        {
            _hasSegmentValue[i] = bits.Read();
            _segmentValues[i] = 0;
            if (!_hasSegmentValue[i])
                continue;
            _segmentValues[i] = (i & 3) switch
            {
                OwnStep => bits.ReadSigned(8),
                OwnLevel => bits.ReadSigned(6),
                OwnReference => bits.Read(2),
                _ => 0,
            };
        }

        static byte ReadOdds(ref HeaderBits bits) => bits.Read() ? (byte)bits.Read(8) : (byte)255;
    }

    /// <summary>Tells where a column of tiles begins, in steps of 8 pixels.</summary>
    internal int BorderOf(int tile) => BorderOf(tile, Columns, TileColumns);

    /// <summary>Tells in which column of tiles something is.</summary>
    internal int TileOf(int column)
    {
        int tile = 0;
        while (column >= BorderOf(tile + 1))
            tile++;
        return tile;
    }

    /// <summary>Tells where a tile begins of as many as doubling this often gives.</summary>
    internal static int BorderOf(int tile, int size, int bits) => Math.Min((tile * ((size + 7) / 8) >> bits) * 8, size);

    /// <summary>How often the columns of tiles can be doubled for the width.</summary>
    internal (int Least, int Most) TileLimits
    {
        get
        {
            int whole = (Columns + 7) / 8,
                least = 0,
                most = 1;
            while (64 << least < whole)
                least++;
            while (whole >> most >= 4)
                most++;
            return (least, most - 1);
        }
    }

    private void ReadTiles(ref HeaderBits bits)
    {
        (int least, int most) = TileLimits;
        TileColumns = least;
        while (TileColumns < most && bits.Read())
            TileColumns++;
        TileRows = bits.Read(1);
        if (TileRows != 0)
            TileRows += bits.Read(1);
    }
}
