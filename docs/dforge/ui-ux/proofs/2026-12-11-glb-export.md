# UI proof: GLB export (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-11-glb-export.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The delta below was written before the build (M6 row 3, R56), at touch depth: one button in the model inspector's bar
and the messages of its command. Core gains `GlbWriter` and `ModelExport.WriteGlb`; the glTF reader reads
`KHR_materials_emissive_strength`. The judge round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-11 — An image neither PNG nor JPEG is converted to PNG when a codec decodes it, and otherwise its textures'
  slots are left out and reported. (Owner: "as recommendation", 1a.)
- 2026-12-11 — An emissive colour above 1 is written through `KHR_materials_emissive_strength`, which the reader now
  reads. (Owner, 2a.)
- 2026-12-11 — Structural validity is checked on the dev host by the Khronos glTF-Validator over the round-trip
  outputs (`tools/assets/glb_validate.py`), not in CI. (Owner, 3a.)
- 2026-12-11 — The app exports the inspected model only; no batch export. (Owner, 4a.) No state boards (touch depth).

## Delta

**UI/UX depth:** touch — one button on the existing model inspector bar and its status messages

- **UI-1** — The model inspector's bar holds an "Export as GLB" button (icon `FileBox`, tip "Export as GLB") after
  "Extract textures", wrapping with the bar at the pane's width, in both themes.
- **UX-1** — The button opens a save dialog filtered to "GLB model (*.glb)", in the model's folder, offering the
  model's name as `.glb`; a name typed without the extension gets it.
- **UX-2** — Over an existing file it asks "1 file already exists in <folder>. Replace it?" and leaves the file when
  refused.
- **UX-3** — A finished export says "Exported <name>.glb", adding "1 image converted to PNG" or "<n> images converted
  to PNG" when it converted any.
- **UX-4** — An export that left something out says "Exported <name>.glb; left out: <the first note>", with "(and <n>
  more)" when there are more.
- **UX-5** — A failed export says "Could not export the model: <reason>" and leaves the target as it was.
- **OP-1** — The file is written off the UI thread, through a temporary file moved into place.

### Worst-case data

The skinned, animated Blender FBX (`skinned`), the FBX with an external texture (`textured-external`), a model with a
mesh of points and lines only (`MeshPrimitiveModes`), a target that is a folder, and an existing target.

## Results

UI proof: pending — the walk and the judge round run at M8 (profile decision 2026-12-09).
