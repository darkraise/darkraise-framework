# UI platform — product spec

**Written 2026-12-04** from a research session and a discovery interview with the owner (§11). darkraise-framework
`master` at `c2af12125`.

**Status: registered, not started.** No epic of this programme begins before the owner confirms the start gate (R1):
the other projects' and modules' branches merged back into `master`.

**Execution strategy:** sequential — one epic at a time in the workspace `../darkraise-framework-ui-platform` on
`feat/ui-platform`, each epic its own spec and plan.

## 1. Problem

`Darkraise.Win32UI` is about 220,000 lines and runs only on Windows. Two things hold it back.

**Frame cost.** A layout request re-measures whole subtrees, every text measurement builds a new DirectWrite layout,
and every paint clears the window and walks the tree into a legacy `ID2D1HwndRenderTarget`. The one measurement on
record (`docs/dforge/notes/2026-11-27-many-cards-lag.md`) puts a 50-card launch at 55 to 60 seconds, 97.5% of it
window-level layout and 0.40% paint.

**Platform binding.** Layout (67 files), builders (56) and binding, MVVM, input and forms (18) contain no native call.
The binding sits in 61 of 537 control files, in `Core` and in the Direct2D backend: `Window.cs` and the `Control` base
own window handles, popups position themselves in screen coordinates, `TextBox` and `Textarea` wrap a native `EDIT`
control, and 125 text measurements in 58 files reach DirectWrite through one static. The controls expose nothing to
screen readers.

Rust's native GUI toolkits show the shape that fixes both: a recorded scene between controls and renderer, and the
platform split into small replaceable layers (windowing, rendering, text, accessibility), with a CPU renderer as a
first-class backend.

## 2. Users and their top tasks

- **Apps on the framework** (darkraise-modder, darkunel, darkfoto, sourced, automator, darkminal, doment, darkbrary):
  stay responsive with large control trees; run on Linux and macOS without a second UI codebase.
- **Their end users:** an interface that does not lag, works with input methods and screen readers, and behaves as a
  native app on each system.
- **The owner as developer:** write a control once; test UI on the Linux CI pool without a window.

## 3. Success measures

- **Performance:** budgets are set from measured baselines, not guessed. M1 builds permanent counters and fixed
  scenes; the owner sets each scene's budget when M1 closes (R6); M2 meets them on Windows (R15) and M10 on three
  systems (R55).
- **Portability:** the Win32UI Demo, with every control, runs natively on Windows, Linux and macOS (R39, R45, R59).
- **Native:** every project is NativeAOT-compatible or listed as JIT-only with its reason (R21); the demo's startup
  time and binary size meet owner-set budgets (R20).

## 4. Non-goals

- Mobile (Android, iOS) and the web (WebAssembly).
- Bundled third-party native libraries (Skia and the like).
- X11: Linux means Wayland.
- A rewrite in Rust, or bindings to Rust crates.
- An immediate-mode API: the control tree stays retained.
- Changes to `Darkraise.WpfEx`.
- A GPU backend for Windows other than Direct2D.

## 5. Constraints

- **Operating system libraries only** (owner, 2026-12-04): Direct2D and DirectWrite on Windows; AppKit, Core Graphics,
  Core Text and Metal on macOS; Wayland, xkbcommon and Vulkan on Linux. Nothing is bundled.
- **Core stays zero-dependency** and free of native imports (`CorePortabilityTests`).
- **NativeAOT** for everything this programme adds; trim or AOT warnings fail the build.
- **Target framework** `net10.0` until R18 rules otherwise.
- **No real window in tests** beyond the three owner-approved exceptions in `CLAUDE.md`.
- **The `Darkraise.Win32UI` assembly and namespaces keep their names through M4**; the split and any rename are M5's.
- **External dependency:** the managed text backend (R33) uses the fonts and shaping of the portable media stack
  programme. That programme is run elsewhere and is not planned or changed here.
- **Every visual change is captured** in dark and light before it is reported done.

## 6. Requirements

Each is checkable by a test, a script or a demo, and belongs to exactly one epic (§8).

### Foundations

- **R1** The owner has confirmed that the other projects' and modules' branches are merged into `master`, and the
  workspace branch is synced with that `master`, before any other epic starts.
- **R2** A record in `docs/dforge` names the layers (portable UI, platform contracts, backends), every contract and
  what it replaces, approved by the owner.
- **R3** Win32UI reports layout, record, paint and present time per frame through a permanent counter that costs
  nothing measurable when switched off.
