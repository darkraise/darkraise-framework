# The panel on plan.md, 2026-12-26

## The findings (one reviewer: requirements, design, feasibility, verification, risk)

`W` is this folder. Phases are those of the plan as the reviewer read it, with 12 phases. Every test named under "There" and in `planted.md` was found at its level.

- F1 [High] [requirements] "What a caller can notice", A5; contract.md "**Breaking.** marks what a caller can notice": rules that change what a caller of the released code sees have no row, no "Breaking." and no "Changelog:" words. A2: `AddHeader("accept", x).AcceptJson()` sends one value where two go out today. H7: a request
  `Timeout` of zero throws where today it gives a failed response (`CancelAfter(0)`, `RestClient.cs:292-299`). H12, H13: no exception for `utf-7`, and `Content` loses U+FEFF. H18: another `ErrorMessage` for a timeout. R5: `LastStatus` is always `Unknown` today without `LogPingHistory` (`HopInfo.cs:70`). P3, X4, X7, X9, X10, R2,
  R6, R7, R9, R10, W1 likewise; J4, J5, J8, S2 are unmarked though "What a caller of today's code can notice is marked all the same" — they ship without a changelog line or a decision, and A5 fails at Verify or is waved through; `work_check.py:175` asks the changelog only for rules that have words
- F2 [High] [feasibility] Phase 3 ("about 70 KB", session 2 with phase 2): three unrelated deliverables: the counterparts (`HttpSite`, TLS in `LoopbackServer`, `ChildPeer` with two helper modes, a proving test each), the fuzz targets' sources, and the split of the native build across the project, the workflow and four pinning tests. The files
  it names are about twice its figure even when the two big ones are read by a tenth — it does not fit one go behind phase 2, and push 1 with every later phase waits on it — evidence, bytes: `portable-tests.yml` 88,878; `test_workflows.py` 156,735; `test_testing_framework_qa_acceptance.py` 18,019; `test_remote_ci_scope.py` 15,671;
  `docs/guides/ci.md` 15,750; `RestClientStreamTests.cs` 15,370; `McpServer.cs` 14,224; `LoopbackServer.cs` 7,944; `CoreTestsPartsTests.cs` 6,420; `Darkraise.Core.Tests.csproj` about 7,000
- F3 [High] [verification] Gates, "Known": gates 6 and 13 are named nowhere, though both apply (gate 13: "changes … under `src/Darkraise/` outside `src/Darkraise/Data/`"; gate 6's paths hold `.github/workflows/*` and `tests/assets/verification/*`). Part 8 put them, with gate 4's hours for all Remote targets, on "the programme's last branch",
  which by the roadmap is this part's; the plan answers for gate 4 alone, with "question 1 decides", and question 1 is how the branch lands — scene budgets, corpus run and fuzz hours fall between the parts: no gate row, no Approvals line, so an auto run cannot start them and the report has no row for them
- F4 [Medium] [feasibility] Phases 1, 3, 9: the tests of level `ci` lie under `tests/Darkraise.Core.Tests/Net`, so the quick check compiles and runs them, but the helper is copied beside the real test program only (`Darkraise.Core.Tests.csproj:88-93`). Nothing says how they stay out of `tools/net-check.sh` — from phase 3 on the check is
  red, or the tests skip there, which A4 forbids
- F5 [Medium] [design] contract.md H24, the interface `RedirectHandler.WasAnswered`: the mark is an option of the `HttpRequestMessage`, and `RetryPolicy` never sees that message when a step throws. "To a host that is down" ends as an `HttpRequestException`, and the policy has only the exception — T16 and F15 cannot go green by the
  contract as written; phase 5 has to design the channel — evidence: the draft's `RetryPolicy.cs`: "catch (HttpRequestException ex) when (canReplay && (safeToReplay || WasNeverSent(ex))) { }", public signature `ExecuteAsync(RestRequest request, Func<Task<HttpResponseMessage>> action, …)`
- F6 [Medium] [design] contract.md X1: the bound is "a whole round of the providers brought no proxy that this call has not tried". `GimmeProxyProvider`, which `AddProxyService` registers, gives another proxy each time, so where pings are blocked every round brings a new one: the search still never ends and asks the site once a round;
  Z10 and F48 test the two halves apart and stay green
- F7 [Medium] [design] contract.md J3 items 1 and 2; K3, K4: item 1 promises that the notifications before an answer are handled "when `SendRequestAsync` returns". Item 2 completes at once the answer to a request that a running notification handler sent, and the notifications before it wait behind that very handler — for such a request partial
  results arrive after the answer; no row, gap or remark asks for it to be tested or said
- F8 [Medium] [design] row H2: the remedy "who needs the key at the second host: `WithAuthenticator` there" contradicts H2.2, by which every authenticator's headers stay behind at another origin; the way that works is `AddHeader` or `DefaultHeaders` (H2.5). The "After" cell also holds only for a key an authenticator wrote — the owner decides
  question 2 on a wrong way out, and a key in `DefaultHeaders` still goes to any host although the row reads as mended
- F9 [Medium] [feasibility] Phases 4, 5, 6 ("75", "70", "75 KB"): by the plan's own measure each is over 75 KB before `HttpSite`, the rows to write and `planted.py`; phase 6 also answers for 21 rules, 10 faults and a push — evidence, bytes of the draft: phase 4: `RestClient.cs` 30,577 + `RestClientOptions.cs` 5,976 + `RestRequestBuilder.cs`
  6,653 + `RedirectHandler.cs` 5,253 + `RedirectHandlerTests.cs` 13,582 + `RestClientRedirectTests.cs` 10,649 + `RestClientUrlTests.cs` 5,034 + `LoopbackServer.cs` 7,944 = 85,668. Phase 5: 79,281. Phase 6: 76,584
- F10 [Medium] [verification] Phase 1's check: `--trial` reads the fixed file `artifacts/net-check/tests.log`, which every run of the quick check truncates; the throw-away trials and the check's own first command both overwrite the trial's log — the check passes with "0 failed tests" whatever `trial.md` names (`work_check.py:209`,
  `remote-check.sh:78`)
