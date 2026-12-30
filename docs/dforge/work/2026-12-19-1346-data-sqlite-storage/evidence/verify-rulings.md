# Rulings on the code review of 80a190bee (judge-opus), 2026-12-22

**Ruling:** 58 of the 59 findings are confirmed and 1 is refuted. After merging duplicates that leaves 53: 0 Blocker, 5 High, 16 Medium and 32 Low. I add one new Medium defect, J1.

I re-ran the reviewers' scripts and my own against the Release assembly built from HEAD. Mine are `ro.fsx`, `live.fsx`, `live2.fsx` and `live3.fsx` in `/var/tmp/claude/claude-0/s/670638806248/scratchpad/judge`. The repository is unchanged, and I ran no test suite.

I applied the severity list literally. An acceptance line that is not met or not shown is Medium, even when the fix is a comment or a sentence.

## Ruling 1: P1-F4, D2 against A4

**D2 governs. A4 should change, not the code.**
- D2 marks the engine lost only on "A failure, a counter it did not write, or a WAL that changed". After a bare `File.Copy` none of these is true: the re-lock succeeds and the counter is the engine's own.
- The BCL cannot tell "I still held the lock" from "I have just taken it again". A4 as written therefore cannot be built within R1.
- It is not wanted either. A copy that nobody used to get in has harmed nothing, and D2's re-take closes the window again.

**Proposed A4 text:** "on Linux a `File.Copy` of the open file drops the locks; the engine takes them again at its next transaction, commit, spill or checkpoint, and when another process holds a lock then, or has written the file, journal or log meanwhile, that call and every later one fails".

Decision 1's sentence "the engine detects that at its next transaction and stops" needs the same correction. The owner approved both texts, so the owner must accept the change, and it goes in the Log. The two native-write copy tests already prove the new wording. The wording is only true once P1-F2, P1-F3 and J1 are fixed.

## Ruling 2: P4-F2, a second cursor on a changed tree

**Detect and refuse, per tree. Do not reposition now.**
- `WriteTransaction` keeps a change number per root page and one for the whole transaction.
- Every cursor insert and delete, and `DropTreeAsync`, moves its root's number. `RollbackToAsync` moves the transaction's number.
- A cursor records both numbers when it is positioned. `CurrentCell`, `Rowid`, `ReadRecordAsync`, `NextAsync`, `PreviousAsync` and `DeleteAsync` throw `InvalidOperationException` when either has moved. A new seek clears it. `DeleteAsync` checks before `ChangeAsync`, so the transaction stays usable.
- The number must be per root, not per transaction. Phase 5 will walk a table while it changes that table's indexes, and a balance never touches another tree's pages.
- Repositioning as `saveAllCursors` does means keeping each cursor's key and a "skip next" state, which has no caller today. Phase 5 can add it in the caller (remember the key, seek again), and the refusal shows every place that needs it.

## Part 1

- **P1-F1 confirmed [High, was Medium], merged with P2-F2:** Re-run: a missing `new.db` beside a leftover journal opens and becomes an 11,264-byte file. D5 says "hot only by SQLite's rule", and `hasHotJournal` deletes a journal beside a zero-page file. This is corruption from an ordinary open.
  - Fix: before the hot check at `SqliteEngine.cs:62`, treat a journal beside a zero-length database as cold. A writable open empties it; a read-only open ignores it.
  - Test: the `hot-spilled.db-journal` fixture beside a missing and beside an empty database opens with 0 pages, writable and read-only.
- **P1-F2 confirmed [High, was Medium]:** Re-run: `RollbackAsync` returned "no error", the file went from 40,960 to 36,864 bytes, and native then reports "database disk image is malformed". It is also wrong without a spill. In `live.fsx` the engine's rollback cut another process's live journal to 0 bytes; that process then died, leaving 392 rows of its uncommitted update beside 8 old ones, with `integrity_check` saying `ok`. With no rollback (`live3.fsx`) all 400 old rows came back.
  - Fix: run `CheckBeforeWriteAsync` at the start of `RollbackAsync` whenever the journal is active. If the engine is lost, abandon the journal, write nothing and end the transaction. Add rollback to D2's list.
  - Test: spill, drop the locks, another process commits, then roll back: the file is byte-identical and the engine refuses. Repeat without a spill and check that the other process's journal is untouched.
