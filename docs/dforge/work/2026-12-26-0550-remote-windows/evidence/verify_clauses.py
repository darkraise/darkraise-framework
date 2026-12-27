"""Acceptance line A1: ten clauses that no fault of planted.md stands for, chosen in Verify, each broken once.

    python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/verify_clauses.py

The machinery and its rules are those of planted.py.
"""

import importlib.util
import pathlib
import sys

HERE = pathlib.Path(__file__).resolve().parent
sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("part_10_planted", HERE / "planted.py")
planted = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = planted
spec.loader.exec_module(planted)
Fault, HALF, SAMPLE = planted.Fault, planted.HALF, planted.SAMPLE

planted.FAULTS = [
    # Rule 5: a read waits for its first byte for ever.
    Fault(
        "C1",
        planted.PLATFORM + "SerialDevice.cs",
        "ReadTotalTimeoutConstant = uint.MaxValue - 1,",
        'ReadTotalTimeoutConstant = Planted.On("C1") ? uint.MaxValue : uint.MaxValue - 1,',
        ["SerialDeviceTests.A_read_waits_for_the_first_byte_and_a_write_for_as_long_as_it_takes"],
    ),
    # Rule 15: one warning of lost bytes until a probe is clean again.
    Fault(
        "C2",
        HALF + "SerialTerminal.cs",
        "if (!Interlocked.Exchange(ref _hasOverrun, hasOverrun) && hasOverrun)",
        'if ((!Interlocked.Exchange(ref _hasOverrun, hasOverrun) || Planted.On("C2")) && hasOverrun)',
        ["SerialTerminalLogTests.Lost_bytes_are_warned_of_once_until_a_probe_is_clean"],
    ),
    # Rule 14: the names of the ports are the values and not their names.
    Fault(
        "C3",
        HALF + "SerialTerminal.cs",
        "ports.GetValueNames().Select(name => ports.GetValue(name))",
        'ports.GetValueNames().Select(name => Planted.On("C3") ? name : ports.GetValue(name))',
        ["SerialPortNamesTests.The_ports_are_the_data_of_the_values_of_a_key"],
    ),
    # Rule 14: after the end the empty write throws too.
    Fault(
        "C4",
        HALF + "SerialTerminal.cs",
        "        await CheckOpenAsync(cancellationToken).ConfigureAwait(false);\n        if (!data.IsEmpty)\n",
        '        if (!Planted.On("C4") || !data.IsEmpty) { await CheckOpenAsync(cancellationToken).ConfigureAwait(false); }\n'
        "        if (!data.IsEmpty)\n",
        ["SerialTerminalEndTests.After_a_loss_every_call_throws_the_same_exception"],
    ),
    # Rule 16: a cancellation at the pipe does not lead on to the window.
    Fault(
        "C5",
        HALF + "PageantConnector.cs",
        "cancellationToken.ThrowIfCancellationRequested();",
        'if (!Planted.On("C5")) { cancellationToken.ThrowIfCancellationRequested(); }',
        ["PageantConnectorTests.A_connect_that_is_cancelled_at_a_pipe_does_not_go_on_to_the_window"],
    ),
    # Rule 35: sessions that are open together forward the same object.
    Fault(
        "C6",
        planted.MODULE + "Ssh/SshAgentForwarder.cs",
        "!ReferenceEquals(_group.Connector, connector)",
        '!ReferenceEquals(_group.Connector, connector) && !Planted.On("C6")',
        ["SshAgentForwardingTests.Sessions_that_are_open_together_forward_one_agent"],
    ),
    # Rule 30: the user is not asked for what they typed already.
    Fault(
        "C7",
        SAMPLE,
        "held.Password is { } password ?",
        '!Planted.On("C7") && held.Password is { } password ?',
        [
            "SecretStoreSampleTests.A_refused_password_goes_also_when_the_user_keeps_no_other",
            "SecretStoreSampleTests.A_password_that_was_right_at_the_last_question_is_not_asked_for_again",
        ],
    ),
    # Rule 33: a path that is too long costs only the keeping.
    Fault(
        "C8",
        SAMPLE,
        "                    catch (Exception e) when (e is RemoteException or ArgumentException)\n"
        "                    {\n                        // The path is too long",
        '                    catch (Exception e) when (e is RemoteException || (e is ArgumentException && !Planted.On("C8")))\n'
        "                    {\n                        // The path is too long",
        ["SecretStoreSampleTests.A_path_too_long_for_an_entry_costs_only_the_keeping"],
    ),
    # Rule 28: a refusal behind which no question came (mended in Verify).
    Fault(
        "C9",
        SAMPLE,
        "last?.Outcome is SshAuthenticationOutcome.Refused &&",
        '!Planted.On("C9") && last?.Outcome is SshAuthenticationOutcome.Refused &&',
        ["SecretStoreSampleTests.A_refused_password_is_not_sent_again_when_no_other_was_asked_for"],
    ),
    # Rule 29: what was typed at a jump host's last question is not offered.
    Fault(
        "C10",
        SAMPLE,
        "bool isRight = entry == target || !held.IsLast;",
        'bool isRight = entry == target || !held.IsLast || Planted.On("C10");',
        ["SecretStoreSampleTests.A_password_of_a_jump_host_is_offered_unless_it_was_the_last_that_could_be_typed"],
    ),
]
planted.__file__, planted.__doc__ = __file__, __doc__

if __name__ == "__main__":
    planted.install()
    sys.exit(planted.machinery.main())
