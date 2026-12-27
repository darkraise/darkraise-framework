# Verification: Remote part 2: the cryptography kernels

**Plan:** docs/dforge/work/2026-12-22-1920-remote-kernels/plan.md · **Branch:** feat/remote-kernels · **Head:** b24fee9cf, pushed · **Date:** 2026-12-23

The asked item is built and proved on this Windows host and, by the push run, on Linux, under the JIT and natively on both. arm64 and
macOS wait for a dispatch. Gate 14 is red, for a reason on `master` that this branch does not touch.

## Choices made for the owner

- The owner did not read this plan before it was built (the plan's `Approved` line says on what instruction it went ahead).
- Kernels of parts 4, 8 and 9 were built here (bcrypt-pbkdf, BLAKE2b, Argon2, the finite-field groups): plan, D2.
- On Windows the ephemeral ML-KEM key stays the platform's `MLKem`, whose native key a later garbage collection frees. The managed kernel
  would clear it at once, but breaks the module's rule "the BCL first". **Open for the owner.**

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 3 | The cryptography .NET 10 lacks | done and checked on win-x64 | 251 tests of `Darkraise.Tests.Remote.Cryptography`: JIT Release 251 passed in each of ten runs, 1.8 s; Debug 248 passed, 3 skipped (allocation tests need optimized code); native default build and `x86-64-v3` 251 passed in each of three runs |

| Acceptance | Result | Evidence |
|---|---|---|
| A1 specification vectors | holds | in the 251 tests; three of OpenBSD's 11 usable bcrypt vectors stay in the suite, the other eight were run once with the same sources |
| A2 Wycheproof | holds | all cases of the four sets; an all-zero X25519 result, `S` not below the order and an unreduced `ek` are refused |
| A3 the platform agrees | holds on Windows | `ChaCha20Poly1305`, `MLKem` in both directions, `SHA3_*` and `Shake*`; where a system lacks one the test skips |
| A4 OpenSSH agrees on Ed25519 | holds | `Ed25519OpenSshTests` against `ssh-keygen` 10.6p2 |
| A5 constant time | holds on x64 | source read line by line by four reviewers; emitted code of every constant-time path read under the JIT (four instruction sets, every tier) and in both native builds: no jump, address, division or shift count depends on a secret. The checker found all 17 leaks planted for it |
| A6 cost and allocation | holds | at most 1.06 times the spike's cost in the same process (the limit is 1.10), most kernels 0.7 to 0.9; 0 bytes allocated over 100 packets sealed and opened. Ed25519 signing under the JIT is an estimate (1.01), because these runs were kept on the efficiency cores |
| A7 native checks | holds | `darkraise-aot` 242 of 242 in both native builds; `SimdGuardTests`, `ModuleGuardTests` and their acceptance copies pass |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor origin/master HEAD` | pass (`origin/master` is `94977d8fe`) | 0.1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff --strip-trailing-cr - tools/gates/src-projects.txt` | pass | 0.1 s |
| 3 Conformance pending | `GATES_BASE=origin/master python tools/gates/conformance_pending.py` | pass | 0.2 s |
| 7 Untrusted input | the reviewers | nothing to name: no parser; every kernel checks its spans' lengths | - |
| 8 Documentation | the integrating agent | no public type; `src/Darkraise/Remote/README.md` says what the module holds | - |
| 12 Ratchet held | `GATES_BASE=origin/master python tools/gates/ratchet_held.py` | pass | 0.5 s |
| 14 Last sweep green | `python tools/gates/sweep_green.py` | **fail** (at base: yes): nightly 51017440678 of `master` failed in `Framework tests (osx-arm64)` and in the `pnm-decode` fuzz campaign; the nightly before it passed on the same commit | 2.5 s |
| 19 Remote review | the reviewers | pass: the lines are named in the workflow's reviews; tags are compared with `FixedTimeEquals` before anything is decrypted; keys are cleared and, where kept longer than a call, pinned; Blowfish and the later part of Argon2id read memory by secret values, by definition, and the README says so | - |
| 5, 15, 16 Push run, core suite, tool tests | `tools/ci-wait.sh --event push` | pass: run 51130673929 of `b24fee9cf`, 23 jobs green. `tools` and `data-selection` were cancelled at their own limits of 12 minutes in the first attempt and passed in the second, in 504 s and 694 s | the longest gated job 694 s, `serving-memory` 1302 s |

Guard and acceptance tests on this host, Release: 489 passed in `Darkraise.Tests` (the Aot, Remote, portability and architecture
classes), 381 passed and 3 skipped by design in `Darkraise.Acceptance.Tests`. The whole core suite is the push run's.

## Review

Four reviewers, one a group, read sources and tests; none of them compiled. 31 findings, 5 Medium and 26 Low, no Blocker or High; none was
refused, and all are fixed (`2e7d294b3`). 77 faults planted in copies of the sources are all caught by the tests.

**Not shown:**

- arm64 and macOS, until a dispatch runs them. `Poly1305.Multiply` has a branch of its own for arm64.
- BLAKE2b and Argon2 have no platform or OpenSSH twin; their second proof is the pinned answers of other implementations.
- Secrets left in registers and spill slots cannot be cleared from C#.
- One overflow check of the modular exponentiation has no test: it would need two buffers of 512 MiB.

## Not in scope, noticed

- `portable / data-selection` takes 694 s of its 720 s, so a slow runner cancels it, as it did here.
- `master`'s nightly is red (gate 14), so no branch passes the merge gates until one succeeds.
- `origin/feat/webview-scripting` pins 232 native checks. Whoever merges second sets the sum of both sides, 248.
