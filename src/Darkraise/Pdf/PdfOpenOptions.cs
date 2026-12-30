namespace Darkraise.Pdf;

/// <summary>How a PDF file is opened.</summary>
public sealed record PdfOpenOptions
{
    /// <summary>The user's or the owner's password; most encrypted files open without one.</summary>
    public string Password { get; init; } = "";

    /// <summary>What reading the file may cost.</summary>
    public PdfLimits Limits { get; init; } = PdfLimits.Default;
}
