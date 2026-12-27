# Faults to plant in the rules that keep a user safe, and the tests that have to go red

`evidence/planted.py` (phase 2 makes it from part 8's) plants them one at a time, as D4 of the plan says. An id such as `N2` or `E7` stands for the tests that `gaps.md` or `flows.md` names for it. The text in backticks stands once in the draft's file; where there is none, or
a mend has changed it, the phase that owns the fault picks the clause. That a suffix of a pipe, a real owner and a real answer are right is proved on the runner by the real Pageant and needs no fault.

| Id | Rule | The fault, and where | Tests that go red | Phase |
|---|---|---|---|---|
| F1 | 1 | a backslash is let into a name: `SerialPortNames.cs`, `0123456789_-#` | SerialTerminalOptionsTests.A_wrong_value_is_refused_before_anything_is_opened, SerialPortNamesTests.Any_other_name_is_refused | 4 |
| F2 | 2 | a port that opens after the cancellation stays open: `SerialTerminal.cs`, `await device.DisposeAsync()` | SerialTerminalOptionsTests.A_cancelled_open_returns_at_once_and_a_port_that_opens_later_is_closed | 4 |
| F3 | 3 | a refused handle stays open: `SerialDevice.cs`, `handle.Dispose();` | SerialDeviceTests.A_device_that_is_refused_is_closed_again, SerialDeviceTests.A_call_that_fails_ends_the_open_and_closes_the_port | 4 |
| F4 | 3 | no time-outs are set: `SerialDevice.cs`, `Require(SetCommTimeouts(` | N1 | 4 |
| F5 | 4 | the last program's flags stay: `SerialDevice.cs`, `current.Flags & ~Settings` | SerialDeviceTests.Nothing_of_the_settings_before_is_left | 4 |
| F6 | 6 | a port that is not there is final: `SerialDevice.cs` | N3, E7 | 4 |
| F7 | 7 | what a read gave at the end is dropped: `SerialTerminal.cs`, `await AppendAsync(_received.AsSpan(0, read)).ConfigureAwait(false);` | SerialTerminalReadTests.The_last_bytes_of_a_lost_port_are_read_before_the_loss | 5 |
| F8 | 7 | the pipe ends with the cause, which hides the bytes: `SerialTerminal.cs`, `_output.Writer.Complete();` | SerialTerminalReadTests.The_last_bytes_of_a_lost_port_are_read_before_the_loss | 5 |
| F9 | 7 | what was read is not cleared: `SerialTerminal.cs` | N4 | 5 |
| F10 | 10 | the resting loop is not woken: `SerialTerminal.cs`, `_output.Writer.CancelPendingFlush();` | N5 | 5 |
| F11 | 9 | the watch does not probe: `SerialTerminal.cs`, ` IsThere();` | SerialTerminalEndTests.A_probe_finds_a_loss_that_neither_a_read_nor_a_write_shows | 5 |
| F12 | 9 | any cancellation passes for the caller's: `SerialTerminal.cs`, `when (call.Left.IsCancellationRequested)` | SerialTerminalEndTests.A_write_that_fails_is_the_loss_of_the_port | 6 |
| F13 | 10 | the end has no limit: `SerialTerminal.cs`, `.WaitAsync(EndLimit, _time)` | SerialTerminalEndTests.A_driver_that_hangs_costs_two_seconds, N9 | 6 |
| F14 | 12 | the driver gets the caller's memory: `SerialTerminal.cs`, `_piece.AsMemory(0, length)` | SerialTerminalWriteTests.A_cancelled_write_returns_at_once_and_the_next_one_waits_until_the_driver_has_let_go | 6 |
| F15 | 12 | memory is read after its caller has left: `SerialTerminalCall.cs`, `if (_hasLeft)` | E24 | 6 |
| F16 | 13 | a cancelled break holds the line: `SerialTerminal.cs`, `await holding.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);` | SerialTerminalBreakTests.A_cancelled_break_returns_at_once_and_frees_the_line, SerialTerminalEndTests.A_break_is_ended_before_the_port_is_closed | 6 |
| F17 | 13 | raise and lower are swapped: `SerialDevice.cs` | N11 | 6 |
| F18 | 17 | every owner of a pipe is taken: `PageantConnector.cs`, `isOwn = PageantPipes.IsOwnedBy(pipe, user);` | G16 | 7 |
| F19 | 17 | `/` is let into a name of a pipe: `PageantPipes.cs`, `c is '/' or` | PageantPipesTests.Any_other_name_is_refused | 7 |
| F20 | 17 | control characters are let in: `PageantPipes.cs`, `char.IsControl(c)` | PageantPipesTests.A_name_with_a_control_character_is_refused | 7 |
| F21 | 17 | the server of a pipe may act as the user: `PageantConnector.cs`, `TokenImpersonationLevel.Anonymous` | PageantConnectorTests.The_server_of_a_pipe_does_not_learn_who_asks | 7 |
| F22 | 18 | every window is ours: `PageantWindow.cs`, `return identity.User == user;` | G19 | 7 |
| F23 | 19 | everybody may open the memory: `PageantWindow.cs`, `O:{user}D:P(A;;GA;;;{user})` | PageantWindowTests.The_memory_belongs_to_the_user_and_is_open_to_nobody_else | 7 |
| F24 | 19 | a stranger's mapping is used: `PageantWindow.cs`, `error == NativeMethods.ERROR_ALREADY_EXISTS` | G21 | 7 |
| F25 | 20 | a late failure is not observed: `PageantStream.cs`, `ObserveLater(exchanging);` | PageantStreamTests.What_an_abandoned_exchange_throws_is_looked_at | 8 |
| F26 | 20 | two exchanges run at once: `PageantTurn.cs`, `if (_holder is null)` | G40, N21 | 8 |
| F27 | 20 | a new one waits behind one that was given up: `PageantTurn.cs`, `if (_isLeftBehind)` | G32, N22 | 8 |
| F28 | 21 | any length is taken: `PageantStream.cs`, `length is 0 or > MaxLength` | PageantStreamTests.A_request_of_a_length_that_no_message_has_ends_the_stream | 8 |
| F29 | 21 | a disposal ends nothing: `PageantStream.cs`, `_ = _closing.CancelAsync();` | PageantConnectorTests.A_client_that_is_disposed_does_not_wait_for_the_window | 8 |
| F30 | 36 | `..` is let into a pipe's name in core: `SshAgentPipeConnector.cs`, `if (HasStep(Name))` | G52 | 9 |
| F31 | 22 | `*` and `?` are let into a name: `WindowsSecretStore.cs`, `c is '*' or '?'` | WindowsSecretStoreTests.A_name_that_the_rules_refuse_never_reaches_the_vault | 10 |
| F32 | 22 | a secret has no limit: `WindowsSecretStore.cs`, `if (secret.Length > MaxSecretLength)` | WindowsSecretStoreTests.A_secret_has_at_most_2560_bytes | 10 |
| F33 | 23 | `/` is let into an application's name: `WindowsSecretStore.cs`, `application.Contains('/')` | WindowsSecretStoreTests.An_application_has_1_to_64_characters_and_no_slash_wildcard_or_control_character | 10 |
| F34 | 23 | every type of entry is listed: `CredentialVault.cs`, `entries[i]->Type == NativeMethods.CRED_TYPE_GENERIC` | CredentialVaultTests.A_list_gives_the_generic_targets_and_clears_every_secret | 10 |
| F35 | 23 | it is kept for the session only: `CredentialVault.cs`, `new(NativeMethods.CRED_PERSIST_LOCAL_MACHINE)` | CredentialVaultTests.Only_the_vault_of_the_tests_forgets_at_the_end_of_the_session | 10 |
| F36 | 24 | 1312 reads as "there is none": `WindowsSecretStore.cs`, `NotFound => null,` | WindowsSecretStoreTests.A_vault_that_fails_is_an_exception_with_the_number_and_never_none | 10 |
| F37 | 24 | a list that failed is empty: `WindowsSecretStore.cs`, `throw Failure("The names of the secrets could not be read", error);` | WindowsSecretStoreTests.A_vault_that_fails_is_an_exception_with_the_number_and_never_none | 10 |
| F38 | 25 | no second look at a secret that was disposed: `WindowsSecretStore.cs`, `_ = secret.Span;` | WindowsSecretStoreTests.A_secret_disposed_while_it_is_copied_leaves_the_entry_as_it_was | 10 |
| F39 | 25 | the copy is not cleared: `WindowsSecretStore.cs`, `CryptographicOperations.ZeroMemory(copy);` | WindowsSecretStoreTests.The_copy_handed_to_windows_is_cleared_and_the_secret_stays_the_callers | 10 |
| F40 | 25 | Windows' copy is not cleared: `CredentialVault.cs`, `CryptographicOperations.ZeroMemory(blob);` | CredentialVaultTests.A_secret_is_taken_out_of_windows_memory_and_cleared_there | 10 |
| F41 | 25 | a list's copies are not: `CredentialVault.cs`, `CryptographicOperations.ZeroMemory(BlobOf(entries[i]));` | CredentialVaultTests.A_list_gives_the_generic_targets_and_clears_every_secret | 10 |
| F42 | 26 | `SetAsync` ignores its token: `WindowsSecretStore.cs`, `Task.Run(() => Write(name, target, secret), cancellationToken)` | WindowsSecretStoreTests.A_call_cancelled_before_it_starts_never_reaches_the_vault | 10 |
| F43 | 27 | one entry for a jump host and its target: the sample, `tests/Darkraise.Core.Tests/Remote/SecretStoreSampleTests.cs` | V33 | 11 |
| F44 | 28 | a refused stored password is given again: the sample | V34, V27 | 11 |
| F45 | 29 | what was typed is offered whatever let the user in: the sample | `SecretStoreSampleTests.What_was_typed_for_a_failed_login_is_not_offered_after_one_without_a_password` | 11 |
| F46 | 31 | the expired password stays: the sample | V35 | 11 |
