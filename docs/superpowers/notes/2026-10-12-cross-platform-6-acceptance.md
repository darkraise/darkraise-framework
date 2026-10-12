# Spec 6 register sweep: acceptance run

Run 2026-10-12 on branch `feat/cross-platform-6-sweep` at `e8366b12` (framework) and `65c3be8e` (darkfoto, branch `feat/cross-platform-6-sweep`). The controller ran the commands; the figures below are copied from the run output files.

## Build

- Incremental `tools/build.sh`: `errors: 0  warnings: 13`, exit 0. The Task 7 Step 4 count of warnings in the two test projects is `0`.
- Non-incremental `dotnet build "Darkraise Framework.slnx" --no-incremental`: rc 0.
  - Distinct sample IL2026/IL3050 warnings: **13**. The plan expected 15; the measured number is 13, so rows 91 and the new PublishAot row carry 13.
  - Distinct warnings of any other kind: **0**.

## Suites against baseline C1 (`c6f2d0cb`)

| Suite | Baseline total / failed / skipped | This run total / failed / skipped | Difference |
|---|---|---|---|
| core | 5390 / 0 / 18 | 5460 / 0 / 18 | +70 |
| win32ui | 12218 / 0 / 1 | 12235 / 0 / 1 | +17 |
| editor | 2015 / 0 / 0 | 2015 / 0 / 0 | +0 |

The editor total is the sum of its 11 per-shard totals: 329 + 5 + 226 + 39 + 21 + 154 + 122 + 1 + 608 + 82 + 428 = 2015, with 0 skipped in every shard. Core includes the Corpus classes, as the baseline does. All three suites passed.

## Orphan check

`tools/orphans.ps1` listed one `dotnet.exe` (PID 12280): the pwsh host that runs the script itself. Nothing this run started was left running.

## Image page capture

`tools/capture.sh --mode dark,light "Image"`:

- `C:\Repositories\Personal\darkraise-framework\.superpowers\run\capture-20261012-213552\default_dark_054_Image.png`
- `C:\Repositories\Personal\darkraise-framework\.superpowers\run\capture-20261012-213552\default_light_054_Image.png`

Neither PNG shows the orange `#EA580C` tile. In dark mode the File and Clipboard areas are empty outlined boxes and the Embedded resource box is a flat dark grey rounded square. In light mode the File and Clipboard boxes are empty and the Embedded resource box is a near-black rounded square. The asset `samples/Darkraise.Win32UIDemo/Assets/solid.png` itself holds a 2x2 RGB image whose pixels are all `ea580c`, so the tile is not showing the decoded image in the captured frame.

The same page captured at master c735f22e (old malformed asset) in a temporary worktree is identical: all three boxes are blank, including the File box, which decodes a generated PNG synchronously. The headless capture renders through a CPU DC render target, and Image.OnRender swallows the GetBitmap failure, so this tooling draws no Image bitmaps whatever the asset holds (register row 111). The asset's validity rests on PngWicParityTests (64/0, solid.png decodes to all ea580c). Spec 6 §8 item 6 is not met by this run; it stays open for the owner to look at the Image page in the live demo.

Register rows 107 to 110 were added beyond the brief's four new rows by controller ruling; they record deferred findings the ledger reserved for this task.

## Benchmarks (non-reference hardware, informational)

| Row | Median ms | Target ms | Worst ms |
|---|---|---|---|
| export.estimate.ms | 1095.816 | 3050 | 1463.370 |
| open.png24 | 139.999 | 500 | 145.103 |
| export.png24 | 898.082 | 3200 | 920.869 |

The targets were set in Task 19 (`export.estimate.ms` 3050) and Task 23 (`open.png24` 500, `export.png24` 3200). They gate only on the reference machine. All three rows report a nonzero median.

## darkfoto

`DfverifyCommandTests` and `SpikeRowTests` in `tests/Darkfoto.App.Tests`: total 10, passed 10, failed 0, skipped 0.
