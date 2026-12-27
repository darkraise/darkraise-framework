namespace Darkraise.Documents.Office.Presentation;

/// <summary>A picture on a slide; for a film, the one that is shown before it runs.</summary>
public sealed class SlidePicture : SlideShape
{
    /// <summary>Makes a picture for a new slide.</summary>
    /// <param name="data">A PNG, JPEG, GIF, BMP or TIFF file.</param>
    /// <param name="box">Where it is.</param>
    /// <exception cref="ArgumentException">The data are no such file.</exception>
    public SlidePicture(byte[] data, SlideBox box)
    {
        Image = OfficeImage.From(data);
        Box = box;
    }

    internal SlidePicture(OfficeImage image) => Image = image;

    internal OfficeImage Image { get; }

    /// <summary>The media type, for example <c>image/png</c>; <c>image/x-emf</c> and <c>image/x-wmf</c> are common too.</summary>
    public string MediaType => Image.MediaType;

    /// <summary>The address of a picture that is not in the file; null for one that is.</summary>
    public string? Address => Image.Address;

    /// <summary>Where a click on it leads; null for nowhere.</summary>
    public string? Link { get; set; }

    /// <summary>Reads the picture's file.</summary>
    /// <returns>Its bytes; empty when it is not in the presentation.</returns>
    /// <exception cref="ObjectDisposedException">The presentation was disposed.</exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">The archive is damaged there.</exception>
    public byte[] ReadBytes() => Image.Read();
}
