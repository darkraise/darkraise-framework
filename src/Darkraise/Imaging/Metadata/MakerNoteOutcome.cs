namespace Darkraise.Imaging.Metadata;

/// <summary>What a write did with the EXIF block's maker note.</summary>
public enum MakerNoteOutcome
{
    /// <summary>The note's offsets count from the note itself, so it was placed wherever the layout put it.</summary>
    Moved,

    /// <summary>The note's offsets count from the TIFF header and the block kept its base, so the note kept its offset.</summary>
    Kept,

    /// <summary>The block's base changed and the note is a directory, so its value offsets were moved with it.</summary>
    Shifted,

    /// <summary>The block's base changed and the note's absolute offsets could not be moved, so the note was left out.</summary>
    LeftOut,
}
