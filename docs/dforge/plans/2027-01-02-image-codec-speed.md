# Image codec speed: WebP first, then the other formats

**Approved:** by the owner on 2027-01-02, and started the same day.
**Why:** an application of the owner uses WebP, and found it much slower than libwebp.
**Branch:** `feat/webp-speed` in `../darkraise-framework-imaging`; a branch of its own for each later part.

## What was measured (2027-01-02, one core, `feat/imaging-speed`, libwebp 1.6.0 with SIMD)

736 pictures in seven groups: photographs (CLIC 2020, gb82), cuts of them of 256 x 256, screenshots, and drawings with transparency (Noto
and OpenMoji) at 512, 128 and 48 pixels. Quality 75, effort 4. Measured on up to 20 of each group, as times libwebp's time. The host was
shared, so small differences mean nothing.

| Group | First picture of a process, encoding | First 20, lossy encoding | Warm: lossy encoding | lossless encoding | lossy decoding | lossless decoding |
|---|---|---|---|---|---|---|
| Drawings 48 | 31 to 65 | 39 | 11.2 | 3.3 | 1.2 | 1.2 |
| Drawings 128 | 15 to 30 | 14 | 3.5 | 5.5 | 1.0 | 1.6 |
| Drawings 512 | 8 to 28 | 2.9 | 2.2 | 1.6 | 3.5 | 3.2 |
| Photographs 256 | 14 to 33 | 15 | 1.9 | 1.9 | 2.7 | 3.4 |
| Photographs, small | 6 to 24 | 9 | 2.0 | 1.3 | 2.7 | 2.1 |
| Photographs, 2 MP | 4 to 17 | 7 | 1.7 | 1.4 | 3.4 | 1.4 |
| Screenshots | 5 to 12 | 4.8 | 2.0 | 1.7 | 3.3 | 2.7 |

"Warm" is the least pass within five seconds in the runtime's default mode. The first picture that is decoded takes 33 to 250 ms, where
libwebp takes 0.1 to 56. The benchmark rows of CI (768 x 512, long warm) say 1.4 to 2.1 and show neither problem.

## Causes that are known

- **The first pictures** wait for the runtime to compile the codec, and then run its unoptimised form.
- **Small pictures pay for large tables.** A third of the time of a lossy drawing of 48 pixels is the filling of a hash table made for any
  size (`Vp8LHashChain.Fill`).
- **Lossless encoding:** half of the time of a drawing of 128 pixels is two sums of entropies, one number at a time
  (`Vp8LEntropy.GetCombinedEntropyUnrefined`, `CombinedShannonEntropy`).
- **Lossy decoding:** a quarter is the reading of coefficients, and a seventh the allocation of buffers (`AllocationHook.Allocate`).

## Rules

- Encoders write the same bytes and decoders give the same pixels, without vectors, with 128 bits and with 256. The pinned hashes stay.
- A change counts when the whole set gains, not one picture. Peak memory does not grow by more than a tenth.
- One fuzz run of what changed and one CI run a part, at its end. The owner approves each push of `master`.

## Part 1: WebP

1. **A benchmark that shows the problem.** The seven groups beside libwebp, with the first picture, the first 20 and the warm time. The
   pictures are fetched by pinned hash and are not committed. The first-picture figure joins the benchmark rows of CI.
2. **Small pictures:** tables of the size of the picture, and buffers that are used again. Goal: at most 2 times libwebp for each group.
3. **Warm speed**, the largest gap first: entropies, coefficients, allocations, filters. Goal: at most 1.5 for each group, 1.3 in the mean.
4. **First picture:** less to compile on the way to one picture, kernels that need no second compilation, and then compiled code in the
   package. Compiling the whole library ahead took the first lossy decode of a photograph from 85 to 28 ms and the encode from 328 to
   195, but the file from 27 to 66 MB. To settle: whether the codecs alone can be compiled ahead. Goal: a third of today's first
   picture. A larger package is the owner's decision.
5. **Several cores:** what libwebp does with `thread_level`, and a batch of pictures at once. The bytes do not depend on the threads.

## Part 2: the other formats

The same groups and the same three figures for JPEG, PNG, AVIF, JPEG XL, GIF, TIFF and HEIC, then the largest gap first. From CI on
2027-01-02, over 2 times native: AVIF encoding (2.1 to 2.3) and decoding (2.2), JPEG encoding (2.3), JPEG XL decoding (2.0).

## Part 3: that it stays so

Limits in CI for the first picture and the warm time of each format, as ratios to the native library, wide enough for a shared runner.

## Log

- 2027-01-02: measured and written.
- 2027-01-02: Part 1, warm speed. Same bytes and pixels on 1,210 encodes and decodes at three vector widths. Times libwebp's, on a shared
  host:

  | Group | Lossy encoding | Lossless encoding | Lossy decoding | Lossless decoding |
  |---|---|---|---|---|
  | Drawings 48 | 1.4 | 1.3 | 1.0 | 1.5 |
  | Drawings 128 | 1.5 | 1.3 | 0.9 | 1.3 |
  | Drawings 512 | 1.5 | 1.4 | 0.9 | 1.2 |
  | Photographs 256 | 1.5 | 1.8 | 1.5 | 1.1 |
  | Photographs, small | 1.5 | 1.4 | 1.6 | 1.2 |
  | Photographs, 2 MP | 1.5 | 1.3 | 1.2 | 1.0 |
  | Screenshots | 1.4 | 1.3 | 1.5 | 1.2 |

- 2027-01-02: Part 1, first picture of a process: small photograph, lossy decoding 87 to 46 ms and encoding 291 to 152. The loops over
  pixels are compiled fully at once (`AggressiveOptimization`), where they ran unoptimised for seconds. An application that publishes with
  `PublishReadyToRun` gets 26 and 63, and the package needs no change for it.
- 2027-01-02: The benchmark of the groups moves to Part 3, with the limits: the rows of CI run a program compiled ahead, which has no first
  picture to show.
- 2027-01-02: Part 2, first round, on `feat/codec-speed-2`. Files and pixels as before. Warm times as times the native library's (libjpeg-turbo,
  libpng, libjxl, libaom and the reference QOI code, one core, a shared host: read them as rough):

  | Work | Before | After |
  |---|---|---|
  | JPEG encoding | about 4.4 | 1.5 to 1.7 |
  | JPEG decoding | 2.1 | 0.8 to 1.3 |
  | JPEG, progressive encoding / decoding | 1.6 / 1.8 | 0.9 to 1.0 / 1.2 to 1.5 |
  | PNG decoding | 1.3 | 0.8 to 0.9 |
  | JPEG XL decoding, lossy | 3.0 | 2.3 to 2.8 |
  | JPEG XL, lossless decoding / encoding | 1.9 / 1.8 | 1.5 to 1.6 / 1.1 to 1.5 |
  | TGA encoding | 1.7 | 0.8 |
  | QOI decoding | 1.9 | 1.3 |

  The first picture of a process: JPEG decoding 569 to 124 ms, encoding 541 to 81; lossy JPEG XL decoding 1,022 to about 320.
- Left above 1.5 times: AVIF encoding (2.1 to 2.5) and decoding (2.2 to 2.9), lossy JPEG XL decoding, putting a JPEG into JPEG XL (2.1 to
  2.5), JPEG at an eighth of its size (2.1), GIF encoding (1.9). AVIF's time lies in dozens of small routines, none over an eighth of it.
