# Photoshop render kit — owner instructions

This kit produces every Photoshop **reference render** the darkfoto engine's golden tests compare
against. You run one script in Photoshop; it writes 40 PNG files. You do not need any scripting
knowledge — just follow the steps.

## What you need

- Photoshop CC (any recent version — 2019 or newer is fine).
- The darkfoto repository on this machine.
- The two input images already generated. If the folder
  `assets/verification/golden/blend-modes/inputs/` does **not** contain `backdrop.png` and
  `source.png`, ask a developer to run `dfverify gen-golden-inputs` first (they are committed to
  the repo, so normally they are already there).

## Steps

1. Open Photoshop.
2. Menu: **File → Scripts → Browse...**
3. Select this file:
   `assets/verification/golden/ps-render-kit/render-goldens.jsx`
4. A folder picker appears titled **"Select the darkfoto repository root folder"**. Choose the
   **top** darkfoto folder — the one that directly contains the `assets` folder. (If you prefer,
   you can instead open the `.jsx` in a text editor and set `REPO_ROOT` near the top to your repo
   path; then the picker is skipped.)
5. Photoshop opens, composites, flattens, and saves images for a minute or two. Windows will flash
   open and closed — that is normal; do not touch Photoshop while it runs.
6. When it finishes, a dialog reports **"Renders written: 40 (expected 40)  Errors: 0"**. Click OK.

## Verify it worked

After a successful run these files exist under `assets/verification/golden/`:

- `blend-modes/ps-ref/` — 32 PNGs (`Normal-8.png`, `Normal-16.png`, `Multiply-8.png`, … through
  `Luminosity-16.png`) plus `provenance.json`.
- `compositing/ps-ref/` — 6 PNGs (`passthrough.png`, `isolated.png`, `clipping-chain.png`,
  `mask-default.png`, `mask-unlinked.png`, `mask-disabled.png`) plus `provenance.json`.
- `curves/ps-ref/` — 2 PNGs (`composite-3pt-8.png`, `composite-3pt-16.png`) plus
  `provenance.json`.

That is **40 PNGs + 3 `provenance.json`**. Commit all of them.

## If the dialog reports errors

The dialog will say how many steps failed and point you to `render-errors.log` in this
`ps-render-kit/` folder. Send that log file back to a developer — each line names the scene that
failed and the Photoshop error. The successful renders are still written; only the failed ones are
missing, and re-running is safe.

The script also writes a `render-progress.log` in this folder on every run, listing each step it
reached (open, convert, blend mode set, export, and so on). It is a diagnostic trace, not a
deliverable — do not commit it, but include it when you send a log back.

## Troubleshooting

**A dialog says "Invalid enumeration value" (or any other fatal error) and no images appear.**
This means the script stopped during early setup, before it could render anything. It now records
what happened even in that case. Send **both** `render-errors.log` and `render-progress.log` from
this `ps-render-kit/` folder to a developer. Together they pinpoint the exact operation that
failed (`render-errors.log` gives the Photoshop message, line, and last step; `render-progress.log`
shows every step reached up to that point). Then re-run once a fixed script is provided.

**The dialog reports fewer than 40 renders (some scenes failed).** A partial re-run is safe: each
run regenerates **all 40** PNGs from scratch and overwrites them in place, so you never need to
delete anything or re-run only the failed scenes. Once a fixed script is provided, just run it
again and confirm the dialog reports "Renders written: 40 (expected 40)  Errors: 0".

## Re-running

Re-running is **idempotent**: it overwrites the existing PNGs in place, overwrites both logs at the
start of each run, and (on a fully clean run) deletes any stale `render-errors.log`. Run it again
any time the inputs change or after a Photoshop update, then re-commit. The `.log` files are
diagnostics only — do not commit them.

## Language / locale

The script uses Photoshop's internal command IDs and DOM enum properties, not menu names, so it
works on any Photoshop UI language. If you have a choice, run the **English** UI, but a non-English
Photoshop will still produce identical results — no menu names are matched. If a blend mode or step
ever fails on your version, it is logged (see above) rather than matched by a localized string.

## Notes for developers

- Exports use **Save As** with `PNGSaveOptions` (not Save for Web) so 16-bit documents export as
  true 16-bit PNGs. Photoshop's internal 15-bit (0–32768) representation scales to 0–65535 on
  export; the golden tolerance rows (8-bit deltas ×257) absorb this (doc 14).
- The exact layer stacks, opacities, blend modes, mask geometry, and curve points are the contract
  in `SCENES.md`. The engine tests in Task 23 must replicate those definitions. Do not edit the
  script without editing `SCENES.md` (and vice-versa).
- This kit only writes the reference PNGs and their provenance. The tolerance and register rows for
  these suites are added by Task 23 proper, not by this kit.
