# UI proof: Unity project metadata (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-11-unity-project-metadata.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-11-unity-project-metadata.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The delta below was written before the build (M7 row 1, R57), at touch depth: one row in the inspector's facts and
what the search box matches. Core's catalogue recognises Unity projects, skips their editor folders, hides their
`.meta` files and gives each asset its GUID. The judge round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-11 — Inside a Unity project the `.meta` files are hidden from the grid and the counts; outside one they are
  ordinary files. (Owner: "Hide them".)
- 2026-12-11 — `Library`, `Temp`, `Logs` and `UserSettings` are skipped only directly under a Unity project's root.
  (Owner: "Unity roots only".)
- 2026-12-11 — The app shows the GUID in the facts and finds an asset by a pasted GUID. (Owner: "GUID row + GUID
  search".) No state boards beyond one capture state (touch depth).

## UI/UX contract

**UI/UX depth:** touch — one facts row and the search box's matching

- **UI-1** — An asset of a Unity project shows a "GUID" row, its 32 lowercase hexadecimal digits, after "Modified" in
  the inspector's facts, in both themes; an asset outside one has no such row.
- **UX-1** — Typing or pasting a GUID into the search box, in any letter case, lists the asset that has it; the
  search by name is unchanged.
- **UX-2** — A Unity project's `.meta` files and its `Library`, `Temp`, `Logs` and `UserSettings` folders are not in
  the grid, the folder counts or the status bar's total.
- **OP-1** — The GUIDs come from the scan and the index: an opened project shows them without reading the `.meta`
  files again, and a changed `.meta` updates its asset's GUID while the folder is watched.

### Worst-case data

A Unity project nested below the opened folder, a project at the opened folder itself, a `Library` folder outside a
project, a folder's `.meta`, a malformed `.meta`, two assets sharing a GUID, and the 800x600 facts column.

## Results

Walked 2026-12-11 on app commit `75a3150` (framework `051488241`). The board state `unity-guid` (the sample Unity
project's `unity-crate.fbx` inspected) at both sizes and themes under `.dforge/ui-ux/app-shell/<size>-<theme>/`, and
`unity-guid-search.png` (its GUID pasted in upper case) at 1280x800 dark (5 hidden captures; opened: 1280x800 dark
search, 800x600 light), `scripts/test.ps1 --filter PreviewInfoTests --filter AssetBrowserTests` (20 passed), and the
framework's `UnityProjectTests` (9) with the rest of the Assets tests (236 on the framework host, 120 on xUnit). A
local scan of `plant-tycoon` found its project `unity` (3,699 GUIDs, no duplicate, no `Library` entry) and of
`arcuz-chronicles` its `ArcuzRemake` (928 GUIDs, no duplicate; 13 files without one, all in `~` folders Unity does not
import). No live walk (owner rule: no visible app run without asking).

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-guid-search.png, .dforge/ui-ux/app-shell/800x600-light/unity-guid.png, AnAssetOfAUnityProject_EndsOnItsGuid | at 1280x800 the GUID wraps onto two lines; at 800x600 the row is below the fold and the facts scroll to it, the value column breaking inside the GUID as it does for long values there (open item 168) |
| UX-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-guid-search.png, Compute_FindsTheAssetOfAPastedUnityGuid, A_name_filter_that_is_a_guid_finds_its_asset | the placeholder still says "Search by name" |
| UX-2 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-guid-search.png, Meta_files_of_a_Unity_project_are_hidden_and_give_their_guid_to_the_asset_beside_them, Unity_folders_are_skipped_only_directly_under_a_Unity_root | the sample `unity` folder counts 3: the two assets and `ProjectVersion.txt` |
| OP-1 | pass | The_index_keeps_the_guids_and_the_projects, A_changed_or_removed_meta_changes_the_guid_of_its_asset | |

UI proof: pending — the judge round is deferred to M8 (profile decision 2026-12-09).
