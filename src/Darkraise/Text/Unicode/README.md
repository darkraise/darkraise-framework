# Darkraise.Text.Unicode

Unicode 16.0 text algorithms that need no font: character properties, scripts, bidi (UAX #9), grapheme clusters
(UAX #29), line breaking (UAX #14) and script runs (UAX #24), for the text shaping plan
(`docs/dforge/plans/2026-12-16-text-shaping.md`) and any reader that needs them without a font. The module references only the BCL, and it never reads
the runtime's own Unicode data (`CharUnicodeInfo`, `char.GetUnicodeCategory` and the like), whose version follows the
runtime's; `UnicodeLayeringTests` holds it to both.

## Scripts

`UnicodeScript` lists the values of the Unicode 16.0 Script property. Each value is the script's ISO 15924 code as four
ASCII bytes, the first in the highest byte (`UnicodeScript.Latin` is `0x4C61746E`, `Latn`), as OpenType and HarfBuzz
write script tags; `UnicodeScript.Unknown` (`Zzzz`) is the script of an unassigned code point.

## Segmentation

`Graphemes.Enumerate`, `LineBreaks.Enumerate` and `ScriptRuns.Enumerate` are written from the specifications. Each
returns an enumerator over a `ReadOnlySpan<char>` that allocates nothing, carries its rules' context forward instead of
searching back, costs a bounded number of steps per code unit whatever the text (`UnicodeScalingTests`), and checks its
`CancellationToken` every 4,096 code units. Offsets are UTF-16 code-unit indices, and a surrogate pair is never split.

```csharp
string text = "Hello, world.\nNext line";
var breaks = new List<string>();
foreach (LineBreakOpportunity opportunity in LineBreaks.Enumerate(text))
    breaks.Add(opportunity.Mandatory ? $"{opportunity.Index}!" : $"{opportunity.Index}");

int clusters = 0;
foreach (TextRange cluster in Graphemes.Enumerate("e\u0301\U0001F1EB\U0001F1F7"))
    clusters++;
```

The breaks are `7`, `14!`, `19` and `23!`, and the two clusters are an accented e and a flag.

- **Graphemes**: the extended grapheme clusters of UAX #29, as `TextRange`s, Indic_Conjunct_Break (rule GB9c)
  included; a lone surrogate is a control. Every line of `GraphemeBreakTest.txt` 16.0.0 passes
  (`GraphemeConformanceTests`).
- **Line breaks**: `LineBreakOpportunity(Index, Mandatory)` under UAX #14's default rules LB1 to LB31, untailored; the
  break index is the first code unit after it, and the text's end is the last, mandatory one. LB1 resolves AI, SG and
  XX to AL, CJ to NS, and SA to CM or AL, so Thai, Lao, Khmer and Myanmar text has no opportunity inside a word: there
  is no dictionary breaking. Every line of `LineBreakTest.txt` 16.0.0 passes (`LineBreakConformanceTests`).
- **Script runs**: `ScriptRun(Start, Length, Script)` by section 5 of UAX #24. Common, Inherited and unassigned
  characters join the run around them (a run of them alone is Common), Script_Extensions narrow a run and end it when
  no script is shared (a run left with several takes the first in ISO 15924 code order), combining marks never end a
  run, and a closing bracket takes the script of the opening bracket it pairs with, up to 63 deep (`ScriptRunTests`).

## Normalization

`Normalization` (internal) gives the canonical forms of UAX #15: NFD is `Decompose` of each character and then `Order`,
and NFC is that and then `Compose`. It works on any type with a code point (`INormalizable<TSelf>`), so a caller keeps
what it knows of each character, such as its place in the source, and it does not depend on the globalization mode as
`string.Normalize` does. A run of marks is ordered in one pass, whatever its length. The tokenizers of
`Darkraise.Inference` and the scripting runtime use it. There is no data for the compatibility forms NFKC and NFKD.

## Uppercase

`SpecialCasing` (internal) lists the characters whose uppercase is more than one character, as `ß` is `SS`, with that text.
`tools/webview/text_tables.mjs` writes it. The scripting runtime and the chat templates of `Darkraise.Inference` use it.

## Bidi

`BidiParagraph` implements the Unicode Bidirectional Algorithm (UAX #9, revision 50 for Unicode 16.0), written from
the specification in linear passes. `BidiParagraph.Split` enumerates a text's paragraphs (rule P1: each ends after a
paragraph separator, a CR LF after its LF); `BidiParagraph.Create` resolves one with a `BidiDirection` (`Auto` takes
the first strong character outside isolates, rules P2 and P3) and gives `ParagraphLevel` and the level of every code
unit (`Levels`, after rule I2). `GetVisualRuns(start, length)` gives one line's runs in visual order: rule L1 resets
separators and trailing white space to the paragraph level, rule L2 reverses the runs, and a right-to-left run
(`BidiRun.IsRightToLeft`) is displayed in reverse with its characters mirrored where `BidiParagraph.TryGetMirror`
names a mirror (rule L4). Offsets are UTF-16 code-unit indices: a surrogate pair's units share their values, and a
lone surrogate is a left-to-right character. Resolving costs a bounded number of steps per code unit whatever the
text (`BidiScalingTests`), and the token is checked every 4,096 code units. Every line of `BidiTest.txt` and
`BidiCharacterTest.txt` 16.0.0 passes (`BidiConformanceTests`).

```csharp
string text = "The word \u05E9\u05DC\u05D5\u05DD means peace.";
var runs = new List<string>();
foreach (TextRange range in BidiParagraph.Split(text))
{
    BidiParagraph paragraph = BidiParagraph.Create(text.AsSpan(range.Start, range.Length), BidiDirection.Auto);
    foreach (BidiRun run in paragraph.GetVisualRuns(0, paragraph.Length))
        runs.Add($"{run.Start}+{run.Length} at level {run.Level}");
}
```

The three runs, left to right, are `0+9 at level 0`, `9+4 at level 1` and `13+13 at level 0`: the Hebrew word is
displayed in reverse.

## Data

The tables under `Data/` are written by `tools/unicode/generate.py` from the Unicode Character Database 16.0.0 files
and Microsoft's USE data committed under `tools/unicode`, which `tools/unicode/inputs.json` pins by SHA-256; never edit
them by hand. To change them, change the generator or the pinned inputs, run `python3 tools/unicode/generate.py`, and
commit its output with the change: `tools/tests/test_unicode_generate.py` fails when the committed tables differ from
what the generator writes, and `UnicodePropertyTests` reads every code point's values back against the files.

Each per-code-point property is a three-stage table of bytes (the code point's high bits pick a block of the second
stage, which picks a block of the third holding the values; equal blocks are stored once), 138,219 bytes in all
(`UnicodeDataSizeTests`, budget 256 KiB). The USE category, the Indic categories and the vowel constraints are derived
as HarfBuzz 11.4.5's table generators derive them, and equal HarfBuzz's own tables at every code point.
