# An edit taken back after a refused detection

**Asked:** 1. After a save refused part way, an edit the application takes back must not be saved (owner, 2026-12-17: yes to "Should the remaining Medium bug be fixed now?"; F1 of `2026-12-17-data-findings-sweep.md`)
**Panel:** requirements, design, feasibility, verification, risk (judge-fable), then design and risk again after the fix was reshaped; judge judge-opus; 23 confirmed and fixed or stated, 0 refuted; its last five corrections are in, the one to the code checked with its own probe
**Approved:** 2026-12-18, decisions 1-3 as recommended
**Closed:** 2026-12-18 — the owner accepted the report; merged into `master` (local, not pushed)

## What reading and measuring found (2026-12-18, at 447b4e0fb)

- `StateManager.DetectRelationshipChanges` applies changed foreign keys, then what navigations gained (`Gained`), then what they lost (`Lost`), and takes the snapshots again only at the end. When one change is refused, for a duplicate key for instance, the changes before it stay applied and their snapshots still hold the old value. Setting the old value back then looks like no change, and the edit is saved.
- EF Core does not undo a refused detection either. What it applied stays and its snapshots know it, so a reversal is seen.
- 88ef6f9c7 recorded each gain as it was applied, and b7ccbc6ac took that out again: in 2b the order was deleted, because `NavigationFixer.RemoveMember` returns before it touches the snapshot when the application already took the member out.

Measured on the change trackers alone, without a database: EF Core 10.0.15, this module at head, and a scratch copy of it with D1 to D4 (`2026-12-17-data-refused-detection.prototype.patch`, beside this plan; the probes were scratch programs and are not kept). Order 10 belongs to customer 1; the relationship is required with `Cascade`; a duplicate elsewhere causes the refusal, in an entry attached after the edited ones. Attached before them, nothing was applied when the refusal came, and every edit but 2j and 2k is taken back correctly today. "M 1" is Modified with foreign key 1; both navigations agree unless said otherwise.

| # | Edit, refused; then the application | EF Core | Today | Fixed |
|---|---|---|---|---|
| 2a | `order.Customer = second`; sets it back | M 1 | M 2, reference names 1 | M 1 |
| 2b | moves it through both collections; moves it back | M 1 | M 2 | M 1 |
| 2c | `second.Orders.Add(order)`; removes it there only | Deleted | M 2 | Deleted |
| 2c' | as 2c, detects, then `first.Orders.Add(order)` | M 1 | M 1 | **Deleted** |
| 2d | `first.Orders.Remove(order)`; puts it back | not measured | Unchanged 1 (guard: never applied before the refusal) | the same |
| 2e | adds a new order without a key; removes it | Detached | Added 2, would be inserted | Detached |
| 2e' | adds an untracked order whose key is set, so an existing row; removes it | Deleted | M, with the new customer | Deleted |
| 2f | `order.CustomerId = 2`; sets it back | not measured | key 1 (guard: the filed value tells) | the same |
| 2g | adds a tag; removes it | no join row | the join row stays Added | no join row |
| 2h | edits reference and collection; takes both back | not measured | M 2, reference names 1 | M 1 |
| 2i | 2a or 2b; `State = Unchanged` | 2a: Unchanged 1 | Unchanged 1 (guard) | the same |
| 2j | `a.Profile = pr2`, a one-to-one whose foreign key is its key, refused by itself; sets `pr1` back | not measured | `pr1` Deleted | both Unchanged |
| 2k | two orders taken out of an optional relationship, the second's setter throws; both put back | not measured | the first ends with a null key, although the collection holds it | M 1, the second Unchanged 1 |
| 3a | `a.Passport = p2`, where `a` held 11 and `b` held 12; sets 11 back | both Deleted | 11 Deleted, 12 saved with customer 1 | both Deleted |
| 3b | as 3a, and sets `b.Passport = p2` too | both Deleted; with `b` attached first only 11 | 11 Deleted, 12 M 2 | **as EF Core** |
| 3c | `a`, which had none, gets a new passport; sets null | Detached | the new one is inserted | Detached |
| 3d | `a`, which held 11, gets a new passport; sets 11 back | 11 Deleted, the new one Detached | 11 Deleted, the new one is inserted | as EF Core |
| 3e | `a`, which had none, gets 12 from `b`; sets null | 12 Deleted | 12 saved with customer 1 | 12 Deleted |
| 3f | `p2.Customer = a`; sets `b` back | 11 Deleted, 12 M 2 | 11 Deleted, 12 saved with customer 1, reference names 2 | as EF Core |
| 4a | a saved tag removed and detected, put back, refused; removes it | the join row Deleted | the link survives | the join row Deleted |
| 4b | two tags removed, the second's collection throws; both put back | not measured | both join rows Deleted | both kept |

