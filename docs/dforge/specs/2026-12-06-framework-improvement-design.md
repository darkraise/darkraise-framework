# Framework improvement — product spec

**Written 2026-12-06** by merging two records into one programme, on the owner's instruction of the same day: the
UI platform programme (`2026-12-04-ui-platform-design.md`, approved 2026-12-04, removed by this spec and kept in git
history at `0bd8d5832`) and the framework audit (`docs/dforge/notes/2026-12-05-framework-audit.md`, reviewed at
`a9f07b16d`, parked on 2026-12-06 until the data and media programmes finished). darkraise-framework `master` at
`5e166392d`.

**Status: registered.** Epics that touch neither the image engine nor the data module start now (§10). The rest wait
for the programme that owns their code.

**Execution strategy:** sequential — one epic at a time in the worktree `../darkraise-framework-improvement` on
`feat/framework-improvement`, each epic its own spec and plan.

## 1. Problem

The framework has three kinds of debt, and no programme owned any of them.

**Defects.** The audit confirmed 41 defects by reading code (D1 to D42, one withdrawn). The worst lose data: a
corrupt `jobs.json` is replaced by an empty queue, a long job can run twice, `settings.json` is written in place, and
`TextEncryptor` falls back to an unauthenticated format on any failure.

**Cost.** The audit lists 52 performance and memory findings (P1 to P52). None is measured: every figure is an
estimate from reading code. In `Darkraise.Win32UI` a layout request re-measures whole subtrees and
`DWriteTextMeasurer` builds a DirectWrite layout per measurement; in core, logging formats strings for disabled
levels, dependency injection reflects on every transient resolve, and the HTML tokenizer allocates a token per
character.

**Platform binding.** `Darkraise.Win32UI` is about 220,000 lines and runs only on Windows. Layout (67 files),
builders (56) and binding, MVVM, input and forms (18) contain no native call. The binding sits in 61 of 537 control
files, in `Core` and in the Direct2D backend: `Window.cs` and the `Control` base own window handles, popups position
themselves in screen coordinates, `TextBox` and `Textarea` wrap a native `EDIT` control, and 125 text measurements in
58 files reach DirectWrite through one static. The controls expose nothing to screen readers.

Two statements of the source records are out of date and are corrected here. The 50-card launch that took 55 to 60
seconds was fixed on 2026-11-27 (theme propagation ran about 634 window relayouts; median now 1.5 seconds), and what
remains is the cost of one whole-window relayout, 45 to 140 ms for about 1,460 controls
(`docs/dforge/registers/2026-11-20-many-cards-render-cost.md` row 8). Partial repaint, paint culling and a 2048-entry
least-recently-used text-measure cache in the drawing context have been on `master` since `8ef758d35` (2026-11-29),
so P1 and P13 are partly met; each epic re-checks its findings against the code before it designs anything.

Rust's native GUI toolkits show the shape that fixes the frame cost and the binding together: a recorded scene
between controls and renderer, and the platform split into small replaceable layers (windowing, rendering, text,
accessibility), with a CPU renderer as a first-class backend. The audit's section 4 names the Rust designs to adopt
elsewhere (§7).

## 2. Users and their top tasks

- **Apps on the framework** (darkraise-modder, darkunel, darkfoto, sourced, automator, darkminal, doment, darkbrary):
  keep their data through a crash; stay responsive with large control trees; run on Linux and macOS without a second
  UI codebase.
- **Their end users:** an interface that does not lag, works with input methods and screen readers, and behaves as a
  native app on each system.
- **The owner as developer:** write a control once; test UI on Linux CI without a window; find a regression through
  a failing test or a benchmark row, not through an app.
- **Six planned apps** (file explorer, database client, game-asset browser, proxy manager, CRM and ERP, sync and
  backup tool): they are not built here. They only order the shared modules of M13.

## 3. Success measures

- **Correctness:** every confirmed defect has a regression test that failed before its fix, or an owner ruling
  (R64 to R69, R73 to R75, R97, R99).