- **R4** A script runs at least three fixed scenes (the 50-card worst case, a long-list scroll, a continuous
  animation) and prints median counters with their spread.
- **R5** A test counts native references (P/Invoke calls, Win32 constants and structs, Direct2D and DirectWrite types)
  in Win32UI outside the platform folders, and fails when a count rises above its recorded baseline.
- **R6** Each fixed scene has a numeric budget the owner set from R4's baseline.
- **R7** The fixed scenes and the ratchet run in CI and report the counters in the job summary.
- **R8** `docs/dforge/gates.md` declares this programme's merge gates: the budget gate and the ratchet gate.

### Windows frame pipeline

- **R9** A layout request re-measures only controls whose inputs changed: a test counts measure calls after one label
  changes in a tree of 1,000 controls.
- **R10** Measuring the same text, font, size and width again creates no new platform text layout; the cache is
  bounded.
- **R11** Every control paints by recording into a scene that the Direct2D backend replays; existing captures and
  goldens are unchanged within today's tolerance.
- **R12** A control whose visual state did not change is not recorded again on the next frame (counted by a test).
- **R13** A frame repaints only its damaged region: a caret blink repaints the caret's bounds and nothing else
  (counted by a test).
- **R14** Windows present through a device-context target on a flip-model swap chain with dirty rectangles; device
  loss still recovers.
- **R15** Every fixed scene meets its R6 budget on Windows.

### Core and NativeAOT performance

- **R16** Every core module on the owner-approved list has at least one benchmark row against a reference
  implementation in `tests/Darkraise.Benchmarks`. Proposed list: the DI container, logging, HTML and XPath,
  compression and ZIP, Git object reads, the REST client. Modules the media and data programmes already cover are
  excluded.
- **R17** Every R16 row meets its owner-set ratio or carries an owner ruling.
- **R18** The harness and the fixed scenes are run on .NET 10 and .NET 11, and the target-framework decision is
  recorded.
- **R19** One shared NativeAOT build profile exists for apps, and the demo and showcase apps use it.
- **R20** The demo's NativeAOT startup time and binary size are measured in CI and meet owner-set budgets.
- **R21** Every project under `src` is NativeAOT-compatible or listed as JIT-only with its reason, and a guard fails
  for an unlisted project that is not marked compatible.

### Platform separation (Windows only, one assembly)

- **R22** Windows are created, sized, shown and given input only through the window contract, and `Control` has no
  mode in which a control owns a window handle.
- **R23** Popovers, menus, tooltips, banners and dialogs open through a popup contract that takes an anchor and a
  placement, never screen coordinates.
- **R24** Measurement, hit-testing, shaping and glyph drawing go through a text contract; no control references
  DirectWrite.
- **R25** `TextBox` and `Textarea` edit through a managed model with no native `EDIT` control, and input-method
  composition works through an input-method contract.
- **R26** Clipboard, drag and drop, cursors, system theme, tray icon, screen information and the dispatcher are
  reached only through contracts.
- **R27** The Direct2D backend consumes the scene only; no control receives a Direct2D type.
- **R28** The Automation module's public surface (windows, elements, input, screen, OCR, triggers) is defined by
  portable contracts with the Windows implementation behind them.
- **R29** R5's counts are zero outside the platform folders, with every suite green and the demo's captures
  unchanged.

### Portable assembly and software renderer

- **R30** The portable UI is its own `net10.0` assembly with no native import (guard test), and the Windows code is in
  a second assembly; the owner rules the names.
- **R31** Every consuming app builds and passes its suites on the split assemblies, by the compatibility path the
  owner rules (type forwarding or a rename).
- **R32** A managed software renderer draws the whole scene vocabulary, and every demo page is within a stated
  tolerance of its Direct2D rendering.
- **R33** The text contract has a managed implementation over the framework's fonts and shaping, used where no
  operating system text stack is.
- **R34** The portable UI suite runs on every push on the Linux pool through the software renderer.

### Linux

- **R35** Windows, pointer, keyboard, cursors and HiDPI scaling work on Wayland through operating system libraries
  only.
- **R36** The popup contract is implemented with the compositor's popup positioning.
- **R37** Input methods, the clipboard and drag and drop work on Wayland.
- **R38** System fonts are discovered, and the light or dark preference and the scale factor follow the system.
- **R39** Every demo page runs natively on Linux as a NativeAOT binary, with captures within tolerance.
- **R40** The Automation contracts are implemented on Linux for the primitives the platform permits; each primitive
  it does not permit is documented and reports itself unsupported at run time.

### macOS

