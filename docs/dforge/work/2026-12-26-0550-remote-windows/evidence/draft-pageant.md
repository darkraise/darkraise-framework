# The draft, read on 2026-12-26: Pageant and the Windows agent (rules 16 to 21)

Read, not compiled or run; the sources of PuTTY 0.85, gpg-agent and Win32-OpenSSH too. U = `src/Darkraise.Win32UI/Remote`, W = `src/Darkraise.Win32UI/Platform/Windows/Remote`,
A = `src/Darkraise/Remote/Ssh`. No compile error was found.

## Faults

- **P1 High** (rule 20) `U/PageantConnector.cs:203`: each exchange over the window has a thread and 256 KiB for up to ten minutes after it was given up, without a bound. The window serves one at
  a time, and none while it asks its user. A server with a forwarded agent can cause that question and open 1,024 channels every 30 s: 20,000 threads, 5 GB. Window only (gpg-agent, old
  Pageant). Mend: one exchange at a time in the process; the turn is awaited with the token before thread and memory exist, and the thread gives it back.
- **P2 Medium** (20) same place: a login cancelled at a prompt leaves the prompt open, and each later login waits silently for 120 s (`A/Authentication/SshAuthenticatorAgent.cs:155`), sshd's default
  grace time too, so no other method gets a turn. Mend: while a given-up exchange runs, a new one fails at once, transient: "Pageant still waits for its user."
- **P3 Medium** (README) the sample makes `new PageantConnector()` in place. A second shell of a connection that forwards another object throws `InvalidOperationException`
  (`A/SshAgentForwarder.cs:70`). Mend: say and show "one object for the login and every `ForwardAgent`".
