# Judge on F41-F59, 2026-12-22

I changed nothing and ran no builds or tests. My one script is `/var/tmp/claude/claude-0/s/993545204046/scratchpad/review4/raw.py`, which dumps the TIFF directories. A second script, `ext.py` beside it, decodes the embedded JPEGs with Pillow.

**F41 confirmed** (Medium). `ReadIfd` accepts a count of 0 and charges nothing for it. The chain cap exists only in `ReadChain`, which D2 bypasses. The current WIC path does check: `WicDecoder.cs` has `if (frames > limits.MaxFrames)`. Remedy: throw `ImageLimitExceededException` when the walk passes `MaxFrames`, as ICO does. This works and also bounds the offset set. Add a test to A7.

**F42 confirmed** (Medium). The numbers hold: 268,435,456 entries × 16 bytes is 4 GiB.
- Refusing tile sides that are not multiples of 16 is the wrong fix, because libtiff reads them with a "Nonstandard tile width" warning.
- Smallest remedy: before allocating, charge 16 bytes per strip or tile to `MaxDecompressedBytes`, together with the page's own bytes.
- Do not use `MaxMetadataBytes`. A 268-megapixel page of 16x16 tiles already uses all of its 16 MiB, and a planar one would be refused.

**F43 confirmed** (Medium). The thumbnail target is premultiplied BGRA, so `ChooseFormat` returns Lab and `Begin` throws `CodecUnavailableException`.
- **The remedy works only with a condition.** Applied unconditionally, it would change JPEG XL, which offers 8-bit, 16-bit and `Float16` rows beside a `Float32` native format. The rule must be, in this order:
  1. The target, if it is offered.
  2. The native format, if it equals the target or `PixelConverter.CanConvert(native, target)`.
  3. Otherwise, the first offered format `f` that converts to `_selectTarget(f)`.
  4. Otherwise, the native format.
- **No other codec changes today.** Step 3 is reached only where `Begin` throws now. JPEG XL's CMYK with alpha offers only other CMYK-with-alpha formats, so it still ends at native. The assertions in `ConvertingSinkTests` still hold.
- **What the codec offers.** Beside Lab, offer the RGB format of the same depth first: `Rgb8` for 8-bit Lab, `Rgb16` for 16-bit. If `Rgb8` came first, a 16-bit Lab document would open at 8 bits.
- **Fuzz targets.** Only `serving` hashes `ConvertingSink.cs`, through the folder `src/Darkraise/Imaging/Codecs`. That campaign is already voided by this plan.

**F44 confirmed** (Medium). `AvifEncodeTarget.cs:167` hashes `ServingEncoderTable.cs`, and so does the last ledger line. No other target hashes a file the plan changes. Remedy: add `avif-encode` to the `take` list and correct the two sentences. The branch nightly already runs every target, so no extra run is needed.

**F45 refuted** as a loss on Windows. The WIC path does not give 16 bits for every source deeper than 8.
- **What the code does.** `WicMetadata.IsDeep` accepts four formats only: 48bppRGB, 64bppRGBA, 64bppBGRA and 64bppPRGBA. Its comment says any other source "simply falls to the 8bpc path (precision loss, never a crash)". `WicCodec`'s summary overstates this.
- **Effect on TIFF.** Float and 32-bit integer files that WIC reads therefore already open as `Bgra8`. By the same list, 16-bit gray TIFFs open at 8 bits today and gain depth from the portable codec.
- **Effect of the proposed two lines.** They would turn every PFM and every float, HDR or deeper-than-16-bit JPEG XL document into a 16-bit one, at twice the tile memory. I found no test that pins the depth of such a document. Leave the change out of this epic.
- **Not checked.** From memory, WIC treats float pixels as linear when converting to 8 bits, while `PixelConverter` does not. Tones of float TIFFs may differ, and only the Windows dispatch can show it.

**F46 confirmed** (Medium). No existing channel fits.
- `ImageInfo` has only `Warnings`, `DecodeWarning` is defined as a recovery from damage, and `BuildWarnings` maps every one to `RecoveredCorruptData`.
- None of the `ImportWarningKind` values fits either, and adding one would need a new public field to carry it.
- Remedy: delete `tiff.extra-sample-ignored`, drop the sample silently, and state it in the README. JPEG XL's extra channels are the precedent: a plain decode reports nothing, and the README documents them.

