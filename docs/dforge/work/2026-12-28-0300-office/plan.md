# Office files

**Asked:** the Office part of wave G of the media programme (R80, decision 24): DOCX, XLSX and PPTX read to text, structure and metadata, and written.

**Branch:** `feat/imaging-office`, on `feat/imaging-markdown`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: written from ECMA-376. No code of the libraries that serve as oracles was taken.
- D2: a file is read to a model, and `Save` writes a new file from it. Charts, macros, formulas that need other workbooks or tables, and the look of paragraph styles are not in the copy. `WriteProperties` copies every part as it is and replaces only the properties.
- D3: formulas are not calculated; Excel does it when it opens the file. No XLSB, no files with a password.
- D4: `ZipArchiveMode.Update` of .NET is not used: it damaged a valid workbook whose local headers have no lengths, without an error.
- D5: `Save` refuses with `InvalidOperationException` what Office would repair (names, merged cells that meet, widths, lengths).

## Checks

| Check | Result (2026-12-27 and 28, Linux x64) |
|---|---|
| 479 workbooks: text of the cells against LibreOffice | 443,775 of 445,310 the same; the rest are explained in `tools/conformance/office_generate.py` |
| 193 documents and 169 presentations against python-docx and python-pptx | the same, but for the differences listed there |
| saved copies in Microsoft's Open XML SDK validator | no error of a kind the original does not have |
| saved copies opened by LibreOffice | all open |
| number formats against SheetJS's tables | right, but for seven that Excel shows otherwise or that say nothing |
| corpus of 210 files, committed (ClamAV: nothing found) | 19 tests, 0 failed |
| unit tests, with analysers | 127 run, 0 failed |
| fuzz `office-read` | 25 minutes, 9,350,248 inputs, no finding (at `ea55692e4d`; two fixes to the target before it) |
| Office itself, Windows, macOS, Arm, the NativeAOT app with 345 checks | not run |

## Review

- An automated security review of the first commits: eight findings, fixed in `617c796871` with five neighbours.
- One independent review of the module: 15 findings, all real, fixed in `94c449fcce` with a test each.
- Fuzzing found two defects (`913ec4927f`, `b5e3dfe691`): damaged letters named by the wrong exception, and parts without a name.
- A later automated security review: one finding, fixed in `a6dea7a92b`. The campaigns after that found only that the target compared too strictly: a copy leaves out cells that hold nothing but a formula leading out of the file (`87c1d974bb`, `3d6b835061`).
