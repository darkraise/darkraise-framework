# Darkraise.Text.Unicode

Unicode 16.0 text algorithms that need no font: character properties and scripts now; bidi (UAX #9), grapheme
clusters (UAX #29), line breaking (UAX #14) and script runs (UAX #24) as the text shaping plan
(`docs/dforge/plans/2026-12-16-text-shaping.md`) builds them. The module references only the BCL, and it never reads
the runtime's own Unicode data (`CharUnicodeInfo`, `char.GetUnicodeCategory` and the like), whose version follows the
runtime's; `UnicodeLayeringTests` holds it to both.

## Scripts

`UnicodeScript` lists the values of the Unicode 16.0 Script property. Each value is the script's ISO 15924 code as four
ASCII bytes, the first in the highest byte (`UnicodeScript.Latin` is `0x4C61746E`, `Latn`), as OpenType and HarfBuzz
write script tags; `UnicodeScript.Unknown` (`Zzzz`) is the script of an unassigned code point.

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
