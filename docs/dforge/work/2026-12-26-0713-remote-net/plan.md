# Remote part 12: the review and hardening of `src/Darkraise/Net`

**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 12 of 12
**Panel:** requirements, design, feasibility, verification, risk by judge-fable, and blind to it by judge-opus-xhigh; judge judge-opus; second round, design and feasibility, by judge-fable; judge judge-opus; 48 confirmed and fixed, 0 refuted
**Approved:** 2026-12-26, as recommended, without the nightly
**Branch:** feat/remote-net
**Closed:** -
**Lands by:** keep

## Asked

21. "Network polishment": a review of the existing `src/Darkraise/Net` (R28), hardening its HTTP, SSE and JSON-RPC clients
44. "Every flow and use case of this part is tested, its good way and each way it can fail, against real servers in the test where that can be, and the plan says what stays unproved."
45. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on its own. The plan names every rule, use case, gap and planted fault a phase
    has to answer for. A check at the end of a phase takes a minute at most on this PC, and nobody waits more than 30 minutes for CI."
46. "`src/Darkraise/Net` is released and in use: a change of behaviour that a caller can notice has to be worth it, stands in the changelog, and has its own decision in the plan. Where the draft changes more than ask 21 needs, leave it out."

## What reading the code found

- The draft, 8f044c1f5 on `origin/feat/remote-drafts`, was never compiled. Without its fuzz seeds it is 98 files with 9,270 new lines, 49 of the files in `src/Darkraise/Net`. Three readers held it and its contract against today's code: `evidence/draft-http.md`,
  `draft-protocols.md`, `draft-network.md`. Nothing in `src/Darkraise/Net` or its tests has changed since it was written. Laid over this branch by `evidence/take_draft.sh` it merges without a conflict (tried in a clone).
- **Most of what users would have met stood in the old contract, again.** An answer of a JSON-RPC peer overtook the partial results before it; an upgrade from `http` to `https` lost the key and ended as 401; an empty 200 passed for a success; a hand-written
  `multipart/form-data` broke uploads that work; a `Retry-After` of a minute failed calls that succeed; event streams under `text/plain` were refused; a built-in proxy provider was asked once and given up. `contract.md` is rewritten; its last table says what is left out.
- What is real today, by trying it or by reading: a header value with a line break reaches the wire as a second header; an API key and `Cookie` follow a redirect to any host; the client's authenticator goes to every URL a resource names; a POST that is answered
  with a redirect can be sent twice; an authenticator that hangs hangs the call; a JSON-RPC connection hangs when the other side goes away while a handler waits; a cancelled message leaves half a frame.
- In v1.0.1, the last release, `BaseUrl` stood before every resource. That an absolute URL wins came after it, in b650a7720, without a line in the changelog, and brought H3 to H5 with it. JSON-RPC, MCP and server-sent events also came after the release and stand in
  no changelog entry.
- There is no quick check for this folder: `tools/remote-check.sh` compiles the Remote module alone. Phase 1 makes one of the same script. `Telegram` and `Crawling` are the only code of the library that uses `Net`, so they are compiled and tested with it.
- **Where this part meets parts 9 to 11,** which are built first: the matrix and the floors of `framework-aot` and `framework-jit` in `portable-tests.yml`, with the tests that pin them; `register.json` and the list of fuzz targets; `[Unreleased]` in `CHANGELOG.md`;
  `docs/guides/commands.md`, `projects.md` and `samples.md`, `src/Darkraise/CLAUDE.md`; the roadmap of the programme's `design.md`. Nothing else, and no source file. Phase 1 merges by hand on the trial branch what does not merge there; both sides stay.
- Left from before: the CI-time plan's `deferred.md` 5: the native build of `framework-aot (others)` takes 300 s, which at a runner 1.6 times as slow is its whole limit of 480 s. This part adds tests to that half, so phase 3 splits it.
- Not tried: whether the draft compiles and what turns red; which exceptions .NET 10 throws for a damaged gzip, deflate and br body; whether .NET 10 drops `Proxy-Authorization` at a redirect as .NET 11 does; that `JsonNode` throws `InvalidOperationException` for each
  text that is none; whether a pipe of the system cuts a frame in two when its write is cancelled; a relative `Location` on Linux; TLS with a certificate made in the test. What was tried so far was tried on .NET 11. Phase 1 tries all but the last two, phase 3 those, before anything rests on them.
- Taken out or replaced: nothing public. .NET's own redirect handler is replaced by ours, so its telemetry no longer writes an event for a redirect; every request of a step is still there.

**What a caller can notice.** Each row is a decision of its own; question 2 took all of them in. The rules are in `contract.md`, with the words that the changelog gets for each. Rules that nobody can notice say so there.

| Rule | Today | After | Who notices, and why it is worth it |
|---|---|---|---|
| H1 | a header value with a line break is sent, and is two headers; a name with one is dropped | `ArgumentException` that names the header | who reads a key from a file with its line end; today that call is broken or worse, and text from outside can add headers |
| H2 | a redirect to another host takes the authenticator's key, `Cookie` and `Host` along | they stay behind, except on an upgrade of the same host to `https`. A key given with `DefaultHeaders` or `AddHeader` still goes along | who needs an authenticator's key at the second host: `AddHeader` on that request, or a call of its own to that host; today any server can send the key anywhere |
| H3 | the client's authenticator goes to every URL | to the origin of `BaseUrl` alone | who uses one token for two hosts since the release: `WithAuthenticator` on the request; a link in an answer gets the token today |
| H4, H5 | `documents:commit` throws, and a URL with a space goes behind `BaseUrl` | the first is relative, as in v1.0.1, the second a URL | nobody relies on it |
| H20 | cookies cannot be switched off | the new option `UseCookies`, true as today | nobody; a client shared by several users mixes their cookies |
| H7, H8 | a longer or infinite timeout of a request is cut to the client's; zero gives a failed response | it holds; zero, a negative one and one above 24 days throw at the call | who set one and never saw it work; a stalled stream without a limit then waits for ever, as asked |
| H9 | an authenticator that hangs hangs the call | the timeout ends it | nobody |
| H18 | the message and the inner exception of a timeout are .NET's | they say after how many seconds; the type stays | who compares the text |
| H22 | negative retry options are taken, an infinite `MaxDelay` hangs | refused by the setter; works | who sets a negative value; `MaxRetries = -1` sends nothing at all today |
| H24 | a POST that a server took and answered with 302 or 303 is sent again when the page behind it says 429 or cannot be reached, and one with any answer when a middleware then fails on a connection of its own | it is not; behind a 307 or 308, which asks for the same POST elsewhere, it still is | who relied on it: mark the request as idempotent; today an order can go out twice |
| H16 | `Content-Type` and the other content headers given with `AddHeader` are dropped | they replace the body's, but never the type of an upload of several parts | who set a wrong one and never noticed; without it a type cannot be given at all where people look first |
| H17 | bytes without a content type are not sent | they are | nobody |
| H21, A2 | a `User-Agent` among the default headers is joined to the client's; `accept` and `Accept` are two headers | it replaces it; one, the later | the server sees another name, and one value |
| H6 | a 204, 205 or answer to HEAD of a typed call is a "deserialization failed" | a success without `Data` | who treats such an answer as an error; an empty 200 stays one |
| H10 | a damaged compressed body throws out of the call | a failed response, sent again when that is safe | who catches the exception |
| H11, H12, H13, H25 | a charset in quotes or one that .NET refuses throws or is misread; a byte order mark stands in `Content`; malformed JSON loses `RawBytes` | they are read; the mark is in `RawBytes` alone; the bytes are kept | who takes the mark off by hand |
| H14, H15 | `Headers["content-type"]` misses `Content-Type`; the exception of a refused download has no status | it finds it; it has | who adds two names that differ in case to the dictionary |
| L1, L2, L3, L4 | the log shows some keys, bot tokens and user information, and masks a few parameters | they are masked, by more names | who reads a masked value in the log |
| C1, C2 | awaits resume on the caller's context | middleware, `ShouldRetry` and the authenticator of a retry may run elsewhere; results of a poll still come where they came | middleware that touches a window; today `.Result` on a window's thread hangs |
| J1, J2 | the connection hangs, or goes on behind half a message | it ends and says why | who sends after a cancelled run gets an exception |
| J3 | a notification's handler that asks the other side back hangs the connection | it gets its answer; one that waits for the answer to another's request still hangs, and the documentation says so; messages behind a slow handler wait in memory | who relied on the other side being held back |
| J8, J10 | requests wait for ever after `Dispose`; `CancelIncomingRequest` returns when the handler has seen it | they fail; it returns at once | who expects the handler to have ended |
| J4, J5, J7, J9 | an `error` that is no object is a success; a reply that is no JSON, text that is no text and a byte order mark end the connection or lose the message | the request fails; each is answered, the mark skipped | who treats null as "it failed" |
| S1 | an error page reads as a stream without events | the status throws at the call, a wrong type at the end | who reads such a stream on purpose: `SseReader.ReadAsync` |
| S2 | a `retry` without data is lost | the next event has it | who takes `Retry` for the event's own |
| R1, R4, R8 | a trace that should end floods the destination; the wrong hop is it; routers take 0 ms | it ends once the destination has answered; the lowest hop; measured | who shows these numbers (question 3) |
| R2, R5, R6, R7, R9, R10, W1 | what a trace shows is old, missing or from the run before; a probe that cannot be sent ends its loop | status, name, time and hops are those of the last probe and of this run; such a probe counts as lost | who shows these numbers (question 3) |
| P3, D3 | a call that waits at a dispose, or for a reverse lookup, waits for ever or past its token | it ends with an exception | who disposes under a call (question 3) |
| X1, X6 | the search for a proxy never ends; one bad provider blocks the others | an exception, as documented; the others are asked | who waits for ever today (question 3) |
| X4, X7, X9, X10 | proxies that cannot work are handed out or throw; `IsPrivateOrReservedAddress` calls a name below `localhost` public | IPv6 works; impossible ports, names of this machine and SOCKS are left out | who counts the proxies, or gives a name below `localhost` on purpose (question 3) |

