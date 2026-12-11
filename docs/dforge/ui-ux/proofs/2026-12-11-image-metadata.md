# UI proof: Export As dialog, Metadata field

**Contract:** docs/dforge/specs/2026-12-10-image-metadata-design.md
**Fingerprint:** 18dba4925b3afd70
**Judge:** ship 18dba4925b3afd70 — docs/dforge/ui-ux/proofs/2026-12-11-image-metadata.judge.md
**Platform:** Windows desktop (Darkraise.Win32UI); proven from the Linux dev host through the `ci.yml` dispatch `windows=true`
**Viewports:** the dialog at its default size
**Themes:** dark, light
**Evidence:** local

## Results

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | unverifiable | ExportAsDialogTests.Metadata_combo_lists_four_policies | the four labels and their order are proven on the dialog built through `ExportAsDialog.ShowAsync` (editor suite, run 48729466653: 4629 run, 0 failed); the rendering needs a Windows capture (profile decision 2026-12-10, spec Decision 10) |
| UX-1 | pass | ExportAsViewModelTests.Choosing_each_policy_sets_metadata | A25; editor suite in `windows=true` run 48729466653, 4629 run, 0 failed |
| UX-2 | pass | ExportAsDialogTests.Metadata_combo_lists_four_policies, EditorSettingsMetadataPolicyTests.Default_policy_round_trips, EditorSettingsMetadataPolicyTests.An_unknown_policy_name_reads_as_preserve, PresetPolicyTests.A_preset_naming_an_unknown_policy_is_skipped_and_the_rest_load, GifCodecQaAcceptanceTests.a14_an_export_with_preserve_writes_the_xmp_and_warns_for_the_exif, PngApngQaAcceptanceTests.a33_a_preserve_export_to_png_carries_exif_upright_and_xmp_with_no_warning, WebPCodecQaAcceptanceTests.a14_an_export_with_preserve_writes_exif_and_xmp_and_warns_for_iptc | opened with each default and after a preset: the matching item (A25, editor suite in run 48729466653); an unknown policy name: the editor setting reads Preserve and the preset store skips that preset and loads the rest; a format that cannot hold a block: GIF without EXIF, PNG without IPTC and WebP without IPTC each report `export.metadata-not-carried` (core suite, push run 48728989407; the two unknown-name tests run locally: editor 6 of 6, core 2 of 2) |
| UX-3 | unverifiable | - | Tab order and arrow keys need a real window; the Linux host cannot render Win32UI (A26) |
| OP-1 | unverifiable | - | behaviour is proven by the editor tests above; the dark and light rendering waits for `tools/capture.sh --mode dark,light --state dialog-ExportAs "Image Editor: Surfaces"` on Windows and the owner's acceptance |
| OP-2 | pass | spec Decision 11 | no state boards, by decision |

**Accepted by:** UI-1: "Accept unproven (Recommended)"
**Accepted by:** UX-3: "Accept unproven (Recommended)"
**Accepted by:** OP-1: "Accept unproven (Recommended)"

The owner chose that option on 2026-12-11 in a dialog asking how to settle UI-1, UX-3 and OP-1 before the final review; its description read: "You accept UI-1, UX-3 and OP-1 as unproven now; Claude records your words as the acceptance line, re-judges the proof and continues the final review."

## Automated checks

- editor suite (`windows=true` run 48729466653): 4629 run, 0 failed
- ui-lint on src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs: no findings
