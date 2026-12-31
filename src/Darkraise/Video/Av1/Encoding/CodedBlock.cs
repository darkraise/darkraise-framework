using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>A block with its values. Those of the brightness come first, transform by transform, and then those of both colours.</summary>
internal sealed class CodedBlock : BlockInfo
{
    /// <summary>The kinds of the transforms.</summary>
    internal byte[] Kinds { get; set; } = [];

    /// <summary>Behind which value each ends.</summary>
    internal ushort[] Ends { get; set; } = [];

    /// <summary>The values of all, each in the order in which they are written.</summary>
    internal int[] Values { get; set; } = [];

    /// <summary>Tells how many transforms the brightness has.</summary>
    internal static int CountTransforms(BlockSize size, TxSize transform) =>
        BlockSizes.Width(size) / TxSizes.Width(transform) * (BlockSizes.Height(size) / TxSizes.Height(transform));

    /// <summary>Makes another block the same, but for its values.</summary>
    internal void CopyTo(CodedBlock other)
    {
        other.Mode = Mode;
        (other.MiRow, other.MiCol, other.Partition) = (MiRow, MiCol, Partition);
        (other.ChromaReference, other.QIndex) = (ChromaReference, QIndex);
        (other.Ref0, other.Ref1, other.Mv0, other.Mv1) = (Ref0, Ref1, Mv0, Mv1);
        (other.InterMode, other.ListIndex, other.SkipMode) = (InterMode, ListIndex, SkipMode);
        (other.FilterX, other.FilterY, other.IsCompoundAverage) = (FilterX, FilterY, IsCompoundAverage);
    }
}
