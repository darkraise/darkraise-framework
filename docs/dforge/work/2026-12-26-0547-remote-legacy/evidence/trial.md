# The trial of the draft, 2026-12-26

The whole draft, 2d7ec9368, on `feat/remote-certificates` as of 68842e8a2, which has its report, on the branch `trial/remote-legacy`: never
pushed, and the owner's to delete. Every later phase starts from this list.

## Taking it over

Eight conflicts, three more than the plan's five, because part 8 has done its phases 11 and 12 since:

| File | What was taken |
|---|---|
| `CLAUDE.md` | today's whole; the draft's five sentences went into `docs/guides/commands.md`, `docs/guides/ci.md` and `src/Darkraise/Remote/CLAUDE.md` |
| `src/Darkraise/Remote/README.md` | the draft's row `Warning` and today's row `Debug`; both halves of the two paragraphs about the server tests and the servers |
| `Remote/remote-test-servers.acceptance.cs` | seventy-eight theories, `BehaviourTests = 79`: today's 76 and 77, and two more on each |
| `SshServerPeer.cs` | both sides |
| `SshServerPeerExchange.cs` | one count of `Announce`; the second `agent-forward` behind the markers went |
| `portable-tests.yml`, `test_workflows.py`, `test_remote_test_servers_qa_acceptance.py` | part 8's floor of 203, with the draft's fourth server. Phase 3 sets the new floor |

The four other places of the plan's table are mended on the trial branch too: `SshConnectionTests`, `SshAlgorithmTests` (which asks for `Kind`
and `LegacyWouldHelp` as well), `SshConfigurationOpenSshTests` (skips below 8.8) and `SigningAgent`.

## What does not compile

Nothing.

## What the analyzers find

Twice CA1832, a range of an array where a span is wanted. Both are mended on the trial branch with `AsSpan`:
`DiffieHellmanExchangeTests.cs(169)` and `CtrEncryptAndMacPacketCipherTests.cs(236)`.

## Red tests of the local check

None: 5,748 passed, 0 failed, 112 skipped, those that need a server and those whose program or platform this PC lacks.

## Time

The run took 48 s, 34 of them to compile. The slowest ten tests, beside others:

| Seconds | Test |
|---|---|
| 6.9 | `SftpServerProcessWithoutExtensionsTests.Every_step_holds_with_an_installed_server_without_extensions` |
| 6.7 | `SftpServerProcessTests.Every_step_holds_with_an_installed_server` |
| 1.7 | `SshCertificateOpenSshTests.What_ssh_keygen_signs_is_read_as_it_prints_it` |
| 1.6 | `SshPrivateKeyTests.Ssh_keygen_verifies_the_signatures_of_every_algorithm` |
| 1.6 | `OpenSshClientTests.It_exchanges_keys_with_every_method` |
| 1.4 | `OpenSshClientTests.It_logs_in_with_every_method` |
| 1.3 | `SshConfigurationOpenSshTests.Ssh_reads_the_same_out_of_the_same_files` |
| 1.1 | `SftpUploadResumeTests.Wherever_an_upload_is_cancelled_that_goes_on_with_another_nothing_is_lost` |
| 1.0 | `SshAuthenticatorCertificateFileTests.A_file_is_opened_to_see_its_key_when_the_policy_does_not_allow_the_older_one` |
| 1.0 | `SshAuthenticatorCertificateTests.Each_key_has_the_certificates_over_it_in_front_of_it` |

## The tool tests

The seven files about the Remote module and the guides: 150 tests, none red, in 8.4 s.

## What the guards say

`before_push.sh`, whole, on the trial branch: green, 7 to 8 minutes with the queue.

- The server tests compile with the files of their native build alone.
- `Darkraise.Tests`, 36,732 tests in 73 s, none red.
- `Darkraise.Acceptance.Tests`, 102 tests, none red, 1 skipped.
- `darkraise-core-tests`, 5,878 tests in 36 s, none red, 112 skipped. The stores of the fuzz targets replay clean, the four new seeds among them.

So no phase starts from a red test. What a server says of the draft is seen in push 1.