- **Performance:** budgets and ratios are set from measured baselines, not guessed. M1 builds permanent counters and
  fixed scenes; the owner sets each scene's budget when M1 closes (R6); M3 meets them on Windows (R15) and M15 on
  three systems (R55). Every performance finding is closed by a benchmark row measured before and after (§5).
- **Portability:** the Win32UI Demo, with every control, runs natively on Windows, Linux and macOS (R39, R45, R59).
- **Native:** every project is NativeAOT-compatible or listed as JIT-only with its reason (R21); the demo's startup
  time and binary size meet owner-set budgets (R20).

## 4. Non-goals

- Building any of the six apps, or an app repository or project (owner, 2026-12-06).
- Mobile (Android, iOS) and the web (WebAssembly).
- Bundled third-party native libraries (Skia and the like).
- X11: Linux means Wayland.
- A rewrite in Rust, or bindings to Rust crates.
- An immediate-mode API: the control tree stays retained.
- Changes to `Darkraise.WpfEx`, its copies of core types included.
- A GPU backend for Windows other than Direct2D.
- New features of the data module (column metadata on the driver's reader, arrays, ranges, `COPY`,
  `LISTEN/NOTIFY`, client certificates, context pooling, `Darkraise.Api` integration). The audit's section 3 lists
  them; the data programme owns them. Only the audit's data defects and costs are here (M14).
- Mail templates and DKIM, an in-process proxy, a web UI layer.

## 5. Constraints

- **Operating system libraries only** (owner, 2026-12-04): Direct2D and DirectWrite on Windows; AppKit, Core Graphics,
  Core Text and Metal on macOS; Wayland, xkbcommon and Vulkan on Linux. Nothing is bundled.
- **Core stays zero-dependency** and free of native imports (`CorePortabilityTests`).
- **NativeAOT** for everything this programme adds; trim or AOT warnings fail the build.
- **Target framework** `net10.0` until R18 rules otherwise.
- **No real window in tests** beyond the owner-approved exceptions in `CLAUDE.md`.
- **The `Darkraise.Win32UI` assembly and namespaces keep their names through M6**; the split and any rename are M7's.
- **Every audit finding is re-checked against the code** in its epic's design, because `master` has moved since
  `a9f07b16d`. A finding that no longer holds is closed with the commit that fixed it.
- **A defect is done** when a regression test that fails on the code before the fix passes after it, or the owner
  rules it out.
- **A performance finding is done** when a benchmark row or counter measured the cost before the change and
  measures it after, and the result meets the owner-set ratio or carries an owner ruling. A change with no baseline
  is not started.
- **Code ownership:** `src/Darkraise/Imaging`, `src/Darkraise.Win32UI/Imaging` and the editor belong to the media
  programme; `src/Darkraise/Data`, `Darkraise.DataProvider.EFCore*` and `Darkraise.Jobs.EFCore` to the data programme
  and its worktree `../darkraise-framework-ef`. No epic of this programme changes those folders outside M14, and M14
  starts only when the owning programme has finished and runs in that programme's worktree.
- **The dev host is Linux.** Portable code is built and tested on the host under the memory cap. Win32UI code is
  compiled on the host (`-p:EnableWindowsTargeting=true`); its tests run through the `ci.yml` dispatch input
  `windows` on the pushed branch, and its captures through R62.
- **External dependency:** the managed text backend (R33) uses the fonts and shaping of the media programme, which
  is run elsewhere and is not planned or changed here.
- **Every visual change is captured** in dark and light before it is reported done.

## 6. Requirements

Each is checkable by a test, a script or a demo, and belongs to exactly one epic (§8). R1 to R61 are the UI platform
programme's, unchanged except R1. D and P numbers are the audit's.

### Foundations

- **R1** The workspace branch is synced with `master` before each epic starts, and no epic that changes a folder
  owned by the media or data programme (§5) starts before the owner confirms that programme has finished.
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
- **R62** A `ci.yml` dispatch input captures named demo pages on a Windows runner in dark and light and uploads the
  PNGs, so a visual change made on the Linux host is looked at before it is reported done.
- **R63** The fixed scenes also cover an edit in a 10 MB `CodeDisplay` document and a sort of a 100,000-row
  `DataGrid`.

