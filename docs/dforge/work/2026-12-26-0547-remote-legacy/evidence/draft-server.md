# The draft of part 9, read on 2026-12-26: the old server, CI, the documents (rules 26 and 27, gate 19)

Read, not built. No test, tool test, image or server ran. Lines are those of 2d7ec9368 merged onto 1926cbb6e. T = `tests/Darkraise.Core.Tests/Remote`, B =
`T/Behaviour`, S = `src/Darkraise/Remote/Ssh`, W = `.github/workflows/portable-tests.yml`, QA = `tools/tests/test_remote_test_servers_qa_acceptance.py`.
"Suspicion" marks what no line of code or source shows. Dropbear's lines are those of the 2013.60 tarball, whose SHA-256 equals the pin in `compose.yml` and
the line in upstream's `SHA256SUM.asc` (downloaded and computed for this note).

## Does not compile, or turns red

1. **`B/SshAlgorithmTests.cs:61` is red at the three modern servers, on CI only, under the JIT and natively.** Part 8 added
   `Assert.ThrowsAsync<RemoteProtocolException>` around a connect with `SecurityKeyEd25519` as the only host key (8b6a287cc, after the draft). The draft
   throws `SshAlgorithmException` there, and `ThrowsAsync` of `Darkraise.Testing` wants the exact type (`src/Darkraise.Testing/Assert.Exceptions.cs:47`). It
   compiles. Mend: `ThrowsAsync<SshAlgorithmException>`, and assert `Kind` `HostKey`. Better also `LegacyWouldHelp` false: the server is a modern one.
2. **`T/remote-test-servers.acceptance.cs:18-24`** holds conflict markers. The right values are neither side's: **sixty-nine** theories, `BehaviourTests = 70`
   (today 67 and 68, and the two of `LegacyServerTests`).
3. **`src/Darkraise/Remote/README.md:796-820` and `1359-1365`** hold conflict markers. Keep both halves of the first: today's two paragraphs, then the draft's
   two. In the table take today's row `Debug` and the draft's row `Warning`.
4. **`CLAUDE.md`** conflicts in four places. Take today's file whole; it was split since the draft. Where the draft's five sentences go now:

   | Draft's sentence | Goes to |
   |---|---|
   | "the four SSH test servers ... and, for the Legacy profile, dropbear-2013.60" (command of `servers.py`) | `docs/guides/commands.md:32` ("the three ...") |
   | "starts the four SSH test servers" (the job `remote`) | `docs/guides/ci.md:11` ("the three ...") |
   | the servers of the tests: "one of the `legacy` profile, only in the theories over `AllIds` and `LegacyIds`" | `src/Darkraise/Remote/CLAUDE.md`, "Remote server tests" |
   | `SshAlgorithms`: `Modern`, the default, and `Legacy`, when to choose it | `src/Darkraise/Remote/CLAUDE.md`, the entry of `Ssh.Transport` |
   | `DiffieHellmanGroup` is no longer "used by tests alone" | the same file, the entry of `Cryptography` |

   The root file, `tests/CLAUDE.md` and `docs/guides/projects.md` get nothing. Sizes today: 13,889, 15,750 and 6,525 bytes of the 20,000 that `test_guides.py`
   allows. That test also forbids a floor or "N tests" in a guide, so the contract's "floors in CLAUDE.md" is void.
5. **The floor 169 is stale but not red.** Part 8 left it at 143 while 185 server tests ran a host. After the merge it is 185 + 26 = **211** (21 moved
   theories, 4 rows of rule 27, 1 of rule 26). With 169 a loss of 42 tests stays green. Five places: W:1529, W:1541, `tools/tests/test_workflows.py:2454`,
   QA:1506, QA:1511. Count again on the push, for part 8 may still change the 185.
6. Nothing else was found red. `RemoteServerTestsOnly` needs no change: `LegacyServerTests` uses only files of its list
   (`tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj:44-53`), and `CoreTestsPartsTests.The_server_tests_compile_without_the_other_files` would show it.
   The draft has already changed all that pins the services: `REMOTE_IDS` and `REMOTE_FILTER` (`test_workflows.py:2453`), `SERVICES`, `PORTS` (49183 is new),
   key and command counts (`test_remote_servers.py`), QA A1, A2, A10, A16, A18, `test_remote_offers_record.py`, `test_remote_gates_acceptance.py`. Gate 19 has
   the same words in all three places. `test_data_*`, `openssh_bench.py` and `test_remote_audit.py` do not read the new server.

