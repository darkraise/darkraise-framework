namespace Darkraise.Imaging.Metadata;

/// <summary>What the offsets inside a maker note are counted from.</summary>
public enum MakerNoteOffsetBase
{
    /// <summary>The start of the note itself, so the note can move freely.</summary>
    Self,

    /// <summary>The start of the block's TIFF header, so the note keeps its offset when the block keeps its base.</summary>
    TiffHeader,
}