2a, 2b and 2c behave the same for a self-reference and a composite key. Optional, 2c ends with a null key; required with `Restrict`, it fails the save.

## Design decisions

- D1: **Record, do not undo, and only when a detection is refused.** While a detection runs, the fixer notes each navigation it found already as it would leave it, because the application was there first. When the detection succeeds the notes are dropped and the snapshots are taken again, as today. When it is refused, each noted reference or member is recorded in its entry's snapshot as the navigation holds it at that moment. What the fixer changed itself is already recorded as it happens.
  - This replaces what the sweep's Log proposed, undoing the whole detection, which would have to bring back deleted and detached dependents and what graph walks tracked.
  - Recording in every detection, as 88ef6f9c7 did and an earlier draft of this plan did, changes detections that succeed: `order.Customer = second; second.Orders.Add(order)`, a read of `Entry(order).State` and `second.Orders.Remove(order)` then deletes the order.
- D2: **What is noted.**
  - `AddMember` and `RemoveMember`, when the collection already agreed (the case 88ef6f9c7 lacked).
  - The members of a skip collection that gained or lost them, before their inverse is changed: `CollectionChanged` touches only the inverse itself (4a, 4b).
  - `SetReference`, when the dependent's own reference already held what the fixer sets, null included.
  - A one-to-one principal's reference only at the end of its own `NavigationChanged`, never in `SetReference`: until then its old value is the only thing that names the dependent it displaces.
- D3: **A graph walk that fails inside a detection takes its notes back** with the rest of its undo. Walks outside a detection note nothing and stay as they are.
- D4: **Refuse before severing.** `NavigationChanged` checks that the new dependent can take the principal before it severs the old one, so 2j changes nothing when it is refused.
- D5: A detection that succeeds is untouched by D1 to D3, and D4 only moves a check that throws anyway.
- Constraint: "not saved" means that the row keeps its old values. After 2a or 2b one `UPDATE` still writes the old key, as in EF Core, and a concurrency token can make it conflict. `State = Unchanged` sends nothing.
- **What stays open.** A dependent that severing deleted does not come back when the application puts it back; today that is so after every detection, refused or not. After a refused save it is seen in:
  - 2c', which this plan makes worse: reading `Entry(order).State` between the two steps is enough.
  - 3a, 3b, 3d and 3f, the one-to-one edits that displaced a dependent. 3b gets worse when `a` was attached first: today one of the two rows is deleted, then both, as in EF Core.
  - 2k on a required relationship with `Cascade`: the first order stays Deleted, as today.
  - `order.CustomerId = null` on a required relationship with a nullable key: setting the key back leaves the order Deleted, as today.