Not the draft's: part 8's push 2 (run 51859231235) is red in the job `remote`, 4 of 185 on both hosts, at both OpenSSH servers:
`SshHostCertificateTests.A_host_is_refused_when_its_key_or_its_authority_is_revoked` ("the authority: No exception was thrown") and
`SshKeyFileTests.Each_file_that_puttygen_writes_logs_in` ("puttygen: this command would perform no useful action"). While they are red a push shows less of
part 9.

## Can Dropbear 2013.60 be built and started by this image?

**Nothing was found that stops it on the pinned Debian 12 (GCC 12.2, glibc 2.36).** Only the first push shows it.

| What was looked for | Found |
|---|---|
| variables defined in headers (`-fno-common` since GCC 10) | none |
| `-Werror`, a `configure` that must be generated, C23 as the default | none; ready-made; only from GCC 15 |
| implicit declarations | GCC 12 warns; from GCC 14 they are errors |
| `crypt` | `libcrypt-dev` comes with `libc6-dev`; it knows the hash that `chpasswd` writes, as for 2026.94 |
| `-lcrypt` as a prerequisite (`Makefile.in:59,156`) | Debian's `make` finds it in the multiarch folder by a patch of its own; upstream's 4.3 would not. Holds on a Debian base only |
| `make install`, `-F -E -p 22`, `dropbearkey -t rsa -s 1024`, `-y -f`, path of `sftp-server` | all there, output fits `servers.py` |
| the key's size | 1,039 or 1,040 bits (`genrsa.c`), as rule 26 asserts |

- **Suspicion:** the inline assembler of its libtomcrypt (`tomcrypt_macros.h`, `STORE32H`, `LOAD32H`, `STORE64H`, `LOAD64H`) names no "memory" clobber.
  2026.94 has it on the 64-bit pair alone. GCC 12 may then move a plain store across it, and hashes come out wrong. No report was found. It cannot pass
  unseen: the login proofs of `servers.py up` would fail. Mend, ready: a build argument `CFLAGS` with `-DLTC_NO_BSWAP`, for this service alone.
- **Every image shares one base** (a rule of `servers.py`). A later move to GCC 14 or 15 for a new OpenSSH breaks the old Dropbear first. Mend then:
  `-std=gnu99 -fpermissive` in the same argument. Write that into the Dockerfile's comment now
  (`compose.yml` is JSON and holds none).
- **The health check has no `ssh`:** it reads `SSH-2.0-` through bash. Only the two login proofs use the host's client. Ubuntu 24.04 has 9.6p1, whose
  `RequiredRSASize` is 1,024, below 1,039, and the proofs read no configuration (`-F none`); `+ssh-rsa` and `+diffie-hellman-group14-sha1` still work there,
  and no name list is longer than Dropbear's 20.
- What the server ends the connection for: `SSH_MSG_UNIMPLEMENTED` from the client, and anything but KEXDH_INIT after the client's KEXINIT
  (`process-packet.c`). The module sends the first only for a message that it does not know, and 2013.60 sends none; between KEXINIT and NEWKEYS its outbox
  holds all else back (`S/Transport/SshTransportOutbox.cs:31`).
- Upstream's "would exit if it received a still-in-flight packet after initiating rekeying" (2014.63) is a fault of its client (commit 8128b15e41,
  `cli-kex.c`). Its two "hang on exit" fixes of 2015 mend code that came in 2014. So neither the rekeying nor the many-sessions theories run into a known
  fault of 2013.60.

## Faults

No fault of security was found in this area. The weak server is published on 127.0.0.1 alone, and nothing but the label chooses `Legacy` for it.

1. **Low. `servers.py up` fails on RHEL 9 and Fedora, and says only what `ssh` printed.** The proofs run with `-F none`, so no policy of the system's
   `ssh_config` reaches them, and the client's own `RequiredRSASize` is 1,024. But the system's OpenSSL refuses SHA-1 signatures there (the draft's README
   says so itself, "A system may refuse SHA-1 itself"), and both proofs need `ssh-rsa` (`tools/remote/servers.py:66-77`, `:660`). CI is not hit. Mend: for a
   legacy service the failure adds one sentence with the likely cause and the way out, `up openssh-10.6 openssh-8.9 dropbear-2026.94`.