- F11 [Medium] [feasibility] "Not tried", phase 8 ("The full pipe of K13 is a real one"), F34: whether a real pipe cuts a frame at a cancel is not on the list and not tried, though `draft-protocols.md` 7.1 names it. If the system's pipes write a frame whole whatever the token, K13's wire test and V3 cannot go red, and `planted.py` fails on F34
- F12 [Medium] [verification] A7, phase 12, Known: the hour counts for gate 4 only once it is taken into the store's ledger and committed (`tools/fuzz/run.py take <artifact dir>`; `fuzz_floor.py:57,99` reads `campaigns.jsonl` by code hash); the plan has neither step, and no push after the last one to carry that commit
- F13 [Medium] [requirements] "Each row is a decision of its own; question 2 can take any of them out": the rows are not independent. H24 is built on H2's handler, and H2 is the handler the draft comes in with (D8); T5, L1 and B9 name the redirect too. The counts in D1, A1, A2 and the gate `work_check.py --phase 12` assume all rows and
  question 3 — a "no" to H2 with H24 kept cannot be built, and the plan does not say which rows fall together or who edits the tables
- F14 [Medium] [verification] flows.md, HTTP: no row sends a request through `RestClientOptions.Proxy`, though `ProxyService` exists to feed it and H2 adds a rule on `Proxy-Authorization`; `LoopbackServer` could play a plain proxy; D7 names only "proxies that need a password" as unproved
- F15 [Medium] [verification] Q7, Q17: no row fails a TLS handshake (a certificate that is not trusted or of another name): its status 0, its `ErrorException`, and whether a POST is replayed (`WasNeverSent` knows only name and connection errors, `RetryPolicy.cs:98-99`)
- F16 [Low] [verification] Gate "Quick check of the Remote module" 60 s, phase 1 "runs once and takes what it took", phase 12's check: the script rebuilds its library when any file of `src/Darkraise` outside the module is newer (`remote-check.sh:35-37`); these runs take 96 to 108 s, over the budget and over A9
- F17 [Low] [verification] R1, Z1: a hop ends only "once the destination has answered", so a trace to a destination that never answers still probes every hop for ever, and no row has that case; the changelog's words promise more than the rule
- F18 [Low] [verification] A4 names no command or log that shows "no test of level `wire` or `ci` was skipped": the quick check's output drops the skip lines (`remote-check.sh:80`), and `work_check.py:64` gives a level to a whole file by a name in it
- F19 [Low] [design] H2 items 1, 2, 5: one verb says both things: "`Authorization` and `Proxy-Authorization` go at every step" (are taken off), "`Cookie`, `Host` … go too" (taken off), "Every other header goes along" (is sent), and F3 "`Authorization` goes on to the next step" (is sent) — a fresh session can read the rule backwards
- F20 [Low] [requirements] deferred.md, H16: two things the notes said to register are in no item (A1, the public constructor; `draft-network.md` 3.6, a service built before its providers), and H16's changelog words name `Content-Type` alone though the rule moves every content header

