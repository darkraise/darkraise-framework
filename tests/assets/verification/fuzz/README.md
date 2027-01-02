# Fuzz store

Coverage-guided fuzzing of the engine's decoders under SharpFuzz and libFuzzer. A campaign runs only from a `ci.yml`
dispatch, on `ubuntu-24.04`. Every push replays what this store has committed.

## Layout

```
fuzz/<target>/
  corpus/           minimised corpus, replaced (never added to) by a campaign's merge; at most 8 MiB in total
  repros/           one input per fixed finding, named <kind>-<sha256 first 12>, committed with its fix
  seeds/            raw seed files a campaign always starts from (optional; a merge never touches them)
  <target>.dict     libFuzzer dictionary (optional; the target names it)
  campaigns.jsonl   one ledger line per kept campaign (merge=union, so branches append without conflict)
```

`corpus/` and `repros/` each hold a `.gitkeep`, and git treats their files as binary (`-text`). Each target has a
register asset `fuzz.<target>` in `../register.json` (`kind` `corpus`, `R3` and `R11`, or `R4` for a `data-` or a
`remote-` target and `R68` for a `games-` target, `gate` `commit`).

The code lives elsewhere:

- `tests/Darkraise.Imaging.Testing/Fuzzing/` holds the targets, the oracle, the contract sink, `PngCrcRepair` and
  the `darkraise-fuzz` verbs (`list`, `replay <target> <file>`, `run <target>`).
- `tests/Darkraise.Fuzzing` builds the `darkraise-fuzz` executable, the only project that references SharpFuzz.
- `tools/fuzz/run.py` orchestrates a campaign and runs `take`.
- `tools/fuzz/libfuzzer-dotnet.cc` is the driver, vendored unpatched.

## Verdict kinds

The oracle runs one input on a worker thread with a deadline: 20 s in a campaign, 10 s for `replay`, 60 s in the
per-push theory. It returns the first kind that applies, in this order:

1. `hang`: the run did not finish by its deadline, or it threw `OperationCanceledException` for the deadline's
   token. The message gives the last known state: whether `MarkIdentifyDone` was reached, the rows seen per plane,
   and the bytes requested.
2. `contract`: the contract sink saw the decoder break the sink protocol, for example rows out of order, a short
   span or a second `Begin`.
3. `overcap`: the target's budgets were exceeded. These are the largest single `CodecBuffers` request
   (`MaxRequest`), the requests before `MarkIdentifyDone` (`IdentifyBudget`), all requests in the run
   (`BufferBudget`) and the GC-measured heap on the worker thread (`HeapCeiling`). The message names each figure
   exceeded, with its measured and allowed bytes.
4. `crash`: any exception other than a typed refusal, meaning a `FileFormatException` that is not a
   `CodecFaultException`.
5. `pass`: the decode returned, or it refused the input with a typed `FileFormatException`.

`run.py` adds `unconfirmed` (below). When the uninstrumented replay itself dies on a signal or an unexpected exit
status, the finding is `crash`, its message names the signal or status, and its stack trace is the last 40 lines of
the replay's stderr.

## Adding a target

1. Write the target's `Run` action in `Fuzzing/`, next to `PngDecodeTarget`, and add it to `FuzzTargets.All`.
   - `InstrumentPrefixes` are the namespaces SharpFuzz instruments.
   - `SourcePaths` are the repository-relative files and directories whose git object ids make `codeHash`: the
     codec, the shared code it uses, the target's own file and the harness files it runs (`ContractSink.cs`,
     `FuzzTarget.cs`, `FuzzOracle.cs`, `FuzzVerdict.cs`, plus any repair it calls). Name each file, never the
     `Fuzzing` directory, so adding a target leaves the other targets' hashes unchanged. Keep the list complete, or
     a ledger line outlives the code it measured.
   - `Budgets` are the four figures above, taken from the format's spec and measured by a peak-input test.
   - `Dictionary` is the store file name, or null.
2. Read the selector byte, if the target has one; a container target reads the whole input as the file. The
   input's first byte picks the decode mode (`selector % 3`: native, BGRA choice, or top-left-quarter region). It
   also picks checksum repair (`(selector / 3) % 2`).
3. Repair checksums. For a format whose chunks carry checksums, write a repair like `PngCrcRepair`: recompute every
   checksum before decoding when the repair bit is set. Without it, almost every mutation is refused at the first
   checksum, and the fuzzer never reaches the code behind it. The repair must never throw and never read past the
   input. Seeds use selector bytes 3, 4 and 5, so they start with repair on, in all three modes.
4. Create `fuzz/<target>/` with `corpus/.gitkeep`, `repros/.gitkeep`, an empty `campaigns.jsonl` and the
   dictionary. Add the register asset `fuzz.<target>`. `FuzzStoreTests` fails until every part exists and every
   `SourcePaths` entry resolves.
5. Pass a peak input (the largest valid file within `-max_len=1048576`) through the oracle in a test. Assert it
   passes within budget.

Self-test targets (`self-test-*`) have no store, no seeds, no dictionary and no ledger line. Each one fails in one
known way, so a campaign proves that the harness reports that kind.

## The simple-format targets

`bmp-decode`, `ico-decode`, `tga-decode`, `pnm-decode` and `qoi-decode` each have a store of the layout above: an
empty `repros/`, an empty ledger until the target's first campaign, a dictionary of the format's signatures and
field values, and `seeds/fuzz-worst.<bmp|ico|tga|ppm|qoi>`, the slowest input the target's limits admit, found by
measurement (the remarks of `<Format>DecodeTarget.cs` record the measurements). The corpus cases under
`conformance/<format>/cases` are the other seeds; `seeds/` holds no copy of them. Until the target's first campaign,
`corpus/` holds a starting corpus: the first 16 undamaged conformance cases of at most 4,096 bytes in ordinal order of
their ids, named by case id (`ico-decode`: the first five, each behind the selector bytes 3, 4 and 5 as
`<case id>-s<selector>`); a campaign's merge replaces it.

- `bmp-decode`, `pnm-decode` and `qoi-decode` take the whole input as the file. `tga-decode` does too; a TGA has no
  signature, so the target asks the codec with the `.tga` extension as its hint.
- `ico-decode` reads a selector byte before the file, an icon or a cursor: `selector % 3` decodes every frame, the
  frame `(selector / 3) % FrameCount` alone, or the middle region of that frame.
- Each target fails an input, outside the expected exceptions, when the decode's size, pixel format, frame count or
  structural warnings differ from Identify's, when a sink's header differs from them, or when a decode returns
  before a frame's last row. The structural warnings are the ones Identify reports too: `bmp.truncated` and
  `tga.truncated` of a file without run-length compression, `pnm.truncated` of a raw PNM or a PFM, and every `ico.*`
  code.

## The colour target

`icc-profile` takes the whole input as an ICC profile, with no selector byte, and parses it with
`ColorProfile.Read` under a `MaxProfileBytes` of 1 MiB. When it parses, the target links it to sRGB as a source
and from sRGB as a target at every rendering intent it supports and converts 64 fixed pixels at 16 bits, and the
first supported intent at 8 bits too. A parse or link may refuse with `MalformedFileException`,
`UnsupportedFormatException` or `LimitExceededException`; any other exception is a finding. Its store has the
layout above: an empty `repros/` and ledger, a dictionary of the header, tag and tag-type signatures,
`seeds/fuzz-worst.icc`, the corpus profile under 1 MiB whose run is slowest (the remarks of `IccProfileTarget.cs`
record the measurement), and until the first campaign a starting `corpus/` of the first 16 profiles of at most 4,096
bytes under `conformance/icc/cases/profiles`, in ordinal order of their file names. The profiles under
`conformance/icc/cases/profiles` and the malformed list under `conformance/icc/cases/malformed` are the other seeds.

## The font targets

`font-sfnt` (TrueType, OpenType, collections and WOFF), `font-woff2` and `font-charstrings` (Type1, and CFF that stands
alone) take the whole input as the font, with no selector byte, and share one run (`FontRun.cs`): it describes the font,
loads it under a `MaxFileBytes` of 1 MiB, a `MaxDecompressedBytes` of 16 MiB and a `MaxGlyphWork` of 100,000, reads every
member of at most four faces, lists one character map of each format, and outlines at most 256 glyphs at the default and at
one other location. A refusal of another type than the three the module documents is a finding, and so is a broken promise:
a member of a loaded face that throws, a refused glyph that sends something, a contour out of order, a box that is not the
one of the points sent, a map that lists codes out of order or against its own lookup, or a description that differs from
the font.

