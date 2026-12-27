tests/CLAUDE.md
# Tests

What a test here may do, how the suites run and which traits they carry. The rules that bind every session are in the root
`CLAUDE.md` under "Testing & Build Gotchas": no real window, trust the test run, one framework per project. The rules of the
Remote module's tests are in `src/Darkraise/Remote/CLAUDE.md`, the commands in `docs/guides/commands.md`. On the Windows dev
host `tools/test.sh` never runs: the built test program runs instead, through `tools/dq/dq`.

## The only tests that create a window

The rule itself, that tests never create a real popup or window HWND, is in the root. These are its exceptions:

@@ 114-116

## Running and writing tests

@@ 117,119-120
- The size of a suite stands in the summary of each CI run, and no guide repeats it. The tests run on four hosts (core on xUnit, in the four `test` shards of the push run, which leave out the Timing, Corpus, Database and ServingMemory tests; `darkraise-core-tests`, there without its Timing, Webview and RemoteServer tests; Win32UI; the editor in 11 shards); the data behaviour suite has one count against PostgreSQL 14 and 18, one against MySQL 8.4 and 9.7, one against one SQL Server version and one against the Windows dispatch's set (one PostgreSQL server, MySQL 8.4 and SQL Server Express), and the same counts in the NativeAOT app `darkraise-data-tests`, built with that provider alone; a server-less check that needs the PostgreSQL provider is left out where only other providers' servers are announced; run `--project all` in the background with a timeout, and a namespace filter while iterating.
@@ 123-124,127
