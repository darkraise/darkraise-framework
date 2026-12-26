# The serial half of the draft, read against its contract, core's terminals and a user

Nothing was compiled or run. `U/` is `src/Darkraise.Win32UI/Remote/`, `P/` its `Platform/Windows/Remote/`, `V/` `tests/Darkraise.Win32UI.Tests/Remote/`. "Suspected"
means: not proved from the code. No High fault was found: the queue, the locks, the end and the pipe hold when traced.

## Faults

- **S1 Medium**, contract rule 6, `P/SerialDevice.cs:162`, `U/SerialTerminal.cs:150-156`: a loss is transient, but the open behind it gives 2, "no such port", not transient. So an
  application that retries while `IsTransient` stops at its first try, also for boards with USB of their own, whose port is gone for a second at each restart. Core's README says "the
  same call, unchanged, may succeed later", and a host name that is not found is transient there. Mend: 2 and 3 are transient; the same in `Failures`, the documents and the README.
- **S2 Medium**, contract comment on `DtrActive`, `U/SerialTerminalOptions.cs:48-61`, README "To open a port may restart the board": `DtrActive = false` alone, as advised, leaves RTS raised.
  That is the state in which esptool holds an ESP32 in reset (`DTR False, RTS True: EN=LOW, chip in reset`): the console stays dead. Mend: say that such boards need both lines false.
- **S3 Medium**, contract rule 7, `U/SerialTerminal.cs:65,446-460`: the `Pipe` gives what was read back to the shared array pool uncleared. Core's terminals clear it, since a session may
  show a secret (`TerminalReceiveBuffer.ReturnFirst`, test `What_was_received_is_not_left_in_the_pool`). Mend: `Take` clears the bytes it has copied before `AdvanceTo`; the same test.
- **S4 Medium**, `V/FakeSerialDevice.cs:8,251`: the clock derives from `FakeTimeProvider`. No project on `Darkraise.Testing` has that package, and core's `ManualClock` is sealed. Mend: the new
  program references `Microsoft.Extensions.TimeProvider.Testing` 10.0.0. Asserts, attributes, `TheoryData` and `TestContext` as the tests use them exist in both frameworks.
- **S5 Low, suspected**, `U/SerialTerminal.cs:477-485`: a write that was cancelled and that the driver ends with another error than a cancellation is the loss of a healthy port, against
  `U/ISerialDevice.cs:9` ("unless it was cancelled"). Mend: when `call.Left` is cancelled, ask `IsThere()` in the place of `Lose(e)`.
- **S6 Low**, contract rules 10 and 12, `U/SerialTerminal.cs:656-662`: core's terminals give what was accepted a second to leave; here `DisposeAsync` right behind a write can cut it. Only
  the Win32UI README says so. Mend: a line in core's "Reading a terminal channel", which also promises reads without an allocation: not true here.
- **S7 Low, suspected**, `U/SerialTerminal.cs:415-429`: a driver that hangs in `ClearCommError` stops the watch, and a waiting read then never learns of a loss. Mend: say so, test the end.
- **S8 Low, suspected**, `U/SerialPortNames.cs:30`: users of .NET's own port list report names of Bluetooth ports with stray characters; no cause is known. Such a port would be missing
  here, or be listed and not open. Mend: cut a value at its first NUL before the check.

## Tests that prove too little

- `SerialTerminalReadTests.A_loss_shows_with_1_MiB_unread_and_takes_nothing_of_it`: `LoseAsync` lets seconds pass, so it stays green without `CancelPendingFlush`. `Reads` also counts before
  the bytes are taken: a rare red.
- `SerialTerminalReadTests.What_comes_after_the_end_is_dropped`: green without `_isOutputOver`: the closed pipe throws, and `Lose` swallows it.
- `SerialTerminalBreakTests.The_caller_does_not_wait_for_a_driver_that_blocks`, row `break`: green after 30 s when `SetBreak` runs on the caller's thread. Ask whether it still hangs.
- `SerialTerminalEndTests.The_trace_of_the_loss_does_not_grow_with_the_calls`: it adds `FrameCount`, which counts hidden frames that the JIT may inline between 10 and 1,000 calls
  (suspected flaky), and tries writes alone. Do as core does: the length of the text, for every call.