Compression and encryption hide the parsers behind them from mutations, so two targets take a second form, which they turn
into the font before the run: `font-woff2` one that starts with `wOFu`, whose tables are not compressed and start where the
header's `totalCompressedSize` says, and `font-charstrings` one that starts with `%!Plain`, a Type1 font whose private part
is not encrypted. Their `seeds/` hold both forms.

Each store has the layout above: `seeds/fuzz-worst.<otf|woff2|cff>`, the costliest font the limits admit, which
`FontPeakInputs` writes and `FontTargetTests` measures, and until the first campaign a starting `corpus/` of the first 16
undamaged conformance cases of at most 4,096 bytes in ordinal order of their ids (`font-charstrings`: the only two). The
other seeds are the corpus's `small`, `malformed` and, for the two that read them, `synthetic` folders, and the W3C's WOFF
and WOFF2 files.

## The HTML target

`html-parse` reads a selector byte, then the rest of the input as UTF-8: `selector % 5` parses it as a document, or as
a fragment in a `div`, a table row or a `template`, and the result is written back as markup; with 4, up to 16 KiB are
sanitized, and what is left, read again, must have nothing but the elements, attributes and addresses that are kept. Tree construction runs
with `RethrowInternalErrors`, so an exception the parser would otherwise skip with its token is a finding, as is any
exception at all: the parser refuses nothing. The run parses under a `MaxNodes` of 300,000 (`HtmlParseTarget.MaxNodes`),
because the formatting elements the parser reopens make far more nodes than input bytes and the default cap of 1,000,000
would pass the heap ceiling. `seeds/` holds a review page and one input per mode, plus nesting past the depth cap and
misnested formatting; `HtmlParseTargetTests` passes them and the peak inputs through the oracle. Until the first campaign `corpus/` holds a copy of `seeds/`,
so the replay theory has rows for the target.

## The CSS target

`css-parse` reads the input as UTF-8 and parses it as a style sheet under the default `CssLimits`, then visits every
rule, declaration and component value, and parses every style rule's selector (a nested rule's under its parent's) and
matches it against each element of a small page. The parser recovers from any malformed CSS and refuses nothing, and an
invalid selector only drops its rule, so any exception is a finding. `seeds/` holds a review page's sheet, nesting,
malformed input, escapes and URLs, blocks nested past the cap, and selectors of every kind; `CssParseTargetTests` passes them and the peak inputs through the oracle. Until the first campaign `corpus/`
holds a copy of `seeds/`, so the replay theory has rows for the target.

## The layout target

`web-layout` reads the input as UTF-8 and parses it as a page under a `MaxNodes` of 3,000 (`WebLayoutTarget.MaxNodes`),
styles it for an 800x600 viewport with its own sheets, lays it out with a measurer of fixed advances (half an em, so no
font file is read) and 40x30 images, paints it, hits the viewport's centre, scrolls to the end and paints again.
Styling, layout and painting refuse nothing, so any exception is a finding; layout's own caps (tree depth, box layouts,
grid tracks, table columns and spans) bound the work. The node cap is low because the heap ceiling counts every byte a
run allocates, 33 to 60 KB a node on dense pages. `seeds/` holds a review page, tables with spans and collapsed
borders, flex and grid, positioned, sticky and scrolled content, form fields with a fieldset and details, and nesting
past the depth cap; `WebLayoutTargetTests` passes them and the peak inputs through the oracle. Until the first campaign `corpus/`
holds a copy of `seeds/`, so the replay theory has rows for the target.

## The font subset target

`font-subset` takes the whole input as a font, loads it under the font targets' limits, makes a subset of twelve glyphs from the
one the input's last two bytes name, at the font's default and, for a variable font, away from it, and reads the subset back
(`FontSubsetTarget.cs`). A subset must load, and draw each glyph the font draws in the same box to a unit. `seeds/` holds small
fonts of each outline format from `conformance/fonts`, each with a glyph's number at its end.

## The glyph target

`graphics-glyphs` takes the whole input as a font, loads it under the font targets' limits and draws six glyphs, from the one
the input's last two bytes name, on a canvas of 48 by 40 pixels, upright and turned (`GraphicsGlyphsTarget.cs`). It watches the
colour graphs, palettes and bitmap strikes and their painter. A refused glyph is left out and must leave the canvas's matrix and
clip as they were. `seeds/` holds the test fonts of `graphics/bitmap-glyphs` and `graphics/color-glyphs`, each with a glyph's
number at its end.

## The PDF target

`pdf-read` takes the whole input as a PDF file, up to 64 KiB, and reads its pages, every object and the data of every stream
under tight limits (`PdfReadTarget.cs`). An encrypted file is tried without a password and with the one of the seeds. A page's
crop box lies in its paper. `seeds/` holds small files of `conformance/pdf`: whole, damaged, packed and encrypted ones.

`pdf-draw` takes the same input and draws the first two pages into at most 128 pixels a side (`PdfDrawTarget.cs`), so that a
mutation of what a page draws costs little. Every picture has the page's size and, on a white sheet, no clear pixel. Its seeds
are chosen by what they draw: every kind of shading, pattern, mask, colour space, function, picture filter and note.

`pdf-signature` takes a PDF file, whose signatures it checks before it signs the file itself, or the message of a signature,
which begins with the byte 0x30 (`PdfSignatureTarget.cs`). The new signature alone covers the whole file. Its seeds were signed
with keys made for them and thrown away: with and without a field of the form, twice, filled in later, and with time stamps.

## The book target

`book-read` takes an EPUB, a FictionBook, packed or not, or one XHTML page, which stands for a book of its own, up to 64 KiB
(`BookReadTarget.cs`). An EPUB is checked by the validator. Each book is then written as a FictionBook and as an EPUB: the first
is well formed, and the second has no faults in its package and text when it was made of a FictionBook. `seeds/` was written for
the target.

`book-pages` takes one XHTML page of a book with its styles, up to 8 KiB (`BookPagesTarget.cs`). It is laid out on pages of five
lines, once by its own `@page` rules, its first and last page are drawn, and the PDF file made of it is opened again and has as many
pages as were said. `seeds/` was written for the target.

## The archive target

`archive-read` takes an archive of any format up to 64 KiB, with the checksums of its headers not compared
(`ArchiveReadTarget.cs`). Every entry is read in turn and then again from the last to the first, which gives the same bytes; the
paths are safe, and an archive with pictures is opened as a comic. `seeds/` holds an archive for each method and filter: the
RAR ones are from the tests of libarchive and SharpCompress (`conformance/archives`), the others were written for the target.

## The Kindle target

`kindle-read` takes a Kindle book up to 64 KiB (`KindleReadTarget.cs`). Its documents are well formed and the same when they are
read again, and the table of contents and the cover lead to files it has. `seeds/` holds the small books that
`tools/conformance/kindle_generate.py` writes with `--seeds`.

## The Markdown target

`markdown-read` takes a byte whose bits choose the options, then a document of up to 32 KiB in UTF-8 (`MarkdownReadTarget.cs`).
Nothing is refused. The tree hangs together, the lines it names are in the text, and with the HTML cleaned or left out nothing
that could run is in the result (`HarmlessHtml.cs`). `seeds/` holds one small document for each part of the language.

## The audio tags target

`audio-tags` takes an audio file up to 64 KiB, gives it a new title, a chapter and a text of its own name, and reads the copy: it
has these, what did not change is still there, and it plays as long as before; then it loses all tags (`AudioTagsTarget.cs`).
`seeds/` holds the files that `tools/conformance/audio_tags_generate.py` writes with `--seeds`.

## The media target

`media-read` takes a media file up to 64 KiB (`MediaReadTarget.cs`). Its packets are read from the start and from one second on, and
copied into every container that can hold its tracks; the copies can be read, and those in MP4 and Matroska have the same packets.
`seeds/` holds what `SampleFiles.Create` gives, which `MediaReadTargetTests` compares.

## The sound target