## The rulings, and what was changed

One judge ruled on both readers' findings together; S1 to S17 are the second reader's, in `reader-2.md`. All 37 are confirmed, none refuted. The findings above are held against the plan as it was; the phase numbers and texts in them are the old ones.

| Finding | Severity | What was changed |
|---|---|---|
| F1, S8 | High | Each rule of `contract.md` has changelog words and a row in the plan's table, or says **Unseen.**; `work_check.py` demands it; the table grew by the rows H20, H18, A2, H11 to H15 with H25, L1 to L4, C2, J3, J8 with J10, J4 with J5, J7 and J9, S2, R2 to R10 with W1, P3 with D3, X4 to X10 |
| F2 | High | Phase 3 keeps `HttpSite`, TLS and the split; `ChildPeer` and the helper's modes go to phase 9, the fuzz targets' sources to phase 2 |
| F3 | High | Gate 13 has a row and Approval 6; gates 4, 6, 10 and 14 one nightly of the branch, Approval 7, started at the end and not waited for; D10, question 1 and "Known" say so |
| F4, S10 | Medium | `Darkraise.Net.Dev` leaves out `ChildPeer.cs` and `**/*ProcessTests.cs`; `work_check.py` demands the name; a missing helper fails and never skips |
| F5, S7 | Medium | H24: the mark goes on the message, and into the `Data` of an exception; `RetryPolicy` asks both in one place |
| F6, S2 | High | X1: nothing tried twice, a provider without anything untried is left alone, none is asked more than ten times; Z10, F48 |
| F7, S14 | Medium, Low | J3.2 and its remarks say that partial results come after such an answer; N24 |
| F8 | Medium | Row H2 and question 2: the way out is `AddHeader` or a call of its own; keys in `DefaultHeaders` and `AddHeader` still go along |
| F9, S9 | Medium | L0 to L4 and C1 went to phase 2; phases 4 to 6 name the members of `RestClient.cs` they read; J8 and J10 went from phase 7 to phase 8, which has room; new sizes, of what a phase reads and writes |
| F10 | Medium | The trial's log is copied to `trial.log`, which `--trial` reads; a missing or cut one fails |
| F11 | Medium | Phase 1 tries whether a pipe cuts a frame; F34 and K13 follow what it finds |
| F12, S12 | Medium | The campaigns start behind push 3; phase 12 takes them into the ledger before push 4; A7 reads the gate's own script |
| F13 | Medium | Question 2: a no to H2 takes H24 along and changes T5, B9 and L1; the tables change before phase 1 |
| F14, F15 | Medium | Q18, a plain proxy; Q19, a certificate that is not trusted |
| F16 | Low | `--list` first; a guide is no reason to build a library; A9 |
| F17, S5 | Low | R1's changelog words and documentation; Z1 has the destination that never answers |
| F18 | Low | A4 names the command and the logs |
| F19 | Low | "Removed" and "sent on" throughout |
| F20 | Low | `deferred.md` names both; H16's words name content headers |
| S1 | Medium | H24: only a step that turns the POST into a GET sets the mark; 307 and 308 set none; N23, F50 |
| S3 | High | H16: no given type replaces that of a multipart body that has its boundary; B3, F20 |
| S4, S11 | Medium | J1 and J3 rewritten: a queue without a bound, a dispatcher that waits for no write, answers let go five seconds after the end; K7, K22, F51; phase 7 names the four tests |
| S6 | Medium | Phase 3: `Git/PlatformTests.cs`, and `CoreTestsPartsTests` demands the platform line of every part |
| S13 | Low | H1 looks at the request's own list before .NET drops a broken name; N9 |
| S15 | Low | S1 and E6: a 204 and a missing type |
| S16 | Low | Phases 10 and 11: scripted senders and providers yield and are bounded |
| S17 | Low | Phase 1 names `RecordingResolver.cs` |

Added by the judge, missed by both: `RunAsync` also waits for its replies to be written. J1 says so now, and that the token or `Dispose` ends it (K15).

The judge asks for one further round: design, on J1 with J3 and on H24's mark; feasibility, on the new sizes of phases 2 to 6 and 9. The second round below read the plan with all of this changed.

