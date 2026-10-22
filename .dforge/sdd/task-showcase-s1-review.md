# Stage 1 review — Settings showcase ("Halcyon")

Reviewer pass over `9e74754..baa4192` (5 commits). Reviewed in an isolated worktree pinned at
`baa4192` (`.claude/worktrees/s1-review`); the main tree had already advanced to Stage 2, so all
build/test/run evidence below is from the pinned range, not the moving main tree.

## Verdict: APPROVE (ship)

The framework input-path change (`a2eb744`) is correct, minimal, safe for every app, and genuinely
tested. The Settings app is spec-faithful and high quality: real two-way MVVM binding, airtight echo
suppression, correct teardown (no reopen-latch leak), live-token composites. Every headline runtime
claim in the implementer report was independently corroborated. All findings below are LOW/INFO and
none block the merge; they are test-quality and minor-robustness nits, most of which fall to the app,
not `src`.

## Verification performed (evidence)

| Check | Result |
|---|---|
| `dotnet build "Darkraise Framework.slnx"` | Build succeeded (exit 0) |
| `dotnet test` (full suite, no rebuild) | **6,430 passed / 1 skipped / 0 failed** — matches report exactly |
| Revert-and-rerun: `CharSwallowLatch.OnChar` → `return false` | 2 of 4 latch tests FAIL (the two asserting a swallow) — tests have teeth |
| Revert-and-rerun: remove `AccentSwatchRow` unsubscribe | dispose test still PASSES — test is vacuous (finding A1) |
| `dotnet publish -c Release -r win-x64` (showcase) | Native **5.97 MB** exe, **zero `warning IL`** — corroborates report |
| Capture harness (`DRUI_CAPTURE_DIR`) run of the exe | Opened Settings via `OpenScreen` in both themes, self-exited (exit 0); `settings_dark.png` / `settings_light.png` render faithfully |
| Process hygiene | No lingering showcase/testhost processes; `dotnet build-server shutdown` clean |

Both captures were inspected visually. Dark: correct anatomy (H app-mark titlebar, grouped sidebar
with Notifications "3" badge + Pro footer, "4 settings changed" banner, seeded control states, Dark
tile marked). Light: whole window re-themed, Light tile marked, and the banner read **"5 settings
changed"** — the external-theme-change resync firing live (the harness set the theme directly and the
VM's `SyncThemeModeFromManager` counted the mode delta). That is the echo-suppression path working
end to end.

## Priority-by-priority

### 1. Framework fix `a2eb744` — CharSwallowLatch (src) — CORRECT

`Core/CharSwallowLatch.cs` + `Controls/Window.cs`. Verified against the message-loop plumbing:

- **Mechanism is right.** `MessageLoop.HandleMessageInline` calls `TranslateMessage` (which posts the
  paired `WM_CHAR` to the queue) before `DispatchMessage` delivers `WM_KEYDOWN`, so when
  `PreviewKeyDown` swallows a printable key its char is already in flight. Arming on swallow and
  dropping the next `WM_CHAR` is the correct fix and mirrors the repo's prior art
  (`TextBox._pendingBackspaceCharSwallow`, whose Ctrl+V comment documents the same gotcha).
- **Read-and-cleared.** `OnChar` clears `_pending`, so exactly one char is dropped; a later unrelated
  char cannot be eaten.
- **False preview does not latch.** `WM_KEYDOWN` always calls `OnKeyDown()` (clears), and only calls
  `OnKeyDownSwallowed()` inside the `PreviewKeyDown(chord) == true` branch. A preview returning
  false/null leaves the latch disarmed.
- **Char-less swallowed key re-arm.** Every `WM_KEYDOWN` clears stale suppression, so a swallowed
  arrow/F-key cannot eat the next keystroke's char.
- **No double-swallow with the TextBox EDIT path.** The Window's `_charSwallow` (Window HWND) and the
  EDIT's `_pendingBackspaceCharSwallow` (offscreen EDIT) are mutually exclusive per keystroke: when
  `PreviewKeyDown` swallows, the Window returns early (Window.cs:791) and never forwards the key to
  the EDIT, so the EDIT never sees that keystroke. Only one latch is exercised per keystroke.