`sound-decode` takes an `F` and a file with sound up to 64 KiB, which is read, sought and read again, or a `P` and the packets of a
track of Opus, Vorbis, FLAC, MPEG audio, AAC or uncompressed sound (`SoundDecodeTarget.cs` has their form). The checksum in the header of
a FLAC frame is made right first. `seeds/` holds fractions of a second of tones and noise that FFmpeg 7.1 and fdkaac encode.

## The video target

`video-decode` takes an `F` and a file with video up to 64 KiB, which is read, sought and read again, or a `P`, a byte for the codec (VP8,
VP9, AV1, H.264 or HEVC) and packets behind their lengths, which are decoded on one thread and on three with the same frames (`VideoDecodeTarget.cs`).
`seeds/` holds the first packets of clips of `conformance/video`, and small files that FFmpeg 7.1 writes.

## The OCR target

`ocr-read` takes an `M` and a recognition model up to 64 KiB, which reads a small line, or a `P`, a byte of options, the width
less one and a grey picture, which the small model of the unit tests reads (`OcrReadTarget.cs`). Every word has a text, a
certainty and a place in the picture, and the page has the same text again on more threads. `seeds/` holds what
`OcrReadTarget.Seeds` gives, which `OcrReadTargetTests` compares.

## The Office target

`office-read` takes an Office file up to 64 KiB, or its parts in plain text, which it packs itself (`OfficeReadTarget.cs`): a
path, a line end and the content, with a zero byte between two parts. The kinds of the parts and the main one may be left out.
What is read can be saved, and the copy says the same; the HTML has nothing that could run (`HarmlessHtml.cs`); and the file
with new properties has these and the same content. `seeds/` holds the small files that `tools/conformance/office_generate.py`
writes with `--seeds`.

## The DjVu target

`djvu-read` takes a DjVu document in one file up to 64 KiB (`DjvuReadTarget.cs`). Its pages have the size they say and look the
same when they are drawn again, the pieces of their text lie in it, and links and contents lead to pages it has. `seeds/` holds
the small files that `tools/conformance/djvu_generate.py` writes with `--seeds`.

## The SVG drawing target

`svg-draw` takes the whole input as an SVG document and draws it on a picture of 40 by 40 pixels with one small font
(`SvgDrawTarget.cs`, `svg-draw.ttf`: a subset of Noto Sans, OFL-1.1), under tight limits. No colour of the picture may be above
its alpha. `seeds/` holds one short document of each folder of resvg's tests (`conformance/svg`).

The campaigns' inputs are too many to be kept for `svg-draw`, `djvu-read`, `graphics-glyphs`, `markdown-read`, `ocr-read` and
`video-decode`: their `corpus/` holds the first 16 seeds of at most 4,096 bytes in the ordinal order of their names.

## The text targets

`text-shaping` takes the whole input as a font, with no selector byte, as HarfBuzz's `hb-shape-fuzzer.cc` does, and
loads its first face under the font targets' limits (`TextRun.cs`, `TextShapingTarget.cs`). It shapes HarfBuzz's fixed
string `ABCDEXYZ123@_%&)*$!`, a sample of each shaper by forced script (the code points of a corpus case, named in the
target) and the input's last 256 bytes as UTF-16, each with the default features, with every feature the font's `GSUB`
and `GPOS` list (at most 64), and at one variation location; the fixed string once vertically; then it selects a font
for every cluster through a `FontFallback` of the input font and a font built in code, and lays them all out in a
`TextBlock`. `text-paragraph` takes the whole input as UTF-16 text, little-endian (an odd last byte is left out), runs
it through graphemes, bidi paragraphs at two base directions with their visual runs, line breaks and script runs, and
lays it out in a `TextBlock` over two fonts built in code.

`ShapingLimits` are cut (`MaxOperationFactor` 1,024, `MaxMetricWork` 1,048,576). A step that refuses with one of the
three types the font module documents ends that step only; any other exception is a finding, an `ArgumentException`
included, and so is a broken promise: a cluster that leaves its run or breaks its cluster level's order, a glyph placed
at no number, a bidi level past 126, or a grapheme, bidi paragraph, break, script run or line that leaves the text or
does not cover it. A glyph id past the font's count is not one: HarfBuzz passes a cmap's or a substitution's glyph
through unchecked (owner choice 6 of the shaping plan). `text-shaping` keeps the font targets' budgets; `text-paragraph`
allows 64 MiB in one request, 512 MiB in all and a 4 GiB heap, since a text of 524,288 code units asks the shaping
buffer for about 114 bytes a code unit at once.

Each store has the layout above: an empty `repros/` and ledger, and a dictionary (`text-shaping`: the font targets' table
tags and values with the layout tables', script and feature tags; `text-paragraph`: bidi controls, joiners, separators,
marks and characters of each break class, as UTF-16). `seeds/fuzz-worst.otf` (a variable font of 256 glyphs of 49,990
points behind a context of 3,000 records) and `seeds/fuzz-worst.txt` (262,144 one-letter paragraphs) are the costliest
inputs found by measurement, which `ShapingPeakInputs` writes and `TextTargetTests` measures; `text-shaping`'s other
seeds are synthetic fonts of a context flood, 64 nested lookups, a 64-glyph context, a cursive chain, a multiple
substitution and eight features sharing one Feature table, and the commit-gate shaping fonts, whose `aots` set has every
lookup type; `text-paragraph`'s other seed is a short text of every kind of segment. Until the first campaign `corpus/`
holds the first 16 commit-gate shaping fonts of at most 4,096 bytes in ordinal order of their corpus paths (`text-shaping`,
named by that path with `--` for `/`) and the first 16 test lines of `BidiCharacterTest.txt` as UTF-16 files
(`text-paragraph`, named by their line number).

## The AVIF targets

`avif-decode` reads a selector byte before the file: `selector % 3` picks the native format, a BGRA choice or the
top-left-quarter region, `(selector / 3) % 2` applies film grain, and `selector / 6` even decodes every frame, odd the
frame `(selector / 12) % FrameCount` alone. It decodes under D14's limits of the AVIF plan (1,048,576 pixels, 4 frames,
64 items, 1 MiB an item and in all, 64 MiB decompressed) and fails an input, outside the three expected exceptions,
when the decode's frame count, animation or pixel format differs from Identify's or a frame sink's protocol is broken.
Its seeds are the `conformance/avif-decode` cases and `seeds/fuzz-worst.avif`.

`av1-frame` feeds the AV1 decoder directly: a selector byte (`selector % 2` odd skips film grain, `(selector / 2) % 4`
is the operating point), then OBUs without their `obu_size` field, separated by `AV1|`. The target writes each OBU's
size from its record's length, so a mutation that changes a payload's length still reaches the frame decoder, and
decodes the stream as one temporal unit under `avif-decode`'s limits. Its `seeds/` hold every `conformance/av1-streams`
case of at most 16 KB in that form (the first eight temporal units, selector 0, the case's path under `cases/` with
`--` for `/`), so its campaign fetches no LFS object, and `fuzz-worst.av1`.

Each store's starting `corpus/` holds 16 inputs of at most 4,096 bytes in ordinal order of their names: `avif-decode`
cases that decode, behind selector 3 (`<case id>-s3`), and `av1-frame` seeds. The remarks of `AvifDecodeTarget.cs` and
`Av1FrameTarget.cs` record the peak inputs' measurements. `serving` serves an AVIF source under `avif-decode`'s limits.

## The HEIC targets

`heic-decode` reads the whole input as the file. A run identifies it, decodes it, decodes its top-left quarter, lists
its auxiliary images and decodes the first four of them, under D15's limits of the HEIC plan (1,048,576 pixels, 4,096
a side, 64 MiB decompressed). It fails an input, outside the three expected exceptions, when a sink's protocol is
broken or a call disagrees with Identify (size, format) or with the listing (an auxiliary image's size after its clean
aperture, its bit depth). Its seeds are the `conformance/heic` cases and `seeds/fuzz-worst.heic`; its starting
`corpus/` holds every `conformance/heic` case (all under 4 KiB) by id.

