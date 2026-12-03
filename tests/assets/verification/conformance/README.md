# Conformance corpora

Each format's public test suite, with a native reference library's decode of every case. The portable suite decodes
every case through `CodecRegistry` and compares the result with the reference, every sample included (colour under zero
alpha too), under the format's tolerance row. The theory is `tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs`
(trait `Category=Conformance`, one row `<format>/<case id>` per case); the verdict logic is
`ConformanceRunner.Evaluate` in `tests/Darkraise.Imaging.Testing`.

## Layout

```
conformance/
  README.md                    this file (git)
  <format>/
    source.json                upstream URL, SHA-256, size, version, origin, licence, member glob (git)
    manifest.json              generated case list (git)
    cases/<case>.<ext>         the suite's files, unchanged (LFS)
    references/<case>.pam      the reference library's decodes (LFS)
```

`.gitattributes` puts `cases/**` and `references/**` in Git LFS; `source.json`, `manifest.json` and this file stay
text. `register.json` holds one asset per directory, `conformance.<directory>`, which states its gate;
`tolerances.json` holds the row `conformance/<format>` at depth 16.

A format may have several directories, `<format>` and `<format>-<suffix>`, each its own register asset and gate but
sharing the format's reference tool, build recipe and tolerance row (`generate.py`'s `FORMATS` entry names the
`tolerance` row and the `kind`, `decode` or `encode`). JPEG has three: `jpeg` (gate `commit`, in LFS), `jpeg-full`
(gate `nightly`, storage `generated`) and `jpeg-encode` (gate `commit`, in LFS). Gate 3
(`tools/gates/conformance_pending.py`) maps a directory to the codec folder of its own name when one exists, otherwise
to the folder named by the part before its first hyphen, so a change under `Codecs/Jpeg/` touches `jpeg` and
`jpeg-full`; a directory without `manifest.json` is not read by it.

**Generated storage.** A directory whose register asset has storage `generated` commits only `source.json` and
`manifest.json`; `.gitignore` excludes its `cases/` and `references/`. `generate.py <format> --materialize <dir>`
regenerates them into the host cache `${DARKRAISE_CORPUS_CACHE:-$HOME/.cache/darkraise-framework-corpus}/<format>/<sha256
of manifest.json>/` when that entry is absent, fails with `::error::<file> has sha256 <x>, the manifest says <y>` (exit
1) on any case or reference that differs from the manifest, then copies `cases/` and `references/` into `<dir>`. The
Linux job's step "Generate the nightly corpora" runs it for every `generated` asset in a `corpus=true` dispatch.

