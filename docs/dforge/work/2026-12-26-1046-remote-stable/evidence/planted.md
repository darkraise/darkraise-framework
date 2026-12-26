# Faults to plant

Each one breaks one clause that keeps a user safe, and the tests beside it have to go red. The phase that has the code open writes the entry into `planted.py`; `Nn` stands for the tests that `gaps.md` names then, `K14` and `O4` for those under **Written** in `flows.md`. All of them have to go red: where a row there gets several tests, the phase
puts the names of the right ones here instead. A phase that changes such a rule, or mends a row's speed (rule 29), adds a fault. The code of phases 4 to 14 is not written yet, so a member may get another name; the clause stays.

- A file below `src/Darkraise/Remote` (H is `Ssh/KnownHosts`) or of the sample (`S:` is `samples/Darkraise.Remote.Sample`, in `planted.py` `../../../samples/…`): part 8's machinery, all faults in one build of `tools/remote-check.sh`. Its tests are those of `T/`, because the sample's sources are linked there from phase 12 on, all but `Program.cs`.
- A tool (`tools/….py`, in `planted.py` `../../../tools/….py`): `planted.py` itself plants it, one at a time and without a build, and runs its Python tests with and without it.
- What neither can plant stands in the second table.

| Id | Rule | The fault | Tests that go red | Phase |
|---|---|---|---|---|
| F1 | 25 | `tools/benchmarks/run.py`, `ledger`: the build is not looked at | N2 | 3 |
| F2 | 4 | `Ssh/ConfiguredHostKeyVerifier.cs`: no known types for an alias | ConfiguredHostKeyVerifierTests.The_types_that_are_asked_for_first_are_those_of_the_alias | 4 |
| F3 | 1 | `Ssh/SshConnectionOptions.cs`, `ValidateOwn`: a jump host without a verifier passes | N9 | 4 |
| F4 | 13 | `Ssh/Configuration/SshConfigurationQuery.cs`, `ToString`: the command is printed | O4 | 4 |
| F5 | 2 | `H/KnownHostsVerifier.cs`, `VerifyAsync`: a changed key is asked about without the option | N10 | 5 |
| F6 | 2 | The same, `AskUntilItHoldsAsync`: a yes counts although the host became `Changed` meanwhile | N11 | 5 |
| F7 | 2 | The same, `VerifyAsync`: one that waits takes the other's yes and reads no file again | KnownHostsVerifierTests.A_yes_that_held_for_one_connect_is_none_for_those_that_find_another_key | 5 |
| F8 | 2 | `H/KnownHostsJudgement.cs`: with the option a revoked key is a question | N14 | 5 |
| F9 | 2 | `Ssh/SshHostResolverTrust.cs`: the resolver sets the option | N15 | 5 |
| F10 | 2 | The same: `accept-new` says yes to whatever it hears, and hears `Changed` | SshHostResolverTrustTests.A_key_that_has_changed_is_rejected_where_new_ones_are_stored | 5 |
| F11 | 3 | `H/KnownHostsJudgement.cs`: the refusal has no `KnownKeys` | N17 | 6 |
| F12 | 3 | `H/KnownHostsFileFinding.cs`, `TextOf`: the path stands unescaped in the message | N17 | 6 |
| F13 | 3 | `H/KnownHostsFileEditor.cs`, `Remove`: the keys of the other types stay | N18 | 6 |
| F14 | 3 | `Ssh/Transport/SshTransportReceiver.cs`: a key at new keys is refused as one of a connect, `IsDuringConnection` false | SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without, SshTransportCertificateTests.Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys, RemoteReadmeTests.A_new_key_is_taken_after_a_refused_connect_and_never_in_the_middle_of_a_connection | 6 |
| F15 | 5 | The same, `ContextOf`: the algorithm is left out | LegacyConnectionTests.The_question_about_a_host_and_its_refusal_say_how_it_signed, SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without | 6 |
| F16 | 5 | `H/KnownHostsVerifier.cs`, `Question`: the algorithm is no part of it | N21 | 6 |
| F17 | 6 | `Ssh/Forwarding/SshForward.cs`, `Enter`: `Failed` for a new reason is told to nobody | N23 | 7 |
| F18 | 6 | The same: the end of a forward is raised as `ConnectionFailed` | N24 | 7 |
| F19 | 7 | `Ssh/SshSession.cs`, `ExpectAsync`: a refused request is `Other` | SshCommandTests.The_reason_tells_a_refusal_from_an_end; SshCommandTests.A_command_or_a_subsystem_that_is_refused_closes_its_channel; SshShellTests.A_shell_that_is_refused_closes_its_channel; SftpClientTests.A_host_without_SFTP_refuses_the_client_alone | 8 |
| F20 | 12 | `Ssh/SshConnectionOptions.cs`, `Copy`: a jump host behind the `Via` of a proxy stays the caller's object | SshReconnectingConnectionTests.Every_attempt_goes_by_the_jump_hosts_of_the_first_connect | 8 |
| F21 | 9 | `Connections/ProxyExchange.cs` and `HttpConnectRoute.cs`: the request names the target in place of the proxy | N29 | 9 |
| F22 | 13 | `Connections/ProxyAnswer.cs`, `Refused`: a host that was not reached is reported as the proxy | N30 | 9 |
| F23 | 10 | `RemoteEndpoint.cs`: the brackets stay on | N31 | 10 |
| F24 | 13 | `RemoteText.cs`, `Escape`: the escape character passes | RemoteTextTests.Escapes_these_characters_and_no_other | 10 |
| F25 | 8 | `Sftp/SftpClient.cs`, `Unfinished`: old and new path are swapped | N35 | 11 |
| F26 | 8 | The same: the old file is deleted although the second step was refused | SftpClientRenameTests.A_replacement_that_is_refused_changes_nothing | 11 |
| F27 | 11 | `Telnet/TelnetTerminal.cs`: the event comes after the disposal too | TelnetTerminalTests.No_new_mode_is_told_of_once_a_disposal_has_ended | 11 |
| F28 | 13 | `Sftp/SftpTransferProblem.cs`, `ToString`: the path is raw | N37 | 11 |
| F29 | 19 | `S:Answers.cs`: the prompt accepts whatever it hears | N39 | 12 |
| F30 | 19 | The same: the password answers every prompt | N40 | 12 |
| F31 | 19 | `S:Scenarios.cs`: after a cancel nothing is cleaned up | N41 | 12 |
| F32 | 17 | `S:`, the runner of the scenarios, not `Program.cs`, whose `Main` is not linked: the others run although `known-host` failed | N44 | 13 |
| F33 | 17 | `S:Scenarios.cs`: `refused-host-key` does not look at the progress | K14 | 13 |
| F34 | 17 | The same: an agent that answers nonsense is a `skip` | N43 | 13 |
| F35 | 21 | `tools/remote/sample.py`: every skip is allowed | N46 | 13 |
| F36 | 19 | `S:`, the console prompt: `Changed` or a `CertificateProblem` is a question like any other | N47 | 14 |
| F37 | 18 | The same: a line from a pipe is an answer | N48 | 14 |
| F38 | 18 | `S:`, `connect`: a yes to `Legacy` holds for a jump host too | N50 | 14 |
| F39 | 18 | The same: a prompt of the server reaches the console raw | N51 | 14 |
| F40 | 21 | `tools/remote/sample.py`: the password is not looked for in the output of `connect` | N52 | 14 |

Held by a counterexample in the test itself, because a build of its own, reflection, Windows or a terminal is needed. The test has both the good case and the bad one, and the reviewer looks for the bad one:

| Rule | What holds it | The counterexample | Row |
|---|---|---|---|
| 15 | the rules S1 to S11 in the quick build | a type made for each of S2, S4, S6 and S10 that breaks it, in an assembly whose name begins with a small letter | N8 |
| 27 | the count of exchanges | the same row at the default of 1 GiB | N5 |
| 28 | the managed side of each row | a server that sends one wrong byte, too little, or a bad status | N6 |
| 33 | the tables of the README | a table with a line too many, and one too few | N54 |
| 35 | the guard that forbids the mark | a marked type, member and assembly, and a project with the `NoWarn` | N55 |
| 18, 21 | the pseudo terminal of `sample.py` | stubs in place of the sample: one echoes the password, one swallows Ctrl+C, one leaves the mode raw | N52 |
| 23 | the remembered passwords | a second host, user and port in the same stand-in store | N53 |
| 22 | the limits of the workflows | `limits_raised` of `work_check.py` with a raised, a new and a lost limit | tried when it was written |
