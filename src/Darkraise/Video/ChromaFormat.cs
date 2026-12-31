namespace Darkraise.Video;

/// <summary>How many samples the two colours of a picture have for each of its brightness.</summary>
public enum ChromaFormat
{
    /// <summary>None: the picture is grey.</summary>
    Monochrome,

    /// <summary>Half as many in each direction (4:2:0), as nearly all video has.</summary>
    Yuv420,

    /// <summary>Half as many in a row (4:2:2).</summary>
    Yuv422,

    /// <summary>Half as many in a column (4:4:0).</summary>
    Yuv440,

    /// <summary>As many (4:4:4).</summary>
    Yuv444,
}