## Design decisions

- D1: `contract.md` binds the build: 65 rules, each with its phase. A phase reads its own rules and the readers' notes on them, not the whole draft and not the old contract.
- D2: **The draft comes in whole, green, as one commit** (phase 2), less what this part leaves out, after a trial branch has shown what it does (phase 1). `evidence/take_draft.sh` does both. Left out are its rewrites of routes, watches, pings, names and proxies (25 files with 1,240 new lines,
  for faults that take about 150) and what the last table of `contract.md` names. The rules that the draft holds whole, on the log and on awaits, are done with it. From then on a phase is what its rules, tests and review find. A test of today that a rule changes takes that change in the same commit.
- D3: **A test has to be able to fail.** New behaviour is written test first. A test for what the draft does already is seen red once, against a broken clause; several may be broken in one build. A test that a phase changes because its rule was amended says so in its commit.
- D4: The rules that keep a secret, bound a peer or end a wait are proved again at any time by `evidence/planted.py`, with the 51 faults of `evidence/planted.md`. An entry is `Fault("F12", "<file>", """<text that stands there once>""", """<its replacement>""", ["Class.Method", …]),`,
  in which the broken clause hangs on `Planted.On("F12")`. The script plants all entries in one build, runs the named tests with none switched on, all green, then each fault, each named test red; a test that skips counts as a failure. It refuses to start when one of its files differs from HEAD and puts
  them back however it ends: it runs after a commit, and nobody edits meanwhile.
- D5: `flows.md` has every flow and failure, 105 rows, with the tests that exist and the level and phase of those to write; `gaps.md` has 24 single clauses. `evidence/work_check.py --phase <n>`, part of each phase's check, demands that each named test exists at its level, that each rule stands in a
  flow, that each a caller can notice stands in the table above, and that `CHANGELOG.md` has the words the contract gives. That a test proves its row no script can say: the reviewer of Verify does.
- D6: **Real counterparts.** `HttpSite`, a server on `HttpListener`: HTTP by .NET's other implementation, on Windows the system's, in the core tests and in their native build; Kestrel would need ASP.NET there, which NativeAOT and the suite's zero dependencies rule out. `LoopbackServer`, which is there,
  sends what the test says, byte by byte, and learns TLS and the part of a plain proxy. The system's pipes for JSON-RPC. A second process for MCP: `Darkraise.Tests.AskpassHost`, which the core tests build and publish already, gets a mode by its first argument, and `ChildPeer` starts it; so no project is new. The helper needs the whole library, so the tests
  that start it (level `ci`) run in the real test project alone: on this PC by `before_push.sh`, and in each push run under the JIT and natively. Their files end with `ProcessTests.cs`, by which the quick check leaves them out; where the helper is missing they fail and never skip.
- D7: **What stays unproved,** and the report says so again: other people's servers and MCP clients; an upgrade from `http` to `https` on the default ports, 80 and 443, which a test cannot open (Q6 proves the rule, Q7 the step over TLS on other ports); HTTP/2; proxies that need a password, and `https` through a proxy; a real route, ICMP
  without rights on Linux, and live proxy sites (phases 10 and 11 are proved with scripted answers alone); the crawler and the Telegram client against their real sides.
- D8: Redirects are followed by a handler of ours. .NET's drops `Authorization` alone and lets nobody look in between; switching redirects off for clients with an authenticator would break them. An origin is scheme, host and port, with the one exception that other clients make too, the upgrade of the same host on the default ports.
- D9: The answers of a JSON-RPC peer keep their place in the order of arrival, with the two exceptions of J3: a request that a running notification handler sent, and five seconds after the other side has gone. All answers at once, the simpler way, loses partial results; none at once is today's deadlock. The queue has no bound, because a reader that
  waits for room never sees the end of the input; what that costs stands in `deferred.md`.
