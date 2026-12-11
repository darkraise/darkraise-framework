namespace Darkraise.Imaging.Serving;

/// <summary>How an output's <see cref="ServeOutput.Size"/> is reached.</summary>
public enum ResizeMode
{
    /// <summary>The largest size with the source's aspect ratio inside the box.</summary>
    Fit,

    /// <summary>Exactly the box, from the centred crop of the source whose aspect ratio is the box's.</summary>
    Cover,

    /// <summary>Exactly the size, the aspect ratio not kept.</summary>
    Exact,
}
