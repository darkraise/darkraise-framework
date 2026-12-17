# Font parsing — design and plan

**Written 2026-12-15.** M3 epic #1 of the portable media stack (`docs/dforge/registers/2026-11-24-m3-fonts-vector.md`
row 1), requirement R35 of `docs/dforge/specs/2026-11-24-portable-media-stack-design.md`. Waits for nothing (wave 1).
**Process:** architectural — a new subsystem whose interfaces Glyph rasterization, Shaping and layout, the portable text
backend, subsetting and the PDF epics depend on.
**Asked:** 1. TrueType 2. OpenType/CFF and CFF2 3. Type1 (PFA/PFB) 4. WOFF and WOFF2 5. collections 6. variable
fonts (R35) 7. the programme's rules for every parser: untrusted input (R2), a fuzz target (R3), fidelity against a
reference (R5), origin notices (R6), documentation (R7), NativeAOT (R58), under the owner's 2026-12-14 rescope
(port-and-vector tests, fuzz campaigns batched, one review per milestone)
**Panel:** requirements, design, feasibility, verification, risk (`dforge:judge-fable`); judge `dforge:judge-opus`;
52 confirmed and fixed (re-checked by the judge), 15 refuted (14 duplicates)
**Approved:** 2026-12-15 by the owner, with decisions 1-4 as recommended

## What reading the code found

- **No font parser exists in core.** Text renders only on Windows: `src/Darkraise.Win32UI/Imaging` (DirectWrite)
  implements the engine's seams `ITextBackend` and `IFontCatalog` (`src/Darkraise/Imaging/Text`); off Windows the
  engine has only `FakeTextBackend`. Win32UI's own text goes through `Graphics/Direct2D/FontRegistry.cs`.
- **Namespace.** The architecture spec (`2026-11-24-codec-architecture-design.md` §3.1) confirms `Darkraise.Text` for
  "fonts, shaping, layout", but `src/Darkraise/Text` already holds INI, HTML, structured text and matching.
- **Reusable:** `Darkraise.IO` (`IByteSource`, `ByteSource.FromFile`, bit readers, `AllocationHook`, through which a
  parser reports each input-sized buffer before allocating it); the BCL's `ZLibStream` and Brotli (both already in core
  and NativeAOT-published: `JxlContainer.cs` uses `BrotliStream` and notes it reports bad data as
  `InvalidOperationException`, `ContainerScan.cs` uses `ZLibStream`); the R2 failure types in
  `src/Darkraise/Imaging/FileFormatException.cs` (`MalformedFileException`, `UnsupportedFormatException`,
  `ImageLimitExceededException`, which `IccProfileTarget` already accepts for a non-codec parser); the fuzz targets in
  `tests/Darkraise.Imaging.Testing/Fuzzing` (`FuzzTargets.All`, `FuzzOracle`, seeds in git storage capped at 8 MiB,
  per-target seed lines in `ci.yml`); `ContainerLimits`' running allocation budget; the NativeAOT check app, whose
  checks read no repository file and whose count is pinned in four workflow lines; README sample tests
  (`ReadmeMetadataTests`); `PortedFileHeaderTests` (five-line origin header; it requires a header only on the files
  in its `Ported` table).
- **Constraints found:**
  - `SliceGuardTests` forbids any file under `tests/Darkraise.Tests/Text` (those tests moved to `Darkraise.Core.Tests`),
    and `Darkraise.Core.Tests`' CI steps set no `DARKRAISE_CONFORMANCE_GATES`, so corpus tests belong in
    `Darkraise.Tests` under another folder.
  - `ModuleGuard.Folders` counts every folder with `.cs` files under a CS1591-error `.editorconfig` as a module that
    needs an AOT check.
  - Gate 3 reads only `manifest.json` conformance directories; `metadata`, `icc` and `resample` use `cases.json` and
    are not read, and a fonts directory must do the same.
  - `tools/test.sh` with a filter text skips its LFS check, and with `DARKRAISE_CONFORMANCE_GATES` unset a row whose
    file is an LFS pointer is skipped.
  - The fuzz oracle allows 20 s per run (10 s on replay) on inputs up to 1 MiB and counts input-sized requests only
    through `CodecBuffers` and `DatabaseBuffers`.
  - Gate 13 (scene budgets) applies, because the change is under `src/Darkraise/` outside `Imaging/` and `Data/`.
  - fontTools (the reference) and brotli are not installed on the dev host.
- **What the later epics need from this one** (programme spec §6, §8): R36 needs TrueType points, flags, contour ends
  and instructions, `cvar` and the hinting tables, and colour tables; R37 needs the character map, layout tables as
  bytes and the instance's normalized coordinates; R38 needs names and style fields read cheaply from many files;
  R39 needs `glyf`/`loca` and the CFF INDEX, charstring and subroutine structures; R43 and R44 need bare CFF
  (`FontFile3`), Type1 as PDF embeds it (cleartext then eexec, no PFB markers), every cmap subtable by platform and
  encoding (PDF 32000-1 §9.6.6.4 picks `(3,1)`, `(1,0)` or `(3,0)` with the `0xF000` offset), CID-keyed CFF with its
  per-FD matrices, `FontMatrix`, `FontBBox`, glyph names and built-in encodings.

## Design decisions

- **D1 Module.** `Darkraise.Text.Fonts` in `src/Darkraise/Text/Fonts`, with internal sub-namespaces and folders `Sfnt`
  (directory, collections, required, metric and name tables, `cmap`, `post`, `VORG`), `TrueType` (`glyf`, `loca`),
  `Cff` (CFF, CFF2, Type 2 charstrings), `Type1`, `Woff` and `Variations` (`fvar`, `avar`, the tuple variation store
  shared by `gvar` and, later, `cvar`, the item variation store, `HVAR`, `VVAR`, `MVAR`). It references only the BCL,
  `Darkraise.IO` and the types of `src/Darkraise/Imaging/FileFormatException.cs`; a guard test fails on any other
  `Darkraise.*` reference. Tests live in `tests/Darkraise.Tests/Fonts` (namespace `Darkraise.Tests.Fonts`), beside the
  conformance and fuzz infrastructure, and run in the CI shards that set `DARKRAISE_CONFORMANCE_GATES=commit`.
- **D2 Scope boundary.** This epic parses what every consumer needs: containers, the required tables, metrics, names,
  every character map, glyph names and outlines, all under variations. Tables one consumer owns are handed out as
  bytes through the public `FontFace.TryGetTable(tag)`: hinting and colour tables to R36, layout tables to R37.
