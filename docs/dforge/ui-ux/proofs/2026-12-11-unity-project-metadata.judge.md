## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 13 / fidelity 16 / states 13 / deviations 12

## What was read

- Criteria: dforge 5.10.0 `criteria/ui-ux-proof.md`.
- Contract: the report's own Delta (UI-1, UX-1, UX-2, OP-1 plus its worst-case data list) and `docs/dforge/ui-ux/profile.md`.
- Screenshots opened: `.dforge/ui-ux/app-shell/1280x800-dark/unity-guid-search.png`,
  `.dforge/ui-ux/app-shell/800x600-light/unity-guid.png`, and the other boards of the named state `unity-guid`:
  `1280x800-dark/unity-guid.png`, `1280x800-light/unity-guid.png`, `800x600-dark/unity-guid.png`.
- Tests read: `tests/Darkraise.Core.Tests/Assets/UnityProjectTests.cs` (all 9),
  `darkraise-asset-viewer/tests/DarkraiseAssetViewer.Tests/PreviewInfoTests.cs` (`AnAssetOfAUnityProject_EndsOnItsGuid`,
  `AnAssetWithoutDimensions_InTheRoot_ShowsNoDimensions_AndNamesTheRoot`) and `AssetBrowserTests.cs`
  (`Compute_FindsTheAssetOfAPastedUnityGuid`).
- Sample folder listed: `darkraise-asset-viewer/artifacts/samples/unity/**` (to check the folder counts in the boards).

## Item by item

- **UI-1** (GUID row after "Modified", 32 lowercase hex, both themes; none outside a project). Shown at 1280x800 in
  dark and light (`unity-guid.png`) and in the dark search capture: the row "GUID 6f3a9c1e2b7d48a5b0c4e8f1a2d3b4c5"
  sits directly after "Modified", lowercase. `AnAssetOfAUnityProject_EndsOnItsGuid` pins the row's position and value;
  the root-audio test pins an asset without a GUID to exactly four rows, so the "no such row" half is tested. But the
  cited 800x600 board (`800x600-light/unity-guid.png`, and the dark one too) ends at "Modified 2026-12-11 / 00:14", cut
  off. No GUID row is visible at 800x600 at all. The note's claim that "the value column breaks inside the GUID" there
  is not shown by any capture. The worst-case "800x600 facts column" is therefore unproven.
- **UX-1** (pasting a GUID in any case finds the asset; name search unchanged). The dark search capture shows the
  upper-case GUID in the search box, the grid narrowed to `unity-crate.fbx`, and "1 of 41 assets". It is backed by
  `Compute_FindsTheAssetOfAPastedUnityGuid` (upper-case search) and `A_name_filter_that_is_a_guid_finds_its_asset`.
  Name search is unchanged: the boards show "unity-crate" finding the asset, and `Compute_KeepsTheFolderAndTheSearch_InTheSortAsked`
  still passes. Accepted.
- **UX-2** (`.meta` and the root-level Unity folders kept out of the grid, the counts and the total). The core tests prove
  that `.meta` files are hidden, that folder `.meta` files give no GUID, and that the four folders are skipped only
  directly under a Unity root (and not under `Assets/Library` or `other/Library`). In the current boards the folder
  `unity` counts 10. That equals the sample's files minus the 11 `.meta` files and `Library/cached.png`, so the
  counts visibly exclude them. The report's note ("the sample `unity` folder counts 3") matches only the older search
  capture (41 assets). The boards now show 10 and 48, because the sample grew in later epics. The note is out of date,
  but the behaviour holds. Accepted.
- **OP-1** (GUIDs come from the index; a changed `.meta` updates them). `The_index_keeps_the_guids_and_the_projects`
  reopens through `OpenAsync` and finds the GUID. `A_changed_or_removed_meta_changes_the_guid_of_its_asset` drives
  `ApplyChanges`, the watcher's entry point, for a change and for a removal. Accepted.
- Worst-case list: nested project (the sample `unity` under `samples`, and the test at `games/nested`), a project at the
  root (`Project("")`), `Library` outside a project, a folder's `.meta`, a malformed `.meta` and a shared GUID are all
  covered by `UnityProjectTests`. The 800x600 facts column is not covered (see UI-1).

## Differences found

- At 1280x800 the GUID wraps inside the value, after its 28th digit ("…a2d3" / "b4c5"), in both themes. A wrapped
  identifier is harder to read and to compare by eye. The report marks the row pass and cites only "open item 168".
  That is a backlog reference, not a user answer, profile decision or accessibility need.
- At 800x600 the GUID row is below the fold, and no capture scrolls to it. The report marks this pass and cites the same
  open item.
- The search box placeholder still says "Search by name" although it now matches GUIDs. The report notes this but
  cites no decision. It does not break the Delta's wording, so it is recorded here and not disputed.
- The search capture (41 assets, unity 3, Textures 1) and the boards (48 assets, unity 10, Textures 2) come from
  different sample states. Each one is consistent within itself, but the Results paragraph describes the older one.

## Criteria

- **Every Item Has Evidence: 13.** UX-1, UX-2 and OP-1 have opened evidence that shows them. UI-1 cites an 800x600
  board that does not show the GUID row, so the 800x600 half of UI-1 and the worst-case "800x600 facts column" have no
  evidence.
- **Built Matches Promised: 16.** The row label, position after "Modified", lowercase value, type and tokens match in
  both themes at 1280x800. The mid-token wrap of the value falls short of a clean presentation.
- **Every State Is Shown: 13.** The default and GUID-search states are shown at 1280x800. The search state exists only
  in dark. The 800x600 facts column is listed as worst-case content but no capture shows it, and none scrolls to the
  row. The data edge cases are covered by tests.
- **Deviations Are Cited: 12.** The GUID breaking across lines and the 800x600 row below the fold are both real
  differences marked pass, and each cites only "open item 168", not a user answer, a profile decision or an
  accessibility need.

## Disputed items

- UI-1: the cited 800x600 board (`.dforge/ui-ux/app-shell/800x600-light/unity-guid.png`, and the dark one too) ends at
  a cut-off "Modified" row. No GUID row is visible at 800x600, so the 800x600 claim and the worst-case "800x600 facts
  column" are unproven. At 1280x800 the GUID wraps mid-value, which is marked pass without a cited decision.

## To ship

Add a capture state with the facts scrolled to the GUID row at 800x600 in both themes. Then either keep the GUID on one
line, or record the owner's acceptance of the wrap (and of the row below the fold at 800x600) as a decision and mark
those rows deviation. Optionally refresh the UX-2 note to the current sample counts.

Verdict: fix b6e4e8c976f35d13
