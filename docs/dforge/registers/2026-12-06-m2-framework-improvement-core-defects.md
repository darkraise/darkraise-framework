# M2 framework-improvement core-defects — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-12-06-framework-improvement-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Jobs reliability | docs/dforge/specs/2026-12-06-jobs-reliability-design.md | R64 | done | docs/dforge/registers/2026-12-06-jobs-reliability.md rows 1-6 done; D2, D3 and D4 stay open for the EF store until M14 (owner decision 2026-12-06): that register's row 8; merged into local master 2026-12-09 (98775d492) |
| 2 | Settings, DI and utility defects | docs/dforge/specs/2026-12-07-settings-di-utility-defects-design.md | R65 | done | docs/dforge/registers/2026-12-07-settings-di-utility-defects.md rows 1-6 and 8 done; merged into local master 2026-12-10 (3066c991a) |
| 3 | Text and document defects | docs/dforge/specs/2026-12-07-text-document-defects-design.md | R66 | done | docs/dforge/registers/2026-12-07-text-document-defects.md rows 1-8, 11 and 15 done; merged into local master 2026-12-10 (3066c991a) |
| 4 | Net, mailing and API defects | docs/dforge/specs/2026-12-07-net-mailing-api-defects-design.md | R67 | done | docs/dforge/registers/2026-12-07-net-mailing-api-defects.md rows 1-14 done; merged into local master 2026-12-10 (3066c991a) |
| 5 | Game format and project defects | docs/dforge/specs/2026-12-08-game-format-project-defects-design.md | R68, R69 | done | docs/dforge/registers/2026-12-08-game-format-project-defects.md rows 1-8, 12 and 14 done; merged into local master 2026-12-10 (3066c991a) |
| 6 | M2 merge-review fixes | docs/dforge/specs/2026-12-12-m2-merge-review-fixes-design.md | R64, R65, R66, R67, R68 | done | docs/dforge/registers/2026-12-09-m2-merge-review.md rows 1-22, each fixed with a regression test that failed before its fix or ruled; added by owner 2026-12-12 ("continue" on Claude's recommendation at the M2 close) |
| 7 | M2 merge-review residuals | docs/dforge/specs/2026-12-12-m2-review-residuals-design.md | R64, R66 | done | docs/dforge/registers/2026-12-09-m2-merge-review.md rows 31, 35, 36, 41, 42 and 43; the other open rows ruled by the owner 2026-12-12 (accepted on Claude's rulings) |
| 8 | Verification speed (speed programme epic 1) | docs/dforge/specs/2026-12-13-verification-speed-design.md | - | done | merged into master; its rows 11 and 13-15 moved to M15 row 5; process work, not an M2 exit criterion; placed here because M1 is closed (start gate R1 judges only specs a roadmap register names); speed programme register /root/repositories/darkraise-ai-plugins/docs/dforge/registers/2026-12-13-speed-programme.md row 1 |

## Closing audit, 2026-12-30, closed 2026-12-31

The exit criterion holds: every core defect the framework audit confirmed (D1 to D6, D8 to D27, D29 to D31) has a
regression test that fails without its fix, and D42 was removed by the owner's ruling. D7 and D28 belong to M14.

- **On the code of `master`:** the 450 acceptance tests of the seven M2 plans ran on Linux: none failed, 3 were skipped,
  among them one that only Windows can run.
- **Each defect put back:** in a scratch copy each of the 29 was written into today's code again, all in one build. At
  least one test of each failed. D23 was put back for `PingWatcher.Dispose` only, not for the proxy fetch.
- **Found later and not fixed:** defects next to the audited ones, found during M2, are M15 row 6.
- **Gates:** 1, 2, 3 and 11 are green. 12 is green by a ruling: the native constants rose from 766 to 767 (`681600538a`,
  the UI Automation provider root), and the owner accepted it on 2026-12-31 ("yes for all"). 14 is red: the last finished
  nightly failed, on imaging, fuzzing and macOS parts; the owner let the milestone close all the same, in the same answer. Gates 5, 15 and 16 were green in push run 52748724064, whose code differs from today's by the publish
  workflow, the line painter and the download retry.
