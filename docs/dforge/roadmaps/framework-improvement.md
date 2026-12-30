# Framework improvement — roadmap

**Start from:** `docs/dforge/plans/2026-12-27-framework-roadmap.md`, the one roadmap since 2026-12-27; this file is the detail behind it.

**Product:** a correct, faster Darkraise framework that runs natively on Windows, Linux and macOS from one control library, for the apps built on darkraise-framework and their users
**Spec:** docs/dforge/specs/2026-12-06-framework-improvement-design.md
**Non-goals:** building any of the six planned apps, mobile, WebAssembly, bundled third-party native libraries, X11, a rewrite in Rust or bindings to Rust crates, an immediate-mode API, changes to WpfEx, a GPU backend for Windows other than Direct2D, new data-module features

| M | Name | Exit criteria | Register | State | Note |
|---|---|---|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved | docs/dforge/registers/2026-12-06-m0-framework-improvement-discovery.md | closed | audit 2026-12-06 65b949d: 3 MET, 0 deferred; gates 1-2 checked, code gates n/a (documents only) |
| M1 | Foundations | architecture recorded; counters, fixed scenes and the ratchet run in CI; Windows captures come from CI; budgets set; gates declared | docs/dforge/registers/2026-12-06-m1-framework-improvement-foundations.md | closed | audit 2026-12-12 e07d37d: 51 MET (2 by owner ruling), 10 deferred; gates 1-13 green |
| M2 | Core defects | every confirmed core defect has a regression test that failed before its fix, or an owner ruling | docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md | open | audit 2026-12-30 60093f0: exit criterion met; gate 12 waits for the owner on one native constant, gate 14 for a green nightly or a ruling |
| M3 | Windows frame pipeline | every fixed scene meets its budget on Windows through the scene pipeline; captures unchanged | docs/dforge/registers/2026-12-06-m3-framework-improvement-windows-frame-pipeline.md | open | - |
| M4 | Win32UI controls | every confirmed Win32UI defect fixed with its regression test or ruled; the grid, code document and tree costs measured before and after | docs/dforge/registers/2026-12-06-m4-framework-improvement-win32ui-controls.md | open | - |
| M5 | Core and NativeAOT performance | every listed core module has a benchmark row at its ratio or ruled; every core cost finding measured before and after; app profile budgets met; every project NativeAOT-compatible or listed JIT-only | docs/dforge/registers/2026-12-06-m5-framework-improvement-core-nativeaot-performance.md | open | - |
| M6 | Platform separation | ratchet at zero outside the platform folders; no native EDIT control; suites green and captures unchanged, still one assembly | docs/dforge/registers/2026-12-06-m6-framework-improvement-platform-separation.md | open | - |
| M7 | Portable assembly and software renderer | the portable assembly has no native import; consumers build on the split; demo pages render through the software renderer on Linux CI within tolerance | docs/dforge/registers/2026-12-06-m7-framework-improvement-portable-assembly-software-renderer.md | open | - |
| M8 | Linux | every demo page runs natively on Wayland with input methods, clipboard and popups | docs/dforge/registers/2026-12-06-m8-framework-improvement-linux.md | open | - |
| M9 | macOS | every demo page runs natively on macOS with input methods, clipboard and popups | docs/dforge/registers/2026-12-06-m9-framework-improvement-macos.md | open | - |
| M10 | Accessibility | every demo control exposes semantics; the three adapters pass their automated client checks | docs/dforge/registers/2026-12-06-m10-framework-improvement-accessibility.md | open | - |
| M11 | GPU backends | Vulkan and Metal render the demo within tolerance and fall back to the software renderer | docs/dforge/registers/2026-12-06-m11-framework-improvement-gpu-backends.md | open | - |
| M12 | API polish | every listed API gap confirmed against the code, then closed or ruled | docs/dforge/registers/2026-12-06-m12-framework-improvement-api-polish.md | open | - |
| M13 | Shared modules | each module passes its own discovery, then its own acceptance; storage first | docs/dforge/registers/2026-12-06-m13-framework-improvement-shared-modules.md | open | - |
| M14 | Data and imaging findings | the data and media programmes have finished; every data and imaging finding of the audit fixed, measured or ruled | docs/dforge/registers/2026-12-06-m14-framework-improvement-data-imaging-findings.md | open | - |
| M15 | Hardening | budgets met on three systems or ruled; input review resolved; documentation complete; UI suites in CI on three systems; every regression test and benchmark row in CI | docs/dforge/registers/2026-12-06-m15-framework-improvement-hardening.md | open | - |
| M16 | Release | demo published with NativeAOT for three systems from a tag; every consuming app green on it; changelog and handover | docs/dforge/registers/2026-12-06-m16-framework-improvement-release.md | open | - |
