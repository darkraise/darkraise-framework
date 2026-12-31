# Verification: Remote part 12, the review and hardening of `src/Darkraise/Net`

**Plan:** docs/dforge/work/2026-12-26-0713-remote-net/plan.md · **Branch:** feat/remote-net · **Head:** 24d7a83 · **Date:** 2026-12-27
**Took:** 25 hours · 14 sessions · the longest wait was for the PC's build queue, which the checks and other sessions share

The part is built and all four asked items are done and checked. On 24d7a83 GitHub's push run, the rest of the suite and the scene budgets are green. The run took three choices for you, below. A nightly of this branch is yours to start (item 16); no asked item waits for it.

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | H24 for every request that is not safe | Shall a PATCH, and a GET marked as not safe to repeat, also stay unsent after a 300 to 303, though the table names a POST alone? H24's own reason, "the server says that it has dealt with the request", covers them, and an order can go out twice | a POST alone | asked 46, H24, phase 5, `RedirectHandler.cs`, `RetryPolicy.cs`, `RestRequest.cs`, `docs/guides/samples.md`, `CHANGELOG.md` | set the mark in `RedirectHandler.MoveTo` only where the method becomes GET, with its tests and texts |
| 2 | Small changes stay and are named | Shall nine small changes without a row of the table stay? A redirect that leads nowhere is the response; no telemetry event for a redirect; URLs in the log are escaped; an exception of `ShouldRetry` ends the call; a `Retry-After` above 2,147,483,647 s waits `MaxDelay`; the first failed JSON-RPC send throws `IOException` around its failure; `Dispose` cuts a message under way; `IPinger` and `IProxyProvider` of the caller's may run off its context; a `HopInfo` made by hand has no status. Each follows from an approved rule | taking them back | asked 46, `CHANGELOG.md` | say which one goes; each is a small change of its own |
| 3 | Four effects of mends stay and are named | Shall four more stay? A trace with `ContinuousMode = false` runs, and refuses a new start, until its reverse lookups have ended; a private IPv6 address with a zone is private; an answer may overtake notifications five seconds after the other side has gone; replies to bad messages wait in memory without a bound while the other side does not read. Each follows from R1, X4 or J3 | taking them back | asked 46, R1, X4, J3, `RouteTracer.cs`, `RouteTracingOptions.cs`, `ProxyModel.cs`, `JsonRpcConnection.cs`, `CHANGELOG.md` | as for choice 2; a bound on the replies is item 10 |

**Approved steps:** 1, the push: 4 of 5, the last on 24d7a83, never with force. 2, `ci-wait.sh --event push`: on push 4's run in Verify; it cancelled nothing. 3, the rest of the suite: 1 of 2, on 24d7a83. 4 and 5, the campaigns `net-sse` and `net-jsonrpc`: 1 of 2 each, on 9120f59. 6, the scene budgets: 1 of 2, on 24d7a83. 7, the checkout for checks: removed, 1 of 1.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 21 | "Network polishment": a review of the existing `src/Darkraise/Net` (R28), hardening its HTTP, SSE and JSON-RPC clients | done and checked | the 65 rules of `contract.md`; `tools/net-check.sh`: 1,084 passed, 0 failed; `planted.py`: 51 of 51 faults found; push run 52035498952: the same tests under the JIT and natively on Linux, `Framework outcomes agree by test ID` green; both fuzz targets a clean hour (runs 52026378459 and 52026383433, 3,661 s each, no finding), and their stores replay clean |
| 44 | Every flow and use case tested, its good way and each way it can fail, against real servers where that can be, and the plan says what stays unproved | done and checked | `work_check.py --phase 12`: all 107 flows and 24 gaps have their tests; 26 more clauses broken, those the reviewers chose among them, 26 found (`evidence/verify_clauses.py`); none of this part's tests was skipped in push 4 (`evidence/verify-skipped.txt`) or here. Unproved: below |
| 45 | An auto run in fresh sessions, phase by phase; a phase's check a minute at most; nobody waits more than 30 minutes for CI | done and checked | twelve phases, each committed; by the Log their checks took 12 to 25 s, phase 1's 13 to 19 s once the libraries were built; four pushes; push 4's run took 8.1 minutes; no limit of a job or step was raised (`git diff 9d3f56c -- .github`) |
| 46 | A change of behaviour that a caller can notice is worth it, stands in the changelog and has its own decision; what ask 21 does not need is left out | done and checked | the review held the whole diff against the table: every row has its changelog line, and what had no row is named there now and is choices 1 to 3 above. The public API grew by `RestClientOptions.UseCookies` alone |