`hevc-stream` feeds the HEVC decoder directly: a selector byte, then NAL units each led by its length, as a HEIF sample
holds them. `selector % 3` is the length's size (4, 2 or 1 bytes); `(selector / 3) % 2` even decodes the units as one
picture, as an item's data is decoded, odd as up to four consecutive pictures through one decoder, a picture starting
at each slice segment with `first_slice_segment_in_pic_flag`. It decodes under `heic-decode`'s limits with no refund
in the run. Its `seeds/` hold every `conformance/hevc` case, malformed and unsupported ones included, in that form
behind selector 3 (named by the case's id), so its campaign fetches no LFS object, and `fuzz-worst.hevc`; its
`corpus/` holds the seeds of at most 4,096 bytes. The remarks of `HeicDecodeTarget.cs` and `HevcStreamTarget.cs`
record the peak inputs' measurements.

`heic-encode` takes a frame rather than a file: six bytes choose its size (1 to 256 a side), pixel format, bit depth,
search effort, both qualities and orientation, and the rest are its pixels, repeated. The run encodes the frame, holds
each of the encoder's requests to the HEIC row of `ServingEncoderTable`, and decodes the file: another size, format, bit
depth or orientation than the frame's, a warning or a refusal fails the input. Its `seeds/` are crops of
`conformance/avif-encode`'s pictures, so its campaign fetches no LFS object, and until the first campaign its `corpus/` holds
the same files.

## The JPEG XL targets

`jxl-decode` reads the whole input as the file, a bare codestream or the box container. A run identifies it, reads its
JPEG XL description, decodes every frame, decodes the first frame's extra channels and decodes the preview, under D17's
limits of the JPEG XL plan with four frames (1,048,576 pixels, 4 frames counting the frames not displayed, 64 MiB
decompressed; sixteen frames timed out a campaign). It fails an input, outside the three expected exceptions, when a
sink's protocol is broken or a call disagrees with Identify (size, frame count, format) or with the description (extra
channel count and size, whether a preview exists and its size). Its `seeds/` hold every `conformance/jpeg-xl` case by
id, so its campaign fetches no LFS object (that corpus keeps each case in a folder, which a seed directory does not
read), and `fuzz-worst.jxl`; its `corpus/` holds the first 16 cases of at most 4,096 bytes in ordinal order of their
ids.

`jxl-jbrd` reads the whole input as a container file and rebuilds its original JPEG from the `jbrd` box. A changed byte
of the box's Brotli part garbles all that follows, so the target also takes a test-only form: a top-level `jbrU` box
holds the bundle and then the Brotli part's content stored, which the target compresses into a `jbrd` box before the
run (`JxlJbrdTarget.Store` writes that form from a file). It fails an input when the rebuild's answer differs from the
description's `HasJpegReconstruction`, when it writes anything before throwing or when it returns false, or when the
JPEG it writes does not start with SOI. Its `seeds/` hold each `jbrd-*` case of `conformance/jpeg-xl` in both forms
(`<id>.jxl`, `<id>-jbrU.jxl`) and `fuzz-worst.jxl`; its `corpus/` holds the first 16 seeds of at most 4,096 bytes. The
remarks of `JxlDecodeTarget.cs` and `JxlJbrdTarget.cs` record the peak inputs' measurements. `serving` serves a JPEG XL
source under its own budgets (`seeds/jxl.jxl`).

`jxl-encode` encodes. An input that starts with the byte 0xFF is a JPEG, recompressed at an effort its length chooses:
it must come back byte for byte and the file must decode, or be refused with nothing written. Any other input is a
picture behind six bytes: its size (1 to 255 by 1 to 512), pixel format, frame count (up to three), effort, lossless
or a distance, and orientation; the rest are its pixels, repeated. A lossless file must decode to exactly the frames, a
lossy one to as many frames of the same size and format with the same alpha. Its `seeds/` hold the JPEGs of
`conformance/jpeg` and `conformance/jpeg-xl-encode` and fourteen small pictures, one at least of each of the encoder's
ten formats, so its campaign fetches no LFS object;
until the first campaign its `corpus/` holds the pictures and JPEGs of at most 4,096 bytes that cover each mode.

## The script target

`js-parse` reads the input as UTF-8 and parses it as a classic script under the default `ScriptLimits`, resolves its
scopes, then visits every node of the tree. An input whose first character is U+0001, U+0002 or U+0003 goes to a
`ScriptEngine` with small limits instead, as a regular expression that is made and run (its flags, a line break, its
pattern), a `JSON.parse` or a `Date.parse`. A malformed or over-deep script is returned as a `ScriptError`, so any
exception is a finding. `seeds/` holds a review page's script, templates and regular expressions, patterns and classes,
malformed input, parentheses nested past the cap, and one input for each of the other three parsers; `JsParseTargetTests` passes them and the peak inputs through the
oracle. `corpus/` starts with the seven seeds below the cap, which the replay theory runs on every push.

## The TIFF targets

`tiff-decode` reads the whole input as the file. A run identifies it, decodes its first four pages through
`DecodeFrames`, each into its own sink, and decodes page 0's top-left quarter, under `TiffDecodeTarget.Limits`:
4,194,304 pixels a page and 16,384 a side, 64 MiB decompressed and 16 MiB read in a call, 1 MiB of metadata and of
parsed directory entries. It fails an input, outside the three expected exceptions, when a sink's protocol is broken, a
page is left before its last row, more than four pages are delivered, or a call disagrees with Identify (page 0's size
and format, the page count). Its seeds are the `conformance/tiff` cases and `seeds/fuzz-worst.tif`, 400 overlapping
directories of 4,096 entries, which the parsed-entry total stops; its starting `corpus/` holds every `conformance/tiff`
case of at most 4 KiB by id.

`ccitt-fax` feeds the fax decoder directly: a selector byte, then compressed data. `selector % 4` is the coding
(Modified Huffman, Group 3 one-dimensional, Group 3 two-dimensional, Group 4); an odd `(selector / 4) % 2` splits the
data at its middle into two strips, the second begun with `Restart` as a page's next strip is; `selector / 8` picks the
line width from `CcittFaxTarget.Widths`. Each input is decoded twice, its lines following each other bit by bit and then
each beginning on a byte, as PDF's `EncodedByteAlign` lays them out. Lines are read until the data ends, or until a strip
holds 65,536 lines or 16,777,216 pixels. The decoder recovers from any damage, so every exception fails a run, and so
does a line that writes past its bytes or its width, a damaged line without a problem or a whole one with one, a line
past the end that is not zero samples, or an end of the block (`FinishBlock`) outside the strip. Its `seeds/` hold each decoded fax case of `conformance/tiff` stored in FillOrder 1, its first strip
or tile behind the selector of its coding and width, named by the case's id, and `fuzz-worst.ccitt`: Group 4 lines of
alternating pixels at 1,024 a line, one bit a change, to 1 MiB. Its `corpus/` holds the cases' seeds, so its campaign
fetches no LFS object. The remarks of `TiffDecodeTarget.cs` and `CcittFaxTarget.cs` record the peak inputs'
measurements, and `serving`'s seeds hold `tiff.tif`, the `pred2-u16-lzw` case.
## The Remote targets

A `remote-` target feeds one namespace of the Remote module what a server, a proxy, an agent or a file may send, on the
oracle's thread and without a socket. The names say which: `remote-ssh-keys-` is for `Darkraise.Remote.Ssh.Keys`, and guard
RG8 asks every namespace that parses for such a target. A run may end in a `RemoteException`, which is the module's
refusal. Any other exception is a finding, an `IOException` that is not one included, and so is each broken promise that
the remarks of the target's class name. `RemoteRun.cs` holds what they share: the ratios of the budgets, and the hook that
counts the module's buffers against them.

- `remote-connections-proxies`: a selector byte, a chunk byte, then what a proxy sends until its tunnel stands, and what the
  tunnel carries behind that. `selector % 3` is 0 for a SOCKS5 proxy that is offered a user name and a password, 1 for one
  that is offered no login, 2 for an HTTP proxy that answers a CONNECT. The chunk byte is the number of bytes handed over
  at a time, 0 for all at once. The bytes are read a second time as a route reads them, and both ways have to end alike.
- `remote-ssh-keys-public`: a selector byte, then what `selector % 3` says: the blob of a key, which then judges a signature
  of the right form; the line of a `.pub` file; or a signature blob over the data `fuzz` for the fixed key that
  `selector / 3 % 5` picks (Ed25519, P-256, P-384, P-521, RSA).
