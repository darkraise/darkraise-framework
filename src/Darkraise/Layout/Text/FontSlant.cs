namespace Darkraise.Layout.Text;

/// <summary>The slant a font query asks for (CSS <c>font-style</c>).</summary>
public enum FontSlant : byte
{
    /// <summary>Upright.</summary>
    Normal,

    /// <summary>Italic, or an oblique face where no italic one exists.</summary>
    Italic,

    /// <summary>Oblique, or an italic face where no oblique one exists.</summary>
    Oblique,
}
