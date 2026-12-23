namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>The optical centre of a lens correction in pixels, and the distance from it to the farthest corner.</summary>
/// <remarks>
/// The specification puts the ends of the picture on the middles of its outer pixels. Adobe's reader puts them on the outer
/// edges, and files are made for it.
/// </remarks>
internal readonly record struct OpticalCenter(double X, double Y, double Farthest)
{
    /// <param name="x">The centre as a part of the width, 0-1.</param>
    /// <param name="y">The centre as a part of the height, 0-1.</param>
    /// <param name="picture">The picture corrected.</param>
    public static OpticalCenter Of(double x, double y, RawPicture picture)
    {
        (double across, double down) = (x * picture.Width, y * picture.Height);
        (double wide, double high) = (Math.Max(across, picture.Width - across), Math.Max(down, picture.Height - down));
        return new OpticalCenter(across, down, Math.Sqrt(wide * wide + high * high));
    }
}