2. **Low. The floor does not hold what it is for** (item 5 above). It is a fault of today; part 8 did not raise it.
3. **Low. Rule 27's test may name the wrong cause when it fails at `openssh-8.9`.** Eight connections, two exchanges each, one after another in one limit of
   60 s, group 18 among them. By the size of the private key (`DiffieHellmanGroup.cs:95`) an exchange with 8,192 bits should stay far below a second, natively
   and under the JIT; nobody has measured it. A timeout names no algorithm. Mend: write the time of each to the test's output, as `SshTransferTests` does.
4. **Low. The README's advice for "a server that cannot exchange keys twice" (`README.md:1186-1187`)** holds for the module's own exchanges. A Dropbear of any
   age asks by itself after 8 hours or 1 GiB of BOTH directions together (`common-session.c:405`), so with the module's defaults the server is often first.
   That works; one half-sentence would spare a wrong diagnosis.
5. **Low. `LegacyPolicyTests.No_policy_holds_one_of_them_that_did_not_ask_for_it` proves nothing about `Modern`.** It asks `SshAlgorithms.IsLegacy`, which is
   "in `Legacy` and not in `Modern`" (`S/Transport/SshAlgorithms.cs:307-315`). An old algorithm that gets into `Modern` is no longer legacy, so the test stays
   green, no warning is written and `LegacyAlgorithms` is empty. `Ten_algorithms_are_in_legacy_alone` and `What_modern_sends_is_not_changed_by_a_byte` do hold
   it, by names written out. Mend: compare with the names there too, or drop the row `Modern`.

Rules 26 and 27 themselves are right. Rule 26 asserts more than it has to (1,039 to 1,040 bits), which is good: it shows that the entrypoint's variable
arrives.

## Rules and their tests

| Clause | Tests |
|---|---|
| 26: `Modern` is refused, `KeyExchange`, `LegacyWouldHelp` | `LegacyServerTests.An_old_server_is_reached_with_the_legacy_profile_alone` |
| 26: both logins; `Info`; size of the key; not strict; the two warnings | the same |
| 26: a minimum of 2,048 bits refuses, `HostKey` | the same |
| 27: each member works at each server that has it, before and after new keys | `LegacyServerTests.Each_legacy_algorithm_that_a_server_has_works` |
| 27: no member without a server | `LegacyOffersTests.Every_algorithm_that_legacy_adds_is_offered_by_a_test_server` |
| the label agrees with the offer | `LegacyOffersTests.Modern_reaches_every_server_but_those_with_the_legacy_label` |
| the offer of 2013.60 on record | `test_remote_offers_record.py` `test_what_each_server_offers`, `test_a_legacy_server_shares_nothing_with_modern_but_counter_mode`; CI step `Remote offers` holds it to the server |
| `profile` in the servers file | `RemoteServersTests.The_profile_decides_with_which_algorithms_a_test_connects`, `Each_broken_announcement_is_a_problem` (three rows) |
| `AllIds`, `LegacyIds`, `Ids` | `AnnouncedServersTests.Rows_of_one_kind_leave_the_other_servers_out` |
| the label in `servers.py`, its keys and options | `test_remote_servers.py` `test_each_broken_rule_is_named`, `test_the_profile_may_be_named_or_left_out`, `test_up_starts_proves_and_announces`; QA A2 |
| `entrypoint.sh`: types and bits of the host keys | none but rule 26 at the server |
| gate 19's text | `test_remote_gates_acceptance.py`, QA `test_a18_the_gates_in_order_the_nineteenth_remote_review` |
| README's section and sample | `RemoteReadmeTests` (row "Old servers"), `OldServersSampleTests` (4) |

## Part 8's server tests and the old server

