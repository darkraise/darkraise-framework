# Routing, watching, ping, DNS and proxies: today's code, the old contract, the draft

Read, not built or run. Paths are under `src/Darkraise/Net/`, tests under `tests/Darkraise.Core.Tests/Net/`.
"Runtime" is the public .NET 10 source, read for this review.
RT = `Routing/RouteTracer.cs`, PW = `Watching/PingWatcher.cs`, PS = `ProxyService.cs`, PM = `Models/ProxyModel.cs`.

## 1. The rules

| Rule | Real today | Who notices | Size (draft; smallest) | Verdict |
|---|---|---|---|---|
| R1 | Yes, bad. RT:206-210: with `ContinuousMode = false` the destination hop loops with no delay, a ping flood until `StopAsync`. The other hops never end. | Only who had it | rewrite; 6 lines | **fix**: a hop ends once the destination has answered; `StartAsync` disposes the old `_cts`, because RT:76 returns early |
| R2 | Yes. RT:227: one `PingException` (no route) ends the hop for good | Only who had it | rewrite; 5 lines | **fix**: catch it and count a lost probe |
| R3 | Partly. RT:156: a stop in the first 870 ms returns before the probes end; a restart at once can lose hops. | `Dispose` would block up to `TimeoutMs` + 1 s | rewrite | register |
| R4 | Yes. RT:38 lists every hop up to `MaxHops`, each beyond the destination as `IsDestination`. RT:279 keeps the first hop that answered, not the lowest. | Everybody who reads `Hops` | rewrite; 1 line for the lowest | **fix** the lowest; register the listing, it needs a decision |
| R5 | Yes. `HopInfo.cs:70` reads `Stats`: always `Unknown` without `LogPingHistory`, and an old entry with it. | `GetDisplayName` says "Request timed out" as written | 2 lines | **fix** |
| R6 | Yes. RT:261: no name when the first probe was lost; the old name stays with a new address | Only who had it | 40 lines; 8 | **fix**: look up on each change, keep failures in `_dnsCache`. No cap of 1,024. |
| R7 | `LastUpdatedAt` is set once (RT:158). `BestRtt` is `long.MaxValue` before a reply. | Who tests for `long.MaxValue` would show "0 ms"; `[Obsolete]` breaks strict builds | 25 lines; 1 | **fix** `LastUpdatedAt`; the rest: documentation only |
| W1 | Yes, on Linux without raw sockets: a payload is refused with `PlatformNotSupportedException`, and the watcher (PW:113) and every hop die in silence. | Only who had it | 33 lines + 2 calls | **fix**: take `ProbePayload`; see 3.2 |
| W2 | Hardly. Both loops report after their last delay, and the reports are live objects. | An extra report | 40 lines | leave out |
| W3 | Tracer: yes. Two starts, or `Dispose`, while the name resolves (RT:64) leave a run that nobody stops. Watcher: only two threads at the same instant. | Only who had it | rewrite; 12 lines | **fix** the tracer: a flag, and `_disposed` read again after the lookup, under one lock. Watcher: leave out |
| P1 | A blocking `Ping` beside a `PingAsync` of the same UI thread deadlocks (`Pinger.cs:21`, `:72`). Other callers only wait. | Nobody | 130 lines; 2 awaits | **fix** by N1; register "callers wait for one another" |
| P2 | 0 attempts: `DivideByZeroException`. Negative: 0 ms without a ping. | Who passes it | 2 lines | leave out, a caller's bug |
| P3 | Yes. `_lock.Dispose()` (`Pinger.cs:109`, PS:163): runtime drops the waiters, so a waiting call never ends at shutdown. | Only who had it | rewrite; 6 lines | **fix**: do not dispose the semaphore; PS checks a flag after the wait |
| D1 | Yes: a cancelled call says "Cannot resolve host" or gives null | Who uses a token as a timeout: `TryResolveAsync` would throw, not give null | 95 lines | register |
| D2 | Yes. `DnsHelper.cs:88` throws `SocketException`; documented is `ArgumentException`. | Who catches `SocketException` today | 6 lines | register; correct the documentation now |
| X1 | Yes, worst of the area. PS:42-54 never ends when no proxy answers a ping (ICMP blocked), and keeps asking the sites. | See 2.1 | rewrite; about 15 lines | **fix**, with another bound than the contract's |
| X2 | A failed provider is gone until `Reset`, as documented there. | Each call would ask dead sites again, up to 30 s each | rewrite | register; PS:90 should name `Reset` |
| X3 | Deadlock of `Reset` (PS:148) on a UI thread during a fetch | Nobody | rewrite; awaits | **fix** by N1; register "Reset waits for a fetch" |
| X4 | Yes. PM:28: `WebProxy` throws `UriFormatException` for an IPv6 host that `TryParse` took; it leaves `GetNewProxyAsync` | Text of IPv6 only | 4 lines | **fix**, take the draft's `UriHost` |
| X5 | Only with `maxPing` of 99,999 or more | Who means "any ping" | 1 line | leave out |
| X6 | Yes. PS:107: a custom provider that throws is asked again by each call and the others never | See 2.2 | 10 lines | **fix**, in another form |
| X7 | Port 70000 from two JSON providers: `WebProxy` throws out of the call | Nobody | 150 lines; 1 | **fix** in PS:109, a port filter for all providers |
| X8 | Cosmetics: a dead entry costs one ping | `TryParse("proxy:3128")`, a usual intranet proxy, would fail | 30 lines | leave out |
| X9 | `localhost.`, `x.localhost` and `10.0.0.1.` pass the documented SSRF check (PM:90) | Nobody | 35 lines; 4 | **fix** these three; register the IPv6 ranges and full-width digits |
| X10 | Yes: SOCKS entries come back as HTTP proxies | Nobody | 1 word | **fix** |
| X11 | Unused options, true | Strict builds | 10 lines | leave out `[Obsolete]`; register the unused options |
| N1 | Yes, see P1 and X3 | See 2.3 | 38 awaits | **fix**, two of them with `ConfigureAwait(true)` |

