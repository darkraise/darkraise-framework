# Guides

`CLAUDE.md` in the root loads at the start of every session, so it holds only what every session needs. Everything else is in
a guide: the `CLAUDE.md` of a folder, or a page here for a kind of work that has no folder. The root's map names each guide
with when to read it.

## Where a new text goes

- What one folder needs goes into the `CLAUDE.md` of that folder, what one kind of work needs into a page here, and only what
  binds every session into the root.
- A new guide gets its line in the root's map: its path in backticks, then when to read it.
- No guide states how many tests a suite has: the floors are in the workflows, the counts in each run's summary.
- `tools/tests/test_guides.py` holds all this in every push run: 25,000 bytes for what loads at the start, 20,000 for the
  `CLAUDE.md` of a folder. `tools/session-start.sh` says it at the start of a session. A limit is raised in that test, never
  gone round.

## Merge `master` into a branch that still has the big file

The small file always wins, and what the branch itself changed is carried over. On the Linux host `python` is `python3`.

1. Note both commits, then merge and take master's file, conflict or not:

   ```bash
   base=$(git merge-base HEAD master); head=$(git rev-parse HEAD)
   git merge --no-commit master
   git checkout master -- CLAUDE.md
   ```

2. `python tools/guides-carry.py $base $head` prints each line that the branch added to `CLAUDE.md` and that no guide has,
   with the guide its old section became, and each line it removed that a guide still has. Put each where it says, word for
   word, and run it again until it ends with exit 0. A whole new section about a folder of its own becomes the `CLAUDE.md`
   of that folder, with a line in the map. A branch that never changed `CLAUDE.md` has nothing to carry.
3. Read the lines it prints as held by their names alone: both sides changed them, and only their names and numbers are
   compared.
4. `python tools/tool-tests.py test_guides.py` is red when the big file came back. Then commit the merge.

The other way round, when the small file is the branch's own and `master` still has the big one: `git checkout $head --
CLAUDE.md` in step 1, and `python tools/guides-carry.py $base master` in step 2.

## Which old section went where

The sections of the file before 2026-12-26. `tools/guides-carry.py` reads this table.

| Old section | Now in |
|---|---|
| CLAUDE.md | `CLAUDE.md` |
| Build Commands | `docs/guides/commands.md` |
| CI | `docs/guides/ci.md`; what binds every session: `CLAUDE.md` |
| Git Workflow | `CLAUDE.md` |
| Standing Rules (owner decisions, not derivable from the code) | `CLAUDE.md`; the start gate's procedure: `docs/guides/ci.md` |
| Testing & Build Gotchas | `tests/CLAUDE.md`; what binds every session: `CLAUDE.md`; Remote's tests: `src/Darkraise/Remote/CLAUDE.md` |
| Win32UI Contracts (the recurring bug classes) | `src/Darkraise.Win32UI/CLAUDE.md` |
| Key Design Principles | `CLAUDE.md`; the image engine (1a): `src/Darkraise/Imaging/CLAUDE.md` |
| Engineering Principles | `src/Darkraise/CLAUDE.md`; in short: `CLAUDE.md` |
| Core Tenets | `src/Darkraise/CLAUDE.md` |
| Error Handling & Results | `src/Darkraise/CLAUDE.md` |
| API Design | `src/Darkraise/CLAUDE.md` |
| Interface & Type Design | `src/Darkraise/CLAUDE.md` |
| Async Conventions | `src/Darkraise/CLAUDE.md` |
| Module Registration | `src/Darkraise/CLAUDE.md` |
| WPF Conventions | `src/Darkraise.WpfEx/CLAUDE.md` |
| Project Configuration | `src/Darkraise/CLAUDE.md` |
| Project Architecture | `CLAUDE.md` |
| Core Library (`Darkraise`) | `src/Darkraise/CLAUDE.md`; a big module: the `CLAUDE.md` of its folder (`Data`, `Remote`, `Imaging`, `Git`, `Jobs`, `Text`) |
| Win32UI Framework (`Darkraise.Win32UI`) | `src/Darkraise.Win32UI/CLAUDE.md` |
| Testing Framework (`Darkraise.Testing`, `Darkraise.Testing.Generators`, `Darkraise.Testing.Platform`) | `src/Darkraise.Testing/CLAUDE.md` |
| External Dependency Projects | `docs/guides/projects.md`; WpfEx: `src/Darkraise.WpfEx/CLAUDE.md` |
| Tests & Samples | `docs/guides/projects.md` |
| Common Patterns | `docs/guides/samples.md` |
| Dependency Injection | `docs/guides/samples.md` |
| WPF Application | `src/Darkraise.WpfEx/CLAUDE.md` |
| Business Actions | `docs/guides/samples.md` |
| BoundedContext Registration | `docs/guides/samples.md` |
| CQRS | `docs/guides/samples.md` |
| REST HTTP Client | `docs/guides/samples.md` |
| Mailing | `docs/guides/samples.md` |
| Background Jobs | `src/Darkraise/Jobs/CLAUDE.md` |
| Job cancellation | `src/Darkraise/Jobs/CLAUDE.md` |
| Job timeouts and retries | `src/Darkraise/Jobs/CLAUDE.md` |
| HTML Parsing + XPath | `docs/guides/samples.md` |
| Telegram Bot | `docs/guides/samples.md` |
| Application Settings | `docs/guides/samples.md` |
| Git Utilities | `src/Darkraise/Git/CLAUDE.md` |
| Proxy Service | `docs/guides/samples.md` |
| Dialogs (WpfEx) | `src/Darkraise.WpfEx/CLAUDE.md` |
| Icons (WpfEx) | `src/Darkraise.WpfEx/CLAUDE.md` |
| Animation (WpfEx) | `src/Darkraise.WpfEx/CLAUDE.md` |
| Theming (WpfEx) | `src/Darkraise.WpfEx/CLAUDE.md` |
| Namespace Conventions | `src/Darkraise/CLAUDE.md`; WpfEx: `src/Darkraise.WpfEx/CLAUDE.md`; Win32UI: `src/Darkraise.Win32UI/CLAUDE.md` |
