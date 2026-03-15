namespace Darkraise.Text.Html;

/// <summary>
/// The base exception type for all HTML-related errors.
/// </summary>
public class HtmlException : Exception
{
    /// <summary>
    /// Initializes a new instance of <see cref="HtmlException"/>.
    /// </summary>
    public HtmlException() { }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlException"/> with the specified message.
    /// </summary>
    public HtmlException(string message)
        : base(message) { }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlException"/> with the specified message and inner exception.
    /// </summary>
    public HtmlException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>
/// Raised when the HTML parser encounters input that cannot be parsed.
/// </summary>
public class HtmlParseException : HtmlException
{
    /// <summary>Gets the zero-based character position in the source where parsing failed.</summary>
    public int Position { get; }

    /// <summary>Gets the one-based line number in the source where parsing failed, or <c>-1</c> if not applicable.</summary>
    public int Line { get; }

    /// <summary>Gets the one-based column number in the source where parsing failed, or <c>-1</c> if not applicable.</summary>
    public int Column { get; }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlParseException"/>.
    /// </summary>
    public HtmlParseException() { }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlParseException"/> with the specified message.
    /// </summary>
    public HtmlParseException(string message)
        : base(message) { }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlParseException"/> with the specified message and inner exception.
    /// </summary>
    public HtmlParseException(string message, Exception innerException)
        : base(message, innerException) { }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlParseException"/> with a message and source location.
    /// </summary>
    /// <param name="message">Description of the error.</param>
    /// <param name="position">Zero-based character position in the source.</param>
    /// <param name="line">One-based line number, or <c>-1</c> if not applicable.</param>
    /// <param name="column">One-based column number, or <c>-1</c> if not applicable.</param>
    public HtmlParseException(string message, int position, int line = -1, int column = -1)
        : base(message)
    {
        Position = position;
        Line = line;
        Column = column;
    }
}

/// <summary>
/// Raised when an operation is performed on a node that is not valid for its type or current state,
/// for example inserting a node into an invalid parent.
/// </summary>
public class HtmlDomException : HtmlException
{
    /// <summary>
    /// Initializes a new instance of <see cref="HtmlDomException"/>.
    /// </summary>
    public HtmlDomException() { }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlDomException"/> with the specified message.
    /// </summary>
    public HtmlDomException(string message)
        : base(message) { }

    /// <summary>
    /// Initializes a new instance of <see cref="HtmlDomException"/> with the specified message and inner exception.
    /// </summary>
    public HtmlDomException(string message, Exception innerException)
        : base(message, innerException) { }
}