## 2. Faults of the contract and the draft in what would be kept

1. X1 "asks each provider at most once" breaks a provider that gives one proxy per request, as the built-in `GimmeProxyProvider`
   does. With that one alone, a call would fail at the first dead proxy; today it asks on. Better bound: the call ends when a whole
   round of the providers brought no proxy that it has not tried.
2. X6 with today's removal would take a provider away until `Reset` for one passing error. Today the next call simply works. Pass it
   over for this call, keep it, and rethrow when no provider gave a list.
3. N1 and `IProgress`: `PollResultsAsync` of both classes reports on the caller's context today (RT:112, PW:155). The draft reports
   from a pool thread (draft `RouteTracer.cs:138-145`, `PingWatcher.cs:131-137`). `Progress<T>` hides that; an own `IProgress<T>` that
   touches a window breaks. `ConfigureAwait(true)` satisfies CA2007 and keeps today's behaviour.
4. Draft `RouteTracer.cs:387` and `:405` keep the faults 3.1 and 3.2. `ScriptedRoute.FromRouter` gives a router's answer a time,
   which the system does not, so the tests hide the first.
5. Draft `RouteTracer.cs:169`: `Dispose` blocks up to six seconds by default; today it returns at once.
6. Draft `ProxyTable.Parse` lets DNS names into the two table providers, which take IPv4 alone today.
7. Draft `ProxyService.cs:241`: each call asks every dead provider again.
8. Draft `RouteTracer.cs:196`: `TraceRun` owns two token sources and is not `IDisposable`. CA1001, an error here, may ask for that.
9. No certain compile error found by reading; nothing was compiled.

## 3. What the old review missed

1. **Every router shows 0 ms.** Runtime sets `RoundtripTime` to 0 for every status but `Success` on Windows, and on the usual path on
   Linux. RT:273 records that 0, so `LastRtt`, `BestRtt`, `AvgRtt` of all hops before the destination are 0. Fix: time the probe with
   `Stopwatch` when the status is not `Success`. 4 lines.
2. **`TimeExceeded` is not known.** Where the system pings through its own program (W1), runtime reports a router as
   `IPStatus.TimeExceeded`, not `TtlExpired`. RT:250 counts it as lost. W1 alone would give a trace without routers. Fix: one more value.
3. **A restart keeps the old destination.** `StartAsync` does not reset `_destinationReachedTtl` and `_hops` (RT:20-22). After a route
   change the real destination is probed once and never again. Fix: 2 lines. The draft cures it; no rule names it.
4. **The token does not end a reverse lookup.** Runtime reads it only before the lookup begins, so `DnsHelper.cs:29` and `:103` wait for
   the system, against their own comment. Fix: `.WaitAsync(cancellationToken)`; the same result, only sooner.
5. RT:189 warns of no hop that fails in the first 870 ms: RT:168 has removed its task by then.
6. A service built before its providers are registered stays empty until `Reset`; PS:90 names the registry only.
7. Small, register: a watch of `0.0.0.0`, of a target without a host, or with a payload over 65,500 bytes ends in silence.

## 4. Can the draft be taken in parts?

Yes. The draft's `Http`, `JsonRpc`, `Mcp` and `Sse` use only `NetConstants.DefaultUserAgent` and `DefaultPooledConnectionLifetime`,
which do not change.

