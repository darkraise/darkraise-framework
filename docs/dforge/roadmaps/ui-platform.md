# UI platform — roadmap

**Product:** a faster Darkraise UI framework that runs natively on Windows, Linux and macOS from one control library, for the apps built on darkraise-framework and their users
**Spec:** docs/dforge/specs/2026-12-04-ui-platform-design.md
**Non-goals:** mobile, WebAssembly, bundled third-party native libraries, X11, a rewrite in Rust or bindings to Rust crates, an immediate-mode API, changes to WpfEx, a GPU backend for Windows other than Direct2D

| M | Name | Exit criteria | Register | State | Note |
|---|---|---|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved | docs/dforge/registers/2026-12-04-m0-ui-platform-discovery.md | open | - |
| M1 | Foundations | start gate confirmed; architecture recorded; counters, fixed scenes and the ratchet run in CI; budgets set; gates declared | docs/dforge/registers/2026-12-04-m1-ui-platform-foundations.md | open | - |
| M2 | Windows frame pipeline | every fixed scene meets its budget on Windows through the scene pipeline; captures unchanged | docs/dforge/registers/2026-12-04-m2-windows-frame-pipeline.md | open | - |
| M3 | Core and NativeAOT performance | every listed core module has a benchmark row at its ratio or ruled; app profile budgets met; every project NativeAOT-compatible or listed JIT-only | docs/dforge/registers/2026-12-04-m3-core-nativeaot-performance.md | open | - |
| M4 | Platform separation | ratchet at zero outside the platform folders; no native EDIT control; suites green and captures unchanged, still one assembly | docs/dforge/registers/2026-12-04-m4-platform-separation.md | open | - |
| M5 | Portable assembly and software renderer | the portable assembly has no native import; consumers build on the split; demo pages render through the software renderer on the Linux pool within tolerance | docs/dforge/registers/2026-12-04-m5-portable-assembly-software-renderer.md | open | - |
| M6 | Linux | every demo page runs natively on Wayland with input methods, clipboard and popups | docs/dforge/registers/2026-12-04-m6-linux.md | open | - |
| M7 | macOS | every demo page runs natively on macOS with input methods, clipboard and popups | docs/dforge/registers/2026-12-04-m7-macos.md | open | - |
| M8 | Accessibility | every demo control exposes semantics; the three adapters pass their automated client checks | docs/dforge/registers/2026-12-04-m8-accessibility.md | open | - |
| M9 | GPU backends | Vulkan and Metal render the demo within tolerance and fall back to the software renderer | docs/dforge/registers/2026-12-04-m9-gpu-backends.md | open | - |
| M10 | Hardening | budgets met on three systems or ruled; input review resolved; documentation complete; UI suites in CI on three systems | docs/dforge/registers/2026-12-04-m10-ui-platform-hardening.md | open | - |
| M11 | Release | demo published with NativeAOT for three systems from a tag; every consuming app green on it; changelog and handover | docs/dforge/registers/2026-12-04-m11-ui-platform-release.md | open | - |
