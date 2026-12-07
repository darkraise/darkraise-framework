# Simple formats: BMP, ICO, TGA, PNM, QOI

**Source:** roadmap (M2 register #5 and #13; portable media stack R20)
**Covers:** docs/dforge/specs/2026-12-07-simple-formats-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R20 BMP decode and encode: every header version, RLE | - | A1, A2, A4, A5, A18 | open | - |
| 2 | R20 ICO/CUR decode and encode | - | A6, A7, A14, A19 | open | - |
| 3 | R20 TGA decode and encode | - | A8, A20 | open | - |
| 4 | R20 PNM/PAM/PFM decode and encode | - | A9, A20 | open | - |
| 5 | R20 QOI decode and encode | - | A10, A21, A33 | open | - |
| 6 | M2 register #13: BMP gets a registered fuzz target, and the RLE first-pass scan and per-band re-walk (BmpCodec.cs:366-370, :387) check the cancellation token | - | A15, A25, gate 7 | open | - |
| 7 | BMP OS/2 Huffman 1D compression: refused with UnsupportedFormatException until M4's CCITT decoder (R23) exists | - | - | deferred | spec Decision 15 |
| 8 | 64-bit BMP: refused with UnsupportedFormatException | - | - | deferred | spec Decision 15 |
| 9 | TGA image types 32 and 33: refused with UnsupportedFormatException | - | - | deferred | spec Decision 15 |
| 10 | Editor Export As panes for BMP, ICO, CUR, TGA, PNM and QOI | - | - | deferred | spec Decision 11: API only, a later UI epic, as the GIF and WebP epics deferred theirs |
| 11 | PNM encode with a maxval other than 255 or 65,535 | - | - | deferred | spec Decision 15 |
