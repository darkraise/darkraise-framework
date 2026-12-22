# Darkraise.Win32UI documentation

Darkraise.Win32UI is a desktop UI framework built directly on Win32 and Direct2D — no WPF, no WinForms, no third-party
packages. You describe UIs as control trees (through the fluent `View.*` builders, draml XML markup, or both), bind
them to ViewModels, and the framework handles windowing, layout, theming, input, and rendering. It ships 90+ themed
controls and is NativeAOT-compatible.

## Documentation map

- [Large data sets](large-data.md) covers loading off the UI thread, view lifetime, bounded UI updates and large grids.
- [Getting started](getting-started.md) — build an application: project setup, ViewModels and views, lifecycle,
  theming, dialogs, multiple windows, NativeAOT, and draml markup.
- [Design system](design-system.md) — the visual baseline every control follows: tokens, surfaces, the
  interaction-state contract, motion, and the accent spine.
- [Design specs](design/README.md) — per-control design specs, one file per category, all complying with the design
  system.
- [Extending controls](extending-controls.md) — add or revise controls without breaking the system; the design system
  turned into a step-by-step checklist.
- [Implementation notes](implementation-notes.md) — living log of architecture decisions, deviations, and tradeoffs,
  newest first.
- [Known limitations](known-limitations.md) — an honest accounting of what 1.0 does not do.
- [Reviews](reviews/) — point-in-time audits of render quality and design-system compliance.
