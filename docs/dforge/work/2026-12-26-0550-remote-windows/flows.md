# Every flow and failure of part 10, and the tests that prove it

Levels: `fake`, `real`, `vault`, `core`, `runner`, `port`, `device`, as "Tests" in `contract.md` says. "The draft's tests" stand in the draft or in today's tree and are taken as they are, but for those of the level `vault`, which phase 2 moves into `CredentialManagerTests`, and where a gap of `gaps.md` calls one weak. "To write" is `level phase`; the
phase writes under "Written" the tests it made, `level Class.Method`, divided by `;`. A flow with nothing to write is proved by the tests it names. Where a row says "not proved", the plan says why and who could.

## Serial ports

| Id | Flow or failure | Rules | The draft's tests | To write | Written |
|---|---|---|---|---|---|
| E1 | open: flow control, DTR, RTS | 4 | fake SerialDeviceTests.The_flags_say_who_drives_the_lines | fake 4, port 3 | fake SerialDeviceTests.A_port_is_opened_for_its_owner_alone_and_then_set; port RunnerPortTests.A_port_of_the_runner_opens_and_keeps_its_settings |
| E2 | open: speed, framing | 4 | fake SerialDeviceTests.The_framing_has_the_numbers_of_Windows | - | |
| E3 | open: the last program's settings | 4 | fake SerialDeviceTests.Nothing_of_the_settings_before_is_left | - | |
| E4 | open: time-outs | 5 | fake SerialDeviceTests.A_read_waits_for_the_first_byte_and_a_write_for_as_long_as_it_takes | fake 4 | fake SerialDeviceTests.A_port_is_opened_for_its_owner_alone_and_then_set |
| E5 | wrong option | 1, 2 | fake SerialTerminalOptionsTests.A_wrong_value_is_refused_before_anything_is_opened | - | |
| E6 | a name that leads elsewhere | 1 | fake SerialPortNamesTests.Any_other_name_is_refused | - | |
| E7 | no such port; it comes back and the next try opens it | 6 | real SerialDeviceTests.A_port_that_does_not_exist_is_not_opened | fake 4 | fake SerialDeviceTests.A_port_that_is_gone_opens_with_the_same_call_once_it_is_back |
| E8 | no serial port | 3, 6 | real SerialDeviceTests.A_device_that_is_no_serial_port_is_refused | - | |
| E9 | refused, so closed again | 3 | real SerialDeviceTests.A_device_that_is_refused_is_closed_again | - | |
| E10 | in use, settings refused, each number of the table | 6 | fake SerialDeviceTests.A_failed_open_says_why_and_whether_to_try_again | fake 4 | fake SerialDeviceTests.A_call_that_fails_ends_the_open_and_closes_the_port |
| E11 | cancelled before the open | 2 | fake SerialTerminalOptionsTests.A_cancelled_token_opens_nothing | - | |
| E12 | cancelled, opens late | 2 | fake SerialTerminalOptionsTests.A_cancelled_open_returns_at_once_and_a_port_that_opens_later_is_closed | - | |
| E13 | cancelled, fails late: nothing is left unobserved | 2 | - | fake 4 | fake SerialTerminalOptionsTests.A_cancelled_open_that_fails_later_leaves_no_unobserved_exception |
| E14 | read in parts | 7 | fake SerialTerminalReadTests.What_the_port_receives_is_read_in_order_in_parts_of_any_length | - | |
| E15 | cancelled read, while bytes come | 7 | fake SerialTerminalReadTests.A_cancelled_read_loses_nothing_and_does_not_reach_the_driver | fake 5 | fake SerialTerminalReadTests.Bytes_that_come_while_a_read_is_cancelled_are_there_for_the_next_one |
| E16 | empty buffer, two readers | 14 | fake SerialTerminalReadTests.An_empty_buffer_and_a_second_reader_are_refused | - | |
| E17 | driver gives 0 | 8 | fake SerialTerminalReadTests.A_driver_that_has_nothing_is_asked_whether_the_port_is_there_and_left_alone_for_a_while | - | |
| E18 | 1 MiB unread | 7 | fake SerialTerminalReadTests.With_1_MiB_unread_the_driver_is_left_alone_until_half_of_it_is_read | - | |
| E19 | bytes lost in the driver | 15 | fake SerialTerminalLogTests.Lost_bytes_are_warned_of_once_until_a_probe_is_clean | - | |
| E20 | both ways, real handle | 7, 12 | real SerialDeviceTests.A_terminal_runs_over_a_real_handle_until_the_far_end_is_gone | - | |
| E21 | write in pieces | 12 | fake SerialTerminalWriteTests.A_write_reaches_the_driver_in_pieces_of_4_KB_at_most | - | |
| E22 | many writers, empty write | 12 | fake SerialTerminalWriteTests.Writes_arrive_in_the_order_they_were_called | - | |
| E23 | cancelled in the driver | 12 | fake SerialTerminalWriteTests.A_cancelled_write_returns_at_once_and_the_next_one_waits_until_the_driver_has_let_go | - | |
| E24 | cancelled between pieces, its memory written over | 12 | fake SerialTerminalWriteTests.What_was_sent_of_a_cancelled_write_stays_sent_and_the_rest_is_not | fake 6 | fake SerialTerminalWriteTests.Nothing_is_read_from_the_memory_of_a_caller_that_has_left |
| E25 | cancelled before its turn | 12 | fake SerialTerminalWriteTests.A_write_that_is_cancelled_before_its_turn_is_not_sent | - | |
| E26 | flow control holds a write | 13 | fake SerialTerminalBreakTests.A_break_and_a_line_do_not_wait_for_a_write_nor_a_line_for_a_break | - | |
| E27 | held write cancelled, bytes read beside it | 5, 12 | real SerialDeviceTests.A_cancelled_write_ends | real 6 | real SerialDeviceTests.Bytes_are_read_beside_a_write_that_waits_and_after_it_is_cancelled |
| E28 | break, its time | 13 | fake SerialTerminalBreakTests.A_break_holds_the_line_for_its_time | - | |
| E29 | no break in the device | 13 | fake SerialTerminalBreakTests.A_device_without_a_break_gives_false_and_goes_on | - | |
| E30 | cancelled break | 13 | fake SerialTerminalBreakTests.A_cancelled_break_returns_at_once_and_frees_the_line | - | |
| E31 | break does not end | 13 | fake SerialTerminalBreakTests.A_break_that_does_not_end_is_the_loss_of_the_port | - | |
| E32 | DTR, RTS set: true raises, false lowers | 13 | fake SerialTerminalBreakTests.A_line_is_raised_and_lowered | fake 6 | fake SerialDeviceTests.A_line_and_a_break_are_the_calls_of_Windows_with_their_numbers |
| E33 | line that flow control drives | 13 | fake SerialTerminalBreakTests.A_line_that_the_flow_control_drives_is_not_set | - | |
| E34 | line refused | 13 | fake SerialTerminalBreakTests.A_line_that_the_device_refuses_is_no_loss | - | |
| E35 | loss by a read | 9 | fake SerialTerminalEndTests.A_read_that_fails_is_the_loss_of_the_port | - | |
| E36 | loss by a write | 9 | fake SerialTerminalEndTests.A_write_that_fails_is_the_loss_of_the_port | - | |
| E37 | loss by a probe | 9 | fake SerialTerminalEndTests.A_probe_finds_a_loss_that_neither_a_read_nor_a_write_shows | - | |
| E38 | loss by a break or line | 9, 13 | fake SerialTerminalBreakTests.A_refusal_of_a_port_that_is_gone_is_its_loss | - | |
| E39 | last bytes at a loss | 7, 11 | fake SerialTerminalReadTests.The_last_bytes_of_a_lost_port_are_read_before_the_loss | - | |
| E40 | calls that wait at a loss | 11 | fake SerialTerminalEndTests.A_loss_wakes_every_call_that_waits | - | |
| E41 | calls after a loss, and nobody asks | 11 | fake SerialTerminalEndTests.After_a_loss_every_call_throws_the_same_exception | fake 6 | fake SerialTerminalEndTests.A_loss_that_nobody_asks_for_leaves_no_unobserved_exception |
| E42 | driver hangs: read, write, probe, the call of a read, close | 10 | fake SerialTerminalEndTests.A_driver_that_hangs_costs_two_seconds | fake 6 | fake SerialTerminalEndTests.A_call_that_blocks_in_the_driver_holds_no_write_and_costs_two_seconds |
| E43 | dispose, idle; two at once | 10, 11 | fake SerialTerminalEndTests.To_dispose_a_terminal_frees_its_port | fake 6 | fake SerialTerminalEndTests.Two_that_dispose_it_at_once_wait_for_the_same_end |
| E44 | dispose, calls wait, 1 MiB unread, clock still | 11 | fake SerialTerminalEndTests.To_dispose_a_terminal_wakes_every_call_that_waits | fake 6 | fake SerialTerminalEndTests.To_dispose_a_terminal_with_1_MiB_unread_wakes_every_call_and_takes_no_time |
| E45 | dispose in a break | 10, 13 | fake SerialTerminalEndTests.A_break_is_ended_before_the_port_is_closed | - | |
| E46 | dispose after a loss | 11 | fake SerialTerminalEndTests.A_terminal_that_is_disposed_after_a_loss_is_disposed_and_stays_lost | - | |
| E47 | caller blocks behind a call | 12 | fake SerialTerminalEndTests.What_stands_behind_a_call_may_block_until_the_end | - | |
| E48 | port list: a key with odd values, no key | 14 | fake SerialPortNamesTests.What_is_no_name_is_left_out_and_a_name_stands_there_once | real 4 | real SerialPortNamesTests.The_ports_are_the_data_of_the_values_of_a_key |
| E49 | log, never data | 15 | fake SerialTerminalLogTests.The_log_tells_what_was_done_to_the_port_and_never_its_data | - | |
| E50 | logger throws | 15 | fake SerialTerminalLogTests.A_logger_that_throws_ends_nothing | - | |
| E51 | pulled out, replugged (adapter and person) | 9, 10 | device SerialHardwareTests.An_adapter_that_is_pulled_out_is_lost_and_opens_again_once_it_is_back | - | |
| E52 | all at once, from a seed | 7, 8, 9, 10, 11, 12, 13 | - | fake 6 | fake SerialTerminalScheduleTests.No_schedule_breaks_a_rule |
| E53 | a cancelled write that the driver ends with another error is no loss | 9, 12 | - | fake 6 | fake SerialTerminalWriteTests.A_cancelled_write_that_the_driver_ends_with_another_error_is_no_loss; fake SerialTerminalWriteTests.A_cancelled_write_that_fails_on_a_port_that_is_gone_is_its_loss |

