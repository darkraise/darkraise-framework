# Camera profile fixtures

| File | What it is |
|---|---|
| `sony-ilce6400-adobe-standard.dcp` | Adobe's "Adobe Standard" camera profile for the Sony ILCE-6400 (120,692 bytes), the body that shot the corpus raw frame. It is a dual-illuminant DNG Camera Profile. |
| `sony-ilce6400-adobe-standard-no-tables.dcp` | The same profile with its five table tags removed (`DcpTestCorpus.StripTableTags`), generated once and frozen so `CompiledDevelopPlanTests`' byte-identity gate does not depend on the stripping code. |

## Provenance and terms

The first file is Adobe's own work. Adobe distributes its Adobe Standard profiles with Camera Raw and
DNG Converter, under `CameraProfiles\Adobe Standard`; this one was copied into darkfoto
on 2026-09-04 (darkfoto `79c565f1`) as the external anchor for `DcpReader`: the parsed
`ColorMatrix2` equals LibRaw's published `adobe_coeff` entry for the body. The exact installation
it was copied from was not recorded. The second file is derived from the first.

**Adobe's redistribution terms for these profiles are unconfirmed.** They are test fixtures only.
No package or application ships them, and both repositories are private. Replace both files with a
profile whose terms allow redistribution before either repository, or anything built from these
fixtures, becomes public. Every golden that reads them must then be recorded again: the develop
hashes, the `.dfp` develop round trip and the byte-identity gate.

Both files are hash-checked against darkfoto's copies through `../../shared-assets.sha256`.
