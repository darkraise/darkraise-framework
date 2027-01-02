namespace Darkraise.Video.H264.Encoding;

/// <summary>What the search for the macroblocks of a picture needs, and what its rows share.</summary>
internal sealed class H264PictureSearch
{
    internal required Picture<ushort> Source { get; init; }

    internal required H264Picture Picture { get; init; }

    internal required H264Slice Slice { get; init; }

    internal required H264SearchDepth Depth { get; init; }

    /// <summary>For both lists the pictures it can be made from.</summary>
    internal required H264Reference?[][] References { get; init; }

    /// <summary>The same with the samples between others.</summary>
    internal required H264Halves[][] Halves { get; init; }

    /// <summary>For both lists the vectors into each that were found before, in pixels, for each macroblock.</summary>
    internal required Vector[]?[][] Guesses { get; init; }

    /// <summary>Where the macroblocks go that are found.</summary>
    internal required H264Macroblock[] Found { get; init; }

    /// <summary>The states of the contexts with which each row begins: those behind the second macroblock of the row above.</summary>
    internal required byte[][] Contexts { get; init; }

    /// <summary>What vectors cost; null when the picture has none.</summary>
    internal required H264VectorCosts? VectorCosts { get; init; }

    /// <summary>How many pixels vectors lead up or down.</summary>
    internal required int Down { get; init; }
}

/// <summary>How much is tried.</summary>
internal sealed record H264SearchDepth
{
    /// <summary>What takes a fraction of the time and gives somewhat larger files.</summary>
    internal static H264SearchDepth Fast { get; } =
        new()
        {
            Moved = 1,
            Within = 1,
            Reach = 4,
            HasHalves = false,
            Others = 0,
            WithinLimit = 1.1,
            StopsEarly = true,
        };

    /// <summary>How many of the ways to make a macroblock from other pictures are tried to the end.</summary>
    internal int Moved { get; init; } = 2;

    /// <summary>How many of the ways to make a block from what is around it are.</summary>
    internal int Within { get; init; } = 3;

    /// <summary>How much worse the samples around a macroblock can be at first sight than other pictures, and are still tried.</summary>
    internal double WithinLimit { get; init; } = 1.2;

    /// <summary>How many pictures it is made from beside the nearest before it and behind it.</summary>
    internal int Others { get; init; } = 2;

    /// <summary>From how far the search for a vector begins, in pixels.</summary>
    internal int Reach { get; init; } = 8;

    /// <summary>Whether macroblocks are cut into halves.</summary>
    internal bool HasHalves { get; init; } = true;

    /// <summary>Whether nothing else is tried where nothing is left of what the motion beside a macroblock gives.</summary>
    internal bool StopsEarly { get; init; }
}