- Out of scope: the Lows of the sweep's Log, undoing a detection, and bringing severed dependents back (decision 2).
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Data/README.md` (G1-G8).

## Decisions for the owner

1. **Follow EF Core where it deletes the row of an edit taken back?** After the refusal the dependent belongs to whom the refused detection gave it. Taking it out there leaves it with nobody, and a required `Cascade` relationship then deletes it at the next save. That is 2c, where the application's only edit was `second.Orders.Add(order)`; 2e', an existing order added and taken out again; and 3a, 3b and 3e for one-to-one. Today these are saved under the wrong customer without an error, except 3b, which loses one row instead of two. 3d and 3f keep losing the displaced passport 11, as today. — recommended: yes. It is the module's rule to follow EF Core, and a silent wrong owner is harder to notice than a missing row. The README then says how to take such an edit back without a loss: put the order into its old collection in the same step, or set `State = Unchanged`. The alternative is to leave one-to-one edits made through the principal as they are today (3a, 3c, 3d and 3e stay wrong) and fix the rest.
2. **Bring severed dependents back, as EF Core mostly does?** — recommended: yes, but as its own plan after this one. A first design restored the deleted entries when a navigation took them in again. A scratch prototype then lost rows in seven sequences: new lines were never inserted, children kept a null key, a delete asked for meanwhile was dropped. The sounder design deletes orphans only at the save, as EF Core does with `ChangeTracker.DeleteOrphansTiming = OnSaveChanges` (its default is `Immediate`), and it changes what the README promises about severing. Until then the cases under "What stays open" are in the README. The alternative is to hold this fix back until that design is ready; the wrong rows of today's column then stay as long.
3. **Where does the fix go?** — recommended: a branch `feat/data-refused-detection` from `master` after the findings sweep is merged, because a source change on the pushed branch voids its nightly campaigns and its CI runs.

## Phases

### Phase 1: record what was applied (done)
Delivers: asked 1 · Changes: `src/Darkraise/Data/ChangeTracking/StateManager.cs`, `NavigationFixer.cs`, `tests/Darkraise.Tests/Data/Saving/FixupTests.cs`, `DiscardTests.cs`, `tests/Darkraise.Data.Testing/Behaviour/Orm` (an existing relationship row), `src/Darkraise/Data/README.md`, `PORTING.md`
- The tests of A1 to A3 first, each seen to fail or named as a guard; then D1 to D4; then A4's check.
- README §Saving and §Relationships: what stays after a refused detection, how to take an edit back, and the open cases. `PORTING.md`: that a severed dependent does not come back.
- Check: the server-less data tests in Debug, about 30 s after the build; then the changed behaviour row on `postgres-18`.

## Sessions

Session 1: phase 1 and Verify

## Acceptance

- A1 (asked 1): after the refusal, 2a to 2k, 3a to 3f, 4a and 4b end as the column "Fixed" says, in the foreign key, both navigations, the entry's state and the join rows; 3b with either customer attached first — tests in `FixupTests`, 2i in `DiscardTests`. 2a to 2h and 3a to 3f also run with the refused change attached first, where everything ends as it was before the edit. Those variants, 2d, 2f and 2i are guards that pass today.
- A2 (asked 1): each note is needed. Without the one in `AddMember` 2e fails, in `RemoveMember` 2b, in `SetReference` 2h with its refusal between the two gains, in `NavigationChanged` 3c, for a skip collection 4a; without D4, 2j fails — each break made once and named in the Log.
- A3 (asked 1): a refused detection that is corrected instead of taken back (the duplicate removed, the edit kept) saves the edit once. A collection that gains a tracked order and a duplicate, both taken out after the refusal, leaves the order Unchanged with customer 1. A graph walk that fails inside a detection leaves a removal that was not applied yet to the next detection — tests in `FixupTests`, the last one seen to fail without D3.
- A4 (asked 1): 2a, 2b and 2j end to end on every provider: after the second save the rows hold the old keys and none is missing — one check inside an existing behaviour row, so no count moves.
- A5: a detection that succeeds behaves as before — no existing data test changes its expectation, and the order of D1's second bullet ends Modified with customer 2, read through `Entry` in between, as a test that fails when the notes are recorded after every detection.

## Gates

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus` · **CI:** `ci.yml`

