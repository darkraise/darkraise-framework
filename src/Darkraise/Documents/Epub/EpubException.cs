using Darkraise.Imaging;

namespace Darkraise.Documents.Epub;

public class EpubException : FileFormatException
{
    public EpubException(string message)
        : base(message) { }

    public EpubException(string message, Exception innerException)
        : base(message, innerException) { }
}

public class EpubParseException : EpubException
{
    public EpubParseException(string message)
        : base($"EPUB parsing error: {message}") { }

    public EpubParseException(string message, Exception innerException)
        : base($"EPUB parsing error: {message}", innerException) { }
}

/// <summary>The book's text is encrypted, and only a program with its key can read it.</summary>
public sealed class EpubProtectedException(string scheme)
    : EpubParseException($"the book is protected by {scheme}, which is not supported.")
{
    /// <summary>The name of the protection as far as it is known, such as <c>Adobe ADEPT</c>.</summary>
    public string Scheme { get; } = scheme;
}

public class EpubWriteException(string message) : EpubException($"EPUB write error: {message}") { }