## Pageant and Windows' agent

| Id | Flow or failure | Rules | The draft's tests | To write | Written |
|---|---|---|---|---|---|
| G1 | List over the pipe | 16, 17 | real PageantConnectorTests.The_keys_are_listed_through_the_pipe | runner 3 | runner RunnerPageantTests.Pageant_lists_its_key_through_its_pipe |
| G2 | List over the window | 18, 19, 20, 21 | real PageantConnectorTests.The_keys_are_listed_through_the_window | runner 3 | runner RunnerPageantTests.Pageant_lists_its_key_through_its_window_alone |
| G3 | Sign, log in over the pipe | 16, 21 | core SshAuthenticatorAgentTests.A_key_of_the_agent_logs_in | real 9, runner 9 | real PageantLoginTests.A_key_of_Pageants_pipe_logs_in; runner RunnerPageantTests.A_key_of_Pageant_logs_in |
| G4 | Sign, log in over the window | 18, 19, 20, 21 | - | fake 9, runner 9 | fake PageantLoginTests.A_key_of_Pageants_window_logs_in; runner RunnerPageantTests.A_key_of_Pageant_logs_in |
| G5 | Pipe there, window not asked | 16 | real PageantConnectorTests.A_pipe_is_taken_and_the_window_is_not_looked_for | - | |
| G6 | gpg-agent, message-only window (the real one: not proved) | 18 | fake PageantWindowTests.The_windows_that_only_take_messages_come_after_the_top_level_ones | - | |
| G7 | Two agents, the first off | 16 | core SshAuthenticatorAgentTests.An_agent_that_is_of_no_use_ends_no_login | runner 9 | runner RunnerAgentOffTests.Without_Windows_agent_a_login_goes_on_with_Pageant |
| G8 | Both hold the key, one says no | 37 | core SshAuthenticatorAgentCertificateTests.A_key_that_was_declined_is_asked_for_once_in_a_walk | - | |
| G9 | No Pageant | 16 | fake PageantConnectorTests.Without_a_pipe_and_a_window_no_Pageant_answers | - | |
| G10 | Pageant started later, the same object finds it | 16 | - | fake 7 | fake PageantConnectorTests.One_connector_finds_a_Pageant_that_is_started_later_and_misses_one_that_has_ended |
| G11 | Pageant ends between list and sign, or was started again | 21 | - | fake 9, runner 9 | fake PageantLoginTests.A_Pageant_that_ends_between_the_list_and_the_signature_costs_its_method_alone; fake PageantLoginTests.A_Pageant_that_was_started_again_after_the_list_signs; runner RunnerPageantTests.A_Pageant_that_ends_before_it_signs_costs_its_method_and_the_next_one_logs_in |
| G12 | The search fails | 16 | fake PageantConnectorTests.A_search_that_fails_is_no_Pageant_either_and_says_why | - | |
| G13 | Busy pipes in front | 17 | real PageantConnectorTests.Pipes_that_are_taken_do_not_hide_the_one_that_answers | - | |
| G14 | All pipes stay busy: 2 s together, not each | 17 | real PageantConnectorTests.Two_seconds_for_all_pipes_and_the_window_is_next | real 7 | real PageantConnectorTests.Pipes_that_stay_busy_share_the_two_seconds |
| G15 | Pipe does not open | 17 | real PageantConnectorTests.A_pipe_that_does_not_open_is_passed_over | - | |
| G16 | A stranger's pipe | 17 | real PageantConnectorTests.A_pipe_of_another_owner_is_passed_over | real 7 | real PageantConnectorTests.Only_a_pipe_of_the_user_is_asked |
| G17 | A name that leads elsewhere | 17 | fake PageantPipesTests.Any_other_name_is_refused | - | |
| G18 | A pipe's server acts as the user | 17 | real PageantConnectorTests.The_server_of_a_pipe_does_not_learn_who_asks | - | |
| G19 | A stranger's window | 18 | fake PageantWindowTests.A_window_of_somebody_else_does_not_hide_ours | real 7 | real PageantWindowMessageTests.A_window_is_its_users_and_nobody_elses |
| G20 | Endless windows | 18 | fake PageantWindowTests.A_walk_without_an_end_is_left | - | |
| G21 | A stranger made the mapping | 19 | - | real 7 | real PageantWindowTests.Memory_that_somebody_else_has_made_is_not_used |
| G22 | Window gives 0, or is gone: its number | 20 | real PageantConnectorTests.A_window_that_does_not_answer_is_named_by_the_client | real 8 | real PageantWindowMessageTests.A_window_that_is_gone_is_named_with_the_number_of_Windows; real PageantWindowMessageTests.A_window_that_does_not_know_the_message_has_not_answered |
| G23 | Binding refused | 21 | core SshAgentBindingTests.Only_the_word_for_success_is_a_binding | runner 9 | runner RunnerPageantTests.Pageant_refuses_the_binding_and_signs_all_the_same |
| G24 | Binding unanswered or hung up on, over the window | 21 | core SshAgentBindingTests.An_agent_that_has_no_answer_is_connected_to_once_more_and_not_bound | fake 9 | fake PageantLoginTests.A_window_without_an_answer_to_the_binding_still_logs_in |
| G25 | Answer empty or too long | 21 | real PageantWindowTests.An_answer_of_a_length_that_no_message_has_is_refused | - | |
| G26 | Longest request and answer | 19 | real PageantWindowTests.The_longest_request_and_the_longest_answer_fill_the_memory | - | |
| G27 | Request too long | 21 | fake PageantStreamTests.A_request_of_a_length_that_no_message_has_ends_the_stream | - | |
| G28 | Agent without keys | 21 | core SshAgentClientTests.An_agent_without_keys_lists_none | - | |
| G29 | Cancelled before the search | 16 | fake PageantConnectorTests.A_connect_that_was_cancelled_before_it_began_looks_for_nothing | - | |
| G30 | Cancelled at a pipe | 16 | real PageantConnectorTests.A_connect_that_is_cancelled_at_a_pipe_does_not_go_on_to_the_window | - | |
| G31 | Cancelled in an exchange | 20 | fake PageantStreamTests.A_cancelled_write_returns_although_the_exchange_goes_on | - | |
| G32 | Question left open, new login: the next method at once | 20 | - | fake 8, runner 9 | fake PageantLoginTests.A_login_behind_an_open_question_goes_on_with_its_next_method_at_once; runner RunnerPageantTests.A_login_behind_a_question_of_Pageant_goes_on_with_its_next_method |
| G33 | Disposed in an exchange | 21 | real PageantConnectorTests.A_client_that_is_disposed_does_not_wait_for_the_window | - | |
| G34 | Disposed, answer unread | 21 | fake PageantStreamTests.A_disposed_stream_gives_away_no_answer | - | |
| G35 | A given-up exchange fails late | 20 | fake PageantStreamTests.What_an_abandoned_exchange_throws_is_looked_at | - | |
| G36 | Declined at the question (Pageant's own button: not proved) | 21 | core SshAuthenticatorAgentTests.A_key_that_the_agent_refuses_to_use_is_one_that_was_not_signed_for | - | |
| G37 | Certificate | 21 | core SshAgentCertificateTests.A_signature_is_asked_for_with_the_blob_that_the_agent_listed | - | |
| G38 | Security key in Windows' agent (the touch: not proved) | 37 | core SshAuthenticatorSecurityKeyTests.The_application_is_told_when_the_server_would_take_the_key | - | |
| G39 | Forwarding: list, sign | 21 | core SshAgentForwardingTests.A_program_on_the_server_lists_the_keys_and_signs_with_one | fake 9 | fake PageantLoginTests.A_program_on_the_server_lists_the_keys_of_Pageant_and_signs_with_one |
| G40 | 100 channels given up during one question | 20 | - | fake 8 | fake PageantConnectorTests.A_hundred_channels_that_are_given_up_during_one_question_cost_one_thread_and_one_mapping |
| G41 | A channel closes in a prompt | 21 | core SshAgentForwardingTests.A_channel_that_the_server_closes_lets_go_of_the_agent | - | |
| G42 | Two shells forward Pageant | 35 | core SshAgentForwardingTests.Sessions_that_are_open_together_forward_one_agent | - | |
| G43 | Forwarding, no Pageant | 16 | core SshAgentForwardingTests.An_agent_that_cannot_be_reached_is_a_channel_that_cannot_connect | - | |
| G44 | Jump host and reconnect with one object | 16, 35 | - | fake 9 | fake PageantLoginTests.One_connector_serves_the_jump_host_and_the_host_at_every_reconnect |
| G45 | Connects at once | 16 | real PageantConnectorTests.One_connector_serves_two_connects_at_once | - | |
| G46 | Pageant's `IdentityAgent` line: quoted, with a space; its real file | 36 | core SshHostResolverLoginTests.An_agent_is_a_variable_a_socket_or_a_pipe | core 9, runner 9 | core SshHostResolverLoginTests.The_file_that_Pageant_writes_names_its_pipe; runner RunnerPageantTests.The_file_that_Pageant_writes_logs_in_a_host_of_ssh_config |
| G47 | Its pipe gone; Windows' agent off | 37 | core SshAgentConnectorTests.A_pipe_that_does_not_exist_is_given_up_soon | runner 3 | runner RunnerAgentOffTests.Without_Windows_agent_a_login_goes_on_with_its_next_method |
| G48 | Its file not there, empty, or not UTF-8 | 36 | - | core 9 | core SshHostResolverLoginTests.Without_its_file_or_a_line_in_it_Pageant_changes_nothing; core SshHostResolverLoginTests.A_line_of_Pageant_that_is_not_UTF_8_is_named_by_its_file_and_number |
| G49 | Resolved host plus connector: login, jump host, `ForwardAgent` | 35 | - | fake 9 | fake RemoteReadmeTests.A_host_of_ssh_config_uses_pageant |
| G50 | Windows' agent: list, sign | 37 | core SshAgentConnectorTests.An_agent_answers_over_a_named_pipe | runner 3 | runner RunnerAgentTests.Windows_own_agent_lists_a_key_and_logs_in_with_it |
| G51 | Elevated program, normal Pageant (not proved) | 17, 19 | - | - | |
| G52 | a pipe path with `..` or `.` in `ssh_config` and in code | 36 | - | core 9 | core SshAgentConnectorTests.A_pipe_whose_name_leads_elsewhere_is_refused; core SshHostResolverLoginTests.A_pipe_that_leads_elsewhere_is_refused_with_its_line |
| G53 | a page of the README: one object for login, forwarding, a resolved host | 35 | fake RemoteReadmeTests.The_sample_of_a_section_is_the_body_of_its_test | fake 9 | fake RemoteReadmeTests.A_login_can_use_both_agents_of_windows; fake RemoteReadmeTests.A_host_of_ssh_config_uses_pageant |

## Secret storage

| Id | Flow or failure | Rules | The draft's tests | To write | Written |
|---|---|---|---|---|---|
| V1 | Keep, read, list, remove | 23 | vault CredentialManagerTests.The_store_keeps_its_secrets_in_the_credential_manager | - | |
| V2 | A newer secret replaces the old one | 23 | fake WindowsSecretStoreTests.A_secret_is_kept_under_the_application_and_the_name_until_it_is_removed | vault 10 | vault CredentialManagerTests.A_newer_secret_replaces_the_old_one_and_each_length_up_to_the_limit_is_kept |
| V3 | The name in another case | 22 | fake WindowsSecretStoreTests.A_name_is_compared_without_regard_to_case | vault 10 | vault CredentialManagerTests.An_application_and_a_name_in_another_case_mean_the_same_entry |
| V4 | An empty secret | 23 | fake WindowsSecretStoreTests.An_empty_secret_is_kept_and_is_not_none | vault 10 | vault CredentialManagerTests.A_newer_secret_replaces_the_old_one_and_each_length_up_to_the_limit_is_kept |
| V5 | A secret of 2,560 bytes, and of one more | 22 | fake WindowsSecretStoreTests.A_secret_has_at_most_2560_bytes | vault 10 | vault CredentialManagerTests.A_newer_secret_replaces_the_old_one_and_each_length_up_to_the_limit_is_kept |
| V6 | A name that is refused | 22 | fake WindowsSecretStoreTests.A_name_that_the_rules_refuse_never_reaches_the_vault | - | |
| V7 | Slash, backslash, colon, other scripts, 512 characters | 22 | fake WindowsSecretStoreTests.A_name_may_hold_everything_else_and_512_characters | vault 10 | vault CredentialManagerTests.The_list_holds_every_name_that_the_store_wrote_and_each_has_its_own_secret |
| V8 | Spaces at the ends of a name | 22 | - | vault 3 | vault CredentialManagerTests.Windows_keeps_spaces_at_the_ends_of_a_name |
| V9 | An application's name that is refused, also one with `:target=` in it, in any case | 23 | fake WindowsSecretStoreTests.An_application_has_1_to_64_characters_and_no_slash_wildcard_or_control_character | fake 10 | fake WindowsSecretStoreTests.An_application_does_not_hold_what_Windows_takes_for_the_end_of_a_namespace; fake WindowsSecretStoreTests.A_name_does_not_hold_what_Windows_takes_for_the_end_of_a_namespace |
| V10 | An application with `:` or `=` | 23 | - | vault 3 | vault CredentialManagerTests.Windows_keeps_a_colon_and_an_equals_sign_in_an_application; vault CredentialManagerTests.Windows_finds_an_entry_without_the_LegacyGeneric_at_its_start |
| V11 | No entry of that name | 24 | vault CredentialManagerTests.Windows_keeps_a_generic_credential_without_a_user_name | vault 10 | vault CredentialManagerTests.A_name_without_an_entry_is_none_and_no_failure |
| V12 | The list holds all that the store wrote | 23 | - | vault 10 | vault CredentialManagerTests.The_list_holds_every_name_that_the_store_wrote_and_each_has_its_own_secret |
| V13 | The list with other programs' entries | 23 | fake CredentialVaultTests.A_list_gives_the_generic_targets_and_clears_every_secret | vault 10 | vault CredentialManagerTests.The_list_leaves_out_what_is_another_programs; vault CredentialManagerTests.The_list_of_the_vault_leaves_out_the_password_of_a_server |
| V14 | Another program wrote the entry | 23 | - | vault 10 | vault CredentialManagerTests.An_entry_has_no_user_name_and_no_comment_also_in_place_of_one_that_had_both |
| V15 | Another program deletes it, or writes it as UTF-16 (the Control Panel itself: not proved) | 23 | - | vault 10 | vault CredentialManagerTests.Another_program_may_delete_an_entry_or_write_it_as_UTF_16 |
| V16 | It stays after logging off: `Persist` read back | 23 | - | runner 3 | runner RunnerCredentialTests.What_the_store_keeps_outlives_the_logon_and_stays_on_this_computer |
| V17 | It does not roam: the same | 23 | - | runner 3 | runner RunnerCredentialTests.What_the_store_keeps_outlives_the_logon_and_stays_on_this_computer |
| V18 | Logon without a store, 1312 (a real SSH logon: not proved) | 24 | fake WindowsSecretStoreTests.A_vault_that_fails_is_an_exception_with_the_number_and_never_none | - | |
| V19 | Cancelled before it starts | 26 | fake WindowsSecretStoreTests.A_call_cancelled_before_it_starts_never_reaches_the_vault | - | |
| V20 | Cancelled while it runs | 26 | fake WindowsSecretStoreTests.A_call_runs_off_the_callers_thread_and_ends_once_it_was_started | - | |
| V21 | Secret disposed before the call | 25 | fake WindowsSecretStoreTests.A_secret_disposed_before_the_call_runs_leaves_the_entry_as_it_was | - | |
| V22 | Secret disposed during the call | 25 | fake WindowsSecretStoreTests.A_secret_disposed_while_it_is_copied_leaves_the_entry_as_it_was | - | |
| V23 | The store's copy is cleared | 25 | fake WindowsSecretStoreTests.The_copy_handed_to_windows_is_cleared_and_the_secret_stays_the_callers | - | |
| V24 | Windows' copy is cleared | 25 | fake CredentialVaultTests.A_secret_is_taken_out_of_windows_memory_and_cleared_there | - | |
| V25 | Many calls at once | 22 | - | vault 10 | vault CredentialManagerTests.Many_calls_at_once_each_get_what_is_theirs |
| V26 | Login, nothing stored; stored and right; stored and wrong | 28 | core SecretStoreSampleTests.A_password_is_asked_for_only_when_none_is_stored_or_the_stored_one_is_refused | - | |
| V27 | Login, refused, the user keeps nothing: it is gone and not sent again | 28 | - | core 11 | core SecretStoreSampleTests.A_refused_password_goes_also_when_the_user_keeps_no_other |
| V28 | Login, typed wrong, then right | 29 | core SecretStoreSampleTests.The_password_that_let_the_user_in_is_kept_and_not_one_before_it | - | |
| V29 | Login, nobody to ask | 30 | - | core 11 | core SecretStoreSampleTests.With_nobody_to_ask_a_stored_password_is_sent_once |
| V30 | Login that fails | 29 | core SecretStoreSampleTests.A_login_that_fails_changes_nothing_in_the_store | - | |
| V31 | Login, the store fails | 28, 29 | core SecretStoreSampleTests.A_store_that_fails_costs_neither_the_login_nor_the_session | - | |
| V32 | Login cancelled while the user types | 30 | core SecretStoreSampleTests.A_password_that_is_typed_after_the_connect_was_cancelled_is_cleared | - | |
| V33 | Login over a jump host: each password under its own entry | 27 | - | core 11 | core SecretStoreSampleTests.A_jump_host_and_its_target_have_an_entry_each |
| V34 | Three reconnects with a wrong stored password: it is sent once | 28, 30 | - | core 11 | core SecretStoreSampleTests.A_refused_stored_password_is_sent_once_in_three_reconnects |
| V35 | Expired password: the new one is kept | 31 | - | core 11 | core SecretStoreSampleTests.The_password_that_replaces_an_expired_one_is_kept |
| V36 | Password and a second factor; a key that let the user in | 29 | - | core 11 | core SecretStoreSampleTests.A_password_that_was_one_of_two_factors_is_kept; core SecretStoreSampleTests.A_password_is_not_offered_when_a_key_let_the_user_in |
| V37 | Password by keyboard-interactive, and a prompt for a code | 32 | - | core 11 | core SecretStoreSampleTests.A_prompt_for_a_code_never_gets_the_stored_password |
| V38 | Passphrase: none, right, wrong, odd path, too long | 33 | fake RemoteReadmeTests.A_passphrase_is_kept_listed_read_and_removed | core 11 | core SecretStoreSampleTests.A_passphrase_is_asked_for_only_when_the_stored_one_does_not_open_the_key; core SecretStoreSampleTests.A_path_too_long_for_an_entry_costs_only_the_keeping; core SecretStoreSampleTests.A_key_that_does_not_open_changes_nothing_in_the_store |
| V39 | Proxy password: right, wrong, for SOCKS5 and HTTP | 34 | - | core 11 | core SecretStoreSampleTests.A_refused_password_of_a_proxy_is_not_sent_again |
