namespace Darkraise.Text.Shaping;

/// <summary>What a run is, and what its shaping should keep or produce; HarfBuzz's buffer flags.</summary>
[Flags]
public enum ShapingFlags
{
    /// <summary>Nothing set.</summary>
    None = 0,

    /// <summary>The run starts the text, so a mark that begins it is shown on a dotted circle.</summary>
    BeginningOfText = 0x1,

    /// <summary>The run ends the text.</summary>
    EndOfText = 0x2,

    /// <summary>Default-ignorable characters, such as zero width joiners, keep their glyphs.</summary>
    PreserveDefaultIgnorables = 0x4,

    /// <summary>Default-ignorable characters are removed instead of being shown as invisible glyphs.</summary>
    RemoveDefaultIgnorables = 0x8,

    /// <summary>No dotted circle is inserted before a mark that has no base.</summary>
    DoNotInsertDottedCircle = 0x10,

    /// <summary><see cref="ShapedGlyphFlags.UnsafeToConcat"/> is computed; without it no glyph carries the flag.</summary>
    ProduceUnsafeToConcat = 0x40,

    /// <summary>Where a tatweel may be inserted is computed (HarfBuzz's flag of the same name).</summary>
    ProduceSafeToInsertTatweel = 0x80,
}