The filters do the work, no test has to be changed for it: 20 theories run over `OpenSshIds` (all of `ServerProgramsTests`, all that use `ServerLog` or the
paths under `/opt/openssh`), 25 over `Ids`, which now leaves the legacy server out. The one line that the draft had to change in them,
`SshUserCertificateTests.cs:45-46` (an RSA key has three algorithms now), merges cleanly and is needed. The 21 moved theories were held against the source of
2013.60: signals by name, `exit-signal`, both outputs, the terminal's size, 20 sessions of at most 100, a window of 24,576 bytes, the same `sftp-server`.
Nothing there refuses one of them.

Leave out, rightly: AEAD ciphers, a port that the server chooses, forwarding of Unix sockets, certificates that log in, Ed25519 and ECDSA keys,
`server-sig-algs`.

## Another old server beside it?

**No.** What it would show and what it costs:

| Release | Shows | Against it |
|---|---|---|
| OpenSSH before 7.2 | an RSA login with `ssh-rsa` alone at a server without `server-sig-algs`, counted by a real `MaxAuthTries` | builds against OpenSSL 1.1 only from 7.9 (its release notes), so OpenSSL 1.0 has to be built first, from a third download host that `servers.py` does not allow, or on an old Debian, which breaks the one base |
| OpenSSH before 5.7 | the same, and no elliptic curves | the same, and more of today's compiler |
| for group exchange with SHA-1 and `hmac-sha1-96` | nothing: the profile holds neither | |

2013.60 shows `ssh-rsa` for host and user already. The order of the offers and the count of refusals is what a second server would add, and a scripted peer
shows that for each age of server at no cost in CI (rule 21, `draft-login.md` faults 2 and 5). If one is wanted all the same, take 7.4 from a distribution's
own image as an exception to the base rule: it is the most common of them, and its odd list is what rule 21 has a special case for.

## Gaps

1. (7) A host of the user's `ssh_config` with a line each for the key exchange, the host key, the login key, the MAC and `RequiredRSASize 1024` is reached at
   the real old server. This is how many people will use part 9. The peer shows it already (`SshHostResolverLegacyTests.An_old_server_is_reached_with_a_line_...`
   and the two before it), and the peer is ours. Server (CI), `LegacyIds`.
2. (7a) The same lines in the system's file do not reach the real server. Server (CI), in the same test; the peer shows it.
3. (21, with part 8) A user with a certificate over an RSA key logs in at the old server with the bare key, and the refused certificate costs no login.
   `LegacyLoginTests.No_certificate_is_shown_with_SHA1` shows it to a script; `The_key_logs_in_where_no_certificate_is_known` uses `Modern` and other keys.
   Server (CI).
4. (26) Known hosts: the old server's key is stored at the first connect, accepted at the second, and a changed one is refused. An RSA key of 1,039 bits has
   never gone through the file. Peer, or server.
5. (26) The person who has said yes and connects with `Legacy` gets a connection that comes back: a reconnect keeps the profile and warns again. Peer; at the
   server it is a cheap extra.
6. (27) What the client offers under `Legacy` on the wire, read by a tool that is not ours, as `Remote client audit` does for `Modern`. Today only
   `LegacyPolicyTests.The_offer_of_legacy_has_the_old_names_behind_the_others` says it. Tool: a second record beside `tools/remote/modern.json`.
7. (26) `servers.py up` names the legacy service and the likely cause when the system's `ssh` refuses it. Tool.
8. (27) At `openssh-8.9` the eight connections stay far below the test's limit. Server (CI): read the times of the first push.
9. (gate 19) The floor is not far below what runs. Tool or by eye at the gate: compare the floor with the count in `Remote runs agree`.
10. A jump host or a tunnel through the old server. Server (CI); low, its channels are those of every server.

## Worth planting

