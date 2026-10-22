# DRUI020 triage — controller rulings (2026-07-16)

Input: 400-site triage (10 classifiers + consistency check, workflow wf_b946dd39-0f4; machine-readable
verdicts in scratchpad/drui020-triage.json). Raw verdicts: FIX 168 / EXEMPT 219 / RULING 14. The
consistency agent found three cross-chunk contradictions and two exemption classes that are disguised
fixes. These rulings resolve all 14 RULINGs and the contradictions; they are binding on the 8.2b
implementers.

## Ruling 1 — the 6px form-label gap family → MINT `FormLabelGap`

Sites: Field.cs:18, RadioGroup.cs:33, ColorPicker.cs:64, ThemeSettings.cs:328/452 (all confirmed
`6` between a label and its control). The value recurs with ONE semantic role across 4+ sites — that
is a de-facto design decision, not drift. Blessing it follows §3.6's own pattern ("named so no
control writes the literal") with zero visual change; snapping to SpacingXs(4)/SpacingSm(8) would be
an unspecced visual change in a polish phase.

**Decision:** mint a §3.6 system metric `FormLabelGap = 6` (home: beside the other §3.6 system
constants in ThemeTokens; document it in design-system.md §3.6 — the doc edit rides the 8.7 docs
pass, the code lands now). Route ALL family sites through it, including Field.cs:18 and
RadioGroup.cs:33 (whose chunks unilaterally FIX'd them while the family question was open — the
consistency agent caught that; they join the family).

**Distinguishing principle (apply everywhere):** recurrence + shared semantic role = mint a name;
one-off tuned geometry = EXEMPT. Hence TabGlyphLayout.cs:16 and TreeView.cs:87 (one-off, spec-silent,
different roles) keep their EXEMPTs, and ThemeSettings.cs:521's 6px swatch GRID gap (web-parity,
feeds wrap math, grid-gap role not label-gap role) = EXEMPT with the web-parity rationale.

## Ruling 2 — sidebar rail rhythm → EXEMPT + 8.7 docs item

Sites: Sidebar.cs:97 (×2 components), Sidebar.cs:99, SidebarSection.cs:21, SidebarSection.cs:33.
navigation.md prescribes SpacingLg-per-section + SpacingXs under labels with no sub-token nudges;
the implementation ships a hand-tuned 2px/6px rhythm that has survived multiple visual reviews and
the user's feel passes. Restructuring the rail inside a token-hygiene task is scope creep with
visual risk.

**Decision:** `[ThemeExempt("hand-tuned rail rhythm; diverges from navigation.md's
SpacingLg-per-section model — reconciliation owned by the 8.7 docs pass")]` on the rhythm sites.
The spec-vs-implementation divergence is RECORDED as an 8.7 docs-pass item (either navigation.md
changes to describe reality, or a future dedicated navigation task restructures — not 8.2b).
Merge the split per-component verdicts on Sidebar.cs:97 / SidebarSection.cs:33 into this single
disposition.

## Ruling 3 — the 9999 pill sentinel → FIX to ONE named constant (overrules 7 EXEMPTs)

Sites: Box.cs:213, Badge.cs:288 (unaccounted in the triage — the consistency agent caught it; it IS
in scope), Avatar.cs:129, Carousel.cs:265, NotificationBell.cs:71, Steps.cs:76/82/83/89, plus the
existing RadiusTokens.cs:23 occurrence. The classifiers' "no token names it" is the trigger to mint
the constant, not an exemption ground — §3.6 verbatim: fixed system constants are "still named so no
control writes the literal."

**Decision:** centralize the pill sentinel as ONE named constant at its natural home (RadiusTokens
already writes 9999 — extend/route through that; implementer picks the exact shape that fits the
existing Radius API, e.g. `Radius.Pill`/`CornerRadius.Pill`). Route ALL sites through it. Zero
visual change (same value). All seven EXEMPTs overruled.

## Ruling 4 — fixed black scrims → FIX to per-ROLE named constants (overrules Carousel EXEMPT)

Sites: Window.cs:93 (0,0,0,100 blocked-owner dim — all 4 component literals are one site),
Carousel.cs:683/687 (0,0,0,120 / 0,0,0,70 media scrims); ModalDialog's (0,0,0,110) backdrop is the
sibling (fix it too if it is among the 400; if not, it is Theming-side already or exempt-scoped —
verify). window-shell.md pins "~40% black" for the owner dim, so the VALUE is spec'd; §3.6 still
requires it named.

**Decision:** mint per-ROLE §3.6 scrim constants — owner-dim (0,0,0,100), modal-backdrop (keep
ModalDialog's current 110), media-scrim pair (Carousel's current 120/70). KEEP CURRENT VALUES
byte-identical — do NOT unify 100 vs 110; they are different roles and unifying is an unspecced
visual change. Route the sites through the constants. Carousel's EXEMPT overruled.

## Net effect

- RULING 14 → 0. FIX ≈ 185 (168 + pill family + scrims + label-gap family). EXEMPT ≈ 215
  (219 − pill/scrim overrules + sidebar-rhythm confirmations).
- New §3.6 named constants to mint FIRST (they unblock the fixes): FormLabelGap, the pill radius
  name, the scrim roles. All live in Theming/ (outside the analyzer scope by design).
- End state for 8.2b: DRUI020 count 400 → 0 (every site fixed or carrying [ThemeExempt]), severity
  flipped to ERROR in .editorconfig, and the 8.1 regex ratchet (LiteralBaselineTests) retired per its
  own file note ("file retires when DRUI020 lands"). Pins must be lowered in-step as literals die —
  the ratchet is two-directional until the moment it is deleted.
