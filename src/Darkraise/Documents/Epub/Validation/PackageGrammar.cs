using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The elements and attributes of the files that hold a book together.</summary>
internal static class PackageGrammar
{
    internal static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    internal static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    internal static readonly XNamespace Container = "urn:oasis:names:tc:opendocument:xmlns:container";
    internal static readonly XNamespace Smil = "http://www.w3.org/ns/SMIL";
    internal static readonly XNamespace Ncx = "http://www.daisy.org/z3986/2005/ncx/";

    private static readonly Dictionary<string, string> s_package = new(StringComparer.Ordinal)
    {
        [Opf.NamespaceName] = "",
        [Dc.NamespaceName] = "dc",
        [HtmlGrammar.Xml] = "xml",
        ["http://www.w3.org/2001/XMLSchema-instance"] = "xsi",
    };

    internal static readonly Grammar Epub3 = new(
        s_package,
        """
        package; #order metadata! manifest! spine! guide? bindings? collection; version! unique-identifier! prefix id=id dir=direction xml:lang
        metadata; dc:identifier+ dc:title+ dc:language+ dc:contributor dc:coverage dc:creator dc:date? dc:description dc:format dc:publisher dc:relation dc:rights dc:source dc:subject dc:type meta link;
        dc:identifier dc:language dc:date dc:format dc:source dc:type; #text; id=id
        dc:title dc:contributor dc:coverage dc:creator dc:description dc:publisher dc:relation dc:rights dc:subject; #text; id=id dir=direction xml:lang
        meta; #text; property refines scheme id=id dir=direction xml:lang name content
        link; ; href! rel media-type properties=text refines id=id hreflang
        manifest; item+; id=id
        item; ; id!=id href! media-type! fallback media-overlay properties
        spine; itemref+; id=id toc page-progression-direction=page-direction
        itemref; ; idref! linear=yes-no id=id properties
        guide; reference+
        reference; ; type! href! title id=id
        bindings; mediaType+
        mediaType; ; media-type! handler!
        collection; metadata? collection link; role! id=id dir=direction xml:lang
        """,
        "",
        IsValue
    )
    {
        OwnPrefix = "opf",
    };

    internal static readonly Grammar Epub2 = new(
        s_package,
        """
        package; #order metadata! manifest! spine! tours? guide?; version! unique-identifier! id=id xml:lang
        metadata; dc-metadata x-metadata dc:identifier dc:title dc:language dc:contributor dc:coverage dc:creator dc:date dc:description dc:format dc:publisher dc:relation dc:rights dc:source dc:subject dc:type meta; id=id
        dc-metadata; dc:identifier dc:title dc:language dc:contributor dc:coverage dc:creator dc:date dc:description dc:format dc:publisher dc:relation dc:rights dc:source dc:subject dc:type
        x-metadata; meta
        dc:identifier; #text; id=id opf:scheme xsi:type
        dc:date; #text; id=id opf:event xsi:type
        dc:creator dc:contributor; #text; id=id xml:lang opf:role opf:file-as
        dc:language dc:format dc:type; #text; id=id xsi:type
        dc:title dc:coverage dc:description dc:publisher dc:relation dc:rights dc:source dc:subject; #text; id=id xml:lang xsi:type
        meta; ; name! content! scheme id=id xml:lang
        manifest; item+; id=id
        item; ; id!=id href! media-type! fallback fallback-style required-namespace required-modules
        spine; itemref+; id=id toc!
        itemref; ; idref! linear=yes-no id=id
        tours; tour+
        tour; site+; id=id title!
        site; ; href! title!
        guide; reference+
        reference; ; type! href! title id=id
        """,
        "",
        IsValue
    )
    {
        OwnPrefix = "opf",
        AllowsForeignAttributes = true,
    };

    internal static readonly Grammar Ocf = new(
        new(StringComparer.Ordinal) { [Container.NamespaceName] = "" },
        """
        container; #order rootfiles! links?; version!=one
        rootfiles; rootfile+
        rootfile; ; full-path media-type
        links; link+
        link; ; href! rel! media-type
        """,
        "",
        IsValue
    )
    {
        AllowsForeignAttributes = true,
    };

    internal static readonly Grammar Overlay = new(
        new(StringComparer.Ordinal)
        {
            [Smil.NamespaceName] = "",
            [HtmlGrammar.Ops] = "epub",
            [HtmlGrammar.Xml] = "xml",
        },
        """
        smil; #order head? body!; version!=three epub:prefix
        head; metadata?
        metadata; #any
        body; par seq; epub:textref
        seq; par seq; epub:textref!
        par; text! audio?
        text; ; src!
        audio; ; src! clipBegin=clock clipEnd=clock
        """,
        "id=id epub:type",
        IsValue
    );

    internal static readonly Grammar Toc = new(
        new(StringComparer.Ordinal) { [Ncx.NamespaceName] = "", [HtmlGrammar.Xml] = "xml" },
        """
        ncx; #order head! docTitle! docAuthor navMap! pageList? navList; version!=ncx-version xml:lang dir=direction
        head; smilCustomTest meta+
        smilCustomTest; ; id!=id defaultState override bookStruct
        meta; ; name! content! scheme
        docTitle docAuthor; #order text! audio? img?; id=id
        navInfo; #order text? audio? img?; xml:lang dir=direction
        navLabel; #order text? audio? img?; xml:lang dir=direction
        text; #text; id=id class
        audio; ; src! clipBegin! clipEnd! id=id class
        img; ; src! id=id class
        navMap; #order navInfo navLabel navPoint+; id=id
        navPoint; #order navLabel+ content! navPoint; id!=id class playOrder=positive
        content; ; src! id=id
        pageList; #order navInfo navLabel pageTarget+; id=id class
        pageTarget; #order navLabel+ content!; id=id value=natural type!=page-type class playOrder=positive
        navList; #order navInfo navLabel+ navTarget+; id=id class
        navTarget; #order navLabel+ content!; id!=id value=natural class playOrder=positive
        """,
        "",
        IsValue
    );

    private static bool IsValue(string kind, string value) =>
        kind switch
        {
            "id" => IsName(value.Trim()),
            "one" => value == "1.0",
            "three" => value == "3.0",
            "ncx-version" => value == "2005-1",
            "page-type" => value is "front" or "normal" or "special",
            "positive" => HtmlGrammar.IsValue("natural", value),
            "page-direction" => value is "ltr" or "rtl" or "default",
            "yes-no" => value.Trim() is "yes" or "no",
            "clock" => Overlays.SmilClock.TryParse(value, out _),
            _ => HtmlGrammar.IsValue(kind, value),
        };

    internal static bool IsName(string value)
    {
        try
        {
            System.Xml.XmlConvert.VerifyNCName(value);
            return true;
        }
        catch (Exception error) when (error is System.Xml.XmlException or ArgumentException)
        {
            return false;
        }
    }
}
