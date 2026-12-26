# Single clauses that no test holds, or one that proves too little

One line, one test at least, in its phase; the phase writes its name under "Tests", `Class.Method`, divided by `;`. "Weak:" names a test of the draft that stays green when the clause is broken: it is made to fail first, then mended, under its own name or a new one.

| Id | Rule | What has to be shown | Phase | Tests |
|---|---|---|---|---|
| N1 | 3 | The good open, call by call: the name `\\.\COM12`, share mode 0, overlapped, then `SetupComm(65536, 4096)`, the settings, the time-outs, one `ClearCommError` | 4 | SerialDeviceTests.A_port_is_opened_for_its_owner_alone_and_then_set |
| N2 | 3 | Each call of `Apply` that fails closes the handle; a refused `SetupComm` does not, and is logged at Debug | 4 | SerialDeviceTests.A_call_that_fails_ends_the_open_and_closes_the_port; SerialDeviceTests.A_driver_that_keeps_its_own_queues_is_opened_all_the_same |
| N3 | 6 | Each row of the table with each of its numbers, its words and `IsTransient`; 22, 31, 995 and 1167 of `GetCommState` are transient | 4 | SerialDeviceTests.A_failed_open_says_why_and_whether_to_try_again |
| N4 | 7 | What was received is not left in the shared pool once it was read, and what nobody read never goes back there (as core's `What_was_received_is_not_left_in_the_pool`) | 5 | SerialTerminalReadTests.What_was_received_is_not_left_in_the_pool |
| N5 | 7 | Weak: `SerialTerminalReadTests.A_loss_shows_with_1_MiB_unread_and_takes_nothing_of_it` lets seconds pass, so it is green without `CancelPendingFlush`: a loss and a disposal end while the clock stands | 5 | SerialTerminalReadTests.A_loss_shows_with_1_MiB_unread_and_takes_nothing_of_it; SerialTerminalReadTests.A_disposal_with_1_MiB_unread_takes_no_time |
| N6 | 14 | A value with a NUL in it is cut there; one that is empty then is left out | 4 | SerialPortNamesTests.A_name_ends_at_its_first_NUL |
| N7 | 9 | Weak: `SerialTerminalReadTests.What_comes_after_the_end_is_dropped` is green without the flag: what the driver gives after the end throws nowhere and is counted | 5 | SerialTerminalReadTests.What_comes_after_the_end_is_dropped |
| N8 | 9 | A read and a probe fail together: one exception, one close | 5 | SerialTerminalEndTests.A_read_and_a_probe_that_fail_are_one_loss |
| N9 | 9, 10 | A probe, or a read, that blocks in its call: writes go on, the end takes 2 s | 6 | SerialTerminalEndTests.A_call_that_blocks_in_the_driver_holds_no_write_and_costs_two_seconds |
| N10 | 11 | A loss that nobody awaits leaves no unobserved exception | 6 | SerialTerminalEndTests.A_loss_that_nobody_asks_for_leaves_no_unobserved_exception |
| N11 | 13 | The four numbers of `EscapeCommFunction` and the two of a break, through `ISerialCalls` | 6 | SerialDeviceTests.A_line_and_a_break_are_the_calls_of_Windows_with_their_numbers |
| N12 | 12, 13 | Weak: `SerialTerminalBreakTests.The_caller_does_not_wait_for_a_driver_that_blocks`, row `break`, is green after 30 s when `SetBreak` runs on the caller's thread | 6 | SerialTerminalBreakTests.The_caller_does_not_wait_for_a_driver_that_blocks |
| N13 | 11 | Weak: `SerialTerminalEndTests.The_trace_of_the_loss_does_not_grow_with_the_calls` counts frames that the JIT may inline, and tries writes alone: the length of the text, for every call, as core does | 6 | SerialTerminalEndTests.The_trace_of_the_loss_does_not_grow_with_the_calls |
| N14 | 3, 7, 9, 13 | `SerialHardwareTests` does all that "Tests" in `contract.md` says of it; it skips here, and compiles | 6 | SerialHardwareTests.An_adapter_that_is_pulled_out_is_lost_and_opens_again_once_it_is_back |
| N15 | 17 | `PageantPipes.Find(suffix)` on the real list of pipes gives the one that the test made with a suffix of its own, and none of another suffix | 7 | PageantPipesTests.The_pipes_of_this_computer_are_searched_for_the_suffix |
| N16 | 17 | Weak: `PageantConnectorTests.Pipes_that_are_taken_do_not_hide_the_one_that_answers` is green when it waits with 0, and `.A_pipe_that_is_taken_is_tried_again_until_it_is_free` rests on 50 ms: with the clock of the test | 7 | PageantConnectorTests.Pipes_that_are_taken_do_not_hide_the_one_that_answers; PageantConnectorTests.A_pipe_that_is_taken_is_tried_again_until_it_is_free |
| N17 | 18 | Weak: `PageantWindowTests.A_walk_without_an_end_is_left` hangs when it is broken: the delegate throws after 200 | 7 | PageantWindowTests.A_walk_without_an_end_is_left |
| N18 | 18 | A stranger's window that closes in the middle of the walk does not hide ours: the walk is done once more, and not a third time | 7 | PageantWindowTests.A_window_that_closes_in_the_middle_of_the_walk_does_not_hide_ours; PageantWindowTests.A_walk_that_finds_nothing_is_done_once_more_and_not_a_third_time |
| N19 | 19 | Weak: `PageantWindowTests.The_memory_belongs_to_the_user_and_is_open_to_nobody_else` is green without `O:` unless elevated: the descriptor itself is compared | 7 | PageantWindowTests.The_memory_belongs_to_the_user_and_is_open_to_nobody_else |
| N20 | 18 | The window is looked for anew at each exchange: Pageant ended and was started again between two requests of one stream | 8 | PageantConnectorTests.The_window_is_looked_for_at_each_exchange |
| N21 | 20 | A second exchange waits for its turn, without a thread, and runs once the first has its answer | 8 | PageantTurnTests.A_second_exchange_waits_for_its_turn_without_a_thread |
| N22 | 20 | One that waits already when the caller of the running one leaves fails at once too, and the first after the thread is back works | 8 | PageantTurnTests.Whoever_waits_or_comes_fails_at_once_when_the_caller_of_the_running_one_has_left |
| N23 | 20 | The exchange has a thread of its own and not the pool's; a cancelled one keeps its mapping until the window lets go | 8 | PageantConnectorTests.A_cancelled_exchange_has_its_own_thread_and_keeps_its_memory_until_the_window_lets_go |
| N24 | 20 | Weak: `PageantStreamTests.What_an_abandoned_exchange_throws_is_looked_at` has a control beside it: the same without the observation is seen as unobserved | 8 | PageantStreamTests.What_an_abandoned_exchange_throws_is_looked_at |
| N25 | 17, 20 | After 100 connects and exchanges no handle and no thread is left | 8 | PageantConnectorTests.Nothing_is_left_of_a_hundred_connects_and_exchanges; PageantWindowMessageTests.A_hundred_looks_at_the_owner_of_a_window_leave_no_handle |
| N26 | 20 | The words for refused, timed out, gone and a plain 0 | 8 | PageantConnectorTests.A_window_that_does_not_answer_is_named_by_the_client |
| N27 | 36 | A segment `.` or `..`, by `/` and by `\`, in the constructor and in `IdentityAgent`; a name that only holds dots, as `a..b`, is let in | 9 | SshAgentConnectorTests.A_pipe_whose_name_leads_elsewhere_is_refused; SshAgentConnectorTests.A_name_that_only_holds_dots_is_let_in; SshHostResolverLoginTests.A_pipe_that_leads_elsewhere_is_refused_with_its_line |
| N28 | 21 | A window that gives 0 to the binding still logs in, unbound | 9 | PageantLoginTests.A_window_without_an_answer_to_the_binding_still_logs_in |
| N29 | 22 | The longest target, 64 + 1 + 512 characters, is written, listed and removed by Windows | 10 | |
| N30 | 22 | Windows itself takes two cases of a name for one when it writes, also outside ASCII | 3 | CredentialManagerTests.Windows_takes_two_cases_of_a_name_for_one |
| N31 | 23 | `UserName` and `Comment` null, `Type` generic, `Persist` as asked for, read back from Windows, also when another program had written the entry with both | 10 | |
| N32 | 23 | A store whose application is written in another case sees the same entries | 10 | |
| N33 | 24 | Weak: `WindowsSecretStoreTests.A_message_escapes_what_would_reorder_it` asks `get` alone: `set` and `remove` too | 10 | |
| N34 | 25 | The bytes in Windows' memory are cleared when making the `RemoteSecret` throws | 10 | |
| N35 | 28, 29 | Weak: `SecretStoreSampleTests.A_login_that_fails_changes_nothing_in_the_store` takes the refused password that stays for right, and `.What_the_user_does_not_want_kept_is_not` begins with an empty store | 11 | |
| N36 | 29 | A jump host's password typed at the last of `MaxAttempts` is not offered; one typed at the first is | 11 | |
| N37 | 30 | The object clears every secret it holds when it is disposed, also after a login that failed and one that was cancelled | 11 | |
| N38 | 28 | A store that throws at `RemoveAsync` costs neither the login nor the next reconnect | 11 | |
