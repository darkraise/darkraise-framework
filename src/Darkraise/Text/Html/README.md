# HTML

`Darkraise.Text.Html` reads HTML as browsers do, changes it, finds things in it with XPath, writes it, and makes HTML from
strangers harmless. CSS selectors for it are in `Darkraise.Css`.

```csharp
HtmlDocument page = HtmlParser.Parse("<p id=a>One<p>Two &amp; three");
IReadOnlyList<HtmlNode> found = page.SelectNodes("//p[contains(., 'Two')]");
string markup = page.ToHtml();
string safe = HtmlSanitizer.Default.Sanitize("<p onclick=x()>Hello</p><script>y()</script>"); // <p>Hello</p>
```

## Reading

`HtmlParser.Parse` never refuses anything: mistakes are repaired by the rules of the HTML standard (§13.2). It gives the trees
and tokens that the parser tests of web-platform-tests (corpus `conformance/html`, `HtmlConformanceTests`) and html5lib
(`Html5libTests`) want, but for these:

- scripts do not run, so that `noscript` holds elements;
- processing instructions (`<?a?>`) are comments, as in every browser released by the end of 2026;
- `selectedcontent` holds what the source has in it, not a copy of the chosen option;
- inside `search`, which is read as Chrome 150 reads it; a `frameset` after a `template` is ignored;
- the names of SVG and MathML elements and attributes are in lower case (`foreignobject`, `viewbox`); `NamespaceUri` tells
  what an element belongs to.

`HtmlDocument.IsQuirksMode` tells whether browsers lay the page out as those of old. Line ends stay as
they are written, unless `BrowserLineBreaks` turns them into `\n`. The
limits of `HtmlParserOptions` (`MaxInputLength`, `MaxNodes`, `MaxDepth`, `MaxAttributesPerElement`) end or flatten what is
beyond them. The work and the size of the result grow with the length of the input: elements that a browser would open again
and again with long attributes lose these when the copies hold eight times the input (at least a million characters).

`element.Html(markup)` puts markup into an element, as setting `innerHTML` does. `HtmlParser.ParseFragment` gives a document
whose body holds what was read.

## XPath

All of XPath 1.0's functions are there. Names have no prefixes; `namespace-uri()` tells the namespace of an element, and
`lang()` looks at `lang` and `xml:lang`.

## Making HTML harmless

`HtmlSanitizer` keeps the elements, attributes and addresses that are known to run nothing, and writes the result anew. By
default that is text with headings, lists, tables, links and pictures; names (`id`, `name`) get the prefix `user-content-`,
so that they cannot take the place of those of the page around them. `HtmlSanitizerOptions` changes the lists, the schemes of
addresses, the prefix, and which CSS properties a `style` may set (none by default). Scripts, styles, frames, forms, SVG,
MathML, comments, handlers (`on…`) and addresses with `javascript:` are never kept, whatever the options say.

Use the result where it was meant for: as the content of an element of a page, not in an attribute, a script or a `textarea`.
Links lead anywhere on the web; a host that wants `rel="nofollow"` or no pictures from strangers adds or removes that itself.

## Tables

`Parsing/NamedReferences.g.cs` holds the standard's named characters, written by `tools/webview/named_references.py`.
