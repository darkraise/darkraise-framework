"""Breaks the rules of the Windows half that keep a user safe, one at a time, and demands that the tests of planted.md go red (D4 of the plan).

    python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/planted.py                 every fault
    python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/planted.py --phase 4       those that planted.md gives phase 4
    python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/planted.py F5 F36          these

This file holds the faults of this part and what is new in it: the tests stand in two programs, that of the module and that of its half, and
a test runs in the one that has it. The rest is part 8's planted.py: it plants all faults in one build, each behind `Planted.On("F5")`,
runs the named tests with none switched on (all green, none skipped) and then once for each fault, and puts the sources back however it
ends. An entry, whose file is a path from the root and whose text stands there once:

    Fault("F5", HALF + "<file>", \"\"\"<text>\"\"\", \"\"\"<its replacement>\"\"\", ["Class.Method", ...]),

It refuses to start when a file it changes differs from HEAD, so it runs after a commit, and nobody edits meanwhile. No test reaches the
Credential Manager: its switch is taken out here. When every fault is in the half, the module is not built again.
Exit: 0 when every fault was found, 1 when one was not or the build failed, 2 for bad arguments or a tree that is not clean.
"""

import importlib.util
import os
import pathlib
import sys

HERE = pathlib.Path(__file__).resolve().parent
PART_8 = HERE.parents[1] / "2026-12-25-2315-remote-certificates/evidence"
HALF = "src/Darkraise.Win32UI/Remote/"
PLATFORM = "src/Darkraise.Win32UI/Platform/Windows/Remote/"
MODULE = "src/Darkraise/Remote/"
SAMPLE = "tests/Darkraise.Core.Tests/Remote/SecretStoreSampleTests.cs"


def load(name, path):
    """A script as a module of its own. Nothing is written beside it."""
    sys.dont_write_bytecode = True
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module  # its dataclass looks itself up there
    spec.loader.exec_module(module)
    return module


machinery = load("part_8_planted", PART_8 / "planted.py")
Fault = machinery.Fault

