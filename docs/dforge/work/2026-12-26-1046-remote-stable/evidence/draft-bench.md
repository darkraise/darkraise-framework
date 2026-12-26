# Draft of part 11: the benchmark rows (ask 18, R7(a), R7(c), R24)

"Draft" is 2bb72eac8, "contract" the old one, "source" OpenSSH's own C code at tag V_10_6_P2 (read for this page). Nothing was run.

**State.** The harness is built (part 4): `openssh_bench.py` holds ALL six operations today, those of the new rows included, and `run.py` knows `ssh`, `cpus` and a null `bar`. The draft adds only the managed side, nine table entries, id lists and README text. Its benchmark files have not changed since its parent, so those hunks apply; only `test_nightly_sweep.py` differs.

## 1. Rows

All: native `openssh`, `compare: exact`, `gated: false`, unit ms per pass, ratio = managed / native.

| Id | One timed pass | Bar | CPUs | Alloc per |
|---|---|---|---|---|
| today `remote.connect-ed25519` | 10 times: connect, check host key, log in, run `true`, disconnect | 1.25 (R7(c)) | 1 | connection |
| today `remote.connect-mlkem` | same, ML-KEM | null | 1 | connection |
| draft `remote.sftp-{download,upload}-{aes256gcm,chacha20}` (4) | connect, move 1 GiB into a new file, disconnect | 1.1111 (R7(a), 0.9 of the rate) | 2 | 32 KiB |
| draft `remote.keystroke` | 1,000 times: write 1 byte, read its echo; terminal open before | null | 1 | round trip |
| draft `remote.channels` | 32 commands at once, `head -c 4194304 <payload>`, each into its file; connection open before | null | 1 | 32 KiB |
| draft `remote.rekey-{curve25519,mlkem,nistp256}` (3) | 128 turns: write a line, read 1 MiB; both sides rekey at 1 MiB | null | 1 | key exchange |

- 5 rounds, each a new process per side with 1 warm-up and 5 timed passes: 25 timed passes a side. `ratio` = median over median, `spread` = lowest and highest round ratio (`run.py:819-827`).
- Judging: over the bar prints `over 1.11x (not gated)` and the run stays green. Only an `error` makes it red (`run.py:1225`).
- R7 asks only for the connect and SFTP rows. R24's "remaining ones" are listed nowhere (spec:172): keystroke, channels and rekey are the contract's choice.
- Known result (part 4 `verify.md:37`, run 51335449967): ed25519 338.5 against 1,221.1 ms, ratio 0.277; mlkem 0.280. No SFTP run is recorded.

## 2. One row, end to end

1. `run.py` builds the native once (`python3 openssh_bench.py build`): the tarball pinned in `tools/remote/compose.yml` (10.6p2, SHA-256 checked); limit 600 s.
2. The first ssh row calls `serve`: a folder in `/dev/shm`, two fresh Ed25519 keys, 1 GiB of random payload, `sshd` as the runner's user on `127.0.0.1:<free port>` under `timeout 2700`, on the CPUs below the two highest (`server_cpus`, :236). One server for all rows.
3. Per round (odd: managed first, even: native first) `taskset -c <cpus> <side> … ssh-connection.json`; 300 s a side, 280 s each OpenSSH program.
4. Both force the host key `ssh-ed25519`, one key exchange, one cipher. Both ciphers are AEAD, so no MAC is chosen. No compression, no keep-alive.
5. Bytes: each side hashes, untimed, what its LAST timed pass left (SFTP: the whole file must equal `payloadSha256`); `run.py` compares the two, and each round with round 1.
6. `stop` always runs (`SshServer.__exit__`).

## 3. Fairness

