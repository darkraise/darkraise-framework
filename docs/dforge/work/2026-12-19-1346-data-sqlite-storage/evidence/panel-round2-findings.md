# Panel round 2 — reviewer judge-fable (risk, design), on the plan revised after round 1

Probes (Linux only, .NET 10, Python sqlite3 3.46.1): /var/tmp/claude/claude-0/s/361052105951/scratchpad/r2/ (walro.py, lost.py, persist.py, net/Program.cs). Windows statements are from memory of Win32 and SQLite os_win.c documentation, not run.

R1 [High] [risk] D2, D3, phase 1, Gates: Windows lock behaviour is promised as a phase 1 measurement, but nothing runs on Windows before Verify. Likely differences (from memory): `FileStream.Lock` calls `LockFile`, and re-locking a range the same handle holds fails with `ERROR_LOCK_VIOLATION`, so D2's re-take would mark the engine lost at its first transaction; a second handle does not drop the first handle's locks, so A4's "a `File.Copy` of the open file is detected" cannot hold on Windows; the share mode is unstated — native SQLite opens with FILE_SHARE_READ|FILE_SHARE_WRITE, an engine handle opened `FileShare.None` gives `sqlite3` "unable to open database file", not "locked". On Linux the re-take is idempotent (strace: F_SETLK twice = 0).

R2 [High] [risk] D3: "native writers get busy" is false for a WAL-mode database — native WAL writers lock the `-shm` file, not the reserved and pending bytes, so a native writer overwrites and restarts the WAL under the engine's read-only in-memory index. Probe walro.py: "wal native write: 3000 commits written while the read-only holder has its shared locks", salts changed; .NET read-only FileStream: three ranges locked, native write: written.

R3 [High] [design] D5, D13, phase 6: the crash order of a rollback is neither stated nor tested — restored pages written, database synced, then the journal finalized (atomiccommit.html, from memory). No workload is hot-journal recovery, a `RollbackAsync` after a spill, D13's rollback after a failure, the journal-mode switch, or the last-close checkpoint.

R4 [High] [design] D5, phase 6, A2: `PERSIST` has no fault workload and no reference test, and D5 omits SQLite's stale-header guard (pager.c syncJournal zeroes a stale header where the next header would go, from memory): a crash can roll back the current transaction and then older page images. The default `TRUNCATE` has the same hazard on a file whose journal a native tool left in PERSIST, unless the engine truncates before its first record. Probe persist.py shows the stale header intact behind a shorter transaction.

R5 [Medium] [risk] D13, D5, D12: a failure or cancellation inside a cursor mutation (`InsertAsync`, `DeleteAsync` mid-balance, sub-journal spill) has no rule — a caller can commit a half-balanced tree; nothing makes the transaction rollback-only. The fault file system cannot fail or cancel a read.

R6 [Medium] [risk] D13: a failure at or after the commit point (sync after the TRUNCATE truncate, sync after the PERSIST zeroing, a WAL sync failing after the commit frame was written, an automatic checkpoint failing inside `CommitAsync`) is not covered; "a transaction never completes after one of its writes failed" is false there; a retry applies it twice. `DatabaseException.OutcomeUnknown` exists for this; the plan names no exception type for an engine I/O error.

R7 [Medium] [design] D5, D12, decision 4, A3: `DELETE` cannot meet A3: its commit point is an unsynced delete that D12 may drop, so the synced journal returns hot and rolls back a returned commit; A3 exempts only the first transaction while decision 4 says "every transaction". D12's directory-loss rule never produces decision 4's hazard (the journal is synced before database pages are written). WAL's first transaction has the same gap, unexempted. Zeroing and syncing the header before the delete would make DELETE commits durable.

R8 [Medium] [risk] D2: two holes in the lost-lock check: WAL mode (the counter is compared in rollback mode only; a native open and close between transactions deletes the WAL and the engine appends to an unlinked file — probe lost.py: path exists False, links 0); inside a write transaction after a spill (a native process rolls back the spilled journal as hot, counter unchanged — probe: journal gone, counter 1).

R9 [Medium] [risk] D2, D7: a lost engine's close is not said to write nothing — its last-close checkpoint would copy stale frames over another writer's pages.

R10 [Medium] [design] D1, D3: a read-only and a read-write open of one path in one process is undefined — on Linux closing the read-only handle kills the writer's locks, or the read-only connection silently runs on a writable handle.

R11 [Medium] [design] D9, phase 6: no fault workload allocates from the freelist, frees and reuses a page inside one transaction, or drops a tree — where SQLite skips journaling a free leaf's content (btree.c pHasContent, from memory); a wrong shortcut there passes every crash check and corrupts on rollback.

R12 [Medium] [risk] phase 6, D13: I/O errors and cancellation are injected only "for chosen operations" with no rule — the second-failure path, a failure during recovery at open and during the last-close checkpoint can go untested. Every-operation injection costs one in-memory run per operation.

R13 [Low] [design] D8: no pending state stops new readers while a rollback-mode commit or spill waits — under steady overlapping reads every commit fails after the busy timeout; what a timed-out `CommitAsync` leaves is unstated.

R14 [Low] [risk] D5, README: two Windows behaviours unlisted (from memory): `DELETE` mode creates and deletes a journal per transaction, and a scanner holding it causes sharing violations that native SQLite retries (winRetryIoerr); mandatory byte-range locks make a `File.Copy` of an open database of 1 GiB or more fail at the lock bytes.

Round 1 fixes on these lenses: closed — F5, F6, F7, F9, F11, F22; partly — F1 (R1, R8, R9), F2 (R5, R6, R12), F3 (R7), F8 (R2, R10), F17 (R4, R7).
Not checked: nothing run on Windows or macOS; fsync failure semantics; NFS/SMB; balance_nonroot cell distribution and WAL checksum arithmetic against the source; SQLite documents quoted from memory.
