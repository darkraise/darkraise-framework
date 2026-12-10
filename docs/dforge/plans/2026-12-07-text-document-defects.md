# Text and document defects Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the six audited defects D14 to D19 of `TextEncryptor`, the HTML module and the EPUB module, with the three parser defects found beside them (register rows 7, 8 and 11), each with a regression test seen failing first.

**Architecture:** `TextEncryptor.Decrypt` reads only the authenticated format, and old values go through two explicit obsolete methods. In the HTML module a text node and an attribute hold plain characters: the tokenizer decodes character references everywhere except `script`, `style` and `xmp`, and one serialiser inside `HtmlWriter` escapes on every output path. `HtmlAttribute` becomes a node, so the XPath attribute axis returns nodes, and every node-set is put in document order by a numbering pass made at most once per evaluation. `EpubReader.Read` takes the default package limits, `EpubWriter` stores `mimetype`, and `EpubArchive` shares its file for reading.

**Tech Stack:** .NET 10 (BCL only in `Darkraise`), `System.Security.Cryptography` (AES-GCM, AES-CBC, PBKDF2), `System.IO.Compression`, `Darkraise.Testing` (`tests/Darkraise.Core.Tests`, JIT and NativeAOT), GitHub Actions (`ubuntu-24.04`, `windows-latest`, `macos-latest`).

**Spec:** docs/dforge/specs/2026-12-07-text-document-defects-design.md

