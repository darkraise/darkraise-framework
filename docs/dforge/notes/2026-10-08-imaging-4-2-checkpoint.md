# Imaging step 4-2 checkpoint — single instance with file forwarding

Plan: `docs/superpowers/plans/2026-10-08-imaging-4-2-single-instance.md`. Register row 3.

## Branches and heads

| Repository | Branch | Base | Head |
|---|---|---|---|
| darkraise-framework | `feat/imaging-4-2-single-instance` | `b5f28d1c` (master) | `e985a55a` |
| darkfoto | `feat/imaging-4-2-single-instance` | `16ec69ef` (main) | `83157f33` |

Framework commits: `c28a7bf9` argument forwarding pipe, `ccab646e` held forwarded arguments, `36be27b7` forward a second launch's arguments, `682aec5c` documentation, `2e6287be` this note, `e985a55a` final-fix test.
darkfoto commits: `0db400d8` batch-open status message, `96bccbc3` launch-file queue, `275af282` command line to the shell, `53fd5e79` open forwarded files after recovery, `87e8d0ca` drop the unwired gate and channel, `83157f33` release launch files after recovery (final fix).

## The live second-launch check

Run twice. The first run (2026-10-08) found darkfoto's "Recover unsaved work" prompt up, with two recovery files from the owner's real profile; the forwarded picture stayed queued behind it for the 60 seconds the script waited, which is the designed behaviour (files open only after the prompt is answered). The raise path already worked: the no-argument launch restored the minimised window and `primary restored: True`. The second run, with the owner answering "Not now", output verbatim:

```
primary pid 2500
If a recovery prompt is showing, answer it now; the check waits up to 60 s for the title to change.
second exited: True code 0
title shows the file: True
title: forwarded.png - darkfoto
foreground is primary: True
no-argument launch exited: True code 0
primary restored: True
foreground is primary: True
primary stopped
```

Screenshots (scratch, never committed): `C:/Users/Darkraise/AppData/Local/Temp/imaging-4-2/after-forward.png` shows darkfoto titled "forwarded.png — darkfoto" with a `forwarded.png` tab open, 256 × 256, 8 bpc, sRGB, in front of the terminal; `after-raise.png` shows the restored window in front. The console prints the title's dash as an ASCII hyphen; the window itself shows the em dash.

Owner's hand launch (Win+R, with another window in front of a running darkfoto, forwarding `forwarded.png`), recorded verbatim: "yes, it came to the front with the picture open".

The live check added `forwarded.png` to the owner's darkfoto recent files (`%APPDATA%/darkfoto`); nothing else in the profile changed.

## Baseline against now

| Check | Baseline | Now |
|---|---|---|
| `Darkraise.Tests` | 13469 passed, 0 failed, 1 skipped | 13484 passed (+15: 9 channel, 6 forwarding), 0 failed, 1 skipped |
| App suite, root namespace | 19 | 20 (+1 smoke arguments) |
| App suite, Shell | 701 | 711 (+5 batch message, +5 launch queue) |
| App suite, Startup | 14 | 8 (−6, the removed `SingleInstanceGateTests`) |
| App suite, other namespaces | unchanged | unchanged; `failed: 0` in all 14 |
| Verification suite | 52 passed | 52 passed |
| GuiVerify | 57/57 | 57/57 |
| Six darkfoto gates | passed | passed (`verify-aot` with no darkfoto running) |
| Modder build | 0 errors, 0 warnings | 0 errors, 0 warnings |
| Win32UI warning filter | empty | empty |

The App sequence nets +5 (+1, +10, −6), as the plan expects. No failing tests at baseline or now.

## Task 4's threading confirmations (from the final file, `DarkraiseApplication.cs`)