- `remote-ssh-keys-private`: a selector byte, then a private key file. `selector % 6` is 0 for a whole file as text. From 1
  to 5 the rest is what a PEM block holds, and the target writes the block around it: OpenSSH's own format, PKCS#8,
  encrypted PKCS#8, PKCS#1 or SEC 1. The passphrase is always `correct horse`, and the limits allow one round of bcrypt,
  1,000 iterations of PBKDF2, and Argon2 64 KiB of memory, 256 KiB of work and 4 lanes. A seed must ask for no more, but
  for the one that shows such a file refused.
- `remote-ssh-keys-putty`: a selector byte, then a private key file of PuTTY when the byte is even. When it is odd,
  the rest is the parts of one behind its MAC, which no change of a file gets past: the algorithm and the public half,
  each behind its length in four bytes, then the private half in the clear. The passphrase is always `fuzz`, and the
  limits allow Argon2 64 KiB of memory, 256 KiB of work and 4 lanes, so a seed must ask for no more.
- `remote-ssh-keys-certificate`: a selector byte, then what `selector % 4` says: the blob of a certificate that is
  read without its signature and then judged for a host that trusts its own authority; the same blob, read with its
  signature; the text of a `-cert.pub` file; or a signature blob over the data `fuzz` for the fixed security key that
  `selector / 4 % 2` picks (Ed25519, P-256).
- `remote-ssh-knownhosts-file`: a selector byte, then a `known_hosts` file with lines of at most 4,096 bytes. `selector % 4`
  picks the host (`host.example.org` on port 22, the same on port 2222, `other.example.org`, `2001:db8::1`), bit 4
  writes its name hashed, and bit 8 has each of the four show a fixed certificate over the key that a run adds. It
  counts for a host when a line names its authority and none revokes that or the key. A run adds a fixed Ed25519 key for
  the host, adds it again, and removes the host. It is a finding when a neighbour's keys, a revocation, an authority or
  which hosts are covered change, when another key of the type stays known, or when the second time changes the file.
- `remote-ssh-transport-packets`: two selector bytes, then what an SSH server sends. The second one, below 252, picks
  the key exchange method, `byte % 6` of those of the default policy. When the first is even, the rest is the server's stream from its first byte on, in the clear, read in
  pieces of `byte / 16` bytes (0: no limit). When it is odd, both sides have their first keys, and the rest is payloads,
  each behind its length in two bytes: bit 2 is a user who is logged in, bit 4 this side wanting new keys, bit 8 answers
  that leave after each payload. The keys of a run are random, on which no verdict depends. A second byte from 252 on
  chooses what only an old server sends. 252 and 253: the rest is packets in the clear, from the length in front to the
  padding, which the target encrypts with `aes256-ctr` and gives a MAC that holds, `hmac-sha1` for 252 and
  `hmac-sha2-256` for 253, before they are read in pieces of the same size as above. 254: the rest is one message 31
  whole, with the group that a server names. 255: it is one reply in a finite field, whole. Neither raises a number to a
  power.
- `remote-ssh-agent-messages`: two selector bytes, then the answers of an SSH agent, each behind its length in four bytes.
  When the first bit of the first is clear, the client asks for the agent's keys and then for signatures with them, else
  for signatures with a key of the target alone. When its second bit is set, the first message is the answer to the
  binding of the connection; an agent that breaks off there is connected to once more and says the same bytes again. The
  second is the most bytes that one read returns, 0 for no limit.
- `remote-ssh-authentication-messages`: a selector byte, then what an SSH server says during a login. `selector % 4` picks the
  client's methods: 0 a password that may be changed, 1 keyboard-interactive, 2 two Ed25519 keys (from seeds of 32 bytes
  0x01 and 32 bytes 0x02), 3 all of them. `selector / 4 % 2` is 1 for a client that shows banners. Each message stands
  behind two bytes: the lower 15 bits are its length, and the top bit says that the next message follows at once, before the
  client has said anything more.
- `remote-ssh-channels-messages`: a selector byte, then the steps of a connection with four channels. A step starts with two
  bytes. When they are not zero, they are the length of a server's message, which follows. When they are, one more byte says
  what the client does: `byte % 4` names the channel, and `byte / 4 % 8` is 0 to write, 1 to end the data, 2 to close, 3 and 4
  for a request with and without a reply, 5 and 6 to stop reading the data and the error output, 7 for a global request, and
  for a new channel where that one is closed. The bits of the selector: 1 a server that confirms each channel by itself, 2 a
  client that reads now and then, 4 a clock that moves, 8 a link that takes packets now and then.
- `remote-ssh-forwarding-requests`: a selector byte, then what others send to a forward. `selector % 6` is 0 for a
  program that asks for a connection in SOCKS5, 1 for the same a byte at a time, 2 for the fields of a forwarded TCP
  connection, 3 for those of a forwarded socket, 4 for the reply to a request for port 0, and 5 for the requests to a
  forwarded agent, each behind its length in four bytes.
- `remote-ssh-configuration-files`: files in the format of `ssh_config` with a NUL between them, and what they hold for
  the host `web`. The first is the user's and the second the system's; then come `a`, `b`, `d/web` and `d/.c` in the
  user's `.ssh` and `a` beside the system's, which an `Include` can find. What stands behind these seven is the name
  that DNS gives to every host that does not start with an `x`. Parts at the end may be left out. One pass reads up to
  16 KiB in lines of up to 2 KiB, 32 files, and `Include`s four deep. The environment (`PATHS`, `HOSTS`, `EMPTY`) and
  the addresses of the machine are tables of the target. The files are read twice and have to say the same both times.
- `remote-sftp-replies`: two selector bytes, then what an SFTP server sends, message behind message with their lengths.
  The first byte is the most bytes that arrive at a time, 0 for no limit. When the second is even, the client opens its
  session: the server's `VERSION` comes first, and behind it the answer about its limits, which has the id 1. When it is
  odd, ten requests with the ids 1 to 10 are open: `OPEN`, `READ`, `READDIR`, `REALPATH`, `STAT`, `REMOVE`, one for a
  volume, one for the names of two users and a group, and an `OPEN` and a `READ` that nobody waits for any more. A
  message has at most 34,000 bytes. Each answer is read as the client reads it, and each name in it goes through the
  rules for local names of Windows and of Unix.
- `remote-telnet-stream`: a selector byte, then what a Telnet server sends, at most 64 KiB. The bits of the selector: 1
  a session that begins with its offers, 2 `BINARY` among them, 4 variables that a server may ask for; its four high
  bits are the length of a cut less one. One session reads the bytes in blocks of 4 KiB, a second one reads each block
  in cuts, and both have to come to the same text, answers and mode. The answers have to be whole commands, at most two
  for each `IAC`. The text of a block is also sent through two more sessions, once as text and once in binary, and has
  to arrive as it was. A sub-negotiation may have 256 bytes, so that many inputs pass that limit.

Each store has the layout above. `seeds/` holds a valid input for each path, message and key type and one for each refusal,
named by its SHA-1; the keys in them were made for this purpose and open nothing. Until the first campaign `corpus/` is a
copy of `seeds/`. `RemoteFuzzTargetTests` passes the seeds of every target through the oracle, and the dearest inputs found by
measurement, which it builds itself.

## The Net targets

A `net-` target feeds one parser of `src/Darkraise/Net` what the other side of a connection sends, on the oracle's thread
and without a socket. Its input starts with two selector bytes: the first picks the mode, and the second is the most bytes
that one read returns, 0 for no limit. The rest is read twice, whole and in such pieces, and it is a finding when the two
readings differ or end differently. A run may end in an `InvalidDataException`, which is the parsers' refusal; any other
exception is a finding, and so is each broken promise that the remarks of the target's class name. The module takes nothing
from the pools that the oracle counts, so the heap ceiling is the one budget.

- `net-sse`: `SseReader`. An odd first byte bounds a line to 1 KiB, and with it the data of one event to 8 KiB; an even one
  leaves the default of 1 MiB, which no input exceeds.
- `net-jsonrpc`: the framing of JSON-RPC messages and the reading of each, but not the connection, which has threads of its
  own. An even first byte frames the messages as lines, an odd one with `Content-Length` headers. A message holds at most
  64 KiB, and an input of more than 80 KiB is not run.

These stores have no `seeds/`: the first inputs, written by hand and named by their SHA-1, stand in `corpus/`, so that every
push replays them and no workflow has to name them. `NetFuzzTargetTests` passes each corpus through the oracle, and the
dearest inputs, which it builds itself.

## The chat target

