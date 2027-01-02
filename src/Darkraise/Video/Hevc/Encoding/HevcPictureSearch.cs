using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>What the search for the blocks of a picture needs, and what its rows share.</summary>
internal sealed class HevcPictureSearch
{
    internal required Picture<ushort> Source { get; init; }

    /// <summary>Whether others are made from it.</summary>
    internal required bool IsReference { get; init; }

    internal required HevcPictureMaps Maps { get; init; }

    internal required HevcSliceHeader Header { get; init; }

    internal required HevcSearchDepth Depth { get; init; }

    /// <summary>What it can be made from; null for a picture that is made from no other.</summary>
    internal required HevcSliceReferences? References { get; init; }

    /// <summary>For both lists the brightness of these.</summary>
    internal required PaddedPlane[][] Planes { get; init; }

    /// <summary>For both lists the vectors into each that were found before, in pixels, for each 16 by 16 pixels.</summary>
    internal required Vector[]?[][] Guesses { get; init; }

    /// <summary>Where the blocks go that are found.</summary>
    internal required HevcTree[] Trees { get; init; }

    /// <summary>The states of the contexts behind the second 64 pixels of each row, with which the next one begins.</summary>
    internal required byte[][] Contexts { get; init; }

    internal required HevcVectorCosts? VectorCosts { get; init; }
}

/// <summary>How much is tried.</summary>
internal sealed record HevcSearchDepth
{
    /// <summary>What takes a fraction of the time and gives somewhat larger files.</summary>
    internal static HevcSearchDepth Fast { get; } =
        new()
        {
            Within = 1,
            Merged = 1,
            Moved = 2,
            Reach = 4,
            HasHalves = false,
            HasUnevenHalves = false,
            CutsTransforms = false,
            Others = 0,
            StopsEarly = true,
        };

    /// <summary>How many of the ways to make a block from what is around it are tried to the end.</summary>
    internal int Within { get; init; } = 3;

    /// <summary>How many of the motions near a block are.</summary>
    internal int Merged { get; init; } = 2;

    /// <summary>How many of the ways to make a block from other pictures are tried to the end.</summary>
    internal int Moved { get; init; } = 3;

    /// <summary>How much worse the samples around a block can be at first sight than other pictures, and are still tried.</summary>
    internal double WithinLimit { get; init; } = 1.05;

    /// <summary>How many pictures it is made from beside the nearest before it and behind it.</summary>
    internal int Others { get; init; } = 2;

    /// <summary>From how far the search for a vector begins, in pixels.</summary>
    internal int Reach { get; init; } = 8;

    /// <summary>Whether blocks are cut into halves with motion of their own.</summary>
    internal bool HasHalves { get; init; } = true;

    /// <summary>Whether these can be a quarter and three.</summary>
    internal bool HasUnevenHalves { get; init; } = true;

    /// <summary>Whether transforms are tried that are smaller than the block.</summary>
    internal bool CutsTransforms { get; init; } = true;

    /// <summary>Whether nothing else is tried where nothing is left of what the motion beside a block gives.</summary>
    internal bool StopsEarly { get; init; }
}
