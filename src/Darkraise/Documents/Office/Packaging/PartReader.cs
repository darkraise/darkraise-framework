using System.Text;
using System.Xml;
using Darkraise.Imaging;

namespace Darkraise.Documents.Office.Packaging;

/// <summary>
/// Reads the XML of a part element by element, without keeping it. An element that a caller does not go into is skipped.
/// </summary>
/// <example>
/// <code>
/// int depth = xml.Depth;
/// while (xml.NextChild(depth))
///     if (xml.Name == "row") ReadRow(xml);
/// </code>
/// </example>
internal sealed class PartReader : IDisposable
{
    // The readers call themselves for what is in an element.
    private const int MaxDepth = 256;

    private readonly XmlReader _xml;
    private readonly CancellationToken _cancellationToken;

    internal PartReader(Stream stream, long maxCharacters, CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken;
        try
        {
            _xml = XmlReader.Create(
                stream,
                new XmlReaderSettings
                {
                    CloseInput = true,
                    DtdProcessing = DtdProcessing.Prohibit,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true,
                    MaxCharactersInDocument = maxCharacters,
                    XmlResolver = null,
                    CheckCharacters = false,
                }
            );
        }
        catch (XmlException exception)
        {
            stream.Dispose();
            throw Damaged(exception);
        }

        while (_xml.NodeType is not XmlNodeType.Element && Read()) { }
    }

    private bool Read()
    {
        try
        {
            return _xml.Read();
        }
        catch (XmlException exception)
        {
            throw Damaged(exception);
        }
    }

    private void Skip()
    {
        try
        {
            _xml.Skip();
        }
        catch (XmlException exception)
        {
            throw Damaged(exception);
        }
    }

    // A long text is read only when it is asked for.
    private string Value()
    {
        try
        {
            return _xml.Value;
        }
        catch (XmlException exception)
        {
            throw Damaged(exception);
        }
    }

    private static MalformedFileException Damaged(XmlException exception) =>
        new($"The XML of the document is damaged: {exception.Message}", exception);

    /// <summary>The name of the element without its prefix.</summary>
    internal string Name => _xml.LocalName;

    internal OfficeNamespace Space => OfficeNamespaces.Find(_xml.NamespaceURI);

    internal int Depth => _xml.Depth;

    /// <summary>Goes to the next element right below the one at a depth.</summary>
    /// <returns>Whether there is one. If not, the element at the depth is at its end.</returns>
    internal bool NextChild(int depth)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (depth > MaxDepth)
            throw new MalformedFileException("The elements of the document are nested too deeply.");
        if (_xml.NodeType is XmlNodeType.Element && _xml.Depth == depth)
        {
            if (_xml.IsEmptyElement)
                return false;
            Read();
        }
        else if (_xml.NodeType is XmlNodeType.Element)
            Skip();
        else if (_xml.NodeType is XmlNodeType.EndElement && _xml.Depth == depth)
            return false;
        else
            Read();

        while (!_xml.EOF)
        {
            if (_xml.NodeType is XmlNodeType.EndElement && _xml.Depth == depth)
                return false;
            if (_xml.NodeType is XmlNodeType.Element && _xml.Depth == depth + 1)
                return true;
            // Left over from an element the caller did not read to its end.
            if (_xml.NodeType is XmlNodeType.Element)
                Skip();
            else
                Read();
        }

        return false;
    }

    /// <summary>The value of an attribute, with or without the namespace of its element.</summary>
    internal string? Get(string name) => Clean(_xml.GetAttribute(name) ?? _xml.GetAttribute(name, _xml.NamespaceURI));

    internal string? Get(string name, string space) => Clean(_xml.GetAttribute(name, space));

    // Damaged files refer to characters that XML does not have, and that no new file could hold.
    private static string? Clean(string? value) => value is null ? null : PartWriter.Clean(value);

    /// <summary>The name of a relationship, for example that of <c>r:id</c>.</summary>
    internal string? GetRelation(string name) =>
        _xml.GetAttribute(name, OfficeNamespaces.Relations) ?? _xml.GetAttribute(name, OfficeNamespaces.StrictRelations);

    internal int? GetNumber(string name) => ParseNumber(Get(name));

    /// <summary>Reads a length: a number of the usual unit, or in the strict spelling one with its unit, such as <c>2.5cm</c>.</summary>
    /// <param name="name">The attribute.</param>
    /// <param name="unitsPerPoint">How many of the usual unit are a point.</param>
    internal double? GetPoints(string name, double unitsPerPoint)
    {
        if (Get(name) is not { } text)
            return null;
        ReadOnlySpan<char> number = text.AsSpan().Trim();
        double? unit =
            number.Length < 3 ? null
            : number[^2..] is "pt" ? 1
            : number[^2..] is "in" ? 72
            : number[^2..] is "cm" ? 72 / 2.54
            : number[^2..] is "mm" ? 72 / 25.4
            : number[^2..] is "pc" or "pi" ? 12
            : null;
        return unit is { } points ? ParseReal(number[..^2]) * points : ParseReal(number) / unitsPerPoint;
    }

    private static double? ParseReal(ReadOnlySpan<char> text) =>
        double.TryParse(
            text,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out double value
        )
        && Math.Abs(value) <= int.MaxValue
            ? value
            : null;

    /// <summary>Whether an attribute says yes; also when it is missing, if that is what it means.</summary>
    internal bool GetSwitch(string name, bool missing) =>
        Get(name) switch
        {
            null => missing,
            "0" or "false" or "off" or "none" => false,
            _ => true,
        };

    /// <summary>The text in the element and in those below it.</summary>
    internal string ReadText()
    {
        if (_xml.IsEmptyElement)
            return "";
        int depth = _xml.Depth;
        string text = "";
        StringBuilder? longer = null;
        while (Read() && !(_xml.NodeType is XmlNodeType.EndElement && _xml.Depth == depth))
        {
            if (
                _xml.NodeType
                is XmlNodeType.Text
                    or XmlNodeType.CDATA
                    or XmlNodeType.Whitespace
                    or XmlNodeType.SignificantWhitespace
            )
            {
                if (text.Length == 0)
                    text = Value();
                else
                    (longer ??= new StringBuilder(text)).Append(Value());
            }
        }

        return PartWriter.Clean(longer?.ToString() ?? text);
    }

    /// <summary>
    /// Goes from an <c>AlternateContent</c> into the first of its choices that this reader can read, or into what is there for
    /// all others.
    /// </summary>
    /// <returns>Whether there is one; its children are then those of the element that the reader is at.</returns>
    internal bool MoveToAlternative()
    {
        int depth = Depth;
        while (NextChild(depth))
        {
            if (Name == "Fallback" || (Name == "Choice" && IsKnown(Get("Requires"))))
                return true;
        }

        return false;
    }

    private bool IsKnown(string? prefixes) =>
        prefixes is not null
        && prefixes
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(prefix => _xml.LookupNamespace(prefix) is { } uri && OfficeNamespaces.Find(uri) is not OfficeNamespace.Other);

    /// <summary>Reads a whole number, also one that was written with a fraction.</summary>
    internal static int? ParseNumber(string? text) => (int?)ParseReal(text);

    public void Dispose() => _xml.Dispose();
}
