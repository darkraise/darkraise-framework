# Local times after (2026-12-25, `tools/remote-check.sh`)

Five runs, each after one file of the module was touched, on the same PC while other sessions were building too. Wall time of the whole
command, with its wait for the other builds:

| Run | Whole command | Compiled after | Check without the wait | Result |
|---|---|---|---|---|
| 1 | 37.7 s | 26 s | 36 s | 4802 passed, 0 failed, 74 skipped |
| 2 | 38.6 s | 26 s | 37 s | 4802 passed, 0 failed, 74 skipped |
| 3 | 38.6 s | 26 s | 35 s | 4802 passed, 0 failed, 74 skipped |
| 4 | 37.1 s | 25 s | 35 s | 4802 passed, 0 failed, 74 skipped |
| 5 | 38.4 s | 25 s | 37 s | 4802 passed, 0 failed, 74 skipped |

Before (`before-local.md`): 58 s in the median for the one small project (13 s wait, 31 s build, 14 s tests); 244 s for the build of all test projects.

| What was changed | Before | After |
|---|---|---|
| wait of `dq` for a quiet compiler | 12 s at least | none, or 1 s when a compiler is there and idle |
| compile and analyzers | 53 s in one build (measured today) | two passes side by side; the tests start after the first, at 25 to 26 s |
| the analyzer pass, alone on the eight processors | 35 s | 22 s with a stub in place of the generated test registry |
| the compiler with the runtime's tiered profile off | 22.1 s | 17.9 s (alone on the eight processors) |
| `SftpServerProcessTests`, the longest chain of the module | 7.3 to 8.7 s one after the other | its two tests side by side |

What the analyzer pass finds was tried with planted faults in the module and in a test: CS1591, CA1304, CA1311, CA1822, IL2026 and IL2057 were
all reported. A pass that compiles only the reference assembly takes 13 s and finds none of them, so it is not used.

The slowest tests left are programs that run (`sftp-server`, `ssh`, `ssh-keygen`), not waits. No test was dropped.

Both programs list the same 4,876 tests of the module: `--list` of the small one and `--list-tests json` of `darkraise-core-tests`, built from
the same sources, differ in no id. 4,802 of them pass here and 74 skip, for want of an SSH server or because Windows lacks what they test.
The run leaves out `Category=Timing`, which no test of the module has today.
