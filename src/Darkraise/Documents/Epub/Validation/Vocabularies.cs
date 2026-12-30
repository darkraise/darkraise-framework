using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The words that the specifications define, and the prefixes a book gives to others.</summary>
internal sealed class Vocabularies
{
    private const string StructureUrl = "http://idpf.org/epub/vocab/structure/#";
    private static readonly Dictionary<string, string> s_reservedInPackage = new(StringComparer.Ordinal)
    {
        ["a11y"] = "http://www.idpf.org/epub/vocab/package/a11y/#",
        ["dcterms"] = "http://purl.org/dc/terms/",
        ["marc"] = "http://id.loc.gov/vocabulary/",
        ["media"] = "http://www.idpf.org/epub/vocab/overlays/#",
        ["onix"] = "http://www.editeur.org/ONIX/book/codelists/current.html#",
        ["rendition"] = "http://www.idpf.org/vocab/rendition/#",
        ["schema"] = "http://schema.org/",
        ["xsd"] = "http://www.w3.org/2001/XMLSchema#",
    };
    private static readonly Dictionary<string, string> s_reservedInContent = new(StringComparer.Ordinal)
    {
        ["msv"] = "http://www.idpf.org/epub/vocab/structure/magazine/#",
        ["prism"] = "http://www.prismstandard.org/specifications/3.0/PRISM_CV_Spec_3.0.htm#",
    };

    // Properties of publications that these prefixes stood for, which nothing else needs.
    private static readonly HashSet<string> s_old = ["xsd", "msv", "prism"];

    internal static readonly HashSet<string> MetaProperties = Words(
        """
        alternate-script authority belongs-to-collection collection-type display-seq file-as group-position identifier-type meta-auth
        pageBreakSource role source-of term title-type
        """
    );
    internal static readonly HashSet<string> LinkRelations = Words(
        "acquire alternate marc21xml-record mods-record onix-record record voicing xml-signature xmp-record"
    );
    internal static readonly HashSet<string> ItemProperties = Words(
        "cover-image data-nav dictionary glossary index mathml nav remote-resources scripted search-key-map svg switch"
    );
    internal static readonly HashSet<string> ItemRefProperties = Words("page-spread-left page-spread-right");
    internal static readonly HashSet<string> RenditionItemRefProperties = Words(
        """
        align-x-center flow-auto flow-paginated flow-scrolled-continuous flow-scrolled-doc layout-pre-paginated layout-reflowable
        orientation-auto orientation-landscape orientation-portrait page-spread-center page-spread-left page-spread-right spread-auto
        spread-both spread-landscape spread-none spread-portrait
        """
    );
    internal static readonly HashSet<string> RenditionProperties = Words("flow layout orientation spread viewport");
    internal static readonly HashSet<string> MediaProperties = Words("active-class duration narrator playback-active-class");
    internal static readonly HashSet<string> AccessibilityProperties = Words(
        "certifiedBy certifierCredential certifierReport exemption"
    );
    internal static readonly HashSet<string> TermsProperties = Words(
        """
        abstract accessRights accrualMethod accrualPeriodicity accrualPolicy alternative audience available bibliographicCitation
        conformsTo contributor coverage created creator date dateAccepted dateCopyrighted dateSubmitted description educationLevel extent
        format hasFormat hasPart hasVersion identifier instructionalMethod isFormatOf isPartOf isReferencedBy isReplacedBy isRequiredBy
        issued isVersionOf language license mediator medium modified provenance publisher references relation replaces requires rights
        rightsHolder source spatial subject tableOfContents temporal title type valid
        """
    );
    internal static readonly HashSet<string> Structure = Words(
        """
        abstract acknowledgments afterword annoref annotation answer answers appendix aside assessment assessments backlink backmatter
        balloon biblioentry bibliography biblioref bodymatter bridgehead case-study chapter colophon concluding-sentence conclusion
        confidentiality-statement contributors copyright-page cover covertitle credit credits dedication division endnote endnotes
        epigraph epilogue errata example feedback figure fill-in-the-blank-problem footnote footnotes foreword frontmatter fulltitle
        general-problem glossary glossdef glossref glossterm halftitle halftitlepage help imprimatur imprint index index-editor-note
        index-entry index-entry-list index-group index-headnotes index-legend index-locator index-locator-list index-locator-range
        index-term index-term-categories index-term-category index-xref-preferred index-xref-related introduction keyword keywords
        label landmarks learning-objective learning-objectives learning-outcome learning-outcomes learning-resource learning-resources
        learning-standard learning-standards list list-item loa loi lot lov marginalia match-problem multiple-choice-problem note noteref
        notice opener ordinal other-credits page-list pagebreak panel panel-group part practice practices preamble preface prologue
        pullquote qna question referrer rearnote rearnotes revision-history seriespage sidebar sound-area subchapter subtitle table table-cell
        table-row text-area tip title titlepage toc toc-brief topic-sentence true-false-problem volume warning
        antonym-group condensed-entry def dictentry dictionary etymology example gram-info idiom part-of-speech part-of-speech-group
        part-of-speech-list phonetic-transcription phrase-group phrase-list sense-group sense-list synonym-group tran tran-info
        region-based data-nav learning-resources collection
        """
    );
    internal static readonly HashSet<string> DeprecatedStructure = Words(
        """
        annoref annotation biblioentry bridgehead endnote help marginalia note rearnote rearnotes sidebar subchapter warning
        """
    );
    internal static readonly HashSet<string> MathPresentation = Words(
        """
        annotation annotation-xml maction maligngroup malignmark math menclose merror mfenced mfrac mglyph mi mlabeledtr mlongdiv
        mmultiscripts mn mo mover mpadded mphantom mprescripts mroot mrow ms mscarries mscarry msgroup msline mspace msqrt msrow mstack
        mstyle msub msubsup msup mtable mtd mtext mtr munder munderover none semantics
        """
    );

