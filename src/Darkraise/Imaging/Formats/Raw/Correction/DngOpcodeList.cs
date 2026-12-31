namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>Parses the opcode lists of a DNG (tags 51008, 51009 and 51022), which are big-endian in every file.</summary>
internal static class DngOpcodeList
{
    /// <summary>The most opcodes of one list, and the most rectangles of one bad-pixel list.</summary>
    public const int MaxOpcodes = 1024;

    private const uint NewestVersion = 0x01070100;
    private const uint OptionalFlag = 1;
    private const int MostDegree = 8;
    private const int MostTableEntries = 65536;

    private enum Opcode : uint
    {
        WarpRectilinear = 1,
        WarpFisheye = 2,
        FixVignetteRadial = 3,
        FixBadPixelsConstant = 4,
        FixBadPixelsList = 5,
        TrimBounds = 6,
        MapTable = 7,
        MapPolynomial = 8,
        GainMap = 9,
        DeltaPerRow = 10,
        DeltaPerColumn = 11,
        ScalePerRow = 12,
        ScalePerColumn = 13,
        WarpRectilinear2 = 14,
    }

    /// <summary>
    /// The corrections of one list, in order. An opcode that is unknown, or needs a later DNG version than 1.7.1, is left out
    /// when its flags call it optional and fails with <see cref="UnsupportedFormatException"/> otherwise. Positions count from
    /// the top-left of the picture the opcode gets, so from the new corner after a TrimBounds.
    /// </summary>
    /// <param name="data">The tag's bytes; not kept.</param>
    /// <param name="list">
    /// 1, 2 or 3: which list. Polynomials and deltas of the first count in stored samples, those of the others in parts of
    /// white.
    /// </param>
    /// <param name="channels">The channels of the picture the list will run on.</param>
    /// <exception cref="MalformedFileException">The list is cut short, or an opcode's parameters contradict themselves.</exception>
    /// <exception cref="ImageLimitExceededException">There are more than <see cref="MaxOpcodes"/>.</exception>
    public static IReadOnlyList<RawCorrection> Parse(ReadOnlySpan<byte> data, int list, int channels)
    {
        var reader = new OpcodeReader(data);
        uint count = reader.UInt32();
        if (count > MaxOpcodes)
            throw new ImageLimitExceededException($"An opcode list has {count} opcodes; the limit is {MaxOpcodes}.");

        var corrections = new List<RawCorrection>();
        double white = list == 1 ? 1 : ushort.MaxValue;
        bool replacesNextWarp = false;
        for (uint i = 0; i < count; i++)
        {
            var opcode = (Opcode)reader.UInt32();
            uint version = reader.UInt32();
            bool optional = (reader.UInt32() & OptionalFlag) != 0;
            var parameters = new OpcodeReader(reader.Take(reader.UInt32()));

            // An optional WarpRectilinear2 is followed by an older warp for readers that do not know it.
            bool replaced = replacesNextWarp && opcode is Opcode.WarpRectilinear or Opcode.WarpFisheye;
            replacesNextWarp = false;
            if (replaced)
                continue;

            if (version > NewestVersion || opcode is < Opcode.WarpRectilinear or > Opcode.WarpRectilinear2)
            {
                if (optional)
                    continue;
                throw new UnsupportedFormatException(
                    $"The DNG needs opcode {(uint)opcode} of version {version >> 24}.{(version >> 16) & 255}.{(version >> 8) & 255}, which is not supported."
                );
            }

            corrections.Add(Read(ref parameters, opcode, channels, white));
            if (parameters.Left != 0)
                throw Malformed(opcode, $"has {parameters.Left} bytes too many");
            replacesNextWarp = optional && opcode == Opcode.WarpRectilinear2;
        }

        return corrections;
    }

