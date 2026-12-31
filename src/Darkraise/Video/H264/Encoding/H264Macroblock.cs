namespace Darkraise.Video.H264.Encoding;

/// <summary>All that is told of a macroblock.</summary>
internal sealed class H264Macroblock
{
    /// <summary>Where the values of a macroblock stand: 16 blocks of 16 of the brightness or 4 of 64, the first ones of a whole one, the
    /// first ones of both colours, and the four blocks of each colour.</summary>
    internal const int Firsts = 256,
        ColorFirsts = Firsts + 16,
        Colors = ColorFirsts + 8,
        All = Colors + 128,
        // How many samples it has.
        Samples = 384;

    /// <summary>The number among the intra ones of the kind whose samples are told as they are.</summary>
    internal const int PlainCode = 25;

    /// <summary>What it is; all kinds but those of fields.</summary>
    internal H264BlockKind Kind { get; set; }

    /// <summary>The number of its kind among those of the slice, or among the intra ones.</summary>
    internal int Code { get; set; }

    /// <summary>The numbers of the kinds of its quarters.</summary>
    internal int[] PartCodes { get; } = new int[4];

    /// <summary>For both lists the references of the quarters.</summary>
    internal sbyte[][] Indexes { get; } = [new sbyte[4], new sbyte[4]];

    /// <summary>For both lists the vectors of the blocks of 4 by 4, row by row.</summary>
    internal Vector[][] Vectors { get; } = [new Vector[16], new Vector[16]];

    /// <summary>How each block of 4 by 4 is predicted, row by row.</summary>
    internal byte[] Modes { get; } = new byte[16];

    internal int ColorMode { get; set; }

    /// <summary>Which quarters of the brightness have values, and above four bits what the colours have.</summary>
    internal int Pattern { get; set; }

    /// <summary>Which blocks say that they have values, as the contexts ask it.</summary>
    internal ulong Coded { get; set; }

    /// <summary>Which blocks of the brightness have some, for the edges.</summary>
    internal ushort Filled { get; set; }

    /// <summary>The values in the order of the stream, or the samples of a plain one.</summary>
    internal short[] Levels { get; } = new short[All];

    internal bool IsIntra => (Kind & H264BlockKind.Intra) != 0;

    internal bool IsPlain => (Kind & H264BlockKind.Plain) != 0;

    internal bool IsSkipped => (Kind & H264BlockKind.Skipped) != 0;

    internal bool IsLarge => (Kind & H264BlockKind.Large) != 0;

    /// <summary>Whether values follow, and before them by how much its quantizer differs.</summary>
    internal bool HasValues => !IsPlain && (Pattern != 0 || (Kind & H264BlockKind.Intra16) != 0);

    internal void ClearLevels()
    {
        Levels.AsSpan().Clear();
        (Pattern, Coded, Filled) = (0, 0, 0);
    }

    internal void CopyMotion(H264Macroblock from)
    {
        (Kind, Code) = (from.Kind, from.Code);
        from.PartCodes.CopyTo(PartCodes, 0);
        for (int list = 0; list < 2; list++)
        {
            from.Indexes[list].CopyTo(Indexes[list], 0);
            from.Vectors[list].CopyTo(Vectors[list], 0);
        }
    }

    internal void CopyColors(H264Macroblock from)
    {
        const ulong OfColors = ~0xFFFFUL & ~(1UL << 48);
        from.Levels.AsSpan(ColorFirsts).CopyTo(Levels.AsSpan(ColorFirsts));
        ColorMode = from.ColorMode;
        Pattern = Pattern & 15 | from.Pattern & ~15;
        Coded = Coded & ~OfColors | from.Coded & OfColors;
    }
}