- **R41** Windows, pointer, keyboard, cursors and Retina scaling work through AppKit.
- **R42** The popup contract is implemented on macOS.
- **R43** Text, input methods, the clipboard and drag and drop work on macOS.
- **R44** System fonts, the light or dark preference and the application menu follow the system.
- **R45** Every demo page runs natively on macOS as a NativeAOT binary, with captures within tolerance.
- **R46** The Automation contracts are implemented on macOS under R40's rule.

### Accessibility

- **R47** Every control in the demo exposes a role, name, state, bounds and actions through a semantic tree, and a
  guard fails for a control without semantics.
- **R48** A Windows adapter serves the tree through UI Automation; an automated client finds and invokes the demo's
  controls.
- **R49** A Linux adapter serves it through AT-SPI, checked the same way.
- **R50** A macOS adapter serves it through NSAccessibility, checked the same way.

### GPU backends

- **R51** A GPU scene renderer turns the scene into batched primitives (quads, a glyph atlas, paths) behind the
  render contract.
- **R52** A Vulkan backend renders the demo on Linux within tolerance of the software renderer.
- **R53** A Metal backend renders the demo on macOS within tolerance of the software renderer.
- **R54** Without a usable GPU the app falls back to the software renderer by itself, and the choice can be forced.

### Hardening

- **R55** Every fixed scene meets its budget on Windows, Linux and macOS, or carries an owner ruling.
- **R56** Clipboard and drag-and-drop payloads and font loading are reviewed as untrusted input, and each finding is
  fixed or ruled.
- **R57** The guides cover the contracts, the backends, writing a control and porting an app.
- **R58** The UI suites run in CI on three systems inside stated time limits.

### Release

- **R59** The demo is published with NativeAOT for Windows, Linux and macOS from a tagged commit.
- **R60** Every consuming app builds against the release with its suites green.
- **R61** A changelog lists the breaking changes with migration notes, and a handover record exists.

## 7. Architecture direction

- **Evolve in place, do not rewrite.** The controls, layout, theming and builders move unchanged; what changes is
  what they call.
- **Scene between controls and backend.** A control records draw operations into a buffer cached until it is
  invalidated. A backend replays buffers and never calls back into a control. Damage, culling and layers are
  decisions of the renderer, not of controls.
- **Contracts sized by the strictest platform.** Popups are anchored and placed, never positioned in screen
  coordinates, because Wayland permits nothing else.
- **Three backends per platform at most:** window and input, renderer, text. Windows: Win32, Direct2D, DirectWrite.
  macOS: AppKit, the software renderer then Metal, Core Text or the managed text backend. Linux: Wayland, the
  software renderer then Vulkan, the managed text backend.
- **The software renderer is the reference.** It gives the same pixels on every system and is what headless tests
  use.
- **Order follows measurement.** Layout comes before paint because layout is the measured cost.

## 8. Epics

Each epic is one spec and one or more plans.

| Milestone | Epic | Requirements |
|---|---|---|
| M1 | Start gate | R1 |
| M1 | Architecture record | R2 |
| M1 | Frame counters and fixed scenes | R3, R4 |
| M1 | Native-reference ratchet | R5 |
| M1 | Performance budgets | R6 |
| M1 | CI for scenes and ratchet | R7 |
| M1 | Programme gates declared | R8 |
| M2 | Incremental layout | R9 |
| M2 | Text layout cache | R10 |
| M2 | Scene recording and replay | R11, R12 |
| M2 | Damage-limited repaint | R13 |
| M2 | Swap-chain present | R14 |
| M2 | Windows budgets met | R15 |
| M3 | Core benchmark rows | R16 |
| M3 | Trailing rows closed | R17 |
| M3 | .NET 11 evaluation | R18 |
| M3 | NativeAOT app profile | R19, R20 |
| M3 | NativeAOT audit | R21 |
| M4 | Window host contract | R22 |
| M4 | Popup host contract | R23 |
| M4 | Text contract | R24 |
| M4 | Managed text editing and input methods | R25 |
| M4 | Platform services contracts | R26 |
| M4 | Render backend contract | R27 |
| M4 | Automation contracts | R28 |
| M4 | Ratchet at zero | R29 |
| M5 | Assembly split | R30 |
| M5 | Consumer migration | R31 |
| M5 | Software renderer | R32 |
| M5 | Managed text backend | R33 |
| M5 | Headless UI tests on Linux | R34 |
| M6 | Wayland windows and input | R35 |
| M6 | Wayland popups | R36 |
| M6 | Linux text input and data exchange | R37 |
| M6 | Linux system integration | R38 |
| M6 | Demo on Linux | R39 |
| M6 | Automation on Linux | R40 |
| M7 | AppKit windows and input | R41 |
| M7 | macOS popups | R42 |
| M7 | macOS text, input and data exchange | R43 |
| M7 | macOS system integration | R44 |
| M7 | Demo on macOS | R45 |
| M7 | Automation on macOS | R46 |
| M8 | Semantic tree | R47 |
| M8 | UI Automation adapter | R48 |
| M8 | AT-SPI adapter | R49 |
| M8 | NSAccessibility adapter | R50 |
| M9 | GPU scene renderer | R51 |
| M9 | Vulkan backend | R52 |
| M9 | Metal backend | R53 |
| M9 | Renderer fallback | R54 |
| M10 | Budgets on three systems | R55 |
| M10 | Untrusted input review | R56 |
| M10 | Documentation | R57 |
| M10 | UI suites in CI on three systems | R58 |
| M11 | Published demo | R59 |
| M11 | Consumers on the release | R60 |
| M11 | Changelog and handover | R61 |