| Rule | The fault | Where | Has to go red |
|---|---|---|---|
| 26 | `Modern` gains `DiffieHellmanGroup14Sha1` | `S/Transport/SshAlgorithms.cs`, `Modern` | `LegacyPolicyTests.Ten_algorithms_are_in_legacy_alone`, `LegacyPolicyTests.What_modern_sends_is_not_changed_by_a_byte` (`No_policy_holds_...` stays green, fault 5) |
| 26 | `Modern` and `Legacy` change places for a test server | `tests/Darkraise.Remote.Testing/RemoteServer.cs`, `ConnectOptions` | `RemoteServersTests.The_profile_decides_with_which_algorithms_a_test_connects` |
| 26 | `LegacyWouldHelp` is true whenever nothing was agreed on | `S/Transport/KexNegotiation.cs`, `NeedsLegacy` | `LegacyPolicyTests.A_refusal_says_whether_legacy_has_what_is_missing`, `A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy` |
| 26 | the label is lost: 2013.60 without `darkraise.profile` | `tools/remote/compose.yml` | `LegacyOffersTests.Modern_reaches_every_server_but_those_with_the_legacy_label`; QA `test_a1_ports_memory_labels_health_and_volumes` |
| 26 | an unknown profile counts as `modern` | `tests/Darkraise.Remote.Testing/RemoteServers.cs`, the entry's reader | `RemoteServersTests.Each_broken_announcement_is_a_problem` |
| 27 | a member is left out of the record | `tools/remote/offers.json`, `openssh-8.9`, `diffie-hellman-group18-sha512` | `LegacyOffersTests.Every_algorithm_that_legacy_adds_is_offered_by_a_test_server` |
| 26 | the port is published on every address | `tools/remote/compose.yml`, `"127.0.0.1::22"` | QA `test_a1_ports_memory_labels_health_and_volumes` |

## Time on CI

The push run of a `feat/remote*` branch, seconds. Runs 51832989613 and 51836581828 are before part 8, 51843612215 and 51859231235 are its two pushes.

| Job, step | Limit, minutes | Seconds in the four runs | Worst at 1.6, minutes |
|---|---|---|---|
| **`test-remote`** | 15 | 417, 428, 448, **517** | **13.8** |
| - Build | | 164, 161, 177, 212 | |
| - Test (remote) | 11 | 173, 169, 181, 217 | 5.8 |
| - LFS objects; Bench tools | | 33, 48, 45, 45; 25, 22, 14, 14 | |
| `framework-aot (others)` | 15 | 395, 451, 362, 328 | 12.0 |
| - Publish the framework tests | 8 | 260, **300**, 248, 196 | **8.0** |
| - Framework tests (linux-x64) | 4 | 109, 124, 88, 106 | 3.3 |
| `framework-aot (remote)` | 15 | 262, 271, 302, 266 | 8.1 |
| - Publish the framework tests | 8 | 229, 239, **265**, 228 | **7.1** |
| - Framework tests (linux-x64) | 4 | 4, 5, 5, 6 | 0.2 |
| `framework-jit` | 15 | 229, 300, 320, 304 | 8.5 |
| - Build; Framework tests (JIT) | -; 6 | 88, 139, 137, 143; 115, 132, 152, 133 | 3.8; 4.1 |
| `aot-app` | 15 | 385, 427, 392, 399 | 11.4 |
| - publish; tests | 11; 10 | 135, 152, 134, 148; 28, 29, 28, 28 | 4.1; 0.8 |
| - v3 publish; v3 tests | 11; 10 | 102, 120, 105, 112; 26, 27, 26, 27 | 3.2; 0.7 |
| - code fix; template | 5; 10 | 8, 11, 7, 10; 9, 10, 9, 11 | 0.3; 0.3 |
| `remote` | 20 | 249, 244, **456**, 315 | 12.2 |
| - Build; Publish the Remote tests | -; 11 | 108, 110, 160, 108; 31, 26, 42, 37 | 4.3; 1.1 |
| - Start remote servers | | 11, 13, **109** (images built), 13 | 2.9 |
| - Remote tests (JIT); (linux-x64) | 10; 10 | 36, 36, 57, 65; 37, 30, 52, 62 | 1.7; 1.7 |
| `tools` (Tool tests) | 15 | 208, 180, 233, 206 (103, 107, 163, 105) | 6.2 |
| `framework-agree`, after both halves and `framework-jit` | 5 | 21, 17, 25, 17 | 0.7 |

**The job with the least room is `test-remote`, not the native build.** 45 measured seconds more and it passes its limit at 1.6. Push 2 ran the same 37,742
tests as push 1; every step was about 20 % slower, so that was the runner. Part 9 adds little to it: a longer build by its code, 4 seeds of the fuzz replay.

### How the native build is split