- **P4 Low** (ground rule "Errors") `W/PageantWindow.cs:85-89`: refused (5), timed out (1460) and gone (1400) all read "did not answer". Mend: `send` returns the number, the message has it.
- **P5 Low** (20) gpg-agent's window takes 16,384 bytes; a longer one gets 0, and core skips that agent's other keys. Mend: a sentence.
- **P6 Low** (README) the prompt may open behind other windows, the application is not told, sshd's grace time runs on. Mend: a sentence.
- **P7 Low** (README) two agents hold a key and the first says no: the second is not asked (core's decision, `A/Authentication/SshAuthenticatorAgent.cs:88`). Mend: a sentence.
- **P8 Low, suspected** (core) `A/Agent/SshAgentPipeConnector.cs:43`: `//./pipe/../../UNC/host/x` in `IdentityAgent` may lead to another computer. Mend: refuse `..` segments.
- **P9 Low** (18) `U/PageantConnector.cs:118` keeps the window of the connect, dead after a restart of Pageant. Mend: find it for each exchange.
- **P10 Low, suspected** (18) `W/PageantWindow.cs:51`: a stranger's window that closes in the walk ends it before ours. Mend: walk once more.
- **P11 Low** (17-19) `W/PageantWindow.cs:32`, `W/PageantPipes.cs:27`: user, suffix and mapping name are made inside, so no test can play a stranger. Mend: internal overloads.
- **P12 Low** (ssh_config) Pageant writes its file in the ANSI code page; core throws "not text in UTF-8" (`A/Configuration/ConfigurationReader.cs:132`) for each host behind that `Include` when the
  user name is not ASCII. Mend: a sentence.
- **P13 Low** (tests) the new program needs `ManualClock`, `PumpedTestWindow.cs`, and `InternalsVisibleTo` of `Darkraise.Remote.Testing`.
- Sound: Pageant's `IdentityAgent` line; a binding refused or unanswered (core connects again, unbound); elevated programs; certificates, RSA flags; the answer's length, read once.

## Tests that prove too little

- PageantPipesTests.The_suffix_of_this_computer_stays_the_same: one process twice; green when the key is the process's own and no pipe is ever found.
- PageantWindowMessageTests.A_window_that_does_not_know_the_message_has_not_answered: green with a wrong number or struct, or a `Send` that is always false.
- PageantWindowMessageTests.A_window_of_this_user_is_found_by_its_class_and_its_title: green when every owner is taken.
- PageantConnectorTests.A_pipe_of_another_owner_is_passed_over: the only proof that the owner is asked; skipped unless elevated.
- PageantWindowTests.The_memory_belongs_to_the_user_and_is_open_to_nobody_else: green without `O:` unless elevated.
- PageantConnectorTests.Two_seconds_for_all_pipes_and_the_window_is_next: one pipe, so 2 s "each" passes; 50 ms of real time.
- PageantConnectorTests.A_pipe_that_is_taken_is_tried_again_until_it_is_free: 50 ms of real time.
- PageantConnectorTests.Pipes_that_are_taken_do_not_hide_the_one_that_answers: green when it waits with 0.
- PageantWindowTests.A_walk_without_an_end_is_left: broken, it hangs; let the delegate throw after 200.
- PageantStreamTests.What_an_abandoned_exchange_throws_is_looked_at: rests on the collector, without a control.
- PageantHardwareTests: never signs. The README's sample only builds options.

## Flows

|Id|Flow or failure|Rules|The draft's tests|To write|
|-|-|-|-|-|
|G1|List over the pipe|16, 17|real PageantConnectorTests.The_keys_are_listed_through_the_pipe|runner: Pageant|
|G2|List over the window|18-21|real PageantConnectorTests.The_keys_are_listed_through_the_window|runner: window alone|
|G3|Sign, log in over the pipe|16, 21|core SshAuthenticatorAgentTests.A_key_of_the_agent_logs_in|real: a peer; runner: Pageant|
|G4|Sign, log in over the window|18-21||real: a window that answers; runner: Pageant|
|G5|Pipe there, window not asked|16|real PageantConnectorTests.A_pipe_is_taken_and_the_window_is_not_looked_for||
|G6|gpg-agent, message-only window|18|fake PageantWindowTests.The_windows_that_only_take_messages_come_after_the_top_level_ones|device: gpg-agent|
|G7|Two agents, the first off|16|core SshAuthenticatorAgentTests.An_agent_that_is_of_no_use_ends_no_login|runner: service off, Pageant on|
|G8|Both hold the key, one says no|P7|core SshAuthenticatorAgentCertificateTests.A_key_that_was_declined_is_asked_for_once_in_a_walk||
|G9|No Pageant|16|fake PageantConnectorTests.Without_a_pipe_and_a_window_no_Pageant_answers||
|G10|Pageant started later|16||fake: the same object finds it|
|G11|Pageant ends between list and sign|21||fake: the next method; runner: kill|
|G12|The search fails|16|fake PageantConnectorTests.A_search_that_fails_is_no_Pageant_either_and_says_why||
|G13|Busy pipes in front|17|real PageantConnectorTests.Pipes_that_are_taken_do_not_hide_the_one_that_answers||
|G14|All pipes stay busy|17|real PageantConnectorTests.Two_seconds_for_all_pipes_and_the_window_is_next|real: two share 2 s|
|G15|Pipe does not open|17|real PageantConnectorTests.A_pipe_that_does_not_open_is_passed_over||
|G16|A stranger's pipe|17|real PageantConnectorTests.A_pipe_of_another_owner_is_passed_over|real: not elevated|
|G17|A name that leads elsewhere|17|fake PageantPipesTests.Any_other_name_is_refused||
|G18|A pipe's server acts as the user|17|real PageantConnectorTests.The_server_of_a_pipe_does_not_learn_who_asks||
|G19|A stranger's window|18|fake PageantWindowTests.A_window_of_somebody_else_does_not_hide_ours|real: another SID|
|G20|Endless windows|18|fake PageantWindowTests.A_walk_without_an_end_is_left||
|G21|A stranger made the mapping|19||real: nothing is sent|
|G22|Window gives 0, or is gone|20|real PageantConnectorTests.A_window_that_does_not_answer_is_named_by_the_client|real: the number|
|G23|Binding refused|21|core SshAgentBindingTests.Only_the_word_for_success_is_a_binding|runner: Pageant|
|G24|Binding unanswered or hung up on|21|core SshAgentBindingTests.An_agent_that_has_no_answer_is_connected_to_once_more_and_not_bound|fake: window; runner: service|
|G25|Answer empty or too long|21|real PageantWindowTests.An_answer_of_a_length_that_no_message_has_is_refused||
|G26|Longest request and answer|19|real PageantWindowTests.The_longest_request_and_the_longest_answer_fill_the_memory||
|G27|Request too long|21|fake PageantStreamTests.A_request_of_a_length_that_no_message_has_ends_the_stream||
|G28|Agent without keys|21|core SshAgentClientTests.An_agent_without_keys_lists_none|runner: Pageant, service|
|G29|Cancelled before the search|16|fake PageantConnectorTests.A_connect_that_was_cancelled_before_it_began_looks_for_nothing||
|G30|Cancelled at a pipe|16|real PageantConnectorTests.A_connect_that_is_cancelled_at_a_pipe_does_not_go_on_to_the_window||
|G31|Cancelled in an exchange|20|fake PageantStreamTests.A_cancelled_write_returns_although_the_exchange_goes_on||
|G32|Prompt left open, new login|P2||fake: next method at once; runner: `--encrypted`|
|G33|Disposed in an exchange|21|real PageantConnectorTests.A_client_that_is_disposed_does_not_wait_for_the_window||
|G34|Disposed, answer unread|21|fake PageantStreamTests.A_disposed_stream_gives_away_no_answer||
|G35|A given-up exchange fails late|20|fake PageantStreamTests.What_an_abandoned_exchange_throws_is_looked_at||
|G36|Declined at the prompt|21|core SshAuthenticatorAgentTests.A_key_that_the_agent_refuses_to_use_is_one_that_was_not_signed_for|device: Cancel|
|G37|Certificate|21|core SshAgentCertificateTests.A_signature_is_asked_for_with_the_blob_that_the_agent_listed||
|G38|Security key in Windows' agent|-|core SshAuthenticatorSecurityKeyTests.The_application_is_told_when_the_server_would_take_the_key|device: touch|
|G39|Forwarding: list, sign|21|core SshAgentForwardingTests.A_program_on_the_server_lists_the_keys_and_signs_with_one|fake: connector|
|G40|Many channels in a prompt|P1||fake: 100 channels, one thread|
|G41|A channel closes in a prompt|21|core SshAgentForwardingTests.A_channel_that_the_server_closes_lets_go_of_the_agent||
|G42|Two shells forward Pageant|P3|core SshAgentForwardingTests.Sessions_that_are_open_together_forward_one_agent||
|G43|Forwarding, no Pageant|16|core SshAgentForwardingTests.An_agent_that_cannot_be_reached_is_a_channel_that_cannot_connect||
|G44|Jump host, reconnect|16||fake: one object for both|
|G45|Connects at once|16|real PageantConnectorTests.One_connector_serves_two_connects_at_once||
|G46|Pageant's `IdentityAgent` line|-|core SshHostResolverLoginTests.An_agent_is_a_variable_a_socket_or_a_pipe|core: quoted, a space; runner: its file|
|G47|Its pipe gone; Windows' agent off|-|core SshAgentConnectorTests.A_pipe_that_does_not_exist_is_given_up_soon|runner: service stopped|
|G48|Its file empty, or not UTF-8|P12||core: none; line named|
|G49|Resolved host plus connector|(b)||fake: login, jump host, `ForwardAgent`|
|G50|Windows' agent: list, sign|-|core SshAgentConnectorTests.An_agent_answers_over_a_named_pipe|runner: the service|
|G51|Elevated program, normal Pageant|17, 19||device: both ways|

## Gaps

|Rule|What has to be shown|
|-|-|
|18|A window of another SID is refused by the real call|
|20|After many were given up, one thread and one mapping are left (P1, P2)|
|17|A pipe of another owner is refused, not elevated|
|16-21|A signature and a login through `PageantConnector`, both ways: nothing signs over it today|
|19|A mapping name that exists: nothing is written or sent|
|17|The suffix is the same in another process|
|21|A window that gives 0 to the binding still logs in, unbound|
|20|Cancelled, not disposed: the mapping stays until the window lets go|
|20|The message as a window gets it; ten minutes; Windows' number when it fails|
|17|Two busy pipes share the 2 s; no wait with 0|
|17|`PageantPipes.Find` on the real list of pipes|
|16, 18|The public constructor on real pipes and a real message-only window|
|16|The connector with forwarding, a jump host, a reconnect|
|20|The exchange has a thread of its own, not the pool's|
|17, 20|No handle or thread is left after 100 connects|

## Faults to plant

|Rule|The fault|File, the text that stands there once|Tests that go red|
|-|-|-|-|
|17|Every owner is taken|`U/PageantConnector.cs` `isOwn = PageantPipes.IsOwnedBy(pipe, user);`|A_pipe_of_another_owner_is_passed_over|
|17|`/` is let in|`W/PageantPipes.cs` `c is '/' or '\\'`|Any_other_name_is_refused|
|17|Control characters are let in|`W/PageantPipes.cs` `char.IsControl(c)`|A_name_with_a_control_character_is_refused|
|17|The server may act as the user|`U/PageantConnector.cs` `TokenImpersonationLevel.Anonymous`|The_server_of_a_pipe_does_not_learn_who_asks|
|17|The suffix is the process's own|`W/PageantPipes.cs` `NativeMethods.CRYPTPROTECTMEMORY_CROSS_PROCESS`|to write: another process|
|18|Every window is ours|`W/PageantWindow.cs` `return identity.User == user;`|to write: another SID|
|19|Everybody may open the memory|`W/PageantWindow.cs` `O:{user}D:P(A;;GA;;;{user})`|The_memory_belongs_to_the_user_and_is_open_to_nobody_else|
|19|A stranger's mapping is used|`W/PageantWindow.cs` `error == NativeMethods.ERROR_ALREADY_EXISTS`|to write: the name exists|
|21|Any length is taken|`U/PageantStream.cs` `length is 0 or > MaxLength`|A_request_of_a_length_that_no_message_has_ends_the_stream|
|20|A late failure is not observed|`U/PageantStream.cs` `ObserveLater(exchanging);`|What_an_abandoned_exchange_throws_is_looked_at|
|21|Dispose ends nothing|`U/PageantStream.cs` `_ = _closing.CancelAsync();`|A_client_that_is_disposed_does_not_wait_for_the_window|

## A real Pageant on CI

- **File:** `https://the.earth.li/~sgtatham/putty/0.85/w64/pageant.exe`, SHA-256 `3bd76b57fcd09acc948268c753ea2077b0c557ca435323301a9b572661f98ecd`.
- **Keys:** `pageant.exe key.ppk`; `--encrypted key.ppk` asks at the first use (G32). PuTTY's format only: `Key.PuTTY3.Ed25519.ppk` in `tests/assets/verification/remote-vectors/ppk.json`.
  List until the key is there: it comes after the pipe. `--openssh-config FILE` writes the line of G46.
- **End:** no option. Kill the started PID, or send `WM_CLOSE` to the window of class `PageantSysTray`. A wrong file, or a second start without a key, hangs in a message box: limit its time.
- **Desktop:** hidden windows only, so a window station is enough; it goes on without a tray.
- **Window alone:** `new PageantConnector(() => [], () => PageantWindow.Find("Pageant", "Pageant"), PageantWindow.Send)`.
- **Windows' agent:** there and `Disabled` on the 2022 image (actions/runner-images issue 7169). `Set-Service ssh-agent -StartupType Manual; Start-Service ssh-agent`; then
  `C:\Windows\System32\OpenSSH\ssh-add.exe key` by full path (Git has one too), the key file open to its user alone (`icacls`). At the end `ssh-add -d` for its own key, never `-D`, as "Tests" in `contract.md` says (keys stay stored),
  `Stop-Service`, `Disabled`. A missing service fails the job.
- **Not verified:** any of it by a run; the service on today's `windows-latest`; that its user is elevated, as the owner tests need.
