# Text and document defects — design

**Written 2026-12-07.** Framework improvement programme, epic M2 #3
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 3; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R66, audit defects D14 to D19 of
`docs/dforge/notes/2026-12-05-framework-audit.md`). darkraise-framework branch `feat/framework-improvement` in
`../darkraise-framework-improvement`, at `08ffeace9`, which holds the finished Jobs reliability and Settings epics
and `master` as of 2026-12-07. Requirement register: `docs/dforge/registers/2026-12-07-text-document-defects.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-07).

1. **Process.** The handoff asked to continue the programme's registers and this is a roadmap epic, so fast mode
   was not offered. `Process: architectural, depth full — interface, approach, risk`.
2. **Where the epic starts.** The Settings branch is finished and not merged, and `master` was 140 commits ahead
   of it. Offered: stack on the Settings branch and merge `master` in; stack without the merge; wait for the owner
   to merge the finished epics first. Answer: **"Stack and sync master (Recommended)"**.
   `feat/framework-improvement` was fast-forwarded to `auto/settings-di-utility-defects` (`68f0362f8`) and `master`
   was merged into it (`08ffeace9`, programme requirement R1). One conflict, in `CHANGELOG.md`, was resolved by
   keeping both sides' entries. `master` changed no file under `src/Darkraise/Text` or `src/Darkraise/Documents`.
   After the merge the Text and Documents tests passed (737 in the framework host, 0 failed).
3. **D14, values in the old unauthenticated format.** Offered: `Decrypt` reads only the authenticated format and
   an explicit obsolete method reads old values; keep the fallback for values that do not start with the version
   byte; remove the old format. Answer: **"Separate explicit method (Recommended)"**. As offered: `Decrypt` reads
   only the authenticated format; old values are read through a new method marked obsolete, with a helper that
   re-encrypts them (§3.1).
4. **D15, the parser option `DecodeEntities = false`.** Offered: remove the option; keep it and write such nodes
   back verbatim; keep it and escape anyway. Answer: **"Remove the option (Recommended)"**. As offered: the parser
   always decodes, a text node always holds plain characters, and output always escapes (§3.2).
5. **D16, attributes in XPath results.** Offered: `HtmlAttribute` derives from `HtmlNode`; a wrapper node type.
   Answer: **"HtmlAttribute is a node (Recommended)"**. As offered: `SelectNodes` returns the element's own
   attribute objects, `NodeValue` and `InnerText` give the value, and adding a child to one throws (§3.4).
6. **Ruled without asking** (design choices made while writing this spec; each is open to the spec review):
   - Two parser defects found while probing D15 are taken into this epic as register rows 7 and 8 (§3.3): a
     `script` element never ends at `</script>` and swallows the rest of the document, and a `<` inside raw text
     that does not start the element's end tag is rewritten as `</`. Without both fixed, no statement about
     writing raw text back unchanged can hold. The spec review asks the owner to confirm this scope.
   - `HtmlWriterOptions.EncodeEntities` is removed with the parser option (§3.2). With it off, a serialisation
     path would not escape, which R66 rules out, and its one coherent use was a tree parsed with decoding off.
   - `title` and `textarea` text is decoded by the parser and escaped on output (§3.3). Today the parser leaves
     their character references undecoded and `InnerText` hides that by decoding a second time. HTML treats both
     as escapable text, and under decision 4 a text node always holds plain characters.
   - The elements whose text is neither decoded nor escaped are `script`, `style` and `xmp`: the three the
     tokenizer reads without decoding once `title` and `textarea` are moved. The parser keeps decoding inside
     `iframe`, `noscript` and `noframes` and keeps parsing `plaintext` and `noembed` as markup; that differs from
     the HTML standard and is register row 10, not this epic's.
   - Text is escaped as `&amp;`, `&lt;`, `&gt;`; attribute values also escape the quote character in use (§3.2).
     A no-break space is written as the character, as today.
   - Comment data, element names and attribute names are written as given (§3.2). HTML has no escape for them;
     refusing or rewriting them is a different change, recorded as register row 9.
   - `Decrypt` lets the platform's authentication failure through as a `CryptographicException` and does not
     hide which check failed (§3.1). The format checks read only what an outside party already sees (length and
     first byte), so they reveal nothing.
   - The new methods are named `DecryptUnauthenticated` and `MigrateUnauthenticated`, beside the existing
     `DecryptLegacy` and `MigrateLegacy`, which read the older TripleDES format and are not changed.
   - `DecryptUnauthenticated` accepts a value that starts with the version byte (§3.1). One old value in 256 has
     a random salt that starts with it, and those values must stay readable through the explicit method.
   - A single-step `@name` path returns a node-set like every other path (§3.4). `XPathEvaluator.Evaluate`
     therefore returns a node list for it, not a string, and an expression that compares a missing attribute
     follows XPath: it equals nothing, the empty string included.
   - Document order places an attribute after its element and before that element's first child, and an
     element's attributes in the order the element holds them (§3.4), as XPath 1.0 allows.
   - The `preceding` axis is enumerated nearest node first (§3.4). Today `preceding::*[1]` selects a previous
     sibling where XPath selects that sibling's last descendant. It is the same code as D16 and is fixed with it.
   - No order index is stored on nodes (§3.4). The tree is mutable, so a stored index would go stale; order is
     computed per evaluation, and only for a result that can be out of order.
   - `EpubReader.Read` takes the limits `EpubPackage.Open` already defaults to (§3.5): 10,000 entries, 64 MiB an
     entry, 512 MiB expanded in total, a compression ratio of 200. A caller with a larger book passes its own
     `EpubPackageOptions`.
   - `EpubArchive` is kept and fixed, not removed (§3.5). Nothing in the framework uses it, but it is public and
     the fix is one argument.
   - An `EpubArchive` whose file is not a ZIP archive closes the file before it throws (§3.5). Today the handle
     stays open until the garbage collector runs, which is the same symptom as D19 for the next opener.
   - After the critic (see `## Critic findings`): the entity decoder's handling of a reference without `;` is
     taken into this epic as register row 11 (§3.2), because removing `DecodeEntities` removes the only way
     around it; old values are chosen for migration by where they came from, never by a failure of `Decrypt`,
     and R66's sentence about the unauthenticated path is read as a statement about `Decrypt` (§3.1); the shared
     serialiser keeps the writer's limit of 1,024 levels and writes unrepresentable characters as numeric
     references (§3.2); `OwnerDocument` becomes virtual and `Remove()` works on an attribute (§3.4). The spec
     review asks the owner to confirm row 11's scope and the reading of R66.
   - CI early run: none. `CLAUDE.md` records the owner's rule of 2026-11-29, "CI runs once per epic, pushed at
     its end". Whether the run pushes at its end is asked at the spec review (§5).

