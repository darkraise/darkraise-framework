namespace Darkraise.Text.Html.XPath;

/// <summary>
/// The base exception type for all XPath-related errors.
/// </summary>
internal class XPathException : HtmlException
{
    /// <summary>
    /// Initializes a new instance of <see cref="XPathException"/>.
    /// </summary>
    internal XPathException() { }

    /// <summary>
    /// Initializes a new instance of <see cref="XPathException"/> with the specified message.
    /// </summary>
    internal XPathException(string message)
        : base(message) { }

    /// <summary>
    /// Initializes a new instance of <see cref="XPathException"/> with the specified message
    /// and inner exception.
    /// </summary>
    internal XPathException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>
/// Raised when an XPath 1.0 expression string cannot be parsed.
/// </summary>
internal sealed class XPathParseException : XPathException
{
    /// <summary>
    /// Gets the zero-based character offset within the XPath expression string at which
    /// parsing failed.
    /// </summary>
    internal int Position { get; }

    /// <summary>
    /// Initializes a new instance of <see cref="XPathParseException"/>.
    /// </summary>
    internal XPathParseException() { }

    /// <summary>
    /// Initializes a new instance of <see cref="XPathParseException"/> with the specified message.
    /// </summary>
    internal XPathParseException(string message)
        : base(message) { }

    /// <summary>
    /// Initializes a new instance of <see cref="XPathParseException"/> with a message and
    /// source position.
    /// </summary>
    /// <param name="message">Description of the parse error.</param>
    /// <param name="position">
    /// The zero-based character offset within the XPath expression where parsing failed.
    /// </param>
    internal XPathParseException(string message, int position)
        : base(message)
    {
        Position = position;
    }

    /// <summary>
    /// Initializes a new instance of <see cref="XPathParseException"/> with a message,
    /// source position, and inner exception.
    /// </summary>
    internal XPathParseException(string message, int position, Exception innerException)
        : base(message, innerException)
    {
        Position = position;
    }
}
