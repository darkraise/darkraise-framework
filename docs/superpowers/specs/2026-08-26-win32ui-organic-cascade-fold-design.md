# Win32UI Organic Cascade Fold

**Date:** 2026-08-26
**Status:** SUPERSEDED by `2026-08-26-win32ui-organic-v2-islands-bodies-design.md`, which is itself
superseded - see that file. Nothing of the fold remains in the code: there is no `ChildrenPerRow`, no
area-and-aspect wrap and no four-item floor. Historical record only.

Originally: approved in chat 2026-08-26 (questions, approach and sections); revised the same day after the first build — a fixed children-per-row count folded siblings but not chains and made `begin.svr` 13,480 wide in Standard mode, so the fold now aims at a shape (§2.1–2.2)
**Scope:** `OrganicCascade` in `Darkraise.Win32UI.Layout.Graph` lays a subtree out as a block whose cards and child blocks wrap into rows within a width budget from the subtree's area and a target aspect, instead of one column per depth with sibling subtrees stacked. One new option. The modder passes its canvas aspect.

## 1. Purpose

On the modder's `begin.svr` the organic tidy draws one link-connected component of 180 cards as a band 1,173 wide and 4,614 tall. The cascade stacks every node's children vertically with subtree heights summed, so a flow with many branches becomes a column; the other six bands are small and sit below it. At fit zoom the cards are unreadable.

The order constraints do not require the column. `ScriptArrangeGraph.Constraints` orders only the children of one parent (its `Top`/`TEther` targets, its `Tif`/`Twhile` targets, its `TState` targets) and the code roots; two siblings' subtrees are unconstrained relative to each other. A parent's children can therefore be laid left-to-right in rows — rows descend, X grows within a row — and the order holds by construction.

## 2. Decisions

Settled with the owner on 2026-08-26.