`Net/.editorconfig` with CA2007 forces **38 awaits in 13 files** here: `RouteTracer` 11, `DnsHelper` 5, `ProxyService` 5, `PingWatcher` 5,
`HttpProxyProviderBase` 3, `Pinger` 2, the seven providers 1 each. To leave this area alone, put the file into `Net/Http` instead;
`JsonRpc`, `Mcp` and `Sse` have no bare await today.

- **Take whole:** `Watching/ProbePayload.cs`, `ProbePayloadTests.cs`, `Net/.editorconfig`.
- **Take in part:** `Routing/HopInfo.cs` (`LastStatus`), `Models/ProxyModel.cs` (`UriHost`, `ToString`, the three names of X9),
  `ProxyScrapeProvider.cs` (one word), `HttpProxyProviderBase.cs` (all of its diff is awaits).
- **Write small on today's file, not the draft's:** `RouteTracer.cs`, `PingWatcher.cs`, `ProxyService.cs`, `Pinger.cs`, `DnsHelper.cs`.
- **Awaits only:** the other six providers.
- **Leave as today:** `IPinger.cs`, `IProxyProvider.cs`, `NetConstants.cs`, `ProxyServiceOptions.cs`, `ProxyProviderRegistry.cs`,
  `PingWatchResult.cs`, `RouteTracingOptions.cs` (documentation alone); do not add `ProxyTable.cs`. The draft does not touch the others.

`LibraryAwaitTests` needs new internal members for four of its eight tests: `ProxyService` (list of providers), `RouteTracer` (send,
lookup, clock), `DnsHelper` (`DnsLookup`), `Pinger` (two delegates). The `PingWatcher` test needs only an optional clock. The other three
need nothing here. A test of `PollResultsAsync` must expect posts (2.3).

## 5. Tests

The draft changes one test file of today in this area, `Watching/PingWatcherTests.cs`, and only adds to it.
`RouteTracer`, `Pinger` and `DnsHelper` have none today, so a test there needs an internal constructor first.

| Fix | Tests of the draft |
|---|---|
| R1 | `RouteTracerTests.A_trace_that_is_not_continuous_ends_when_the_destination_has_answered`, `..._waits_for_every_hop_before_the_destination` (both with `maxHops` and other timer counts) |
| R2 | `RouteTracerTests.A_probe_that_fails_counts_as_lost_and_the_hop_goes_on`, `PingWatcherTests.A_ping_that_is_not_sent_counts_as_lost_and_the_watcher_goes_on` |
| R4 | `RouteTracerTests.The_destination_is_the_lowest_hop_that_it_answered` (without its lines on the listing) |
| R5 | `RouteTracerTests.LastStatus_is_that_of_the_last_probe`, `HopInfoTests.A_hop_whose_last_probe_timed_out_says_so_in_place_of_a_name` |
| R6, R7 | `RouteTracerTests.A_name_is_looked_up_also_when_the_first_probe_had_no_answer`, `The_name_of_an_address_that_the_hop_no_longer_has_is_not_kept`, `LastUpdatedAt_moves_with_every_probe` |
| W1 | the four of `ProbePayloadTests` |
| W3, 3.3 | `RouteTracerRunTests.A_second_start_is_refused_while_the_first_resolves_the_destination`, `A_tracer_disposed_while_it_resolves_the_destination_starts_nothing`, `A_stopped_tracer_starts_again_and_forgets_the_old_destination` |
| P3 | `ProxyRotationTests.Dispose_ends_the_calls_in_progress_and_refuses_later_ones` (its waiting call) |
| X1, X6 | `ProxyRotationTests.A_call_that_finds_no_proxy_asks_each_provider_once_and_fails`, `A_provider_that_throws_has_failed_and_the_next_one_is_asked` (counts change with 2.1 and 2.2) |
| X4, X9 | `ProxyModelTests.A_parsed_proxy_becomes_a_web_proxy_and_its_text_reads_back`, `Brackets_that_a_host_has_already_are_not_doubled`, the first four rows of `Names_below_localhost_and_special_ranges_are_reserved` |
| X10 | `ProxyParsingTests.ProxyScrape_is_asked_for_http_proxies_alone` |

Without a test in the draft: 3.1, 3.2, the context of a report (2.3), one proxy per request (2.1), that tracer and watcher send
through `ProbePayload`, a bad port from a custom provider.

## 6. Users in this repository

None in `src` or `samples` outside `Net`. `docs/guides/samples.md` shows `AddProxyService`. Two acceptance files of the core tests:
`m2-merge-review-fixes` (`ProxyService`, `HttpProxyProviderBase`) and `net-mailing-api-defects` (`PingWatcher` with its internal
constructor of two parameters, the providers).
`Crawling/Policy/CrawlPolicy.cs:158` has its own copy of the reserved-address check and does not call `ProxyModel`.