`llm-stream` feeds the clients of `src/Darkraise/Llm` what a provider of chat models answers, through a handler without a
socket. Its input starts with two selector bytes. The first one, modulo 5, picks the provider: 0 Anthropic, 1 OpenAI, 2 a
compatible server, 3 Gemini, 4 Ollama; divided by 5 and then modulo 3 it picks the answer: 0 a stream, 1 one whole JSON
value, 2 the body of an error with the status 400. The second byte is the most bytes that one read returns, 0 for no limit.
The rest is read twice, whole and in such pieces, through the client's own path from the reader of the stream to the
response. It is a finding when the two readings differ, when a reading does not end with its response, and when a stream
became an answer without the end mark of its provider, which the target looks for in the events by itself. A whole answer
is not held to that: some compatible servers leave its `finish_reason` out. A client puts each failure into its response,
so any exception is a finding, `InvalidDataException` too. The heap ceiling is the one budget.

`seeds/` holds a stream, a whole answer and an error of each provider, taken from the fixtures of the clients' tests
(`LlmStreamTarget.Seeds`). `LlmStreamTargetTests` compares the two, passes the seeds through the oracle, whole and damaged,
and does the same with the dearest inputs, which it builds itself. Until the first campaign `corpus/` is a copy of `seeds/`.

## The inference targets

Two targets read what `src/Darkraise/Inference` gets from outside. The first byte picks the reader, and zero bytes stand
between the parts of an input, so that a changed length moves none of them. A reader that came later has one byte, its own number; every
other byte is taken modulo the number of the first readers, 12 and 9, so that the stored inputs keep their meaning.

`inference-files` (13 readers) takes a file with the weights of a model: 0 CTranslate2, 1 PyTorch, 2 GGUF, 3 safetensors, 4
safetensors behind an index, 5 ONNX, 6 a binary file of n-grams, with which a sentence is scored. 7 to 11 are a whole folder
with a file of each of the first forms: its six small files (`config.json`, `generation_config.json`,
`tokenizer_config.json`, `gector-meta.json`, `language-rules.json` and `verb-form-vocab.txt`, an empty one is not there),
then the weights. 12 is the folder of a model that makes vectors: `config.json`, `modules.json`,
`1_Pooling/config.json`, `2_Dense/config.json`, `config_sentence_transformers.json` and `sentence_bert_config.json`, then the weights in
safetensors, which the dense layer gets too. Every weight is read to its last byte, and of a folder also what the engine makes of it: the settings, the
first and last row of everything that the network needs, the chat template and the rules of a grammar model. No network runs.

`inference-text` (14 readers) takes a text and the file that reads it: 0 SentencePiece, 1 `tokenizer.json`, 2 `vocab.json`
with `merges.txt` and `tokenizer_config.json`, 3 `vocab.txt`, 4 a chat template with a message, 5 a JSON schema with the
choices of a model that is held to it, 6 an ARPA file with a sentence; then 7, an XHTML document, and 8, a game text with
what a model writes for it, through the whole path of a translation but the network; 9, a conversation with tools, as JSON, and the
template that writes it; 10 to 13, the schema of a tool with the choices of a model that is held to its calls, in each of the four forms of
calls. In a text U+E001 and U+E002 stand for
the halves of a surrogate pair.

Beside a wrong exception these are findings: a token outside of its text or vocabulary; a token that steers the model, out of
a caller's text that spells it; text of a message in a range that the template is said to have written; an answer under a
schema that cannot go on, is no JSON, or has a byte that the mask bans; a call that names
no tool of the request, whose arguments are no object, or, for a strict tool in JSON, do not fit its schema; an XHTML document that changes without an edit, or by
an edit in another passage; a translation without a tag or value of its text.

The test helpers write `seeds/` (`InferenceFilesTarget.Seeds`, `InferenceTextTarget.Seeds`), and no published model or text
is in them. `InferenceFuzzTargetTests` compares the two and passes each seed through the oracle, whole and damaged.

## The figure target

`figure-read` takes the whole input as a parts file (`src/Darkraise/Models/README.md`, "Building a figure"). It reads
the input as a set of reference pictures, measures it and checks that the set's own text is taken and reads back with
the same hash; then it reads it as a figure, builds it, paints it, gives it its bones and its walk, writes it as a
GLB, looks for faults of the mesh and of the walk and for places where a part comes through another (sides of 256
pixels), and compares outlines and colours with its pictures. A
`FileFormatException` ends its step only, but for a set's own text, which no one may refuse; any other exception is a
finding. Every picture the file names is one of 48 by 64 pixels that the target makes itself: a dark box on a grey
ground, over which each seven bytes after a zero byte in the input paint a rectangle (left, top, width, height, red,
green, blue), so that mutations reach the cut-out without a compressed picture in their way. A name that ends in
`.json` opens a small file of views. It reads at most 16 KiB under small limits (`FigureReadTarget.Limits`: 2,500
points a part, 4,000 in all, 32,768 cells of a melt, a sheet of 512 texels a side), because a file may stack changes
by the hundred and each goes over every point: at 1 MiB and 10,000 points a run took 19 s. It draws no comparison for
a viewer who looks past 256 dots from the picture, because the image grows with the way there.

`seeds/` holds a whole small figure, one file for each shape, modifier and layer of paint, one with bones and one that
walks, pins through a body, views in the file, beside it and alone, a painted picture, a misspelt key, a melt past its limit and the
costliest inputs found (`peak-*`); all figures in them are made up. Until the first campaign `corpus/` holds a copy of
`seeds/`, so the replay theory has rows for the target.

## The mesh target

