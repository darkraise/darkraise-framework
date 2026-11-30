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
text. `register.json` holds one asset per format, `conformance.<format>`, which states the format's gate;
`tolerances.json` holds its row `conformance/<format>` at depth 16.

## Manifest

`tools/conformance/generate.py` writes it; edit only `pending` by hand.

- `schemaVersion` (1), `format`, `toleranceId` (the `tolerances.json` row every case uses).
- `reference`: `library`, `version`, `compiler`, `os` of the generating host, and `canonical` (`rgba16`).
- `cases`, sorted by `id`: `id`, `input` (`cases/<file>`), `sha256` of the input, `outcome` (`decode` when the
  reference decoded the file, `refuse` when it reported an error), `reference` (`references/<id>.pam`, `decode` rows
  only), `referenceMessage` (the reference's error, `refuse` rows only), and `pending` when set.

`ConformanceManifestTests` checks every manifest on each push: schema 1, unique ids, every named file present, no
unnamed file in `cases/` or `references/`, a reference on each `decode` row and none on a `refuse` row, the tolerance
row, the register asset, and each `pending` value.

## Canonical form

A reference is a PAM file: `P7`, `WIDTH`, `HEIGHT`, `DEPTH 4`, `MAXVAL 65535`, `TUPLTYPE RGB_ALPHA`, `ENDHDR`, then
big-endian 16-bit RGBA samples. The engine's decode is converted to RGBA 16-bit (8-bit samples widen by `v * 257`)
before the comparison. A `refuse` row passes when the codec throws a typed `FileFormatException` other than
`CodecFaultException`; a crash always fails.

## Gates

`DARKRAISE_CONFORMANCE_GATES` is a comma-separated list of `commit`, `nightly` and `milestone`. Unset or empty, every
row runs and a row whose file is an LFS pointer (a checkout without LFS) is skipped with "LFS object not fetched". Set,
a row of an unlisted gate is skipped, a pointer file fails with "LFS object missing", and an unknown name fails every
row. Push runs set `commit`; a `corpus=true` dispatch sets all three.

## Pending

A known deviation from the reference is a `pending` mark, never a mask or a wider tolerance:
`"pending": "docs/dforge/registers/2026-11-27-conformance-corpora.md#<row>"`, naming the register row that tracks it.
A pending row that still disagrees is skipped with the reason; one that now matches fails until the mark is removed and
the row closed; a crash fails whether or not the row is pending. `docs/dforge/` is git-ignored, so stage a register
file with `git add -f`.

## Adding a format

1. `<format>/source.json`: `url`, `sha256`, `size` of the pinned archive, `version`, `origin`, `licence`, and the
   `member` glob over archive member names.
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