### Core defects

- **R64** Jobs: D1 to D6 are fixed. A corrupt job file is never replaced by an empty queue and every corrupt copy is
  kept; a running job is not re-enqueued while its worker is alive; a stale worker's completion is refused and starts
  no continuation; a recurring job fires once per occurrence across servers sharing a store; a failed parent fails
  every continuation below it; `StopAsync` returns within a stated grace period.
- **R65** Settings, dependency injection and shared utilities: D8 to D13 are fixed. `settings.json` is replaced
  atomically; a container never uses another container's constructor choice; a scoped factory does not run under the
  scope-wide lock; `DebounceDispatcher` runs the last action and honours its caller's token; `PauseAsync` cannot hang
  after `Resume` and a paused wait observes cancellation; `CopyFileSafe` copies to a bare file name and refuses a
  root path.
- **R66** Text and documents: D14 to D19 are fixed. A value in the authenticated format never reaches the
  unauthenticated path; HTML text and attribute values are escaped on every serialisation path; XPath returns node
  sets in document order and the attribute axis yields nodes; EPUB reading is bounded in size; `mimetype` is stored;
  a second reader can open the same EPUB.
- **R67** Net, mailing and API: D20 to D27 are fixed. A retry policy replays only idempotent requests unless told
  otherwise; a transport failure is not reported as HTTP 500 and responses have a size cap; pooled connections have
  a lifetime; `PingWatcher.Dispose` waits for its loop and the proxy fetch disposes its response and rethrows
  cancellation; SMTP rejects bytes buffered before `STARTTLS` and CR or LF in `Host`; `RateLimiter` rejects negative
  counts and overflow; a failed Telegram update is redelivered or the rule is the owner's; Swagger UI is off outside
  development by default.
- **R68** Game formats: D29 to D31 are fixed. `KtexDecoder` checks the data length before it allocates; Space
  Rangers zlib output is bounded by the header's size; the comparator detects a changed `.pkg` of equal length.
- **R69** D42: `Darkraise.WpfEx.MaterialDesign` is in the solution or removed, by owner ruling.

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
- **R70** Filling a container with N children, directly or through a collection binding, performs one layout, not N
  (P4; counted by a test).
- **R71** Drawing a text whose string, font, size and width did not change shapes nothing (P2; counted by a test).
- **R72** Drawing the same inline icon again parses no SVG path and builds no geometry, and an unchanged blurred
  shadow is not rebuilt from layers on each frame (P5, P6; counted by a test).

### Win32UI controls

- **R73** `DataGrid`: a sorted grid follows collection changes and never indexes past its sorted rows (D32); cell
  controls of rows scrolled out of view are released (D33); a sort reads each row's value once (P7); column widths
  are computed once per change, not per mouse move or paint (P12).
- **R74** Binding: `applyToSource` is honoured, source writes need no reflection, an empty property name is refused,
  and a bound control is not rooted after it is gone (D34).
- **R75** Text formats use the user's locale (D35); each automation overlay registers one window class and
  unregisters it (D36); a hovered toast moved to another position resumes its dwell timer (D37).
