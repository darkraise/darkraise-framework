using Darkraise.Imaging;

namespace Darkraise.Pdf;

/// <summary>A PDF file is encrypted, and the password given does not open it.</summary>
/// <param name="hadPassword">Whether a password was given at all.</param>
public sealed class PdfPasswordException(bool hadPassword)
    : FileFormatException(hadPassword ? "The password does not open the PDF file." : "The PDF file needs a password.")
{
    /// <summary>Whether a password was given; when not, the file asks for one.</summary>
    public bool HadPassword { get; } = hadPassword;
}