FAULTS = [
    Fault(
        "F1",
        HALF + "SerialPortNames.cs",
        """!name.AsSpan().ContainsAnyExcept(Allowed)""",
        """!(Planted.On("F1") ? name.Replace('\\\\', '_') : name).AsSpan().ContainsAnyExcept(Allowed)""",
        [
            "SerialTerminalOptionsTests.A_wrong_value_is_refused_before_anything_is_opened",
            "SerialPortNamesTests.Any_other_name_is_refused",
        ],
    ),
    Fault(
        "F2",
        HALF + "SerialTerminal.cs",
        """            await device.DisposeAsync().ConfigureAwait(false);
        }
        catch""",
        """            if (!Planted.On("F2"))
            {
                await device.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch""",
        ["SerialTerminalOptionsTests.A_cancelled_open_returns_at_once_and_a_port_that_opens_later_is_closed"],
    ),
    Fault(
        "F3",
        PLATFORM + "SerialDevice.cs",
        """            handle.Dispose();""",
        """            if (!Planted.On("F3"))
            {
                handle.Dispose();
            }""",
        [
            "SerialDeviceTests.A_device_that_is_refused_is_closed_again",
            "SerialDeviceTests.A_call_that_fails_ends_the_open_and_closes_the_port",
        ],
    ),
    Fault(
        "F4",
        PLATFORM + "SerialDevice.cs",
        """        Require(calls.SetCommTimeouts(""",
        """        Require(Planted.On("F4") ? 0 : calls.SetCommTimeouts(""",
        ["SerialDeviceTests.A_port_is_opened_for_its_owner_alone_and_then_set"],
    ),
    Fault(
        "F5",
        PLATFORM + "SerialDevice.cs",
        """(current.Flags & ~Settings)""",
        """(Planted.On("F5") ? current.Flags : current.Flags & ~Settings)""",
        ["SerialDeviceTests.Nothing_of_the_settings_before_is_left"],
    ),
    Fault(
        "F6",
        PLATFORM + "SerialDevice.cs",
        """(": there is no such port now", true)""",
        """(": there is no such port now", !Planted.On("F6"))""",
        [
            "SerialDeviceTests.A_failed_open_says_why_and_whether_to_try_again",
            "SerialDeviceTests.A_port_that_is_gone_opens_with_the_same_call_once_it_is_back",
        ],
    ),
    Fault(
        "F7",
        HALF + "SerialTerminal.cs",
        """                    await AppendAsync(_received.AsSpan(0, read)).ConfigureAwait(false);
""",
        """                    if (!Planted.On("F7") || !_stop.IsCancellationRequested)
                    {
                        await AppendAsync(_received.AsSpan(0, read)).ConfigureAwait(false);
                    }

""",
        ["SerialTerminalReadTests.The_last_bytes_of_a_lost_port_are_read_before_the_loss"],
    ),
    Fault(
        "F8",
        HALF + "SerialTerminal.cs",
        """            _output.Writer.Complete();""",
        """            _output.Writer.Complete(Planted.On("F8") ? _loss : null);""",
        ["SerialTerminalReadTests.The_last_bytes_of_a_lost_port_are_read_before_the_loss"],
    ),
    Fault(
        "F9",
        HALF + "SerialTerminal.cs",
        """            Clear(taken);
""",
        """            if (!Planted.On("F9"))
            {
                Clear(taken);
            }

""",
        ["SerialTerminalReadTests.What_was_received_is_not_left_in_the_pool"],
    ),
    Fault(
        "F10",
        HALF + "SerialTerminal.cs",
        """        _output.Writer.CancelPendingFlush();
""",
        """        if (!Planted.On("F10"))
        {
            _output.Writer.CancelPendingFlush();
        }

""",
        [
            "SerialTerminalReadTests.A_loss_shows_with_1_MiB_unread_and_takes_nothing_of_it",
            "SerialTerminalReadTests.A_disposal_with_1_MiB_unread_takes_no_time",
        ],
    ),
    Fault(
        "F11",
        HALF + "SerialTerminal.cs",
        """            {
                IsThere();
            }
""",
        """            {
                if (!Planted.On("F11"))
                {
                    IsThere();
                }
            }
""",
        ["SerialTerminalEndTests.A_probe_finds_a_loss_that_neither_a_read_nor_a_write_shows"],
    ),
    Fault(
        "F12",
        HALF + "SerialTerminal.cs",
        """catch (OperationCanceledException) when (call.Left.IsCancellationRequested)""",
        """catch (OperationCanceledException) when (Planted.On("F12") || call.Left.IsCancellationRequested)""",
        [
            "SerialTerminalEndTests.A_write_that_fails_is_the_loss_of_the_port",
        ],
    ),
    Fault(
        "F13",
        HALF + "SerialTerminal.cs",
        """.WaitAsync(EndLimit, _time)""",
        """.WaitAsync(Planted.On("F13") ? Timeout.InfiniteTimeSpan : EndLimit, _time)""",
        [
            "SerialTerminalEndTests.A_driver_that_hangs_costs_two_seconds",
            "SerialTerminalEndTests.A_call_that_blocks_in_the_driver_holds_no_write_and_costs_two_seconds",
        ],
    ),
    Fault(
        "F14",
        HALF + "SerialTerminal.cs",
        """_piece.AsMemory(0, length)""",
        """Planted.On("F14") ? data.Slice(sent, length) : _piece.AsMemory(0, length)""",
        [
            "SerialTerminalWriteTests.A_cancelled_write_returns_at_once_and_the_next_one_waits_until_the_driver_has_let_go",
        ],
    ),
    Fault(
        "F15",
        HALF + "SerialTerminalCall.cs",
        """            if (_hasLeft)""",
        """            if (_hasLeft && !Planted.On("F15"))""",
        [
            "SerialTerminalWriteTests.Nothing_is_read_from_the_memory_of_a_caller_that_has_left",
        ],
    ),
    Fault(
        "F16",
        HALF + "SerialTerminal.cs",
        """ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
""",
        """ConfigureAwait(Planted.On("F16") ? ConfigureAwaitOptions.None : ConfigureAwaitOptions.SuppressThrowing);
        try
""",
        [
            "SerialTerminalBreakTests.A_cancelled_break_returns_at_once_and_frees_the_line",
            "SerialTerminalEndTests.A_break_is_ended_before_the_port_is_closed",
        ],
    ),
    Fault(
        "F17",
        PLATFORM + "SerialDevice.cs",
        """active ? SETDTR : CLRDTR""",
        """active != Planted.On("F17") ? SETDTR : CLRDTR""",
        [
            "SerialDeviceTests.A_line_and_a_break_are_the_calls_of_Windows_with_their_numbers",
        ],
    ),
    Fault(
        "F18",
        HALF + "PageantConnector.cs",
        """isOwn = PageantPipes.IsOwnedBy(pipe, user);""",
        """isOwn = Planted.On("F18") || PageantPipes.IsOwnedBy(pipe, user);""",
        ["PageantConnectorTests.Only_a_pipe_of_the_user_is_asked"],
    ),
    Fault(
        "F19",
        PLATFORM + "PageantPipes.cs",
        """if (c is '/' or""",
        """if ((c is '/' && !Planted.On("F19")) || c is""",
        ["PageantPipesTests.Any_other_name_is_refused"],
    ),
    Fault(
        "F20",
        PLATFORM + "PageantPipes.cs",
        """char.IsControl(c)""",
        """(char.IsControl(c) && !Planted.On("F20"))""",
        ["PageantPipesTests.A_name_with_a_control_character_is_refused"],
    ),
    Fault(
        "F21",
        HALF + "PageantConnector.cs",
        """TokenImpersonationLevel.Anonymous""",
        """Planted.On("F21") ? TokenImpersonationLevel.Impersonation : TokenImpersonationLevel.Anonymous""",
        ["PageantConnectorTests.The_server_of_a_pipe_does_not_learn_who_asks"],
    ),
    Fault(
        "F22",
        PLATFORM + "PageantWindow.cs",
        """return identity.User == user;""",
        """return Planted.On("F22") || identity.User == user;""",
        ["PageantWindowMessageTests.A_window_is_its_users_and_nobody_elses"],
    ),
    Fault(
        "F23",
        PLATFORM + "PageantWindow.cs",
        """=> $"O:{user}D:P(A;;GA;;;{user})";""",
        """=> $"O:{user}D:P(A;;GA;;;{(Planted.On("F23") ? "WD" : user)})";""",
        ["PageantWindowTests.The_memory_belongs_to_the_user_and_is_open_to_nobody_else"],
    ),
    Fault(
        "F24",
        PLATFORM + "PageantWindow.cs",
        """error == NativeMethods.ERROR_ALREADY_EXISTS)""",
        """(error == NativeMethods.ERROR_ALREADY_EXISTS && !Planted.On("F24")))""",
        ["PageantWindowTests.Memory_that_somebody_else_has_made_is_not_used"],
    ),
    Fault(
        "F25",
        HALF + "PageantStream.cs",
        """ObserveLater(exchanging);""",
        """if (!Planted.On("F25")) { ObserveLater(exchanging); }""",
        [
            "PageantStreamTests.What_an_abandoned_exchange_throws_is_looked_at",
        ],
    ),
    Fault(
        "F26",
        HALF + "PageantTurn.cs",
        """if (_holder is null)""",
        """if (_holder is null || Planted.On("F26"))""",
        [
            "PageantConnectorTests.A_hundred_channels_that_are_given_up_during_one_question_cost_one_thread_and_one_mapping",
            "PageantTurnTests.A_second_exchange_waits_for_its_turn_without_a_thread",
        ],
    ),
    Fault(
        "F27",
        HALF + "PageantTurn.cs",
        """if (_isLeftBehind)""",
        """if (_isLeftBehind && !Planted.On("F27"))""",
        [
            "PageantLoginTests.A_login_behind_an_open_question_goes_on_with_its_next_method_at_once",
            "PageantTurnTests.Whoever_waits_or_comes_fails_at_once_when_the_caller_of_the_running_one_has_left",
        ],
    ),
    Fault(
        "F28",
        HALF + "PageantStream.cs",
        """length is 0 or > MaxLength""",
        """!Planted.On("F28") && length is (0 or > MaxLength)""",
        [
            "PageantStreamTests.A_request_of_a_length_that_no_message_has_ends_the_stream",
        ],
    ),
    Fault(
        "F29",
        HALF + "PageantStream.cs",
        """_ = _closing.CancelAsync();""",
        """if (!Planted.On("F29")) { _ = _closing.CancelAsync(); }""",
        [
            "PageantConnectorTests.A_client_that_is_disposed_does_not_wait_for_the_window",
        ],
    ),
    Fault(
        "F30",
        MODULE + "Ssh/Agent/SshAgentPipeConnector.cs",
        """if (HasStep(Name))""",
        """if (!Planted.On("F30") && HasStep(Name))""",
        [
            "SshAgentConnectorTests.A_pipe_whose_name_leads_elsewhere_is_refused",
            "SshHostResolverLoginTests.A_pipe_that_leads_elsewhere_is_refused_with_its_line",
        ],
    ),
    Fault(
        "F31",
        HALF + "WindowsSecretStore.cs",
        """c is '*' or '?'""",
        """(!Planted.On("F31") && c is '*' or '?')""",
        ["WindowsSecretStoreTests.A_name_that_the_rules_refuse_never_reaches_the_vault"],
    ),
    Fault(
        "F32",
        HALF + "WindowsSecretStore.cs",
        """if (secret.Length > MaxSecretLength)""",
        """if (!Planted.On("F32") && secret.Length > MaxSecretLength)""",
        ["WindowsSecretStoreTests.A_secret_has_at_most_2560_bytes"],
    ),
    Fault(
        "F33",
        HALF + "WindowsSecretStore.cs",
        """application.Contains('/')""",
        """(!Planted.On("F33") && application.Contains('/'))""",
        ["WindowsSecretStoreTests.An_application_has_1_to_64_characters_and_no_slash_wildcard_or_control_character"],
    ),
    Fault(
        "F34",
        PLATFORM + "CredentialVault.cs",
        """entries[i]->Type == NativeMethods.CRED_TYPE_GENERIC""",
        """(Planted.On("F34") || entries[i]->Type == NativeMethods.CRED_TYPE_GENERIC)""",
        ["CredentialVaultTests.A_list_gives_the_generic_targets_and_clears_every_secret"],
    ),
    Fault(
        "F35",
        PLATFORM + "CredentialVault.cs",
        """new(NativeMethods.CRED_PERSIST_LOCAL_MACHINE)""",
        """new(Planted.On("F35") ? NativeMethods.CRED_PERSIST_SESSION : NativeMethods.CRED_PERSIST_LOCAL_MACHINE)""",
        ["CredentialVaultTests.Only_the_vault_of_the_tests_forgets_at_the_end_of_the_session"],
    ),
    Fault(
        "F36",
        HALF + "WindowsSecretStore.cs",
        """            NotFound => null,
""",
        """            NotFound => null,
            1312 when Planted.On("F36") => null,
""",
        ["WindowsSecretStoreTests.A_vault_that_fails_is_an_exception_with_the_number_and_never_none"],
    ),
    Fault(
        "F37",
        HALF + "WindowsSecretStore.cs",
        """throw Failure("The names of the secrets could not be read", error);""",
        """return Planted.On("F37") ? [] : throw Failure("The names of the secrets could not be read", error);""",
        ["WindowsSecretStoreTests.A_vault_that_fails_is_an_exception_with_the_number_and_never_none"],
    ),
    Fault(
        "F38",
        HALF + "WindowsSecretStore.cs",
        """_ = secret.Span;""",
        """_ = Planted.On("F38") ? default : secret.Span;""",
        ["WindowsSecretStoreTests.A_secret_disposed_while_it_is_copied_leaves_the_entry_as_it_was"],
    ),
    Fault(
        "F39",
        HALF + "WindowsSecretStore.cs",
        """CryptographicOperations.ZeroMemory(copy);""",
        """CryptographicOperations.ZeroMemory(Planted.On("F39") ? [] : copy);""",
        ["WindowsSecretStoreTests.The_copy_handed_to_windows_is_cleared_and_the_secret_stays_the_callers"],
    ),
    Fault(
        "F40",
        PLATFORM + "CredentialVault.cs",
        """CryptographicOperations.ZeroMemory(blob);""",
        """CryptographicOperations.ZeroMemory(Planted.On("F40") ? default : blob);""",
        ["CredentialVaultTests.A_secret_is_taken_out_of_windows_memory_and_cleared_there"],
    ),
    Fault(
        "F41",
        PLATFORM + "CredentialVault.cs",
        """CryptographicOperations.ZeroMemory(BlobOf(entries[i]));""",
        """CryptographicOperations.ZeroMemory(Planted.On("F41") ? default : BlobOf(entries[i]));""",
        ["CredentialVaultTests.A_list_gives_the_generic_targets_and_clears_every_secret"],
    ),
    Fault(
        "F42",
        HALF + "WindowsSecretStore.cs",
        """Task.Run(() => Write(name, target, secret), cancellationToken)""",
        """Task.Run(() => Write(name, target, secret), Planted.On("F42") ? CancellationToken.None : cancellationToken)""",
        ["WindowsSecretStoreTests.A_call_cancelled_before_it_starts_never_reaches_the_vault"],
    ),
    Fault(
        "F43",
        SAMPLE,
        """$"{Uri.EscapeDataString(userName)}@{host}";""",
        """$"{Uri.EscapeDataString(userName)}@{(Planted.On("F43") ? "peer.test:22" : host)}";""",
        ["SecretStoreSampleTests.A_jump_host_and_its_target_have_an_entry_each"],
    ),
    Fault(
        "F44",
        SAMPLE,
        """{ Password = null, IsStoredRefused = true }""",
        """{ Password = null, IsStoredRefused = !Planted.On("F44") }""",
        [
            "SecretStoreSampleTests.A_refused_stored_password_is_sent_once_in_three_reconnects",
            "SecretStoreSampleTests.A_refused_password_goes_also_when_the_user_keeps_no_other",
        ],
    ),
    Fault(
        "F45",
        SAMPLE,
        """(entry == target ? isAccepted : !held.IsLast)""",
        """(entry == target ? isAccepted || Planted.On("F45") : !held.IsLast)""",
        ["SecretStoreSampleTests.A_password_is_not_offered_when_a_key_let_the_user_in"],
    ),
    Fault(
        "F46",
        SAMPLE,
        """        bool isLast = Refuse(entry).IsLast || request.Attempt == MaxAttempts;
""",
        """        if (Planted.On("F46")) return await user.AskForNewPasswordAsync(request, token);
        bool isLast = Refuse(entry).IsLast || request.Attempt == MaxAttempts;
""",
        ["SecretStoreSampleTests.The_password_that_replaces_an_expired_one_is_kept"],
    ),
]


