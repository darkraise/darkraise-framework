namespace Darkraise.Imaging.Pixels;

/// <summary>Chroma subsampling of a planar YCbCr format, and of a JPEG encode.</summary>
public enum ChromaSubsampling
{
    /// <summary>Chroma halved horizontally and vertically.</summary>
    Y420,

    /// <summary>Chroma halved horizontally.</summary>
    Y422,

    /// <summary>Full-resolution chroma.</summary>
    Y444,
}