- **Zero regression surface.** For any app without a `PreviewKeyDown` handler the latch is never
  armed and `OnChar` always returns false — behaviourally inert. The 6,430-test suite confirms no
  regression.
- **Tests have teeth** — proven by revert-and-rerun (2/4 fail on a broken `OnChar`). The 4 tests
  cover only the struct state machine; the Window wiring (calling the three methods at the right
  points) is runtime-verified, which is the correct limit for an HWND-free suite.

No action required.

### 2. `UsesBoxModel` discovery `4839e32` (scaffold/app) — CLAIM IS TRUE, idiom is correct

Verified in `Control.cs`: `CurrentBoxStyle` only invokes `BuildBoxStyle()`/`ComputeBoxStyle()` when
`UsesBoxModel` is true (Control.cs:607). A raw `Control` defaults it false, so its `ComputeBoxStyle`
is dead code and never reaches the renderer — the old `ToolbarSeparator.Hairline` (Background-only
box style, no `UsesBoxModel`) was genuinely invisible. This is the same wrapper-control family as the
recorded fact "raw Control never routes ComputeBoxStyle." The fix (paint via `OnPaintContent`) is the
established idiom for custom-painted leaves, and it is the *only* option available here anyway:
`UsesBoxModel` is `internal`, so a sample cannot flip it — the choices are `OnPaintContent` or
deriving from `Panel`. The composites correctly chose `Panel`; the 1px hairline correctly chose
`OnPaintContent`. Not a workaround.

### 3. MVVM consumer path (app) — EXEMPLARY

- **Binding is genuinely two-way where the spec demands.** `ToggleSwitchBuilder.Bind`,
  `CheckBoxBuilder`/`CheckBox.Bind`, `Slider.Bind` all construct `BindingMode.TwoWay` and wire the
  control's change event to `UpdateSource`. `Binding<>` does an initial `PushToTarget()` (initial VM
  values populate controls) and guards re-entrancy via `_isUpdating` (no control↔VM echo). ComboBox
  uses the sanctioned manual two-way (event → setter + one-way sync back), as spec'd.
- **Echo suppression is airtight.** `Set(ref, value, name, callback)` assigns the field *before*
  invoking the callback and no-ops on unchanged values, so `ThemeMode`'s setter updates `_themeMode`
  before `ThemeManager.SetMode` fires `TokensChanged`; `SyncThemeModeFromManager` then sees
  `ThemeManager.Mode == _themeMode` and returns — no feedback loop. `ApplyModel` sets `CustomAccent`
  before `Accent` so the custom re-apply reads the right color.
- **No reflection outside sanctioned seams.** The VM/View use no reflection; view creation goes
  through `DataTemplateBinder` and bindings through `BindingEngine` — both pre-existing framework
  infrastructure (and the AOT publish is clean, below).
- **Lifecycle correct, no reopen-latch.** `Window.DisposeContentTree` → `DisposeChildren` → each
  `Control.Dispose` calls `BindingExtensions.DisposeBindings`, so every `.Bind` subscription to the
  singleton VM's `PropertyChanged` is removed on close. Reopen builds a fresh view; the singleton VM
  is reused (so its one `TokensChanged` subscription is never duplicated). This is the correct
  handling of the "singleton VM + rebuilt view" idiom.

### 4. App-local composites (app) — CORRECT

`ThemeModeTile` and `AccentSwatchRow` are `Panel`-based; live UI chrome resolves from `Tokens.*`
(`Primary.Base`, `SelectionFill`, `HoverStepFor(HostSurface)`, `BorderSubtle`, `Foreground/Muted`)
and `AccentColor.GetBaseColor(preset, ThemeManager.Theme)`. The only literals are the fixed per-mode
preview palettes (sanctioned by spec §7, commented as such) and the `#E11D48` custom-accent seed
(seed data, not themed chrome). No DRUI020-class hardcoded semantic colors. `AccentSwatchRow`
subscribes and unsubscribes `TokensChanged` (paired) and disposes its non-tree `Popover` in
`OnDisposing`.

### 5. Tests (+41) — mostly solid; two coverage gaps (app)