- **D3 Loading.** `FontFile.Load(ReadOnlyMemory<byte> data, FontLoadOptions? options = null, CancellationToken
  cancellationToken = default)` copies the input into a buffer the font owns, so a caller may reuse or pool its memory;
  `FontFile.ReadAsync(Stream, FontLoadOptions?, CancellationToken)` reads up to the size cap into an owned buffer
  without the copy. WOFF and WOFF2 keep only the rebuilt sfnt. Load parses every table except per-glyph data (glyph
  programs are decoded per call) and records warnings then, so a loaded face is immutable, holds no lazy state and
  needs no locking; Load checks its token per table, per 1,024 entries of any per-glyph loop (Type1 widths, WOFF2
  transforms, `post` names) and per collection face. For cheap enumeration, `FontFile.ReadInfoAsync(IByteSource
  source, FontLoadOptions?, CancellationToken)` reads only the directory, `head`, `name`, `OS/2` and `fvar` of each face
  (for WOFF2, the Brotli stream up to those tables) and returns `FontInfo` (format, names, style, axes); R38 uses it.
  Format sniffing: sfnt (`00010000`, `true`, `OTTO`), `ttcf`, `wOFF`, `wOF2`, PFB (`80 01`), PFA (`%!PS-AdobeFont`,
  `%!FontType1`). Bare CFF loads only with `FontLoadOptions.Format = FontFormat.Cff`. The Type1 reader finds the eexec
  boundary itself, so PFA, PFB and a PDF `FontFile` stream load without `Length1`/`Length2`.
- **D4 Object model.** `FontFile` holds `Faces`; collection faces share the buffer and share parsed tables found at
  the same offset. `FontFace`: `Format` (`TrueType`, `Cff`, `Cff2`, `Type1`), `UnitsPerEm`, `FontMatrix` (six
  doubles; `1/UnitsPerEm` scaling for sfnt), `Bounds` (`head` box, or `FontBBox`), `GlyphCount`, `Names` (family,
  subfamily, typographic family and subfamily, full name, PostScript name, version, `GetName(nameId, languageId)`),
  `Style` (weight class, width class, italic, oblique, bold, monospaced, `fsType`), `CharacterMap` (the best map, or
  null), `CharacterMaps` (every subtable with platform, encoding and format), `GetGlyphName(glyphId)`, `Axes`,
  `NamedInstances`, `Warnings`, `TryGetTable(tag)` and `DefaultInstance`. For a Type1 or bare CFF face, values come
  from the font dictionary: `UnitsPerEm` is `round(1 / FontMatrix[0])`, names and style from `FontInfo`
  (`FamilyName`, `FullName`, `FontName`, `Weight`, `ItalicAngle`, `isFixedPitch`), ascender and descender from
  `FontBBox` with zero line gap, and the members with no source (`CapHeight`, `XHeight`, vertical metrics) are null.
  A CID-keyed CFF composes each glyph's FD matrix with the top matrix and delivers the outline in the top matrix's
  units. `FontInstance` is a face at one location: `face.CreateInstance(ReadOnlySpan<FontVariation> settings)` (axis
  tag and user value, clamped; constant work per axis); it answers `GetAdvanceWidth`, `GetAdvanceHeight`,
  `GetLeftSideBearing`, `GetTopSideBearing`, `GetVerticalOrigin` (`VORG`, else vertical metrics), `Metrics`
  (ascender, descender, line gap, cap height, x-height, underline, strikeout) and `GetOutline`. Type1 and bare CFF
  widths are read at load, so their advances never fail later. Face members never throw after load; a per-glyph
  member (`GetOutline`, and an advance taken from `gvar` phantom points) throws `MalformedFileException` naming the
  glyph when that glyph is damaged.
- **D5 Outlines.** `GetOutline(ushort glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken = default)`
  sends `MoveTo`, `LineTo`, `QuadraticTo`, `CubicTo`, `Close` (`float`, font units, y up) and returns the control-point
  box of what it sent. TrueType keeps quadratic segments with implied on-curve midpoints, starting each contour as
  fontTools' pen protocol does; composites apply transforms, offsets and point matching, and `USE_MY_METRICS` sets the
  advance. CFF and CFF2 run a Type 2 interpreter (every operator, flex, `endchar` accents, subroutine bias, CID-keyed
  `FDArray`/`FDSelect`, `blend`, `vsindex`); Type1 decrypts eexec (55665) and charstrings (4330, `lenIV` -1 to 4) and
  runs the Type1 interpreter (`seac`, `div`, flex and hint replacement through OtherSubrs 0-3). Hint operators are
  parsed so the program advances correctly and then dropped: R36's hinting is TrueType's.
- **D6 Character maps and names.** Subtable formats 0, 2, 4, 6, 8, 10, 12, 13 and 14. `CharacterMap` follows
  fontTools' `getBestCmap` order exactly (`(3,10)`, `(0,6)`, `(0,4)`, `(3,1)`, `(0,3)`, `(0,2)`, `(0,1)`, `(0,0)`),
  so a symbol-only font has none and its `(3,0)` subtable is in `CharacterMaps`. Each map answers
  `TryGetGlyph(code)` and, for format 14, `TryGetGlyph(codePoint, variationSelector)`; `EnumerateMappings(Cancellation
  Token)` visits each code at most once in ascending order (an overlapping range is clipped to the first match), so it
  yields at most 1,114,112 entries per subtable. Glyph names come from `post` (1, 2, 2.5, 3; kept as offsets, decoded
  per call), the CFF charset or the Type1 `CharStrings`. A Type1 face's Unicode map is built from its glyph names
  through the Adobe Glyph List (`glyphlist.txt`, BSD 3-clause) and `uniXXXX`/`uXXXXX`; R43 reuses the table.
- **D7 Variations.** User values are normalized, then mapped by `avar` version 1; `gvar` applies tuple variations
  (shared tuples, private and shared points, IUP, phantom points); `HVAR`/`VVAR` give advance and side-bearing deltas
  when present, phantom points otherwise (CFF2 needs `HVAR`); `MVAR` adjusts `Metrics`; CFF2 blends through its item
  variation store. An `avar` version 2 table is read for its version 1 maps only, with a warning (decision for the
  owner 1).
- **D8 WOFF and WOFF2.** WOFF inflates each table with `ZLibStream`, charging each table's declared length to one
  running budget capped by `MaxDecompressedBytes`. WOFF2 implements the W3C decoder: the table directory with known
  tags, `UIntBase128` and `255UInt16`, one Brotli stream through `BrotliDecoder` into a buffer of the declared
  transformed length (charged to the budget; any status other than `Done` with exactly that length is malformed), the
  `glyf`/`loca` transform (bounding-box bitmap and overlap flag included) and the `hmtx` transform, whose rebuilt
  tables are charged to the same budget before they are allocated, and WOFF2 collections. Metadata and private blocks
  are skipped.