- **P1-F3 confirmed [Medium]:** Re-run: the log stays at 32,992 bytes, a second native process sees the row, all engine calls succeed, and the table is gone afterwards. It stays Medium because the code follows D2's own rule, and the other process must also die without a checkpoint.
  - Fix: `MatchesAsync` also looks past the last appended frame. If a frame there carries the current salts, scan on with the running checksum; a sound commit frame the engine did not write means lost. Frames the engine abandoned hold no commit frame.
  - Test: restart the log, append a foreign commit into the room left; the next transaction fails and nothing is overwritten.
- **P1-F4 confirmed [Medium]:** See ruling 1. Fix the two plan texts and add a Log line; no code change. Optionally add a test that a bare copy followed by a transaction leaves native locked out again.
- **P1-F5 confirmed [Medium, was Low]:** Re-run: "inner IOException: Read-only file system". D3 promises the fallback for "a file the process cannot write", and a read-only mount is an ordinary container setup.
  - Fix: let `DatabaseStorage.cs:257` also catch the read-only-filesystem `IOException` (EROFS, and `ERROR_WRITE_PROTECT` on Windows).
  - Test: `FaultFileSystem` refuses the writable open with that error; the lease is read-only.
- **P1-F6 confirmed [Medium, was Low]:** No test reaches `DatabaseStorage.cs:257-263` or the `_unwritable` join, so that half of A4's "behaves as D3 says" is not shown.
  - Fix: a `FaultFileSystem` switch that refuses writable opens with `UnauthorizedAccessException`.
  - Test: the open falls back to read-only, and a second writable open joins it read-only instead of being refused.
- **P1-F7 confirmed [Low]:** Re-run: a raw `IOException` leaves `Canonicalize`, because `DatabaseStorage.cs:56` is outside every try.
- **P1-F8 confirmed [Low]:** Re-run: an infinite timeout fails "after 0 ms". The over-49-days half is read from the code only.
- **P1-F9 confirmed [Low]:** `PathComparer` ignores case on every Windows and macOS volume. Not run here.
- **P1-F10 confirmed [Low]:** The access denial is retried before the fallback; the delays add up to 1,375 ms. Read, not run.
- **P1-F11 confirmed [Low], merged with P2-F4:** Re-run: "gate exclusive: True", and the next read is busy after 301 ms. Any fix must keep the exclusive state when the transaction has already spilled.
- **P1-F12 confirmed [Low]:** `TransactionGate` waits throw the "locked by another process" text.
- **P1-F13 confirmed [Low], merged with P3-F6:** No `.Concurrency` namespace exists. Correct A4's text in the same edit as P1-F4.
- **P1-F14 confirmed [Low]:** `FaultFileSystem.cs:492` drops every process lock at close, so the per-process case passes either way.

## Part 2

- **P2-F1 confirmed [High]:** Re-run: "database is TORN", journal cold afterwards; the TRUNCATE control gives "BEFORE". A journal whose super-journal was present and later deleted leaves the same tail.
  - Fix: in `RecoverAsync`, when the journal names a super-journal, truncate it to zero and sync, in PERSIST mode too.
  - Test: recover `super-journal-missing.db` in PERSIST, crash a shorter commit before its commit point, reopen: the state before it. Do the same for the super-journal-present fixture after removing the super-journal.
- **P2-F2 confirmed [High, was Medium]:** Duplicate of P1-F1.
- **P2-F3 confirmed [Medium]:** Re-run: the fuzz oracle says `Crash`, `ArgumentOutOfRangeException`. D11 wants every page number checked before use.
  - Fix: before playback, refuse as malformed a header page count larger than the file's pages, plus the records the journal can hold, plus one for the lock-byte page.
  - Test: the probe's two changed fields give `DatabaseProtocolException` and no database write; add the input as a seed.
- **P2-F4 confirmed [Low]:** Duplicate of P1-F11.
- **P2-F5 confirmed [Low]:** Re-run: a file with write version 3 was committed to; nothing reads `WriteVersion` as a check.

## Part 3

- **P3-F1 confirmed [Medium]:** Now shown by a run (`ro.fsx`): a native process added 360 rows and ran `wal_checkpoint(TRUNCATE)`. Native reads 400 rows on 52 pages; the read-only engine still reads 40 rows on 7 pages, with no error.
  - Fix: when the log holds no commit both before and after, call `ReloadAsync` at every read start. The change counter is not enough, because WAL commits need not move it.
  - Test: a read-only engine over an absent or empty log, a native commit and TRUNCATE checkpoint; the next read sees the rows and the new page count.