1. The second-launch path calls nothing that awaits (lines 108-116; `ArgumentChannel.cs:97-100` is `Connect(int)`, `Write`, `Flush`, `WaitForPipeDrain`).
2. `StartForwardListener` runs only after `TryAcquire` succeeded (called at line 121 on the primary path).
3. `ReceiveForwardedArguments` is reached only through one `MessageLoop.BeginInvoke` per payload (line 262).
4. `StopForwardListener` (line 220) runs before `instanceGuard?.Dispose()` (line 221).
5. The second-launch path disposes `Container` (line 113), with or without `ForwardArguments`.

## Rulings and deferred items worth knowing

- Amendments: A1 lets Task 1 accept the one uncommitted register change; A2 (header) names the container disposal on a refused launch, which spec §3.3 requires.
- Parked: `ArgumentChannel.ListenAsync` does not isolate an exception thrown by its callback. The only production callback is the `MessageLoop.BeginInvoke` hop, which cannot throw in practice, and the channel is internal.
- Deferred minors: the forward listener is not cancelled if startup throws before the message loop's `try` (same leak class as the guard and container there); a listener failure is dropped without a trace at shutdown (`catch (AggregateException)`; traced since `4265e9ef`, see below); `TrySend` can throw on an unusual timeout; the read-timeout path has no test; the channel tests do not dispose their `CancellationTokenSource`.
- Task 11 ran its suites and gates before its live check, because the live check needs the owner at the desktop.

## Findings

None open. The first live run's unopened picture was the recovery prompt holding it, not a defect.

## Merge order on the owner's "merge it"

Framework first, then darkfoto.

## Final review

One Claude review (Codex off, no `gates.md`): no Critical or Important findings, "ready to merge with fixes". One fix wave, then a scoped re-review that verdicted every fix ADDRESSED with no new issues. Fixed: `StartAsync` now releases launch files from a `finally`; the darkfoto CHANGELOG says command-line pictures open at start; the overclaiming test was renamed; a re-entrancy fact (mutation-checked) pins forward ordering inside a handler. Deferred: a live cold launch with a file on the command line (needs the owner at the recovery prompt), the untested `WindowShowMode.Hidden` skip, switch values rewritten as paths by `AbsolutePaths` (harmless today), the spec's old test-class and `For` signature wording, and a stale row in darkfoto's `docs/v0.10a-deferred-findings.md`. Out of scope, noted by the re-review: `StartAsync` runs fire-and-forget, so an exception from the prompt is never logged.

## After the merge

Four deferred items were fixed on `fix/imaging-4-2-deferred` and merged to framework `master` (`2834d6ef`) and darkfoto `main` (`9eca458c`) on 2026-10-08. The listener's two silent failure paths, a pipe that cannot be created in `ArgumentChannel.ListenAsync` and a listener fault caught in `StopForwardListener`, now write a `Debug.WriteLine` (`4265e9ef`). The spec names `ForwardedArgumentsTests` and `For(attempted, opened, error, noun)` (`2834d6ef`). darkfoto's `AbsolutePaths` carries a comment on switch values rewritten as paths (`339d8d1b`). Row 136 of `docs/v0.10a-deferred-findings.md` lists only the file-association types that remain (`9eca458c`). Covering run: `ArgumentChannelTests` and `ForwardedArgumentsTests` 16 passed, 0 failed; the Win32UI build had 0 errors and 0 warnings; the darkfoto build succeeded.

The live cold launch ran the same day against a fresh Release build of darkfoto `main`. No copy was running; darkfoto started with `forwarded.png` on its command line. The owner answered the recovery prompt, and the output was:

```
cold pid 7152
window up: True
title before prompt answered: darkfoto
If a recovery prompt is showing, answer it now; the check waits up to 120 s for the title to change.
title shows the file: True
title: forwarded.png - darkfoto
still running: True
foreground is primary: True
primary stopped
```

The screenshot (scratch, `C:/Users/Darkraise/AppData/Local/Temp/imaging-4-2/after-cold-launch.png`) shows darkfoto in front, titled "forwarded.png — darkfoto", with the `forwarded.png` tab open.

Still deferred: the untested `WindowShowMode.Hidden` skip in `DispatchForwardedArguments`.