- D10: **Four pushes**, after phases 3, 6, 9 and 12, and a fifth in reserve for Verify. The two campaigns start behind push 3: no later phase touches a file that they name (D12), and phase 12 takes their hours into the ledger before push 4. No phase waits for a CI run (the owner's rule of 2026-12-26): when a phase's work is done and the run has not ended, it commits, notes in the Log that the run is unread, and hands off; the first phase that finds the run ended reads it and mends what it shows, as a commit of its own. A run cancelled at 30 minutes counts as unread. Only Verify waits, in the background, for the last run. What the quick check does not see, among it each native half compiled under the JIT, the guards and the fuzz stores, `evidence/before_push.sh` runs behind the phases: `guards` after the commit of each phase from 2 on, and the whole of it, the analyzers too, after phases 3, 6, 9 and 12; in `../darkraise-framework-remote-checks` (`git -C ../darkraise-framework-remote-checks switch --detach <sha7>`), the one checkout that the owner allowed for checks alone (2026-12-27); nobody edits or commits there. While one runs, no other starts. The first session that finds it ended reads it and mends what is red as a commit of its own; so "`before_push.sh`, then push" in a phase means: it starts the whole check and goes on, and the first session that finds that check green, or has mended what it showed, makes the push, and with push 3 starts the two campaigns. Only Verify waits, in the background, for the last of them and for the last push run, and then removes that checkout without force. When the fifth push is used and a job is
  still red, the report says which test and why, and the branch does not land.
  **This is the programme's last branch.** Of the gates that part 8 put on it, gate 13 runs once in Verify. Gates 4 (every target but the two new ones), 6, 10 and 14 need a nightly of this branch, which is only the owner's, at the landing (`deferred.md` 16): no session starts it, and no phase, acceptance line or check counts on it.
- D11: **What this part adds to a push run:** one job, because `framework-aot (others)` is split in two, `git` (Git, Net, Telegram, Crawling, Mailing and what they share, with the helper program) and `others`; it runs beside the rest, so the run is no longer. About 300 tests under the JIT and natively, seconds. 50 seeds of two
  fuzz stores and their targets' tests in `test-remote`, about ten seconds. A nightly gets two campaigns more, 73 in place of 71 and about 20 minutes. No limit is raised.
- D12: The fuzz targets name the files they run, not the folder: the reader, the message, the framing and the error codes for `net-jsonrpc`, `SseReader.cs` and `ServerSentEvent.cs` for `net-sse`. An edit of the connection then does not void their campaign.
- Interfaces: one new public member, `RestClientOptions.UseCookies`. The internal seams stand at the head of `contract.md`. `tools/net-check.sh [text]… | --list` takes what `tools/remote-check.sh` takes; logs in `artifacts/net-check`.
- Out of scope: throughput (row 8 of the framework's register), new features, `Telegram` and `Crawling` beyond their tests. What waits: `deferred.md`, 16 items, the programme's five "Put off" and the nightly among them.
- Rules: `CLAUDE.md`, `src/Darkraise/CLAUDE.md`, `tests/CLAUDE.md`, `docs/dforge/gates.md`, `docs/guides/ci.md`. `csharpier format` on each changed C# file. The branch is `feat/remote-net`; before phase 1 the last commit of part 11 is merged into it. A fast-forward it cannot be, because this plan is committed here; where the programme's `design.md` does not merge, both sides stay.

## Decisions for the owner

All five are answered, on 2026-12-26: as recommended.

1. How does the branch land after the report? — `keep`, because the parts of this programme stand on one another and you land them. The nightly that the last gates need is yours too, at the landing (`deferred.md` 16).
2. Do all changes of the table "What a caller can notice" go in? — yes, all of them, H2, H3 and H24 among them.
3. Shall routes, pings, names and proxies be mended too (phases 10 and 11)? — yes, with small mends on today's files.
4. May the auto run push `feat/remote-net` itself, five times at most? — yes, this branch alone.
5. The changelog calls the changes **Breaking** where a caller can notice them. Does the next release then get a new major number? — decided at the release; the build does not wait for it.

## Approvals

1. `ALLOW_PUSH=1 git push -u origin feat/remote-net`, 5 times: publishes this branch and starts its push run; never with force — approved
2. `tools/ci-wait.sh --event push '@{u}'`, as often as needed: reads this branch's own push run, and cancels it when it is over 30 minutes old — approved
3. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`, twice: runs the rest of the suite on this branch; free, about 8,500 s of runner time each — approved
4. `gh workflow run ci.yml --ref feat/remote-net -f fuzz=net-sse -f fuzz_minutes=61`, twice: one runner for 61 minutes, free — approved
5. `gh workflow run ci.yml --ref feat/remote-net -f fuzz=net-jsonrpc -f fuzz_minutes=61`, twice: one runner for 61 minutes, free — approved
6. `python tools/gates/scene_budgets.py`, twice: dispatches the fixed scenes on this branch, one Windows runner for about 12 minutes, free; it does so once more by itself when a budget was passed — approved
7. `git worktree remove ../darkraise-framework-remote-checks`, once, in Verify, without force: the checkout for checks alone goes, with its build output and nothing else — approved

## Phases

**The check of every phase from 2 on:** `tools/net-check.sh && python docs/dforge/work/2026-12-26-0713-remote-net/evidence/work_check.py --phase <n>`. The session writes its time into the Log. Over 60 s without the queue's wait and without a build of the libraries, which `tools/net-check.sh --list` does first where one is due, the slowest new tests are made faster in the same
phase; none is dropped. `W/` is this folder, `N/` is `src/Darkraise/Net/`, `T/` is `tests/Darkraise.Core.Tests/Net/`. The rows, gaps and faults that a phase names are its own: it writes their tests and puts the names into the last cell of `flows.md` and `gaps.md`, writes the entries of `planted.py` and the changelog lines of its rules. After its commit it
runs `python W/evidence/planted.py --phase <n>` and edits nothing until that has ended; what it finds becomes a second commit. The KB are what a phase reads and writes: its rules, the notes on them, its rows, the code it names and its tests. Of `RestClient.cs`, 30 KB, it reads the members it names and no more, and of a test class of the draft the names of its tests, its helpers and those that the phase changes, and of `HttpSite.cs`, `LoopbackServer.cs` the head; `grep -n` gives the lines. Where the readers' notes
and `contract.md` differ, the contract holds. Then the session starts before_push.sh in the checkout for checks (D10; how: dforge:using-dforge's behind.md) and hands off at once, with 'Stays: <its id> — behind <sha7>' above its last line. It waits for planted.py alone, never for before_push.sh, before a push either: the first session that finds the check ended reads it, mends what is red, and makes the push that is due.

### Phase 1: The quick check for `Net`, and the trial of the draft (done)
Delivers: asked 21, 45 · Needs: none · Changes: `tools/{module-check,remote-check,net-check}.sh`, `tests/Darkraise.Net.Dev` (new), `src/Darkraise/Darkraise.csproj`, `tools/tests/test_remote_check.py`, `docs/guides/{commands,projects}.md`, `CLAUDE.md`, the programme's `design.md`; the trial branch · about 65 KB
- This folder and the programme's `design.md` were committed with the approval. After the merge of part 11 its status counts the parts that are planned by then; a new file of this folder needs `git add -f`
- `tools/remote-check.sh` becomes the common body `tools/module-check.sh remote|net …`, with `remote-check.sh` and `net-check.sh` as thin callers that keep today's options, exit codes and folders. A guide (`*.md`) that is newer is no reason to build a library again. `Darkraise.csproj` gets `WithoutNet` beside `WithoutRemote`: `bin/without-net/`, without `Net/**`,
  `Telegram/**` and `Crawling/**`. `Darkraise.Net.Dev` is made like `Darkraise.Remote.Dev`: those three folders, their tests without `ChildPeer.cs` and `**/*ProcessTests.cs`, the files of the suite they need (`InlinePostContext.cs`, `ManualClock.cs`, `RepositoryFiles.cs`, `Serialization/RecordingResolver.cs`), and `net-mailing-api-defects.acceptance.cs` with the
  Mailing files it needs. `m2-merge-review-fixes.acceptance.cs` stays with `before_push.sh`. The tool test runs its cases for both modules; it needs a `bash` that Python can start, and where there is none the push run's `tools` job is its proof
- Measure: a whole run of `tools/net-check.sh`, the second time, takes at most 60 s; `tools/remote-check.sh` runs once and takes what it took. Commit
- `git switch -c trial/remote-net`, `bash W/evidence/take_draft.sh`. Mend there what does not compile, with the smallest change; `LateFailure.cs` moves from `Remote/` to the suite's root, into the part `remote` of the project and into both quick checks. Where the script ends with 1, parts 9 to 11 changed the same lines: merge them by hand there, both sides kept. Commit, run `tools/net-check.sh` whole, copy its `artifacts/net-check/tests.log` at once to `trial.log` beside it,
  which later runs leave alone, and run `W/evidence/before_push.sh guards` on that commit in the checkout for checks (D10)
- On that branch, in a test that is thrown away: the exceptions of a damaged and of a cut gzip, deflate and br body, `Proxy-Authorization` behind a redirect of .NET's own handler, what `JsonNode` throws for each case of J7, and whether a pipe of the system cuts a frame when its write is cancelled, all on .NET 10. If no pipe does, F34 names its unit test
  alone, and K13 over a pipe shows whole messages and no more
- Back on `feat/remote-net`, write `W/evidence/trial.md` and commit it with `git add -f`: each compile error with its change, each finding of the analyzers, each red test (`Class.Method`) with its cause in one line and the phase that mends it, the answers to the trials, the run's time and the slowest ten tests. What contradicts a rule changes the rule here, with a line in
  the Log. The trial branch is never pushed; it stays, and the report names it for the owner to delete
- Check: `tools/net-check.sh` on `feat/remote-net`, and `python W/evidence/work_check.py --trial`

### Phase 2: The draft in whole, and green (done)
Delivers: asked 21, 46 · Needs: phase 1 · Changes: the draft's files by the patch, what `trial.md` gives this phase, the two targets in `Darkraise.Imaging.Testing/Fuzzing`, `W/evidence/planted.py` · about 60 KB, and what turned red
- `git merge --squash trial/remote-net`. Take out what the last table of `contract.md` leaves out and take_draft.sh cannot: the public constructor of `RestRequestBuilder` is internal again, `IAuthenticator` has one member, middleware is awaited as today; with them go `An_authenticator_sees_the_end_of_the_attempt` and the three tests of
  `RestClientDeadlineTests` on middleware. `LibraryAwaitTests` keeps the tests of `RestClient`, `RetryPolicy` and the guard, which reads `Net/Http/.editorconfig`; phases 10 and 11 take the other five from the draft
- The two targets name their files as D12 says: their lists of sources alone, and their seeds replayed
- One commit, with all that was red mended in it. No test is skipped or weakened. What a later phase amends (H1, H2, H3, H6, H16, H22, J3, S1) stays as the draft has it until then
- Rules L0 to L4, C1 and H19, which the draft holds whole with their tests: read them against the contract, and the changelog lines. Faults F23 to F25, on which `planted.py` is tried, and on one that breaks nothing, on which it has to fail; that one goes again. A commit of its own

### Phase 3: Real servers for HTTP, and the native build in three parts; push (done)
Delivers: asked 44, 45 · Needs: phase 2 · Changes: `T/HttpSite.cs` (new), `T/LoopbackServer.cs`, `Darkraise.Core.Tests.csproj`, `tests/Darkraise.Core.Tests/{PlatformReport,Git/PlatformTests}.cs`, the jobs `framework-*` of `portable-tests.yml`, the tests that pin its parts, `docs/guides/ci.md` · about 73 KB
- `HttpSite`: starts on a free port of 127.0.0.1 (`StartListener` in `RestClientStreamTests` shows how), answers through a callback, keeps what it was asked, stops without a leak. `LoopbackServer` gets TLS over `SslStream` with a certificate made in the test, and the part of a plain proxy; on Windows a certificate made in memory has to be exported and loaded
  again before a server can use it. The client trusts it through the internal constructor that takes a handler. Each gets one test that shows that it works, a relative `Location` on Linux among them. At the head of both files stands, in under 1 KB, what a test may call: that is all the later phases read of them
- Rows Q7 and Q19: they are the proof that TLS works, and the draft holds what they ask
- Read the last push run of part 11 with `python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py <run>`. Unless a part before has split `others`, or its step `Publish the framework tests` took under 240 s, split it as D11 says: the project (`FrameworkTestsPart`, the check of its names, the condition of
  `PublishAskpassHost`), the matrix with its floors, `framework-agree` with its download and its two lists of files, `CoreTestsPartsTests.cs`, `test_workflows.py`, `test_testing_framework_qa_acceptance.py`, `test_remote_ci_scope.py`; of the last three read the lines that a search for the parts' names finds. A floor is what the last run counted, less a tenth
- **Each native part has to print its platform line,** or its job fails (`portable-tests.yml`, the step `Framework tests (linux-x64)`): the part `git` gets `Git/PlatformTests.cs`, made like the one in `Portability`, and `CoreTestsPartsTests` demands of every part a test that calls `PlatformReport.WriteTo`
- Check: the check of every phase, and `python tools/tool-tests.py test_testing_framework_qa_acceptance.py test_remote_ci_scope.py`. `test_workflows.py` needs a `bash` that Python can start and runs in the push run
- `W/evidence/before_push.sh`, then push 1: the draft on Linux and natively, and the split

### Phase 4: HTTP: where a request goes, and which secrets go along (done)
Delivers: asked 21, 44, 46 · Needs: phase 3 · Changes: `N/Http/{RestClient,RestClientOptions,RestRequestBuilder}.cs`, `N/Http/Internal/{RedirectHandler,UriOrigin}.cs`, the tests on redirects, URLs and cookies · about 74 KB
- Rules H2 to H5, H20; of `W/evidence/draft-http.md` 1 the lines of these rules, and 2 and 3. Of `RestClient.cs`: the constructors, `CreateTransport`, `CreateHandler`, `SendAsync`, `AuthenticateAsync`, `HeaderTexts`, `BuildHttpRequest`, `BuildUri`. The draft's faults here: `Proxy-Authorization` is sent on; an upgrade to `https` loses the key, in the redirect and in
  H3; no documentation says that other keys are sent on
- Rows Q1 to Q3, Q6, Q8 to Q10, Q12, Q13, Q18; gaps N1 to N4; faults F1 to F11
- Once push 1's run has ended, here or in a later phase (D10), read it. A job or step that at 1.6 times its time passes its limit is made faster or split before the next push

### Phase 5: HTTP: how long it takes, and what is sent again (done)
Delivers: asked 21, 44, 46 · Needs: phase 4 · Changes: `N/Http/RestClient.cs`, `N/Http/Internal/{AbandonableCall,RedirectHandler}.cs`, `N/Http/Retry`, `RestClientDeadlineTests`, `RetryWaitTests`, `RestClientRetryTests` · about 74 KB
- Rules H7 to H9, H18, H22 to H24; `W/evidence/draft-http.md` as in phase 4. Of `RestClient.cs`: the three `ExecuteAsync` and `OpenResponse…`, `IsTimeout` to `SendAsync`. `Retry-After` above `MaxDelay` waits `MaxDelay` again, and `A_longer_wait_than_allowed_returns_the_response_at_once` makes room for T11. H24 is new: test first, against two real servers; its mark
  has two ways to the policy, on the message of a response and in the `Data` of an exception, 307 and 308 set none, and neither does a 429 whose middleware fails
- Rows T2, T3, T5, T9 to T11, T16; gaps N5 to N8, N23; faults F12 to F15, F50

### Phase 6: HTTP: headers, bodies and answers; push (done)
Delivers: asked 21, 44, 46 · Needs: phase 5 · Changes: `N/Http/{RestClient,RestRequest,RestRequestBuilder,RestResponse,RestResponseOfT}.cs`, `N/Http/Internal/HeaderLines.cs`, `RestClientHeaderTests`, `RestClientContentTests` · about 70 KB
- Rules H1, H6, H10 to H17, H21, H25, A2; `W/evidence/draft-http.md` as in phase 4. Of `RestClient.cs`: the constructor, `ExecuteAsync<T>`, `DownloadStreamAsync`, `BufferBodyAsync`, `BuildHttpRequest`, `SetContentHeader`, `HasNoBody` to `GetEncoding`. The amended ones: only 204, 205 and HEAD succeed without a body, so
  `A_successful_response_without_a_body_stays_successful` loses its rows 200 and 201; no given type replaces that of a multipart body that has its boundary; `A_name_that_is_no_header_name_is_refused` goes, because the name is dropped as today, and H1 looks at the request's own list, where a broken name still stands
- Rows B1, B3, B4, B8, B9, B13, B15; gaps N9 to N12; faults F16 to F22. A damaged `br` body goes over a connection in memory, not the loopback (`trial.md`, "A filter on this PC")
- `before_push.sh`, then push 2

### Phase 7: JSON-RPC: the order of messages, and how it ends (done)
Delivers: asked 21, 44 · Needs: phase 2 · Changes: `N/JsonRpc/JsonRpcConnection.cs`, `T/JsonRpc/{JsonRpcConnectionOrderTests,JsonRpcConnectionEndTests,JsonRpcScript}.cs` · about 72 KB
- Rules J1, J3; `W/evidence/draft-protocols.md` 1 to 4, the lines of these two. Of `JsonRpcConnection.cs`, 30 KB: the fields, the constructors, `SendRequestAsync`, `RunAsync`, the dispatcher and `CompletePending`. J3 is the one design change to the draft: the queue takes answers too and has no bound; the two writes that the dispatcher waits for today, the reply to a rejected message and to an id in use, become started tasks; the pending request notes that its answer was read; five seconds after the end the answers
  are let go, on a clock that an internal constructor takes
- Four tests of the draft's `JsonRpcConnectionOrderTests` rest on answers that overtake. `An_answer_behind_128_waiting_messages_is_read` and `Reading_stops_when_128_messages_wait_and_goes_on_when_they_are_handled` become K7's. `A_message_behind_a_notification_waits_until_its_handler_has_ended` keeps its name and gets another signal that its input was read, such as
  `LineStream.Reached`: the answer it awaits now stands behind the handler it holds. `A_reply_that_is_stuck_keeps_no_answer_from_its_request` stays as it is and has to be green
- Rows K1, K2, K4, K5, K7 to K9, K22; gaps N13, N14, N24; faults F26 to F32, F51. A test waits for a signal, never for a time; that something does not happen is shown by what comes after it in the same order
- Once push 2's run has ended, here or in a later phase (D10): read it

### Phase 8: JSON-RPC: what goes out whole, what comes in broken, and `Dispose` (done)
Delivers: asked 21, 44 · Needs: phase 7 · Changes: `N/JsonRpc/{JsonRpcConnection,JsonRpcMessageReader,JsonRpcMessage}.cs`, their tests · about 60 KB, a part of it known from phase 7
- Rules J2, J4 to J10; the end of a wait at `Dispose`, a cancel that does not wait for the handler and the byte order mark are new. Rows K11 to K14, K16, K20; gaps N15, N16; faults F33 to F42. The full pipe of K13 is a real one, from which the test reads a part before the cancel and the rest after it: only then does a cancelled write leave a cut frame (`trial.md`)

### Phase 9: MCP as a program, and server-sent events; push (done)
Delivers: asked 21, 44 · Needs: phases 3, 8 · Changes: `T/ChildPeer.cs` (new), `tests/Darkraise.Tests.AskpassHost`, `N/Sse/{RestStreamResponseSseExtensions,ServerSentEvent}.cs`, `N/Mcp` only where a test finds a fault, `T/Mcp/McpServerProcessTests.cs` (new), `T/Sse` · about 67 KB
- `ChildPeer` starts the helper from beside the test program, as `AskpassHostTests` does, gives its streams and kills it at the end; the helper's modes are `mcp` and `rpc`. V1 and N18 are the tests that show that it works
- Rules M1, S1 to S3; `W/evidence/draft-protocols.md` 1 to 3, the lines of these rules. S1 is amended: another content type is read, and only a stream without an event throws, so `ReadServerSentEventsAsync_RefusesAnotherContentTypeAndLeavesTheBody` makes room for E3; a stream without a type and a 204 end in silence
- Rows V1 to V5, E1 to E6; gaps N17, N18; faults F43 to F45. The rows of level `ci` are seen green, and once red, through `before_push.sh guards`
- `before_push.sh`, then push 3, and the two campaigns (Approvals 4 and 5), their links into the Log

### Phase 10: Routes and watches (done)
Delivers: asked 21, 44, 46 · Needs: phase 2 · Changes: `N/Routing/{RouteTracer,HopInfo}.cs`, `N/Watching/{PingWatcher,ProbePayload}.cs`, `DnsLookup` in `N/DnsHelper.cs`, `T/Routing` (new), `T/Watching`, `LibraryAwaitTests` · about 75 KB
- Rules R1, R2, R4 to R10, W1; `W/evidence/draft-network.md` 1 to 5. Small mends on today's files. `ProbePayload.cs` and `ProbePayloadTests.cs` come from the draft whole (`git show 8f044c1f5:<path>`), the tests that section 5 of the note names one by one. `RouteTracer` gets the internal constructor
  that the contract names
- The 16 awaits of these two files (C2), with the draft's two tests of them in `LibraryAwaitTests`, without their `PollResultsAsync`: that one does report on the caller's context, and N20 holds it
- Rows Z1 to Z7; gaps N20, N21; fault F46. A scripted sender yields before it answers and throws after a fixed number of probes: a loop without a pause has to fail its test, and not to hold the run
- Once push 3's run has ended, here or in a later phase (D10): read it

### Phase 11: Pings, names and proxies, and the guard for the whole folder (done)
Delivers: asked 21, 44, 46 · Needs: phase 10 · Changes: `N/{Pinger,DnsHelper,ProxyService}.cs`, `N/Models/ProxyModel.cs`, `N/ProxyProviders`, `N/.editorconfig` in the place of that in `N/Http`, `LibraryAwaitTests`, tests of the four classes · about 72 KB
- Rules P3, D3, X1, X4, X6, X7, X9, X10, C2, as in phase 10; the other 22 awaits, the draft's last three tests of them, and then the guard. Rows Z8 to Z13; gaps N19, N22; faults F47 to F49. A scripted provider yields. X6 passes over one that throws, so Z10 counts how often it was asked, and the script
  throws only far above ten

### Phase 12: The documents, and what the runs show; push (done)
Delivers: asked 21, 44, 45, 46 · Needs: phases 6, 9, 11 · Changes: `CHANGELOG.md`, `src/Darkraise/{README,CLAUDE}.md`, `docs/guides/samples.md`, rows 7 and 8 of the framework's register, the programme's `design.md`, the floors in `portable-tests.yml` and the tests that pin them, the ledgers of the two fuzz stores · about 50 KB
- The changelog: entries for `JsonRpcConnection`, `McpServer` and `SseReader`, which have none, and the lines of all phases in one order, H3 to H5 as the one change since v1.0.1 that they are. The guides: what the draft wrote into `CLAUDE.md` (`git show 8f044c1f5 -- CLAUDE.md`), without `Retry-After`, goes where these texts stand
  today. The register: row 7 names the folder as done and what is open, row 8 says that throughput was left alone. The programme's "Put off" points to `deferred.md`
- The campaigns: when a run has ended clean, `gh run download <run> -n fuzz-<target>-<attempt> -D artifacts/fuzz-<target>` and `python tools/fuzz/run.py take artifacts/fuzz-<target>`, and commit what it changes. A finding is mended first, and its target runs once more; that run Verify takes, with the push in reserve
- The floors: what push 3's run counted, less a tenth; mend what it shows if that was not done
- Check: the check of every phase, and the two tool tests of phase 3
- `before_push.sh`, then push 4

## Sessions

Session 1: phase 1 · Session 2: phase 2 · Session 3: phase 3 · Session 4: phase 4 · Session 5: phase 5 · Session 6: phase 6 · Session 7: phases 7-8 · Session 8: phases 9-10 · Session 9: phases 11-12 · Session 10: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 44): each of the 105 flows has an existing test at every level it names, each of the 24 gaps has one, and every rule stands in a flow — `python docs/dforge/work/2026-12-26-0713-remote-net/evidence/work_check.py --phase 12`; that the tests prove what the row says is the reviewer's reading, who breaks ten clauses of their own
  choice, of rules that no fault of `planted.md` stands for first
- A2 (asked 21, 44): each of the 51 planted faults turns its tests red, and without a fault they are green — `python docs/dforge/work/2026-12-26-0713-remote-net/evidence/planted.py`
- A3 (asked 21): all tests of the folder pass on this PC, and on Linux under the JIT and natively with the same outcome test by test — `tools/net-check.sh`; the steps `Framework runs agree` and `Framework outcomes agree by test ID` of the last push run
- A4 (asked 44): the flows that say so ran against a real server, a real pipe or a second process: `grep -E '(^|[[:space:]])(skip|skipped) [A-Z]'` over `artifacts/net-check/tests.log`, over `../darkraise-framework-remote-checks/artifacts/before-push/core-tests.log` and over the log of the last push run (`gh run view <run> --log`) names no test that `flows.md` or `gaps.md` has under `wire` or `ci`; and the report repeats D7, what stays unproved
- A5 (asked 46): each row of "What a caller can notice" has its line in the changelog, and the diff has no other change that a caller of v1.0.1 or of the code since can notice — the reviewer's reading of the whole diff of `src/Darkraise/Net` against that table
- A6 (asked 46): nothing of the last table of `contract.md` is in the tree, and the public API has grown by `RestClientOptions.UseCookies` alone — the reviewer's reading of the public members in the diff
- A7 (asked 21): the two fuzz stores replay clean, and each target ran a clean hour on its final code — `FuzzReplayTests` in `test-remote` of the last push run; `python tools/gates/fuzz_floor.py` names neither `net-sse` nor `net-jsonrpc`
- A8 (asked 21): every line of `evidence/trial.md` has its commit — the reviewer's reading
- A9 (asked 45): every phase's check took at most 60 s without the queue's wait and without a build of the libraries, at most five pushes were made, no run was waited for longer than 30 minutes, and no limit of a job or step was raised — the Log's times; `python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py <the last push run>`;
  `git diff <the commit phase 1 began at> -- .github | grep timeout-minutes`

## Gates

- Scripts 2, 3 and 12: `bash -c 'git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Quick check: `tools/net-check.sh` — budget 60 s
  `tools/net-check.sh --list` first, which builds the libraries where one is due
- Quick check of the Remote module: `tools/remote-check.sh` — budget 60 s
  phase 1 changes its script; `--list` first, as above
- Tables: `python docs/dforge/work/2026-12-26-0713-remote-net/evidence/work_check.py --phase 12` — budget 10 s
- Planted faults: `python docs/dforge/work/2026-12-26-0713-remote-net/evidence/planted.py` — budget 600 s, `heavy`
- Start gate: `python tools/gates/start_gate.py` — budget 10 s
  phase 12 changes a register that the gate reads; it needs a local `master`
- Before a push: `bash -c 'cd ../darkraise-framework-remote-checks && bash docs/dforge/work/2026-12-26-0713-remote-net/evidence/before_push.sh'` — budget 1200 s, behind phases 2-12, in its own checkout
- Push run: `tools/ci-wait.sh --event push '@{u}'` — budget 1800 s
- Rest of the suite: `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` — budget 1800 s
- Scene budgets (13): `python tools/gates/scene_budgets.py` — budget 720 s, on the last pushed head
- Untrusted input and Documentation (7, 8): the review of Verify, with the lens `risk`; its diff begins at the commit phase 1 began at
- On CI: gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite, both on the last pushed head
- Known: gate 1 fails while `master` is ahead of the programme's branches; gate 4 is met for the two new targets by their own campaigns (A7). **Only the owner's:** gate 4 for every other target, and gates 6, 10 and 14, need `gh workflow run nightly.yml --ref feat/remote-net`, which was not approved for the build; `deferred.md` 16 says what it takes. The report
  names them as open, and nothing in this plan waits for them; gate 7 names exception types for decoders and for the
  modules Data and Remote, and these readers keep `InvalidDataException` and `JsonRpcException`, which their fuzz targets hold them to; `test_workflows.py` cannot run on this PC without a `bash` that Python can start

## Log
- 2026-12-27 · before phase 1 · The owner allowed a second checkout for checks alone, so that no session waits for a slow check: D10, approval 7 and the gate "Before a push" say how. Its build leaves the analyzers to a step of their own: 133 s in place of 280, with the same 36,791, 102 and 6,387 tests
- 2026-12-27 · before phase 1 · The asks 31 to 33 of this plan are 44 to 46 now, because part 10 has 31 and 32. `trial/remote-net` and the pushes start from part 11's end, 03df09e19, whose last two mends no run of GitHub has seen: push 1 shows them
- 2026-12-27 · phase 1 · Built from 9d3f56c, on the owner's branch `feat/remote-net`; it has part 11's end, 03df09e19, in it already, so there was nothing to merge
- 2026-12-27 · phase 1 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 1 · `tools/net-check.sh`: 419 tests, 77 s with the libraries built first, 13 s with nothing changed, 19 s after a change in `Net`. `tools/remote-check.sh` after a change in `Remote`: 46 s, all green. The tool test passes for both modules here with Git's own `bash` given to Python (21 tests)
- 2026-12-27 · phase 1 · The trial: `evidence/trial.md`, on `trial/remote-net` at 6740e9eae. The draft merges, three test files needed a change to compile, two tests are red and the analyzers have three findings, all phase 2's; the whole quick check takes 20 s with it
- 2026-12-27 · phase 1 · H10 says what .NET 10 throws and what it does not notice: a body cut before it was sent, and other bytes in a br body, pass for a success, as today. Nothing is built for that, because ask 21 names no such check and .NET gives no sign to read. B9's "broken off" is the connection that breaks off
- 2026-12-27 · phase 1 · K13 reads a part of the frame before it cancels (phase 8 said: only after the cancel): a pipe from which nothing was read withdraws the whole write, and the test would never see a cut frame
- 2026-12-27 · phase 1 · A filter on this PC takes the body out of an HTTP answer on the loopback that says `br` and is none. The case `br` of `A_body_that_does_not_decompress_is_a_failed_response` moves to a connection in memory with all its assertions (phase 2); nothing of the PC is changed
- 2026-12-27 · phase 2 · Built from d11860e. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 2 · Taken out of the draft: the public constructor of `RestRequestBuilder`, the second member of `IAuthenticator`, the bounded middleware, and their four tests. `An_authenticator_that_never_ends_does_not_hang_the_call` stays with an authenticator of one member. The documentation of the two middleware interfaces says that the client waits for them
- 2026-12-27 · phase 2 · Two tests changed because they were wrong, neither asks less. The case `br` of `A_body_that_does_not_decompress_is_a_failed_response` is `A_body_that_is_no_brotli_is_a_failed_response` now, over `CannedConnection` in memory, with the same assertions: a filter of this PC takes the body away. `A_back_off_that_overflows_is_cut_to_the_limit` holds the second answer until the clock stands at 10 s, because the second wait could begin at 5 s and end too early for the step that counts the calls; 40 runs of its three cases were green
- 2026-12-27 · phase 2 · The analyzers' findings of `trial.md` are mended. CA2016 gets `CancellationToken.None` and not the handler's token: with that one the test would end by the token and no longer show that the connection gives the write up
- 2026-12-27 · phase 2 · `net-jsonrpc` names four files: the reader, the message, the framing and `JsonRpcException.cs`, in which the error codes stand
- 2026-12-27 · phase 2 · The check took 20 s with the compile, 732 tests, beside 20 s of waiting for another session's compiler. The guards on d9f6e9e: 37,228, 127 (3 skipped) and 841 tests, none failed. `planted.py` found F23 to F25 and failed on a fault that breaks nothing, which is out again; its 294 s were the queue behind the guards
- 2026-12-27 · phase 3 · Built from 4657ed5. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 3 · `others` is not split: its publish took 126, 120 and 166 s in the last three push runs of part 11 (52000429465, 51992173469, 51963333691), under the 240 s that this phase names, because part 11 had moved Git's tests into the part `remote`. So there is no part `git`, and the matrix, its floors, `framework-agree` and the tool tests stay. What D6 and D11 give to `git` stands in `others`, which now publishes the helper program too, for phase 9; push 1 shows what that costs
- 2026-12-27 · phase 3 · For the reading of push 1 (phase 4): the publish of `remote` took 247, 340 and 270 s, and 340 at 1.6 passes its limit of 480; `test-remote` took 10.4, 7.5 and 6.7 minutes, and 10.4 at 1.6 passes 15. Both were so before this part
- 2026-12-27 · phase 3 · `CoreTestsPartsTests.Each_part_has_a_test_that_reports_the_platform` is new, green, and red with the platform test of `others` broken. The parts have such tests already, so `Git/PlatformTests.cs` is not needed
- 2026-12-27 · phase 3 · D3: the relative `Location`, both steps of Q7 and Q19 were each seen red against a broken clause, in one build; 25 runs of the 8 new tests were green. `HttpSite.cs` and `LoopbackServer.cs` say at their head what a test may call
- 2026-12-27 · phase 3 · The check: 740 tests, 12 s with nothing to compile; a run after an edit of the tests compiled in 8 s. `test_remote_ci_scope.py` is green; of `test_testing_framework_qa_acceptance.py` one test, `test_a41_bash_syntax_of_test_sh_is_valid`, fails here because Python finds the `bash` of WSL, and all 15 are green with Git's own given to it
- 2026-12-27 · phase 3 · `before_push.sh` whole on 3ed3b8918, all is well: the three native parts compile under the JIT, 37,229, 127 (3 skipped) and 849 tests, none failed, and the analyzers have no finding. The commit of this line is push 1; its run is unread, and phase 4 or a later one reads it (D10)
- 2026-12-27 · phase 4 · Built from ba0780b. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 4 · Two tests of the draft changed because H2 and H3 are amended: an upgrade from `http` to `https` on the default ports is no other origin. In `The_clients_credentials_go_to_the_origin_of_its_base_url_alone` the row `https://api.test/other` gets the credentials now, and one on port 8443 does not; in `At_another_origin_the_credentials_go_and_do_not_come_back` the row with `https://one.test/b` stands on port 8443
- 2026-12-27 · phase 4 · Seen red first, for the draft's faults: N1, Q18, both tests of Q6 and the changed row of H3, 8 rows
- 2026-12-27 · phase 4 · The check: 793 tests, 20 s with the compile
- 2026-12-27 · phase 4 · `planted.py`'s F1 to F11 are found, 11 s. In the same build, by a script outside the tree, each new wire test that was not red before was seen red against a break of its own or against one of F1, F4, F8 and F11: 9 breaks more, all found
- 2026-12-27 · phase 4 · Push 1's run, 52016516195: `framework-jit` is red, and `framework-agree` with it, by one test, `HttpSiteTests.A_site_that_is_disposed_ends_its_calls_and_frees_its_port`. The fault is `HttpSite`'s: on Linux .NET's own `HttpListener` sends an empty 200 when it aborts an answer that has not begun (its source says so), and natively the other of two closers won. `HttpSite` now gives such an answer a length that no body follows, and lets its calls end before it closes the listener; the test stays as it was, and `A_callback_that_throws_breaks_its_call_off` is new. It is green on Windows, where the listener is another one: push 2 shows it on Linux
- 2026-12-27 · phase 4 · Of the same run, at 1.6 times the time: the publish of `remote` 7.0 of 8 minutes, its tests 3.3 of 4, the publish of `others` with the helper program 4.9 of 8. Nothing passes its limit, so nothing is split. `test-remote` had not ended when this was written: whoever builds next reads it
- 2026-12-27 · phase 4 · The owner: "no session waits for the checks in ../darkraise-framework-remote-checks, and the last three sessions waited for them". The paragraph on the check of every phase says how it goes now
- 2026-12-27 · phase 4 · Push 1's run is read to its end: `test-remote` is green, took 9.8 minutes, and at 1.6 that is 15.6 of its 15: its build took 236 s and its step `Test (remote)` 275 s. By this phase's last step it is made faster or split before push 2, with no limit raised; it is not done yet. Nothing else is red but the two jobs above
- 2026-12-27 · phase 4 · behind e0eaa66: green, `before_push.sh guards`
- 2026-12-27 · phase 5 · Built from 6683c37. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 5 · One test of the draft changed because H22 is amended: `A_longer_wait_than_allowed_returns_the_response_at_once` is `A_longer_wait_than_allowed_is_cut_to_the_limit`, with the same rows. `A_longer_back_off_wins` has four rows more, for N8
- 2026-12-27 · phase 5 · H24, seen red first: the 13 cases of T16. The 13 beside them, on what is still sent again and on T10, were green before and after. That a 429 whose middleware fails is sent again stands under T15
- 2026-12-27 · phase 5 · The mark of H24 in an exception stays with it: when an authenticator or a middleware that uses a `RestClient` of its own lets a marked exception out, the outer POST is not sent again either, though it may not have been sent. That errs to the safe side, and nothing is built for it
- 2026-12-27 · phase 5 · The check: 839 tests, 15 s with the compile
- 2026-12-27 · phase 5 · `planted.py`'s F12 to F15 and F50 are found on d17149f, 54 s. By a script outside the tree, on the same commit, each new test that was not red before was seen red against a break of its own: 11 breaks, all found, 100 s
- 2026-12-27 · phase 6 · Built from 40e24c1. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 5 · behind 40e24c1: green, `before_push.sh guards`: 37,229, 127 (3 skipped) and 948 tests
- 2026-12-27 · phase 6 · Tests of the draft that changed because their rules are amended: `A_successful_response_without_a_body_stays_successful` has 204, 205 and HEAD in place of 200, 201 and 204 (H6), and `A_name_that_is_no_header_name_is_refused` is `A_name_that_is_no_header_name_is_dropped`, with the same rows and one more (H16). An empty 200 and 201 fail in `An_empty_answer_where_JSON_was_promised_fails`
- 2026-12-27 · phase 6 · Seen red first, 12 rows: the empty 200 and 201, malformed JSON without its bytes, the name that is none, and the upload under each type that is given
- 2026-12-27 · phase 6 · A 205 that has a body against the rules is still read, as today: only an empty one is taken as "no value". H6 speaks of answers without a body
- 2026-12-27 · phase 6 · The check: 889 tests, 14 s with nothing to compile, 18 s with it
- 2026-12-27 · phase 6 · `planted.py`'s F16 to F22 are found on d82cc90, 164 s, most of it waiting in the queue. By a script outside the tree, on the same commit, each new test that was not red before was seen red against a break of its own: 10 breaks, all found, 11 s
- 2026-12-27 · phase 6 · `test-remote` is two jobs now, `fuzzing` and `guards`, each with its own build; no limit is raised. Their tests are those of the one job, 36,724 + 675 and 67 + 407, and took 100 s and 87 s here on four processors. By push 1's times each should run about 7.5 minutes, 12 of 15 at 1.6 (an estimate; push 2 shows it). The floors are 32,450 + 600 and 50 + 360, together no less than the 33,000 and 400 before. It is the one job more that D11 allows, which the split of `others` did not use
- 2026-12-27 · phase 6 · `test_remote_ci_scope.py` changed with it: it reads the namespaces and floors of both parts, and holds that the floors together do not sink. The failures of `test_workflows.py` (44) and `test_register_sweep_3_acceptance.py` (23) on this PC have the same names on 40e24c1, without the split; the push run's `tools` job is their proof
- 2026-12-27 · phase 6 · Push 2 is due: `before_push.sh`, whole, runs behind the commit of this line, and the first session that finds it green pushes
- 2026-12-27 · phase 7 · Built from 9bc915f. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 6 · behind 9bc915f: green, `before_push.sh` whole: 37,229, 127 (3 skipped) and 998 tests, none failed, and the analyzers have no finding. Push 2 is made from it
- 2026-12-27 · phase 7 · Seen red first, for the draft's faults: K4 with both kinds of answer (N14), K5, K7, K9's two tests, K22, N13 and the answer on another connection than the handler's, 10 rows
- 2026-12-27 · phase 7 · An error reply takes its turn at the writer in the dispatcher and is written on the thread pool. J3 says "started on the thread pool"; started there altogether, such replies would pass each other, and `RunAsync_AnswersMalformedInputAndEndsAtEndOfInput`, a test of today, holds their order
- 2026-12-27 · phase 7 · The mark of J3's second point is a field of the connection and not a static one that names it: a handler of one connection that asks over another then keeps its own mark, and the other connection sees none
- 2026-12-27 · phase 7 · `A_message_behind_a_notification_waits_until_its_handler_has_ended` learns that its input was read from the answer to a request of the held handler itself (`HeldNotification`), which J3 delivers at once. F32 has two entries: the end fails an answer that waits, and a cancel leaves it, so that each half of K9 is seen red
- 2026-12-27 · phase 7 · The check: 904 tests, 15 s with the compile of a second, 22 s with 9 s of it. 25 runs of the three classes were green
- 2026-12-27 · phase 7 · The faults of `planted.py` for this phase, F26 to F32 and F51, are found on 0452aab, 129 s; most of that is tests that wait for their bound of 30 s. In the same build, by a script outside the tree, five breaks more, for the tests that were not red before: four were found. The fifth, an answer to a notification's handler that is held back in the queue, stayed hidden, because the test closed the input at once and the release five seconds after the end let the answer go. The test now waits for the answer first (e22b6ef), and the break is found
- 2026-12-27 · phase 8 · Built from e20b761. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · push 2 · Run 52021449603 on 9bc915f is green, 7.8 minutes after the push, none of it queue (https://github.com/darkraise/darkraise-framework/actions/runs/52021449603). At 1.6 times its time every job is inside its limit: `test-remote (fuzzing)` 12.5 of 15 minutes, `(guards)` 10.2, `aot-app` 11.3. So the mend of `HttpSite` and the tests of phases 4 to 6 hold on Linux and natively, and nothing is to be mended
- 2026-12-27 · phase 7 · behind e20b761: green, the guards of `before_push.sh`
- 2026-12-27 · phase 8 · Seen red first, 10 rows: K11 with and without a run, K12, K20 at the connection with both framings and five rows at the reader. J2 and J4 to J7 stood from the draft
- 2026-12-27 · phase 8 · J8: a request whose answer was read and waits behind a notification fails too when the connection is disposed: who disposes does not wait for a handler. The run itself goes on until its input ends, as before
- 2026-12-27 · phase 8 · J9: the mark is skipped at the very start of the input alone, also when it comes in pieces; one before a later message is still a parse error. F41 has two entries, one for each test of N15
- 2026-12-27 · phase 8 · The check: 923 tests, 22 s with 9 s of it compiling
- 2026-12-27 · phase 8 · The faults of `planted.py` for this phase, F33 to F42, are found on 23a5f91, 96 s. In the same build, by a script outside the tree, three breaks more, for the tests that were not red before and that no fault names (K14, K16, N16): all found. 15 runs of the three classes with the new connection and pipe tests were green
- 2026-12-27 · phase 9 · Built from fa05357. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 8 · behind fa05357: green, the guards of `before_push.sh`
- 2026-12-27 · phase 9 · Seen red first, 7 rows: another content type that is read, one that ends without an event, N17 and a 204 with a type. S2 and the check of the status stood from the draft. `ReadServerSentEventsAsync_RefusesAnotherContentTypeAndLeavesTheBody` went, because S1 is amended: `Events_of_another_content_type_are_read_and_an_end_without_one_throws` and N17's test are in its place
- 2026-12-27 · phase 9 · No fault of `N/Mcp` showed, so nothing is changed there. The helper program ends itself after a minute whatever a test does. The sample on coming back with `Last-Event-ID` stands in the remarks of `RestStreamResponseSseExtensions`; E6's test runs the same lines
- 2026-12-27 · phase 9 · The check: 937 tests, 22 s with 9 s of it compiling. The six tests of level `ci` were green in the real test project here, built on its own, before any `before_push.sh`
- 2026-12-27 · phase 9 · The faults of `planted.py` for this phase, F43 to F45, are found on 91ca76a, 13 s. In one build of the real test project, by a script outside the tree, 13 breaks more, one for each row V1 to V5, E1, E2, E4, E6, N18 and the silent 204, and two for E5: 12 were found, the six of level `ci` among them, so those were seen red here and not through `before_push.sh`. The 13th, a client whose timeout bounds no read, stayed hidden: the test's own token of 30 s cut the stream in its place. The test gives none now, and the break is found
- 2026-12-27 · phase 9 · Push 3 is due: `before_push.sh`, whole, runs behind the commit of this line, and the first session that finds it green pushes and then starts the two campaigns (Approvals 4 and 5)
- 2026-12-27 · phase 10 · Built from b84d426. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 9 · behind b84d426: red, one test of 37,229: `ManualClockGuardTests.The_framework_host_declares_one_manual_time_provider`, which allows the core tests one clock and found `ReadCounter` in `ServerSentEventsSiteTests`. Mended in 9120f59: `ManualClock` counts the timers it makes, and `ReadCounter` is gone; the guard is as it was. The guard's three tests on that commit and the event streams' tests are green. The rest of b84d426 was green: the halves, 127 (3 skipped) and 1,052 tests, the analyzers
- 2026-12-27 · push 3 · 9120f59, with phases 7 to 9. The campaigns started behind it: `net-sse` https://github.com/darkraise/darkraise-framework/actions/runs/52026378459, `net-jsonrpc` https://github.com/darkraise/darkraise-framework/actions/runs/52026383433
- 2026-12-27 · phase 10 · Test first: a build with the seams alone and today's behaviour had 28 of the new tests' cases red, one at least for each of Z1 to Z7 and N21. Green there: LastStatus with a history, the time of the destination, a destination that never answers, a start that finds no address, `PingException` in the watcher and `ProbePayloadTests`, whose class came from the draft whole
- 2026-12-27 · phase 10 · What a run finds stands in an object of its own, `TraceRun`, so that R9 holds also for a probe that comes back after the next start (R3 stays out: a stop in the first 870 ms still does not wait for it). Names are kept for a run and no longer for the life of the tracer: failures are kept too now, and a new start asks again
- 2026-12-27 · phase 10 · `HopInfo.IsDestination` is true for the lowest hop alone (R4 says "the destination is the lowest hop"); the hops beyond it stay in the list and get the one probe that they get today
- 2026-12-27 · phase 10 · Each probe of the tracer has a `Ping` of its own in place of one for each hop, because that of a stopped run could still be busy at the next start. `RouteTracer` and `PingWatcher` got a second internal constructor, whose sender is given the payload, for N21; `RouteTracingOptions.cs` changed in its documentation alone, as R1 asks
- 2026-12-27 · phase 10 · The check: 976 tests, 23 s with 10 s of it compiling
- 2026-12-27 · phase 10 · `planted.py`'s F46 is found on 613d8f0, 60 s. In one build more, by a script outside the tree, 17 breaks for the tests and rows that were green in the first build or were red there for another reason (N20, the awaits, the payload, the watcher's `PingException`): all found. 25 runs of the classes of routes, watches, awaits and event streams were green
- 2026-12-27 · push 3 · Run 52026372305 has not ended; `framework-aot (others)` in it is red: `McpServerProcessTests.A_call_cancelled_while_nobody_reads_its_progress_leaves_whole_messages` waits for its bound of 30 s, natively on Linux. The next session mends it before phase 11, as a commit of its own
- 2026-12-27 · push 3 · The red test is mended: `framework-jit` had it red too, at line 76, the wait for "cancelled" on standard error, so it is Linux and not the native build. Outside Windows .NET's console holds `lock (Console.Out)` over every write to standard output and to standard error (`ConsolePal.Unix.cs`, `WriteFromConsoleStream`): while the report is stuck the helper's `Console.Error` waits too, although the library has cancelled the call. No thread of the library is held, so the note's guess was wrong. The helper now writes that one line to descriptor 2 itself; the test, what it asks and its bound are as they were. The remarks of `RunStdioAsync` say what the console does to a tool. Not seen green on Linux here, where there is none: push 4 shows it
- 2026-12-27 · Noticed: a tool that logs to the console on Linux waits while the client does not read its standard output. A stream of our own on descriptor 1 would end that, but it would lose what .NET's does for a descriptor that does not block and for a closed pipe; so it is documented and not changed
- 2026-12-27 · phase 11 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 10 · behind c147168: green, the guards of `before_push.sh`
- 2026-12-27 · push 3 · Run 52026372305 has ended after 8.8 minutes, red in that one test alone, in `framework-jit` and `framework-aot (others)`; the other 12 jobs are green. Noticed: at 1.6 times its time the step `Publish the framework tests` of `framework-aot (remote)` takes 9.5 of its 8 minutes; it was slower than at push 2 and no file of this part is built in it alone. Push 4 shows whether it stays so. The campaigns still ran
- 2026-12-27 · phase 11 · Built from a593e5c. Test first: a build with the seams alone and today's behaviour had 26 cases red, one at least for each of Z8 to Z13 and N22. Green there: the four of `PingerTests` that no rule names, the names and addresses of `DnsHelperTests` but the hanging lookup, N19, the cancelled call of `ProxyService`, the names that only look like `localhost`
- 2026-12-27 · phase 11 · P3 is a class of its own, `ClosableLock`, because `Pinger` and `ProxyService` need the same: a disposal ends the waits at once and not only when the call inside is through, for a provider may never end. The call inside goes on and gets its answer. The turn is given on by the thread pool, so no caller's code runs in `Dispose`
- 2026-12-27 · phase 11 · X1: a tried proxy is known by its host and its port. X1 and X6 together: the exception of a provider is thrown on only when none gave a list in this call; with a list whose proxies are all dead it is the `InvalidOperationException`. A provider with only impossible ports has failed, like one with only 0.0.0.0
- 2026-12-27 · phase 11 · D3: a reverse lookup that is cancelled gives what one that fails gives, the address without a name (D1 is left out). The documentation of `ResolveHostnameAsync` names `SocketException`, which it throws today
- 2026-12-27 · phase 11 · F48 has two entries and F49 four, so that each test of their rows is seen red
- 2026-12-27 · phase 11 · The check: 1,024 tests, 23 s with 10 s of it compiling
- 2026-12-27 · phase 11 · The faults of `planted.py` for this phase, F47 to F49, are found on 9eff04a, 29 s. In one build more, by a script outside the tree, 14 breaks for the tests that were green in the first build, N19 among them: all found. 25 runs of the five classes were green
- 2026-12-27 · phase 11 · behind cb1b333: green, the guards of `before_push.sh`
- 2026-12-27 · phase 12 · Built from cb1b333. Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 12 · The floors, from push 3's run 52026372305, its one red test counted in: ssh 4,479, remote 3,992, others 5,096, whole 13,567; less a tenth 4,031, 3,592, 4,586 and 12,209, in place of 3,584, 3,196, 3,820 and 8,150. The floor of a whole run stands in macOS's step and in `ci.yml` too, and a tool test holds all of them equal: there 34 to 43 tests skip in the nightlies of master, so the margin holds. The floors of `test-remote` were set from the same counts in phase 6 and stay
- 2026-12-27 · phase 12 · The changelog's lines of all phases stood together in the order of the contract already: they stay, and "Added" has server-sent events, JSON-RPC, MCP and `OpenResponseAsync`, which had no line either. H3 to H5 are one entry since phase 4
- 2026-12-27 · phase 12 · The check: 1,024 tests, 25 s with 12 s of it compiling. The two tool tests of phase 3 are green but for `test_a41_bash_syntax_of_test_sh_is_valid`, as before; `test_workflows.py` fails in 44 places with the same names on a clean clone of cb1b333
- 2026-12-27 · phase 12 · Noticed, for Verify: `python tools/gates/start_gate.py` exits 1 here and on a clean clone of cb1b333 alike, for `src/Darkraise/Data/CLAUDE.md` and `src/Darkraise/Imaging/CLAUDE.md`, "not confirmed finished"; nothing of this part touches them
- 2026-12-27 · phase 12 · The two campaigns had not ended (they run until about 00:45 UTC). As D10 says for a run that has not ended, the first session that finds them ended takes them, as a commit of its own. Push 4 is due after that commit and a green `before_push.sh`, whole
- 2026-12-27 · phase 12 · behind 091771d: green, `before_push.sh` whole. Push 4 waits for the campaigns' ledgers and for what Verify's review mends
- 2026-12-27 · Verify · Owner's files: .superpowers/run/core-native.journal. `master` is not merged in: the parts of this programme stand on one another and the plan names gate 1 as known, as part 9's Verify did
- 2026-12-27 · Verify · The review of 9d3f56c..091771d by five reviewers and a judge: `evidence/review.md`, 46 findings, 44 confirmed (21 Medium, 23 Low, none higher), F108 refuted, F411 older than this work. Every Medium is mended, and of the Lows all that leave a test of ask 44 or a changelog line of ask 46 open
- 2026-12-27 · Verify · Test first: 26 cases were red on today's code, for F101 to F103, F203, F401 to F404, F501 and F502. The other new tests hold what was right already; `evidence/verify_clauses.py` breaks a clause for each of them, those that the reviewers chose among them (A1)
- 2026-12-27 · Verify · `Nothing_goes_out_once_a_cancelled_run_has_ended` waits by `WaitAsync` and no longer by `Task.Delay`, whose wait goes on elsewhere on .NET 10: it could not fail for its clause (F309). It asks what it asked. `A_cancelled_call_passes_no_provider_over` asks for the next proxy too (F408)
- 2026-12-27 · Verify · Owner choice 1 (H24 for every request that is not safe): shall a PATCH, and a GET marked as not safe to repeat, also stay unsent after a 300 to 303, though the table names a POST alone? — because H24's own reason, "the server says that it has dealt with the request", covers them, and an order can go out twice; not a POST alone; affects asked 46, H24, phase 5, `RedirectHandler.cs`, `CHANGELOG.md`
- 2026-12-27 · Verify · Owner choice 2 (small changes stay and are named): shall nine small changes without a row of the table stay? A redirect that leads nowhere is the response; no telemetry event for a redirect; URLs in the log are escaped; an exception of `ShouldRetry` ends the call; a `Retry-After` above 2,147,483,647 s waits `MaxDelay`; the first failed JSON-RPC send throws `IOException` around its failure; `Dispose` cuts a message under way; `IPinger` and `IProxyProvider` of the caller's may run off its context; a `HopInfo` made by hand has no status — because each follows from a rule that was approved, and the changelog names them all now; not taking them back; affects asked 46, `CHANGELOG.md`, `evidence/review.md`
- 2026-12-27 · Verify · The table's row P3, D3 says "it ends with an exception"; for a cancelled reverse lookup it is the address without a name, as the contract and the changelog say (F407). Row J3: the answer waits five seconds at the most once the other side has gone, and a handler still hangs whose request the other side answers only after it has asked something back (F302, F305)
- 2026-12-27 · Verify · F301: the list of running replies is tidied when it has doubled, and no longer at every message. No test measures that; the replies that a stuck output holds up still wait without a bound, which `deferred.md` 10 names now
- 2026-12-27 · Verify · `flows.md` has 107 rows, V7 and E8 are new (F503). F27 of `planted.py` named a text that phase 8 had changed, so the whole script had not run since; its text is mended, its clause is the same
- 2026-12-27 · Verify · `python tools/gates/fuzz_floor.py` cannot run on Windows (`signal.SIGKILL`): `evidence/fuzz_floor_here.py` runs the gate's own code with one listing of HEAD, 3 s
- 2026-12-27 · Verify · The quick check with the mends: 1,080 tests, 39 s with 10 s of it compiling. No file that the campaigns name is changed