- **D9 Untrusted input (R2, gate 7).** `FontLimits` (on `FontLoadOptions`; each setter refuses a value above
  `Array.MaxLength`) holds: `MaxFileBytes` (256 MiB), `MaxDecompressedBytes` (256 MiB, a running total per load),
  `MaxTables` (1,024), `MaxFaces` (256), `MaxCompositeDepth` (16), `MaxSubroutineDepth` (10),
  `MaxPostScriptNesting` (64, Type1 cleartext procedures and arrays), `MaxPointsPerGlyph` (65,535) and `MaxGlyphWork`
  (1,000,000 per call), one budget charged by every component visit, charstring operation, point processed and
  `gvar` tuple-point step, so composite fan-out and variation work are bounded. A declared count is checked against
  its cap and against the bytes that could hold it (each Type1 `Subrs` or `CharStrings` entry needs at least its
  length prefix) before the allocation it sizes, every allocation sized from input goes through `AllocationHook`, and
  offsets are computed in `long` with explicit range checks (the project has no overflow checking). A `seac` whose base
  or accent is itself a `seac` is malformed. Failures use the existing types: `MalformedFileException` (bad data),
  `UnsupportedFormatException` (Multiple Master, CID-keyed PostScript Type1, an unknown signature),
  `ImageLimitExceededException` (a cap hit; the input may be well formed). `ZLibStream` and Brotli failures are
  wrapped. A malformed optional table (`name`, `post`, `OS/2`, `vmtx`, `VORG`, a variation table) is dropped at load
  with a `FontWarning`; the font's own structure (directory, `head`, `maxp`, the outline table, `loca`) is strict.
  `GetOutline` checks its token every 4,096 work units.
- **D10 Port origins (R6).** sfnt tables, cmap, `glyf`, CFF/CFF2 and variations from ttf-parser (Rust,
  MIT/Apache-2.0); the WOFF2 reconstruction from Google `woff2` 1.0.2 (MIT); the Type1 reader and interpreter from
  fontTools' `t1Lib` and `psCharStrings` (MIT); the glyph list from Adobe's AGL (BSD 3-clause). Each ported file opens
  with the repository's five-line origin header and is added to `PortedFileHeaderTests`' `Ported` table, so a missing
  header fails the push run; `THIRD-PARTY-NOTICES.md` gains each origin.
- **D11 Fidelity (R5) as vector tests.** `tests/assets/verification/conformance/fonts`: `source.json` (each font's
  URL, SHA-256, licence name and the path of its licence text under `cases/licences/`; fontTools, brotli, FreeType and
  `woff2` versions and hashes), `cases.json`, and in LFS `cases/` and `references/<case>.json`. No `manifest.json`;
  register asset `conformance.fonts`, gate `commit`. `tools/conformance/fonts_generate.py` builds both in a pinned
  virtual environment; each reference holds fontTools' reading: faces, names, style, `FontMatrix`, bounds, axes,
  named instances, normalized coordinates of each recorded location, every cmap subtable, glyph names, horizontal and
  vertical advances, side bearings and vertical origins, each table's SHA-256, TrueType glyph instructions, and every
  glyph's outline and control box at the default, at each named instance and at two off-instance locations, taken
  from `getGlyphSet(location=…)` (the non-rounding path); for CFF and Type1 also the built-in encoding (code to glyph
  name), the charset, the local and global subroutine counts, each glyph's FD index and the font dictionary. Each case lists the features it exercises, computed from the
  font by the generator. Cross-check: `tools/conformance/font_reference.c` (FreeType, `FT_LOAD_NO_SCALE |
  FT_LOAD_NO_HINTING`) dumps the Type1 and CFF outlines, and the generator stops on any disagreement with fontTools
  beyond the tolerance; a disagreement goes to the owner. Tolerance, in `cases.json`: exact for integer data (codes,
  names, unscaled TrueType points, static advances), 1/1024 unit for CFF, Type1 and scaled composite coordinates, 1/64
  unit after variation.
- **D12 Corpus.** Fonts whose licences declare no Reserved Font Name, or renamed by the generator when one is
  declared (it reads each licence file and rewrites `name` before writing a modified version); each licence text
  ships under `cases/licences/` and in `THIRD-PARTY-NOTICES.md`. Commit-gate set under 25 MB: Noto Sans and Noto
  Serif (TrueType), Noto Sans as static CFF, a CID-keyed CFF subset of Noto Sans CJK with `vmtx` and `VORG`, a CFF2
  subset of Noto Sans CJK's variable OTF, Roboto Flex (variable TrueType with `avar`), TeX Gyre Heros as PFB and PFA
  (GUST Font License), a bare CFF and a PDF-style Type1 stream cut from those, WOFF and WOFF2 versions of four of
  them, a TTC and an OTC from two faces each, a WOFF2 collection made by Google's `woff2_compress` (its reference is
  the source TTC's), the W3C WOFF and WOFF2 decoder test files with their expected accept or refuse derived from the
  suites' pages (committed only after their licence is read and recorded in `source.json` and
  `THIRD-PARTY-NOTICES.md`; if it does not permit redistribution, the asset becomes `storage: generated`, fetched by
  the generator and never committed), synthetic fonts from fontTools (symbol-only `(3,0)`, `(1,0)`-only,
  each cmap format it writes, composite point matching and scaled components, `post` 2.5, an `avar` 2 table), and a
  malformed list, each case with its expected exception type and stage (load or a named glyph) or warning. Formats
  fontTools cannot write (8, 10) get hand-built tests in `CharacterMapTests`.
- **D13 Fuzz (R3).** Targets in `tests/Darkraise.Imaging.Testing/Fuzzing`, added to `FuzzTargets.All`:
  `fuzz.font-sfnt` (sfnt, collections, WOFF), `fuzz.font-woff2` and `fuzz.font-charstrings` (bare CFF and Type1).
  Each loads the input with tight target limits (`MaxFileBytes` 1 MiB, `MaxDecompressedBytes` 16 MiB, `MaxGlyphWork`
  100,000), reads every face member, enumerates every cmap, and outlines at most 256 glyphs at the default and one
  variation location, so one run stays inside the oracle's deadline; a peak-input test per target proves it, as the
  fuzz README requires. `FuzzOracle` also hooks `AllocationHook.Requested`, so input-sized font buffers reach the
  over-cap rule. Each store follows the fuzz README's layout: `seeds/fuzz-worst.<ext>` (the slowest input the target
  limits admit) with its `ci.yml` seed line, the conformance cases as the other seeds, and until the first campaign a
  starting `corpus/` of the first 16 undamaged cases of at most 4,096 bytes (small subset fonts emitted by the
  generator), so `FuzzReplayTests`, which reads `corpus/` and `repros/`, has rows to replay. Gate 4 counts only
  committed ledger lines: each campaign's artifact is taken with `python3 tools/fuzz/run.py take <artifact dir>` and
  its ledger line committed, a commit that touches only `tests/assets/verification/fuzz/` and so leaves the hashed
  source unchanged.
