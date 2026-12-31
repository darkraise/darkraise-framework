using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>What all threads that work on a picture share.</summary>
internal sealed class Av1FrameSearch
{
    internal Av1FrameSearch(SequenceHeader sequence, FrameHeader header, FrameReferences? references, FrameContext odds)
    {
        (Sequence, Header, References, Odds) = (sequence, header, references, odds);
        Around = new ModeInfoReader(sequence, header, references);
        ValueCosts = CostTables.FillCoeffCosts(odds);
        int columns = header.MiCols + 32;
        AboveValues = [new byte[columns], new byte[columns], new byte[columns]];
        if (header.IsInter)
            VectorCosts = new Av1VectorCosts(new Av1ModeCoder(Around, header) { Odds = odds });
    }

    internal SequenceHeader Sequence { get; }

    internal FrameHeader Header { get; }

    internal FrameReferences? References { get; }

    /// <summary>The odds with which the picture begins, by which all costs are told.</summary>
    internal FrameContext Odds { get; }

    /// <summary>Knows the blocks that were made.</summary>
    internal ModeInfoReader Around { get; }

    internal CoefficientCosts ValueCosts { get; }

    internal Av1VectorCosts? VectorCosts { get; }

    internal required Picture<ushort> Source { get; init; }

    /// <summary>The picture as it is decoded, in whole squares of 64 x 64 pixels.</summary>
    internal required Av1Plane[] Planes { get; init; }

    internal required Av1SearchDepth Depth { get; init; }

    /// <summary>The brightness of each picture that others are made from, by its number from 1 to 7, or nothing where another number stands for the same.</summary>
    internal PaddedPlane?[] Pictures { get; } = new PaddedPlane?[FrameHeader.RefFrames];

    /// <summary>The vectors that were found before, for squares of 16 x 16 pixels.</summary>
    internal Vector[]?[] Guesses { get; } = new Vector[FrameHeader.RefFrames][];

    /// <summary>What the values above are like, for each 4 x 4 samples of a plane.</summary>
    internal byte[][] AboveValues { get; }
}

/// <summary>How much is tried for each block.</summary>
internal sealed record Av1SearchDepth
{
    internal static Av1SearchDepth Fast { get; } =
        new()
        {
            Moved = 1,
            Within = 1,
            Transforms = 1,
            Pictures = 3,
            HasHalves = false,
            HasSlices = false,
            HasKinds = false,
            Reach = 4,
        };

    /// <summary>How many ways to make a block from other pictures are tried to the end.</summary>
    internal int Moved { get; init; } = 3;

    /// <summary>How many ways to make a block from what is around it are tried to the end.</summary>
    internal int Within { get; init; } = 3;

    /// <summary>How often the largest transform of a block is cut at most.</summary>
    internal int Transforms { get; init; } = 2;

    /// <summary>From how many pictures a block is tried to be made.</summary>
    internal int Pictures { get; init; } = 5;

    /// <summary>Whether squares are cut into halves.</summary>
    internal bool HasHalves { get; init; } = true;

    /// <summary>Whether squares are cut into four slices.</summary>
    internal bool HasSlices { get; init; } = true;

    /// <summary>Whether other ways to mix samples are tried.</summary>
    internal bool HasFilters { get; init; } = true;

    /// <summary>Whether other kinds of transforms than the usual one are tried.</summary>
    internal bool HasKinds { get; init; } = true;

    /// <summary>How far vectors are searched around those that are known, in pixels.</summary>
    internal int Reach { get; init; } = 8;

    /// <summary>Whether it is searched how strongly edges are smoothed.</summary>
    internal bool SearchesLevels { get; init; } = true;
}
