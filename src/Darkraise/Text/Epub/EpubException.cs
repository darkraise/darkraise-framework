using System;

namespace Darkraise.Text.Epub;

public class EpubException : Exception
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

public class EpubWriteException(string message) : EpubException($"EPUB write error: {message}") { }
