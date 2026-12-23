# Panel round 2 — judge judge-opus's rulings

All 14 confirmed; R2 lowered to Medium. Linux probes re-run and reproduced (walro.py, lost.py, persist.py). Round-1 findings not closed: F1, F2, F8, F17; the other 19 closed.

What each fix must do:

- R1 (High): the lost-lock check per platform (on Windows `LockFile` refuses a re-lock of a held range, so skip it or probe with a second handle; a `File.Copy` drops nothing there); share mode fixed at `ReadWrite` and stated; A4's copy line Linux-only; phase 1's lock tests run in a Windows dispatch before phase 2, not at Verify.
- R2 (Medium): a read-only open of a WAL file refuses while a native process is active, or also takes the reserved and pending bytes, or D3, A4 and the README state that native writers are not kept out in WAL mode.
- R3 (High): D5 states the rollback order (restore pages, sync the database, then finalize the journal); phase 6 adds workloads crashing at every operation of hot-journal recovery, `RollbackAsync` after a spill, D13's rollback, a journal-mode switch and the last-close checkpoint, including a second crash during the recovery after a crash.
- R4 (High): D5 adds SQLite's stale-header guard (zero the next header location before the record count is written, or truncate a leftover journal before the first record); `PERSIST` joins phase 6 and A2; a fixture of a stale `PERSIST` journal.
- R5 (Medium): any failure inside a cursor mutation makes the transaction rollback-only (`CommitAsync` refuses); the fault file system fails and cancels reads too.
- R6 (Medium): name the commit point per mode; a failure after it surfaces with `OutcomeUnknown` true (or reports committed, with the checkpoint failure kept apart) and the engine stops accepting calls; name the I/O-error exception type; test both sides of the commit point.
- R7 (Medium): zero and sync the journal header before a `DELETE`-mode delete, or exempt `DELETE`; rewrite decision 4's reasoning and A3's exemption to what the model does.
- R8 (Medium): re-take the locks before every commit and spill too; in WAL mode also check the WAL path still names the open file (size, header salts).
- R9 (Medium): a lost engine writes nothing at close.
- R10 (Medium): a read-only open of a path with a read-write engine gets a read-only connection on it; a read-write open while only a read-only engine exists is refused or upgrades it — the plan says which.
- R11 (Medium): phase 6 workloads that free and reuse pages in one transaction and that drop a tree, each also ending in `RollbackAsync`.
- R12 (Medium): an I/O error and a cancellation at every operation of the smoke workloads, a seeded sample in the full matrix, recovery and close included.
- R13 (Low): an in-memory pending state blocks new readers while a commit or spill waits; a timed-out commit leaves its transaction open and retryable.
- R14 (Low): a bounded retry on sharing violations for journal create and delete on Windows; the README lists that and the 1 GiB `File.Copy` failure.

Lenses: risk needs measurement, not another paper round — the plan should not be approved until a Windows dispatch has measured re-locking on the same handle, a second handle and `File.Copy`, and the share mode native `sqlite3` needs; those probes belong to phase 1's work. Design: none further (balancing and WAL checksums are covered by the reference round trips and the sampled crash images).