- **P3-F2 confirmed [Low]:** `catch (DatabaseException) { }` is looser than A5; the exact cases are asserted elsewhere.
- **P3-F3 confirmed [Low]:** The `IntegrityCheck.RunAsync` report is discarded.
- **P3-F4 confirmed [Low]:** `Assert.NotEmpty(expected)` cannot fail for the behaviour under test.
- **P3-F5 refuted:** The ignored `false` cannot occur. Under the exclusive state there is no reader mark (`EndRead` leaves the log before the gate), and at open there are no readers. `CheckpointAsync` then copies through `_committed`, `_appended == _committed`, and `TryEndRun` succeeds. An assertion there is optional.
- **P3-F6 confirmed [Low]:** Duplicate of P1-F13.

## Part 4

- **P4-F1 confirmed [High]:** Re-run: `Crash | System.ArgumentOutOfRangeException` with fragment byte 250. In the silent case native refuses and keeps rows 1 and 2, while the engine commits and native then reads `[(0,), (0,), (3,)]`.
  - Fix: in `Defragment`, refuse a cell that lies before the content start, and refuse when the resulting gap differs from `FreeSpace()` measured before it.
  - Test: both crafted leaves, and a duplicated cell pointer, give `DatabaseProtocolException` on insert and leave the file unchanged.
- **P4-F2 confirmed [Medium]:** Re-run: rows `[5; 20; 30]` instead of `[5; 10; 30]`, then "2nd reference to page 10". Fix: ruling 2. Tests: the stale-cursor script as a unit test (every use throws, a new seek works, a cursor on another tree stays valid), and a cursor held across `RollbackToAsync`.
- **P4-F3 confirmed [Medium, was Low]:** Re-run: page 4, a live root, was overwritten with freelist entries. The file was already malformed, but native leaves that tree alone, so the engine destroys readable data.
  - Fix: in `FreePages.FreeAsync`, treat the first trunk as 0 when the count is 0.
  - Test: count 0 with a stale trunk number, free a page: the named page is unchanged and the freed page is the new trunk.
- **P4-F4 confirmed [Medium, was Low]:** A2 names the lock-byte page "in `TRUNCATE`, `PERSIST`, `DELETE` and `WAL` modes"; the reference test uses the default options only, and no WAL test moves the lock offset.
  - Fix: make the 1 GiB test cover all four modes, or keep one large run and add moved-offset tests for the others, with a Log line.
  - Test: a WAL commit and checkpoint across the moved lock-byte page, which covers the `+ 1` at `PageStore.cs:176`.
- **P4-F5 confirmed [Medium, was Low]:** A2 names `BINARY` indexes; the only BINARY column checked by the reference is the integer `n DESC`. Fix and test: add a BINARY text index to `ReferenceRoundTripTests.Model`, with mixed case, prefixes and non-ASCII names.
- **P4-F6 confirmed [Low]:** No BTree, Pager, Wal or Faults test writes a reserved-bytes file.
- **P4-F7 confirmed [Medium, was Low], merged with P5-F15 and P6-F5:** A7 says "each file adapted from SQLite carries the origin header". `TreePages.cs` cites `clearTable and freePage`, and `RollbackJournal.cs` cites `hasHotJournal` and `readSuperJournal`; neither has one.
  - Fix: add the three-line header to both.
  - Test: a guard that a Sqlite file citing a SQLite `.c` file opens with an Origin header.
- **P4-F8 confirmed [Low]:** The flip sweep opens images read-only. P4-F1's tests close most of it.

## Part 5

- **P5-F1 confirmed [High]:** Re-run: with a 1 GiB heap limit the process died with exit code 139 on a 103 KB file, and the oracle reports `Overcap`, `OutOfMemoryException`.
  - Fix: check the `sqlite_schema` tree first and collect names and roots from the records it reads, so each overflow chain is read once.
  - Test: `oom.db` and `oom2.db` as fuzz seeds and as a `Malformed` test with an allocation bound.
