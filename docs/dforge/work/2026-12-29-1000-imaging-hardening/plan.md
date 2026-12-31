# Hardening of the media stack

**Asked:** Wave N of the media programme (R2 to R7): fuzz campaigns, performance, notices, documentation, and every check of the stack once.

**Branch:** `feat/imaging-transcode`, the top of the stack. Pushed with `master` on 2026-12-31; Linux and Windows are green on CI since `dd3ab9b332`, macOS and Arm wait for the nightly run.

## Decisions

- D1: an hour for each target, the floor of gate 4, and not the 24 hours of decision 30, which counted on hosted runners. A target runs again only when its code changes. 24 hours for each stay possible after the release.
- D2: no benchmark rows for the new modules. A row needs a native program that does the same work and runs on a hosted runner only. What each module costs beside FFmpeg, PDFium, libvpx and the others stands in its own record.
- D3: the rule that every public member is described (CS1591) stands in the root `.editorconfig` for the modules of this programme. In a file of its own it would ask for a native check for each folder below (`ModuleGuardTests`); these modules have one as a whole, and their tests run natively in `darkraise-core-tests`.
- D4: the older classes of `Documents/Epub` (about 350 members) are left undescribed, because they mirror the files of the format.

## Done

- The packages did not carry `THIRD-PARTY-NOTICES.md`, though the licences of the ported code ask for their texts beside the binaries. They do now (`Every_package_carries_the_notices`; seen in a packed `Darkraise.2.0.0.nupkg`).
- `Imaging/Formats` and the exceptions of `FileFormatException.cs` are described; the README of Win32UI has a section on the image engine.
- Thumbnails of turned photographs lay on their side. They stand upright now, and thumbnails kept from before are drawn again.
- A small Ogg file made of nothing but starts of pages could keep a core busy for long; it counts as damaged after 4,096 of them.
- The temporary files of a ladder could be read by other users of the machine.
- Guards that only the whole suite reaches had fallen behind the stack: six in the first full run of the push set.
- `RawPreviews.Draw` measured every distinct preview of a raw file, up to 61 of them, each with as much packed metadata as a file may hold; it looks at the first sixteen now. The wrap of WebP's animation time needed nothing: only differences are used, and those are right across it.
- Fuzzing: a damaged Vorbis stream gave samples that are no numbers (`sound-decode`), and an Ogg or FLAC file behind two ID3 tags was taken for MP3 (`audio-tags`).
- Fuzzing, the other eight of ten findings in 68 targets:
  - `media-read`: MP4 files with impossible times threw an undocumented exception;
  - `office-read`, `book-read`: titles that a written file could not give back, those of only spaces among them;
  - `font-subset`: glyphs without a side bearing in the font moved sideways in the subset;
  - `pdf-draw`: the squares that curved patches are cut into were not counted against a limit;
  - `graphics-canvas`: a dashed line drawn in bands differed from the same line drawn at once;
  - `vorbis-decode`: in a chained Ogg file with a damaged page, a seek gave other sound than playing. Such a file is read once in
    full when it is opened now, and the limit of tracks holds for each of its parts;
  - `pdf-signature`: only the check was too strict, for files that had to be repaired.
- Fuzzing, the second and third round:
  - `office-read`: control characters that XML does not have were read from Office files and could not be written back;
  - `pdf-draw`: the dashes of lines were not counted as work, in SVG neither, and a pattern tile of great height threw an
    undocumented exception;
  - `pdf-read`: a damaged file whose catalog calls itself an object stream lost its pages when it was written anew;
  - `vorbis-decode`: a packet behind a gap was blended with the one before the gap, and a repeated page let the next part of a
    chained file begin too early.
- Vorbis files had a decoder path of their own beside the one of media files, and the two disagreed on damaged files. There is one now.
  10,000 files with shuffled, lost and changed pages were made to compare playing with seeking: the 7,590 that could be read agree. A
  smaller form of this is a test. `AudioLimits.MaxPages` had nothing left to limit and is gone.
  - `office-read` and `media-read` also stopped at faults of their own checks: a part name longer than ZIP holds, and 16,000 empty
    packets copied into every container.
- The corpora of the campaigns are not committed, because each unit in them would be a test that runs with every push. The ledgers and the
  files that failed are. Six targets had no committed input at all, so that a push replayed nothing for them; they have their first seeds.
- The floors of the test counts in the workflows were far below the real ones; raised.

## Checks

Linux x64. The full push set by `tools/gates/local_run.py`; missing tools (`pkg-config`, `cmake`, `nasm`) come from a private folder through `--tools`.

| Check | Result |
|---|---|
| Push set at `c02a1ac4f4` | all jobs passed but `tools` and `test (1)`: a new minimum not in its register, and two guards of the fuzz harness. Run again at `d16bba8e1b`: both passed |
| Sweep set at `d16bba8e1b`: `corpus`, `serving-memory` | `serving-memory` passed. In `corpus` every test passed, but raw.pixls.us did not answer, so that the full set of camera raw files was not there; to be run again |
| Push set and `serving-memory` at `e5061cbe27` (2026-12-31, with the book pages, KFX and `master` of 2026-12-30) | all passed. `serving-memory` failed once before: a WebP row measured too high on a busy machine and passed when run again, and a test of the meter was 8 KB short in one run of five, which it now allows. raw.pixls.us did not answer for ten hours, so `corpus` still waits |
| Strict builds at `c02a1ac4f4` | .NET 10 for the core, and .NET 11 for six projects: clean |
| Asset sweep (gate 17) over 28,592 files | no crash, no hang; 4,321 of the refused files are pointers of Git LFS, 8 others are damaged or unusual on purpose |
| Campaigns of 68 targets, an hour each | clean at the present code, after five rounds; the floor of gate 4 is met for all 97 targets |

## Decided

- The package says `MIT` as its licence, while it holds files under other ones, CDDL-1.0 among them. The owner kept that on 2026-12-31: the notices in the package name the others.
