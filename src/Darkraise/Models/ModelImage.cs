namespace Darkraise.Models;

/// <summary>
/// A texture image as the file stores it, still encoded: decode it with an image codec. A missing external file leaves
/// <see cref="Data"/> empty, and the load report says so.
/// </summary>
public sealed class ModelImage
{
    /// <summary>The image's name, or null when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>The MIME type the file declares or the bytes show, such as <c>image/png</c>, or null when neither does.</summary>
    public string? MimeType { get; init; }

    /// <summary>The relative path of an external image file, or null for an embedded one.</summary>
    public string? Uri { get; init; }

    /// <summary>The encoded image bytes.</summary>
    public ReadOnlyMemory<byte> Data { get; init; }
}
