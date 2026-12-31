# The trial of the draft, 2026-12-26

The whole draft, 189f0d76d, on `feat/remote-certificates` as of 6a6ba0bb9, on the branch `trial/remote-certificates`: never pushed, and the
owner's to delete. Every later phase starts from this list.

## Taking it over

- One conflict: `CLAUDE.md`, whose entry of the module has moved to `src/Darkraise/Remote/CLAUDE.md` since. The draft's text went there.

## What does not compile

- The local program (`tests/Darkraise.Remote.Dev`): everything compiles.
- `tests/Darkraise.Core.Tests` with `RemoteServerTestsOnly=true`: CS0234 and CS0246 in `SshHostCertificateTests.cs(7,17)`, for want of
  `Remote/Ssh/KnownHosts/KnownHostsFolder.cs` in the project's list. Phase 2, in the table of the plan. Not mended on the trial branch.
- The real test project as a whole, by the findings of the analyzers below, which are errors there. Mended on the trial branch, in a
  commit of its own.

## What the analyzers find

Four times CA1832, a range of an array where a span is wanted. All are mended on the trial branch with `AsSpan`:
`SshAgentCertificateTests.cs(63)`, `PuttyKeyFileTests.cs(128)` and `(131)`, `SecurityKeySignatureTests.cs(240)`.

## Red tests of the local check

5,285 passed, 7 failed, 81 skipped.

| Test | Cause | Phase |
|---|---|---|
| `SshServerPeerTests.Agent_forwarding_is_announced_in_the_same_message`, both rows, one of them by waiting 30 s | The scripted server announces `publickey-hostbound@openssh.com` in the place of `agent-forward` (`SshServerPeerExchange.cs`, `Announce`) | 2 |
| `SshAgentForwardingTests.A_shell_asks_for_the_agent_before_anything_else(True)` | The same | 2 |
| `SshTransportMessageTests.Agent_forwarding_is_known_from_the_servers_announcement(True)` | The same | 2 |
| `SshCertificateOpenSshTests.What_ssh_keygen_signs_is_read_as_it_prints_it` | The test's own: it writes `OpenSshKeyFileTests.P384`, a text without a line end, as the file of an authority, and OpenSSH 10.6 takes no key file whose last line does not end. Write a line end behind it | 2 |
| `SshHostResolverCertificateTests.A_certificate_that_the_system_does_not_open_is_as_good_as_none` | The test's own: its machine refuses to open every `-cert.pub`, those beside the four other default names too, and it expects one line in the log. Refuse the two files that the test is about | 2 |
| `SshTransportCertificateTests.What_the_answer_about_a_certificate_means_depends_on_whether_the_key_is_taken_alone(AcceptCertificate, True, True, True)` | The test's own: with `HostKeys = [Ed25519]` an authority may sign with Ed25519 alone (`AuthoritySignatures` null, the contract), and the test's signs with P-256. Name `AuthoritySignatures = [EcdsaNistP256]` in the policy of the test | 2 |

## Time

The run took 125 s, 91 s of them to build the two libraries, which happens once after a merge; the tests took about 32 s, 30 s of them
the row that waits. The slowest ten, without that row:

| Seconds | Test |
|---|---|
| 5.4 | `SftpServerProcessWithoutExtensionsTests.Every_step_holds_with_an_installed_server_without_extensions` |
| 5.0 | `SftpServerProcessTests.Every_step_holds_with_an_installed_server` |
| 1.9 | `SshConfigurationOpenSshTests.Ssh_reads_the_same_out_of_the_same_files` |
| 0.8 | `ForwardRunTests.Whoever_cuts_the_connections_second_waits_for_the_first` |
| 0.8 | `ForwardSetTests.A_port_is_free_as_soon_as_the_connection_is_lost` |
| 0.8 | `DynamicForwardTests.A_refusal_is_passed_on_to_the_program_as_a_reply` |
| 0.8 | `ForwardAcceptLoopTests.Any_other_error_is_the_end_of_the_listener` |
| 0.7 | `KeyExchangeMethodTests.A_secret_is_an_mpint_whatever_it_starts_with` |
| 0.6 | `SftpTreeDownloadTests.A_link_back_is_no_way_round_on_any_kind_of_server` |
| 0.5 | `OpenSshClientTests.It_exchanges_keys_again_while_data_passes` |

## What the guards say

`evidence/before_push.sh guards`, on the trial branch with its spans mended.

- `Darkraise.Tests`, 36,754 tests in 74 s, 2 red: `CoreTestsPartsTests.The_server_tests_compile_without_the_other_files`, for the same
  `KnownHostsFolder.cs`, phase 2; and `JxlDecodeTargetTests.Worst_seed_runs_within_the_bound`, a Timing test of the image engine, 14 s
  beside the others where 5 are allowed. It passes when it runs alone, nothing of the draft is near it, and the push run leaves the
  Timing tests out. So does the script since then.
- `Darkraise.Acceptance.Tests`, 102 tests, none red; 1 skipped, which the draft has not brought.
- `darkraise-core-tests`, 5,391 tests in 35 s: the 7 red ones of the table above and no other.