- **R76** `CodeDocument` stores its text in chunks with line metrics, so an edit in a 10 MB document copies no whole
  document (P8; measured by R63's scene).
- **R77** `TreeView` updates only the rows an expand or collapse changes (P9); an image path decodes off the UI
  thread at the size the control needs (P11); `DruiGenerator` regenerates only the markup files that changed (P14).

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
- **R78** Logging: a disabled level costs no formatting and no allocation, the dispatcher builds its debug strings
  only when debug is on, and the file sink writes through a bounded queue with a stated overflow rule (P35).
- **R79** Dependency injection: a transient resolve looks up no constructor or parameter metadata per call, and
  tracking a disposable is constant-time (P36).
- **R80** Awaits in Jobs, Mailing, Telegram and Net do not resume on the caller's synchronization context, and a
  guard test keeps it so (P37).
- **R81** HTML and XPath: the tokenizer emits text in runs, `//name` builds no list per context node, and
  `SelectSingleNode` stops at the first match (P41, P42).
- **R82** Net: a typed REST call keeps one copy of the body, a streamed download creates no cancellation source per
  read, and SMTP sends a batch over one connection (P43, P44, P38).
- **R83** Job store and utilities: `FileJobStorage` does not read or rewrite every job per operation (P34); the
  crawler's host map is bounded and the body is copied once (P39); `InterruptionToken`'s synchronous waits start no
  task (P40); `StructuredTextReader` is linear in blocks (P45); one vectorised CRC-32 serves core and Space Rangers
  (P46).
- **R84** Git: the history walk returns its first rows before it has read every reachable commit and keys commits by
  20-byte ids (P47); loads of one repository share an open object database (P48); the watcher ignores build output
  and does no I/O in its callback (P49); large outputs are streamed, and opening a conflict starts fewer than five
  processes (P50).
- **R85** Loading a Space Rangers DAT file copies its data at most twice (P51); screen capture reuses its device
  context, bitmap and buffer, and pixel search is vectorised (P52).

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

### API polish

The audit's section 3 was not re-checked against the code; each epic confirms its gap first.

- **R86** The dispatcher runs each request through a pipeline of registered behaviours (validation, transaction,
  permission, metrics), the "service plus layers" shape of tower.
- **R87** Core `Darkraise.Mvvm` has an asynchronous command, and `DarkraiseScreen.IsBusy` counts nested busy scopes.
- **R88** `EmailMessage` carries attachments, sent as MIME multipart.
- **R89** `DataGrid` columns can be resized, reordered and pinned, the grid scrolls horizontally, and a selection
  copies as CSV.
- **R90** `FileBrowserView` and its logic are public; Space Rangers reads packages through core `IByteSource` and
  parses `.qmm` in one place.

### Shared modules

Each module is specified by its own discovery before it is designed; the lines below fix only its scope. The order
is the owner's (the sync and backup tool's needs first).

- **R91** Storage: one operator over local, S3-compatible, WebDAV and Google Drive backends, with bounded
  enumeration that reports per-entry errors, a copy engine, content-defined chunking, hashing, streaming encryption
  and resumable uploads.
- **R92** Identity and secrets: users, roles, tenancy, OAuth2 and OIDC, and protected credential storage.
- **R93** Data administration: schema introspection, untyped streaming results with column metadata, export and
  import. It starts when the data programme has finished.
- **R94** Win32UI views: a virtualised tile and thumbnail view, and docking.
- **R95** SSH: tunnels and SFTP with no third-party dependency, and SFTP as a storage backend.
- **R96** 3D assets: an importer contract, DDS and KTX2 with BC4 to BC7, mesh formats and a viewport.

### Data and imaging findings

These start when the owning programme has finished and run in its worktree (§5).

- **R97** The EF Core bridge and job store: D7, D28 and P26 are fixed.
- **R98** The data module: P27 to P33 each have a benchmark row with Darkraise timings, at the owner-set ratio or
  ruled.
- **R99** Imaging defects: D38 to D40 are fixed (the eleven PSD blend modes composite as themselves, the resampler's
  buffer length cannot overflow, the scratch file reuses and shrinks its space).
- **R100** Imaging memory and throughput: P15 to P25 are each measured and met or ruled, with a row for memory
  retained after a document closes.

### Hardening

- **R55** Every fixed scene meets its budget on Windows, Linux and macOS, or carries an owner ruling.
- **R56** Clipboard and drag-and-drop payloads and font loading are reviewed as untrusted input, and each finding is
  fixed or ruled.
- **R57** The guides cover the contracts, the backends, writing a control and porting an app.
- **R58** The UI suites run in CI on three systems inside stated time limits.
- **R101** Every regression test and every benchmark row this programme added runs in CI, and a regression fails
  the job.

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
- **Rust designs are adopted as designs, not as code** (audit section 4): tower's service and layers for the
  dispatcher pipeline and request-aware retries (R86, R67); sqlx's typed row decoding for the data shapers (R98);
  a chunked rope for `CodeDocument` (R76); taffy's and GPUI's measure cache, retained scene and cached shaped text
  (R9 to R14, R71); tracing's level check before formatting and bounded channels (R78); gitoxide's inline object
  ids and walks by position (R84); memchr-style run scanning (R81); walkdir, OpenDAL and fastcdc for storage (R91).