    private static RawCorrection Read(ref OpcodeReader parameters, Opcode opcode, int channels, double white)
    {
        switch (opcode)
        {
            case Opcode.WarpRectilinear:
            case Opcode.WarpFisheye:
            case Opcode.WarpRectilinear2:
                return ReadWarp(ref parameters, opcode, channels);
            case Opcode.FixVignetteRadial:
                double[] terms = parameters.Doubles(5);
                (double x, double y) = ReadCenter(ref parameters, opcode);
                return new VignetteCorrection(terms, x, y);
            case Opcode.FixBadPixelsConstant:
            case Opcode.FixBadPixelsList:
                return ReadBadPixels(ref parameters, opcode, channels);
            case Opcode.TrimBounds:
                (uint top, uint left, uint bottom, uint right) = ReadRectangle(ref parameters, opcode);
                return new TrimCorrection(top, left, bottom, right);
            case Opcode.MapTable:
                RawArea tableArea = ReadArea(ref parameters, opcode);
                uint entries = parameters.UInt32();
                if (entries is 0 or > MostTableEntries)
                    throw Malformed(opcode, $"has a table of {entries} entries");
                return new TableCorrection(tableArea, parameters.UInt16s((int)entries));
            case Opcode.MapPolynomial:
                RawArea polynomialArea = ReadArea(ref parameters, opcode);
                uint degree = parameters.UInt32();
                if (degree > MostDegree)
                    throw Malformed(opcode, $"has the degree {degree}");
                return new PolynomialCorrection(polynomialArea, parameters.Doubles((int)degree + 1), white);
            case Opcode.GainMap:
                return ReadGainMap(ref parameters, opcode);
            default:
                return ReadLines(ref parameters, opcode, white);
        }
    }

    private static WarpCorrection ReadWarp(ref OpcodeReader parameters, Opcode opcode, int channels)
    {
        uint count = parameters.UInt32();
        if (count != 1 && count != channels)
            throw Malformed(opcode, $"has {count} coefficient sets for {channels} channels");

        var sets = new WarpSet[count];
        for (int i = 0; i < sets.Length; i++)
        {
            double[] radial = parameters.Doubles(opcode == Opcode.WarpRectilinear2 ? 15 : 4);
            sets[i] = opcode switch
            {
                Opcode.WarpFisheye => new WarpSet(radial),
                Opcode.WarpRectilinear => new WarpSet(radial, parameters.Double(), parameters.Double()),
                _ => new WarpSet(radial, parameters.Double(), parameters.Double(), parameters.Double(), parameters.Double()),
            };
            if (sets[i] is not { LeastRadius: >= 0, MostRadius: <= 1 } || sets[i].LeastRadius >= sets[i].MostRadius)
                throw Malformed(opcode, $"is valid between the radii {sets[i].LeastRadius} and {sets[i].MostRadius}");
        }

        (double x, double y) = ReadCenter(ref parameters, opcode);
        WarpModel model = opcode switch
        {
            Opcode.WarpRectilinear => WarpModel.Rectilinear,
            Opcode.WarpFisheye => WarpModel.Fisheye,
            _ => parameters.UInt32() == 0 ? WarpModel.Radial : WarpModel.ReciprocalRadial,
        };
        return new WarpCorrection(model, sets, x, y);
    }

    private static BadPixelCorrection ReadBadPixels(ref OpcodeReader parameters, Opcode opcode, int channels)
    {
        if (channels != 1)
            throw Malformed(opcode, $"is for a Bayer picture, not for one of {channels} channels");

        uint constant = opcode == Opcode.FixBadPixelsConstant ? parameters.UInt32() : 0;
        uint phase = parameters.UInt32();
        if (phase > 3)
            throw Malformed(opcode, $"has the Bayer phase {phase}");
        if (opcode == Opcode.FixBadPixelsConstant)
            return new ConstantBadPixelCorrection(constant, phase);

        uint points = parameters.UInt32();
        uint rectangles = parameters.UInt32();
        if (rectangles > MaxOpcodes)
            throw new ImageLimitExceededException(
                $"A list of bad pixels has {rectangles} rectangles; the limit is {MaxOpcodes}."
            );
        return new ListedBadPixelCorrection(phase, parameters.UInt32s(2L * points), parameters.UInt32s(4L * rectangles));
    }

