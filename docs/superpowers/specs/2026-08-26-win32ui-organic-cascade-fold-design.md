# Win32UI Organic Cascade Fold

**Date:** 2026-08-26
**Status:** Approved in chat 2026-08-26 (questions, approach and sections)
**Scope:** `OrganicCascade` in `Darkraise.Win32UI.Layout.Graph` lays a subtree out as a block whose children wrap into rows, instead of one column per depth with sibling subtrees stacked. One new option. The modder takes the default.

## 1. Purpose

On the modder's `begin.svr` the organic tidy draws one link-connected component of 180 cards as a band 1,173 wide and 4,614 tall. The cascade stacks every node's children vertically with subtree heights summed, so a flow with many branches becomes a column; the other six bands are small and sit below it. At fit zoom the cards are unreadable.

The order constraints do not require the column. `ScriptArrangeGraph.Constraints` orders only the children of one parent (its `Top`/`TEther` targets, its `Tif`/`Twhile` targets, its `TState` targets) and the code roots; two siblings' subtrees are unconstrained relative to each other. A parent's children can therefore be laid left-to-right in rows — rows descend, X grows within a row — and the order holds by construction.

## 2. Decisions

Settled with the owner on 2026-08-26.

1. The fold uses a **fixed budget**, not the canvas aspect: a parent's children wrap after `ChildrenPerRow` of them, whatever their subtrees' widths. The same parent always gives the same shape.
2. The budget is **children per row**, default **4**, an option on `OrganicLayoutOptions` for every consumer; a consumer sets 1 for vertical stacking. The modder takes the default.
3. Approach **A — block packing**: every subtree is a rectangular block; alternatives B (fold only leaf runs inside depth columns) and C (a post-pass moving sibling subtrees side by side) were rejected — B barely touches a flow whose stacked children have subtrees of their own, C is the least predictable.

## 3. Findings that shape the design

Read out of the code on 2026-08-26.

- `OrganicCascade.Place` assigns every node a column by link depth, gives each column the widest footprint in it, centres every card in its column, stacks children in rank order with subtree heights summed, centres a parent on its children's span, hangs a join off its deepest last-ranked parent then moves it with its subtree to its parents' mean row, brings a join's children back level, and finally pushes down whatever overlaps in a column. The gap before a column two or more links enter grows to a channel per link plus one when the edge style is Orthogonal.
- Sibling reorder (`ReorderSiblings`): siblings the constraints do not pin are sorted toward the mean row of what they link to outside their branch, then by rank.
- `OrganicLayout` runs the cascade on the condensed core (rings condensed to one node whose footprint is the ring box; hubs whose footprint is the fan box), opens rings in their slot, places spokes, separates, gathers, tightens, repairs. Nothing after the cascade depends on columns; the gather's and tighten's flow-link rule needs only that a child sits a column gap right of its parent.
- `ComponentLayout` measures a band tight around its footprints and packs bands on shelves; a band is dropped no higher than the previous band's lowest constrained root. That rule is why the small bands sit under the big one; it is out of scope here.

## 4. Blocks

`OrganicCascade.Place` keeps its signature and returns positions for the same ids. Internally it lays out blocks.

A **block** is the rectangle a subtree occupies:

- The node's card (its footprint, as today) sits at the block's top-left.
- Its children's blocks sit to the right of the card, separated from the card's right edge by the **child gap** (§6). They are laid in rows: at most `ChildrenPerRow` blocks per row, in the children's order (rank order, or the reordered list for unpinned siblings) left-to-right with `columnGap` between blocks; rows top-to-bottom with `rowGap` between rows; a row is as tall as its tallest block and each block's top is the row's top.
- The block's width is the card's width plus the child gap plus the widest row; its height is the greater of the card's height and the rows' total height.
- The first row starts level with the card's top, so a parent reads level with its first child; a single-row parent with a taller first row is not centred on it — the outline reading (parent, then its children beside and below it) replaces today's centring. A leaf's block is its footprint.