**Encode layout.** An encode directory (`jpeg-encode`) has `source.json`, `encode.json` (never `manifest.json`, so no
decode tool reads it), `cases/` (source PAM files, `P7`, `MAXVAL 255`, `TUPLTYPE GRAYSCALE` or `RGB`, and metadata
blocks) and `references/` (the reference encoder's `.jpg` files). `encode.json`: `schemaVersion` 1, the `reference`
block, `sources` (`file`, `sha256`), and `cases` sorted by `id`: `id`, `source`, `quality`, `subsampling` (`4:4:4`,
`4:2:2` or `4:2:0`; absent for a grayscale source), `mode` (`baseline`, `optimized` or `progressive`), `metadata`
(optional `exif`, `xmp`, `icc`, `iptc`, each a `cases/` file), `orientation`, `expected` (`references/<id>.jpg`) and
its `sha256`. A byte difference fails: encode cases have no `pending` field.

**PNG and APNG.** PNG has three directories, all gate `commit` in LFS: `png`, `png-apng` (decode) and `png-encode`
(encode). Both new ones share the reference tool `tools/conformance/apng_reference.c`, built by the recipe
`libpng-apng`: libpng 1.6.48 with `libpng-1.6.48-apng.patch`, statically, and `apngdis` 2.9, each pinned in
`source.json` `sources` by `url`, `sha256`, `licence` and an optional `mirror` (`png-encode` also pins its photograph).
`png-apng`'s cases come from `tools/conformance/apng_generate.py`: every colour type and depth with each dispose and
blend operation, the default image in and out of the animation, one `fallback-<defect>` case per defect of the closed
list, and the edge cases (`edge-1x1`, `plays-3`, `den-0`, `den-256`, `fuzz-worst`). An animated case's manifest
entry lists `frames` (one reference PAM per composited frame), `loopCount` and `delayTicks`; a fallback case has one
`reference` and `warnings: ["png.animation-ignored"]`. The generator cross-checks every case of 8 bits or less, and
the 16-bit `SOURCE` and binary-alpha `OVER` cases by high byte, against `apngdis`, and stops on a difference. Exit
rule: a case `apngdis` cannot read goes in `source.json` `excluded` with its reason and gets a hand-computed test in
`ApngDecodeTests`; a disagreement the PNG specification does not settle goes to the owner. `png-encode`'s
`encode.json` cases carry `source` (a frame prefix, `<source>-<i>.pam`), `format`, `options` (`colorType`,
`bitDepth`, `interlace`, `loopCount`), `delaysMs` for an animation, `metadata` and `orientation` for the metadata
source, `written` (the output's colour type, depth and `tRNS`), `sha256` and `hashMode` (`file`, or `inflated` to
hash each image-data run inflated); `apng_reference --check-encode` confirms every output decodes to its source in
libpng without a warning. `generate.py png-encode` builds `tools/conformance/png-encode-host` with `dotnet` to write
the managed outputs; regenerate it whenever a change under `Codecs/Png` changes output bytes.

## Manifest

`tools/conformance/generate.py` writes it; edit only `pending` by hand.

- `schemaVersion` (1), `format`, `toleranceId` (the `tolerances.json` row every case uses).
- `reference`: `library`, `version`, `compiler`, `os` of the generating host, and `canonical` (`rgba16`).
- `cases`, sorted by `id`: `id`, `input` (`cases/<file>`), `sha256` of the input, `outcome` (`decode` when the
  reference decoded the file, `refuse` when it reported an error), `reference` (`references/<id>.pam`, `decode` rows
  only), `referenceMessage` (the reference's error, `refuse` rows only), and `pending` when set.
- `referenceSha256`: the reference file's SHA-256, on `decode` rows of a format whose `source.json` lists `sources`
  (JPEG).
- `decode`: optional decode options, one member `scale` (`"1/2"`, `"1/4"` or `"1/8"`). The runner turns scale `1/d`
  into `DecodeRequest.TargetSize` = `ceil(W/d)` × `ceil(H/d)`; the reference is the library's decode at that scale
  (djpeg's `-scale`). A scaled row shares its input with the full-scale row (`<id>-scale<d>`).

`ConformanceManifestTests` checks every manifest on each push: schema 1, unique ids, every named file present, no
unnamed file in `cases/` or `references/`, a reference on each `decode` row and none on a `refuse` row, the tolerance
row, the register asset, and each `pending` value.

## Canonical form

A reference is a PAM file: `P7`, `WIDTH`, `HEIGHT`, `DEPTH 4`, `MAXVAL 65535`, `TUPLTYPE RGB_ALPHA`, `ENDHDR`, then
big-endian 16-bit RGBA samples. The engine's decode is converted to RGBA 16-bit (8-bit samples widen by `v * 257`)
before the comparison. A four-component JPEG reference is `TUPLTYPE CMYK`, `DEPTH 4`, `MAXVAL 65535`, holding the
stored values; the codec's decode is compared in its native four-channel format, not converted to RGBA. A `refuse` row
passes when the codec throws a typed `FileFormatException` other than
`CodecFaultException`; a crash always fails.

## Gates

`DARKRAISE_CONFORMANCE_GATES` is a comma-separated list of `commit`, `nightly` and `milestone`. Unset or empty, every
row runs and a row whose file is an LFS pointer (a checkout without LFS) is skipped with "LFS object not fetched". Set,
a row of an unlisted gate is skipped, a pointer file fails with "LFS object missing", and an unknown name fails every
row. Push runs set `commit`; a `corpus=true` dispatch sets all three. A row of a `generated` directory whose file is
absent is skipped with "corpus not generated: <file>" when the variable is unset, and fails with that reason when the
variable selects the row's gate.

## Pending

A known deviation from the reference is a `pending` mark, never a mask or a wider tolerance:
`"pending": "docs/dforge/registers/2026-11-27-conformance-corpora.md#<row>"`, naming the register row that tracks it.
A pending row that still disagrees is skipped with the reason; one that now matches fails until the mark is removed and
the row closed; a crash fails whether or not the row is pending. `docs/dforge/` is git-ignored, so stage a register
file with `git add -f`.

## Adding a format

1. `<format>/source.json`: `url`, `sha256`, `size` of the pinned archive, `version`, `origin`, `licence`, and the
   `member` glob over archive member names. JPEG's is the list form: `set` (`commit`, `full` or `encode`), `byteCap`
   (generation fails when `cases/` and `references/` exceed it), `excluded` (`{id, reason}` entries left out, such as
   a file over bound B or of unclear licence), and `sources`, each with `name`, `kind` (`library`: the libjpeg-turbo
   archive the tools build against; `archive`: files taken by its `member` glob; `generator`: a source image for
   `jpeg_generate`), `url`, `sha256`, `size`, `version`, `origin`, `licence`, and optionally `member`, `mirror` (fetched
   when `url` is unavailable), `scales` and `scaleIds` (the scaled rows written, limited to those cases).
2. A reference tool `tools/conformance/<format>_reference.c` with the contract of `png_reference.c`: `<tool> <in> <out.pam>`
   exits 0 with a complete PAM, exits 2 with the library's message on stderr when the library refuses the file, and
   `--version` prints the library version. Add its `FORMATS` entry to `generate.py` (`source`, `pkg_config`, `apt`).
3. The register asset `conformance.<format>` in `register.json` (kind `corpus`, storage `lfs`, its gate, pathGlob
   `conformance/<format>/**`, owningDoc `conformance/README.md`, passCriteriaRef `conformance/<format>`) and the
   tolerance row `conformance/<format>` at depth 16 in `tolerances.json`. Commit them with the corpus: the register
   check needs a file under the asset's glob.
4. Generate on the pool: `gh workflow run ci.yml --ref <branch> -f references=<format>`. The `references` job generates
   twice, fails when the two differ, and uploads artifact `conformance-<format>`.
5. Download it (`gh run download <run id> -n conformance-<format> -D <dir>`) and replace the format's `cases/`,
   `references/` and `manifest.json` with its contents; `git lfs ls-files` lists every case and reference. Commit and
   push; the push uploads the LFS objects. Add the upstream notice to `THIRD-PARTY-NOTICES.md`.
6. Mark each deviation the first push run reports as `pending` with its register row (`git add -f` the register).

## Verifying a committed corpus

`gh workflow run ci.yml --ref <branch> -f references=<format>:verify` regenerates the corpus and fails on any strict
difference from the committed one (a case, hash, outcome or reference file). A different `referenceMessage` or
`reference` block (another host's library version, compiler or OS) is only a notice. A plain `references=<format>`
dispatch carries the committed `pending` marks into its artifact and reports differences as notices, so a regeneration
can be committed.