`framework-aot` is a matrix of two (W:627-740; `part: remote`, floor 4,500; `part: others`, floor 6,000), which goes into
`-p:FrameworkTestsPart=${{ matrix.part }}` (W:689). The project (`Darkraise.Core.Tests.csproj:57-69`) compiles for `remote` `Remote/**/*.cs`,
`ManualClock.cs`, `PlatformReport.cs` and `RepositoryFiles.cs`, for `others` all but `Remote/**`. The job `remote` builds a third, small one with
`-p:RemoteServerTestsOnly=true` (lines 44-53). There are no shards. `framework-agree` (W:746-795) holds the two together to the whole run under the JIT.

Where the publish step of the Remote half goes, from the four logs: the library ready after 34 to 43 s, the test assembly after 44 to 54 s, then **"Generating
native code": 185, 185, 210, 181 s**, about 80 %. The native code of the server tests alone takes 22 to 37 s, so nearly all of it is the tests' own code, not
the library's.

### What part 9 adds to it

| `T/**`, by git | Lines added | Tests | `InlineData` | New files | Native code, before and after |
|---|---|---|---|---|---|
| part 8 | 13,074 | 322 | 355 | 31 | 185, 185 s, then 210, 181 s: within the runners' noise |
| part 9, the draft | 5,740 | 144 | 184 | 11 (4,523 lines, 119 tests) | |

The largest new files are `Ssh/LegacyConnectionTests.cs` (872 lines), `Ssh/Transport/CtrEncryptAndMacPacketCipherTests.cs` (662),
`Ssh/Transport/LegacyPolicyTests.cs` (647) and `Ssh/SshHostResolverLegacyTests.cs` (524). Two of the eleven files (251 lines) are in `Behaviour` and
`Servers`. The half holds 106,385 lines and 2,957 tests after the merge, so the draft is 5 % of it: by lines **about 10 s**, that is 238 to 275 s a publish,
6.4 to 7.4 of 8 at 1.6. **It fits.** The 7.1 of push 1 came from a slow runner that was then counted slow a second time. Tests that close the gaps of all
readers may add as much again; on a runner like that of push 1 that is 285 s, 7.6 of 8, and nothing is left.

### Room, the two cheapest ways

**Settled by the owner on 2026-12-26: no limit is raised, so it is way 2, in phase 2 (D9 of `plan.md`).** What stands below is what the reader advised before.

1. **A longer limit: publish 8 to 9, the job 15 to 16.** The step limits and 3 minutes for the rest still fit (9 + 4 + 3), the longest chain is 16 + 5 = 21 of
   25. It also gives `others` room, whose 300 s are at 8.0 of 8 today (`deferred.md` item 5 of the CI plan). Files: W (two numbers); `docs/guides/ci.md:9`;
   `job_times.py` (`LIMITS`, `STEPS`). Tests that pin it: `test_workflows.py:1554` ("15"), `:1586` (8); `test_remote_ci_scope.py:131` (15 for each job); its
   `test_a_hang_in_framework_aot_leaves_time_for_its_journal` holds by itself. **Take this one, and only when a push needs it.**
2. **A third part.** `Remote/Ssh/**` (58,816 lines, 1,590 tests) and the rest of `Remote` (47,569, 1,367) are near halves: about 150 s each and one more
   runner of 4 minutes. Files: the project (57-69, 98) with a list of the helpers that both need; W's matrix, floors and the downloads of `framework-agree`.
   Tests: `test_workflows.py:1617-1627, 1905-1939, 2038`, `test_testing_framework_qa_acceptance.py:183-192`, `CoreTestsPartsTests` (it names both parts). Many
   pinned lines and a new list to keep, against two numbers.

Moving classes to `others` is no way: that half is the slower one.

For `test-remote` nothing is needed for part 9. If it passes its limit, its Build is the place to look (212 of 517 s).

### What a fourth server adds to the job `remote`

- **The first push builds all images again**, since tag and cache key are one hash over `compose.yml` and `images/**`: 109 s in push 1, and about 20 s for the
  old Dropbear (contract's estimate). Each later change of a file there does the same. Group such changes into one push.
- Later: 3 to 5 s for its start, health check and proofs (estimate from 13 s for three), one more small image in the cache archive.
- 26 tests more on each host, 10 to 20 s by the contract. Publish: 158 lines, nothing to see.
- At its slowest so far (456 s with the images built) that is about 520 s, 13.9 of 20 minutes at 1.6. Room enough; no limit has to change.
