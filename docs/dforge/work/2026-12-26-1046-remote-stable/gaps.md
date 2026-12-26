# The clauses that no test of today or of the draft proves

One row a gap. The phase fills **Tests** in its commit, several with `;`: `Class.Method`, or `file.Class.test_name` for a Python test. `evidence/work_check.py` holds it to that. Where a page of `evidence/` left a question open that a test can settle, its id stands in the row.

| Id | Rule | What has to be shown | Phase | Tests |
|---|---|---|---|---|
| N1 | 21 | Two servers run side by side, and their output comes whole and in the order of the list, the slower one first | 2 | test_remote_sample.SampleRunTests.test_the_servers_are_side_by_side_and_their_output_is_in_the_order_of_the_file |
| N2 | 25 | A report of the `default` build is refused by `ledger` and leaves the file as it was; one without a build is refused too. In a file that runs on Windows | 3 | test_bench_report.BuildTests.test_the_ledger_takes_the_v3_build_alone |
| N3 | 25 | The default native build sees the processor's AES where the processor has it (`performance.md`, not settled) | 3 | KernelAccelerationTests.The_processors_AES_is_seen_in_every_build |
| N4 | 26 | The ratio without the connect, by hand-made medians; without a `connect-ed25519` row, or with a failed one, the report says that there is none and stays green; a row that holds by R7's ratio alone is said to have missed | 3 | test_bench_report.RemoteRowReportTests.test_the_ratio_without_the_connect; test_bench_report.RemoteRowReportTests.test_without_a_connect_row_there_is_no_such_ratio; test_bench_report.RemoteRowReportTests.test_a_row_that_holds_by_its_connect_alone_has_missed |
| N5 | 27 | A rekey row fails when fewer exchanges are counted than it has turns; the twin with the default of 1 GiB does so | 3 | RemoteRowsRunTests.A_rekey_row_whose_keys_stay_fails; test_bench_report.RekeyReferenceTests.test_a_pass_with_fewer_exchanges_than_turns_fails |
| N6 | 28 | Managed side: a wrong byte, a short output and a bad status each fail the row, at `sftp`, `channels` and `keystroke` | 3 | RemoteRowsRunTests.A_wrong_byte_a_short_output_and_a_bad_status_fail_the_row |
| N7 | 24 | A server that dies between two rows: every later row says so, the rows without a server run | 3 | test_bench_report.ServerBetweenRowsTests.test_a_server_that_dies_between_two_rows_fails_every_later_row_and_no_other |
| N8 | 15 | In the quick build, whose assembly is `darkraise-core-tests`, the rules S1 to S11 look at the module's own types: a type made for each of S2, S4, S6 and S10 that breaks it is reported there too | 4 | RemoteSurfaceTests.Faults_ReportsWhatBreaksARuleAndNothingElse |
| N9 | 1 | A verifier set to null later, of a jump host behind a proxy: `ArgumentException`, and no byte was sent | 4 | SshJumpRouteTests.A_jump_host_behind_a_proxy_that_lost_its_verifier_is_refused_before_anything_is_sent |
| N10 | 2 | By default, so with `new KnownHostsVerifier(file, prompt)`: a changed key is refused, the prompt was not called, and `Authentication` is never in the progress | 5 | KnownHostsVerifierTests.A_changed_key_is_refused_without_a_question; SshConnectionTests.A_host_that_shows_another_key_is_refused_unasked_and_before_the_login |
| N11 | 2 | The host becomes `Changed` while its own question is open: refused after a yes, a yes for once and a no alike | 5 | KnownHostsVerifierTests.A_host_that_is_known_by_another_key_by_the_time_of_the_answer_is_refused |
| N12 | 2 | It does so while three others wait: all are refused, nobody is asked again, none hangs (AA-1, not settled) | 5 | KnownHostsVerifierTests.Connects_that_wait_are_refused_when_the_host_is_known_by_another_key_by_then; KnownHostsVerifierTests.A_yes_that_held_for_one_connect_is_none_for_those_that_find_another_key |
| N13 | 2 | Two keys at once for a new host, the first remembered: the second is refused; with the option it is asked about | 5 | KnownHostsVerifierTests.Of_two_keys_for_a_new_host_the_second_is_refused_once_the_first_is_stored; KnownHostsVerifierTests.A_first_contact_is_asked_about_again_when_the_host_is_known_by_the_time_of_the_answer |
| N14 | 2 | With the option on, a revoked key is refused unasked | 5 | KnownHostsVerifierTests.A_revoked_key_is_refused_without_a_question_and_the_line_is_named |
| N15 | 2 | `ConfirmHostKey` of the resolver never hears `Changed`, by a name, an alias or a jump host | 5 | SshHostResolverTrustTests.The_application_is_not_asked_about_a_changed_key_by_a_name_an_alias_or_at_a_jump_host |
| N16 | 3 | `KnownKeys` is empty and not null for: a file that cannot be read, a needed certificate, a revoked key alone, a verifier of the application's own | 6 | KnownHostsVerifierTests.A_refusal_that_knows_no_key_has_an_empty_list; SshTransportCertificateTests.What_the_answer_about_a_certificate_means_depends_on_whether_the_key_is_taken_alone |
| N17 | 3 | `KnownKeys` has both of two known keys, and the message the type, fingerprint, file and line of each; a path with a control character is escaped | 6 | KnownHostsVerifierTests.A_refusal_has_every_known_key_and_names_each_line_that_holds_one |
| N18 | 3 | After `RemoveAsync` and at once `AddAsync` of the refused key: the old keys of the host's other types are refused, under an alias too, and an old key that a read-only file still holds is named; after `AddAsync` alone an old key of another type still gets in, which is why the README has both | 6 | KnownHostsVerifierTests.After_a_real_change_both_steps_leave_none_of_the_old_keys; ConfiguredHostKeyVerifierTests.After_a_real_change_both_steps_take_the_alias_of_the_refusal |
| N19 | 3 | `IsDuringConnection` is true for another key, or none of the certificate, at new keys, and false for every refusal of a connect; the README's sample offers to store a key only when it is false | 6 | SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without; SshTransportCertificateTests.Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys; RemoteReadmeTests.A_new_key_is_taken_after_a_refused_connect_and_never_in_the_middle_of_a_connection; SshTransportCertificateTests.What_the_answer_about_a_certificate_means_depends_on_whether_the_key_is_taken_alone |
| N20 | 5 | The algorithm is filled at the connect, over new keys, in the question and the exception, kept for an alias, null in a context of one's own | 6 | LegacyConnectionTests.The_question_about_a_host_and_its_refusal_say_how_it_signed; SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without; HostKeyContractTests.A_context_for_an_alias_keeps_the_certificate_and_what_the_connection_asks_of_it; HostKeyContractTests.A_context_holds_an_endpoint_and_a_key |
| N21 | 5 | Two connects wait, one by SHA-1 and one by SHA-2, same key: two questions, and the yes to one is no yes to the other | 6 | KnownHostsVerifierTests.Another_way_to_sign_is_a_question_of_its_own |
| N22 | 13 | `AcceptCertificate` for a certificate of another name connects and writes one log line with both names, escaped (row 39) | 6 | SshTransportCertificateTests.A_certificate_of_another_name_that_the_verifier_accepts_is_said_once |
| N23 | 6 | A second `StateChanged` comes for a new reason with its own `Failure`, and none for the same one (AS-2) | 7 | ForwardSetTests.A_failed_forward_tells_each_new_reason_and_none_twice |
| N24 | 6 | A lost connection is the `Failure` of `StateChanged`, and `ConnectionFailed` is not raised for it | 7 | ForwardPortTests.A_port_is_free_as_soon_as_the_connection_is_lost; ForwardPortTests.A_lost_connection_fails_what_was_started_and_the_next_one_brings_it_back |
| N25 | 7 | Each code of a refused open, a code of the server's own, a refused request and subsystem, a close in the middle; `default` is `Other` | 8 | |
| N26 | 12 | `Copy` ends on options that lead back to themselves, also behind a `Via`, with today's exception (AS-4, not settled) | 8 | |
| N27 | 12 | A jump host's object is changed: before the first connect it counts, after it no reconnect sees it, behind a `Via` neither | 8 | |
| N28 | 31 | What the README says of a key or secret that is disposed under a reconnecting connection is what happens (T-2) | 8 | |
| N29 | 9 | Two proxies in a row, each with a login: each question names its own, and no login goes to the other | 9 | |
| N30 | 13 | The endpoint for each SOCKS reply and for HTTP 403, 407, 502 and 504: the host where it was not reached, else the proxy | 9 | |
| N31 | 10 | `[::1]` finds a line that was stored for `::1`, and the other way, with port 22 and another; `[::1`, `[[::1]]` and `[name]` are refused | 10 | |
| N32 | 13 | A line of the module's own log is no longer than before, and `Escape` splits no character when it is told to cut | 10 | |
| N33 | 13 | A named pipe as an agent on Linux does what its comment says (AA-13, not settled) | 10 | |
| N34 | 8 | After the lost answer to the second rename the same call is made again: `IsTransient` is right about it (AR-1, not settled) | 11 | |
| N35 | 8 | In all four calls the old content is at `OldContentPath` or at `Path`, the new at `NewContentPath`, null once it is in place | 11 | |
| N36 | 11 | Two sessions made from one options object: each hears its own mode alone | 11 | |
| N37 | 13 | A file name with a line feed and an escape character: `ToString` of a problem and of a progress is one line without either | 11 | |
| N38 | 14 | `Completion` after a disposal, two writes at once, and a break of zero, as the contract of `ITerminalChannel` will say | 11 | |
| N39 | 19 | The prompt of `check` takes `Unknown` without a certificate problem, and nothing else | 12 | |
| N40 | 19 | Prompts with an echo, two at once, a second round after a right password: the password goes to the first one without echo, once | 12 | |
| N41 | 19 | Ctrl+C within `sftp`: the directory on the server and the folder here are gone; when the server refuses, their names are printed | 12 | |
| N42 | 17 | A run with every scenario at its limit and a full clean-up ends within what `sample.py` gives a server | 13 | |
| N43 | 17 | Agent: none and no key are `skip`; `Refused` and `Malformed` are `FAIL` | 13 | |
| N44 | 17 | After a key that was refused no second login is tried, counted at the scripted server | 13 | |
| N45 | 21 | `--legacy` reaches `ssh-config` and `reconnect` too, and without it an old server is one `FAIL` that names the option | 13 | |
| N46 | 21 | `sample.py` is red for a skip of each new scenario, and at 2013.60 for one that `--legacy` reaches | 13 | |
| N47 | 19 | The console prompt says no to `Changed`, `Revoked` and each `CertificateProblem` without reading a key | 14 | |
| N48 | 18 | Input that is redirected never answers a question, not even with `yes` in it | 14 | |
| N49 | 18 | No test of `connect` reads or writes the `~/.ssh` of its machine: the default paths come from one place of the sample, which throws in the tests, and the test program sees no change there | 14 | |
| N50 | 18 | A yes to `Legacy` holds for this connect: a new start asks again, a jump host never gets it | 14 | |
| N51 | 18 | Escape sequences in a prompt, a banner, a host name of the file and an exception reach the console escaped | 14 | |
| N52 | 21 | `sample.py` holds both starts of `connect` to the same: the password, a stack trace, the status, a question that was asked; and on its pseudo terminal it is red for a stub that echoes the password, swallows Ctrl+C or leaves the mode raw | 14 | |
| N53 | 23 | Two hosts, users or ports never share a remembered password; a name in capitals finds its own (L-19) | 15 | |
| N54 | 33 | The three tables' tests are red for a line too many and for one too few | 17 | |
| N55 | 35 | The guard is red for a mark on a type, a member or an assembly, and for a `NoWarn` of the code in any project | 18 | |

Not here, because no test can settle it: whether the SFTP rows meet their bar and what a socket read returns at full speed (the dispatches), how long the publish of the sample takes (push 1), whether an application shares one `TelnetTerminalOptions` (N36 makes it harmless).