**F47 confirmed** (Medium). The complete-stream form can go to `JpegDecoder.Decode(byte[], …)` as a copied range, without editing `Codecs/Jpeg`. The colour rules also resolve these component ids (1,2,3 and 0,1,2) to YCbCr.
- **Repository samples that have the form:**

  | File | First directory | Decodes |
  |---|---|---|
  | `raw-arw.arw` | complete stream, 1616x1080 | yes |
  | `raw-cr2.cr2` | complete stream in one strip, 1936x1288 | yes |
  | `raw-pef.pef` | CFA; the complete streams are pages 2 and 3 | page 3 does (page 2 not tried) |
  | `raw-orf.orf` | not claimed by the signature; its complete stream is page 2 | not tried |

- **Files the change does not help.** A PEF stays refused, because its first page is. NEF and DNG have a 160x120 uncompressed first page either way.
- **The trimmed files are stand-ins.** The previews in `arw-trimmed.arw` and `cr2-trimmed.cr2` are 8x8 gray JPEGs, so they prove nothing about pixels.
- **libtiff's samples.** Only `smallliz.tif` has the form, and it decodes. `ojpeg_chewey` has a header with no scan. The three zackthecat files have only tables. The plan's "one of five" is right.
- **Extra rules if it is accepted:**
  - Require the range to hold an SOS, not just JPEGInterchangeFormat.
  - Prefer that range over the strip.
  - Take a missing width, height, depth and photometric from the frame. The ARW first directory has none of these tags, and the CR2 lacks photometric and SamplesPerPixel.
- **Smallest remedy.** Keep the refusal, but replace "rare today" with these facts in decision 1. State in D19 that a CR2, ARW or PEF is refused through the registry and that a NEF or DNG shows as 160x120.

**F48 confirmed** (Medium). The sizes are right, and 75 KB is at the limit, not over it. The proposed split works. Put regions, pages, the registry and the pinned tests in the second half, and give CCITT (115 KB by the plan's own figures) its own session.

**F49 confirmed** (Medium). `SkipWhen` also hides the mismatching hashes, because its message holds only the build numbers. Dropping the skip rule works.
- Record only the three TIFF hashes on the Linux host, and keep the PNG and JPEG ones. A Lanczos hash differs between Linux and Windows, so re-recording the whole file there would break `png8-lanczos-long-edge-100`.
- The `ShouldSkip` theory and the recorded build number go too.

**F50 confirmed** (Low). R21 names no regions, and `NativeRegionDecode` is declared but never used. Remedy: drop the flag and the counting-source test, and keep D2a. `DecodeFrames` is still documented to crop each frame to `Region`, so a cropping sink must stay.

**F51 confirmed** (Low). libtiff registers both codes to the same decoder. Read 32946 as Deflate and add one generated case.

**F52 confirmed** (Low). `CodecRegistry.Find` picks by capability, so a decode-only `WicTiffCodec` above the default priority still leaves encoding to `TiffCodec`. The cost is that `AddWindowsCodecs()` on a builder without the portable codec no longer writes TIFF. It belongs in decision 2.

**F53 confirmed** (Low). `Known` has no premultiplied entry, and `info.PixelFormat == expected` is exact. `strike.tif` in the nightly set needs it as well.

**F54 confirmed** (Low). Say "skipped as not generated or not fetched", which are the runner's two messages.

**F55 confirmed** (Low). The file is RGB with InkSet 34. Limit the rule to photometric 5.

**F56 confirmed** (Low). The libtiff quote is right. Keep D5, and name the difference in decision 2 and the README.

**F57 confirmed** (Low), but narrower than written. The resolution is lost only when the file has no other metadata tag, because the EXIF block otherwise keeps it and the IFD0 allowlist writes it. This is `WicTiffCodec`'s behaviour today. One README sentence is enough.

**F58 confirmed** (Low). The planning rule says a minute at most. Name one short filter per phase and move the full conformance and `MemoryProbeTests` runs to Gates.

**F59 confirmed** (Low). The repository goes both ways: PNG refuses truncated data, while BMP, TGA, PNM, QOI, GIF and WebP recover with a warning. Keeping the refusal is defensible, so the smallest remedy is to state the reason in D10 and the README.

**Lenses that need a further round: none.** The remedies above can be checked by reading the changed lines. If the owner chooses to accept complete-stream compression 6, reread D3, D9, D15 and D16 under design and verification, because that adds an input path the panel has not seen.