**What stays unproved** (D7): other people's servers and MCP clients; an upgrade from `http` to `https` on ports 80 and 443; HTTP/2; proxies that need a password, and `https` through a proxy; a real route, ICMP without rights on Linux, and live proxy sites; the crawler and the Telegram client against their real sides. No test measures the cost of the list of running replies either (F301).

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| Scripts 2, 3 and 12 | `bash -c 'git ls-files "src/*.csproj" \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` (`evidence/verify-scripts.txt`) | pass | 2 s of 10 s |
| Quick check | `tools/net-check.sh` (on the source of 407bf1c; later commits hold documents alone) | pass (1084 tests, 0 fail) | 41 s of 60 s |
| Quick check of the Remote module | `tools/remote-check.sh` (`evidence/verify-remote-check.txt`; 168 more need a server or a Windows runner and are skipped here) | pass (6678 tests, 0 fail) | 37 s of 60 s |
| Tables | `python docs/dforge/work/2026-12-26-0713-remote-net/evidence/work_check.py --phase 12` | pass | 1 s of 10 s |
| Planted faults | `python docs/dforge/work/2026-12-26-0713-remote-net/evidence/planted.py` (`evidence/verify-planted-2.txt`; it stood in the queue behind the whole check; alone, on d057f07, it took 195 s) | pass | 1138 s of 600 s |
| Start gate | `python tools/gates/start_gate.py` (`evidence/verify-start-gate.txt`: the Data and Imaging guides, "not confirmed finished", which this branch does not touch) | fail (also at base: yes) | 2 s of 10 s |
| Before a push | `bash -c 'cd ../darkraise-framework-remote-checks && bash docs/dforge/work/2026-12-26-0713-remote-net/evidence/before_push.sh'` (on 407bf1c, `evidence/behind-407bf1c.txt`; 3 of them skipped) | pass (38782 tests, 0 fail) | 951 s of 1200 s |
| Push run | `tools/ci-wait.sh --event push '@{u}'` | pass (run 52035498952 on 24d7a83) | 486 s of 1800 s |
| Rest of the suite | `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` (see the note below; `evidence/verify-rest.txt`) | pass (run 52035511958 on 24d7a83) | 985 s of 1800 s |
| Scene budgets (13) | `python tools/gates/scene_budgets.py` (see the note below; `evidence/verify-scenes.txt`) | pass (run 52035513133 on 24d7a83) | 504 s of 720 s |
| Untrusted input and Documentation (7, 8) | the review below, from 9d3f56c: `SseReader.cs` 84, 136, 65 and `JsonRpcMessageReader.cs` 72, 129, 177; no new public type | pass | - |
| On CI | gates 5, 15 and 16 by run 52035498952, gate 20 by run 52035511958, both on 24d7a83 | pass (runs 52035498952 and 52035511958 on 24d7a83) | - |

**How two gates were read.** I started both dispatches in the same second. `ci-dispatch.sh` cannot tell two runs of one commit apart, so both commands ended with exit 2, though both runs had begun. I read each run with what the script does next: `tools/ci-wait.sh --run <id>` and the search for the named steps. The results are those, not the commands' own exit codes.

**Open, as the plan says:** gate 1, because `master` is 77 commits ahead of this branch; gate 4 for every target but the two new ones, and gates 6, 10 and 14, which need the nightly (item 16).

## UI

No control, page or view changes, so there is nothing to look at.

## Review

**Reviewed:** 407bf1c by dforge:judge-opus-xhigh (five, by area) and dforge:judge-opus; 48 confirmed, 1 refuted
**Confirmed and not fixed:** none
**Not confirmed by the review:** what only a run on Linux shows, the mend of push 3's red test among it: push 4 shows it green

`evidence/review.md` has every finding. The first review had 46: 44 confirmed (21 Medium, 23 Low), all mended; F108 refuted; F411 older than this work. The judge on the mends found F601 (Medium, mended in 407bf1c), F602 and F603 (Low); on that mend F701 (Low). No test was loosened, no gate changed.

**Low, listed and not fixed:**

- F602, `src/Darkraise/Net/Http/Internal/RedirectHandler.cs:133`: an authenticator or a middleware fetches with a `RestClient` of its own by GET, a 302 sends that to a host that is down, and the exception comes out: the outer POST is not sent again, though it never left. It errs to the safe side.

## Not in scope, noticed

- F411, `src/Darkraise/Net/Routing/RouteTracer.cs`, `StopAsync`: beside a `Dispose` it can throw `ObjectDisposedException`, 1 of 20,000; it could before.
- On Linux a tool that logs to the console waits while the client does not read its standard output, because .NET's console takes one lock for both; the remarks of `RunStdioAsync` say so.
- Two dispatches of one commit must not be started together: `tools/ci-dispatch.sh` gives both up.
- The plan's search for skipped tests misses lines with colour codes, as `framework-jit` prints them; `evidence/verify-skipped.txt` was made without the codes.
- `trial/remote-net` at 6740e9eae is a local branch that was never pushed. Nobody needs it any more, and you may delete it.
- Items 1 to 15 of `deferred.md` wait for later. Item 1 is a fault that a user can meet: long polling of the Telegram client times out when its timeout is at or below the polling time.

## Next

1. **Recommended:** Say yes to choices 1 to 3, or name what goes back — they are changes that callers can notice, taken without you · `Continue docs/dforge/work/2026-12-26-0713-remote-net/plan.md: choices 1 to 3 are accepted, close the plan`
2. Start the nightly of this branch — gates 4, 6, 10 and 14 need it before the programme lands; it holds up to 10 runners for about 10 hours · `gh workflow run nightly.yml --ref feat/remote-net`
3. Mend the long polling of the Telegram client — item 1, one line since H7 · `Plan docs/dforge/work/2026-12-26-0713-remote-net/deferred.md 1 with dforge:planning.`