| Id | Sev | Unfairness, in whose favour | Mend |
|---|---|---|---|
| B-1 | Medium | **The connect bar cannot fail.** At 0.277 the module could become 4.5 times slower and pass. `ssh`'s 122 ms hold its process start, and `ssh` sets TCP_NODELAY only after the login (source `clientloop.c:1640`; the call in `ssh.c:1334` comes before the socket exists), the module at connect (`DirectRoute.cs:165`). Favours us | Keep the spec's bar, say that it guards nothing, compare `managedMs` with the kept ledger line |
| B-2 | Medium | **The SFTP rows contain that head start**, 88 ms a pass. At the spike's ChaCha20 `sftp` rate (547 MiB/s, 1.87 s a pass) that is 4.7 %: a data rate of 0.86 passes a bar meant as 0.9; the faster the cipher, the worse. Favours us; the README names it without a size | No code: also report `(managed - c_m) / (native - c_n)`, with c = a tenth of the `connect-ed25519` medians of the same run |
| B-3 | Medium | **`sshd` is the common limit.** It does the same cipher work as `ssh`, so a faster client still shows about 1, and what a client burns on its 2 CPUs is invisible | Report CPU seconds a pass, no bar: `Process.TotalProcessorTime` here, `getrusage(RUSAGE_CHILDREN)` there |
| B-4 | Medium | **ChaCha20 is judged with 256-bit kernels** (`IlcInstructionSet` x86-64-v3). NativeAOT's default has 128-bit ones: in the spike the cipher ALONE ran at 1.35 times `sftp` with the vector Poly1305, and on a faster processor at 0.97 to 1.12 without it, so R7(a) is at risk there. Favours us; the draft README gives no number | Quote them in the README; a second binary is the owner's choice |
| B-5 | Medium | **Nothing checks that a rekey row rekeys.** Contract rule 5 wants the exchanges counted once on both sides; the draft has no count. If `RekeyAfterBytes` broke, the row would time plain data and stay green. By arithmetic both sides pass 1 MiB on a turn's last 32 KiB packet (`PacketOpener.cs:107`; source `packet.c:1106,1787`), so 128 is plausible | One untimed pass that counts "has new keys" (`TransportLog.cs:130`) and `ssh -v`'s lines; fail when below `turns` |
| B-6 | Medium | **No rule for noise.** `spread` is printed and nobody judges it: 1.10 with a spread of 1.02 to 1.18 would count as met | Plan rule: when the spread straddles the bar, dispatch once more and report both |
| B-7 | Low | `channels`: the reference starts 32 `ssh` a pass on one CPU for only 128 MiB. Favours us strongly; named in the README | Never quote it as a win |
| B-8 | Low | `keystroke`: the reference is a Python loop and two pipes around `ssh` on ONE CPU. Favours us; not named | Name it |
| B-9 | Low | `rekey`: the difference of two rows holds the server's half of the exchange too; the README says "what a key exchange costs" | Say "client and server together" |
| B-10 | Low | With AES-GCM the module rekeys once in each 1 GiB pass (its default limit), `ssh` does not; with ChaCha20 both do. Costs us one exchange | Name it |
| B-11 | Low | SFTP allocation "per 32 KiB" includes connect and login | Name it |

Fair: files in memory and a warm-up on both sides; `sftp` keeps its defaults, 64 requests of up to 255 KiB (source `sftp-client.c:63,560`), and the module also takes the server's limit (`SftpDownloadSource.cs:64`), window 2 to 32 MiB. Against us: `.part` file and rename.

## 4. Compiling, and tests that pin

**Compile: no fault found by reading.** Every member of the module and of `DriverRows` that `draft RemoteRows.cs` calls was held against today's signature (`RekeyAfterBytes` takes 1 MiB at least, `MaxChannels` is 1,024, the server's `MaxSessions` 128). `3des-cbc`, a wrong value in the draft's test, is still unknown to the module after part 9.

Change in the SAME commit as the rows:

| Test | Pins | Runs in a Remote push run |
|---|---|---|
| `BenchCommandTests.List_prints_the_row_ids` (:102) | full id list | yes |
| `BenchRowsTests.Simple_rows_are_declared_and_run` (:344) | 68 other rows, becomes 77 | yes |
| `RemoteRowsTests` (2 theories) | ids, option messages | yes |
| `DataBenchmarkRowsAcceptance.a2_list_prints_exactly_the_registrys_ids` (:91) | full id list | yes |
| `test_data_benchmark_rows_acceptance.py` `REMOTE_ROWS` (:54) | ids in order | yes |
| `RegisterSweep2AcceptanceTests.A13_run_routes_every_listed_id…` (:244) | full id list | **no, `rest=true` only** |
| `test_bench_run.py` `SshRowTests.test_real_table_holds_the_remote_rows` (:1299) | today `rows[:2]`; the draft pins all 11 | **no, `rest=true` only** |