## 8. Epics

Each epic is one spec and one or more plans.

| Milestone | Epic | Requirements |
|---|---|---|
| M1 | Start gate | R1 |
| M1 | Architecture record | R2 |
| M1 | Frame counters and fixed scenes | R3, R4, R63 |
| M1 | Native-reference ratchet | R5 |
| M1 | Performance budgets | R6 |
| M1 | CI for scenes and ratchet | R7 |
| M1 | Programme gates declared | R8 |
| M1 | Windows captures in CI | R62 |
| M2 | Jobs reliability | R64 |
| M2 | Settings, DI and utility defects | R65 |
| M2 | Text and document defects | R66 |
| M2 | Net, mailing and API defects | R67 |
| M2 | Game format and project defects | R68, R69 |
| M3 | Incremental layout | R9, R70 |
| M3 | Text layout cache | R10, R71 |
| M3 | Scene recording and replay | R11, R12 |
| M3 | Damage-limited repaint | R13 |
| M3 | Swap-chain present | R14 |
| M3 | Icon and shadow caches | R72 |
| M3 | Windows budgets met | R15 |
| M4 | DataGrid correctness and cost | R73 |
| M4 | Binding engine | R74 |
| M4 | Locale, overlay and toast defects | R75 |
| M4 | Code document rope | R76 |
| M4 | TreeView, image and generator cost | R77 |
| M5 | Core benchmark rows | R16 |
| M5 | Trailing rows closed | R17 |
| M5 | .NET 11 evaluation | R18 |
| M5 | NativeAOT app profile | R19, R20 |
| M5 | NativeAOT audit | R21 |
| M5 | Logging and DI hot paths | R78, R79 |
| M5 | Library awaits | R80 |
| M5 | HTML, XPath and REST throughput | R81, R82 |
| M5 | Job store and utility costs | R83 |
| M5 | Git history and watcher cost | R84 |
| M5 | DAT loading and screen capture | R85 |
| M6 | Window host contract | R22 |
| M6 | Popup host contract | R23 |
| M6 | Text contract | R24 |
| M6 | Managed text editing and input methods | R25 |
| M6 | Platform services contracts | R26 |
| M6 | Render backend contract | R27 |
| M6 | Automation contracts | R28 |
| M6 | Ratchet at zero | R29 |
| M7 | Assembly split | R30 |
| M7 | Consumer migration | R31 |
| M7 | Software renderer | R32 |
| M7 | Managed text backend | R33 |
| M7 | Headless UI tests on Linux | R34 |
| M8 | Wayland windows and input | R35 |
| M8 | Wayland popups | R36 |
| M8 | Linux text input and data exchange | R37 |
| M8 | Linux system integration | R38 |
| M8 | Demo on Linux | R39 |
| M8 | Automation on Linux | R40 |
| M9 | AppKit windows and input | R41 |
| M9 | macOS popups | R42 |
| M9 | macOS text, input and data exchange | R43 |
| M9 | macOS system integration | R44 |
| M9 | Demo on macOS | R45 |
| M9 | Automation on macOS | R46 |
| M10 | Semantic tree | R47 |
| M10 | UI Automation adapter | R48 |
| M10 | AT-SPI adapter | R49 |
| M10 | NSAccessibility adapter | R50 |
| M11 | GPU scene renderer | R51 |
| M11 | Vulkan backend | R52 |
| M11 | Metal backend | R53 |
| M11 | Renderer fallback | R54 |
| M12 | Dispatcher pipeline | R86 |
| M12 | Core MVVM commands | R87 |
| M12 | Mail attachments | R88 |
| M12 | DataGrid columns | R89 |
| M12 | Shell view and duplicates | R90 |
| M13 | Storage module | R91 |
| M13 | Identity and secrets | R92 |
| M13 | Data administration | R93 |
| M13 | Win32UI views | R94 |
| M13 | SSH | R95 |
| M13 | 3D assets and viewport | R96 |
| M14 | EF Core bridge and job store | R97 |
| M14 | Data module costs | R98 |
| M14 | Imaging defects | R99 |
| M14 | Imaging memory and throughput | R100 |
| M15 | Budgets on three systems | R55 |
| M15 | Untrusted input review | R56 |
| M15 | Documentation | R57 |
| M15 | UI suites in CI on three systems | R58 |
| M15 | Regression tests and rows in CI | R101 |
| M16 | Published demo | R59 |
| M16 | Consumers on the release | R60 |
| M16 | Changelog and handover | R61 |

