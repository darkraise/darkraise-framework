## Verdict
verdict: ship 18dba4925b3afd70
scores: coverage 17 / fidelity 16 / states 16 / deviations 16

## Scores

### Every Item Has Evidence (coverage): 17

The contract has six items: UI-1, UX-1, UX-2, UX-3, OP-1 and OP-2. Each one has a row in the report.

- **UX-1: covered.** `ExportAsViewModelTests.Choosing_each_policy_sets_metadata` (tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs) runs for all four policies. It sets `vm.Metadata`, checks `BuildSettings().Metadata`, exports, and checks the policy on the settings that reach the export port. `ExportAsDialogTests.Metadata_combo_lists_four_policies` also drives the combo's `SelectedIndex` on the dialog built through `ShowAsync` and checks that `BuildSettings().Metadata` follows it.
- **UX-2: covered.** I opened a test for each row of the state matrix.
  - Opened with each default: `Metadata_combo_lists_four_policies` builds the dialog with `initialMetadata` set to each policy and asserts the matching `SelectedIndex`.
  - A preset applied: the same test saves a preset, switches to another policy, selects the preset in the "Preset" combo, and asserts both `vm.Metadata` and the Metadata combo's index.
  - An unknown policy name: `EditorSettingsMetadataPolicyTests.An_unknown_policy_name_reads_as_preserve` reads `"Watermark"` as `Preserve`. `PresetPolicyTests.A_preset_naming_an_unknown_policy_is_skipped_and_the_rest_load` loads a presets file where one preset names `"Watermark"` and gets only the other preset back.
  - A format that cannot hold a block: the GIF test (`a14_..._warns_for_the_exif`), the PNG test (`a33_...`, with and without IPTC) and the WebP test (`a14_..._warns_for_iptc`) each assert one `export.metadata-not-carried` warning that names the dropped block and does not name the carried blocks.
  - A small gap, not disputed: the contract's "GIF: no IPTC" example has no test of its own. The same generic warning path is covered by the PNG and WebP IPTC tests.
- **OP-2: covered.** The row cites spec Decision 11 ("No boards"), which is the owner's answer.
- **UI-1, UX-3 and OP-1: covered by acceptance.** Each row is marked `unverifiable` and has its own `**Accepted by:**` line.
  - **Is the reason a real limit of this host?** Yes. The dev host is Linux, Win32UI's Direct2D window cannot render on it, and `tools/capture.sh` is Windows-only. Spec Decision 10 records the same limit.
  - **Does the line name the item?** Yes. Each line begins with its item ID. The quoted text is the option label, "Accept unproven (Recommended)", which does not name the items on its own. The dispatch states that the dialog's description named exactly these three rows, so I accept the lines. Quoting the dialog's description rather than only the button label would make the record self-contained.
  - Beyond the acceptance, UI-1's four labels, their order and the use of the existing `Field` and combo box are proven by `Metadata_combo_lists_four_policies` and by `ExportAsDialog.View.cs` (lines 46-51 and 349).
- I could not open the CI runs the report cites (48729466653 and 48728989407). I read the tests themselves and took the run counts as recorded facts.

### Built Matches Promised (fidelity): 16

There is no screenshot. Because UI-1 and OP-1 are accepted as unverifiable, I did not lower this score for the missing captures. I judged fidelity from the view and the dialog test.

- `ExportAsDialog.View.cs` line 349 adds `new Field { Label = "Metadata", Input = metadataCombo }`, which is the existing component.
- The four labels at lines 48-51 match the contract's copy exactly, in sentence case and in the promised order. The test asserts them on the built dialog.
- I found no change of component, copy or token.

### Every State Is Shown (states): 16

- **Data states:** all four rows of UX-2's matrix have a test. The one exception is the GIF IPTC example noted under coverage.
- **Keyboard walk and themes:** these belong to UX-3 and OP-1, which are accepted as unverifiable. Under the criteria they are not counted against this score.
- **Control states:** the contract lists no hover, disabled, pending or invalid state for this field.

### Deviations Are Cited (deviations): 16

- No row is marked deviation, and I found no built difference from UI-1's copy, order or component.
- OP-1 promised that the owner would accept the rendering after a Windows capture. The owner instead accepted it without a capture. That difference is cited by the owner's answer in the `**Accepted by:**` lines. Spec Decision 10 offered "accept unproven now" as an option.
- OP-2 cites Decision 11.
- A small staleness, not disputed: OP-1's Note still says the rendering "waits for ... the owner's acceptance". The `**Accepted by:**` line below it now settles that.

## Disputed

None.

## Inputs

- I read the criteria, the contract (spec §UI/UX contract and Decisions 10 and 11), the report and the earlier judge file. I also read every cited test: `ExportAsDialogTests`, `ExportAsViewModelTests`, `EditorSettingsMetadataPolicyTests`, `PresetPolicyTests`, and the GIF, PNG and WebP acceptance tests. I grepped `ExportAsDialog.View.cs` for the field and its labels.
- The report cites no screenshots or state boards, and the contract names none (Decision 11).

Verdict: ship 18dba4925b3afd70
