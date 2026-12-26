The judge's ruling: all ten findings are confirmed. None is refuted and none duplicates another. Design, risk and verification need another round. Everything below comes from reading the code, the tests and the EF Core probe output; nothing was built or run.

F1 confirmed — In `SaveCoreAsync` (`SaveExecutor.cs:47-52`), `PrepareAddedKeys` and `SaveCommandBuilder.Build` run after `CheckBeforeSave`, and both can refuse the save. D2 also puts the second loop of `CheckBeforeSave` (`DeleteBehaviors.cs:147-161`) after the orphans are removed. That loop refuses for any principal the application had already deleted, and D2's dry run only covers what the orphans' own deletions would reach. So a save refused at any of these points has already made the orphans Deleted, and spec line 393 ("a refused save changes no entry") no longer holds. High stands.

F2 confirmed — For an entity already tracked, `Track` goes straight to `Transition` (`StateManager.cs:132-135`). Neither `Transition` (:849-1040) nor `Reload` (:1225-1243) calls `Deletes.Rejoined`; only `Detach` (:764) and `NavigationFixer` touch the severed list. Under D1, an orphan given an explicit state through `Attach`, `Update` or `ReloadAsync` stays listed, and the save deletes its row. `ConflictResolution.cs:474-477` also contradicts the plan's "nothing reverts a deleted entry": a removed account that is reloaded becomes Unchanged. High stands.

F3 confirmed — `Sever` (`NavigationFixer.cs:565-588`) calls `Release` (:700-713), which only clears navigations; the dependent stays filed under its old key. So `DependentsOf` (:986-996) still returns the severed order. When its old customer is then removed, `PrincipalRemoved` deletes the order at once (`DeleteBehaviors.cs:75-76`), instead of leaving it Unchanged as row S14 plans. In the probe, EF Core with `OnSaveChanges` gives "Order10:M c1" at that point. A1 also lists S14 as a guard, so no test would catch this. Medium stands.

F4 confirmed — `ConnectDependents` (`NavigationFixer.cs:1198-1221`) skips only Deleted dependents and those whose reference names another entity. It then calls the three-argument `Connect` (:1228), which only sets navigations and never calls `Rejoined`. A principal tracked again would therefore pull the listed orphan back into its collection while it stays marked for deletion. Medium stands.

F5 confirmed — The plan table shows EF Core keeping the S8 row under both timings while the plan deletes it. That departure, and D3's Unchanged where EF Core reads Modified, are settled inside D5 and D3, and only decision 2 (S12) goes to the owner. Medium stands.

F6 confirmed — The refused-detection plan defines 3a as "`a.Passport = p2` … sets 11 back" and 3f as "`p2.Customer = a`; sets `b` back". In each, one passport is never put back (12 in 3a, 11 in 3f), so this plan's own S5 rule deletes it. A2's "keep their rows" is wrong for those rows. For 3f, the end rows match today's, so "failing before D1" can only fail on an intermediate state that A2 does not name. Medium stands.

F7 confirmed — S6 cannot end Unchanged. The first detection sends the box through `DetectScalarChanges` (:396-416): the nulled key is marked and the box becomes Modified. The second detection finds nothing new and keeps those marks, so the box ends Modified and the save sends an UPDATE. The probe's `OnSaveChanges` run also reads "Box5:M k1". S6 is not a guard either: today the box is deleted at the first detection. S5, S7, S12 and S13 appear in neither the fail list nor the guard list. One part is weaker: S9's "throughout" and S15's planned Unchanged do name states between steps, so those two can fail today on state reads. The core of the finding stands. Medium stands.

F8 confirmed — `State = Unchanged` on an Unchanged or Modified entry already goes `RestoreOriginals` → `ForeignKeyRestored` → `IsSevered` → `FollowKey` → `Rejoined` and `Connect` (`StateManager.cs:191-229`, `NavigationFixer.cs:259-265` and :328). `DiscardTests.cs:124-141`, `A_discarded_severing_is_taken_back`, already shows a Restrict severing taken back this way, with the save sending nothing. So D4's "today it stays listed" and its "Unknown" are both already answered by the code. Low stands.

F9 confirmed — The five asserts that pin `Deleted` are about other paths, none about an orphan:
- `FixupTests.cs:287`: a join row.
- `FixupTests.cs:1367`: an explicit `Remove`.
- `Relationships.cs:454` and :496: a principal's cascade.
- `ConflictResolution.cs:475`: a `DbSet` remove (`first.Accounts.Remove(cid)`).

Low stands.

F10 confirmed — With phase 1's filter text, `tools/test.sh` skips the acceptance assembly (`tools/test.sh:214`). The test needs at least two announced PostgreSQL servers (`data-relationships.acceptance.cs:92-94`), and phase 2 starts only `postgres-18`. So the rewritten `a10_...` test first runs in the four-server gate. Low stands.

Lenses needing a further round:
- **design:** D1, D2 and D6 rest on assumptions the code disproves (F1, F3, F4). The reviewer also left unexamined the dry run on self-referencing or cyclic cascades, and where orphan deletes fall in the statement order of `SaveGraph` and `SaveChain`. Both are direct risks of moving deletion into the save.
- **risk:** F2 shows that paths outside the `State` setter keep orphans listed. The reviewer did not check execution-strategy retries or user-transaction savepoints, either of which runs a save again after D2 has already made orphans Deleted. Bulk statements and `GetDatabaseValuesAsync` against a waiting orphan were reasoned about, not checked against code.
- **verification:** A1's targets and its fail/guard split are wrong (F7, and F3 for S14), and A2's end states are not stated (F6). Once the design changes, the acceptance lines need a fresh review against it.