## 9. Milestones

A milestone closes in order, but an epic starts as soon as §10 allows, whatever its milestone.

| M | Name | Exit criteria |
|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved |
| M1 | Foundations | architecture recorded; counters, fixed scenes and the ratchet run in CI; Windows captures come from CI; budgets set; gates declared |
| M2 | Core defects | every confirmed core defect has a regression test that failed before its fix, or an owner ruling |
| M3 | Windows frame pipeline | every fixed scene meets its budget on Windows through the scene pipeline; captures unchanged |
| M4 | Win32UI controls | every confirmed Win32UI defect fixed with its regression test or ruled; the grid, code document and tree costs measured before and after |
| M5 | Core and NativeAOT performance | every listed core module has a benchmark row at its ratio or ruled; every core cost finding measured before and after; app profile budgets met; every project NativeAOT-compatible or listed JIT-only |
| M6 | Platform separation | ratchet at zero outside the platform folders; no native EDIT control; suites green and captures unchanged, still one assembly |
| M7 | Portable assembly and software renderer | the portable assembly has no native import; consumers build on the split; demo pages render through the software renderer on Linux CI within tolerance |
| M8 | Linux | every demo page runs natively on Wayland with input methods, clipboard and popups |
| M9 | macOS | every demo page runs natively on macOS with input methods, clipboard and popups |
| M10 | Accessibility | every demo control exposes semantics; the three adapters pass their automated client checks |
| M11 | GPU backends | Vulkan and Metal render the demo within tolerance and fall back to the software renderer |
| M12 | API polish | every listed API gap confirmed against the code, then closed or ruled |
| M13 | Shared modules | each module passes its own discovery, then its own acceptance; storage first |
| M14 | Data and imaging findings | the data and media programmes have finished; every data and imaging finding of the audit fixed, measured or ruled |
| M15 | Hardening | budgets met on three systems or ruled; input review resolved; documentation complete; UI suites in CI on three systems; every regression test and benchmark row in CI |
| M16 | Release | demo published with NativeAOT for three systems from a tag; every consuming app green on it; changelog and handover |

## 10. Start order

**Ready now** (no code of the media or data programme, and no unmet dependency inside this programme):