- **P5-F2 confirmed [Medium]:** Re-run: the engine says sound; native reports "2nd reference to page 1". Fix: after the loop in `CheckOverflowAsync`, report a problem when the last page's next pointer is not 0. Test: `tail.db`.
- **P5-F3 confirmed [Medium]:** Re-run: native says `ok`, the engine says "out of order"; native also gives `'a\0c' = 'a\0b' COLLATE NOCASE` as true. Fix: stop the NOCASE byte comparison where both bytes are NUL, then compare lengths. Test: that index read, sought and written, checked by the reference.
- **P5-F4 confirmed [Medium]:** Re-run: an already-cancelled token still gives `sound=true`. Gate 7 asks for the check in each loop. Fix: `ThrowIfCancellationRequested` per page and per row in the check's loops, and per page in `Payload.ReadAsync`. Test: a cached file with a cancelled token throws `OperationCanceledException`.
- **P5-F5 confirmed [Medium]:** Both ledgers are 0 bytes. This is outstanding evidence, not a code defect. Run the nightly on the branch after P2-F3, P4-F1 and P5-F1 are fixed, because each one fails its target; gate 4 is the check.
- **P5-F6 confirmed [Low]:** Re-run: `sound=true` with `unchecked=["i"]`.
- **P5-F7 confirmed [Low]:** Re-run: the engine says sound; native says "Rowid -9223372036854775808 out of order".
- **P5-F8 confirmed [Low]:** `checked((int)store.PageCount + 1)` throws `OverflowException`. Read, not run.
- **P5-F9 confirmed [Low]:** Re-run: the extra problem "page 0 is past the end of the file".
- **P5-F10 confirmed [Low]:** The reference's runs overwrite the engine's file before the only assertion.
- **P5-F11 confirmed [Low]:** The assertions hold whether playback stops or skips.
- **P5-F12 confirmed [Low]:** Neither target opens the engine read-only.
- **P5-F13 confirmed [Low]:** `WalHeader.First` draws random salts, so selector 7 does not replay byte for byte.
- **P5-F14 confirmed [Low]:** `RecordComparer` appears in tests only as a helper.
- **P5-F15 confirmed [Medium, was Low]:** Duplicate of P4-F7.
- **P5-F16 confirmed [Low]:** `PageWriter.cs:86` reports a full database as malformed.

## Part 6

- **P6-F1 confirmed [Low]:** `publish.yml:91` excludes only `Category=Timing`.
- **P6-F2 confirmed [Low]:** The inner message carries the path, as P1-F5's run shows. Correct the README sentence; D13 wants the inner exception kept.
- **P6-F3 confirmed [Medium, was Low]:** A7 requires the README to state "D1-D9's guarantees and limits". The section says nothing about cancellation (D5) or the cache growing past its bound when readers outlast the timeout (D8).
  - Fix: one sentence for each, plus the UTF-16 lone-surrogate note.
  - Test: none suits prose; A7 is read in Verify.
- **P6-F4 confirmed [Low]:** `UnixCreateMode` is set off Windows only.
- **P6-F5 confirmed [Medium, was Low]:** Duplicate of P4-F7.
- **P6-F6 confirmed [Low]:** The matrix accepts `OutcomeUnknown` from any call, but `FailureTests` and `LogFailureTests` pin it to the commit point.
- **P6-F7 confirmed [Low]:** Nothing asserts that a workload took its named path.
- **P6-F8 confirmed [Low]:** `git check-attr` gives `unspecified` for the journal and log fixtures.
- **P6-F9 confirmed [Low]:** `CLAUDE.md:110` contradicts line 56.
- **P6-F10 confirmed [Low]:** `fetch` trusts the marker and never hashes the executable.

## New defect

```
J1 [Medium] src/Darkraise/Data/Drivers/Sqlite/Pager/JournalPageWriter.cs:99: a page's first change writes to the rollback journal with no lock check — on Linux, after an in-process copy dropped the locks, the engine writes its records into another process's live journal, which is the same file because the engine keeps it. If that process then dies, its journal no longer rolls back and its half-written transaction stays; the engine reports the loss only at its commit — evidence: `_records.Add((number, await journal.AppendAsync(number, content, cancellationToken).ConfigureAwait(false)));` (BeginAsync at line 90 is the same). live2.fsx: "engine GetWritablePageAsync(3): no error", then after the native process dies `[('a', 12), ('b', 388)] [('ok',)]`; without that call (live3.fsx) `[('a', 400)]`.
```

- Fix: take the locks again before the journal's first header and before each appended record, and mark the engine lost when that fails. This happens once per journaled page. Add it to D2's list; re-run `SpeedTests` afterwards, because the inserts pass D14's bar narrowly.
- Test: drop the locks, let another process hold them, change a second page: the call fails and the journal's bytes are unchanged.

## Not checked

I did not run anything on Windows or macOS, a 1 GiB file, the 1 TiB case of P5-F8, or a fuzz campaign.

## Counts

| | Blocker | High | Medium | Low |
|---|---|---|---|---|
| Confirmed, after merging | 0 | 5 | 16 | 32 |
| With J1 | 0 | 5 | 17 | 32 |

- **High:** P1-F1, P1-F2, P2-F1, P4-F1, P5-F1.
- **Refuted:** P3-F5.