`polygon-mesh-read` takes the whole input as a mesh file (`src/Darkraise/Models/README.md`, "Working on a mesh of any
faces"). It reads it, writes it and reads that back, which has to give the same bytes; then it does its steps, holds each
result against the limits (4,000 points and corners, 36 bones, 10 steps, 6 poses, 32 rays, 2 kept meshes, 20,000 cubes for the inside of a figure,
pictures of 64 texels, 4 views, 3 clips of 120 frames, 6 moments) and
its numbers, bones, weights and clips against what they may be, measures it, poses it for its views and moments, makes a `Model` of it, opens that again and writes the mesh as FBX, which
`FbxReader` has to read with as many nodes. A mesh file that names a `model`, or a step that takes a clip from a file, is refused: the input has no folder; so the first
clip of the mesh is put on it once more, as it is and as if it were another figure's. A `FileFormatException` of the reader or of a
step ends the run; any other exception is a finding. `seeds/` holds made-up meshes: every step in more than one order, three faces
on an edge, faces turned against each other or without area, fans that share one point, numbers at the edge of what is
allowed, a finished thing made lighter with its look baked, one of three in a row cut out, a torn body with a fin and a hole, an
open sheet, a soup of crumbs, a doll that is given bones, weights and fingers from marks, posed, creased and reduced, a
signal whose bones are dropped, merged and renamed, a skirt that gets backs, a doll with a walk and a fall typed, put on the ground and checked, the signal with two clips given frame by frame, one with a frame too few,
bones that hang on themselves, a wedge whose numbers are names, sums and a draw, a misspelt step, a model named, meshes past a limit and the costliest found (`peak-*`). Until the first campaign `corpus/`
holds a copy of `seeds/`.

## The JBIG2 target

`jbig2-decode` reads an input that begins with the file signature as a file: it identifies it, decodes its first four
pages through `DecodeFrames`, each into its own sink, and decodes the middle of page 0. Any other input is one image of a
PDF, which has no header: two bytes with the length of the shared segments (highest first), those segments, and the
image's own; a length past the input ends the run. Every bitmap has at most 4,194,304 pixels and 16,384 a side, and each
page 67,108,864 units of work. Outside the three expected exceptions a run fails an input when a sink's protocol is broken, a page
is left before its last row, more than four pages are delivered, a call disagrees with Identify, or an embedded page has
another size than the one announced or bits past its width. Its seeds are the `conformance/jbig2` cases and its store's
`seeds/`: the corpus's thirteen embedded images in this form, and `fuzz-worst.jb2`, whose four pages each spend that work on
regions with a moved adaptive pixel. Its starting `corpus/` holds every row of `conformance/jbig2` of at most 4 KiB by id.
The remarks of `Jbig2DecodeTarget.cs` record the peak input's measurements.

## The raw targets

`raw-dng` reads the whole input as the file; one that is no DNG ends the run. A run reads the camera's colours and the
picture's size, draws a preview through `RawDecoder.DecodePreview` and decodes the picture on one thread, so that the
meters see all of it, under `RawDngTarget.Limits`: 1,048,576 pixels and 8,192 a side, 32 MiB held at a time, 4 MiB read in a
call and 1 MiB of tags and opcode lists. It fails an input, outside the expected exceptions, when the picture has another
size or other colours than the reader stated or ends before its last row, or a preview breaks the sink's protocol. Its
seeds are the `conformance/raw-dng` cases and its store's `seeds/`: a small file of each layout, and `fuzz-worst.dng`, an
X-Trans mosaic with as many corrections as its lists may hold. Its starting `corpus/` holds the cases of at most 8 KiB.

`raw-lossless-jpeg` feeds the lossless JPEG reader of the raw formats directly: a selector byte, then the stream. The
selector's lowest bit gives a difference of category 16 its own 16 bits, as DNG 1.0 files have it, and the next one lends
the reader its buffers, as tiles do. A run fails when a shape contradicts itself or passes the samples the caller can use,
or when a second reading gives other samples or another end. Its `seeds/` hold the streams of the corpus's `ljpeg-*` cases
and `fuzz-worst.ljpeg`, four million samples of one bit; its `corpus/` holds the streams too, so its campaign fetches no LFS
object. The remarks of `RawDngTarget.cs` and `RawLosslessJpegTarget.cs` record the peak inputs' measurements.

The makers' files have nine targets, one for each family of compressions: `raw-canon` (CR2, CRW), `raw-crx` (CR3),
`raw-nikon-sony`, `raw-fujifilm`, `raw-compact` (Panasonic, Olympus, Pentax, Samsung), `raw-medium` (Phase One, Hasselblad),
`raw-vc5` (GPR), `raw-legacy` (Kodak, Leaf, Minolta, Epson) and `raw-x3f` (Sigma). An input is a file, or a kept file:
`KEPT`, the length of a camera's file, the number of its ranges in 16 bits, each range's offset and length, all
little-endian, and the ranges' bytes; every other byte of the camera's file is zero, so a change falls on a byte that is
read. A file of another family ends the run. A run reads the colours and the size from the headers and looks for previews,
reads the frame on one thread and makes it linear; a frame of at most 1,048,576 samples goes through the whole pipeline. It
fails an input, outside the expected exceptions, when the lit part is not in the frame, a preview is not in the file, a
level is no number, or the frame has another size or other colours than its headers stated. The seeds are the cuts of
`conformance/raw-vendor-*`, which `tools/fuzz/raw_vendor_seeds.py` packs into this form in the job; the stores hold no
seeds. Until the first campaign each `corpus/` holds the first 4,096 bytes of its first four seeds in ordinal order of their
names, camera headers whose samples are cut off. `RawVendorTargetsTests` runs every cut through its target on each push. The
remarks of `RawVendorTargets.cs` record the peak inputs' measurements.

## The JPEG 2000 target

`jpeg2000-decode` reads the whole input as a JP2 file or a bare codestream. A run identifies it, decodes it, decodes a
region of its middle, and decodes its components halved once with the palette not applied
(`Jpeg2000Decoder.DecodeComponents`), under `Jpeg2000DecodeTarget.Limits`: 1,048,576 pixels and 16,384 a side, 32 MiB
held and 1 MiB of metadata. It fails an input, outside the three expected exceptions, when a sink's protocol is broken, a
decode is left before its last row, a call disagrees with Identify (size, format, orientation) or a component does not
have the samples of its size. Its seeds are the `conformance/jpeg2000` cases; its starting `corpus/` holds every one of at
most 1 KiB by id. The remarks of `Jpeg2000DecodeTarget.cs` record the peak input's measurement, and `serving`'s seeds
hold `jpeg2000.jp2`, the `jp2-rgb` case.

## The document format targets

`psd-read`, `dfp-read` and `dcp-read` read the whole input as a PSD, a `.dfp` container or a camera profile; an input
past 1 MiB returns at once. The first two run under one megapixel of canvas, 64 layers and 64 MiB decoded
(`FormatReadLimits`). `psd-read` decodes the composite to tiles and to rows, which must agree on whether the file has
one, and imports the layers; `dfp-read` opens the document in an engine of its own, on the CPU, and closes it. Either
fails an input when a tile stays in the store. `dcp-read` runs under the reader's own caps. Each `seeds/` is written by
`FormatReadTargetTests` (`DARKRAISE_WRITE_FUZZ_SEEDS=1`); a file named `bad-` is one the reader refuses, and until the
first campaign `corpus/` holds a copy of `seeds/`. The same tests hold the slowest inputs the limits admit to the replay
deadline.

## Running a campaign

```bash
gh workflow run ci.yml --ref <branch> -f fuzz=png-decode -f fuzz_minutes=60
```

`fuzz_minutes` is an integer in 1-300. The dispatch runs the `fuzz` job alone: it refuses `windows`, `macos`,
`corpus`, `references` and `bench`. The job takes these steps:

1. Link `-fsanitize=fuzzer`. A host without the libFuzzer runtime installed gets a rootless copy of
   `libclang-rt-<N>-dev`, and the job prints a warning naming the package.
2. Fetch the seed cases from LFS: the PngSuite cases for `png-decode`, the `conformance/jpeg` cases for `jpeg-decode`,
   the `conformance/gif` cases for `gif-decode`, the `conformance/webp` cases for `webp-decode`, the
   `conformance/<format>` cases for `bmp-decode`, `ico-decode`, `tga-decode`, `pnm-decode` and `qoi-decode`, the
   `conformance/icc` profiles and malformed list for `icc-profile`, the `conformance/dds` cases for `dds-decode`,
   the `conformance/vorbis` cases for `vorbis-decode`, the small `conformance/fonts` cases for the three font
   targets (see above), the `conformance/avif-decode` cases for `avif-decode`, the `conformance/heic` cases for
   `heic-decode`, the `conformance/tiff` cases for `tiff-decode`, the `conformance/jpeg2000` cases for
   `jpeg2000-decode`, the `conformance/jbig2` cases for `jbig2-decode`, the `conformance/raw-dng` cases for `raw-dng` and
   the `conformance/raw-vendor-*` parts of a maker's raw target; no
   other target is seeded from a conformance corpus (`avif-encode`, `av1-frame`, `heic-encode`, `hevc-stream`, `jxl-decode`,
   `jxl-encode`, `jxl-jbrd`, `ccitt-fax`, `raw-lossless-jpeg` and `serving` start from their stores' `seeds/` alone).
   `png-decode` also starts from its store's `seeds/` (the animated `conformance/png-apng` cases and the `fuzz-worst`
   APNG, copied so the campaign fetches no more LFS objects), `gif-decode` from its own (the slowest animations its
   limits admit), `webp-decode` from its own (a copy of every `conformance/webp` case and the `fuzz-worst` animation),
   each of the five simple-format targets, `icc-profile`, the font targets, the AVIF targets, the HEIC targets,
   `tiff-decode`, `jbig2-decode`, `jpeg2000-decode` and `raw-dng` from its own (see above), and `dds-decode` from its own
   (the largest BC7 decode, a BC6H texture and the longest sub-image walks its 16-frame limit admits, written by
   `tools/conformance/dds_generate.py --seeds`). `gltf-read` starts from its store's `seeds/` alone (the glTF and GLB
   fixtures), and `obj-read` from its own (the OBJ fixture). `vorbis-decode` also starts from its store's `seeds/`
   (the Ogg fixture), and `wav-decode` from its own alone (the WAV fixture and one short file per sample format:
   unsigned 8-bit, 24-bit with a `LIST` chunk, 32-bit float in the extensible header with six channels, 64-bit float
   with a `fact` chunk, A-law and µ-law). `fbx-read` starts from its store's `seeds/` alone (the FBX fixture, the
   `pivots`, `wide-compressed` and `animation` files of `conformance/fbx/generated`, and its embedded-texture and
   skinned Blender scenes), and `figure-read` and `polygon-mesh-read` from their own. `svg-read` starts from its store's `seeds/` alone (the SVG fixture and a document sized in
   units, by a `viewBox` alone and without the SVG namespace), and `unity-meta` from its own (the texts of a sprite
   sheet's and a model's `.meta` files and of a `.mat` file, named `.yaml` since the repository ignores `*.meta`).
   Every other target starts from its store's `seeds/` when it has one.
   `run.py` writes each seed of the six selector targets (`png-decode`, `gif-decode`, `dds-decode`, `webp-decode`,
   `ico-decode`, `avif-decode`) three times, behind selector bytes 3, 4 and 5; every other target's seeds are written unchanged.