- **D14 Documentation, NativeAOT.** `src/Darkraise/Text/Fonts/.editorconfig` makes CS1591 an error; `README.md`'s
  `fonts` section equals `ReadmeFontTests` between `// README:fonts` and `// README:end`. Each phase that adds a
  folder adds its AOT check in `tests/Darkraise.AotTests/Modules/` over fonts embedded as byte arrays (a few KB each,
  emitted by the generator), and raises the four pinned `--minimum-expected-checks` lines
  (`portable-tests.yml`, `ci.yml`) to match, so `ModuleGuardTests` and `AotWorkflowTests` stay green.
- **Interfaces other epics depend on** (internal, same assembly; each compared with a D11 reference field, the INDEX
  and DICT structures through the encoding, charset, subroutine counts, FD indexes and outlines they produce): `TrueTypeGlyph`
  (points, flags, contour ends, instructions, components) and phantom points with deltas; the tuple variation store
  reader (`gvar` now, `cvar` for R36); the item variation store reader; the CFF INDEX, DICTs, charstrings, subroutines
  and FD selection; Type1 `Encoding`, `CharStrings`, `Subrs` and font dictionary; `FontInstance`'s normalized
  coordinates. The public surface is D3-D6 and D9.
- **Out of scope:** hinting and rasterization (R36); colour glyphs and `SVG `, `sbix`, `CBDT` (R36); `GSUB`, `GPOS`,
  `GDEF` (R37); `kern`, AAT tables and `EBDT` monochrome bitmaps, which no requirement names — this plan adds a note
  to M3 register rows 2 and 3 so their specs rule on them; system font enumeration (R38); writing and subsetting
  (R39); PDF font dictionaries and Type3 (R44); Type 42, Mac `dfont`, WOFF metadata blocks; the items of decisions 1
  and 3.
- **Rules:** CLAUDE.md (core has zero dependencies and no native import, `TreatWarningsAsErrors` at
  `latest-recommended`), R2's failure types, `docs/dforge/gates.md`, the conformance and fuzz READMEs.

## Decisions for the owner

1. **`avar` version 2** (OpenType 1.9.1), used by very few shipped fonts. Recommended: read only its version 1 maps
   with a warning now and leave version 2 to a later row, because it adds a second variation pass for almost no
   fonts in use.
2. **Parallel lane.** Vector canvas is also wave 1 and independent. Recommended: write its spec next and run it as a
   second lane while this plan builds, because Glyph rasterization waits for both.
3. **Type1 scope.** Recommended: plain Type1 only; Multiple Master and CID-keyed PostScript Type1 fail with
   `UnsupportedFormatException`, because both are obsolete and PDF embeds CID fonts as CFF.
4. **Benchmark rows.** R4 names codec, PDF and OCR times, not fonts, and the metadata epic took no rows on that
   ground. Recommended: no FreeType rows in this epic (FreeType is built only as the conformance cross-check), and let
   Glyph rasterization decide on rows against FreeType, where rendering time is what an application waits on.

## Phases

Each phase check runs with `git lfs pull --include "tests/assets/verification/conformance/fonts/**"` done and
`DARKRAISE_CONFORMANCE_GATES=commit`, so a pointer file fails instead of skipping. Conformance theories are per
format and added in the phase that builds the format; none carries a skip.

### Phase 1: Corpus and references
Delivers: asked 7 (R5) and the evidence for 1-6 · Changes: `tools/conformance/fonts_generate.py`,
`tools/conformance/font_reference.c`, `tests/assets/verification/conformance/fonts/`, `register.json`,
`tests/assets/verification/conformance/README.md`, `tests/Darkraise.Tests/Fonts/FontCorpusFloorTests.cs` (the M3
register's row 1 spec path and the notes on rows 2 and 3 were written with the spec's commit)
- Build the corpus and references (D11, D12) with the FreeType cross-check; `FontCorpusFloorTests` fails unless every
  case class and feature of D12 has at least one case with a reference.
- Check: `DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts.FontCorpusFloor"`

### Phase 2: sfnt core (done)
Delivers: asked 1, 5 · Changes: `src/Darkraise/Text/Fonts/` (`.editorconfig`, `README.md`, `FontFile`, `FontFace`,
`FontInstance`, `FontInfo`, `FontLoadOptions`, `FontLimits`, `FontWarning`), `Text/Fonts/Sfnt/`,
`tests/Darkraise.Tests/Fonts/`, `tests/Darkraise.AotTests/Modules/`, the four pinned AOT counts
- Sniffing, directory, TTC and OTC, `head`, `maxp`, `hhea`, `hmtx`, `vhea`, `vmtx`, `VORG`, `OS/2`, `name`, table
  hashes, `ReadInfoAsync`, limits, warnings, the namespace guard, AOT checks for `Text/Fonts` and `Sfnt`.
- Check: `… "FullyQualifiedName~Fonts|FullyQualifiedName~Aot"` — `SfntConformanceTests` (names, style, metrics,
  table hashes of the TrueType and collection cases) and the guards pass.

### Phase 3: Character maps and glyph names (done)
Delivers: asked 1, 3 · Changes: `Text/Fonts/Sfnt/` (cmap, post), `Text/Fonts/GlyphList.cs`
- Every subtable format, best-map order, bounded enumeration, `post` names, AGL.
- Check: `CharacterMapConformanceTests` (TrueType-flavoured cases and synthetic cmap cases) and `CharacterMapTests`.

### Phase 4: TrueType outlines (done)
Delivers: asked 1 · Changes: `Text/Fonts/TrueType/`, `IGlyphOutlineSink.cs`, AOT check
- `loca`, simple and composite glyphs, point matching, `USE_MY_METRICS`, `TrueTypeGlyph`, `MaxGlyphWork`.
- Check: `TrueTypeConformanceTests` (outlines, control boxes, instructions) pass for every static TrueType case.

### Phase 5: CFF (done)
Delivers: asked 2 · Changes: `Text/Fonts/Cff/`, AOT check
- INDEX, DICTs, charsets (glyph names of CFF-flavoured sfnt cases), encodings, CID-keyed fonts with FD matrices, bare
  CFF, the Type 2 interpreter.
- Check: `CffConformanceTests` pass for the static CFF, CID-keyed and bare CFF cases.

### Phase 6: Type1 (done)
Delivers: asked 3 · Changes: `Text/Fonts/Type1/`, AOT check
- PFA, PFB, PDF-style streams, eexec, cleartext limits, the Type1 interpreter, font dictionary, glyph-name Unicode map.
- Check: `Type1ConformanceTests` and `Type1ScopeTests` pass.

### Phase 7: Variable TrueType (done)
Delivers: asked 6 · Changes: `Text/Fonts/Variations/`, AOT check
- `fvar`, `avar` v1 (and the v2 warning), named instances, the tuple variation store, `gvar`, IUP, phantom points,
  `HVAR`, `VVAR`, `MVAR`.
- Check: `VariableConformanceTests` pass for Roboto Flex at every recorded location.