## The second round (one reviewer: design, feasibility)

It read the plan with the changes above. None of its findings is a Blocker or High. Behind each stands the mend that was put before the judge.

- T1 [Medium] [design] J3.3 and J3.4, K22, row J3: the five seconds let a queued answer go only after the input has ended. While the other side stays, a notification's handler that waits for an answer without the mark (`ready = SendRequestAsync("initialize")` sent outside, `await ready` in the handler, a peer that sends the notification
  before its answer) stalls the dispatcher for good. The draft cannot stall here, and the row promises "it gets its answer".
  Mend: forbid it by name. J3.4 and the remarks of `OnNotification` and `SendRequestAsync` say that a handler may wait for the answer to a request it sent itself, not for one that was sent elsewhere, and that a token ends such a wait; the row J3 says "that asks back itself". Not the five seconds for an open input too: every handler slower
  than that would then lose the order that item 1 promises, without a word, and each answer would need a timer of its own
- T2 [Medium] [design] H24 with H10, T16, phase 5: the mark does not reach the policy when a response middleware throws a connection or name error of its own: the handler has returned by then. The POST is sent again, with or without a redirect; today too.
  Mend: `RestClient.SendAsync` puts `WasActedOnData` into every `HttpRequestException` that is thrown after the transport has given a response; T16 gets that case; row H24 says it
- T3 [Low] [design] H24: a `RetryPolicy` used alone, over a caller's own `HttpClient`, gets neither mark.
  Mend: the remarks of `RetryPolicy.ExecuteAsync` say that only the redirects of a `RestClient` are seen
- T4 [Medium] [feasibility] Phases 4 and 5, also 6 and 9: the sizes hold what the phases name and leave out `HttpSite.cs` and `LoopbackServer.cs`, which their `wire` tests need.
  Mend: phase 3 writes at the head of both files what a test may call, under 1 KB each; phases 4 to 6 and 9 read those heads; Q7 and Q19, which need no rule of phase 4, become phase 3's proof that TLS works
- T5 [Medium] [feasibility] Phase 11, C2: 16 of the 38 awaits are in `RouteTracer.cs` and `PingWatcher.cs`, which phase 11 does not name; the five await tests of the draft need internal members that only its rewrites have; section 4 of `draft-network.md`, which says both, is not in what the phases read.
  Mend: phase 10 does the awaits, the two await tests and N20 (`PollResultsAsync`) for the two files it mends anyway; phase 11 the rest and the guard; both read section 4; the head of `contract.md` names the four internal members
- T6 [Low] [feasibility] Question 3: with a no, phase 12 follows phase 9 at once, and neither push 3's run nor the campaigns have ended.
  Mend: question 3 says that phase 12 then reads push 3's run, and Verify takes the campaigns with the fifth push
- T7 [Low] [verification] A4: the real test programs write `skipped <name>`, not `skip <name>`.
  Mend: `grep -E '^(skip|skipped) '` over all three logs
- T8 [Low] [feasibility] Phase 1: nothing says what to do when `take_draft.sh` ends with 1 because parts 9 to 11 changed the same lines, nor that `trial.md` needs `git add -f`.
  Mend: phase 1 says both; phase 2 no longer speaks of merging by hand

The judge confirmed all eight, and found three more in what the first round had changed. No further round.

| Finding | Severity | What was changed where it differs from the mend above |
|---|---|---|
| T1 | Low | As above; the changelog words narrowed too; no code of this repository waits that way |
| T2 | Medium | A 429 without the mark stays free of it, because it says that the server did nothing; F15 became "`RetryPolicy` does not ask for the marks", so that it breaks every test of T16; the changelog words became wider |
| T3, T8 | Low | As above |
| T4 | Medium | As above, and H19 went to phase 2, where phase 5 needed the room |
| T5 | Medium | As above; `DnsLookup` comes in phase 10, and the two await tests lose their `PollResultsAsync` |
| T6 | Low | As above |
| T7 | Low | The pattern finds the words behind the job and the time that CI puts before each line |
| C1 | Medium | A nightly writes no ledger: D10, question 1 and "After the report" name what closes gate 4, and that gate 14 is read first |
| C2 | Low | Z10 counts the questions; the script throws only far above ten |
| C3 | Low | J3.2: the mark belongs to one connection |

After the panel, at the approval on 2026-12-26, the owner left the nightly out. F3 and C1 speak of it as Approval 7; it stands in `deferred.md` 16 now, as only the owner's.
