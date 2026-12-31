using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>What the search for the blocks of a frame needs, and what its rows share.</summary>
internal sealed class Vp9FrameSearch
{
    internal Vp9FrameSearch(Vp9Frame frame, Picture<ushort> source, Vp9Levels levels, Vp9Costs costs, Vp9SearchDepth depth)
    {
        (Frame, Source, Levels, Costs, Depth) = (frame, source, levels, costs, depth);
        int columns = frame.Grid.Columns + 16;
        AboveCuts = new byte[columns];
        AboveValues = [new byte[2 * columns], new byte[2 * columns], new byte[2 * columns]];
    }

    internal Vp9Frame Frame { get; }

    /// <summary>What the frame is to look like, as large as the picture that is made.</summary>
    internal Picture<ushort> Source { get; }

    internal Vp9Levels Levels { get; }

    internal Vp9Costs Costs { get; }

    internal Vp9SearchDepth Depth { get; }

    /// <summary>The brightness of the pictures it can be made from, by their number.</summary>
    internal PaddedPlane?[] References { get; } = new PaddedPlane?[4];

    /// <summary>What was found before: vectors into each picture, by its number, for squares of 16 x 16 pixels.</summary>
    internal Vector[]?[] Guesses { get; } = new Vector[4][];

    internal byte[] AboveCuts { get; }

    internal byte[][] AboveValues { get; }
}

/// <summary>How much is tried.</summary>
internal sealed record Vp9SearchDepth
{
    /// <summary>What takes a fraction of the time and gives somewhat larger files.</summary>
    internal static Vp9SearchDepth Fast { get; } =
        new()
        {
            Moved = 1,
            Within = 1,
            Transforms = 0,
            HasHalves = false,
            HasFilters = false,
            Reach = 4,
            SearchesLevels = false,
        };

    /// <summary>How many of the ways to make a block from other pictures are tried to the end.</summary>
    internal int Moved { get; init; } = 3;

    /// <summary>How many of the ways to make it from what is around it are.</summary>
    internal int Within { get; init; } = 3;

    /// <summary>How many transforms smaller than the largest are tried.</summary>
    internal int Transforms { get; init; } = 2;

    /// <summary>Whether blocks can be twice as wide as high, or as high as wide.</summary>
    internal bool HasHalves { get; init; } = true;

    /// <summary>Whether all ways to mix samples are tried.</summary>
    internal bool HasFilters { get; init; } = true;

    /// <summary>From how far the search for a vector begins, in pixels.</summary>
    internal int Reach { get; init; } = 8;

    /// <summary>Whether several strengths of smoothing are tried.</summary>
    internal bool SearchesLevels { get; init; } = true;
}