- B-12 (Low): the last two stay unseen in a green push run (`test_remote_ci_scope.py` `REST_FILES`; namespace `Darkraise.Tests.Acceptance`). Mend: run both by filter before the push (gate 20 runs them).
- `test_nightly_sweep.py`: the draft's hunk, about the sample's job, does not apply: today's line reads `workflow_dispatch`, not `push`, and `test_remote_ci_scope.py` (`REMOTE`, :18) pins the push set.
- Ask 20 also touches `Darkraise.Benchmarks.csproj` (`NoWarn` holds `DRREMOTE001`).

## 5. On CI

- `ci.yml` job `bench` (:541): `if: github.event_name != 'push' && inputs.bench`, so **never in a push run** (pinned by `test_bench_job_runs_alone_on_linux`); nightly does not pass it. `ubuntu-24.04`, 45 minutes, refuses the other suite inputs but `rest` and `webview`.
- Time: the contract says about 20 minutes for `remote.*`. My estimate: the SFTP rows 8 to 10 minutes together (240 passes at about 2 s), connect 47 s a row, each other row under 2 minutes, plus publish and the OpenSSH build.
- B-13 (Medium): `ledger` refuses a report with ANY failed row (`run.py:953`), so one broken new row costs the kept line. Mend: first dispatch only the cheap new rows, then `remote.*`.
- B-14 (Medium): **`results.jsonl` holds no `remote.` line**, though contract rule 19 wants each run kept; run 51335449967 lives only in `verify.md`. Mend: append its report (kept 90 days), or part 11's run is the first line.

## 6. Failure ways and their tests

| Way | What happens | Test |
|---|---|---|
| Row in one of table / binary only | harness error, ALL rows lost | `PreflightTests.test_listed_row_not_in_table` |
| Build fails, wrong hash | ssh rows fail | `test_native_build_failure_keeps_stderr`, `OpenSshBenchTests.test_a_tarball_with_another_hash_is_not_unpacked` |
| Server not up, or hangs | ssh rows fail, others run | `SshRowTests.test_a_server_that_does_not_start_fails_the_ssh_rows_alone`, `…that_hangs_is_ended_and_stopped` |
| Server dies between rows | no restart (`run.py:1149` keeps the first answer); each later row fails with the client's message | **no test** |
| Native bytes wrong | exit 1 | `OpenSshBenchTests.test_sftp`, `test_keystroke`; wrong length in `channels`: no test |
| Managed bytes wrong, short output, exit status | exception, exit 1 | **no test** |
| Sides differ, or one exits 1 | that row fails, the next runs | `SshRowTests.test_a_failed_side_fails_its_row…` |
| Side hangs | SIGTERM, then SIGKILL of the session | `test_a_session_ends_with_all_it_started` |
| Ratio over the bar | text only, exit 0 | `GatingTests.test_ungated_row_over_bar_passes` |
| Noisy run | spread shown; the load warning says nothing here | no rule (B-6) |
| No rekey happens | green | **no test** (B-5) |

- B-15 (Medium): the managed bodies of the nine rows (about 300 lines) have no test that runs them; `RemoteRowsTests` stops at the options. Their first run is the dispatch. Mend: B-13's first dispatch.
- B-16 (Low): the job summary shows neither allocation nor MiB/s (`summary_lines`, `run.py:881`), though the contract calls allocation "a column of every row". Quote both from `bench-report.json`.

## 7. By hand

CI, on the pushed branch at HEAD, in the background (first `bench_rows=remote.keystroke,remote.channels,remote.rekey-*`):
```bash
tools/ci-dispatch.sh --expect-step "Benchmark" bench=true 'bench_rows=remote.*'
gh run download <run> -n bench-report -D <dir>
python3 tools/benchmarks/run.py ledger <dir>/bench-report.json tests/Darkraise.Benchmarks/results.jsonl
```
A Linux machine with AVX2, gcc, make, libssl-dev, clang and over 2 GiB free in `/dev/shm` (`run.py` refuses other systems, the ledger such a run; `--rounds 5 --passes 5 --warmup 1 --timeout 300` are the defaults):
```bash
dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o <out>
python3 tools/benchmarks/run.py --managed <out>/darkraise-bench --out <report.json> --summary <s.md> --rows 'remote.*'
```

## Not settled by reading

- Whether the SFTP rows meet 1.1111: the dispatch. Whether part of `ssh`'s 122 ms is waiting for delayed ACKs (my inference from B-1): `strace -r` on the runner.
- Analyzer warnings (errors in this project) in the draft's code: a build.

## Not read

The sample, its job, the draft's `test_workflows.py`; the contract's sections (b) and (c); the kernels, so also which Poly1305 ships.
