# UI proof for Windows appearance

**Contract:** docs/dforge/ui-ux/proofs/2026-12-14-win32ui-windows.md
**Fingerprint:** 2d26e653fb0e86d0
**Judge:** ship 2d26e653fb0e86d0 — docs/dforge/ui-ux/proofs/2026-12-14-win32ui-windows.judge.md
**Platform:** Windows desktop, Win32UI
**Viewports:** 960x640, 1200x800, 1600x1000
**Themes:** Windows Light and Dark, Default and Flat regression checks
**Evidence:** local

## UI/UX contract

**UI/UX depth:** feature — an optional Windows appearance with live preview in the existing Theme gallery.

### UI

- **UI-1** — Use Windows neutral surface roles for the page, header, raised cards, overlay menus and separators. Honor chosen palettes and custom surfaces. Keep existing presets distinct.
- **UI-2** — Use tighter rounded control corners, opaque field fills, a quiet resting baseline and a stronger accent or validation edge. Show primary and secondary buttons, selection, disabled and invalid states with real controls in both modes.

### UX

- **UX-1** — Choose Default, Flat or Windows in the Theme demo by pointer or keyboard. Retain application ownership of the preset. Round-trip the new choice in settings, preserve System mode and follow Windows color changes only when the default accent is active.
- **UX-2** — Preserve keyboard rings and explicit borders. Check long text, focus, error and disabled fields, all built-in palettes for hint contrast and 100%, 125%, 150% and 200% scale. The preview is local and synchronous with no loading, server or offline states.

### Output promise

| ID | Promise |
|---|---|
| OP-1 | Inspect the demo at all three logical window sizes, verify both render modes, and check Default and Flat compatibility. Provide side-by-side state boards for Light and Dark. |

## Results

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/win32ui-windows/cards/windows_comfortable_light_017_Card.png, .dforge/ui-ux/win32ui-windows/cards/windows_comfortable_dark_017_Card.png, WindowsAppearanceTests.NativePaletteAndSystemAccentRespectOverrides, WindowsAppearanceTests.WindowsKeepsAppSurfaceColorsAcrossPresetChanges | The neutral surface hierarchy separates cards and headers from the page. The popup uses the overlay role. Application overrides survive. |
| UI-2 | pass | .dforge/ui-ux/win32ui-windows/Windows-Light-100.png, .dforge/ui-ux/win32ui-windows/Windows-Dark-100.png, WindowsAppearanceTests.FieldsShowRestingFocusedAndErrorEdgesWithoutChangingInsets, WindowsAppearanceTests.CompositeFieldsOwnOneIndicatorAndRespectPresetChanges | Side-by-side states use real controls. The field baseline changes thickness inside the field without changing layout. |
| UX-1 | pass | .dforge/ui-ux/win32ui-windows/default/appearance-keyboard-Windows-Light-960x640.png, .dforge/ui-ux/win32ui-windows/software/appearance-pointer-Windows-Dark-1600x1000.png, WindowsAppearanceTests.OptInPickerTracksPointerKeysAndExternalChanges, WindowsAppearanceTests.WindowsIsOptInAndRoundTripsWithoutRevivingRetiredNames, WindowsAppearanceTests.NativePaletteAndSystemAccentRespectOverrides | Pointer and keyboard traverse all three appearances. The app controls the preset, mode and accent independently. |
| UX-2 | pass | .dforge/ui-ux/win32ui-windows/default/panels/fields-focus-Windows-Light-1200x800.png, .dforge/ui-ux/win32ui-windows/software/panels/fields-error-Windows-Dark-1600x1000.png, WindowsStateBoardTests.RenderWindowsStates, ContrastFloorTests.StandardHintPaintAndFocusRules | Keyboard focus, long text, disabled and error states, explicit borders, four scales and all built-in palettes are covered by the walkthroughs and tests. |
| OP-1 | pass | .dforge/ui-ux/win32ui-windows/narrow/windows_comfortable_light_014_Button.png, .dforge/ui-ux/win32ui-windows/default/Light-960.log, .dforge/ui-ux/win32ui-windows/software/Dark-1600.log, WindowsStateBoardTests.RenderWindowsStates, PresetTests, PresetFitTests | Wrapped rows stay visible beside the inspector. Both launch configurations completed the size and mode matrix. The two boards above can also be generated at 125%, 150% and 200%. |

## Automated checks and scope

- The Windows desktop platform guide is marked unverified. The local walkthrough in `.dforge/ui-ux/win32ui-windows/walk/Program.cs` sent pointer and keyboard messages to its own hidden demo window. It used isolated settings, walked the picker with Home, Right and End, checked System mode, and tabbed through the fields in both directions. No system setting was changed.
- All 12 walkthrough logs under `.dforge/ui-ux/win32ui-windows/default` and `.dforge/ui-ux/win32ui-windows/software` ended with `walk complete`. Each configuration ran both modes at all three sizes. The default renderer and forced software path were exercised at launch. CaptureClient redraws in software in both configurations, so these captures cannot establish hardware pixel parity. Desktop composition, UI Automation, OS high contrast and owner E2E were outside this check.
- Set DRUI_STATE_BOARD_DIR to a local directory and run WindowsStateBoardTests in the Windows test project to regenerate the eight boards. The test checks pixels at 100%, 125%, 150% and 200%. The accent tests use controlled color samples.
- The Release test build and Debug demo build completed with zero warnings. The final focused run passed 1,992 with two explicit skips. The broader Release run excluding Automation passed 15,009 with six skips and the same ten imaging failures as the previous run. The focused run also includes the later menu, settings and custom surface checks.