- M1: every epic.
- M2: every epic. They are portable, so they are built and tested on the Linux host. First is Jobs reliability
  (data loss, the audit's first priority), then Settings, DI and utility defects.
- M5: Core benchmark rows, then each cost epic once its baseline row exists; .NET 11 evaluation; the NativeAOT
  epics.
- M4: Binding engine; Locale, overlay and toast defects. Verified through the Windows dispatch.
- M12: every epic.

**Ready after M1's counters and scenes:** M3, and M4's DataGrid, code document and TreeView epics, because each
needs its baseline.

**Waits for another programme:** M14 (data, media); R93 (data); R33 and so M7's exit (media: fonts and shaping).

## 11. Risks

- **Managed text editing (R25)** replaces a native control that handles selection, undo, input methods and bidi. It
  is the likeliest source of regressions, and `CodeDisplay`'s model is the starting point.
- **Popup semantics (R23)** change for every overlay control; Wayland's rules are stricter than what the controls do
  today.
- **Text on Linux (R33)** waits on the media programme's fonts and shaping. Until those exist, M7 cannot exit.
- **Consumers (R31)**: eight apps reference `Darkraise.Win32UI` by name.
- **Automation off Windows (R40, R46)**: Wayland and macOS restrict global input and screen capture, so parity is not
  possible and each gap has to be named.
- **Behaviour changes in fixes**: R66 (escaping, document order), R67 (retries) and R64 (job claims) change what
  callers observe. Each is a changelog entry, and the eight apps are checked.
- **Windows work from a Linux host**: every Win32UI check costs a CI dispatch. R62 exists so captures do not need a
  Windows machine.
- **Unmeasured costs**: a finding may turn out too small to matter. Its row then records the measurement and the
  owner's ruling, and nothing is changed.
- **Three programmes on one `master`**: the media and data programmes merge often. R1's sync is per epic.
- **Size**: seventeen milestones and 92 epics. M13's six modules are each a product-sized discovery.

## 12. Discovery record

**UI platform, owner's answers of 2026-12-04:** Windows, Linux and macOS desktop; Win32UI evolves in place;
operating system libraries only; baseline first, budgets set by the owner when M1 closes; release is the demo on
three systems with the budgets met; accessibility, core library performance, the NativeAOT app profile, GPU backends
and Automation are in scope; Automation means the module joins the separation (R28, R40, R46); Windows keeps
Direct2D; R16's module list is a proposal.

**Audit, owner's rulings of 2026-12-05 and 2026-12-06:** no app is built; the work is performance, bug fixes, code
optimization and design adoption from Rust first, then new modules; the proxy manager is a control plane over nginx;
CRM/ERP and proxy manager interfaces are web; storage backends are written in the framework and shared; the sync
and backup tool orders the new modules.

**Owner's instruction of 2026-12-06:** make the two one programme in a new worktree; pull, merge and push `master`
first (done: `5e166392d`); start what can start now without waiting for the imaging and data programmes.

**Approval:** the owner approved this spec, the roadmap and the assumptions below on 2026-12-06, and chose Jobs
reliability as the first epic.

**Assumptions made without an explicit answer, presented to the owner with the spec and approved with it:**

- The name is `framework-improvement`; the UI platform's start gate (old R1) is replaced by the per-epic rule of R1.
- The audit's data and imaging findings stay in this programme as M14 and wait for their programmes; they are not
  handed to those programmes' registers.
- A performance finding needs a baseline and a measured result to count as done (§5).
- Win32UI work is verified through the Windows CI dispatch and R62's captures (§5).
- The six shared modules are registered as M13 at scope level only; the data module's feature gaps go to the data
  programme (§4).
- From the audit's section 3, mail templates and DKIM are not taken.
- The remote branch `feat/ui-platform` is left as it is; this spec replaces its documents.

## 13. Audit findings by requirement

| Findings | Requirement |
|---|---|
| D1 to D6 | R64 |
| D8 to D13 | R65 |
| D14 to D19 | R66 |
| D20 to D27 | R67 |
| D29 to D31 | R68 |
| D42 | R69 |
| D32, D33, P7, P12 | R73 |
| D34 | R74 |
| D35 to D37 | R75 |
| D7, D28, P26 | R97 |
| D38 to D40 | R99 |
| D41 | withdrawn by the audit |
| P1 | R13 (partly met by `8ef758d35`) |
| P2 | R71 |
| P3 | R9, R10 |
| P4 | R70 |
| P5, P6 | R72 |
| P8 | R76 |
| P9, P11, P14 | R77 |
| P10 | R14 |
| P13 | R10 (the drawing context's cache is met; the static measurer is not) |
| P15 to P25 | R100 |
| P27 to P33 | R98 |
| P34, P39, P40, P45, P46 | R83 |
| P35 | R78 |
| P36 | R79 |
| P37 | R80 |
| P38, P43, P44 | R82 |
| P41, P42 | R81 |
| P47 to P50 | R84 |
| P51, P52 | R85 |
| Section 3: Business, Mvvm, Mailing, DataGrid, shell and duplicates | R86, R87, R88, R89, R90 |
| Section 3: benchmarks gated, publishing settings | R6, R17, R101, R19 |
| Section 3: data drivers, pool and bridge | the data programme (§4) |
| Section 5: shared modules 1 to 6 | R91, R93, R92, R94, R95, R96 |
