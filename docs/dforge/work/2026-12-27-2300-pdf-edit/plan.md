# PDF editing, forms and signatures

**Asked:** R46 of the media programme (wave F): merge, split, rotate and reorder pages; annotations; fill and flatten forms; sign and check signatures.

**Branch:** `feat/imaging-pdf-edit`, on `feat/imaging-pdf-write`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: editing is a part of `PdfWriter`, not an `Editing` folder of its own: `AddPage` and `AddPages` copy pages, `MovePage`, `TurnPage` and `RemovePage` change them. A split is a new file with some of the pages.
- D2: written from the standard, not ported from PDFium or qpdf.
- D3: a form's scripts are not run, and XFA is neither read nor changed.
- D4: the CMS ruling (spec §10): a managed CMS on `System.Formats.Asn1`, which is a part of .NET, so core keeps its rule of no packages. Only tests use Microsoft's Pkcs package, as a second opinion.
- D5: a check gives status, coverage, later changes, digest and chain, never one boolean. It is offline unless the host asks. What a later save changed is found by walking both revisions from the root; what has no better name counts as contents.
- D6: the signature and all after it are held in memory until `Finish`, so signing works on a stream that only goes forward. The host sends time-stamp requests itself.
- D7: every note is written with its look. A page that gets notes alone keeps its content, so an earlier signature reports notes only.
- D8: a new object never gets a number that something in the file refers to and that is missing.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| PDF tests, replayed fuzz findings and NativeAOT registry, with analysers | 45,803 run, 0 failed |
| pyHanko 0.38.2 on all signed test files | every signature intact and valid, time stamps too; its classes of later changes agree with ours |
| `pdfsig` (poppler) | every signature valid (RSA, PSS, ECDSA); it does not check document time stamps |
| forms of the corpus | 83 flatten to the same pixels; names, kinds and values equal PDFium's but in 5 files, whose faults they are |
| notes drawn by PDFium on a turned page | looked at: every kind upright and in place |
| NativeAOT, Linux x64 | 337 checks pass in the native binary |
| automated security reviews | findings on hostile forms, copied pages and signature checks, all fixed |
| fuzz `pdf-read`, `pdf-signature` | see the handoff; findings so far are fixed and kept as repros |
| Windows, macOS, Arm | not run yet; the single CI run at the end |

## Left out

- Revocation data for the long term (`DSS`) is not written, and what a certificate may be used for is not checked.
- New notes of the kinds line, polygon, caret, file attachment and redaction.
- PDF/A and tags for screen readers (programme plan).
