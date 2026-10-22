# CascadeSelect drill-in — design (Phase 7.7, finding S-5)

Status: accepted 2026-07-14 (controller design off the 7.7 recon). Normative acceptance contract:
docs/win32ui/design/selection.md §CascadeSelect (:463-528). This doc records mechanism decisions +
sanctioned breaks; the contract governs recipes/keyboard.

## What exists (recon-verified)

CascadeSelect (56 lines) IS the spec's named anti-pattern: a Panel of N side-by-side ComboBoxes fed by
`SetLevels(params Func<string[], string[]>[])` — no trigger, no overlay, no selection property, no
events; state lives in a closure. Zero tests. Building blocks: ComboBox's trigger+Popover+owned-list
shape (EnsurePopover/OnItemSelected/CommitHighlight; DismissOnTriggerClick=false); MenuPopup's
Right/Left drill keyboard state machine (the SHAPE, not its multi-popup-chain rendering — the contract
wants ONE panel whose content slides); BreadcrumbBar (internal, Dialogs-scoped — visual precedent only
for path text); TreeNode (the only tree node type — carries TreeView baggage: decorations/actions/
IsExpanded).

## Mechanism decisions

1. **Full rebuild**: `CascadeSelect : Control` — a ComboBox-identical trigger (rest/hover/pressed/
   focus/disabled recipes, chevron) whose value text is the committed PATH, Body 13 Foreground, levels
   joined by " / " in ForegroundMuted, MIDDLE-truncated (leaf always survives; ancestors elide first —
   own minimal collapse, BreadcrumbBar as visual precedent only). SANCTIONED BREAK: the Panel base +
   `SetLevels` API die with the anti-pattern; demo rebuilt.

2. **Data model — new slim `CascadeNode`** (NOT TreeNode — its TreeView members would dangle):
   `Text`, `Children` (List<CascadeNode>), `HasChildren` (=> Children.Count>0 || HasLazyChildren),
   `HasLazyChildren` (bool), `Tag`. Control API: `Roots` (List<CascadeNode>),
   `LoadChildren` (Func<CascadeNode, IReadOnlyList<CascadeNode>>? — invoked on first drill into a
   lazy branch; the SetLevels lazy-callback pattern, endorsed by S-5's fix sketch), `SelectedNode`
   (CascadeNode?), `SelectedPath` (IReadOnlyList<CascadeNode>, derived), `SelectionChanged` event,
   `Placeholder` ("Select a location"-class). Async completion is out of scope — LoadChildren is
   synchronous; a branch whose loader is slow is the CONSUMER's problem (skeleton rows render while a
   marked-loading branch resolves via a `BeginLoad/EndLoad` seam — minimal: `IsLoading` flag on the
   node + skeleton rows when set + header stays interactive).

3. **Overlay**: ONE panel (shared overlay recipe via Popover; DismissOnTriggerClick=false per
   ComboBox), width = trigger width, max height 8×Cell; shows ONE level at a time over an internal
   level stack (the path being drilled). Level header (levels ≥2): Cell-height pinned row — 16px
   chevron-left + parent label Small 12/600 ForegroundMuted — BorderSubtle hairline below; click =
   back. Empty branch: "No options at this level" + the back header.

4. **Rows**: Cell height. Branch = label Foreground + 16px chevron-right ForegroundMuted right-aligned
   (SpacingSm inset) — the non-color branch cue (never a Border* color). Leaf = ComboBox option row
   (SelectionFill + Foreground + 16px Primary check when current). Hover Surface3 (overlay), 90/140;
   pressed held instant. On reopen: DEEP-OPEN to the committed leaf's level, leaf scrolled into view,
   ancestors on the path show Primary TEXT (no fill) at each level.

5. **Commit semantics**: leaf-only default — click/Enter on a leaf commits, closes, focus returns to
   the trigger (the 4.3 stack). `AllowBranchSelection` (bool, default false — the contract's
   discouraged any-node variant, named by the plan): when true, Enter on a branch COMMITS it while
   clicking its chevron-right zone (or Right) still drills; the contract's "prefer an 'All of X' leaf"
   guidance goes in the property doc.

6. **Keyboard**: closed = opens like ComboBox (Down/Enter/Space; ComboBox's own pattern — the
   DatePicker bare-arrow ban does NOT apply here, the contract says "opens like ComboBox"). Open:
   Up/Down rows (wrap per ComboBox's list), Home/End within level, Right/Enter drill a branch (first
   row highlighted after drill), Enter commits a leaf, Left/Backspace back one level (level 1: Left
   no-op; Esc closes), Esc CANCELS EVERYTHING restoring the pre-open committed value (snapshot on
   open). Type-ahead out of scope (contract: search is out of scope).

7. **Motion**: overlay Pop (Popover's 5.2a defaults). Level drill: outgoing content translates left
   ~25% panel width + fades while the incoming slides from the right, 150ms ease-in-out
   (Tokens.MotionStateMs + Easing.Movement); back mirrors; header cross-fades in sync; panel height
   eases (Unfold 150) when level row counts differ. ONE FrameScheduler registration drives both
   levels; clip BOTH to the panel's rounded rect BEFORE the translate transforms (the D2D note + the
   known world-pivot/clip-order gotchas); unregister at settle. Reduced motion: instant swaps (free
   via the clamped tokens).

## Out of scope (ledgered)

Async LoadChildren; search/type-ahead; CellLg size ladder (contract lists Cell/CellLg — Cell only,
ladder with the Phase-8 size sweep); trigger Invalid/Busy beyond ComboBox-recipe inheritance; DR/S
adjacent findings not named by S-5.

## Tests (acceptance) — greenfield

(a) Trigger renders the middle-truncated path (leaf survives; " / " separators Muted). (b) Drill/back
level stack: Right/Enter into branch (lazy loader invoked once, cached), Left/Backspace back, level-1
Left no-op, header click = back. (c) Commit: leaf click/Enter commits+closes+SelectionChanged+focus to
trigger; AllowBranchSelection matrix (Enter commits branch, chevron zone drills). (d) Esc: pending
drill state discarded, pre-open value restored, focus to trigger. (e) Deep-open on reopen: committed
leaf's level shown, leaf SelectionFill+check + scrolled visible; on-path ancestors Primary text.
(f) Empty branch + loading skeleton rows (header interactive). (g) Row recipes render ops (branch
chevron Muted; hover Surface3). (h) Drill motion: one registration, both levels clipped, settle
unregisters, reduced-motion instant. (i) 5.5 idle-zero stays green. Demo rebuilt: region→city→district
+ lazy branch + AllowBranchSelection examples replacing the N-ComboBox sections.
