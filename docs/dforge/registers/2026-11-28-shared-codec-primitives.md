# Shared codec primitives — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R12)
**Covers:** docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R12 Shared primitives exist once: bit readers and writers, Huffman and arithmetic coders, LZW, SIMD DCT/IDCT, colour-conversion kernels, and container parsers for TIFF IFDs, RIFF and ISOBMFF/HEIF boxes. | docs/dforge/plans/2026-11-28-shared-codec-primitives.md | A1-A19, A21-A24, A30-A32 | verify | A12 (arm64), A24, A30, A31 owe the hosted macOS/Windows dispatch (row 5) once billing is restored |
| 2 | IFD writer only (owner, 2026-11-28: build the IFD writer now because two M2/M5 epics share it) | docs/dforge/plans/2026-11-28-shared-codec-primitives.md | A20 | done | - |
| 3 | Containers, 1 h each (owner, 2026-11-28: tiff-ifd, riff and isobmff fuzz targets, each proven by a 1-hour dispatch) | docs/dforge/plans/2026-11-28-shared-codec-primitives.md | A25, A26 | done | - |
| 4 | 128 + 256, bench at v3 (owner, 2026-11-28: scalar, Vector128 and Vector256 paths; darkraise-bench publishes at IlcInstructionSet=x86-64-v3; the README tells AOT consumers to do the same) | docs/dforge/plans/2026-11-28-shared-codec-primitives.md | A12, A27-A29 | verify | A12 arm64 owes the hosted macOS dispatch (row 5) once billing is restored |
| 5 | A12 (arm64), A24, A30, A31 unproven on macOS/Windows | - | - | deferred | final review residual: hosted jobs refused over account billing (dispatches 46153687020 on 39abd312 and 46176135680 on a154b0ad); rerun ci.yml workflow_dispatch windows=true macos=true on the branch head once billing is restored |
| 6 | DstAnimScmlAcceptance.a16 fails on corpus dispatches without a modder checkout | - | - | deferred | final review residual: pre-existing; needs a skip when the modder root is absent, or the checkout on the pool; unrelated to shared-codec-primitives |