Early CI: none

Finish: keep

Worktree: in-place

## 1. Problem

The audit found six defects in `Darkraise.Text` and `Darkraise.Documents.Epub`. Two are security hazards.

- **D14.** `TextEncryptor.Decrypt` tries the authenticated AES-GCM format and, when authentication fails, falls
  through to the old unauthenticated AES-CBC format (`src/Darkraise/Text/TextEncryptor.cs:62-76`). A tampered
  value or a wrong key reaches the CBC path, whose padding errors can reveal plaintext to anyone who can submit
  values and see failures.
- **D15.** HTML text is written without escaping. The parser decodes `&lt;` to `<`, and `HtmlTextNode.OuterHtml`
  writes that `<` back raw (`Core/HtmlTextNode.cs:29-35`); `HtmlDocument.ToHtml` and `Save` go through `OuterHtml`
  (`Core/HtmlDocument.cs:371-410`). A document that contained the text `<script>` as harmless escaped characters
  is written as a real script element. `InnerText` decodes a second time, so `&amp;lt;` reads as `<`.
- **D16.** XPath node-sets are not in document order: reverse axes stay reversed and a union appends its right
  side (`XPath/Expressions/LocationPath.cs:220-240`, `UnionExpression.cs:64-83`). The attribute axis yields no
  nodes, so `//a/@href` returns nothing (`LocationPath.cs:54-58,166-169`).
- **D17.** `EpubReader.Read` opens a package with every size limit turned off and then loads every resource into
  memory (`Documents/Epub/EpubReader.cs:7-12`), so a small crafted archive can exhaust memory.
- **D18.** `EpubWriter` writes the `mimetype` entry compressed (`EpubWriter.cs:421`,
  `Extensions/ZipArchiveExt.cs:20-25`); the format requires it stored, and readers that check the first bytes of
  the file reject the book.
- **D19.** `EpubArchive` opens its file with the default share mode (`EpubArchive.cs:22`), so a second reader of
  the same file fails.