    private readonly Dictionary<string, string> _prefixes;
    private HashSet<string> _overridden = [];

    private Vocabularies(Dictionary<string, string> prefixes) => _prefixes = prefixes;

    /// <summary>The prefixes that may be used, with those that the attribute declares.</summary>
    internal static Vocabularies Read(ValidationContext context, string path, XAttribute? declaration, bool isPackage)
    {
        var prefixes = new Dictionary<string, string>(s_reservedInPackage, StringComparer.Ordinal);
        foreach ((string name, string url) in s_reservedInContent)
        {
            if (!isPackage)
                prefixes[name] = url;
        }

        if (declaration is null)
            return new Vocabularies(prefixes);
        string[] words = Split(declaration.Value);
        var overridden = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < words.Length; i += 2)
        {
            string name = words[i].TrimEnd(':');
            if (name.Length == words[i].Length)
            {
                context.Error("OPF-004c", path, declaration, $"The prefix '{name}' is not followed by a colon.");
                if (i + 1 < words.Length && words[i + 1] == ":")
                    i++;
            }

            if (i + 1 == words.Length)
            {
                context.Error("OPF-005", path, declaration, $"The prefix '{name}' has no URL.");
                break;
            }

            string url = words[i + 1];
            if (name == "_")
                context.Error("OPF-007a", path, declaration, "The prefix '_' may not be declared.");
            else if (url == "http://purl.org/dc/elements/1.1/")
                context.Error("OPF-007c", path, declaration, "The Dublin Core elements may not have a prefix.");
            else if (url is StructureUrl || url.StartsWith("http://idpf.org/epub/vocab/package/", StringComparison.Ordinal))
                context.Error("OPF-007b", path, declaration, $"The usual vocabulary may not have the prefix '{name}'.");
            else if (
                (s_reservedInPackage.TryGetValue(name, out string? known) || s_reservedInContent.TryGetValue(name, out known))
                && known != url
            )
            {
                overridden.Add(name);
                context.Warn("OPF-007", path, declaration, $"The reserved prefix '{name}' is declared with another URL.");
            }

            if (s_old.Contains(name))
                context.Warn("OPF-086c", path, declaration, $"The prefix '{name}' is deprecated.");
            prefixes[name] = url;
        }

        return new Vocabularies(prefixes) { _overridden = overridden };
    }

    /// <summary>Splits a word at its prefix and reports one that is not declared; false when the word says nothing.</summary>
    internal bool TryResolve(ValidationContext context, string path, XObject at, string word, out string prefix, out string name)
    {
        (prefix, name) = ("", word);
        int colon = word.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
            return true;
        (prefix, name) = (word[..colon], word[(colon + 1)..]);
        if (prefix.Length == 0 || name.Length == 0)
        {
            context.Error("OPF-026", path, at, $"The word '{word}' is malformed.");
            return false;
        }

        if (!_prefixes.ContainsKey(prefix))
        {
            context.Error("OPF-028", path, at, $"The prefix '{prefix}' is not declared.");
            return false;
        }

        if (s_old.Contains(prefix) && !_overridden.Contains(prefix))
            context.Warn("OPF-086c", path, at, $"The prefix '{prefix}' is deprecated.");
        return true;
    }

    internal static bool IsStructure(string word) => Structure.Contains(word);

    internal static string[] Split(string? text) => text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

    internal static HashSet<string> Words(string text) => new(Split(text), StringComparer.Ordinal);
}