- `SerialPortNamesTests.Every_port_of_this_computer_has_a_name_that_can_be_opened`: green on an empty list, so also when the value names are read, which rule 1 filters out.
- `SerialDeviceTests.What_a_device_does_not_have_fails_with_its_number`: a pipe refuses every function, so raise and lower may be swapped.
- `SerialDeviceTests.A_read_waits_while_a_write_runs`: the write is done at once; nothing is read beside a held one.
- `SerialHardwareTests.An_adapter_that_is_pulled_out_is_lost_and_opens_again_once_it_is_back`: no byte is read, no line, break or flow control tried; it opens again without asking `IsTransient` (S1).
- Seven bare `Task.Delay(20)` show that something does not happen: they can miss a fault, never fail wrongly. No test leaves anything behind.

## Flows

| Id | Flow or failure | Rules | The draft's tests | To write |
|---|---|---|---|---|
| E1 | open: flow control, DTR, RTS | 4 | fake SerialDeviceTests.The_flags_say_who_drives_the_lines | runner: `Open` succeeds, settings read back |
| E2 | open: speed, framing | 4 | fake SerialDeviceTests.The_framing_has_the_numbers_of_Windows | runner: as E1 |
| E3 | open: the last program's settings | 4 | fake SerialDeviceTests.Nothing_of_the_settings_before_is_left | - |
| E4 | open: time-outs | 5 | fake SerialDeviceTests.A_read_waits_for_the_first_byte_and_a_write_for_as_long_as_it_takes | runner: as E1 |
| E5 | wrong option | 1, 2 | fake SerialTerminalOptionsTests.A_wrong_value_is_refused_before_anything_is_opened | - |
| E6 | a name that leads elsewhere | 1 | fake SerialPortNamesTests.Any_other_name_is_refused | - |
| E7 | no such port | 6 | real SerialDeviceTests.A_port_that_does_not_exist_is_not_opened | - |
| E8 | no serial port | 3, 6 | real SerialDeviceTests.A_device_that_is_no_serial_port_is_refused | - |
| E9 | refused, so closed again | 3 | real SerialDeviceTests.A_device_that_is_refused_is_closed_again | - |
| E10 | in use, settings refused | 6 | fake SerialDeviceTests.A_failed_open_says_why_and_whether_to_try_again | device: opened twice |
| E11 | cancelled before the open | 2 | fake SerialTerminalOptionsTests.A_cancelled_token_opens_nothing | - |
| E12 | cancelled, opens late | 2 | fake SerialTerminalOptionsTests.A_cancelled_open_returns_at_once_and_a_port_that_opens_later_is_closed | - |
| E13 | cancelled, fails late | 2 | - | fake: no unobserved exception |
| E14 | read in parts | 7 | fake SerialTerminalReadTests.What_the_port_receives_is_read_in_order_in_parts_of_any_length | - |
| E15 | cancelled read | 7 | fake SerialTerminalReadTests.A_cancelled_read_loses_nothing_and_does_not_reach_the_driver | fake: bytes come meanwhile |
| E16 | empty buffer, two readers | 14 | fake SerialTerminalReadTests.An_empty_buffer_and_a_second_reader_are_refused | - |
| E17 | driver gives 0 | 8 | fake SerialTerminalReadTests.A_driver_that_has_nothing_is_asked_whether_the_port_is_there_and_left_alone_for_a_while | - |
| E18 | 1 MiB unread | 7 | fake SerialTerminalReadTests.With_1_MiB_unread_the_driver_is_left_alone_until_half_of_it_is_read | - |
| E19 | bytes lost in the driver | 15 | fake SerialTerminalLogTests.Lost_bytes_are_warned_of_once_until_a_probe_is_clean | - |
| E20 | both ways, real handle | 7, 12 | real SerialDeviceTests.A_terminal_runs_over_a_real_handle_until_the_far_end_is_gone | device: TX tied to RX |
| E21 | write in pieces | 12 | fake SerialTerminalWriteTests.A_write_reaches_the_driver_in_pieces_of_4_KB_at_most | - |
| E22 | many writers, empty write | 12 | fake SerialTerminalWriteTests.Writes_arrive_in_the_order_they_were_called | - |
| E23 | cancelled in the driver | 12 | fake SerialTerminalWriteTests.A_cancelled_write_returns_at_once_and_the_next_one_waits_until_the_driver_has_let_go | - |
| E24 | cancelled between pieces | 12 | fake SerialTerminalWriteTests.What_was_sent_of_a_cancelled_write_stays_sent_and_the_rest_is_not | fake: token ignored |
| E25 | cancelled before its turn | 12 | fake SerialTerminalWriteTests.A_write_that_is_cancelled_before_its_turn_is_not_sent | - |
| E26 | flow control holds a write | 13 | fake SerialTerminalBreakTests.A_break_and_a_line_do_not_wait_for_a_write_nor_a_line_for_a_break | device: CTS held |
| E27 | held write cancelled | 5, 12 | real SerialDeviceTests.A_cancelled_write_ends | real: bytes read beside it |
| E28 | break, its time | 13 | fake SerialTerminalBreakTests.A_break_holds_the_line_for_its_time | device: seen at the far end |
| E29 | no break in the device | 13 | fake SerialTerminalBreakTests.A_device_without_a_break_gives_false_and_goes_on | - |
| E30 | cancelled break | 13 | fake SerialTerminalBreakTests.A_cancelled_break_returns_at_once_and_frees_the_line | - |
| E31 | break does not end | 13 | fake SerialTerminalBreakTests.A_break_that_does_not_end_is_the_loss_of_the_port | - |
| E32 | DTR, RTS set | 13 | fake SerialTerminalBreakTests.A_line_is_raised_and_lowered | device: measured |
| E33 | line that flow control drives | 13 | fake SerialTerminalBreakTests.A_line_that_the_flow_control_drives_is_not_set | - |
| E34 | line refused | 13 | fake SerialTerminalBreakTests.A_line_that_the_device_refuses_is_no_loss | - |
| E35 | loss by a read | 9 | fake SerialTerminalEndTests.A_read_that_fails_is_the_loss_of_the_port | - |
| E36 | loss by a write | 9 | fake SerialTerminalEndTests.A_write_that_fails_is_the_loss_of_the_port | - |
| E37 | loss by a probe | 9 | fake SerialTerminalEndTests.A_probe_finds_a_loss_that_neither_a_read_nor_a_write_shows | - |
| E38 | loss by a break or line | 9, 13 | fake SerialTerminalBreakTests.A_refusal_of_a_port_that_is_gone_is_its_loss | - |
| E39 | last bytes at a loss | 7, 11 | fake SerialTerminalReadTests.The_last_bytes_of_a_lost_port_are_read_before_the_loss | - |
| E40 | calls that wait at a loss | 11 | fake SerialTerminalEndTests.A_loss_wakes_every_call_that_waits | - |
| E41 | calls after a loss | 11 | fake SerialTerminalEndTests.After_a_loss_every_call_throws_the_same_exception | fake: nobody asks |
| E42 | driver hangs: read, write, close | 10 | fake SerialTerminalEndTests.A_driver_that_hangs_costs_two_seconds | fake: hangs in a probe or in the read's call |
| E43 | dispose, idle | 10, 11 | fake SerialTerminalEndTests.To_dispose_a_terminal_frees_its_port | fake: two at once |
| E44 | dispose, calls wait | 11 | fake SerialTerminalEndTests.To_dispose_a_terminal_wakes_every_call_that_waits | fake: 1 MiB unread, clock still |
| E45 | dispose in a break | 10, 13 | fake SerialTerminalEndTests.A_break_is_ended_before_the_port_is_closed | - |
| E46 | dispose after a loss | 11 | fake SerialTerminalEndTests.A_terminal_that_is_disposed_after_a_loss_is_disposed_and_stays_lost | - |
| E47 | caller blocks behind a call | 12 | fake SerialTerminalEndTests.What_stands_behind_a_call_may_block_until_the_end | - |
| E48 | port list | 14 | fake SerialPortNamesTests.What_is_no_name_is_left_out_and_a_name_stands_there_once | real: a key of the test; no key |
| E49 | log, never data | 15 | fake SerialTerminalLogTests.The_log_tells_what_was_done_to_the_port_and_never_its_data | - |
| E50 | logger throws | 15 | fake SerialTerminalLogTests.A_logger_that_throws_ends_nothing | - |
| E51 | pulled out, replugged | 9, 10 | device SerialHardwareTests.An_adapter_that_is_pulled_out_is_lost_and_opens_again_once_it_is_back | - |
| E52 | all at once | 7-13 | - | fake: seeded, as core's `TerminalSchedule` |