def install():
    """Teaches the machinery the two programs. Called before it runs, in the queue too."""
    work = load("part_10_work_check", HERE / "work_check.py")
    half = load("part_8_planted_half", PART_8 / "planted.py")
    half.HOST = work.ROOT / "tests/Darkraise.Win32UI.Remote.Dev/bin/Release/net10.0-windows/Darkraise.Win32UI.Remote.Dev.dll"
    places = work.tree()
    plant, queued, run_host = machinery.plant, machinery.queued, machinery.run_host

    def plant_in_one_program(faults):
        is_half = all(fault.file.startswith("src/Darkraise.Win32UI/") for fault in faults)
        machinery.SWITCH = (HALF if is_half else MODULE) + "Planted.cs"
        return plant(faults)

    def queued_for_the_half(name, command, environment=None):
        if name == "build" and machinery.SWITCH.startswith(HALF):
            command = [*command[:-1], "--windows", command[-1]]
        return queued(name, command, environment)

    def run_both(name, tests, fault):
        parts = [
            (machinery_of, suffix, mine)
            for machinery_of, suffix, mine in (
                (run_host, "-module", [test for test in tests if "core" in places.get(test, ())]),
                (half.run_host, "", [test for test in tests if places.get(test, set()) - {"core"}]),
            )
            if mine
        ]
        codes, ended = set(), {test: [] for test in tests}
        for run, suffix, mine in parts:
            code, found = run(name + suffix, mine, fault)
            codes.add(code)
            for test, rows in found.items():
                ended[test] += rows
        odd = codes - {0, 1}
        return (odd.pop() if odd else max(codes, default=0)), ended

    machinery.MODULE = ""
    # In no namespace, so that the module, its half and their tests all see it.
    machinery.SWITCH_TEXT = machinery.SWITCH_TEXT.replace("namespace Darkraise.Remote;\n\n", "")
    machinery.plant, machinery.queued, machinery.run_host = plant_in_one_program, queued_for_the_half, run_both
    machinery.FAULTS, machinery.HERE, machinery.__doc__ = FAULTS, HERE, __doc__
    machinery.__file__ = __file__  # what the queue starts again
    os.environ.pop(work.SWITCH, None)


if __name__ == "__main__":
    install()
    sys.exit(machinery.main())
