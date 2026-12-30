namespace Darkraise.Graphics;

/// <summary>How an <see cref="ImagePaint"/> reads between a picture's pixels.</summary>
public enum ImageSampling
{
    /// <summary>
    /// Between the four pixels around a point; a picture drawn at less than its size is read from halved copies of it.
    /// </summary>
    Linear,

    /// <summary>The pixel a point lies in.</summary>
    Nearest,
}