    private static GainMapCorrection ReadGainMap(ref OpcodeReader parameters, Opcode opcode)
    {
        RawArea area = ReadArea(ref parameters, opcode);
        uint rows = parameters.UInt32();
        uint columns = parameters.UInt32();
        (double spacingV, double spacingH) = (parameters.Double(), parameters.Double());
        (double originV, double originH) = (parameters.Double(), parameters.Double());
        uint planes = parameters.UInt32();
        if (rows == 0 || columns == 0 || planes == 0)
            throw Malformed(opcode, $"has a map of {rows}x{columns} points in {planes} planes");
        if ((rows > 1 && spacingV <= 0) || (columns > 1 && spacingH <= 0))
            throw Malformed(opcode, $"has the spacing {spacingV} and {spacingH}");

        // In two steps, since the product of all three can pass 64 bits.
        ulong points = (ulong)rows * columns;
        ulong most = (ulong)parameters.Left / sizeof(float);
        if (points > most || points * planes > most)
            throw Malformed(opcode, $"has a map of {rows}x{columns} points in {planes} planes, more than it holds");
        float[] gains = parameters.Singles((long)(points * planes));
        return new GainMapCorrection(
            area,
            new GainMap((int)rows, (int)columns, (int)planes, spacingV, spacingH, originV, originH, gains)
        );
    }

    private static LineCorrection ReadLines(ref OpcodeReader parameters, Opcode opcode, double white)
    {
        RawArea area = ReadArea(ref parameters, opcode);
        bool perColumn = opcode is Opcode.DeltaPerColumn or Opcode.ScalePerColumn;
        bool add = opcode is Opcode.DeltaPerRow or Opcode.DeltaPerColumn;
        uint count = parameters.UInt32();
        long touched = perColumn ? area.Columns : area.Rows;
        if (count != touched)
            throw Malformed(opcode, $"has {count} numbers for {touched} {(perColumn ? "columns" : "rows")}");

        float[] values = parameters.Singles(count);
        if (add)
        {
            foreach (ref float value in values.AsSpan())
                value = (float)(value * white);
        }

        return new LineCorrection(area, values, perColumn, add);
    }

    private static RawArea ReadArea(ref OpcodeReader parameters, Opcode opcode)
    {
        (uint top, uint left, uint bottom, uint right) = ReadRectangle(ref parameters, opcode);
        (uint plane, uint planes) = (parameters.UInt32(), parameters.UInt32());
        (uint rowPitch, uint columnPitch) = (parameters.UInt32(), parameters.UInt32());
        if (planes == 0 || rowPitch == 0 || columnPitch == 0)
            throw Malformed(opcode, $"has {planes} planes and the pitches {rowPitch} and {columnPitch}");
        return new RawArea(top, left, bottom, right, plane, planes, rowPitch, columnPitch);
    }

    private static (uint Top, uint Left, uint Bottom, uint Right) ReadRectangle(ref OpcodeReader parameters, Opcode opcode)
    {
        (uint top, uint left) = (parameters.UInt32(), parameters.UInt32());
        (uint bottom, uint right) = (parameters.UInt32(), parameters.UInt32());
        if (top >= bottom || left >= right)
            throw Malformed(opcode, $"has the empty area of rows {top}-{bottom} and columns {left}-{right}");
        return (top, left, bottom, right);
    }

    private static (double X, double Y) ReadCenter(ref OpcodeReader parameters, Opcode opcode)
    {
        (double x, double y) = (parameters.Double(), parameters.Double());
        if (x is < 0 or > 1 || y is < 0 or > 1)
            throw Malformed(opcode, $"has its optical centre at {x} and {y}, outside the picture");
        return (x, y);
    }

    private static MalformedFileException Malformed(Opcode opcode, string what) =>
        new($"The DNG opcode {(uint)opcode} ({opcode}) {what}.");
}
