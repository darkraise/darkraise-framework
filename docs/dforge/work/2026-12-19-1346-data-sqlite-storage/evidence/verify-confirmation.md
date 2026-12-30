# Confirmation of the review's fixes (judge-opus), 2026-12-22

The judge read `git diff 80a190bee..7ff829f6c` against `verify-rulings.md`, ran HEAD's tests against the library of 80a190bee (43 of 607 cases fail) and of HEAD (all pass), and 142,431 mutated databases, journals and logs (documented exceptions only).

- **Fixed:** P1-F2, P1-F5, P1-F6, P2-F3, P3-F1, P4-F1 to P4-F5, P4-F7, P5-F1 to P5-F4, P6-F3, J1, and the Low P4-F8, P5-F9 and P6-F2's sentence.
- **Partly fixed:** P1-F1 (C1), P1-F3 (C3, C4), P2-F1 (C2).

| # | Severity | Defect | Fix | Test |
|---|---|---|---|---|
| C1 | Medium | A read-only engine that ignored a hot journal beside a database without pages fails at its first read | The check at a transaction's start ignores it too while the file is empty | `JournalFixtureTests.A_read_only_open_of_a_database_without_pages_ignores_a_hot_journal`, `…finds_a_hot_journal_once_the_database_has_pages` |
| C2 | High | In PERSIST mode a cold journal another process left keeps a super-journal's name at its end; a crash in the engine's next commit then skips the playback (9 of 45 crash points torn) | A transaction truncates a journal that ends with such a name before its first header | `JournalFixtureTests.A_cold_journal_s_super_journal_does_not_outlive_it_in_persist_mode` |
| C3 | Low | Spilled frames of a transaction that ended with its process are read again at every transaction's start (245 MiB: about 200 ms) | A writable open cuts the log to its last commit | `LogRecoveryTests.Frames_without_a_commit_are_cut_from_the_log_at_open`, `An_open_that_cannot_cut_…` |
| C4 | Low | A foreign commit that starts with the frame of a transaction this engine rolled back is overwritten | A rollback forgets its frames for D2's check, reads them through for a foreign commit, and cuts them from the log | `ForeignCommitTests.A_commit_that_starts_with_the_engine_s_own_frames_is_found_and_kept`, `A_rollback_that_cannot_cut_…` |
| C5 | Low | D2 and D3 lack what the fixes changed | Both texts corrected | – |

After the fixes the judge's own reproductions report: C1 opened and read, C2 0 of 47 crash points torn with the journal of a really killed native process, C3 0.1 to 2.6 ms, C4 refused as changed by another process. Eleven mutants of the new code, each caught by a test, with an unmutated control that passes; one of them takes the read-only file system out of `SqliteFileSystem.IsUnwritable`, whose test had never been seen to fail.