- Four servers (`postgres-14`, `postgres-18`, `mysql-8.4`, `sqlserver-2022`), Release, under the cap: `DARKRAISE_DATA_SERVERS=FILE dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter 'FullyQualifiedName~Darkraise.Tests.Data&Category!=Timing'`, then `dotnet tests/Darkraise.Acceptance.Tests/bin/Release/net10.0/Darkraise.Acceptance.Tests.dll --no-ansi --filter-namespace Darkraise.Tests.Data --filter-namespace 'Darkraise.Tests.Data.*' --filter-not-trait Category=Timing` — budget 1,200 s
- Gates 1, 2, 3, 11 and 12 of `docs/dforge/gates.md` — budget 10 s; by review: 7, 8 and 9
- On CI: the push run (5, 15, 16) — 900 s; 13 — 720 s; the Windows dispatch's data steps — 3,600 s; the nightly (4, 6, 10, 14) — 9,000 s
- Known: `master`'s red jobs, by name in the findings sweep's report

## Log

- 2026-12-18, phase 1: the tests are in a new partial file, `FixupTests.RefusedDetection.cs`, so that `FixupTests.cs` (1,641 lines) does not grow by 560; `DiscardTests` holds 2i.
- 2026-12-18, phase 1: before D1 to D4, 20 of the new rows failed, each as the column "Today" says; the guards (2d, 2f, 2i, A3's duplicate in one collection, A5) and every refused-first variant passed.
- 2026-12-18, phase 1: 3b with `b` attached first ends with passport 12 Modified with key 2, written to 1 and back; the table says only that 11 is deleted, and the test now pins that.
- 2026-12-18, phase 1: `MoveTo` calls D4's `RefuseKeyChange` instead of repeating its check; the prototype's methods sit before `MoveTo`'s comment, which moved back above it.
- 2026-12-18, A2: each break made once, the named test failing: the `AddMember` note, 2e (and 2c, 2c', 2e'); `RemoveMember`, 2b (and 2k); `SetReference`, 2h with the refusal at 2 (and at 3, 2a, 3f); `NavigationChanged`, 3c (and 3a, 3d, 3e); the skip collection's two notes, 4a and 4b; D4, 2j; D3, the failed walk's test.
- 2026-12-18, A3: the first failed-walk test passed without D3, because a walk moves the tracked dependents only after it has tracked every new entity, so the duplicate order failed it before any note; it now fails on a profile whose key the walk would change, and fails without D3 alone.
- 2026-12-18, README: the advice to put the order into its old collection in the same step has its own test, `An_order_put_into_its_old_collection_in_the_same_step_keeps_its_row` (Modified with customer 1).
- 2026-12-18, A4: in `Save_graph_Fixup`, through `RefusedEditsTakenBackAsync`. On `postgres-18` the row fails without D1 to D4 ("orders moved back after a refused save: expected 2:2,3:2,4:2, actual 2:1,3:1,4:2") and passes with them; 356 results, none failed.
- 2026-12-18, phase 1 check: the server-less data tests in Debug, 3,541, none failed.
- 2026-12-18, phase 1: the notes are one field, not a stack: a detection cannot run inside another, because every public entry to one (a save, `Entry`, `DetectChanges`) enters the context's concurrency detector, which refuses a navigation setter's nested call.
- 2026-12-18, Verify F1: a severing that throws before the dependent lets its principal go drops the notes it took, so the removal the application made is seen again; a walk's undo removes a note by reference, since the failed severing may have dropped it. Two tests, a stuck box removed alone and refused: saved unchanged it is refused again, and unstuck it is saved as one `UPDATE` with a null key; both failed before the fix (the save returned, then wrote nothing).
- 2026-12-18, Verify F1, judged: a first version dropped the notes of a move that throws too, but a detection keeps the key a move copied before its setter refused, so a move taken back then saved the new key; the move keeps its notes, and a severing drops them only for a throw before the dependent's reference is cleared. `A_box_moved_back_after_its_setter_refused_the_move_keeps_its_crate` failed with that version (key 2 written) and passes.
