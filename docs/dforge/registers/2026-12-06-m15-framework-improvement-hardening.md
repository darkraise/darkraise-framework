# M15 framework-improvement hardening — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-12-06-framework-improvement-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Budgets on three systems | Budgets on three systems | R55 | open | - |
| 2 | Untrusted input review | Untrusted input review | R56 | open | includes docs/dforge/registers/2026-12-09-m2-merge-review.md row 23 (gate 7 for the EPUB reader, HTML parser and SMTP reply reader), moved from M2 by owner 2026-12-12 ("continue" on Claude's recommendation at the M2 close) |
| 3 | Documentation | Documentation | R57 | open | includes docs/dforge/registers/2026-12-09-m2-merge-review.md row 24 and docs/dforge/registers/2026-12-06-jobs-reliability.md row 16 (Jobs as a CS1591 folder for JobStorageCorruptedException), moved from M2 by owner 2026-12-12 ("continue" on Claude's recommendation at the M2 close) |
| 4 | UI suites in CI on three systems | UI suites in CI on three systems | R58 | open | - |
| 5 | Regression tests and rows in CI | Regression tests and rows in CI | R101 | open |includes docs/dforge/registers/2026-12-09-m2-merge-review.md row 47 and docs/dforge/registers/2026-12-13-verification-speed.md rows 11 and 13-15, moved at the M2 close 2026-12-30 |
| 6 | Defects found during M2 | - | - | open | not fixed and without an owner ruling; not checked again at the M2 close 2026-12-30. Jobs reliability rows 10 and 13; net, mailing and API rows 15 and 16; text and document rows 9, 10 and 12-14; game format rows 9-11 and 16-18; M2 merge review row 28. First: net row 15 (a release build loses a failed Telegram update without a trace) and jobs row 10 (a continuation of a finished parent waits for ever) |
