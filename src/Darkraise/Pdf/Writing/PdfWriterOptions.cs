using System.IO.Compression;
using Darkraise.Pdf.Signatures;

namespace Darkraise.Pdf.Writing;

/// <summary>What a written file says of itself, and how it is packed.</summary>
public sealed record PdfWriterOptions
{
    /// <summary>The title of the document.</summary>
    public string? Title { get; init; }

    /// <summary>Who wrote the document.</summary>
    public string? Author { get; init; }

    /// <summary>What the document is about.</summary>
    public string? Subject { get; init; }

    /// <summary>Words to find the document by.</summary>
    public string? Keywords { get; init; }

    /// <summary>The program that made the document.</summary>
    public string? Creator { get; init; }

    /// <summary>When the document was made. It is not written unless set, so that the same pages give the same bytes.</summary>
    public DateTimeOffset? Created { get; init; }

    /// <summary>When the document was last changed. It is not written unless set.</summary>
    public DateTimeOffset? Modified { get; init; }

    /// <summary>The language of the text as a tag such as <c>en-GB</c>.</summary>
    public string? Language { get; init; }

    /// <summary>How hard text, drawings and pictures are packed.</summary>
    public CompressionLevel Compression { get; init; } = CompressionLevel.Optimal;

    /// <summary>
    /// Whether small objects are packed together, which makes a file smaller: true unless set. Programs older than PDF 1.5
    /// (2003) cannot read it then. A file that is gone on with keeps its own way.
    /// </summary>
    public bool UsesObjectStreams { get; init; } = true;

    /// <summary>
    /// How many pixels an inch of the page gets where a paint has to be drawn as a picture, because PDF has none like it: 200
    /// unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a positive finite number.</exception>
    public double PaintResolution
    {
        get;
        init =>
            field =
                value > 0 && double.IsFinite(value)
                    ? value
                    : throw new ArgumentOutOfRangeException(nameof(value), value, "The resolution is a positive number.");
    } = 200;

    /// <summary>How the file is signed when it is finished; null for not at all.</summary>
    public PdfSigning? Signing { get; init; }

    /// <summary>
    /// How a new file is encrypted; null for not at all. An encrypted file has other bytes each time it is written, and one
    /// that is gone on with keeps its own encryption.
    /// </summary>
    public PdfEncryption? Encryption { get; init; }
}