3. Install SharpFuzz 2.3.0 and publish `darkraise-fuzz`.
4. Run `run.py`, which builds the driver, instruments `Darkraise.dll`, fuzzes, classifies, writes the report and
   minimises the corpus.
5. Upload artifact `fuzz-<target>-<attempt>` (`fuzz-report.json`, `corpus/`, `findings/`, `libfuzzer.log`; kept 90 days).

A last step fails the job if any `darkraise-fuzz` process of the job is still running.

**Cost:** a campaign holds one hosted runner for its whole length, up to 300 minutes plus about 10 minutes of
setup; GitHub ends a hosted job at 6 hours. A second campaign never cancels a running one.

Exit codes of `run.py` (and so the job): 0 no finding; 1 at least one finding, which turns the run red by design;
2 a harness error, a failed merge or a cancellation.

## Taking a campaign back

```bash
gh run download <run id> -n fuzz-<target>-<attempt> -D /tmp/fuzz-<target>
python3 tools/fuzz/run.py take /tmp/fuzz-<target> [--repros]
```

`take` appends the report's ledger line to `fuzz/<target>/campaigns.jsonl`. It refuses a cancelled report, a
self-test target, a report without a ledger line (naming its `harnessError` when it has one), a `runAttempt` that is
not a positive integer, and a run id and attempt already in the file (a line without `runAttempt` counts as attempt
1). It also refuses, before writing
anything, a report whose target is not a target id, a finding whose kind is not a verdict kind or whose file is not in
the artifact's `findings/`, and a `corpus/` entry that is a symlink or not a plain file. With `--repros` it copies each
finding to `repros/<kind>-<sha256 first 12>`. It replaces `corpus/` with the artifact's minimised `corpus/` when
that is at most 8 MiB, and otherwise says so and leaves the store's corpus unchanged. Commit the result. A repro
belongs in the same commit as the decoder fix it proves.

## Inputs an antivirus deletes

Fuzzing makes files with the shape of published exploits, and antivirus software deletes such a file from the working tree
each time Git restores it. The files hold no code: libFuzzer made them by changing bytes of real pictures. No asset may
have one of these shapes:

- **MS04-028**, a JPEG whose marker segments, read from the start and over up to 16 stray bytes before a marker, reach a
  comment, APP1, APP2 or APP13 of declared length 0 or 1. ESET reports it as `Win32/Exploit.MS04-028 trojan`.
- **CVE-2017-11226**, a JPEG 2000 file whose SIZ segment has a tile width of 2^31 or more, or an origin at or past the
  image's end. ClamAV reports it as `BC.Img.Exploit.CVE_2017_11226`.

`antivirus_flags` in `run.py` knows both: `run.py take` leaves such units and repros out and names them, and
`tools/tests/test_fuzz_run.py` fails when one is committed. A test that needs the bytes builds them in code, as
`JpegMarkerReaderTests.A_segment_length_below_2_skips_nothing` and
`CodestreamReaderTests.Tiles_wider_than_an_int_cover_the_picture_once` do.

After a take, and after a new corpus, scan the assets before the push, because a campaign can find a shape not named here.
With ClamAV's signatures in `<db>` (`docker run --rm -v <db>:/var/lib/clamav --entrypoint freshclam
clamav/clamav:stable_base`):

```
docker run --rm --network none --memory 2600m -v <db>:/var/lib/clamav:ro -v "$PWD/tests/assets:/scan:ro" \
  --entrypoint clamscan clamav/clamav:stable_base -r -i --stdout --alert-broken-media=yes /scan | grep Exploit
```

Lines with `Broken.Media` are damaged pictures, as fuzz inputs are. For an `Exploit` line, delete the file and add its
shape to `antivirus_flags` and to the list above. Without `--alert-broken-media=yes` ClamAV misses MS04-028.

Removed from `jpeg-decode`: `b6d2554ba060a9beebac12e585b1e5b3666879b4` on 2026-12-14, and 20 more on 2026-12-25, of which
ESET had deleted `b357b90351aa6607ee689a72e3aab7d3f54b6bea` and `ded426676cded9dc72e29d2c0d549455aa2d2017`.

## Triaging an `unconfirmed` finding

libFuzzer saved a `crash-`, `timeout-` or `oom-` input, but the uninstrumented replay passed. The report carries the
libFuzzer log's last exception or timeout line as the message, and the job fails as for any finding. A `deadly signal`
in the log is no native crash by itself: the driver traps on every finding the managed side reports, and the exception
stands above it. An `OutOfMemoryException` there comes from the campaign's 1 GiB heap limit, which `replay`
does not reproduce alone, because it takes many inputs to fill the heap: look at the sizes the input's header declares.
To triage it:

1. Run `darkraise-fuzz replay <target> <file>` again, locally or in a dispatch. A verdict other than `pass` is an
   ordinary finding.
2. If it still passes, dispatch a short campaign seeded with that file alone, to see whether the instrumented
   process reproduces it. A fault that appears only under instrumentation or memory pressure usually points at
   state across inputs, such as a pooled buffer or a static.

A `slow-unit-` input whose replay passes is listed in the report's `slowUnits` and is not a finding.

## Process-fatal repros

A stack overflow, an `Environment.FailFast` or a fault in unsafe code ends the process. No `catch` can turn it into a
verdict. In a campaign, `run.py` classifies it from the replay's exit status. In the per-push `FuzzReplayTests`, a
committed repro of that kind that regresses ends the whole test process instead of failing its one row. The run
then shows the test host crashing, not a failed theory row.

## Ledger and R3

Each `campaigns.jsonl` line has these fields:

- `runId`, `runAttempt` (GitHub's run attempt; null for a local run, and counted as 1 when absent), `commit`,
  `codeHash` (SHA-256 of the target's `SourcePaths` object ids at the commit) and `startedAt`.
- `seconds` (monotonic wall time from libFuzzer's `INITED` to its exit), `workers` (1) and `cpuSeconds`
  (`seconds * workers`).
- `execs`, `featuresFinal` and `findings` (count, `unconfirmed` included). In a line with findings, `execs` and
  `featuresFinal` may be null: a crash can end libFuzzer before it prints a `Done` or `ft:` line.
- `host` (CPU model only; no hostname is committed).
- `sourcePaths` (the target's `SourcePaths` from `darkraise-fuzz list`, in order, that `codeHash` was taken over).

A campaign gets no ledger line when its target is a self-test, when it was cancelled, when a harness error stopped
it before the campaign ended, or when its target's source paths had uncommitted changes. A campaign with a finding otherwise always gets
one. A campaign with no finding also needs libFuzzer's `Done` line, `execs` above 0 and a `featuresFinal` above 0;
without them the instrumented code fed libFuzzer nothing, and `run.py` says `no coverage feedback`.

A harness error still writes the report, with the error in `harnessError` and the findings classified before it. Act
on such a report when it has findings: re-run the job, whose new attempt is its own campaign and can be taken with
`--repros`, or fix the finding from the artifact's `findings/`. Gate 4 does not see those findings, because the report
has no ledger line.

Features that did not grow past those at `INITED` do not withhold the line, since the corpus may already reach every
feature. Such a finding-free campaign prints `::warning::run.py: no new coverage (ft <n>)` to stderr and the job
summary. Instrumentation that never happened is caught earlier: `run.py` exits 2 when `sharpfuzz` leaves
`Darkraise.dll` byte-identical, and `Darkraise.Fuzzing.csproj` pins `PublishTrimmed` and `PublishReadyToRun` to
`false` (a tool test fails if either line goes), because precompiled code would run instead of the instrumented IL.

**R3's sum:** the fuzzing a target's current code has had is the sum of `cpuSeconds` over lines with `findings` 0
whose `codeHash` equals the current one. Any change to a source path starts the sum again from zero.
`tools/gates/fuzz_floor.py` (gate 4 in `docs/dforge/gates.md`) recomputes each line's hash over its own
`sourcePaths` at HEAD and passes a target only when no such line has a finding and their `cpuSeconds` reach 3600.