Counts confirmed (15 VM + 6 composites + 16 shared + 4 latch). The VM tests genuinely exercise dirty
tracking, snapshot commands, live ThemeManager coupling, and the external-mode resync
(`ExternalThemeChange_ResyncsTheMode_AndCountsDirty` asserts count 4→5). The shared-scaffold tests do
address the Stage-0 INFO: StatusBarPanel recipe/cells/divider, KbdChord per-key + separators,
FocusHotkey chord matching **and** the already-focused guard, AppMark, PlaceholderPane, CardHead
(Emphasis/600 — guards the `4839e32` fix). See findings A1/A2 for the two weak ones.

### 6. Report fidelity — FAITHFUL

Every headline claim corroborated (suite count, AOT 0-IL-warnings + ~6 MB native exe, both-theme
captures, UsesBoxModel finding, latch mechanism). One minor overstatement noted (A1). The report is
honest about its named gaps (activation bookkeeping / capture harness are runtime-only; `OnCleanup`
unreachable; center-cell status bug deferred).

## Ranked findings (all LOW/INFO — none blocking)

**A1 — LOW (app / test).** `AccentSwatchRow_Dispose_DetachesTheThemeHook` is vacuous. Revert-and-rerun
proves it: with the `TokensChanged -= OnTokensChanged` line removed, the test still passes, because
`Invalidate()` on a disposed control no-ops rather than throwing — so the test cannot detect the leak
it claims to guard. The unsubscribe *code* is correct; only the test is toothless, and the report's
"unsubscribed... covered by a test" (§7) overstates it. Fix: assert a side effect that only occurs
while subscribed (e.g. a paint/invalidation counter that must not advance after dispose), or drop the
coverage claim.

**A2 — LOW (app / test).** `ToolbarSeparator_IsAFixedOneByNHairline` only asserts `MeasureOverride`
returns `(1, N)` — which was already true in the broken (invisible) version. It does not verify the
actual `4839e32` fix (that the hairline now paints). A fake `IDrawingContext` capturing the
`FillRectangle` call would give it teeth. The paint fix is otherwise runtime-only-verified.

**A3 — INFO (app / test).** Every `new SettingsViewModel()` subscribes to the static
`ThemeManager.TokensChanged` and never unsubscribes. Correct for the production singleton, but in the
test suite each constructed VM is retained by the static event for the test-host lifetime and its
handler fires on every later `SetMode`/`SetAccent` in the shared `ThemeManager` collection. Benign
today (handlers only mutate their own dead state, no assertion is affected), but a latent
cross-contamination risk if a future test ever asserts handler-invocation counts. Consider making the
VM `IDisposable` for tests, or a test-local reset.

**A4 — INFO (app).** `SettingsView._scrollAnimation` (`System.Threading.Timer`) is not deterministically
disposed on view teardown; it self-cleans on the next 16 ms tick after close (guarded by
`_window.Handle == IntPtr.Zero`). Harmless, but a mid-flight nav animation survives ~one tick past
window close. Minor.

**A5 — INFO (app, pre-existing).** `dotnet build` of the showcase emits 6 `IL2026` trim-analyzer
warnings (incl. `ShowcaseWindows.cs:57` `CreateViewWithInstance`, `Program.cs:6` `Run`) because
`PublishAot=true` turns the analyzer on. These are **pre-existing from Stage 0** (the RUC call is at
`9e74754:...ShowcaseWindows.cs:46`) and do **not** appear in the AOT publish (`TrimmerRootAssembly`
satisfies ILC — 0 IL warnings, verified). Not a Stage-1 regression and not a report contradiction;
noted only because the solution build is not IL-clean, which a future reader may trip over.

## Routing summary (Stage 2 is in flight)

- **src (framework):** nothing to change. `a2eb744` (CharSwallowLatch + Window wiring) is correct and
  safe for all apps.
- **app / scaffold (showcase):** A1, A2 (test teeth), A3 (test hygiene), A4 (timer teardown), A5
  (pre-existing build-time trim warning). All optional polish; none block Stage 1.
- The `4839e32` scaffold seams (`ShowcaseWindows.OpenScreen` ITitleBarProvider/IWindowAware,
  `FocusHotkey` already-focused guard, `CardHead` Emphasis, `ToolbarSeparator` paint) are all correct
  and are the shared surface Stage 2+ will build on.