The **code roots** are the children of a virtual root with no card at the band's left; they fold by the same rule, so the top level wraps too. Every root of the cascade is a code root or a node with no parent inside the component; both are roots here.

Depth columns, the per-column width, centring in a column, and the final "push down what overlaps in a column" pass are removed: blocks never overlap by construction.

## 5. Order, joins, rings, fans

- **Order** holds by construction. Every card's top is its block's top, and every block in a row has the row's top, so siblings in one row share a Y and increase in X in their order; a row's top is below the previous row's bottom plus `rowGap`, so every card in a later row has a larger Y than every card in the rows above. Nothing else in the cascade moves a card, so no order repair is needed for what the cascade places.
- **Siblings the constraints pin** keep list order; **unpinned siblings** keep today's reorder toward what they link to outside their branch — keyed by the outside links' mean row, then their mean column, since siblings in one row tie on the row and the column is what puts a linked sibling next to what it links to. That reorder reads a first layout, so the block layout runs twice as the cascade does today: lay out, reorder, lay out again.
- A **join** — a node with several parents — hangs off its deepest, last-ranked parent as today and stays in that parent's block. The pass that moved a join to its parents' mean row and the pass that brought its children back level are dropped: moving a card out of its block breaks the block. Links from the other parents cross blocks.
- A **ring** is a leaf block of its ring box; the ring opens inside it as today. A **hub** is a leaf block of its fan box; the fan is untouched.
- The **flow-link rule** in the gather and the tighten still holds: every child's card is a column gap (or a channel gap) right of its parent's card.

## 6. Gaps and channels

The child gap between a card and its child rows is `max(LayerSpacing, (children + 1) × EdgeSpacing)` when `EdgeStyle` is Orthogonal — a lane for each link from the parent to a child plus one — else `LayerSpacing`. Links from a join's other parents cross blocks and get no reserved channel; the router places them at draw time.

## 7. Options and consumers

```csharp
public sealed record OrganicLayoutOptions
{
    // …existing…
    public int ChildrenPerRow { get; init; } = 4;   // values below 1 read as 1; 1 is the vertical stacking
}
```

The modder passes nothing: `ScriptArrange` keeps building `OrganicLayoutOptions` as today and takes the default. A density- or pref-driven value is out of scope.

## 8. Testing

Framework, `OrganicCascadeTests` (new) and `OrganicLayoutTests`:

- A parent with six leaves and `ChildrenPerRow = 4` gives rows of four and two: the first four share a row top and increase in X in rank order; the last two sit below the first row's bottom plus `rowGap`.
- A child with its own subtree makes its row taller and pushes the next row down by that height.
- `ChildrenPerRow = 1` stacks children vertically as today — not today's coordinates, since a parent now sits level with its first child rather than centred on its children and a join is no longer moved to its parents' mean row. Fixtures that assert stacking (the modder's `cascade-siblings-*` checks, the framework's cascade tests) run with N = 1 and are re-read where they asserted centring; `AChainCascadesIntoARow` holds at any N; the rest run at the default.
- A join stays in the block of its deepest last-ranked parent; every constrained pair sorts.
- The existing property tests (constraints hold, no footprint overlap, attached nodes absent, identical across runs) run at the default.
- `TighteningKeepsTheCascadesColumns` and `TwoLinkedHubsSitAGapApartNotTwoRadii` stay green.

Modder: `MODDER_SCRIPTARRANGETEST` (the cascade checks re-read against the folded picture where they asserted stacking), `MODDER_SCRIPTVIEWTEST`, `MODDER_SCRIPTEDITTEST`; the Organic corpus sweep `mismatched = 0` with drawn occlusions no worse than 16; `begin.svr` captured through the hook with `overlaps = 0` and the 180-card band's height in the same order as its width.

## 9. Out of scope

Folding inside fans; the simulation branch for deep cores; packing small bands beside a big one (the cross-band root rule); a user-facing preference for `ChildrenPerRow`; the canvas aspect as a fold target.
