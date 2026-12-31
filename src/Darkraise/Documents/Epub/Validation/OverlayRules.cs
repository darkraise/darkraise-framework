using System.Xml.Linq;
using Darkraise.Documents.Epub.Overlays;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The rules of media overlays.</summary>
internal static class OverlayRules
{
    private static readonly XNamespace Smil = PackageGrammar.Smil;
    private static readonly XNamespace Ops = HtmlGrammar.Ops;

    internal static void Check(ValidationContext context, Publication book, string path, ManifestItem? item, XElement root)
    {
        Identifiers.Check(context, path, root);
        PackageGrammar.Overlay.Check(context, path, root);
        Vocabularies words = Vocabularies.Read(context, path, root.Attribute(Ops + "prefix"), isPackage: false);
        foreach (XElement element in root.Descendants())
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            foreach (string word in Vocabularies.Split((string?)element.Attribute(Ops + "type")))
            {
                if (
                    words.TryResolve(context, path, element, word, out string prefix, out _)
                    && prefix.Length == 0
                    && !Vocabularies.IsStructure(word)
                )
                    context.Usage("OPF-088", path, element, $"The word '{word}' of \"epub:type\" is not known.");
            }

            if ((string?)element.Attribute(Ops + "textref") is { } reference)
                Add(LinkKind.OverlayText, element, reference);
            if (element.Name == Smil + "text" && (string?)element.Attribute("src") is { } text)
                Add(LinkKind.OverlayText, element, text);
            if (element.Name != Smil + "audio" || (string?)element.Attribute("src") is not { } audio)
                continue;
            Add(LinkKind.OverlayAudio, element, audio);
            if (audio.Contains('#', StringComparison.Ordinal))
                context.Error("MED-014", path, element, $"A recording has no fragment: '{audio}'.");
            TimeSpan begin = TimeSpan.Zero;
            if (
                (string?)element.Attribute("clipEnd") is not { } last
                || !SmilClock.TryParse(last, out TimeSpan end)
                || ((string?)element.Attribute("clipBegin") is { } first && !SmilClock.TryParse(first, out begin))
            )
                continue;
            if (begin > end)
                context.Error("MED-008", path, element, "The clip begins after it ends.");
            else if (begin == end)
                context.Error("MED-009", path, element, "The clip ends where it begins.");
        }

        void Add(LinkKind kind, XElement at, string text)
        {
            if (BookUrl.Check(context, path, at, text) is not { } url)
                return;
            book.Links.Add(new Link(kind, path, at, url));
            if (url.Kind == UrlKind.Remote)
                item?.Features.Add("remote-resources");
        }
    }
}