1. The fold aims at a **shape**: every block's rows wrap at a width budget `sqrt(area of the subtree's cards × AspectRatio)`, the rule the band packer already uses, so a block — and so the band — comes out near the target aspect in any card size. (First decided as a fixed children-per-row count; revised after the first build, see Status.)
2. **Chains fold like siblings**: a run of single children is laid as items in the same rows as the sibling blocks, so a long chain snakes instead of running straight right.
3. `AspectRatio` (width over height, default **1.6**) is an option on `OrganicLayoutOptions`; the modder passes the canvas aspect it already computes for the band packer. A single card never wraps a row of fewer than four items, so small graphs keep reading as a row.
4. Approach **A — block packing**: every subtree is a rectangular block; alternatives B (fold only leaf runs inside depth columns) and C (a post-pass moving sibling subtrees side by side) were rejected — B barely touches a flow whose stacked children have subtrees of their own, C is the least predictable.

## 3. Findings that shape the design

Read out of the code on 2026-08-26.

- `OrganicCascade.Place` assigns every node a column by link depth, gives each column the widest footprint in it, centres every card in its column, stacks children in rank order with subtree heights summed, centres a parent on its children's span, hangs a join off its deepest last-ranked parent then moves it with its subtree to its parents' mean row, brings a join's children back level, and finally pushes down whatever overlaps in a column. The gap before a column two or more links enter grows to a channel per link plus one when the edge style is Orthogonal.
- Sibling reorder (`ReorderSiblings`): siblings the constraints do not pin are sorted toward the mean row of what they link to outside their branch, then by rank.
- `OrganicLayout` runs the cascade on the condensed core (rings condensed to one node whose footprint is the ring box; hubs whose footprint is the fan box), opens rings in their slot, places spokes, separates, gathers, tightens, repairs. Nothing after the cascade depends on columns; the gather's and tighten's flow-link rule needs only that a child sits a column gap right of its parent.
- `ComponentLayout` measures a band tight around its footprints and packs bands on shelves; a band is dropped no higher than the previous band's lowest constrained root. That rule is why the small bands sit under the big one; it is out of scope here.

## 4. Blocks

`OrganicCascade.Place` keeps its signature and returns positions for the same ids. Internally it lays out blocks.

A **block** is the rectangle a subtree occupies. Its **head** is the subtree's root card; its **sequence** is the run from the head through single children (each the only child of the one before); its **items** are the sequence's cards after the head, then the last sequence card's child blocks (in the children's order — rank order, or the reordered list for unpinned siblings).

- The head card (its footprint, as today) sits at the block's top-left.
- The items are laid in rows to the right of the head: the first row starts at the head's right edge plus the **child gap** (§6), level with the head's top; every later row starts at that same x, under everything above it plus `rowGap`. Within a row an item follows the previous one after its gap — the child gap after a sequence card, `columnGap` after a sibling block — and each item's top is the row's top; a row is as tall as its tallest item (the first row at least the head's height).
- A row wraps when the next item's right edge would cross the block's **budget**: `sqrt(area × AspectRatio)`, where area is the sum over the subtree's cards of `(width + columnGap) × (height + rowGap)`, never less than the head, the child gap and the widest item together. A single-card item never wraps a row holding fewer than four items, so a handful of cards reads as a row; a block of several cards may wrap any row that already holds something — a floor on blocks would compound at every level. Four is a floor, not an option.
- The block's width is the widest row's right edge; its height is the last row's bottom.
- A leaf's block is its footprint. A chain therefore snakes — cards left to right, wrapping under the first item — and a parent reads level with its first child.

The **code roots** are the items of a virtual root with no head at the band's left; they fold by the same rule from the whole band's area, so the top level wraps too. Every root of the cascade is a code root or a node with no parent inside the component; both are roots here.

Depth columns, the per-column width, centring in a column, and the final "push down what overlaps in a column" pass are removed: blocks never overlap by construction.

## 5. Order, joins, rings, fans

- **Order** holds by construction. Every item's top is its row's top, so siblings in one row share a Y and increase in X in their order; a row's top is below everything above it plus `rowGap`, so every card in a later row has a larger Y than every card in the rows above. Constrained pairs are siblings (children of one parent) and the code roots, and those are consecutive items in reading order; a sequence card is the only child of its parent and is never constrained against it. Nothing else in the cascade moves a card, so no order repair is needed for what the cascade places.
- **Siblings the constraints pin** keep list order; **unpinned siblings** keep today's reorder toward what they link to outside their branch — keyed by the outside links' mean row, then their mean column, since siblings in one row tie on the row and the column is what puts a linked sibling next to what it links to. That reorder reads a first layout, so the block layout runs twice as the cascade does today: lay out, reorder, lay out again.
- A **join** — a node with several parents — hangs off its deepest, last-ranked parent as today and stays in that parent's block. The pass that moved a join to its parents' mean row and the pass that brought its children back level are dropped: moving a card out of its block breaks the block. Links from the other parents cross blocks.
- A **ring** is a leaf block of its ring box; the ring opens inside it as today. A **hub** is a leaf block of its fan box; the fan is untouched.
- The **flow-link rule** in the gather and the tighten still holds: every child's card is a column gap (or a channel gap) right of its parent's card.

## 6. Gaps and channels

The child gap after a card is `max(LayerSpacing, (children + 1) × EdgeSpacing)` when `EdgeStyle` is Orthogonal and the card has more than one child — a lane for each link from the parent to a child plus one — else `LayerSpacing`. Links from a join's other parents cross blocks and get no reserved channel; the router places them at draw time.

## 7. Options and consumers

```csharp
public sealed record OrganicLayoutOptions
{
    // …existing…
    public float AspectRatio { get; init; } = 1.6f;   // width over height the cascade folds toward; values at or below 0 read as 1.6
}
```

The modder passes `ScriptLayoutMetrics.AspectRatio` — the canvas width over height the view already computes for the band packer, 1.6 in the corpus gate — into `OrganicLayoutOptions.AspectRatio`.

## 8. Testing

Framework, `OrganicCascadeTests` (new) and `OrganicLayoutTests`:

- A parent with six leaves gives rows of four and two at the default aspect: the first four share a row top and increase in X in rank order; the last two sit below the first row's bottom plus `rowGap`.
- A child with its own subtree makes its row taller and pushes the next row down by that height.
- A chain of three is one row; a chain of twelve snakes into rows of four; a wider aspect gives longer rows on a chain of forty; an aspect at or below zero reads as the default.
- A parent sits level with its first child rather than centred on its children, and a join is no longer moved to its parents' mean row; fixtures that asserted centring or the mean row are re-read.
- A join stays in the block of its deepest last-ranked parent; every constrained pair sorts.
- The existing property tests (constraints hold, no footprint overlap, attached nodes absent, identical across runs) run at the default.
- `TighteningKeepsTheCascadesColumns` and `TwoLinkedHubsSitAGapApartNotTwoRadii` stay green.

Modder: `MODDER_SCRIPTARRANGETEST` (the cascade checks re-read against the folded picture where they asserted stacking), `MODDER_SCRIPTVIEWTEST`, `MODDER_SCRIPTEDITTEST`; the Organic corpus sweep `mismatched = 0` with drawn occlusions no worse than 16; `begin.svr` captured through the hook with `overlaps = 0` and the whole drawing's width over height within a factor of two of the canvas's, in Simple and in Standard mode.

## 9. Out of scope

Folding inside fans; the simulation branch for deep cores; packing small bands beside a big one (the cross-band root rule); a user-facing preference for the aspect or the four-item floor.
