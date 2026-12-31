using System.Globalization;
using System.Text;
using System.Xml;

namespace Darkraise.Documents.Office.Packaging;

/// <summary>Writes the XML of a part. Its elements are of one vocabulary, unless another is named.</summary>
internal sealed class PartWriter : IDisposable
{
    private static readonly XmlWriterSettings s_settings = new()
    {
        CloseOutput = true,
        Encoding = new UTF8Encoding(false),
        CheckCharacters = false,
    };

    private readonly XmlWriter _xml;
    private readonly string _prefix;
    private readonly string _space;
    private readonly CancellationToken _cancellationToken;

    /// <param name="stream">Where to. It is closed with this object.</param>
    /// <param name="root">The first element with its prefix, for example <c>w:document</c>.</param>
    /// <param name="space">Its vocabulary.</param>
    /// <param name="cancellationToken">Ends the writing at the next element.</param>
    /// <param name="others">The prefixes of other vocabularies.</param>
    internal PartWriter(
        Stream stream,
        string root,
        string space,
        CancellationToken cancellationToken,
        params ReadOnlySpan<(string Prefix, string Space)> others
    )
    {
        _xml = XmlWriter.Create(stream, s_settings);
        _space = space;
        _cancellationToken = cancellationToken;
        int colon = root.IndexOf(':', StringComparison.Ordinal);
        _prefix = root[..Math.Max(colon, 0)];
        _xml.WriteStartDocument(true);
        _xml.WriteStartElement(_prefix, root[(colon + 1)..], space);
        foreach ((string prefix, string other) in others)
            _xml.WriteAttributeString("xmlns", prefix, null, other);
    }

    /// <summary>Begins an element.</summary>
    /// <param name="name">Its name, with a prefix when it is of another vocabulary.</param>
    internal PartWriter Start(string name)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
            _xml.WriteStartElement(_prefix, name, _space);
        else
            _xml.WriteStartElement(name[..colon], name[(colon + 1)..], SpaceOf(name[..colon]));
        return this;
    }

    private static string SpaceOf(string prefix) =>
        prefix switch
        {
            "w" => OfficeNamespaces.Word,
            "p" => OfficeNamespaces.Slides,
            "r" => OfficeNamespaces.Relations,
            "pic" => OfficeNamespaces.Picture,
            "a" => OfficeNamespaces.Drawing,
            "wp" => OfficeNamespaces.WordDrawing,
            _ => throw new ArgumentException($"The prefix {prefix} is not known.", nameof(prefix)),
        };

    internal PartWriter End()
    {
        _xml.WriteEndElement();
        return this;
    }

    /// <summary>Writes an attribute without a vocabulary, or with one when its name has a prefix; nothing for null.</summary>
    internal PartWriter Set(string name, string? value)
    {
        if (value is null)
            return this;
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
            _xml.WriteAttributeString(name, Clean(value));
        else if (name.StartsWith("xml:", StringComparison.Ordinal))
            _xml.WriteAttributeString("xml", name[4..], null, value);
        else
            _xml.WriteAttributeString(name[..colon], name[(colon + 1)..], SpaceOf(name[..colon]), Clean(value));
        return this;
    }

    internal PartWriter Set(string name, long value) => Set(name, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Writes an element that has nothing but, if it is given, a value in the attribute <c>val</c>.</summary>
    internal PartWriter Value(string name, string? value = null)
    {
        Start(name);
        if (value is not null)
            Set(_prefix == "w" ? "w:val" : "val", value);
        return End();
    }

    internal PartWriter Value(string name, long value) => Value(name, value.ToString(CultureInfo.InvariantCulture));

    internal PartWriter Text(string text)
    {
        _xml.WriteString(Clean(text));
        return this;
    }

    internal PartWriter Element(string name, string? text) => text is null ? this : Start(name).Text(text).End();

    /// <summary>A text without the characters that XML does not have.</summary>
    internal static string Clean(string text)
    {
        int at = 0;
        while (at < text.Length && IsAllowed(text, at))
            at++;
        if (at == text.Length)
            return text;
        var clean = new StringBuilder(text, 0, at, text.Length);
        for (; at < text.Length; at++)
        {
            if (IsAllowed(text, at))
                clean.Append(text[at]);
        }

        return clean.ToString();
    }

    private static bool IsAllowed(string text, int at) =>
        char.IsHighSurrogate(text[at]) ? at + 1 < text.Length && char.IsLowSurrogate(text[at + 1])
        : char.IsLowSurrogate(text[at]) ? at > 0 && char.IsHighSurrogate(text[at - 1])
        : XmlConvert.IsXmlChar(text[at]);

    public void Dispose()
    {
        _xml.WriteEndDocument();
        _xml.Dispose();
    }
}
