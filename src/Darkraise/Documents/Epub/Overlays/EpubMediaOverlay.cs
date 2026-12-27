using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Overlays;

/// <summary>The recording that goes with a document of the book, phrase by phrase.</summary>
public sealed class EpubMediaOverlay
{
    // A phrase of a real book has two or three; every phrase below keeps those of what is around it.
    private const int MaxTypes = 64;

    private static readonly XNamespace s_smil = "http://www.w3.org/ns/SMIL";

    private EpubMediaOverlay(IReadOnlyList<EpubNarration> narrations, TimeSpan? duration)
    {
        Narrations = narrations;
        Duration = duration;
    }

    /// <summary>The phrases in the order they are read.</summary>
    public IReadOnlyList<EpubNarration> Narrations { get; }

    /// <summary>How long it lasts, as the book says; null when it does not.</summary>
    public TimeSpan? Duration { get; }

    internal static EpubMediaOverlay Read(XDocument document, Func<string, string?> resolve, TimeSpan? duration)
    {
        var narrations = new List<EpubNarration>();
        if (document.Root?.Element(s_smil + "body") is { } body)
            Read(body, [], resolve, narrations);
        return new EpubMediaOverlay(narrations, duration);
    }

    // The nesting of the file is limited where it is read.
    private static void Read(
        XElement parent,
        IReadOnlyList<string> types,
        Func<string, string?> resolve,
        List<EpubNarration> narrations
    )
    {
        IReadOnlyList<string> own = AddTypes(types, parent);
        foreach (XElement child in parent.Elements())
        {
            if (child.Name == s_smil + "seq")
            {
                Read(child, own, resolve, narrations);
            }
            else if (child.Name == s_smil + "par" && (string?)child.Element(s_smil + "text")?.Attribute("src") is { } text)
            {
                XElement? audio = child.Element(s_smil + "audio");
                (string? path, string? fragment) = Split(text, resolve);
                if (path is null)
                    continue;
                narrations.Add(
                    new EpubNarration(path, fragment)
                    {
                        AudioPath = (string?)audio?.Attribute("src") is { } sound ? Split(sound, resolve).Path : null,
                        Begin = SmilClock.TryParse((string?)audio?.Attribute("clipBegin"), out TimeSpan begin)
                            ? begin
                            : TimeSpan.Zero,
                        End = SmilClock.TryParse((string?)audio?.Attribute("clipEnd"), out TimeSpan end) ? end : null,
                        Types = AddTypes(own, child),
                    }
                );
            }
        }
    }

    private static IReadOnlyList<string> AddTypes(IReadOnlyList<string> around, XElement element)
    {
        string[] own =
            ((string?)element.Attribute(Format.Constants.OpsNamespace + "type"))?.Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries
            ) ?? [];
        if (own.Length == 0)
            return around;
        if (around.Count + own.Length > MaxTypes)
            throw new EpubParseException($"a phrase of a media overlay has more than {MaxTypes} types.");
        return [.. around, .. own];
    }

    private static (string? Path, string? Fragment) Split(string url, Func<string, string?> resolve)
    {
        int hash = url.IndexOf('#', StringComparison.Ordinal);
        string path = hash < 0 ? url : url[..hash];
        return (path.Length == 0 ? null : resolve(path), hash < 0 ? null : url[(hash + 1)..]);
    }
}

/// <summary>A phrase of a document and where it is heard.</summary>
/// <param name="TextPath">The document, as a path inside the book.</param>
/// <param name="TextFragment">The element of the phrase; null for the whole document.</param>
public sealed record EpubNarration(string TextPath, string? TextFragment)
{
    /// <summary>The recording as a path inside the book; null when the phrase is to be spoken by the device.</summary>
    public string? AudioPath { get; init; }

    /// <summary>Where the phrase begins in the recording.</summary>
    public TimeSpan Begin { get; init; }

    /// <summary>Where it ends; null for the end of the recording.</summary>
    public TimeSpan? End { get; init; }

    /// <summary>What the phrase and what is around it is, such as <c>footnote</c> or <c>table</c>, which a reader may skip.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];
}