**Execution:** inline — `claude --model opus --effort high` — four tasks score 7 and Task 5 carries risk 3 (the decryption path of `TextEncryptor`)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement`

**Plan review:** 2026-12-07 — dforge:judge-opus — executability 16 / coherence 17 / coverage 19 / assumptions 15 (round 1)

## Global Constraints

- Nothing changes under `src/Darkraise/{Jobs,Data,Imaging,Settings,DependencyInjection}`, `src/Darkraise.Jobs.EFCore`, `src/Darkraise.DataProvider.EFCore*`, `src/Darkraise.WpfEx` or `src/Darkraise.Win32UI` (spec §2). Their tests are not edited either; a failure there is reported, not fixed. The two proxy providers under `src/Darkraise/Net/ProxyProviders` are not changed (spec §3.6).
- Register rows 9, 10, 12, 13, 14 and 15 are deferred and are not fixed here: comment data and names are written as given; `iframe`, `noscript` and `noframes` keep being decoded and `plaintext` and `noembed` keep being parsed as markup; there are no escaped-script states and no prefix matching of named references; the compression-ratio limit applies to an entry of any size; a path after a parenthesised expression stays as it is. The performance findings P41, P42 and P45 are milestone M5's.
- Public surface is exactly spec §3.6. Added: `TextEncryptor.DecryptUnauthenticated`, `TextEncryptor.MigrateUnauthenticated` (both `[Obsolete]`), `HtmlNodeType.Attribute = 6`, the `options` parameter of the three `EpubReader.Read` overloads, `ZipArchiveExt.CreateEntry(archive, file, data, level)`. Removed: `HtmlParserOptions.DecodeEntities`, `HtmlWriterOptions.EncodeEntities`. Changed: `HtmlAttribute` derives from `HtmlNode` and stays sealed; `HtmlNode.OwnerDocument` is virtual. Every other new member is `private` or `internal`.
- Apart from escaping, every serialisation path writes the markup it writes today (spec §3.2). The guard test of A14 (Task 1) passes before the first fix and after every HTML task.
- An existing test that fails after a change is corrected only when it asserts a behaviour a numbered item of spec §3.6 changes. Contracts C9 lists the ones known from reading; any other is added to the task's ledger line as `corrected: <test> — §3.6 item <n>`. An existing test that fails for any other reason means the code is wrong.
- Each regression test is run and seen to fail on the code before its fix (spec §4): A2 (D14); A6 and A7 (D15); A15, A16 and A17 (D16); A21 (D17); A23 (D18); A24 (D19); A11 (row 7); A12 (row 8); A30 (row 11). A test that cannot fail before the fix is reported, not kept silently. Tests this plan calls a guard pass before and after.
- `Darkraise` stays BCL-only with no native import, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a change adds no warning (`tools/warnings.sh core`). Every added or changed public member has XML documentation that says what it now does (spec §3.7). `tests/Darkraise.Core.Tests` also treats warnings as errors: a test that calls an obsolete member wraps the call in `#pragma warning disable CS0618` and `#pragma warning restore CS0618`.
- Tests live in `tests/Darkraise.Core.Tests` on `Darkraise.Testing` (the usings the neighbouring files have, never `using Xunit;`), so each runs under the JIT and in the NativeAOT host. Nothing is added to `tests/Darkraise.Tests`. No test added here carries `Category=Timing`, sleeps, or changes the process's current directory. A test that writes files works in its own directory under `Path.GetTempPath()` and deletes it in `Dispose`. No test writes more than a few megabytes.
- `Assert.Throws<T>` matches the exact type; `Assert.ThrowsAny<T>` is used where a subclass is expected (the platform's AES-GCM failure is a subclass of `CryptographicException`).
- Builds and test runs on this host run under the memory cap with an explicit timeout: a filtered run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"` (it builds, runs the xUnit host and `darkraise-core-tests`, and shuts the build server down; alternatives are joined with `|`, each starting `FullyQualifiedName~`). After any other `dotnet` build, run or publish, run `dotnet build-server shutdown`. Never run two core suites at once (earlyoom kills them: exit 143 with no summary). `/tmp` is a small shared tmpfs: scratch programs and publish output go under `/var/tmp/text-document-defects/` (C8), which Task 12 removes. After a killed `ilc`, delete `obj/**/native/<name>.o` before the next publish. Kill only processes you started.
- The Integration check exits non-zero today for failures foreign to this programme (rows 11, 12 and 16 of `docs/dforge/registers/2026-12-06-jobs-reliability.md`: Git A12 and A7 with the tooling acceptance tests that rerun their host, imaging and DontStarve acceptance tests, Win32UI TIFF tests). They are expected, reported in the ledger line and not fixed; a failure in a class this plan added or changed is this plan's.
- This session is worktree-isolated: the guard refuses `bash -c '... git ...'` and any line that chains a git command with another command. Run every git command as its own plain call from `/root/repositories/darkraise-framework-improvement`, and run long scripted edits from a script file, not a heredoc.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes or they become wrong (spec §3.7 lists those that do).
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`.
- Pushes: none before Task 12. Task 12 pushes once with `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/text-document-defects` (an explicit refspec, no force) and dispatches `ci.yml` once with `windows=true macos=true` (spec §5 and decision 7, consented 2026-12-07). A fix for a red run in this plan's files is pushed the same way. Never `master`, never a tag, no merge (`Finish: keep`), no other worktree (`Worktree: in-place`).
- File sharing differs by system: Windows enforces `FileShare` natively, and .NET emulates it on Linux and macOS with advisory locks. A test that asserts a file can be opened with `FileShare.None` first disposes every stream it opened itself.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as A<n>. `<ledger dir>` is `/root/repositories/darkraise-framework-improvement/.dforge/sdd/2026-12-07-text-document-defects`. "The HTML tests" is the filter `FullyQualifiedName~Darkraise.Tests.Text.Html`.

- **C1 Raw and escapable text** (Task 1; `src/Darkraise/Text/Html/HtmlConstants.cs`). `internal static bool IsRawTextElement(string name)` is true for `script`, `style` and `xmp`; `internal static bool IsEscapableTextElement(string name)` is true for `title` and `textarea`; both compare without case. The tokenizer and `HtmlWriter` read these and hold no set of their own. `HtmlTreeBuilder.RawTextElements` answers a different question and keeps its members.
- **C2 The serialiser** (Task 2; `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs`). `internal static string OuterMarkup(HtmlNode node)` writes the node with `HtmlWriterOptions.Default` at depth 0; `internal static string InnerMarkup(HtmlNode node)` writes each child of the node at depth 0 (for a text node: the same as `OuterMarkup`). Both read whether text is raw from the node's real parent, escape text as `&amp;`, `&lt;`, `&gt;` and attribute values as those three plus `&quot;`, write text whose parent `IsRawTextElement` verbatim, and throw `InvalidOperationException` for a node at a depth above 1,024 (the existing `MaxDepth` check of `WriteNodeTo`). `internal static string EscapeAttributeValue(string value)` returns the value escaped for an attribute value quoted with `"`; `HtmlAttribute` calls it (Tasks 2 and 6). `HtmlWriter`'s private routines `WriteEncodedText` and `WriteEncodedAttributeValue` are the only code that escapes, and `EscapeAttributeValue` goes through the second.
- **C3 Serialisation paths helper** (Task 1; `tests/Darkraise.Core.Tests/Text/Html/HtmlSerialisationPaths.cs`, namespace `Darkraise.Tests.Text.Html`). `internal enum MarkupKind { Document, Element, Inner, Text }`; `internal sealed record PathResult(string Path, MarkupKind Kind, string Markup)`; `internal static class HtmlSerialisationPaths` with `internal static IReadOnlyList<PathResult> Writer(HtmlElement element)` and `internal static IReadOnlyList<PathResult> All(HtmlElement element)`. `element` is in a document and holds exactly one child, a text node. `Path` is the text shown here.
  - `Writer` returns, kind `Document`: `HtmlWriter.Write(doc)`, `HtmlWriter.WriteTo(doc)`, `HtmlWriter.WriteToStream(doc)`, `HtmlWriter.WriteAsync(doc)`, `HtmlWriter.WriteToAsync(doc)`; kind `Element`: `HtmlWriter.Write(element)`, `HtmlWriter.WriteTo(element)`, `HtmlWriter.WriteAsync(element)`, `HtmlWriter.WriteToAsync(element)`.
  - `All` returns those nine and, kind `Document`: `doc.OuterHtml`, `doc.InnerHtml`, `doc.ToHtml()`, `doc.ToString()`, `doc.Save(path)`, `doc.Save(stream)`, `doc.SaveAsync(path)`, `doc.SaveAsync(stream)`; kind `Element`: `element.OuterHtml`, `element.ToString()`, `new[] { element }.Html()`; kind `Inner`: `element.InnerHtml`, `element.Html()`; kind `Text`: `text.OuterHtml`, `text.InnerHtml`, `HtmlWriter.Write(text)`, `HtmlWriter.WriteTo(text)`. That is 26 results.
  - Every writer call uses default options. Stream and file results are read back with a `StreamReader` on the document's `Encoding` (which drops a byte-order mark); files go to a directory the helper creates under `Path.GetTempPath()` and deletes before it returns; async overloads are waited with `GetAwaiter().GetResult()`.
  - `internal static string Wrap(PathResult result, string elementName)` returns `result.Markup` for kinds `Document` and `Element`, and `<name>` + markup + `</name>` for kinds `Inner` and `Text`. `internal static HtmlElement Reparse(PathResult result, string elementName)` parses `Wrap(...)` with `HtmlParser.Parse` and returns the first element of that name in document order.
- **C4 The XPath document** (Tasks 7, 8 and 9): `<div><a href='1'><b></b></a><c></c><a href='2'></a></div>`, parsed with `HtmlParser.Parse`, so `html`, `head` and `body` exist around it. "First `a`" has `href` 1.
- **C5 Attribute node** (Task 6). `public sealed class HtmlAttribute : HtmlNode` with its constructor, `Name`, `Value` and `OwnerElement` unchanged; `HtmlNodeType.Attribute = 6`. `NodeType` is `Attribute`, `NodeName` the name, `NodeValue` and `InnerText` the value (`NodeValue = null` sets the empty string), `InnerHtml` the value escaped as an attribute value with `"`, `OuterHtml` and `ToString()` `name="value"` escaped and always quoted with `"`, also for an empty value. `ParentNode`, the siblings and the children are `null` and empty. `OwnerDocument` is `OwnerElement?.OwnerDocument`. `Clone` returns a detached attribute with the same name and value. An attribute is never a child of any node.
- **C6 Document order** (Task 8; `src/Darkraise/Text/Html/XPath/XPathDocumentOrder.cs`). `internal sealed class XPathDocumentOrder` with `internal List<HtmlNode> Sort(List<HtmlNode> nodes)`: returns the nodes once each in document order (§3.4: start-tag order; an element's attributes after it, in the order `Attributes` enumerates, before its first child; the nodes of a second tree after every node of the first, each tree in the order it was first met). `XPathEvaluationContext` holds one instance per evaluation in `internal XPathDocumentOrder Order { get; }`: the two `ForNode` factories create it and `WithNode` passes it on.
- **C7 Fixed inputs** (Tasks 1 to 4).
  - The texts `T`: `a & b`, `1 < 2 > 0`, `&amp;`, `&lt;b&gt;`, `"q" 'a'`.
  - The raw source `S`: `if (a < b && c) x("<p>&amp;");`.
  - The escaped-text elements `E`: `p`, `pre`, `noscript`, `iframe`, `noframes`, `title`, `textarea`. The raw elements `R`: `script`, `style`, `xmp`.
  - The host document for an element name `n`: `<html><head><title>x</title></head><body></body></html>` when `n` is `title`, else `<html><head></head><body><n>x</n></body></html>`; the element is the first of that name.
  - The stable list `D13`, with `e(t)` the text `t` with `&`, `<`, `>` escaped: (1) `<!DOCTYPE html><html><head><title>Plain title</title></head><body><p>plain text</p></body></html>`; (2) for each `t` of `T`, `<html><head><title>e(t)</title></head><body><p>e(t)</p><pre>e(t)</pre><textarea>e(t)</textarea></body></html>`; (3) `<html><head><script>S</script><style>S</style></head><body><xmp>S</xmp></body></html>`; (4) `<html><head></head><body><a href="x?a=1&amp;b=2" title='say "hi"'>l</a><input disabled></body></html>`; (5) `<html><head></head><body><!-- a comment --><p>after</p></body></html>`.
  - The plain list `D14`, each with one element `id="t"` that holds one text node: (1) `<!DOCTYPE html><html><head><title>Plain title</title></head><body><p id="t">plain text</p></body></html>`; (2) `<html><head></head><body><div class="a b"><pre id="t">line one</pre><br><input disabled></div></body></html>`; (3) `<html><head><style>p { color: red; }</style></head><body><textarea id="t">note</textarea><!-- c --></body></html>`; (4) `<html><head></head><body><ul><li id="t">one</li><li>two</li></ul><a href="/x?q=1" title='it'>l</a></body></html>`; (5) `<html><head></head><body><xmp id="t">plain</xmp></body></html>`.
- **C8 Scratch programs and measurements.** `/var/tmp/text-document-defects/` holds the file-based C# programs of Tasks 6, 9 and 10, each starting `#:project /root/repositories/darkraise-framework-improvement/src/Darkraise/Darkraise.csproj`. `xpath-bench.cs` builds the document `<html><body>` + 10,000 × `<div><a href="/p/<i>">x</a><span><b></b></span><p></p></div>` + `</body></html>` (50,000 elements below `body`), runs each of `//div` and `//a/@href` through `doc.SelectNodes` five times unmeasured and fifteen times measured, and prints one line per query: `<query> median <milliseconds, three decimals> ms count <nodes returned>`. It runs as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 env DOTNET_TieredCompilation=0 dotnet run -c Release /var/tmp/text-document-defects/xpath-bench.cs`. Its output is appended to `<ledger dir>/xpath-bench.txt` under a line `before` (Task 6) or `after` (Task 9).
- **C9 Corrections to existing tests known from reading** (file under `tests/Darkraise.Core.Tests/Text`).
  - Task 1, §3.6 item 3: `Html/HtmlDomTests.cs::HtmlElementTests.InnerText_ReturnsDecodedTextContent` expects `Hello &amp; World` and is renamed `InnerText_ReturnsTheTextAsHeld`; `HtmlTextNodeTests.InnerText_DecodesHtmlEntities` expects `&lt;Hello&gt;` and is renamed `InnerText_ReturnsTheTextAsHeld`.
  - Task 2, §3.6 item 2: `Html/HtmlDomTests.cs::HtmlTextNodeTests.OuterHtml_ReturnsRawText` expects `raw &amp;amp; text` and is renamed `OuterHtml_EscapesTheText`.
  - Task 3, decision 4 (spec §4): in `Html/HtmlParserTests.cs`, `Parse_WithDecodeEntitiesEnabled_NamedEntityDecodedInTextNode` drops the option; `Parse_WithDecodeEntitiesDisabled_EntitySequencePreservedRaw` is replaced by `Parse_NamedEntity_IsDecodedInTheTextNode` (the text node of `<p>&amp;</p>` holds `&`); `Parse_DefaultOptions_DecodeEntitiesIsTrue` is deleted.
  - Task 5, §3.6 item 1: `TextEncryptorTests.cs::Decrypt_ReadsTheLegacyUnauthenticatedFormat` is replaced by the A4 and A5 tests.
  - Task 7, §3.6 item 6: `Html/XPathTests.cs::AxesTests.AttributeAxis_ReturnsEmptyBecauseAttributesAreNotHtmlNodes` asserts that `//div/attribute::id` returns one `HtmlAttribute` named `id` for each `div` that has one, and is renamed `AttributeAxis_ReturnsTheAttributeNodes`.
- **C10 Register.** `docs/dforge/registers/2026-12-07-text-document-defects.md`; the register script is `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.5.3/scripts/register`. A note is written with `register set <register> <id> <state> --note "<text>"`, keeping the row's state unless the task says otherwise.
- **C11 Messages of `TextEncryptor`** (Task 5), each the message of a `CryptographicException` with no inner exception: M1 `The value is not in the authenticated format.`; M2 `The value is in the authenticated format; read it with Decrypt.`; M3 `The value could not be decrypted.`; the existing `Invalid ciphertext: too short.` stays for an old-format value shorter than 32 bytes.

## Assumptions (evidence)

- Riskiest assumption (spec): one model holds for every element, so parsing what was written gives back the same tree. Unverified — Task 1 verifies it: it writes A7, A9, A10 and A13 for every element of C7's `E` and `R`, sees them fail, and makes them pass against the serialiser that already escapes (`HtmlWriter`, `Serialization/HtmlWriter.cs`, read 2026-12-07: `WriteEncodedText` escapes `&`, `<`, `>` and `RawTextElements` skips `script` and `style`). Task 2 then puts every other path on that serialiser and extends the same four tests to all 26 paths of C3.
- Planning decision (plan review borderline): the spec's sentence "that task … makes them pass" is met in two steps, the parser half in Task 1 and the remaining output paths in Task 2, because a task that changed the tokenizer and every node's serialisation together scores 6 on the split gate (files 2, spec 2, coupling 2) and a reviewer can reject either half alone. After Task 1 the four tests pass on the nine `HtmlWriter` paths; after Task 2 on all 26.
- The tokenizer emits a raw region as one text token and the tree builder appends it unread (`Parsing/HtmlTokenizer.cs`, `FinishRawRegion`; `Parsing/HtmlTreeBuilder.cs`, `ProcessText`; spec's riskiest-assumption evidence, confirmed by Fable's review), so decoding inside `title` and `textarea` changes only that token's content.
- `HtmlDocumentType.OuterHtml` and `HtmlWriter.WriteDocumentType` write the same markup for all four identifier combinations, and `HtmlElement.OuterHtml` and `HtmlWriter.WriteElement` with default options both write a valueless attribute bare and a void element as `<name>` (both files read 2026-12-07), so routing the node properties through the writer changes escaping only. The A14 guard of Task 1 is what proves it; a path that differs is reported and the serialiser is made to write that path's markup.
- No test of `HtmlWriter` exists today (`rg -l HtmlWriter tests` finds no file, 2026-12-07), and the only tests of `EpubReader` are two calls in `Documents/Epub/EpubPackageTests.cs`; none of `EpubWriter` or `EpubArchive`.
- The names decoded without `;` (§3.2: "the Latin-1 names of `HtmlConstants.cs:90-185` or `amp`, `lt`, `gt`, `quot`") are computed, not listed a second time: every key of `HtmlConstants.NamedEntities` whose value is one character from U+00A0 to U+00FF, plus those four. The table's Latin-1 block runs from `nbsp` (U+00A0) to `yuml` (U+00FF) (read 2026-12-07), so the set should hold 100 names — Task 3 asserts the count; if the table holds a second name for a Latin-1 character outside that block, the task reports it and lists the names instead.
- `lang` maps to U+2329 in the table's "Miscellaneous technical" block and is not a Latin-1 name, so `&lang=en` is left alone by the name rule alone; `&copy=1` in an attribute value is left alone by the `=` rule (A30 pins both).
- A character an encoding cannot represent is found without exceptions by an `Encoder` created from a clone of the encoding whose `EncoderFallback` is a private fallback that records that it was asked and substitutes nothing (https://learn.microsoft.com/dotnet/api/system.text.encoderfallback). Unverified on this host and under NativeAOT — Task 4 verifies it (A33 runs in both hosts).
- `Encoding.Latin1` needs no registered code page provider, so A33's document can use it in the NativeAOT host (https://learn.microsoft.com/dotnet/api/system.text.encoding.latin1).
- An old-format value is at least 48 bytes (salt 16, IV 16, one or more 16-byte blocks), so every old-format value passes the 45-byte length check of `Decrypt` and is refused by its first byte or by authentication (`src/Darkraise/Text/TextEncryptor.cs`, read 2026-12-07).
- A deterministic padding failure for A29 is a CBC value whose last plaintext byte is `0x00`, built with `PaddingMode.None`: PKCS7 never ends in zero (RFC 5652 §6.3). Unverified that .NET reports it as a `CryptographicException` — Task 5 verifies it.
- `HtmlNode.AppendChild`, `InsertBefore` and `ReplaceChild` all reach `ValidateInsertion` or throw `HtmlDomException` before it (`Core/HtmlNode.cs`, read 2026-12-07), so the two attribute checks go there.
- `XPathEvaluator` has no public way to pass variables, so a node of a second tree cannot enter a result through the public API today (`XPath/XPathEvaluator.cs`, public members read 2026-12-07); the second-tree rule of C6 is tested on `XPathDocumentOrder` directly, which `InternalsVisibleTo Include="darkraise-core-tests"` (`src/Darkraise/Darkraise.csproj`) allows.
- Today a multi-node step keeps discovery order, so even `//a` is out of document order when `a` elements nest (`XPath/Expressions/LocationPath.cs`, `DeduplicateInDocumentOrder`, read 2026-12-07). In C4's document `//a/@href` is discovered in document order, so A15 passes after Task 7; the general guarantee is Task 8's.
- A file-based program with `#:project <absolute path>` runs against `src/Darkraise` from outside the repository: the probe of 2026-12-07 ran this way from the session scratchpad. `dotnet run -c Release <file>.cs` for such a program is unverified — Task 6 verifies it; if the SDK refuses `-c` there, the program gets the line `#:property Configuration=Release` and the command drops `-c Release`, and `xpath-bench.txt` records the command used.
- One `.epub` file exists under `/root/repositories` (`find /root/repositories -iname '*.epub' | wc -l` printed 1 on 2026-12-07), so Task 10's census is small; the spec expected more, and the count is recorded as found.
- `EpubPackageFixture.Create` (`tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageTests.cs`, read 2026-12-07) writes four entries with `CompressionLevel.SmallestSize`: `META-INF/container.xml`, `OEBPS/content.opf` (title `Lazy Book`), `OEBPS/chapter.xhtml` and a 128 KiB random `OEBPS/large-image.bin`, then calls `addEntries`. `ValidateAndIndexEntries` checks, per entry and in this order, the per-entry size, the running total and the ratio (`EpubPackage.cs`, read 2026-12-07), which Task 10's small limits rely on.
- On Linux a second open fails with `IOException` while a handle with the default share mode is open (spec §4, probe of 2026-12-07), so A24 fails before the fix on this host.
- `<state>/suites.tsv` (`.dforge/suites.tsv`, read 2026-12-07) holds no passing row for the full suite: every run of the Integration check exited 1 (the foreign failures), so the Task check line is rule 4.
- `=` between a node-set and a boolean compares each node's string value today instead of `boolean(node-set)` (`XPath/Expressions/BinaryExpression.cs`, `AreEqual`, read 2026-12-07). The spec's rule "both are false for an empty set" is kept for that case too; the difference from XPath 1.0 is register row 15, deferred.
- A CI job's log names a failed or skipped test of `darkraise-core-tests` on a line starting `failed ` or `skipped ` that carries the test's class name (`tools/test.sh` prints `^failed ` lines, read 2026-12-07; the form `dotnet test --project` prints on the hosted runners is unverified — Task 12 verifies it on each log before it relies on an empty search, and falls back to the `Summary` step's failed lists).
- `tools/ci-dispatch.sh` dispatches the checked-out branch unless `CI_DISPATCH_BRANCH` is set (spec §5, review ruling 23), and the run works on `feat/framework-improvement`, so Task 12 sets it to `feat/text-document-defects`.

## Task index

1. Raw text, escapable text and the text model in the parser
2. One serialiser that escapes
3. References without a semicolon and the two removed options
4. Characters the encoding cannot represent
5. TextEncryptor reads one format
6. Attributes are nodes
7. Attribute axis and node-set comparisons
8. Document order and positions
9. The descendant shortcut and the cost measurement
10. EpubReader limits
11. Stored mimetype and a shared archive
12. Documentation, checks and CI

---

### Task 1: Raw text, escapable text and the text model in the parser

**Files:**
- Modify: `src/Darkraise/Text/Html/HtmlConstants.cs` (C1; `DecodeEntities` and `DecodeNumericEntity` removed)
- Modify: `src/Darkraise/Text/Html/Parsing/HtmlTokenizer.cs` (the raw-text states and `FlushAtEof`)
- Modify: `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs` (`RawTextElements` replaced by C1)
- Modify: `src/Darkraise/Text/Html/Core/HtmlTextNode.cs` (`InnerText`)
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlSerialisationPaths.cs` (create, C3)
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs` (create)
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlDomTests.cs` (C9)

**Interfaces:**
- Consumes: nothing.
- Produces: C1, C3, the `D14` baseline table of `HtmlTextModelTests`, and `<ledger dir>/warnings-base.txt`.

**Items:** 2, 7, 8

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Before any source change, record two baselines on the unchanged code.

1. `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/warnings.sh core > <ledger dir>/warnings-base.txt`, then `dotnet build-server shutdown` (exit 1 only says warnings exist).
2. Write C3, then the guard below with an empty table and a temporary test `Record_baseline` that writes, for each document of `D14` and each result of `HtmlSerialisationPaths.All(<the element with id t>)`, the line `("<document number>", "<Path>", """<Markup>"""),` to `<ledger dir>/a14-baseline.txt`. Run it, fill the table from the file, delete the temporary test. Where every path of one kind gives the same markup for a document, the table holds one row per (document, kind); a path that differs gets its own row. The literals are generated, never typed. `Record_baseline` is the one exception to the rule that a test writes only under `Path.GetTempPath()`: it is never committed.

The class is `HtmlTextModelTests`, namespace `Darkraise.Tests.Text.Html`. "Writer paths" is `HtmlSerialisationPaths.Writer`.

- `HtmlTextModelTests.cs::Documents_without_special_characters_are_written_as_before` (integration, A14): for each document of `D14`, asserts every result of `All(<the element with id t>)` equals its baseline literal. A guard: it passes on the unchanged code and after every task.
- `HtmlTextModelTests.cs::A_script_ends_at_its_end_tag` (unit, A11): rows of end tag (`</script>`; `</SCRIPT >`). Given `<body><script>var x = 1;<end tag><p>after</p></body>`, asserts the `script` holds one text node `var x = 1;` and is followed by a `p` whose `InnerText` is `after`. Fails today because the script's text runs to the end of the input and no `p` exists.
- `HtmlTextModelTests.cs::A_less_than_sign_in_raw_text_is_kept` (unit, A12): rows (`<style>a <i>b</i></style>` holds `a <i>b</i>`; `<script>x = '<b>';</script>` holds `x = '<b>';`; `<textarea><b>x</b></textarea>` holds `<b>x</b>`; `<xmp><xmp></xmp>` holds `<xmp>`; `<title>a </titlex> b</title>` holds `a </titlex> b`). Asserts the element's one text node. Fails today because `<name` is written back as `</name` and a start tag with the element's own name ends it.
- `HtmlTextModelTests.cs::Raw_text_at_the_end_of_input_is_kept_as_written` (unit, §3.3, §3.6 item 16): rows (`<style>a <b` holds `a <b`; `<script>x</scr` holds `x</scr`; `<title>t<` holds `t<`; `<xmp>x</xmp` holds `x</xmp`; `<textarea>x</` holds `x</`). Fails today for the first row (`a </b`).
- `HtmlTextModelTests.cs::Title_and_textarea_text_is_decoded` (unit, A9): given `<title>A &amp; B</title>`, asserts the text node's `Text` is `A & B`, the element's `InnerText` is `A & B`, `HtmlTextNode.ToString()` returns `A & B`, and every Writer-path result of kind `Document` contains `<title>A &amp; B</title>`; the same for `<textarea>A &amp; B</textarea>`. Fails today because the text node holds `A &amp; B`.
- `HtmlTextModelTests.cs::Inner_text_is_not_decoded_twice` (unit, A9): given `<p>&amp;lt;</p>`, asserts `InnerText` of the `p` and of its text node is `&lt;`. Fails today because it is `<`. It overlaps the two tests C9 corrects in this task and adds the parser, which A9 requires.
- `HtmlTextModelTests.cs::Text_given_through_the_api_survives_writing_and_parsing` (integration, A7): for each element name of `E` crossed with each text of `T`: build the host document of C7, set the text node's `Text` to the text, and for each Writer-path result assert `Reparse(result, name)` holds exactly one child, an `HtmlTextNode` whose `Text` equals the text. Fails today for `title` and `textarea` with every text that holds `&`, `<` or `>` (the parser does not decode what the writer escaped).
- `HtmlTextModelTests.cs::Raw_text_is_parsed_and_written_unchanged` (integration, A10): for each name of `R`, given `<html><head></head><body><n>S</n><p>after</p></body></html>`, asserts the element's one text node is exactly `S`, the `p` exists with `InnerText` `after`, and every Writer-path result contains `<n>S</n>`. Fails today for all three (`script` swallows the document, `<p` becomes `</p`, and the writer escapes `xmp`).
- `HtmlTextModelTests.cs::Reserialising_a_parsed_document_is_stable` (integration, A13): for each document of `D13`, with `write` = `HtmlWriter.Write(doc)`, asserts `write(Parse(write(Parse(source))))` equals `write(Parse(source))`. Fails today for the documents with `title`, `textarea`, `script` and `xmp`.

Correct the two tests of C9 for Task 1.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: the A14 guard passes; each other new test FAILS for the reason its contract names; the two corrected tests of C9 FAIL (they still see the second decode); every other HTML test passes. A new test that passes here is reported in the ledger line.

- [ ] **Step 3: Implement**

1. `HtmlConstants`: add the two methods of C1. Remove `DecodeEntities` and its private helper `DecodeNumericEntity`, which nothing calls once step 5 is done.
2. `HtmlTokenizer`, where a start tag switches the state (`_rawEndTagName = "script"` and the `RawTextElements.Contains` branch): enter the raw states for every name that `IsRawTextElement` or `IsEscapableTextElement`; remove the tokenizer's own `RawTextElements` set.
3. Both raw states follow one rule (§3.3). On `<`, look ahead in `_source` without consuming: the element ends only at `</` followed by `_rawEndTagName` compared without case, followed by ASCII whitespace, `/` or `>`. Then consume through the name and call `FinishRawRegion` with the lower-case name (it consumes to the `>` as today). Anything else, the end of input after the name included, appends the `<` to `_rawBuffer` and goes on. With the look-ahead the four states `ScriptDataEndTagOpen`, `ScriptDataEndTagName`, `RawTextEndTagOpen` and `RawTextEndTagName`, their handlers and their branches in `FlushAtEof` have no use and are removed, so nothing can be rewritten as `</name`. Line and column tracking goes through `Advance()` as elsewhere.
4. In a raw state whose `_rawEndTagName` `IsEscapableTextElement`, a `&` starts a character reference exactly as `HandleData` treats one (the same `_options.DecodeEntities` condition, `Advance()`, then `ConsumeCharacterReference()` appended to `_rawBuffer`). In `script`, `style` and `xmp` a `&` is a plain character.
5. `HtmlTextNode.InnerText` returns `Text`. Rewrite the class summary, the `Text` summary, the `InnerText` summary and the constructor's parameter text: the node holds the characters themselves, and output escapes them (§3.7).
6. `HtmlWriter`: replace `RawTextElements.Contains(element.LocalName)` by `HtmlConstants.IsRawTextElement(element.LocalName)` and remove the set, so `xmp` text is written verbatim.

Do not change `HtmlTreeBuilder`, the decoding inside `iframe`, `noscript` and `noframes`, or any escaped-script behaviour (register row 10).

- [ ] **Step 4: Run test to verify it passes**

Run the command of Step 2. Expected: every HTML test passes, the A14 guard included. A row of `Text_given_through_the_api_survives_writing_and_parsing` that fails for `noscript`, `iframe` or `noframes` because of the tree builder behaviour register row 10 defers is reported in the ledger line and that element is taken out of `E` with a one-line note in the test; a failure for `p`, `pre`, `title` or `textarea` is this task's.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/HtmlConstants.cs src/Darkraise/Text/Html/Parsing/HtmlTokenizer.cs src/Darkraise/Text/Html/Serialization/HtmlWriter.cs src/Darkraise/Text/Html/Core/HtmlTextNode.cs tests/Darkraise.Core.Tests/Text/Html/HtmlSerialisationPaths.cs tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs tests/Darkraise.Core.Tests/Text/Html/HtmlDomTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git commit -m "fix(html): end raw text at its own end tag"
```

### Task 2: One serialiser that escapes

**Files:**
- Modify: `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs` (C2; the raw flag of `Write(HtmlNode)` and `WriteTo(HtmlNode, …)`)
- Modify: `src/Darkraise/Text/Html/Core/HtmlTextNode.cs`, `src/Darkraise/Text/Html/Core/HtmlElement.cs`, `src/Darkraise/Text/Html/Core/HtmlDocument.cs`, `src/Darkraise/Text/Html/Core/HtmlAttribute.cs` (markup members go through C2)
- Modify: `src/Darkraise/Text/Html/Extensions/HtmlElementExtensions.cs` (comment of `Text(element, text)` only)
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs`
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlDomTests.cs` (C9)

**Interfaces:**
- Consumes: C1, C3, C7.
- Produces: C2.

**Items:** 2

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

"All paths" is `HtmlSerialisationPaths.All`.

- `HtmlTextModelTests.cs::Escaped_markup_in_text_is_never_written_as_markup` (integration, A6): given the document parsed from `<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>` and its `p`, asserts for each of All paths that the markup contains `&lt;script&gt;` and that `Reparse(result, "p").OwnerDocument` has no `script` element. Fails today on every node-property and `Save` path, which write `<script>`.
- `HtmlTextModelTests.cs::Text_given_through_the_api_survives_writing_and_parsing` (extend, A7): the loop runs over All paths. Fails today on `doc.OuterHtml`, `element.InnerHtml`, `text.OuterHtml` and the other node-property paths for every text that holds `&` or `<`.
- `HtmlTextModelTests.cs::Raw_text_is_parsed_and_written_unchanged` (extend, A10): the loop runs over All paths; results of kind `Document` and `Element` contain `<n>S</n>`, results of kind `Inner` and `Text` equal `S`. Fails today on `HtmlWriter.Write(text)`, which escapes a script's text node written by itself.
- `HtmlTextModelTests.cs::Title_and_textarea_text_is_decoded` (extend, A9): every All-path result of kind `Document` contains `<title>A &amp; B</title>`. Fails today on the node-property paths (`A & B`).
- `HtmlTextModelTests.cs::Reserialising_a_parsed_document_is_stable` (extend, A13): rows of `write` gain `doc.ToHtml()` and `doc.OuterHtml`. Fails today for the documents of `D13` (2) whose text holds `<`.
- `HtmlTextModelTests.cs::Attribute_values_survive_writing_and_parsing` (integration, A8): for each text of `T`, the `p` of C7's host document for `p`, given the attribute `data-v` with that value through `SetAttribute`: for each All-path result of kind `Document` or `Element`, and for `HtmlWriter.Write(element, new HtmlWriterOptions { AttributeQuoteChar = '\'' })`, the reparsed `p` has `data-v` equal to the text; `GetAttributeNode("data-v").ToString()` equals `data-v="` + the text with `&`, `<`, `>` and `"` escaped + `"`; and `new HtmlAttribute("hidden").ToString()` is `hidden=""`. Fails today on `ToString()` for every text with `&`, `<`, `>` or `"`; the path half is a guard.
- `HtmlTextModelTests.cs::Nesting_deeper_than_the_limit_throws` (unit, A34): chains of nested `div` elements with no text, built with `AppendChild`. Asserts `OuterHtml` of the outermost of a chain of 1,025 returns and of 1,026 throws `InvalidOperationException`; the same two for `ToHtml()` of a document whose only child is the outermost; `InnerHtml` of the outermost of a chain of 1,026 returns and of 1,027 throws. Fails today because nothing throws.

Correct the test of C9 for Task 2.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: the tests of Step 1 FAIL for the reasons named, the A14 guard passes, every other HTML test passes.

- [ ] **Step 3: Implement**

1. `HtmlWriter`: add `OuterMarkup` and `InnerMarkup` as C2 states, built on `WriteNodeTo` and `WriteDocumentTo` with `HtmlWriterOptions.Default`. `Write(HtmlNode)`, `WriteTo(HtmlNode, …)` and their async forms start with `parentIsRaw` read from `node.ParentNode` (an element that `IsRawTextElement`), not `false`.
2. `HtmlTextNode.OuterHtml` and `InnerHtml` return `HtmlWriter.OuterMarkup(this)`; `ToString()` keeps returning `Text`.
3. `HtmlElement.OuterHtml` returns `OuterMarkup(this)`, `InnerHtml` returns `InnerMarkup(this)`, `ToString()` keeps returning `OuterHtml`; the private `EncodeAttributeValue` has no caller left and is removed.
4. `HtmlDocument.OuterHtml` and `InnerHtml` return `OuterMarkup(this)`; `ToHtml`, `ToString` and the four `Save` and `SaveAsync` overloads keep reading `OuterHtml` and keep their own way of writing the string.
5. `HtmlAttribute.ToString()` writes `name="value"` with the value escaped by `HtmlWriter.EscapeAttributeValue` (C2, added here), quotes included for an empty value.
6. `HtmlComment` and `HtmlDocumentType` keep their own `OuterHtml`: the writer writes the same markup for them.
7. Comments (§3.7): `HtmlDocument.CreateTextNode` ("raw text content") and `HtmlElementExtensions.Text(element, text)` ("used as-is (no HTML encoding is applied)") say that the text is the characters themselves and is escaped when written; `HtmlElement`, `HtmlDocument` and `HtmlNode` summaries of `OuterHtml`, `InnerHtml`, `ToHtml` and `Save` say that text and attribute values are escaped and that a tree deeper than 1,024 levels throws.

- [ ] **Step 4: Run test to verify it passes**

Run the command of Step 2. Expected: every HTML test passes, the A14 guard included. If the guard fails for a path, the serialiser is made to write that path's recorded markup; the baseline is never edited.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/Serialization/HtmlWriter.cs src/Darkraise/Text/Html/Core/HtmlTextNode.cs src/Darkraise/Text/Html/Core/HtmlElement.cs src/Darkraise/Text/Html/Core/HtmlDocument.cs src/Darkraise/Text/Html/Core/HtmlAttribute.cs src/Darkraise/Text/Html/Extensions/HtmlElementExtensions.cs tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs tests/Darkraise.Core.Tests/Text/Html/HtmlDomTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git commit -m "fix(html): escape text on every output path"
```

### Task 3: References without a semicolon and the two removed options

**Files:**
- Modify: `src/Darkraise/Text/Html/Parsing/HtmlTokenizer.cs` (`ConsumeCharacterReference`, the decode sites, the class remarks)
- Modify: `src/Darkraise/Text/Html/HtmlConstants.cs` (the names decoded without `;`)
- Modify: `src/Darkraise/Text/Html/Parsing/HtmlParserOptions.cs`, `src/Darkraise/Text/Html/Serialization/HtmlWriterOptions.cs`, `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs` (the two options removed)
- Modify: `src/Darkraise/Text/Html/Parsing/Tokens/StartTagToken.cs`, `src/Darkraise/Text/Html/Parsing/Tokens/TextToken.cs` (comments that name the removed option)
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs`
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlParserTests.cs` (C9)

**Interfaces:**
- Consumes: C1 (the decode site Task 1 added to the raw state).
- Produces: nothing another task consumes.

**Items:** 11

**Depends on:** Task 1, Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `HtmlTextModelTests.cs::References_without_a_semicolon_follow_the_html_rule` (unit, A30): asserts (a) `<a href="?q=x&lang=en&copy=1&amp;z=2">` parses to the `href` value `?q=x&lang=en&copy=1&z=2` and the element's `OuterHtml` holds `href="?q=x&amp;lang=en&amp;copy=1&amp;z=2"`; (b) the text of `<p>&lang=en</p>` is `&lang=en` and of `<p>&copyright</p>` is `&copyright`; (c) the text of `<p>&copy 2026</p>` is `© 2026`; (d) the text of `<p>&lang;</p>` is the one character U+2329; (e) `<a href="&amp=1">` keeps the value `&amp=1`; (f) `<a href="&copy;=1">` has the value `©=1` (a reference with its `;` is always decoded); (g) the text of `<title>&copy 2026 &lang=en</title>` is `© 2026 &lang=en`. Fails today on (a), (b) for `&lang=en` and (e): any name of the table is decoded with or without the `;`.
- `HtmlTextModelTests.cs::A_hundred_names_are_decoded_without_a_semicolon` (unit, plan assumption): asserts `HtmlConstants.NamesDecodedWithoutSemicolon.Count` is 100 and that it holds `amp`, `lt`, `gt`, `quot`, `nbsp`, `copy` and `yuml` and holds neither `lang` nor `apos`. Fails today because the member does not exist (the test does not compile until Step 3; write it with the implementation).

Apply the three changes of C9 for Task 3.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~HtmlTextModelTests|FullyQualifiedName~HtmlParserTests"` with the second test and the C9 changes not yet in the file.
Expected: `References_without_a_semicolon_follow_the_html_rule` FAILS at (a) with the value `?q=x〈=en©=1&z=2`.

- [ ] **Step 3: Implement**

1. `HtmlConstants`: `internal static readonly IReadOnlySet<string> NamesDecodedWithoutSemicolon`, built once from `NamedEntities`: every key whose value is one character from U+00A0 to U+00FF, plus `amp`, `lt`, `gt`, `quot`; ordinal comparison.
2. `ConsumeCharacterReference` takes `bool inAttributeValue`. The name is the whole run of ASCII letters and digits, as today. With a `;` after it the reference is decoded when the name is in `NamedEntities`, as today. Without one it is decoded only when the name is in `NamesDecodedWithoutSemicolon` and not (`inAttributeValue` and the next character is `=`). In every other case the method rewinds and returns the literal `&`, as its "unrecognised" path does today. Numeric references are unchanged.
3. The three attribute-value handlers pass `true`; `HandleData` and the escapable raw state pass `false`.
4. Remove `HtmlParserOptions.DecodeEntities`; the five decode sites lose the `_options.DecodeEntities` condition. Remove `HtmlWriterOptions.EncodeEntities`; `WriteTextNode` and `WriteAttributes` always escape (text whose parent is raw stays verbatim).
5. Comments (§3.7): the tokenizer's class remarks, `StartTagToken` and `TextToken` no longer name the option and say that references are always decoded outside `script`, `style` and `xmp`; the summary of `HtmlWriterOptions` and of `HtmlParserOptions` drop what the removed members said.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: every HTML test passes, the A14 guard included; `rg -n "DecodeEntities|EncodeEntities" src tests samples` prints nothing.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/Parsing/HtmlTokenizer.cs src/Darkraise/Text/Html/HtmlConstants.cs src/Darkraise/Text/Html/Parsing/HtmlParserOptions.cs src/Darkraise/Text/Html/Serialization/HtmlWriterOptions.cs src/Darkraise/Text/Html/Serialization/HtmlWriter.cs src/Darkraise/Text/Html/Parsing/Tokens/StartTagToken.cs src/Darkraise/Text/Html/Parsing/Tokens/TextToken.cs tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs tests/Darkraise.Core.Tests/Text/Html/HtmlParserTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git commit -m "fix(html): decode bare references as HTML does"
```

### Task 4: Characters the encoding cannot represent

**Files:**
- Modify: `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs` (the two escape routines, `WriteToStream`, C2's entry points)
- Modify: `src/Darkraise/Text/Html/Core/HtmlDocument.cs` (the four `Save` and `SaveAsync` overloads)
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlEncodingTests.cs` (create)

**Interfaces:**
- Consumes: C2.
- Produces: nothing another task consumes.

**Items:** 2

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

The class is `HtmlEncodingTests : IDisposable`, namespace `Darkraise.Tests.Text.Html`, with its own temporary directory. The document is parsed from `<html><head><script>var s = "中";</script></head><body><p title="中 😀">中 😀</p></body></html>` and its `Encoding` is set to `Encoding.Latin1`. "The bytes" are read back as Latin-1 text.

- `HtmlEncodingTests.cs::Unrepresentable_characters_are_written_as_numeric_references` (integration, A33): rows of path (`doc.Save(path)`; `doc.Save(stream)`; `doc.SaveAsync(path)`; `doc.SaveAsync(stream)`; `HtmlWriter.WriteToStream(doc, stream)`; `HtmlWriter.WriteToStream(doc, stream, Encoding.Latin1)` on a copy of the document whose `Encoding` is UTF-8). Asserts the bytes contain `title="&#x4E2D; &#x1F600;"` and `>&#x4E2D; &#x1F600;</p>`, contain `var s = "?";` (the script is left to the encoder, as today), and that parsing the bytes as Latin-1 gives a `p` whose text and `title` are `中 😀`. Fails today because the bytes hold `?` in the text and the attribute.
- `HtmlEncodingTests.cs::Representable_characters_are_written_as_characters` (unit, §3.2): the same document with `Encoding` UTF-8 saved through `doc.Save(stream)` holds `中 😀` and no `&#x`; a Latin-1 document whose text is `café ©` saved through `doc.Save(stream)` holds the bytes of `café ©` and no `&#x`; `doc.ToHtml()` of the Latin-1 document of the first test holds `中 😀` and no `&#x` (a string path has no encoding). A guard: it passes today.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~HtmlEncodingTests"`
Expected: every row of the first test FAILS (`?` where the reference is expected); the guard passes.

- [ ] **Step 3: Implement**

1. `HtmlWriter`: the serialisation core takes an optional target `Encoding`. With none, or with a Unicode encoding (`UTF8Encoding`, `UnicodeEncoding`, `UTF32Encoding`), nothing changes. Otherwise `WriteEncodedText` and `WriteEncodedAttributeValue` write a character the encoding cannot represent as `&#x<uppercase hexadecimal code point>;`, a surrogate pair as one reference to its code point; a lone surrogate is left to the encoder. Text of a raw element, comment data, names and the doctype never get a reference.
2. "Cannot represent" is decided by one probe object per write: an `Encoder` created from a clone of the encoding whose `EncoderFallback` is a private fallback that records that it was called and returns no replacement; the probe encodes the one or two `char`s of a code point above U+007F and caches the answer per code point. No exception is used for the decision.
3. `WriteToStream` passes its effective encoding (`encoding ?? doc.Encoding ?? Encoding.UTF8`).
4. `HtmlDocument.Save(string)`, `Save(Stream)`, `SaveAsync(string, …)` and `SaveAsync(Stream, …)` write the markup produced for `Encoding`, each through the mechanism it uses today (`File.WriteAllText`, `StreamWriter`, and their async forms). `OuterHtml`, `ToHtml` and every string path pass no encoding.
5. The XML comments of the four overloads and of `WriteToStream` say what happens to a character the encoding cannot represent.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: every HTML test passes, the A14 guard included.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/Serialization/HtmlWriter.cs src/Darkraise/Text/Html/Core/HtmlDocument.cs tests/Darkraise.Core.Tests/Text/Html/HtmlEncodingTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git commit -m "fix(html): keep characters an encoding lacks"
```

### Task 5: TextEncryptor reads one format

**Files:**
- Modify: `src/Darkraise/Text/TextEncryptor.cs`
- Test: `tests/Darkraise.Core.Tests/Text/TextEncryptorTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing another task consumes (C11 is this task's own).

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6
**Lenses:** security

- [ ] **Step 1: Write the failing test**

Test helpers in the class: `OldFormat(string text, string key, byte? firstSaltByte = null)` builds `[salt 16][iv 16][AES-256-CBC PKCS7 ciphertext]` with PBKDF2 (SHA-256, 100,000 iterations, 32 bytes), as the existing `LegacyCbcEncrypt` does, with `salt[0]` forced to the given byte when one is given; `OldFormatRaw(byte[] plaintextBlocks, string key)` does the same with `PaddingMode.None`. "V" is the version byte 2. Calls of the two obsolete methods sit inside `#pragma warning disable CS0618`.

- `TextEncryptorTests.cs::Decrypt_refuses_an_old_format_value_that_starts_with_the_version_byte` (unit, A2): given `OldFormat("legacy secret", Key, firstSaltByte: 2)`, asserts `Decrypt` throws (`Assert.ThrowsAny<CryptographicException>`). Fails today because `Decrypt` returns `legacy secret` through the fall-through.
- `TextEncryptorTests.cs::Decrypt_refuses_every_single_byte_change_and_a_wrong_key` (unit, A3): given `Encrypt("secret", Key)`, asserts `Assert.ThrowsAny<CryptographicException>` for the value with the byte at each of the indices 0 (version), 1 (salt), 17 (nonce), 29 (tag) and 45 (ciphertext) XORed with `0xFF`, and for the unchanged value with the key `wrong-key`. A guard: it passes before and after, because today each changed value is not read as the authenticated format and then throws from the old path, whose ciphertext here is 19 bytes, not a whole number of blocks; it pins that the refusal stays a `CryptographicException` once the old path is gone.
- `TextEncryptorTests.cs::Decrypt_refuses_values_that_are_not_in_the_authenticated_format` (unit, A4): asserts a `CryptographicException` with message M1 for `OldFormat("legacy secret", Key, firstSaltByte: 7)` and for the Base64 of 44 bytes that start with V. Fails today because the first returns `legacy secret`.
- `TextEncryptorTests.cs::DecryptUnauthenticated_reads_old_values_and_Migrate_upgrades_them` (unit, A5): for `firstSaltByte` 7 and 2, asserts `DecryptUnauthenticated(OldFormat("legacy secret", Key, b), Key)` is `legacy secret`, and `Decrypt(MigrateUnauthenticated(thatValue, Key), Key)` is `legacy secret`. Fails today because the public methods do not exist.
- `TextEncryptorTests.cs::Migrate_returns_an_authenticated_value_unchanged_and_refuses_a_tampered_one` (unit, A28): given `v = Encrypt("secret", Key)` (51 bytes decoded, not a multiple of 16), asserts `MigrateUnauthenticated(v, Key)` is the same string as `v`; and for `v` with the byte at index 45 XORed with `0xFF`, `Assert.Throws<CryptographicException>` with message M3; and `Assert.Throws<FormatException>` for the value `not base64!`.
- `TextEncryptorTests.cs::Old_values_that_are_not_text_are_refused_with_one_message` (unit, A29): given `OldFormat` built from the plaintext bytes `FF FE FD` (PKCS7), asserts `DecryptUnauthenticated` and `MigrateUnauthenticated` each throw `CryptographicException` with message M3 and a null `InnerException`; given `OldFormatRaw(new byte[16], Key)` (a last byte of `0x00`, never valid padding), asserts the same exception, message and null inner exception.
- `TextEncryptorTests.cs::DecryptUnauthenticated_refuses_a_value_that_authenticates` (unit, A35): for texts of 0, 3 and 19 bytes (the empty string, `abc`, `nineteen bytes long!` cut to 19 ASCII characters), asserts `DecryptUnauthenticated(Encrypt(text, Key), Key)` throws `CryptographicException` with message M2.
- The existing `Encrypt_Decrypt_RoundTrips` covers A1 (empty, ASCII and non-ASCII text) and stays unchanged.

Apply the change of C9 for Task 5.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~TextEncryptorTests"` with only the A2, A3 and A4 tests in the file (the others do not compile before the fix).
Expected: the A2 test and the first row of the A4 test FAIL because `Decrypt` returned `legacy secret`.

- [ ] **Step 3: Implement**

1. `Decrypt` (§3.1): Base64-decode (`FormatException` propagates); fewer than 45 bytes or a first byte other than V throws M1; then derive the key and decrypt with AES-GCM, letting the platform's exception through. `TryDecryptAuthenticated` and the fall-through are removed. A private method that returns whether a value authenticates (and the text when it does) serves `Decrypt`'s callers below; the derived key is zeroed in `finally` as today.
2. `public static string DecryptUnauthenticated(string toDecrypt, string key)`, `[Obsolete]`: Base64-decode; a value of at least 45 bytes that starts with V is first tried as the authenticated format, and when it authenticates the method throws M2; a value shorter than 32 bytes throws the existing `Invalid ciphertext: too short.`; otherwise AES-256-CBC with PKCS7 as the private method does today. Every failure of that path throws M3 with no inner exception: a ciphertext whose length is not a whole number of blocks (A28's tampered value leaves 19 bytes), a padding failure, and bytes that are not valid UTF-8 (`new UTF8Encoding(false, throwOnInvalidBytes: true)`).
3. `public static string MigrateUnauthenticated(string value, string key)`, `[Obsolete]`: returns `value` when `Decrypt(value, key)` succeeds; when `Decrypt` throws a `CryptographicException` it returns `Encrypt(DecryptUnauthenticated(value, key), key)`; a `FormatException` propagates.
4. Obsolete messages, exact. `DecryptUnauthenticated`: `Reads the old unauthenticated AES-CBC format. Call it only on values from a store the application controls, never on input an outside party can submit: its failures can reveal plaintext. Choose the values to read this way by where they came from, never by a failure of Decrypt.` `MigrateUnauthenticated`: `Use this once to re-encrypt values written in the old unauthenticated AES-CBC format, chosen by where they came from and never by a failure of Decrypt, then remove the call.`
5. XML documentation: the class summary no longer says old data "still decrypts"; it names the one format `Decrypt` reads, the two obsolete methods, and the rule that values are chosen for migration by their origin (§3.1). `Decrypt`, `Encrypt` and the two new methods each get a summary and their exceptions. `Encrypt`, `DecryptLegacy` and `MigrateLegacy` do not change in behaviour.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~TextEncryptorTests"`
Expected: every test of the class passes, the existing ones unchanged apart from C9. Then break the fix once to prove A2 guards it: restore the fall-through in the working tree only, run the command, see the A2 test FAIL, and undo the change.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/TextEncryptor.cs tests/Darkraise.Core.Tests/Text/TextEncryptorTests.cs
git add src/Darkraise/Text/TextEncryptor.cs tests/Darkraise.Core.Tests/Text/TextEncryptorTests.cs
git commit -m "fix(text): read only authenticated ciphertext"
```

### Task 6: Attributes are nodes

**Files:**
- Modify: `src/Darkraise/Text/Html/Core/HtmlAttribute.cs`, `src/Darkraise/Text/Html/Core/HtmlNodeType.cs`, `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs` (the attribute node and its markup)
- Modify: `src/Darkraise/Text/Html/Core/HtmlNode.cs`, `src/Darkraise/Text/Html/Extensions/HtmlNodeExtensions.cs` (`OwnerDocument`, the child checks, `Remove`)
- Create: `/var/tmp/text-document-defects/xpath-bench.cs` (C8, not in the repository)
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlAttributeNodeTests.cs` (create)

**Interfaces:**
- Consumes: C2 (the attribute-value escape).
- Produces: C5; C8's program and the `before` lines of `<ledger dir>/xpath-bench.txt`.

**Items:** 3

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Before any source change, write `xpath-bench.cs` as C8 says and run it with C8's command, then `dotnet build-server shutdown`. Append `before` and its two output lines, with the exact command, to `<ledger dir>/xpath-bench.txt`. `//a/@href` returns 0 nodes on this code; the line is recorded as printed.

The class is `HtmlAttributeNodeTests`, namespace `Darkraise.Tests.Text.Html`. The tests do not compile before Step 3, because `HtmlAttribute` is not an `HtmlNode`: that is how they fail today.

- `HtmlAttributeNodeTests.cs::An_attribute_is_a_node_with_its_value` (unit, A15, C5): given `<a href="x?a=1&amp;b=2" title="">l</a>` and `attr = a.GetAttributeNode("href")`, asserts `attr` is an `HtmlNode` with `NodeType` `HtmlNodeType.Attribute` (whose integer value is 6), `NodeName` `href`, `NodeValue` and `InnerText` `x?a=1&b=2`, `InnerHtml` `x?a=1&amp;b=2`, `OuterHtml` and `ToString()` `href="x?a=1&amp;b=2"`; `ParentNode`, `FirstChild`, `NextSibling` and `PreviousSibling` are null and `ChildNodes` and `Ancestors()` are empty; setting `NodeValue = null` makes `Value` the empty string; the `title` attribute's `OuterHtml` is `title=""`.
- `HtmlAttributeNodeTests.cs::An_attribute_knows_its_document` (unit, A32): asserts `OwnerDocument` of an attribute of an element in a parsed document is that document; of `new HtmlAttribute("x")` it is null; after the element is removed from the document and appended to a second document, it is the second document.
- `HtmlAttributeNodeTests.cs::Clone_returns_a_detached_attribute` (unit, C5): asserts `Clone()` is an `HtmlAttribute` with the same `Name` and `Value`, a null `OwnerElement`, and is not the same object.
- `HtmlAttributeNodeTests.cs::An_attribute_is_never_a_child` (unit, A20): asserts `HtmlDomException` from `attr.AppendChild(new HtmlTextNode("x"))`, `element.AppendChild(attr)`, `element.InsertBefore(attr, element.FirstChild)`, `element.InsertBefore(attr, null)` and `element.ReplaceChild(attr, element.FirstChild!)`; that the element still has its attribute and its one child afterwards; and that `ChildNodes`, `Descendants()`, `SelectNodes("child::node()")` and `SelectNodes("descendant::node()")` of the document's root element return no `HtmlAttribute`.
- `HtmlAttributeNodeTests.cs::Remove_takes_an_attribute_off_its_element` (unit, A32): given the attribute node of `<p onclick="x()">`, asserts that after `attr.Remove()` the element has no `onclick` attribute and `attr.OwnerElement` is null; `Remove()` on a detached attribute does nothing.
- `HtmlAttributeNodeTests.cs::The_writer_writes_an_attribute_node` (unit, §3.4): asserts `HtmlWriter.Write(attr)` is `href="x?a=1&amp;b=2"`, with `new HtmlWriterOptions { AttributeQuoteChar = '\'' }` it is `href='x?a=1&amp;b=2'`, and for the value `it's "q"` the two forms are `v="it's &quot;q&quot;"` and `v='it&#39;s "q"'`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`, then `dotnet build-server shutdown`.
Expected: the build FAILS in `HtmlAttributeNodeTests.cs` with errors that say `HtmlAttribute` cannot be converted to `HtmlNode` (CS0029, CS1503 or CS8121) and that `HtmlNodeType` has no `Attribute`.

- [ ] **Step 3: Implement**

1. `HtmlNodeType`: add `Attribute = 6` with a summary.
2. `HtmlAttribute`: derive from `HtmlNode` and override the members as C5 states; `InnerHtml`, `OuterHtml` and `ToString()` use `HtmlWriter.EscapeAttributeValue` (C2). The constructor, `Name`, `Value` and `OwnerElement` keep their signatures. The class and member summaries say what an attribute node is and that it is never a child (§3.7).
3. `HtmlNode.OwnerDocument` becomes `public virtual`; `HtmlAttribute` overrides it to return `OwnerElement?.OwnerDocument`. Code inside `HtmlNode` that reads the `_ownerDocument` field keeps doing so.
4. `HtmlNode.ValidateInsertion` throws `HtmlDomException` first when `this` is an `HtmlAttribute` (`An attribute cannot have child nodes.`) or `newChild` is one (`An attribute cannot be inserted as a child node.`).
5. `HtmlNodeExtensions.Remove`: for an `HtmlAttribute`, call `OwnerElement?.RemoveAttribute(Name)` and return; every other node as today. Its summary says so.
6. `HtmlWriter.WriteNodeTo`: a case for `HtmlNodeType.Attribute` that writes the name, `=`, and the value between `options.AttributeQuoteChar`, escaped for that character, quotes included for an empty value. `OuterMarkup` of an attribute always uses `"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: every HTML test passes, the A14 guard and the existing `HtmlAttributeTests` included.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/Core/HtmlAttribute.cs src/Darkraise/Text/Html/Core/HtmlNodeType.cs src/Darkraise/Text/Html/Core/HtmlNode.cs src/Darkraise/Text/Html/Extensions/HtmlNodeExtensions.cs src/Darkraise/Text/Html/Serialization/HtmlWriter.cs tests/Darkraise.Core.Tests/Text/Html/HtmlAttributeNodeTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git commit -m "feat(html): make HtmlAttribute a node"
```

### Task 7: Attribute axis and node-set comparisons

**Files:**
- Modify: `src/Darkraise/Text/Html/XPath/Expressions/LocationPath.cs` (the attribute axis, node tests per axis, axes from an attribute, the single-step special case removed)
- Modify: `src/Darkraise/Text/Html/XPath/Expressions/BinaryExpression.cs` (`=` and `!=` with a node-set)
- Modify: `src/Darkraise/Text/Html/XPath/XPathConvert.cs`, `src/Darkraise/Text/Html/XPath/Expressions/FunctionCallExpression.cs` (string value and name of an attribute)
- Test: `tests/Darkraise.Core.Tests/Text/Html/XPathAttributeTests.cs` (create)
- Test: `tests/Darkraise.Core.Tests/Text/Html/XPathTests.cs` (C9)

**Interfaces:**
- Consumes: C4, C5.
- Produces: nothing another task consumes.

**Items:** 3

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

The class is `XPathAttributeTests`, namespace `Darkraise.Tests.Text.Html`, on C4's document; `a1` and `a2` are the two `a` elements, `Evaluator` is `XPathEvaluator.Default`. Write the first three tests first (spec §4).

- `XPathAttributeTests.cs::Attribute_predicates_and_strings_keep_their_results` (unit, A18): asserts `//a[@href='1']` is `a1`; `//a[contains(@href, '2')]` is `a2`; `//a[@href]` and `//a[not(@title)]` are `a1`, `a2`; `EvaluateString("@href", a1)` is `1`; `EvaluateString("string(//a/@href)", doc)` is `1`; `EvaluateNumber("count(//@href)", doc)` is 2. The first five are guards; the last two fail today (the empty string and 0).
- `XPathAttributeTests.cs::Comparisons_with_a_missing_attribute_are_false` (unit, A19): asserts `//a[@title='']` and `//a[@title!='x']` are empty; `Evaluate("@href", a1)` is an `IReadOnlyList<HtmlNode>` whose one item is `a1.GetAttributeNode("href")`; `//div[a/@href != '1']` is the `div`; `//a[@href != '1']` is `a2` alone; `//a[@href = '1']` is `a1` alone. Fails today on the first three (both paths select both `a` elements, and `Evaluate` returns a string).
- `XPathAttributeTests.cs::An_attribute_with_an_empty_value_exists` (unit, A31): given `<input disabled><input>`, asserts `//input[@disabled]` is the first `input` and `//input[not(@disabled)]` is the second. Fails today (the other way round).
- `XPathAttributeTests.cs::Attribute_steps_return_the_attribute_nodes` (unit, A15): asserts `//a/@href` is `a1.GetAttributeNode("href")` then `a2.GetAttributeNode("href")` (the same objects); given `<p id="i" class="c" data-x="1">` and `<q z="1" a="2">` in one document, `//@*` returns the `p`'s three attributes in the order `Attributes` enumerates them and then the `q`'s two; `//a/@href/..` is `a1`, `a2`; `//a/attribute::node()` returns the two `href` nodes; `//a/@HREF` returns them too (names match without case); `//a/@href/text()` and `//div/@*` are empty. Fails today because every attribute step returns nothing.
- `XPathAttributeTests.cs::Names_and_string_functions_see_attributes` (unit, A38): asserts `EvaluateString("name(//a/@href)", doc)` and `local-name(...)` are `href`; `//@*[starts-with(name(), 'hr')]` returns both `href` nodes. Fails today (empty).
- `XPathAttributeTests.cs::Axes_from_an_attribute` (unit, A39, set half): with `h = a1.GetAttributeNode("href")` as the context node, asserts `self::node()` is `h`; `self::*` and `ancestor-or-self::*[self::node() = '1' and not(self::a)]` hold no attribute; `parent::*` is `a1`; `ancestor::*` holds exactly `html`, `body`, `div` and `a1` in any order; `child::node()`, `descendant::node()`, `following-sibling::node()` and `preceding-sibling::node()` are empty; `following::*[1]` is `b`; `following::*` holds `b`, `c`, `a2` and no attribute; `preceding::*` holds neither an `a` nor `html`, `body` or `div`. Fails today because an attribute cannot be a context node (it compiles after Task 6 and returns the wrong sets).
- `XPathAttributeTests.cs::Absolute_paths_and_id_from_an_attribute` (unit, A32): given a document with `<div id="x"><a href="1"></a></div>` and `h` the `href` node, asserts `h.SelectNodes("/html/body")` equals `a.SelectNodes("/html/body")` (one `body`), `h.SelectNodes("id('x')")` is the `div`, and a loop that calls `Remove()` on every node of `//@*[starts-with(name(), 'hr')]` leaves the `a` without `href`.

Apply the change of C9 for Task 7.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~XPathAttributeTests|FullyQualifiedName~XPathTests"`
Expected: the tests of Step 1 FAIL for the reasons named (the five guard assertions of A18 pass); the corrected test of C9 FAILS (the node-set is empty); every other `XPathTests` test passes.

- [ ] **Step 3: Implement**

In this order, running the command of Step 2 after item 1 (spec §4: the existing XPath tests are run against a node-set `@name` before anything else; each existing test that fails there is handled as Global Constraints says).

1. `LocationPath.Evaluate`: remove the single-step special case and `EvaluateAttributeStep`, so a path of one `@name` step returns a node-set. `SelectAxis` for `XPathAxis.Attribute` yields the attribute objects of an element in the order `Attributes` enumerates them, and nothing for any other node.
2. Node tests depend on the axis: on the attribute axis `*` and `node()` match every attribute and a name matches `Name` without case; on every other axis `*` and a name match elements only, as today, and `node()` matches any node; `text()` and `comment()` never match an attribute.
3. Axes from an attribute context node (§3.4): `self` is the attribute; `parent` is `OwnerElement`; `ancestor` is that element and its ancestors, nearest first; `ancestor-or-self` puts the attribute before them; `child`, `descendant`, `following-sibling` and `preceding-sibling` are empty and `descendant-or-self` is the attribute alone; `following` is the element's descendants in document order followed by the element's own `following` axis; `preceding` is the element's `preceding` axis. A detached attribute (`OwnerElement` null) has only `self`.
4. An absolute path from an attribute starts at `OwnerDocument` (C5), and for a detached subtree at the root above `OwnerElement`.
5. `XPathConvert.NodeToString`: an attribute's string value is its `Value`. `EvaluateLocalName` (and so `name()`) returns an attribute's `Name` as held.
6. `BinaryExpression`: `=` and `!=` with at least one node-set operand are existential (§3.4). `=` keeps `AreEqual`. `!=` no longer negates it when an operand is a node-set: two node-sets are unequal when some pair of string values differs; a node-set and another value are unequal when some node's string value, compared with that value by the rule `AreEqual` uses for it (number, boolean or string), is not equal. With no node-set operand `!=` stays `!AreEqual`. Both are false for an empty node-set.
7. Comments (§3.7): the `<returns>` text of `LocationPath.Evaluate`, the comment on the attribute axis in `SelectAxis`, and `XPathConvert.NodeToString`'s remarks say what the code now does.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: every HTML test passes.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/XPath/Expressions/LocationPath.cs src/Darkraise/Text/Html/XPath/Expressions/BinaryExpression.cs src/Darkraise/Text/Html/XPath/XPathConvert.cs src/Darkraise/Text/Html/XPath/Expressions/FunctionCallExpression.cs tests/Darkraise.Core.Tests/Text/Html/XPathAttributeTests.cs tests/Darkraise.Core.Tests/Text/Html/XPathTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git commit -m "fix(html): return attribute nodes from XPath"
```

### Task 8: Document order and positions

**Files:**
- Create: `src/Darkraise/Text/Html/XPath/XPathDocumentOrder.cs` (C6)
- Modify: `src/Darkraise/Text/Html/XPath/XPathEvaluationContext.cs` (C6's `Order`)
- Modify: `src/Darkraise/Text/Html/XPath/Expressions/LocationPath.cs` (order per step, reverse axes, `preceding`)
- Modify: `src/Darkraise/Text/Html/XPath/Expressions/UnionExpression.cs`
- Test: `tests/Darkraise.Core.Tests/Text/Html/XPathOrderTests.cs` (create)
- Test: `tests/Darkraise.Core.Tests/Text/Html/XPathAttributeTests.cs`

**Interfaces:**
- Consumes: C4, C5.
- Produces: C6.

**Items:** 3

**Depends on:** Task 7

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

The class is `XPathOrderTests`, namespace `Darkraise.Tests.Text.Html`, on C4's document. "Is" lists the exact nodes in the exact order, compared by reference.

- `XPathOrderTests.cs::Reverse_axes_and_unions_are_in_document_order` (unit, A16): asserts `//c/ancestor-or-self::*` is `html`, `body`, `div`, `c`; `//c | //a` is `a1`, `c`, `a2`; `//a | //a/@href | //b` is `a1`, `a1`'s `href`, `b`, `a2`, `a2`'s `href`; `//b/ancestor::* | //c/ancestor::*` is `html`, `body`, `div`, `a1`. Fails today (`c`, `div`, `body`, `html` for the first; the right side appended for the unions).
- `XPathOrderTests.cs::Positions_count_along_the_axis` (unit, A17): asserts `//c/preceding::*[1]` is `b`; `//c/ancestor::*[1]` is `div`; `//c/preceding-sibling::*[1]` is `a1`; `(//c/ancestor::*)[1]` is `html`; `//c/preceding::*` is `head`, `a1`, `b` (`html`, `body` and `div` are ancestors). Fails today on the first (`a1`) and the fourth (`div`).
- `XPathOrderTests.cs::Nested_elements_of_one_name_are_in_document_order` (unit, §3.4): given `<div><a id="1"><a id="2"></a></a><a id="3"></a></div>` built through the API (the parser does not nest `a`), asserts the `id` values of `//a` are `1`, `2`, `3`. Fails today (`1`, `3`, `2`).
- `XPathOrderTests.cs::The_first_node_of_a_set_is_the_first_in_document_order` (unit, §3.6 item 15): asserts `EvaluateString("name(ancestor::*)", c)` is `html` and `EvaluateString("string(//a/@href | //c/preceding::a/@href)", doc)` is `1`. Fails today on the first (`div`).
- `XPathOrderTests.cs::Sort_orders_nodes_of_two_trees` (unit, C6): given the nodes `a2`, `a1`'s `href`, `b`, `a1`, `a1` again from C4's document and two elements `y`, `x` of a detached tree `<x><y></y></x>` placed between them, asserts `new XPathDocumentOrder().Sort(...)` is `a1`, `a1`'s `href`, `b`, `a2`, `x`, `y`. Fails today because the type does not exist (write it with the implementation).
- `XPathAttributeTests.cs::Axes_from_an_attribute` (extend, A39): `ancestor::*` from `a1`'s `href` is `html`, `body`, `div`, `a1` in that order, and `ancestor-or-self::node()` ends with the attribute. Fails today (`a1`, `div`, `body`, `html`).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~XPathOrderTests|FullyQualifiedName~XPathAttributeTests"` with `Sort_orders_nodes_of_two_trees` not yet in the file.
Expected: the other five FAIL for the reasons named.

- [ ] **Step 3: Implement**

1. `XPathDocumentOrder` (C6). It numbers a tree lazily, the first time `Sort` meets a node of it: one pre-order pass from the tree's root (the topmost ancestor; for an attribute, of its `OwnerElement`) that gives each node, and each attribute of an element straight after that element, the next number, in a dictionary keyed by reference. A second tree is numbered when first met and continues the numbering. `Sort` removes duplicates, returns the list untouched when the numbers show it is already in order, and sorts by number otherwise. Nothing is stored on a node.
2. `XPathEvaluationContext`: the `Order` property of C6, created by the two `ForNode` factories and passed on by `WithNode`.
3. `LocationPath`, per step. Each context node's step is evaluated along its axis: for `ancestor`, `ancestor-or-self`, `preceding` and `preceding-sibling` the candidates are enumerated nearest first, the predicates are applied in that order (so position 1 is the nearest), and the surviving nodes are then reversed into document order. With one context node the step's result is already in document order and is taken as it is. With more than one, the results are concatenated and passed through `context.Order.Sort`. `DeduplicateInDocumentOrder` is removed.
4. The `preceding` axis is enumerated nearest first: from the context node, each previous sibling in turn, each sibling's subtree in reverse document order (its last descendant first, the sibling itself last), then the same from the parent, ancestors themselves excluded.
5. `UnionExpression`: both operands concatenated and passed through `context.Order.Sort`; the two fast paths for an empty side stay.
6. `PathExpression` needs no change: its operand is now in document order, so `(expr)[n]` counts in document order.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: every HTML test passes. An existing `XPathTests` test that fails because it read `ancestor::*` nearest first is corrected under §3.6 item 7 and listed in the ledger line.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/XPath/XPathDocumentOrder.cs src/Darkraise/Text/Html/XPath/XPathEvaluationContext.cs src/Darkraise/Text/Html/XPath/Expressions/LocationPath.cs src/Darkraise/Text/Html/XPath/Expressions/UnionExpression.cs tests/Darkraise.Core.Tests/Text/Html/XPathOrderTests.cs tests/Darkraise.Core.Tests/Text/Html/XPathAttributeTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git commit -m "fix(html): return XPath nodes in document order"
```

### Task 9: The descendant shortcut and the cost measurement

**Files:**
- Modify: `src/Darkraise/Text/Html/XPath/Expressions/LocationPath.cs` (the step list used for evaluation)
- Test: `tests/Darkraise.Core.Tests/Text/Html/XPathOrderTests.cs`
- Modify: `docs/dforge/registers/2026-12-07-text-document-defects.md` (row 3's note, through the register script)

**Interfaces:**
- Consumes: C4, C8 (the program and the `before` lines), C10.
- Produces: the `after` lines of `<ledger dir>/xpath-bench.txt` and row 3's note, which Task 12 reads.

**Items:** 3

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `XPathOrderTests.cs::Positional_predicates_after_a_double_slash_count_per_parent` (unit, A36): given `<ul><li><a></a></li><li></li><li><a></a><a></a></li></ul><ul><li></li><li><a></a></li></ul>`, for each predicate of `[1]`, `[last()]`, `[position() = 2]`, `[count(a)]`, `[a]` and `[not(a)]`, asserts `//li<predicate>` returns the same nodes in the same order as `/descendant-or-self::node()/child::li<predicate>`, and that `//li[1]` is the first `li` of each `ul` (two nodes). A guard: it passes before this task and must pass after it; it fails if the shortcut is applied to a positional predicate.
- `XPathOrderTests.cs::The_shortcut_is_taken_only_for_position_free_predicates` (unit, §3.4 Cost): through an internal member `LocationPath.EvaluationStepCount` (the number of steps the path evaluates), asserts 1 for `//div`, `//div[@id]`, `//div[@id='x' and not(a)]`, `//div[contains(@class, 'c')]`, `//div[a | b]` and `//div[(a)]` (the parser returns the inner expression of a parenthesis with no predicate, so this is `//div[a]`); 2 for `//div[1]`, `//div[last()]`, `//div[position() = 2]`, `//div[count(a)]`, `//div[@n + 1]`, `//div[-1]`, `//div[string-length(@id)]`, `//div[a[position() = 1]]` and `//div[(a)[1]]` (a `PathExpression` at the top level); 2 for `//a/@href` (the shortcut joins `//a`, the attribute step stays). The expression is obtained by parsing with `XPathParser` as `XPathEvaluator.GetOrCompile` does. Fails today because the member does not exist and every path evaluates its steps as parsed (write it with the implementation; its first assertion is the one that fails without the shortcut).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~XPathOrderTests"` with the first test only, then with `EvaluationStepCount` added as `Steps.Count` and the second test in the file.
Expected: the guard passes; `The_shortcut_is_taken_only_for_position_free_predicates` FAILS at `//div` (2, not 1).

- [ ] **Step 3: Implement**

1. `LocationPath` builds, once in its constructor, the list of steps it evaluates; `Steps` and `ToString()` keep the steps as parsed. Wherever a step `descendant-or-self::node()` with no predicate is followed by a step on the `child` axis whose predicates are all position-free, the two are replaced by one step on the `descendant` axis with the second step's node test and predicates.
2. A predicate is position-free (§3.4) when both hold. (a) At its top level it is statically a boolean or a node-set: a `BinaryExpression` whose operator is a comparison, `and` or `or`; a `FunctionCallExpression` named `not`, `boolean`, `true`, `false`, `contains` or `starts-with`; a `LocationPath`; a `UnionExpression`. Anything else at the top level (a number literal, arithmetic, unary minus, a variable, a `PathExpression`, any other function call) blocks the shortcut. (b) No `FunctionCallExpression` named `position` or `last` occurs at any depth: the walk covers both sides of a binary or union expression, a unary operand, function arguments, the predicates of every step of a nested location path, and the operand and predicates of a `PathExpression`.
3. `internal int EvaluationStepCount` returns the length of that list.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Text.Html"`
Expected: every HTML test passes.

Then measure (A41). Run C8's command, then `dotnet build-server shutdown`; append `after` and the two output lines to `<ledger dir>/xpath-bench.txt`. `//a/@href` must now report `count 10000`. Write row 3's note with the register script: `XPath cost, 50,000 elements, median of 15 after 5 warm-up runs, Release, DOTNET_TieredCompilation=0: //div <before> ms before, <after> ms after; //a/@href <before> ms before (0 nodes), <after> ms after (10,000 nodes)`. If the `//div` median after is more than 1.5 times the median before, set row 3 to `doing` with that note and `— over the 1.5x gate, left for the owner`, and add the ledger line `Ruling: row 3 left doing — //div is <ratio>x slower — the owner decides; the correctness statements do not depend on it`; otherwise keep the row's state.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Text/Html/XPath/Expressions/LocationPath.cs tests/Darkraise.Core.Tests/Text/Html/XPathOrderTests.cs
git add src/Darkraise/Text/Html tests/Darkraise.Core.Tests/Text/Html
git add -f docs/dforge/registers/2026-12-07-text-document-defects.md
git commit -m "perf(html): walk descendants once for //name"
```

### Task 10: EpubReader limits

**Files:**
- Modify: `src/Darkraise/Documents/Epub/EpubReader.cs`
- Modify: `src/Darkraise/Documents/Epub/EpubPackage.cs` (the private constructor's options check)
- Create: `/var/tmp/text-document-defects/epub-census.cs` (C8, not in the repository)
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubReaderLimitsTests.cs` (create)
- Modify: `docs/dforge/registers/2026-12-07-text-document-defects.md` (row 4's note, through the register script)

**Interfaces:**
- Consumes: C10.
- Produces: row 4's note, which Task 12 reads.

**Items:** 4

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

The class is `EpubReaderLimitsTests : IDisposable`, namespace `Darkraise.Tests.Documents.Epub`, with its own temporary directory. Packages come from `EpubPackageFixture.Create`. `Many` adds 9,997 empty entries `OEBPS/e<i>` (10,001 in all); `Zeros` adds `OEBPS/zeros.bin` of 1 MiB of zero bytes. "Each overload" is `Read(path)` on a file in the directory, `Read(bytes)` and `Read(stream, leaveOpen: false)`.

- `EpubReaderLimitsTests.cs::The_default_limits_refuse_too_many_entries_and_a_high_ratio` (integration, A21): for `Many` and `Zeros` crossed with each overload, asserts `Assert.Throws<EpubParseException>` whose message contains `more than 10000 entries` for `Many` and `compression ratio limit` for `Zeros`. Fails today because every call returns a book.
- `EpubReaderLimitsTests.cs::Each_limit_is_applied_when_options_are_passed` (integration, A21): on the plain fixture package, through `Read(bytes, options: o)`, asserts `EpubParseException` whose message contains `more than 3 entries` for `new EpubPackageOptions(MaxEntries: 3)`; `per-entry size limit` for `MaxEntryBytes: 1024`; `total expanded size limit` for `MaxExpandedBytes: 512`; `compression ratio limit` for `MaxCompressionRatio: 1.01`. Does not compile before the fix (no `options` parameter).
- `EpubReaderLimitsTests.cs::Raised_limits_read_what_the_defaults_refuse` (integration, A22): asserts `Read(Many, options: new EpubPackageOptions(MaxEntries: 20_000)).Title` is `Lazy Book`, `Read(Zeros, options: new EpubPackageOptions(MaxCompressionRatio: 100_000)).Title` is `Lazy Book`, and `Read(<plain fixture>)` with no options returns a book with that title through each overload.
- `EpubReaderLimitsTests.cs::Invalid_options_leave_the_file_closed` (integration, A37): asserts `Assert.Throws<ArgumentOutOfRangeException>` from `EpubReader.Read(path, options: new EpubPackageOptions(MaxEntries: 0))` and, straight after, that `File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)` succeeds; the same two for `EpubPackage.Open(path, new EpubPackageOptions(MaxEntries: 0))`. The `EpubPackage.Open` half compiles today and fails today with `IOException` (the stream is left to the finalizer).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~EpubReaderLimitsTests"` with only the first test and the `EpubPackage.Open` half of the last in the file.
Expected: all six rows of the first test FAIL (no exception was thrown); the `EpubPackage.Open` half FAILS with `IOException` on the exclusive open. If that half passes on some run because the finalizer ran first, it is reported as a guard.

- [ ] **Step 3: Implement**

1. `EpubReader`: each `Read` overload gains a last parameter `EpubPackageOptions? options = null` (`Read(string filePath, Encoding? encoding = null, EpubPackageOptions? options = null)`, `Read(byte[] epubData, Encoding? encoding = null, EpubPackageOptions? options = null)`, `Read(Stream stream, bool leaveOpen, Encoding? encoding = null, EpubPackageOptions? options = null)`); `null` means `new EpubPackageOptions()`. `LegacyPackageOptions` is removed. The path overload keeps opening the file with `FileShare.Read`.
2. `EpubPackage`'s private constructor validates the options inside the region that disposes the stream on failure: invalid options dispose the stream unless `leaveOpen` is set, then the `ArgumentOutOfRangeException` propagates as today.
3. XML documentation on the three overloads: the default limits (10,000 entries, 64 MiB an entry, 512 MiB expanded in total, a compression ratio of 200), that a package over a limit throws `EpubParseException`, and that a caller with a larger book passes its own options (§3.7).

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Documents.Epub"`
Expected: every EPUB test passes, the existing ones unchanged.

Then take the census (A41). `epub-census.cs` takes the files `find /root/repositories -iname '*.epub'` prints, calls `EpubReader.Read(path)` on each with the defaults, and prints `read <n>`, then one line per refused file with its path and the exception message, then `refused: entries <n>, entry size <n>, expanded size <n>, ratio <n>, other <n>` (classified by the message phrases of Step 1's second test). Run it as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet run /var/tmp/text-document-defects/epub-census.cs -- $(find /root/repositories -iname '*.epub')`, then `dotnet build-server shutdown`. Write row 4's note with the register script: `EpubReader.Read with the default limits over the .epub files under /root/repositories on 2026-12-07: <n> files, <n> read, refused by entries <n>, entry size <n>, expanded size <n>, ratio <n>, other <n>`. A refused file is reported in the ledger line with its limit; it does not fail the task.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Documents/Epub/EpubReader.cs src/Darkraise/Documents/Epub/EpubPackage.cs tests/Darkraise.Core.Tests/Documents/Epub/EpubReaderLimitsTests.cs
git add src/Darkraise/Documents/Epub tests/Darkraise.Core.Tests/Documents/Epub
git add -f docs/dforge/registers/2026-12-07-text-document-defects.md
git commit -m "fix(epub): apply package limits in EpubReader"
```

### Task 11: Stored mimetype and a shared archive

**Files:**
- Modify: `src/Darkraise/Documents/Epub/EpubWriter.cs` (`Write(Stream)`)
- Modify: `src/Darkraise/Documents/Epub/Extensions/ZipArchiveExt.cs` (the `CreateEntry` overload with a level)
- Modify: `src/Darkraise/Documents/Epub/EpubArchive.cs`
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubWriterTests.cs` (create)
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubArchiveTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: nothing another task consumes.

**Items:** 5, 6

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Both classes are `IDisposable` with their own temporary directory, namespace `Darkraise.Tests.Documents.Epub`. The book is `new EpubWriter()` with `SetTitle("T")` and `AddChapter("One", "<html><body>" + new string('a', 10_000) + "</body></html>")`.

- `EpubWriterTests.cs::The_mimetype_entry_is_stored_first` (integration, A23): rows of output (`Write()`; `Write(path)` read back; `Write(memoryStream)`; `Write(forwardOnly)`, a test stream over a `MemoryStream` whose `CanSeek` is false and whose `Seek`, `Position` setter and `Length` throw `NotSupportedException`). Asserts on the bytes: `50 4B 03 04` at offset 0; the 16-bit little-endian value at offset 8 (compression method) is 0; at offset 26 (name length) it is 8; at offset 28 (extra-field length) it is 0; the ASCII text at offset 30 is `mimetypeapplication/epub+zip`; for the three seekable outputs the value at offset 6 (flags) is 0. Reading the bytes with `ZipArchive`, the first entry is `mimetype`, and the chapter's entry (the one whose name ends in `.html` or `.xhtml`) has a `CompressedLength` below its `Length`. Fails today because the compression method is 8.
- `EpubArchiveTests.cs::A_file_can_be_open_more_than_once` (integration, A24): with the fixture package written to a file, asserts no exception from holding at once two `EpubArchive(path)` objects, then an `EpubArchive(path)` together with `EpubPackage.Open(path)` and a call of `EpubReader.Read(path)`; everything is disposed at the end. Fails today with `IOException` at the second open.
- `EpubArchiveTests.cs::A_file_that_is_not_an_archive_is_closed_again` (integration, A25): given a file holding the bytes of `not a zip`, asserts `new EpubArchive(path)` throws `InvalidDataException`, and straight after `File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)` succeeds and, once that stream is disposed, `File.Delete(path)` succeeds. Fails today with `IOException` on the exclusive open (reported as a guard if the finalizer ran first).
- `EpubArchiveTests.cs::A_refused_stream_is_disposed_unless_left_open` (unit, A40): given a `MemoryStream` over `not a zip`, asserts that after `new EpubArchive(stream, leaveOpen: false)` throws `InvalidDataException` the stream's `CanRead` is false, and after the same with `leaveOpen: true` on a second stream its `CanRead` is true; `new EpubArchive((byte[])null!)` throws `ArgumentNullException`. Fails today on the first (`CanRead` stays true) and the last (`ArgumentNullException` from `MemoryStream`'s parameter name `buffer`, not from the constructor: assert `ParamName` is `epubData`).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~EpubWriterTests|FullyQualifiedName~EpubArchiveTests"`
Expected: every row of `The_mimetype_entry_is_stored_first` FAILS at the compression method (8); `A_file_can_be_open_more_than_once` FAILS with `IOException`; the other two FAIL as their contracts say.

- [ ] **Step 3: Implement**

1. `ZipArchiveExt`: `public static void CreateEntry(this ZipArchive archive, string file, byte[] data, CompressionLevel level)` creates the entry with that level and writes the data; the two existing overloads keep the default compression.
2. `EpubWriter.Write(Stream)`: the `mimetype` entry stays the first one created and is written with `CompressionLevel.NoCompression` from the bytes of `MimeTypeWriter.Format()` in `Constants.DefaultEncoding`. Every other entry is created as today.
3. `EpubArchive`: the path constructor opens the file with `FileShare.Read`; `EpubArchive(byte[])` starts with `ArgumentNullException.ThrowIfNull(epubData)`; the private `Open` disposes the stream when `ZipArchive` refuses it, unless `leaveOpen` is set, and rethrows. Give the class and its three constructors summaries that say so.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Documents.Epub"`
Expected: every EPUB test passes.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Documents/Epub/EpubWriter.cs src/Darkraise/Documents/Epub/Extensions/ZipArchiveExt.cs src/Darkraise/Documents/Epub/EpubArchive.cs tests/Darkraise.Core.Tests/Documents/Epub/EpubWriterTests.cs tests/Darkraise.Core.Tests/Documents/Epub/EpubArchiveTests.cs
git add src/Darkraise/Documents/Epub tests/Darkraise.Core.Tests/Documents/Epub
git commit -m "fix(epub): store mimetype and share the archive"
```

### Task 12: Documentation, checks and CI

**Files:**
- Modify: `CHANGELOG.md` (`## [Unreleased]`)
- Modify: `CLAUDE.md` (the two statements of the size of `darkraise-core-tests`; a sentence about the Text or Documents modules only where one became wrong)

**Interfaces:**
- Consumes: the behaviour of Tasks 1 to 11; the notes on rows 3 and 4 of the register (C10); `<ledger dir>/warnings-base.txt` (Task 1).
- Produces: nothing.

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9, Task 10, Task 11

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because the task changes prose no script reads and its checks are the suites, builds and CI runs of Steps 3 to 5**

- [ ] **Step 2: Write the documentation**

1. `CHANGELOG.md`, under `## [Unreleased]` (A27). Under `### Added`: `TextEncryptor.DecryptUnauthenticated` and `MigrateUnauthenticated` (both obsolete), `HtmlNodeType.Attribute`, the `options` parameter of `EpubReader.Read`, `ZipArchiveExt.CreateEntry(archive, file, data, level)`. Under `### Removed`: `HtmlParserOptions.DecodeEntities`, `HtmlWriterOptions.EncodeEntities`. Under `### Changed`: `HtmlAttribute` derives from `HtmlNode`, `HtmlNode.OwnerDocument` is virtual, and one entry for each of the sixteen numbered behaviour changes of spec §3.6, in its words and its order, the first starting `**Breaking:**`.
2. `CLAUDE.md`: replace `4,647` in "Testing & Build Gotchas" and in the `Darkraise.Core.Tests` entry with the total `darkraise-core-tests` reports in Step 3's Integration check. Read the Text, Documents and "HTML Parsing + XPath" passages once; change a sentence only if it is now wrong.
3. Read every public member Tasks 1 to 11 added or changed once more for its XML documentation (spec §3.7) and fix what is missing. `rg -n "raw text content|must already be encoded|no HTML encoding is applied|DecodeEntities|EncodeEntities|not an HtmlNode" src/Darkraise/Text` must print nothing.
4. Check A41: rows 3 and 4 of the register hold the notes Tasks 9 and 10 wrote (the two medians before and after with the tiering setting; the number of `.epub` files read and the number refused by each limit).

- [ ] **Step 3: Run the checks on this host**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/warnings.sh core > <ledger dir>/warnings-after.txt`, then `dotnet build-server shutdown`, then `diff <ledger dir>/warnings-base.txt <ledger dir>/warnings-after.txt` (exit 1 of `warnings.sh` only says warnings exist, exit 2 is a build error to fix first) — expected: the diff adds no warning in a file under `src/Darkraise/Text` or `src/Darkraise/Documents`. A warning with the same rule and file as a base line, at another line number, is the same warning.
Run: the Integration check of the header in the background with its timeout (A26) — expected: no failed test in `Darkraise.Tests.Text` or `Darkraise.Tests.Documents`. The foreign failures of Global Constraints are reported in the ledger line, not fixed.

- [ ] **Step 4: Publish and run the NativeAOT host for the changed areas**

```bash
export TMPDIR=/var/tmp/text-document-defects/aot && mkdir -p "$TMPDIR" && export AOT_OUT=$(mktemp -d)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1500 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'; dotnet build-server shutdown
"$AOT_OUT/darkraise-core-tests" --filter Darkraise.Tests.Text --filter Darkraise.Tests.Documents --not-trait Category=Timing
```

Expected: the publish reports no trim or AOT warning and every selected test passes natively. Remove `/var/tmp/text-document-defects` afterwards.

- [ ] **Step 5: Commit, push and read CI on three platforms**

Each line is its own call.

```bash
git add CLAUDE.md CHANGELOG.md
git commit -m "docs(core): document the text and EPUB fixes"
ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/text-document-defects
tools/ci-wait.sh --event push
CI_DISPATCH_BRANCH=feat/text-document-defects tools/ci-dispatch.sh windows=true macos=true
```

The push is the one the owner consented to on 2026-12-07 (spec decision 7): one push, an explicit refspec, no force, never `master`, never a tag. If the remote branch already exists and the push is refused, stop and report; do not force. The push also carries the Settings epic's commits, so the same runs settle the CI its register row 11 records as owed.

Reading the runs. Both scripts exit non-zero while the foreign failures of Global Constraints exist, so their exit code does not decide the task: the reads below do. Each script prints its run's URL, whose last segment is `<run id>`. `gh run view <run id> --json jobs --jq '.jobs[] | "\(.databaseId) \(.name) \(.conclusion)"'` lists the jobs; `mkdir -p /var/tmp/text-ci` and save one log per job with `gh run view <run id> --log --job <job id> > /var/tmp/text-ci/<platform>.log`. Remove the folder after Step 6.

- Linux (push run) and macOS (dispatched run). `dotnet test --project`, which the steps `Framework tests (JIT)` run, prints one `failed <full test name>` or `skipped <full test name>` line per failed or skipped test and no line for a passed test. A test of this plan ran and passed in a job when that step printed its `Test run summary` and the log has neither line for it. Run `rg -n "(failed|skipped) .*(Darkraise\.Tests\.(Text|Documents)\.|<classes>)" /var/tmp/text-ci/<platform>.log`, `<classes>` being the alternation of this plan's test classes: `HtmlTextModelTests|HtmlEncodingTests|HtmlAttributeNodeTests|HtmlDomTests|HtmlParserTests|XPathAttributeTests|XPathOrderTests|XPathTests|TextEncryptorTests|EpubArchiveTests|EpubPackageTests|EpubReaderLimitsTests|EpubWriterTests`. Expected on both platforms: no line. On Linux the step `Framework tests (linux-x64)` (NativeAOT) must show the same.
- Windows (dispatched run). `tools/test.sh`, which the step `Core tests` runs, prints per process a totals line and up to 100 `failed <full test name>` lines. Expected: the `core (framework host)` totals line is present, and `rg -n "failed .*(Darkraise\.Tests\.(Text|Documents)\.|<classes>)" /var/tmp/text-ci/windows.log` (the same `<classes>`) prints nothing. The file-sharing tests (`A_file_can_be_open_more_than_once`, `A_file_that_is_not_an_archive_is_closed_again`, `Invalid_options_leave_the_file_closed`) have no skip, so with the totals line present and no `failed` line they ran and passed on Windows, where sharing is enforced natively.

- The form of the lines is checked before an empty search counts, on each of the three logs. `rg -n "^\s*(failed|skipped) " /var/tmp/text-ci/<platform>.log` lists every such line of the job; the foreign failures of Global Constraints normally give some. Each listed line must carry its test's class name (namespace-qualified or not), which is what the searches above match. When a log has no such line, the job's `Summary` step table must show 0 failed for the suites `core-tests` and `core-tests-aot` (Windows: the `core (framework host)` totals line shows `failed 0`). When a line carries no class name, the searches prove nothing: read the `#### <suite>: failed` lists of the `Summary` step (`tools/ci-summary.py` prints up to 50 names per suite from the TRX) and look for this plan's test method names there instead, and record in the ledger line which read was used.

A red test of this plan on any platform is debugged with dforge:systematic-debugging, fixed on the branch with its own commit and pushed the same way. A red step outside this plan's files (rows 11, 12 and 16 of the Jobs register, or a Settings test) is reported in the ledger line and in the register (`register add`), not fixed, and does not fail the task.

- [ ] **Step 6: Record the outcome**

Add the run URLs and conclusions to the task's ledger line. No merge follows (`Finish: keep`).