### Phase 8: CFF2 and WOFF (done)
Delivers: asked 2, 4, 6 · Changes: `Text/Fonts/Cff/` (CFF2), `Text/Fonts/Woff/`, AOT check
- CFF2, `blend`, `vsindex`; WOFF tables with the running budget.
- Check: `VariableConformanceTests` for the CFF2 case and `WoffConformanceTests` for the WOFF cases pass.

### Phase 9: WOFF2 (done)
Delivers: asked 4, 5 · Changes: `Text/Fonts/Woff/`
- Directory, Brotli, the `glyf`/`loca` and `hmtx` transforms, WOFF2 collections, the W3C decoder files.
- Check: `WoffConformanceTests` and `CollectionConformanceTests` pass for every WOFF2 case.

### Phase 10: Untrusted input, fuzz, notices, documentation (done)
Delivers: asked 7 · Changes: `tests/Darkraise.Imaging.Testing/Fuzzing/` (three targets, `FuzzOracle` hook),
`tests/assets/verification/fuzz/font-*`, `register.json`, `.github/workflows/ci.yml` (seed lines),
`tests/Darkraise.Tests/Fonts/` (`FontMalformedTests`, `FontLimitsTests`, `FontThreadingTests`, peak-input tests,
`ReadmeFontTests`), `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs`, `THIRD-PARTY-NOTICES.md`,
`Text/Fonts/README.md`, CLAUDE.md's module list
- Check: `DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts|FullyQualifiedName~Fuzz|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader"`;
  a local NativeAOT publish of `darkraise-aot` with `--module Text/Fonts --minimum-expected-checks 7` passes.

## Sessions

One phase per session, sessions 1 to 10 in phase order, then push `feat/font-parsing` for the push run at the end of
session 10 · Session 11: Verify — each ends with a handoff note (dforge:handoff)

## Acceptance

- A1 (asked 1): every static TrueType case's names, style, metrics, cmaps, glyph names, advances, vertical metrics,
  table hashes, instructions, outlines and control boxes equal fontTools' within D11's tolerance —
  `SfntConformanceTests`, `CharacterMapConformanceTests`, `TrueTypeConformanceTests`
- A2 (asked 2): the static CFF, CID-keyed (vertical metrics and FD matrices included) and bare CFF cases match, and
  the CFF2 case matches at every recorded location — `CffConformanceTests`, `VariableConformanceTests`
- A3 (asked 3): PFA, PFB and the PDF-style stream give fontTools' `FontMatrix`, bounds, names, glyph names, Unicode
  map, advances and outlines, which FreeType also agreed with at generation; Multiple Master and CID-keyed Type1 fail
  with `UnsupportedFormatException` — `Type1ConformanceTests`, `Type1ScopeTests`
- A4 (asked 4): each WOFF and WOFF2 case gives exactly its source case's results, and each W3C decoder file is
  accepted or refused as its suite expects — `WoffConformanceTests`
- A5 (asked 5): the TTC, OTC and WOFF2 collection cases expose each member with its own results —
  `CollectionConformanceTests`
- A6 (asked 6): both variable cases match at the default, each named instance and two off-instance locations within
  1/64 unit (normalized coordinates, advances, vertical metrics and `Metrics` included), and the `avar` 2 case loads
  with its warning — `VariableConformanceTests`
- A7 (asked 7, R2): every malformed case fails with its expected type and stage or warning; each `FontLimits` cap
  refuses an input one past it with `ImageLimitExceededException` before the buffer is requested (seen through
  `AllocationHook`); a composite fan-out and a `gvar` tuple flood stop at `MaxGlyphWork`; a cancelled token stops
  `Load`, `ReadInfoAsync`, `EnumerateMappings` and `GetOutline`; eight threads outlining one face give the
  single-thread results — `FontMalformedTests`, `FontLimitsTests`, `FontThreadingTests`; gate 7 judged in Verify
- A8 (asked 7, R3): the three targets are registered with committed seeds, their replay rows pass in the push run and
  their peak-input tests pass; each target's campaign is clean and its ledger line committed — gates 5 and 4
- A9 (asked 7, R5): `FontCorpusFloorTests` passes, so no promised case class is missing — gate 5
- A10 (asked 7, R6, R7, R58): `PortedFileHeaderTests` passes with every ported font file in its table,
  `ReadmeFontTests` holds the README sample, CS1591 is an error in `Text/Fonts`, and the AOT check app passes the
  `Text/Fonts` checks on linux-x64 (push run) and on the four platforms at the milestone close — gates 5 and 10

## Gates

