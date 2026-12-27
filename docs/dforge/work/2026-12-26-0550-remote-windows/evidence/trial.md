# The trial of the draft (phase 1)

Branch `trial/remote-windows`, commit 988b6337a, cut from dad7387b6: the draft ca8fc1c61 without its lines for `CLAUDE.md`, `gates.md` and the two tool tests, without `PageantHardwareTests`,
and of core's README the section "Keeping secrets" and the two rows that name the interface. Of the five files that were to conflict only `CLAUDE.md` did.

## Compile errors

None: the module with the draft's interface and sample, the half and its tests built at the first try, with warnings as errors.

## Findings of the analyzers

None, in either pass. Both were seen to work: with core's `SshAgentPipeConnector` used in `PageantStream.cs` the pass of the half gave CS0122, and without the mark on
`SerialTerminalOptions` it gave DRREMOTE001 at each marked type that this class names. A type that names no marked one loses its mark without an error there; `RemoteMarkingTests` holds that.
`csharpier check` finds nothing in the draft's files.

## Red tests

None. `tools/remote-check.sh`: 5,878 passed, 0 failed, 124 skipped. The quick program of the half: 292 passed, 0 failed, 5 skipped.

That says little against the faults of the plan's table: the draft's tests were written to the old contract, and to the draft. Every fault there is still open, and its phase stands there.

| Skipped | Why |
|---|---|
| `CredentialManagerTests.Windows_keeps_a_generic_credential_without_a_user_name` | the switch of D12 |
| `CredentialManagerTests.The_store_keeps_its_secrets_in_the_credential_manager` | the switch of D12 |
| `CredentialManagerTests.Each_import_that_reads_credentials_reaches_Windows` | the switch of D12 |
| `SerialHardwareTests.An_adapter_that_is_pulled_out_is_lost_and_opens_again_once_it_is_back` | no serial port is named |
| `PageantConnectorTests.A_pipe_of_another_owner_is_passed_over` | only an elevated program can make such a pipe; phase 7 plays the stranger by another SID |

## Which way of D3 holds

The first: the quick program refers to `darkraise-core-tests.dll` and `Darkraise.dll` without the module. `PageantLoginTests.A_key_of_Pageants_window_logs_in`, new, logs in at an `SshServerPeer` with a key
that `ScriptedAgent` holds, over the connector's window way; with a key that the server does not know it was seen red. `Darkraise.Remote.Dev` grants the quick program its internals.

## Times

| What | Seconds |
|---|---|
| `tools/remote-check.sh`, core alone, the module compiled | 44, of them 30 the compiler's |
| The quick program compiled | 4 to 6 |
| The analyzers over the half | 4 |
| Its 297 tests | under 1 |

The slowest ten tests: `PageantLoginTests.A_key_of_Pageants_window_logs_in` 0.29 s; `PageantConnectorTests.Pipes_that_are_taken_do_not_hide_the_one_that_answers` 0.09;
`SerialTerminalReadTests.With_1_MiB_unread_the_driver_is_left_alone_until_half_of_it_is_read` 0.08; `PageantConnectorTests.Two_seconds_for_all_pipes_and_the_window_is_next` 0.07;
`PageantConnectorTests.A_pipe_that_is_taken_is_tried_again_until_it_is_free` 0.06; `RemoteReadmeTests.A_serial_port_is_read_until_its_adapter_is_pulled_out` 0.05;
`PageantConnectorTests.A_pipe_is_taken_and_the_window_is_not_looked_for` 0.05; `SerialTerminalReadTests.What_comes_after_the_end_is_dropped` 0.04;
`SerialTerminalEndTests.A_driver_that_hangs_costs_two_seconds` 0.04; `SerialTerminalBreakTests.Breaks_take_turns` 0.04.

## Not tried here

The real `Darkraise.Win32UI.Tests` and the guards of the real projects: phase 2, by `before_push.sh`.