## Gaps

| Rule | What has to be shown |
|---|---|
| 12 | driver keeps piece 1, the write is cancelled, its memory overwritten: piece 2 is never sent |
| 3 | `Open` on a real port: share mode 0, overlapped, settings and time-outs set; no test gets past `GetCommState` |
| 7, 10 | with 1 MiB unread a loss and a disposal end while the clock stands |
| 13 | true raises and false lowers in `SerialDevice`; the four numbers of `EscapeCommFunction` |
| 9, 10 | a probe or a read that blocks in its call: writes go on, the end takes 2 s |
| 7-13 | no schedule of writers, cancels, breaks, a reader, a loss and a disposal breaks a rule |
| 11 | a loss that nobody awaits is no unobserved exception, nor a late open that fails |
| 14 | the values of the key are read, not their names; no key gives an empty list |
| 9 | read and probe fail together: one exception, one close |
| 11 | a second `DisposeAsync` beside the first waits for the same end |

## Faults to plant

"E12" stands for the draft's test in that row. S is `U/SerialTerminal.cs`, D `P/SerialDevice.cs`.

| Rule | The fault | File, the text that stands there once | Tests that go red |
|---|---|---|---|
| 1 | a backslash is allowed | `U/SerialPortNames.cs`, `0123456789_-#` | E5, E6 |
| 2 | the late port stays open | S, `await device.DisposeAsync()` | E12 |
| 3 | a refused handle stays open | D, `handle.Dispose();` | E9 |
| 3 | no time-outs are set | D, `Require(SetCommTimeouts(` | to write: runner, E4 |
| 4 | old flags stay | D, `(current.Flags & ~Settings) \| flags` | E3 |
| 7 | what a read gave at the end is dropped | S, `await AppendAsync(_received.AsSpan(0, read)).ConfigureAwait(false);` | E39 |
| 7 | the pipe ends with the cause | S, `_output.Writer.Complete();` | E39 |
| 9 | the watch does not probe | S, ` IsThere();` | E37 |
| 9 | any cancellation passes for the caller's | S, `when (call.Left.IsCancellationRequested)` | E36 |
| 10 | the end has no limit | S, `.WaitAsync(EndLimit, _time)` | E42 |
| 10 | the resting loop is not woken | S, `_output.Writer.CancelPendingFlush();` | to write: fake, E44 |
| 12 | the driver gets the caller's memory | S, `_piece.AsMemory(0, length)` | E23 |
| 12 | memory is read after its caller left | `U/SerialTerminalCall.cs`, `if (_hasLeft)` | to write: fake, E24 |
| 13 | a cancelled break holds the line | S, `await holding.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);` | E30, E45 |
