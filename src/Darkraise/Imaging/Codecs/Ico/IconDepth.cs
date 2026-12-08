namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>How an icon or cursor encode stores the pixels of a bitmap entry. A PNG entry is not affected.</summary>
public enum IconDepth
{
    /// <summary>Thirty-two bits per pixel with straight alpha; the mask hides the pixels of alpha 0.</summary>
    Argb32 = 0,

    /// <summary>Twenty-four bits per pixel; the mask hides the pixels of alpha below 128.</summary>
    Rgb24 = 1,

    /// <summary>Eight bits per pixel and a palette of 256 colours; the mask hides the pixels of alpha below 128.</summary>
    Indexed8 = 2,

    /// <summary>Four bits per pixel and a palette of 16 colours; the mask hides the pixels of alpha below 128.</summary>
    Indexed4 = 3,

    /// <summary>One bit per pixel and a palette of 2 colours; the mask hides the pixels of alpha below 128.</summary>
    Indexed1 = 4,
}