A probe on 2026-12-07 (a file-based C# program against `src/Darkraise`, run on this host) confirmed D15, D16, D18
and D19 and found two more parser defects, both in the same raw-text code D15's fix depends on:

- **Row 7.** A `script` element never ends. `HtmlTokenizer.HandleScriptDataEndTagOpen`
  (`Parsing/HtmlTokenizer.cs:1069-1082`) does not accept the `/` of `</script>`, so the script's text runs to the
  end of the input: `<body><script>var x = 1;</script><p>after</p></body>` has no `p` element. Every page with a
  script loses everything after it.
- **Row 8.** Inside raw text, a `<` followed by a letter is treated as the start of an end tag
  (`HtmlTokenizer.cs:1127-1171`, and the same in the script states). When the name does not match it is written
  back as `</name`, so `<style>a <i>b</i></style>` holds the text `a </i>b</i>`, and a start tag with the
  element's own name ends the element.

What the probe printed for the text `a &amp; b &lt;i&gt; &amp;lt;` inside each element, today:

| Element | Text node holds | `InnerText` | `OuterHtml` writes |
|---|---|---|---|
| `p`, `pre`, `noscript`, `iframe`, `noframes` | `a & b <i> &lt;` | `a & b <i> <` (decoded twice) | `a & b <i> &lt;` (unescaped) |
| `title`, `textarea`, `style`, `xmp` | `a &amp; b &lt;i&gt; &amp;lt;` (not decoded) | `a & b <i> &lt;` | the source text |
| `script` | the source text and the rest of the document | — | — |

## 2. Scope

In scope: `src/Darkraise/Text/TextEncryptor.cs`; `src/Darkraise/Text/Html` (the tokenizer's decoding and raw-text
states, the nodes' serialisation, `HtmlWriter`, the two options, `HtmlAttribute`, `HtmlNodeType`, the XPath
evaluator); `src/Darkraise/Documents/Epub` (`EpubReader`, `EpubWriter`, `ZipArchiveExt`, `EpubArchive`); their
tests in `tests/Darkraise.Core.Tests`; `CHANGELOG.md` and `CLAUDE.md`.

Out of scope:

- The performance findings of the same modules (P41, P42, P45): milestone M5. This epic must not make them
  worse by more than §3.4 allows.
- HTML conformance beyond rows 7 and 8: register row 10.
- Comment data and names written as given: register row 9.
- `EpubBook` still holds every resource in memory; this epic bounds the total, it does not stream.
- `DecryptLegacy` and `MigrateLegacy` (TripleDES) are unchanged.
- Nothing changes under `src/Darkraise/{Jobs,Data,Imaging,Settings,DependencyInjection}`, `Darkraise.Jobs.EFCore`,
  `Darkraise.DataProvider.EFCore*`, `Darkraise.WpfEx` or `src/Darkraise.Win32UI`.

Consumers. Inside the framework only `Net/ProxyProviders/SslProxiesProvider.cs` and `FreeProxyListProvider.cs`
use the HTML parser; nothing uses `TextEncryptor` or the EPUB types. Among the apps under `/root/repositories`,
none calls `TextEncryptor` or the HTML module (darkcloud and darkhold parse HTML with other libraries); darkhold
calls `EpubReader.Read(path)` and `EpubPackage.Open(path)`, and darkcloud `new EpubWriter()`.

## 3. Design

### 3.1 TextEncryptor (D14)

`Decrypt(value, key)` reads one format: `[version 2][salt 16][nonce 12][tag 16][ciphertext]`.

1. Base64-decode the value (`FormatException` for invalid Base64, as today).
2. Fewer than 45 bytes, or a first byte other than the version byte: throw `CryptographicException` saying the
   value is not in the authenticated format.
3. Derive the key and decrypt with AES-GCM. A failed authentication (wrong key, any changed byte) throws the
   platform's `CryptographicException`. There is no other path: the method `TryDecryptAuthenticated` and the
   fall-through are removed.

Two public methods are added, both `[Obsolete]` with a message that says when they may be used:

- `DecryptUnauthenticated(value, key)` reads the old format `[salt 16][iv 16][ciphertext]` (AES-256-CBC, PKCS7,
  the same key derivation). It is today's private `DecryptUnauthenticated` with the existing length check. Its
  message says to call it only on values from a store the application controls, never on input an outside party
  can submit, because its failures can reveal plaintext.
- `MigrateUnauthenticated(value, key)` returns the value unchanged when `Decrypt` reads it, so running a
  migration twice is harmless; otherwise it returns `Encrypt(DecryptUnauthenticated(value, key), key)`.

Both decode the decrypted bytes as strict UTF-8 and throw `CryptographicException` when they are not valid: a
wrong key that happens to pass the padding check then fails, where today it returns replacement characters that
a migration would store over the real value.

An old value cannot be told from an authenticated one by its bytes (one old value in 256 starts with the version
byte). An application therefore picks the values to migrate by where they came from, such as a column written
before the upgrade or a format marker of its own, and never by catching a failure of `Decrypt`: that would send a
tampered or wrong-key authenticated value down the unauthenticated path, which is D14 again. The obsolete
messages and the XML comments say so. R66's sentence, "a value in the authenticated format never reaches the
unauthenticated path", is met by `Decrypt`, the only method a caller uses on values of unknown origin; the two
obsolete methods are the unauthenticated path, entered by name (decision 3).

`Encrypt` is unchanged. The class summary, which says old data "still decrypts", is rewritten.

### 3.2 HTML text model and serialisation (D15)

One model: **a text node's `Text` and an attribute's `Value` are the characters themselves.** The parser decodes
character references into them; every serialisation path escapes them.

Parser:

- `HtmlParserOptions.DecodeEntities` is removed. The tokenizer always decodes character references in ordinary
  text and in attribute values (`HtmlTokenizer.cs:312,601,625,649`).
- A named reference without its `;` is decoded only for the names the HTML standard allows without one (`amp`,
  `lt`, `copy`, `nbsp` and the rest of that list), and in an attribute value not at all when the next character
  is `=` or a letter or digit (register row 11). Today any name in the table is decoded with or without the `;`
  (`HtmlTokenizer.cs:1563-1585`), so `href="/s?q=x&lang=en"` parses to `/s?q=x〈=en`; `DecodeEntities = false`
  was the only way around it, and this epic removes that option.
- `title` and `textarea` are escapable text: no tags are recognised inside them, as today, and character
  references are now decoded.
- `script`, `style` and `xmp` are raw text: no tags are recognised and nothing is decoded (§3.3).

Nodes:

- `HtmlTextNode.InnerText` returns `Text`. The second decode is removed.
- `HtmlTextNode.OuterHtml` and `InnerHtml` return the text escaped, or verbatim when the node's parent is a raw
  text element. `HtmlTextNode.ToString()` keeps returning `Text`, the characters: it is not markup.
- `HtmlAttribute.ToString()` writes `name="value"` with the value escaped, quotes included for an empty value,
  as it does today.

Serialisation. There is one internal serialiser. `HtmlElement.OuterHtml`, `InnerHtml` and `ToString`,
`HtmlDocument.OuterHtml`, `InnerHtml`, `ToHtml`, the four `Save` overloads and `ToString`, the
`HtmlCollectionExtensions` and `HtmlElementExtensions` helpers that return markup, and `HtmlWriter` all go
through it. These are "the serialisation paths" of the acceptance statements, and there is one place that
escapes:

- text: `&` → `&amp;`, `<` → `&lt;`, `>` → `&gt;`;
- attribute values: the same three and the quote character in use (`"` → `&quot;`, or `'` → `&#39;` under
  `HtmlWriterOptions.AttributeQuoteChar = '\''`);
- text whose parent is `script`, `style` or `xmp`: written verbatim.

`HtmlWriterOptions.EncodeEntities` is removed. `HtmlWriter`'s raw-text set gains `xmp`.

Three properties of the shared serialiser, each decided here:

- Whether a text node is raw is read from its real parent, also when the node itself is what is written
  (`HtmlWriter.Write(textNode)` starts today as if the parent were not raw, `HtmlWriter.cs:102,152`).
  `HtmlWriter.Write` of an attribute writes `name="value"`.
- It keeps `HtmlWriter`'s limit of 1,024 nesting levels (`HtmlWriter.cs:326-331`) on every path and throws
  `InvalidOperationException` beyond it. The node properties recurse without a limit today and overflow the
  stack on a deep enough tree; a stated limit is the smaller change than an iterative writer.
- The paths that write through an encoding (`Save` to a path, `HtmlWriter.WriteToStream`) write a character the
  document's `Encoding` cannot represent as a numeric character reference. With decoding always on, a page in a
  single-byte encoding that holds `&#x4E2D;` would otherwise be saved with `?` in its place.

Apart from escaping, each path writes the markup it writes today: the node properties stay compact (no
indentation, no added line breaks), and `HtmlWriter` keeps its options. Comment data, doctype, element names and
attribute names are written as given (register row 9).

The sets of raw-text element names in the tokenizer, the tree builder and the writer disagree today
(`HtmlTokenizer.cs:78`, `HtmlTreeBuilder.cs:120`, `HtmlWriter.cs:29`). The tokenizer and the serialiser read one
internal definition of "raw text" (`script`, `style`, `xmp`) and of "escapable text" (`title`, `textarea`) from
`HtmlConstants`. The tree builder's set answers a different question (which elements take no child elements) and
keeps its members.

The invariant this gives, and the tests check (§4): for a tree the parser built, changed through the API only in
the values of its text nodes and attributes, `Parse(serialise(tree))` is the same tree, as long as no raw-text
element's text contains its own end tag and no comment contains `-->`. A tree whose shape the API changed
(adjacent or empty text nodes, an element inside a raw-text element, nesting the parser would repair) is outside
it.

### 3.3 Raw text in the tokenizer (rows 7 and 8)

Both raw states (`RawText` for `style`, `xmp`, `title`, `textarea`; `ScriptData` for `script`) follow one rule:

- The element ends at `</` followed by its own name, compared without case, followed by whitespace, `/` or `>`.
  Anything else is text.
- A `<` that does not begin that sequence is kept as `<`. Nothing is rewritten: `<b>` stays `<b>`, `</i>` stays
  `</i>`, and a start tag with the element's own name is text.
- In `title` and `textarea` a `&` starts a character reference, decoded as in ordinary text. In `script`, `style`
  and `xmp` it is a plain character.
- At the end of input the text collected so far is the element's text, as today.

The script states get the `/` they lack, which is what ends the element (row 7). The escaped-script states of
the HTML standard (`<!--` inside a script) are not added: register row 10.

### 3.4 XPath (D16)

**Attributes are nodes.** `HtmlAttribute` derives from `HtmlNode` and stays sealed, with its constructor and its
`Name`, `Value` and `OwnerElement` members unchanged. `HtmlNodeType` gains `Attribute = 6`.

| Member | On an attribute |
|---|---|
| `NodeType`, `NodeName` | `Attribute`, the attribute's name |
| `NodeValue`, `InnerText` | the value (`NodeValue` can set it) |
| `InnerHtml` | the value, escaped |
| `OuterHtml`, `ToString()` | `name="value"`, escaped (§3.2) |
| `ParentNode`, siblings, children, `Ancestors()` | `null` and empty, as in the DOM |
| `OwnerDocument` | the owner element's document |
| `Clone` | a detached attribute with the same name and value |
| `AppendChild`, `InsertBefore`, `ReplaceChild` | throw `HtmlDomException` |
| `Remove()` (`HtmlNodeExtensions`) | removes the attribute from its element |

An attribute is never a child: giving one to `AppendChild`, `InsertBefore` or `ReplaceChild` of any node throws
`HtmlDomException`, and `ChildNodes`, `Descendants()` and the `child` and `descendant` axes never return one.

`HtmlNode.OwnerDocument` becomes virtual and `HtmlAttribute` overrides it to return its element's document, so
no stored field has to be kept current when an attribute is added, removed or cloned. From an attribute, the
root of an absolute path and the document `id()` searches are those of its element. `Remove()` would do nothing
on a node without a parent; on an attribute it removes it from `OwnerElement`, so a loop that removes the nodes
`//@*[starts-with(name(), 'on')]` returns does remove them.

**Axes.** The `attribute` axis of an element yields its attribute objects, in the order the element holds them;
of any other node, nothing. `@name` matches without case, as attribute lookup does; `@*` and
`attribute::node()` match every attribute; `text()` and `comment()` never match one. From an attribute, `self`
is the attribute, `parent` is its element, `ancestor` and `ancestor-or-self` continue from that element, the
`child`, `descendant` and sibling axes are empty, `following` is every non-attribute node after it in document
order (so it starts with the element's children), and `preceding` is every non-attribute node before its element
that is not an ancestor.

The special case that turns a single-step `@name` into a string is removed, so `@name` is a node-set wherever it
appears. The string value of an attribute is its value, and `name()` and `local-name()` give its name, so
`[@class]`, `[@id='x']`, `contains(@href, 'x')` and `string(@href)` give what they give today for an attribute
that exists and has a value. Three results change, each to what XPath 1.0 says: `XPathEvaluator.Evaluate("@name",
node)` returns a node list; a comparison with a missing attribute is false (`[@title='']` and `[@title!='x']` no
longer select an element without `title`); and an attribute with an empty value exists, so `//input[@disabled]`
selects `<input disabled>` and `//input[not(@disabled)]` does not, where today it is the other way round.

**Document order.** Every node-set a location path, a union or a filter expression returns is in document order
and holds each node once. Document order is the order of start tags; an attribute comes after its element and
before the element's first child; one element's attributes keep the order `Attributes` enumerates them. Nodes of
a second tree (a detached subtree reached through a union or `id()`) follow every node of the first, each tree
in the order it was first met.

**Position.** A predicate counts along its axis: for the reverse axes (`ancestor`, `ancestor-or-self`,
`preceding`, `preceding-sibling`) position 1 is the node nearest the context node. The step's result is then put
in document order. The `preceding` axis is enumerated nearest first, which it is not today. A predicate on a
parenthesised expression, `(//a)[1]`, counts in document order.

**Cost.** Order is computed inside one evaluation and nothing is stored on a node. A step taken from a single
context node along a forward axis is already in order and costs nothing extra. A step with more than one context
node, a reverse axis or a union gets its order from one numbering pass over the tree, made at most once per
evaluation; a result the numbers show to be in order already is not sorted. The abbreviated step `//X` whose
predicates use no position (`position()`, `last()`, a number) is evaluated as `descendant::X`, which from one
context node is in order with nothing to number. The plan measures `//div` and `//a/@href` over a generated document of 50,000 elements before and
after (median of 15 runs, Release) and records both in register row 3's note. If the forward-only path `//div`
is more than 1.5 times slower afterwards, row 3 is left `doing` for the owner with the figures; the correctness
statements do not depend on it.

### 3.5 EPUB (D17, D18, D19)

**D17.** Each `EpubReader.Read` overload gains a last parameter `EpubPackageOptions? options = null`; `null`
means `new EpubPackageOptions()`, the limits `EpubPackage.Open` already applies by default. The unlimited
`LegacyPackageOptions` is removed. A package over a limit throws `EpubParseException` from the checks that exist
(`EpubPackage.cs:365-411` on the sizes the archive declares, and the counting stream on the bytes actually read),
before `Materialize` holds more than `MaxExpandedBytes`. The plan reads every `.epub` file under
`/root/repositories` (the fixtures and samples of darkhold and darkcloud) with the defaults and records in
register row 4's note how many are refused and by which limit. The owner's library is not on this host; darkhold
already opens each book it serves through `EpubPackage.Open(path)` with the same defaults. The ratio limit
applies to an entry of any size (`EpubPackage.cs:400-406`); whether small entries should be exempt is register
row 12, since changing it changes `EpubPackage.Open` too.

**D18.** `EpubWriter.Write` creates the `mimetype` entry first, with `CompressionLevel.NoCompression`, through a
`ZipArchiveExt.CreateEntry` overload that takes the level. The probe showed what .NET 10 writes for such an
entry, to a seekable and to a forward-only stream: method 0, an extra-field length of 0, and
`mimetypeapplication/epub+zip` at byte offset 30. Every other entry keeps the default compression.

**D19.** `EpubArchive(string)` opens the file with `FileShare.Read`, as `EpubReader` and `EpubPackage` do. All
three constructors dispose the stream when `ZipArchive` refuses it, unless it is a caller's stream passed with
`leaveOpen: true`, as `EpubPackage` does. `EpubArchive(byte[])` throws `ArgumentNullException` for `null`.

### 3.6 Public surface and compatibility

Added: `TextEncryptor.DecryptUnauthenticated`, `TextEncryptor.MigrateUnauthenticated` (both obsolete);
`HtmlNodeType.Attribute`; the `options` parameter of `EpubReader.Read`; `ZipArchiveExt.CreateEntry(archive, file,
data, level)`.

Removed: `HtmlParserOptions.DecodeEntities`, `HtmlWriterOptions.EncodeEntities`.

Changed types: `HtmlAttribute` now derives from `HtmlNode`; `HtmlNode.OwnerDocument` is virtual.

Behaviour changes, each a `CHANGELOG.md` entry under `Changed`, the first marked **Breaking**:

1. `TextEncryptor.Decrypt` refuses a value in the old AES-CBC format; such values are read with
   `DecryptUnauthenticated`.
2. `OuterHtml`, `InnerHtml`, `ToHtml`, `Save`, `ToString` of an element or a document and
   `HtmlAttribute.ToString` escape text and attribute values. Code that put markup into a text node to have it written as markup now gets it escaped.
3. `InnerText` no longer decodes a second time.
4. Text in `title` and `textarea` is decoded when parsed.
5. A `script` element ends at its end tag, so documents with scripts now have the content after them; a `<` in
   raw text is kept as written.
6. `//a/@href` and every other attribute step return attribute nodes; `Evaluate("@name", node)` returns a node
   list; a comparison with a missing attribute is false; `[@x]` and `not(@x)` see an attribute with an empty
   value.
7. XPath node-sets are in document order, and `preceding::*[n]` counts from the nearest node. Code that relied
   on `ancestor::*` results coming nearest first reads them in the other order.
8. `EpubReader.Read` refuses a package over the default limits; a caller passes `EpubPackageOptions` for a
   larger one.
9. `EpubWriter` stores `mimetype`; the bytes of every written book change.
10. A named character reference without `;` is decoded only for the names HTML allows without one, and never in
    an attribute value before `=`, a letter or a digit, so `&lang=` in a URL stays as written.
11. `OuterHtml`, `InnerHtml`, `ToHtml`, `Save` and `ToString` throw `InvalidOperationException` for a tree nested
    deeper than 1,024 levels, as `HtmlWriter` does.
12. `Save` to a path and `HtmlWriter.WriteToStream` write a character the document's encoding cannot represent as
    a numeric character reference, not as `?`.
13. `TextEncryptor.DecryptUnauthenticated` refuses bytes that are not valid UTF-8.

The two proxy providers are the framework's only callers of the parser, and they have no tests. Both select
`//table//tr`, then `td` under each row, and read `InnerText` (`SslProxiesProvider.cs:45-59`,
`FreeProxyListProvider.cs:45-59`). Change 7 can reorder the rows of nested tables, which neither provider
depends on, and change 5 means a table that follows a script is now found. This epic does not change them.

### 3.7 Documentation

`CHANGELOG.md` gets the entries of §3.6. `CLAUDE.md`'s Text line names `TextEncryptor` without detail and needs
no change unless a sentence there becomes wrong. The XML comments of `HtmlTextNode` (which describe `Text` as
"raw" and say entities "must already be encoded"), `HtmlAttribute`, `TextEncryptor` and `EpubReader` are
rewritten to say what the code now does.

## 4. Testing

- The tests live with the existing ones in `tests/Darkraise.Core.Tests` on `Darkraise.Testing`
  (`Text/TextEncryptorTests.cs`, `Text/Html/HtmlParserTests.cs`, `HtmlDomTests.cs`, `XPathTests.cs`,
  `Documents/Epub/`), so each runs under the JIT and in the NativeAOT host.
- Each of D14 to D19 and rows 7 and 8 has at least one regression test that is run and seen to fail on the code
  before its fix (programme spec §5): A2 for D14, A6 and A7 for D15, A15, A16 and A17 for D16, A21 for D17, A23
  for D18, A24 for D19, A11 for row 7, A12 for row 8.
- A2 builds its old-format value in the test with AES-CBC and the same key derivation, choosing a salt whose
  first byte is the version byte, so the value is one today's `Decrypt` reads through the fall-through.
- The serialisation statements name every path. One helper in the tests returns the markup from each of them for
  a node, and the statements are checked against all of its results.
- The two existing tests that set `DecodeEntities` (`HtmlParserTests.cs:847,859`) are rewritten: the first drops
  the option, the second is replaced by a test of the decoded result. `Parse_DefaultOptions_DecodeEntitiesIsTrue`
  (`HtmlParserTests.cs:871`) is deleted with the option. Existing tests that assert unescaped output
  or a twice-decoded `InnerText` are corrected to the new behaviour and listed in the plan with the reason;
  every other existing test passes unchanged.
- D17's limits are tested with small `EpubPackageOptions` values for each limit, and the defaults by two cheap
  packages: one with 10,001 empty entries and one whose single entry is 1 MiB of zeros (a ratio over 200). No
  test writes hundreds of megabytes.
- D19's test opens the same file twice. The probe showed that on Linux a second open fails with `IOException`
  while a handle with the default share mode is open, so the test fails before the fix on this host and on the
  runners.
- The whole core suite runs once at the end, with the baseline of known foreign failures the Jobs and Settings
  registers record.

## 5. CI

A push to `feat/**` runs the core suite on `ubuntu-24.04` under the JIT and NativeAOT. Windows and macOS run only
from `ci.yml`'s dispatch inputs `windows` and `macos`; this host covers neither. One thing here differs by
system: file sharing (D19, A24, A25), which Windows enforces natively and .NET emulates on Linux and macOS.

Whether the run pushes is the owner's choice at the spec review. If it does, the plan's last task pushes HEAD to
`origin feat/text-document-defects` with an explicit refspec and no force, waits for the push run
(`tools/ci-wait.sh --event push`), dispatches `ci.yml` once with `windows=true macos=true`
(`tools/ci-dispatch.sh`), and reads the Text, Html and Epub tests in the core suite. That push also carries the
Settings epic's commits, so the same runs settle the CI its register row 11 records as owed. If it does not, the
plan's last task records the CI as owed in a register row, as the Settings epic did. The failures the Jobs
register records as foreign (rows 11, 12 and 16 of `docs/dforge/registers/2026-12-06-jobs-reliability.md`) are
expected in those runs and are not this epic's. The epic does not merge (`Finish: keep`); the merge gates of
`docs/dforge/gates.md` run when the programme branch merges.

## Acceptance

TextEncryptor (D14)

A1. [test, high] `Decrypt(Encrypt(text, key), key)` returns `text` for an empty string, for ASCII text and for text with characters outside ASCII.
A2. [test, neg, high] A value that starts with the version byte and is a valid old-format (AES-CBC) encryption of some text under the key is refused by `Decrypt` with a `CryptographicException`; `Decrypt` does not return that text.
A3. [test, neg, high] `Decrypt` throws a `CryptographicException` for an authenticated value in which any one byte was changed (the version byte, a salt byte, a nonce byte, a tag byte, a ciphertext byte) and for an unchanged value read with another key.
A4. [test, neg, high] `Decrypt` throws a `CryptographicException` for an old-format value whose first byte is not the version byte and for a value shorter than 45 bytes.
A5. [test, high] `DecryptUnauthenticated` returns the text of an old-format value, including one whose first byte is the version byte, and `Decrypt(MigrateUnauthenticated(value, key), key)` returns the same text.

HTML escaping (D15)

A6. [test, neg, high] A document parsed from `<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>` and written through each serialisation path (`OuterHtml` of the node and of the document, `InnerHtml` of its parent, `ToHtml`, each `Save` overload, `ToString`, `HtmlWriter.Write`) gives markup that contains `&lt;script&gt;` and that, parsed again, has no `script` element.
A7. [test, high] For each text of `a & b`, `1 < 2 > 0`, `&amp;`, `&lt;b&gt;` and `"q" 'a'`: a `p`, a `pre`, a `title` and a `textarea` element given that text through the API, written through each serialisation path and parsed again, holds one text node with exactly that text.
A8. [test, high] For each of those texts as an attribute value: the element written through each serialisation path, and through `HtmlWriter` with either quote character, parses back to the same value; `HtmlAttribute.ToString()` writes the value escaped.
A9. [test, high] `InnerText` of the `p` parsed from `<p>&amp;lt;</p>` is `&lt;`; the text node of the `title` parsed from `<title>A &amp; B</title>` holds `A & B`, its `InnerText` is `A & B`, and it is written back as `<title>A &amp; B</title>`.
A10. [test, high] The text of a `script`, `style` or `xmp` element parsed from source holding `if (a < b && c) x("<p>&amp;");` is exactly that text, and every serialisation path writes it unchanged.
A13. [test, high] For each document of a fixed list (ordinary text, every text of A7, `title`, `textarea`, `script`, `style`, `xmp`, attributes in both quote styles, a comment, a doctype), `Parse(Parse(source).ToHtml()).ToHtml()` equals `Parse(source).ToHtml()`.
A14. [test, neg, high] A document that has no `script` element, is nested no deeper than 1,024 levels, and whose text and attribute values hold none of `&`, `<`, `>` and `"` is written by every serialisation path exactly as before this change.

Raw text in the parser (rows 7 and 8)

A11. [test, high] `<body><script>var x = 1;</script><p>after</p></body>` parses to a `script` whose text is `var x = 1;` followed by a `p` whose text is `after`; the same holds for `</SCRIPT >` as the end tag.
A12. [test, high] A `<` that does not start the element's end tag stays as written: `<style>a <i>b</i></style>` holds `a <i>b</i>`, `<script>x = '<b>';</script>` holds `x = '<b>';`, `<textarea><b>x</b></textarea>` holds `<b>x</b>`, and `<xmp><xmp></xmp>` holds `<xmp>`.

XPath (D16)

A15. [test, high] `SelectNodes("//a/@href")` returns one `HtmlAttribute` for each `a` element that has `href`, in document order, each the same object `GetAttributeNode("href")` returns, with `NodeType` `Attribute` and `NodeValue` and `InnerText` equal to the value; `//@*` returns every attribute, one element's in the order the element holds them; `//a/@href/..` returns the `a` elements.
A16. [test, high] In `<div><a href='1'><b></b></a><c></c><a href='2'></a></div>`: `//c/ancestor-or-self::*` returns `html`, `body`, `div`, `c`; `//c | //a` returns `a`, `c`, `a`; `//a | //a/@href | //b` returns `a`, its `href`, `b`, `a`, its `href`; and `//b/ancestor::* | //c/ancestor::*` returns each ancestor once.
A17. [test, high] In the same document `//c/preceding::*[1]` is `b`, `//c/ancestor::*[1]` is `div`, `//c/preceding-sibling::*[1]` is the first `a`, and `(//c/ancestor::*)[1]` is `html`.
A18. [test, high] In the same document `//a[@href='1']`, `//a[contains(@href, '2')]`, `//a[@href]`, `//a[not(@title)]` and `EvaluateString("@href", a)` give the same results as before this change, `string(//a/@href)` is `1` and `count(//@href)` is 2.
A19. [test, neg, high] `//a[@title='']` and `//a[@title!='x']` select no element that lacks `title`, and `Evaluate("@href", a)` returns a list holding the attribute node, not a string.
A20. [test, neg, high] `AppendChild` on an attribute, and `AppendChild`, `InsertBefore` and `ReplaceChild` given an attribute, throw `HtmlDomException`; `child::node()`, `descendant::node()`, `ChildNodes` and `Descendants()` return no attribute.

EPUB (D17, D18, D19)

A21. [test, neg, high] `EpubReader.Read` with no options throws `EpubParseException` for a package of 10,001 entries and for a package whose entry of 1 MiB of zeros exceeds the compression ratio of 200, through each of its three overloads; with options it throws for a package over each of the four limits set to a small value.
A22. [test, high] `EpubReader.Read` with options whose limits are raised reads a package the defaults refuse, and a package within the defaults reads as before this change.
A23. [test, high] The bytes `EpubWriter.Write` produces (as an array, to a path, to a seekable stream and to a forward-only stream) begin with a local file header whose compression method is 0 and whose extra-field length is 0, with `mimetypeapplication/epub+zip` at byte offset 30; for the three seekable outputs the header's flags are 0 (to a forward-only stream .NET sets the data-descriptor flag, which the statement allows); `mimetype` is the first entry, and a compressible chapter is still stored compressed.
A24. [test, high] Two `EpubArchive` objects, and an `EpubArchive` together with `EpubPackage.Open(path)` and `EpubReader.Read(path)`, are open on the same file at the same time without an exception.
A25. [test, neg, high] After `new EpubArchive(path)` throws for a file that is not a ZIP archive, the file can be opened with `FileShare.None` and deleted.

Added after the critic

A28. [test, neg, high] `MigrateUnauthenticated` returns a value `Decrypt` reads unchanged, and throws a `CryptographicException` for an authenticated value with one byte changed whose length is not a multiple of 16; it returns nothing for it.
A29. [test, neg, high] `DecryptUnauthenticated` and `MigrateUnauthenticated` throw a `CryptographicException` for an old-format value whose decrypted bytes are not valid UTF-8.
A30. [test, high] `<a href="?q=x&lang=en&copy=1&amp;z=2">` parses to the value `?q=x&lang=en&copy=1&z=2` and is written back as `?q=x&amp;lang=en&amp;copy=1&amp;z=2`; in text `&lang=en` stays as written, `&copy 2026` becomes `© 2026` and `&lang;` is decoded.
A31. [test, high] For `<input disabled>`, `//input[@disabled]` selects the element and `//input[not(@disabled)]` does not.
A32. [test, high] Evaluated with an attribute as the context node, `/html/body` and `id('x')` return the same nodes as from its element, and `OwnerDocument` of the attribute is the document; `Remove()` on an attribute a query returned removes it from its element.
A33. [test, high] A document whose `Encoding` is Latin-1 and whose text and one attribute value hold `中`, saved to a path and through `HtmlWriter.WriteToStream`, holds a numeric character reference in both places and no `?`, and parses back to the same characters.
A34. [test, neg, high] A tree nested 1,025 levels deep makes every serialisation path throw `InvalidOperationException`; one nested 1,024 deep is written.

Whole epic

A26. [test, high] The whole core suite passes apart from the foreign failures the Jobs and Settings registers record.
A27. [demo, high] `CHANGELOG.md` holds the nine behaviour changes of §3.6, the first marked Breaking, and the added and removed members.

## Riskiest assumption

That one model holds for every element: the parser decodes exactly the text the serialiser escapes, neither
touches `script`, `style` or `xmp`, and so parsing what was written gives back the same tree (§3.2, A7, A13).

Evidence. The probe of 2026-12-07 (§1's table) shows the parser has three behaviours today and where each comes
from: four decode sites in the data and attribute-value states (`Parsing/HtmlTokenizer.cs:312,601,625,649`), one
`RawText` state shared by `style`, `xmp`, `title` and `textarea` (`HtmlTokenizer.cs:78-84,1109-1171`), and the
script states (`HtmlTokenizer.cs:1051-1107`). Attribute values already follow the model: the probe printed
`href=[x?a=1&b=2]` for the parsed value and `href="x?a=1&amp;b=2"` from `OuterHtml`. The tokenizer emits the raw
region as one text token (`FinishRawRegion`, `HtmlTokenizer.cs:1183-1215`), so decoding inside `title` and
`textarea` changes that token's content and nothing the tree builder sees.

What reading cannot settle is whether the tree builder or a caller in the parser depends on the undecoded text
of `title` and `textarea`, and whether the existing serialisation tests hide a case:
unverified — the plan's first task verifies it. That task writes A7, A9, A10 and A13 for every element of §1's
table, sees them fail before any fix, then makes them pass.

## Critic findings

One `dforge:judge-opus` round on 2026-12-07 (`.dforge/critic-2026-12-07-text-document-defects-design-report.md`):
1 Blocker, 1 High, 8 Medium, 8 Nit.

- **Blocker, the migration recipe sends authenticated values down the unauthenticated path.** Fixed: §3.1 no
  longer tells an application to migrate what `Decrypt` refuses; values are chosen by where they came from;
  `MigrateUnauthenticated` returns an authenticating value unchanged; both new methods decode strict UTF-8 (A28,
  A29). Kept: `DecryptUnauthenticated` still accepts a value that starts with the version byte, because one old
  value in 256 does, and R66's sentence is read as a statement about `Decrypt`. The spec review asks the owner
  to confirm that reading.
- **High, forced decoding corrupts `&lang=` and similar in attribute values, and the workaround is removed.**
  Fixed: the standard's two rules for a reference without `;` are taken in as register row 11 (§3.2, A30).
- Medium, `[@x]` and `not(@x)` flip for a valueless attribute: listed in §3.6 item 6, A31.
- Medium, nothing keeps an attribute's `OwnerDocument` current: `OwnerDocument` is virtual and overridden (§3.4,
  A32).
- Medium, `Remove()` on an attribute does nothing: it removes the attribute from its element (§3.4, A32);
  `Ancestors()` stays empty, as in the DOM.
- Medium, the shared serialiser imports the writer's depth limit and its top-level raw flag: both decided in
  §3.2 (the limit is kept on every path, §3.6 item 11, A34).
- Medium, the round-trip invariant is false for trees shaped through the API: restated in §3.2.
- Medium, every `//name` pays for the ordering pass: the `descendant::X` rewrite is added to §3.4; the gate
  stays.
- Medium, the new EPUB defaults reach darkhold unchecked and the ratio limit applies to small entries: the plan
  reads the `.epub` files on this host with the defaults (§3.5, row 4's note); the small-entry question is
  register row 12.
- Medium, saving in a non-Unicode encoding loses decoded characters: numeric references (§3.2, §3.6 item 12,
  A33).
- Nit, a third test reads the removed option: named in §4.
- Nit, `HtmlAttribute.ToString()` would change for an empty value: it keeps `name=""` (§3.2).
- Nit, "forward steps only" was wrong for the proxy providers: reworded in §3.6.
- Nit, nodes outside the numbered tree: defined in §3.4.
- Nit, "the order the element holds them": now "the order `Attributes` enumerates".
- Nit, the data-descriptor flag on a forward-only stream: A23 says so.
- Nit, `HtmlNodeCollection.SelectNodes` and `HtmlElementCollection.SelectElements` always return nothing:
  register row 13.
- Nit, in the tree builder's text mode any end tag closes `noscript`, `iframe`, `noframes` and `plaintext`: added
  to register row 10's note.
