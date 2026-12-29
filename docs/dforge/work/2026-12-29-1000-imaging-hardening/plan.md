# Hardening of the media stack

**Asked:** Wave N of the media programme (R2 to R7): fuzz campaigns, performance, notices, documentation, and every check of the stack once.

**Branch:** `feat/imaging-transcode`, the top of the stack. Nothing is pushed (owner, 2026-12-26): Linux is checked here, and Windows, macOS and Arm wait for one CI run at the end.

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

## Checks

Linux x64. The full push set by `tools/gates/local_run.py`; missing tools (`pkg-config`, `cmake`, `nasm`) come from a private folder through `--tools`.

| Check | Result |
|---|---|
| Tests of the core as a native program, without the files of Git LFS | 8,107, of which 14 failed for want of those files |
| Push set at `83ebf27a21` | running |
| Campaigns of 68 targets | running since 2026-12-29 10:35 |

## Open

- `RawPreviews.Draw` looks at every distinct preview under the full limits: 61 previews with 15 MiB of packed XMP each cost 1.5 s and 2.9 GB of short-lived memory.
- The package says `MIT` as its licence, while it holds files under other ones, CDDL-1.0 among them. The notices say so; whether `PackageLicenseExpression` should is the owner's choice.