## 9. Milestones

| M | Name | Exit criteria |
|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved |
| M1 | Foundations | start gate confirmed; architecture recorded; counters, fixed scenes and the ratchet run in CI; budgets set; gates declared |
| M2 | Windows frame pipeline | every fixed scene meets its budget on Windows through the scene pipeline; captures unchanged |
| M3 | Core and NativeAOT performance | every listed core module has a benchmark row at its ratio or ruled; app profile budgets met; every project NativeAOT-compatible or listed JIT-only |
| M4 | Platform separation | ratchet at zero outside the platform folders; no native EDIT control; suites green and captures unchanged, still one assembly |
| M5 | Portable assembly and software renderer | the portable assembly has no native import; consumers build on the split; demo pages render through the software renderer on the Linux pool within tolerance |
| M6 | Linux | every demo page runs natively on Wayland with input methods, clipboard and popups |
| M7 | macOS | every demo page runs natively on macOS with input methods, clipboard and popups |
| M8 | Accessibility | every demo control exposes semantics; the three adapters pass their automated client checks |
| M9 | GPU backends | Vulkan and Metal render the demo within tolerance and fall back to the software renderer |
| M10 | Hardening | budgets met on three systems or ruled; input review resolved; documentation complete; UI suites in CI on three systems |
| M11 | Release | demo published with NativeAOT for three systems from a tag; every consuming app green on it; changelog and handover |

## 10. Risks

- **Managed text editing (R25)** replaces a native control that handles selection, undo, input methods and bidi. It
  is the likeliest source of regressions, and `CodeDisplay`'s model is the starting point.
- **Popup semantics (R23)** change for every overlay control; Wayland's rules are stricter than what the controls do
  today.
- **Text on Linux (R33)** waits on another programme's fonts and shaping. Until those exist, M5 cannot exit.
- **Consumers (R31)**: eight apps reference `Darkraise.Win32UI` by name.
- **Automation off Windows (R40, R46)**: Wayland and macOS restrict global input and screen capture, so parity is not
  possible and each gap has to be named.
- **Size**: twelve milestones and 58 epics, started only after the start gate.

## 11. Discovery record

Answers the owner gave on 2026-12-04:

- **Platforms:** Windows, Linux and macOS desktop.
- **Win32UI:** left to the research, which recommended evolving it in place; the owner then asked for this roadmap.
- **Dependencies:** operating system libraries only.
- **Name:** `ui-platform`.
- **Performance target:** baseline first; budgets set by the owner when M1 closes.
- **Release:** the demo on three systems, with the budgets met.
- **Optional tracks in scope:** accessibility, core library performance, the NativeAOT app profile, GPU backends, and
  "Automation" (the owner's own addition).
- **Start:** not before every other project and module is merged back.
- **The portable media stack roadmap** belongs to another session and is out of this programme's scope.

**Approval:** the owner approved this spec, the roadmap and the assumptions below on 2026-12-04. M0's three register
rows still read `open` and M0 is not closed: `scripts/register set` did not finish within 20 minutes per row in this
repository, and only `scripts/register` and `scripts/roadmap` may write those cells.

Assumptions made without an explicit answer, presented to the owner with the roadmap and approved with it:

- "Automation" means the Automation module joins the separation: portable contracts in M4, then Linux and macOS
  implementations (R28, R40, R46).
- Linux means Wayland only; X11 is a non-goal.
- Windows keeps Direct2D; the GPU track is Vulkan and Metal.
- R16's module list is a proposal.
