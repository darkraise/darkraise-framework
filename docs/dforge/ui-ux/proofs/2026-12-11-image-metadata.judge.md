## Verdict
verdict: fix 18dba4925b3afd70
scores: coverage 10 / fidelity 16 / states 12 / deviations 16

## Scores

### Every Item Has Evidence (coverage): 10

The contract has six items: UI-1, UX-1, UX-2, UX-3, OP-1 and OP-2. Each one has a row in the report.

- **UX-1: covered.**
  - `ExportAsViewModelTests.Choosing_each_policy_sets_metadata` runs for each of the four policies. It sets `vm.Metadata`, checks `BuildSettings().Metadata`, exports, and checks the policy on the settings that reach the export port.
  - `ExportAsDialogTests.Metadata_combo_lists_four_policies` also changes the combo's `SelectedIndex` on the dialog built through `ShowAsync`, and checks that `vm.Metadata` and `BuildSettings().Metadata` follow it.
- **UX-2: covered.** All four states of the matrix now have evidence I opened.
  - **Opened with each default:** `Metadata_combo_lists_four_policies` builds the dialog with `initialMetadata` set to each of the four policies and asserts the matching `SelectedIndex`.
  - **A preset applied:** the same test saves a preset, sets a different policy, rebuilds the dialog, selects the preset in the "Preset" combo, and asserts both `vm.Metadata` and the Metadata combo's index.
  - **An unknown policy name:**
    - `EditorSettingsMetadataPolicyTests.An_unknown_policy_name_reads_as_preserve` deserializes `ExportDefaultsSettings` with `"Metadata":"Watermark"` and gets `Preserve`.
    - `PresetPolicyTests.A_preset_naming_an_unknown_policy_is_skipped_and_the_rest_load` writes a presets file in which one preset names `"Watermark"`. Loading it returns only the other preset, with its policy intact.
    - This is the store's existing behaviour: `ExportPresetStore.TryRead` returns null when a preset throws `JsonException`, and `Load` keeps the rest. So "falls back as today" is shown for both the editor setting and the preset store.
  - **A format that cannot hold a block:** each test asserts `export.metadata-not-carried` with the dropped block named and the carried blocks absent from the message.
    - GIF: `GifCodecQaAcceptanceTests.a14_...` drops EXIF and writes the XMP.
    - PNG: `PngApngQaAcceptanceTests.a33_...` drops IPTC, writes EXIF and XMP, and gives no warning when the document has no IPTC.
    - WebP: `WebPCodecQaAcceptanceTests.a14_...` drops IPTC and writes EXIF and XMP.
  - **A small gap, not disputed:** the contract also lists "GIF: no IPTC", and no test exports IPTC to GIF.
    - The warning comes from one generic function, `ExportService.WarnIfMetadataCannotBeCarried`, which checks each block against `codec.MetadataSupport`.
    - Its IPTC branch is exercised by the PNG and WebP tests, and its GIF codec path by the GIF EXIF test.
    - A missing GIF IPTC warning would need GIF's `MetadataSupport` to claim IPTC, which the GIF EXIF test does not catch. The risk is low.
- **OP-2: covered.** The row cites spec Decision 11 ("No boards"), which is the owner's answer.
- **UI-1, UX-3 and OP-1: unproven.**
  - Each row is marked `unverifiable` and none has an `**Accepted by:**` line. No such line exists anywhere in this epic's docs.
  - The stated reason is a real limit of this host: the Linux host cannot render Win32UI (profile §Decisions 2026-12-10, spec Decision 10).
  - But both decisions say these rows stay unverifiable *until the owner accepts them after a Windows capture*. There is no capture and no acceptance quote, so under the criteria the three items are not covered.
  - UI-1's labels, their order, and the use of a `Field` with a `ComboBox` are proven by the dialog test and by the view (`ExportAsDialog.View.cs`, lines 48-51 and 349). The rendering and "no other control on the dialog moves" are not proven.

### Built Matches Promised (fidelity): 16

There is no screenshot, so I judged this from the view and the dialog test.
- `ExportAsDialog.View.cs` adds `new Field { Label = "Metadata", Input = metadataCombo }`, which is the existing component.
- The four labels match the contract's copy exactly, in sentence case and in the promised order. The test asserts them on the built dialog.
- I found no change of component, copy or token. The rendered spacing and the two themes cannot be judged without a capture.

### Every State Is Shown (states): 12

- **Data states:** all four rows of UX-2's matrix have a test, apart from the GIF IPTC example noted above.
- **Control states:** the keyboard walk (UX-3: reaching the combo by Tab in its current order, then moving through the four items with the arrow keys) has no test and no capture.
- **Themes:** the report names dark and light, and neither has any evidence.

### Deviations Are Cited (deviations): 16

- No row is marked deviation, and I found no built difference from UI-1's copy, order or component.
- The three unverifiable rows cite the profile decision and Decision 10 as their reason.
- OP-2 cites Decision 11.
- The UX-2 row marked pass is now backed by its cited tests.

## Disputed

- UI-1: marked unverifiable with no `**Accepted by:**` line. The labels and their order are proven by `ExportAsDialogTests.Metadata_combo_lists_four_policies`. The rendering in dark and light, and "no other control on the dialog moves", have no Windows capture and no owner acceptance.
- UX-3: marked unverifiable with no `**Accepted by:**` line. No test or capture shows the Tab order or the arrow keys moving through the four items.
- OP-1: marked unverifiable with no `**Accepted by:**` line. There is no dark or light capture from `tools/capture.sh --mode dark,light --state dialog-ExportAs "Image Editor: Surfaces"`, and no owner acceptance.

## What would settle it

- UI-1, UX-3 and OP-1 need a Windows capture in dark and light (the `windows=true` dispatch or the owner's machine). The owner's acceptance of each item then has to be quoted in its row as an `**Accepted by:**` line. Nothing on this Linux host can close these three items.
- Optional: a GIF export test with an IPTC block that asserts the IPTC warning would close the last example in UX-2's fourth state.

## Inputs

- I read every cited test, the view, `ExportPresetStore.cs`, and the warning code in `ExportService.cs`.
- I could not open the CI run ids (48729466653 and 48728989407) or the local run counts. I took them as the session's recorded facts.

Verdict: fix 18dba4925b3afd70
