namespace Darkraise.Documents.Office.Word;

/// <summary>A picture in a paragraph.</summary>
public sealed class WordPicture : WordInline
{
    /// <summary>Makes a picture for a new document.</summary>
    /// <param name="data">A PNG, JPEG, GIF, BMP or TIFF file.</param>
    /// <param name="width">The width on the page in points.</param>
    /// <param name="height">The height on the page in points.</param>
    /// <exception cref="ArgumentException">The data are no such file, or a side is not above zero.</exception>
    public WordPicture(byte[] data, double width, double height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Image = OfficeImage.From(data);
        Width = width;
        Height = height;
    }

    internal WordPicture(OfficeImage image) => Image = image;

    internal OfficeImage Image { get; }

    /// <summary>The media type, for example <c>image/png</c>; <c>image/x-emf</c> and <c>image/x-wmf</c> are common too.</summary>
    public string MediaType => Image.MediaType;

    /// <summary>The address of a picture that is not in the file; null for one that is.</summary>
    public string? Address => Image.Address;

    /// <summary>What it shows, in words.</summary>
    public string? Description { get; set; }

    /// <summary>The width on the page in points; zero when the document does not say.</summary>
    public double Width { get; set; }

    /// <summary>The height on the page in points; zero when the document does not say.</summary>
    public double Height { get; set; }

    /// <summary>Reads the picture's file.</summary>
    /// <returns>Its bytes; empty when it is not in the document.</returns>
    /// <exception cref="ObjectDisposedException">The document was disposed.</exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">The archive is damaged there.</exception>
    public byte[] ReadBytes() => Image.Read();
}