- Branch contains master, no new project, conformance pending, ratchet held (gates 1, 2, 3, 12) — budget 1 s each
- Push run green (gate 5, with gates 15 and 16 and gate 13's scene jobs): `tools/ci-wait.sh --event push` — 900 s
- Scene budgets (gate 13): its command in `gates.md` — 720 s
- Untrusted input and documentation (gates 7, 8): judged in Verify by a `dforge:judge-opus` reviewer that did not
  build the epic, against gates.md's Green text — no command
- Fuzz floor (gate 4): each target's 61-minute campaign (`gh workflow run ci.yml --ref <branch> -f fuzz=<id> -f
  fuzz_minutes=61`, or the branch nightly's fuzz legs), taken with `tools/fuzz/run.py take` and its ledger line
  committed, then `python3 tools/gates/fuzz_floor.py` — budget 4,500 s
- Full corpus and sweep green (gates 6, 14): a `nightly.yml` run dispatched on the branch at its head — budget 5,400 s;
  gate 14's own check 5 s
- Review: none per epic; the M3 milestone review covers it (rescope 2026-12-14)

## Log

- 2026-12-15, approval: owner approved the plan; avar 2 deferred to a later row, Vector canvas runs as a parallel lane, plain Type1 only, no benchmark rows in this epic.
- 2026-12-15, phase 1 (plan changes, none changing scope):
  - `woff2` 1.0.3 replaces 1.0.2 as the compressor and as D10's port origin: 1.0.2 predates the overlapSimpleBitmap D8
    must read (added 2022, released 2026-12-01 in 1.0.3 with two bounds-check fixes).
  - References are one gzipped JSON per face (`references/<face>.json.gz`): Roboto Flex's 23 locations alone are
    25 MB as plain JSON. A WOFF, WOFF2 or collection case names its source face's reference after the generator
    checked fontTools reads both alike, with `tableHashes` for tables whose decoded bytes differ (WOFF2's from
    `woff2_decompress`) and `absentTables` for the `DSIG` WOFF2 encoders drop. The corpus is 20.8 MB.
  - fontTools reads no `post` 2.5 and no WOFF2 collection: `synth-post25`'s names come from Apple's standard order,
    and the WOFF2 collection's faces are read from `woff2_decompress`'s output.
  - The W3C WOFF2 files come from web-platform-tests `css/WOFF2` (w3c/woff2-tests commits only the generators), WOFF
    1.0's from w3c/woff's user-agent suite; each verdict is the page's test glyph (`P` load, `F` refuse); six pages
    that load no single test font are excluded.
  - Small subset cases (`small-*`) were added: the malformed cases are cut from them (cut from the full fonts they
    were 15 MB), and they are the few-kilobyte fonts D13 and D14 take as seeds and embedded fonts.
  - The CID FD-matrix case is a bare CFF in Adobe's arrangement (identity top matrix, 1/1000 in each FD): FreeType
    scales an sfnt-wrapped one twice, and gives unscaled CID outlines in the top matrix's units, so it is
    cross-checked at the reading's units per em in pixels. No case composes an FD matrix that changes coordinates;
    phase 5 holds that composition with hand-written tests.
  - FreeType cross-checks the CFF, CFF2 and Type1 faces only (TrueType is out of D11's cross-check: FreeType's
    unscaled decomposition truncates implied midpoints) and compares contours in any order (its CFF `seac` draws the
    accent first). `cases.json` adds the tolerance `normalized`, 1/8192.
  - Malformed contract choices: `loca` is checked at load; `hhea` with no metrics is malformed; a `seac` on a `seac`
    is malformed at its glyph.
- 2026-12-15, phase 2 (choices the plan left open, and one small widening of D3):
  - `ReadInfoAsync` also reads `post`'s 32-byte header, which D3's list of tables omits, because `Style`'s monospaced
    flag (D4) comes from it. It returns one `FontInfo` per face, and `FontInfo` carries `Warnings` too.
  - Public members arrive with the phase that implements them, so none is a stub: the character maps and glyph names in
    3, `GetOutline` in 4, `FontLoadOptions.Format` in 5, `FontFormat.Type1` in 6, `CreateInstance`, `Axes` (also on
    `FontInfo`) and `NamedInstances` in 7. `FontLimits` holds the four caps enforced so far.
  - `GetVerticalOrigin` answers from `VORG` only. D4's fallback to the vertical metrics needs the glyph's top edge, so
    phases 4 and 5 add it.
  - A font with no `glyf`, `CFF ` or `CFF2` table fails with `UnsupportedFormatException`, not `MalformedFileException`:
    a bitmap-only font is well formed.
  - `hhea` and `hmtx` are required. An `hmtx` cut short inside its side bearings loads with a warning and bearings of 0,
    as ttf-parser allows; a `vmtx` cut short there is dropped, as its corpus case expects.
  - Name strings are decoded when asked for, at most 1 MiB per search, because 65,535 records can share one 64 KiB
    string. The seven kept at load are found in one search, and every attempt, failed ones included, is charged to
    `MaxDecompressedBytes`: charged per result, a collection of overlapping `name` tables under 1 MB took 50 s to load.
  - ttf-parser reads a version 1 `name` table's language tags before its records; the port follows the OpenType layout
    (records first), as fontTools does.
  - fontTools gives a `gvar` font without `vmtx` heights of 0 from phantom points; the parser answers null, and the
    corpus README records the convention.
  - The notices and `PortedFileHeaderTests` rows are added in each phase with its ported files, because that guard
    refuses an origin header the notices do not name. Phase 2's malformed cases run in `SfntConformanceTests`.
- 2026-12-15, phase 3 (choices the plan left open):
  - `cmap` is optional: D9 lists it neither as structure nor as droppable, and fonts embedded in PDF often lack it. A
    missing one is no fault, a damaged subtable is left out alone, and one warning per table says how many were.
  - A subtable is read to the end of the `cmap` table, not to its declared length, which shipped fonts get wrong
    (ttf-parser ignores it too). Loading checks headers and counts only, so it costs the same per encoding record; each
    record is charged 192 bytes to `MaxDecompressedBytes`, readable or not.
  - A glyph id past the font's glyph count is no mapping, as in FreeType, so a map only gives glyphs the face has. The
    table sharing between collection faces therefore keys `cmap` by glyph count too.
  - Lookups search by each range's last code. A damaged, unsorted subtable can answer a code the enumeration skips; the
    enumeration never gives a code the lookup does not.
  - A default variation sequence answers with the best map's glyph, so a caller needs no second lookup.
  - Four ttf-parser readings were not ported: format 4 lost glyphs past 32,767 and arrays past 64 KiB, format 2 mapped
    two-byte codes led by a one-byte code, and format 13 searched linearly. Format 8, which it does not read, follows
    FreeType: its groups hold whole codes and the bitmap is not consulted.
  - Damaged `post` glyph names are dropped with a warning and the header's values stay. Version 4 (Apple only) gives no
    names, and an empty name is null.
  - `GlyphList.ToUnicode` gives a name's whole text (the AGL specification's rules, components and suffixes included),
    because R43 needs more than single code points; phase 6 takes the one-character results, as the references do.
  - `CharacterMapConformanceTests` checks the maps of every sfnt and collection case, CFF ones included, and the glyph
    names of the TrueType ones.
- 2026-12-15, phase 4 (choices the plan left open):
  - `USE_MY_METRICS` (D5: it "sets the advance") gives the composite its component's phantom points, as FreeType and
    HarfBuzz do, which place the outline and which phase 7 and R36 read. `GetAdvanceWidth` stays `hmtx`'s, because A1
    asks for fontTools' advances and `synth-composite` records 690 for a glyph whose component is 610 wide.
  - The outline is moved by the side bearing minus the declared left edge, composites included, as FreeType and HarfBuzz
    do; fontTools' pen moves simple glyphs only. No corpus glyph needs a move, so hand-written tests hold it. A glyph
    whose bearing is missing from a short `hmtx` is not moved.
  - `SCALED_COMPONENT_OFFSET` scales the offset by the component's whole matrix, as HarfBuzz and fontTools' coordinate
    reading do; ttf-parser ignores the flag, point matching and the side bearing.
  - ttf-parser's tolerances were not ported: a `loca` with fewer offsets than glyphs, offsets that go backwards, a
    component the font does not hold and a component list cut short are malformed (D9 keeps the structure strict).
    Contours start where fontTools starts them, and a one-point contour is sent.
  - `GetOutline` returns null for a glyph without an outline or past the font's count, and a TrueType glyph is put
    together before any of it is sent, so a damaged one sends nothing. For a CFF face it throws
    `UnsupportedFormatException` until phase 5.
  - `MaxCompositeDepth` may be at most 256, not `Array.MaxLength`: nesting is read by recursion. Contours are charged to
    `MaxGlyphWork` too, because a glyph may declare 32,767 empty ones.
  - `GetVerticalOrigin` now falls back to `vmtx` and the top edge a TrueType glyph declares, and throws for a glyph
    whose header is damaged, as D4 allows a per-glyph member.
  - `TrueTypeConformanceTests` also checks the variable faces at their default location.
- 2026-12-15, phase 5 (choices the plan left open):
  - A CID-keyed font's units are its top matrix's (D4), unless the top dictionary has none or one that gives one unit per
    em or fewer (Adobe's arrangement, the corpus case): the first font dictionary's composed matrix then stands for the
    font. A matrix neither dictionary gives is the default 1/1000, and it is never composed with one that is given. Each
    glyph's advance is scaled with its outline.
  - In an sfnt font `head` gives the units, and the top matrix of a font without font dictionaries is not used, as in
    fontTools and ttf-parser.
  - A CID-keyed face names no glyphs (`GetGlyphName` is null); fontTools makes up `cidNNNNN` names for the bare case.
    Its CIDs are in `CffFont.Charset`. One that names no charset, which Adobe's notes leave undefined, has
    each glyph's id as its CID instead of failing.
  - The built-in encoding is read only for a font that stands alone, so a damaged one fails no sfnt font.
  - Lists (INDEX data) are checked at load for their header and end only. A damaged entry fails its own glyph, or gives
    no name. The charset, the encoding, the dictionaries and the choice of font dictionary per glyph are strict.
  - Outlines are kept until the program has run (`OutlineBuffer`), so a damaged glyph sends nothing, as for TrueType.
  - Widths of a font that stands alone are read at load by running each program up to its width; those steps are charged
    to `MaxDecompressedBytes`, and a damaged glyph has its dictionary's default width. Such a font holds no side bearings,
    so `GetLeftSideBearing` outlines the glyph and may throw, as `GetVerticalOrigin` may.
  - The dictionary's underline position is the middle of the line; `FontMetrics` gives the top, as `post` does.
  - Stricter than ttf-parser: a `CFF ` table with fewer programs than `maxp` has glyphs, a font dictionary selection that
    leaves glyphs out, and an accented glyph built from another one are malformed. More lenient: bytes after `endchar`
    are ignored, and a charset's last range may run on past the glyphs, as FreeType allows.
  - Not ported from ttf-parser because Adobe's notes say otherwise: the Expert Encoding read as the Standard one, names
    not found in the predefined charsets, stems of the base letter counted for its accent, and the arithmetic operators
    refused. FreeType's Expert Encoding has code 0xAF wrong (312 for 313, Macronsmall), so a test checks that the
    encoding reaches every glyph of the Expert charset.
  - `random` gives 0.5 each time, so a glyph always has the same outline.
  - `FontLoadOptions.Format` accepts only null and `Cff`; every other format is recognized by its first bytes.
  - A CFF string past 1,024 bytes is no name (null), glyph names included: one may be as long as the file and shared by
    every glyph, and names are decoded at each call.
- 2026-12-15, phase 6 (choices the plan left open):
  - The text is scanned for the entries the parser needs and never run, unlike in fontTools, whose `psLib` interprets it.
    The plain text gives the dictionary and the encoding, the encrypted part the programs; `ReadInfoAsync` reads the
    plain text only. Of an entry defined twice the last stands, but of two sets of subroutines or outlines the first.
  - The Unicode map from the glyph names is in `CharacterMaps` too, as platform 0, encoding 4, format 12 (it is written as
    such a subtable in memory), because D4 promises every map there.
  - `GetLeftSideBearing` answers with the side bearing `hsbw` states, read at load with the advance, so it never throws for
    a Type1 face. A damaged program gives 0 for both.
  - Glyph 0 is always `.notdef`: it trades places with the first glyph (the corpus convention), and a font without one
    gets an empty one with no advance (FreeType makes one 333 wide).
  - `MaxPostScriptNesting` counts procedures and arrays while they are skipped; its cap is 256 like the other nesting
    limits, though this reader does not recurse.
  - More lenient than fontTools, as FreeType is: a program without `endchar`, drawing after `closepath` (a new contour
    starts at the point), extra operands, a font without a `FontMatrix` (1/1000), a PFB without its closing segment, any
    white space before the encrypted bytes, a missing trailer. `sbw`, which fontTools ignores, sets the point and the
    advance. `lenIV` may be up to 255, not 4.
  - Stricter: a `lenIV` longer than a program, a subroutine numbered past its array, a glyph name past 1,024 bytes and more
    than 65,535 glyphs fail the load.
  - An encoding PostScript does not predefine (other than `StandardEncoding` and `ISOLatin1Encoding`) is null, with no
    warning: `FontWarning` names a table, and only R43 reads the encoding.
  - `WeightVector`, `BlendDesignPositions` or `Blend` in the plain text marks a Multiple Master font. PDF's `MMType1`
    snapshots often keep those entries, so R43 meets this refusal: a ruling for that epic.
  - A one-off comparison with fontTools over the other Type1 fonts on the dev host (Bitstream's in X11, groff's) matched
    every glyph; those fonts are not in the corpus.
- 2026-12-15, phase 7 (choices the plan left open):
  - Normalized coordinates are not rounded to 2.14, although OpenType says so: fontTools' readings are not, and rounding
    misses D11's 1/64 unit on Roboto Flex by 0.002. A location on one of the font's own masters can so lie up to 1/32768 off
    the peak the font stores for it, rounded; a consumer that needs 2.14 (R37) rounds `FontInstance.Location` itself.
  - `CreateInstance` gives `DefaultInstance` itself when nothing differs from the default; a setting for an axis the face does
    not have is passed over, as in CSS, and a value that is not a number is an `ArgumentException`. `FontAxis`,
    `FontNamedInstance` and `FontVariation` are the public types; names stay ids for `FontNames.GetName`.
  - Creating an instance works out every region of `HVAR`, `VVAR` and `MVAR` once, so its work grows with those tables and not
    with the axes alone (D4): looked up per glyph, a small table could make each advance cost 65,535 regions of 65,535 axes.
    One advance then reads its own row only, at most 65,535 deltas (0.11 ms measured).
  - Without `HVAR` an advance is the glyph's own phantom points, not those of a `USE_MY_METRICS` component, as at the default.
    A side bearing `HVAR` or `VVAR` has no map for is measured on the varied outline, so `GetLeftSideBearing`,
    `GetTopSideBearing` and the advances may throw for a damaged glyph away from the default (D4 allows a per-glyph member to).
  - Phantom points move the outline even when `HVAR` is there, as in fontTools and HarfBuzz. FreeType then leaves them; it only
    shows in a font whose two tables contradict each other.
  - `MVAR` changes the values of `OS/2` and `post` and not `hhea`'s, as the specification's tags say; HarfBuzz also adds `hasc`,
    `hdsc` and `hlgp` to `hhea`'s.
  - The variation tables are read only for a font with an `fvar` that declares axes. `avar` and `gvar` for another number of
    axes are left out with a warning; a store's regions may name more or fewer, as in HarfBuzz.
  - Read otherwise than in ttf-parser, after the specification and HarfBuzz: the hidden-axis flag is bit 0 (it reads bit 3), a
    point named twice gets both deltas, deltas may be 32 bits wide, a glyph may declare no variation, and an index map without
    entries is no map. Runs past their count and deltas cut short fail the glyph.
  - `VariableConformanceTests` checks the CFF2 cases' coordinates, metrics, advances and heights already; phase 8 adds their
    outlines. fontTools rounds what it takes from `gvar` phantom points and reads a composite's side bearing from its parts at
    their default, so the left edge of the recorded box is compared instead.
  - A one-off comparison with fontTools over 60 random variable fonts (2,346 glyphs, with vertical metrics, `HVAR` and `VVAR` in
    some) matched in shape within 0.004 unit. Composites whose origin moves were compared with FreeType 2.13.3, which agreed
    within a unit, its own rounding, on every glyph of the fonts without `HVAR`.
- 2026-12-15, phase 8 (choices the plan left open):
  - Two fixes to phase 7's code came first, found by an automated review of its commits and confirmed by tests: as many
    settings as axes compared every pair (43 s for 65,535 axes), and a variation walked a glyph's empty contours uncharged.
  - CFF2 is read as `CffFont` too (`CffFont.Version2.cs`), so both versions share the lists, the dictionaries and
    `Type2Program`. Like ttf-parser, it refuses the operators version 2 dropped, a width, and a `vsindex` that comes twice
    or after a `blend`.
  - Read otherwise than in ttf-parser, after the specification and fontTools: each font dictionary has its own subroutines
    (it takes the first dictionary's for every glyph) and its own default `vsindex` (it ignores that one), FDSelect and its
    format 4 are read, and a list may name more than 64 regions.
  - At the default location no region applies, as for `gvar`, even one that names no axis and would apply everywhere.
  - A side bearing `HVAR` or `VVAR` does not map is measured on the varied outline, control points included, as HarfBuzz
    does. Eight glyphs of the corpus font state a bearing measured on the curve itself, so theirs steps when leaving the
    default. Without `VORG` the top side bearing keeps its default value and the vertical origin follows the outline.
  - A CFF2 font without `HVAR` keeps its default advances (D7 says it needs the table): its outlines hold no width.
  - WOFF's layout is checked exactly (lengths, gaps, overlaps, padding, the unpacked total, the reserved field), because the
    W3C's suite refuses a file for each. Table checksums are not compared, as for an sfnt font, and what the padding holds is
    not looked at.
  - No sfnt header is rebuilt: the unpacked tables lie one after another in one buffer and `SfntDirectory.FromTables` takes
    their records, which WOFF2 and its collections can use too. A table that declares more than deflate's 1,032 bytes per
    stored byte is refused before the buffer is asked for.
  - `ReadInfoAsync` unpacks the tables it needs only, and of `head` and `post` only the first bytes, so damage elsewhere
    shows at the load.
  - The WOFF cases run in the theories of the fonts they were made from (`SfntConformanceTests.Cases` takes `.woff`);
    `WoffConformanceTests` holds the W3C files and the malformed cases.
- 2026-12-15, phase 9 (choices the plan left open):
  - Each table is unpacked from the Brotli stream into memory of its own and the transformed ones are dropped once rebuilt,
    so a font keeps its rebuilt tables only and nothing is copied twice. `Woff2FontBytes` gives each table an offset that
    only tells it apart, which is what the sharing between collection faces goes by.
  - The rebuilt `glyf` and `loca` are the bytes Google's decoder writes, and `head` gets the checksum of the font file it
    would write, because the corpus pins its tables' hashes. For a font whose directory is not in tag order the two files
    order their tables differently, and so the checksums differ.
  - The declared length of `glyf` is only a hint for the first buffer, at most what the streams can hold, and the one of
    `hmtx` is not looked at; Google's decoder cuts the table to it. The one of `loca` must be right, as the format demands.
  - Stricter than Google's decoder: the transformation versions 1 and 2 of `glyf` and `loca` and 2 and 3 of `hmtx`, a
    glyph with more than 32,767 contours, one whose first contour has no point, outlines past the short offsets, and a
    metadata or private block with a length but no place. Each fails the load.
  - Google's limit on the compression ratio (100) was not taken: the running budget bounds what a small file can unpack to.
  - Bytes after the end of the Brotli stream, inside its declared length, are ignored, as in Google's decoder.
  - A transformed `hmtx` that several faces name is rebuilt for each pair of outlines and metric count it is used with.
  - `ReadInfoAsync` fetches the stream in pieces of 64 KiB, up to the last table it needs; what it passes over is charged
    too.
  - The NativeAOT check of `Text/Fonts/Woff` covers WOFF2 as well, so the count of checks stays 159.
  - A one-off comparison with Google's decoder over 313,500 damaged fonts (the damage in the file or inside the unpacked
    stream) gave the same tables and the same verdict but for the differences listed here.
- 2026-12-15, phase 10 (choices the plan left open, and one change of means):
  - `FuzzOracle` is not changed. Since the plan was written, `CodecBuffers.AcquiredForTests`, which the oracle sets, has
    become a view of `AllocationHook.Requested`, so font requests reach it already (`FontTargetTests` proves it). A change
    to that file would also have voided the fuzzed hour of all 35 other targets, whose code hashes hold it.
  - The three targets share one run (`FontRun.cs`), which is stricter than "no other exception": it also fails when a member
    of a loaded face throws, a refused glyph sends something, a contour is out of order, a box is not that of the points
    sent, a map disagrees with its own lookup, or the description differs from the face.
  - `font-woff2` and `font-charstrings` take a second input form each (`wOFu`: tables not compressed; `%!Plain`: private
    part not encrypted), because a changed byte of a Brotli stream or of an eexec part garbles all that follows, and the
    fuzz README asks for such a repair wherever a format hides its content.
  - D13's caps were completed: 256 glyphs, 4 faces and one listed map per format are for the whole run, and the metrics the
    font does not state are measured for 32 glyphs per instance.
  - The costliest font of `font-sfnt` is a variable CFF2 one (1.4 s in Release, 8 s in Debug); the 720 bytes of
    `font-woff2`'s unpack to the 16 MiB allowed.
  - The other seeds are the corpus's `small`, `synthetic`, `malformed` and W3C folders, not the full fonts: those take
    hundreds of kilobytes each and the small ones were cut from them for this.
  - `FontMalformedTests` runs every malformed case of `cases.json`, so the five theories that listed some by hand are gone.
    The bare CFF one lacked the `format` its load needs; the generator and `cases.json` now give it.
  - `FontLimitsTests` has a row for every property of `FontLimits`, by reflection. The composite and `gvar` floods of A7 stay
    with their tables: `TrueTypeOutlineTests.Repeated_components_are_capped` and
    `VariationTests.A_flood_of_variations_stops_at_the_work_limit`.
  - Two defects were found and fixed: a WOFF2 font that names `glyf` or `loca` twice, once transformed, threw
    `InvalidOperationException` (the review of phase 9's commit), and a Type1 glyph that closes its contour inside a flex
    sent curves outside any contour (a local mutation run over the new targets); such a glyph is malformed.
