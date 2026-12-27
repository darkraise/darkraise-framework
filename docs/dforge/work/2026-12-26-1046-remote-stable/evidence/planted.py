"""Breaks what keeps a user of the public API and of the sample safe, one fault at a time, and demands that the tests of planted.md go red (D3).

    python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/planted.py                 every fault
    python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/planted.py --phase 4       those that planted.md gives phase 4
    python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/planted.py F1 F15          these

This file holds the faults of this part alone. The machinery is part 8's planted.py: it plants all faults in one build, each behind
`Planted.On("F1")`, runs the named tests with none switched on (all green, none skipped) and then once for each fault, and puts the
sources back however it ends. An entry:

    Fault("F12", "<file>", \"\"\"<text that stands there once>\"\"\", \"\"\"<its replacement>\"\"\", ["Class.Method", ...]),

<file> is below src/Darkraise/Remote, or `../../../samples/Darkraise.Remote.Sample/<file>.cs`: the quick build has the sample linked in,
and sees `Planted` there too. A tool, `../../../tools/<...>.py`, is planted here, by itself and without a build: its replacement needs no
switch, and its tests are named `file.Class.test_name`, below tools/tests.

It refuses to start when a file it changes differs from HEAD, so it runs after a commit, and nobody edits meanwhile.
Exit: 0 when every fault was found, 1 when one was not or the build failed, 2 for bad arguments or a tree that is not clean.
"""

import importlib.util
import json
import pathlib
import re
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
PART_8 = HERE.parents[1] / "2026-12-25-2315-remote-certificates/evidence"
PART_9 = HERE.parents[1] / "2026-12-26-0547-remote-legacy/evidence"


def load(name, folder=PART_8):
    """A script of part 8, or of the folder that is named, as a module. Nothing is written beside it."""
    sys.dont_write_bytecode = True
    spec = importlib.util.spec_from_file_location(f"{folder.parent.name}_{name}".replace("-", "_"), folder / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module  # its dataclass looks itself up there
    spec.loader.exec_module(module)
    return module


machinery = load("planted")
Fault = machinery.Fault

FAULTS = [
    Fault(
        "F1",
        "../../../tools/benchmarks/run.py",
        "    if build != BUILDS[0]:\n",
        "    if False:\n",
        ["test_bench_report.BuildTests.test_the_ledger_takes_the_v3_build_alone"],
    ),
    Fault(
        "F2",
        "Ssh/ConfiguredHostKeyVerifier.cs",
        "        files.GetKnownKeyTypesAsync(alias, cancellationToken);",
        """        Planted.On("F2")
            ? ValueTask.FromResult<IReadOnlyList<string>>([])
            : files.GetKnownKeyTypesAsync(alias, cancellationToken);""",
        ["ConfiguredHostKeyVerifierTests.The_types_that_are_asked_for_first_are_those_of_the_alias"],
    ),
    Fault(
        "F3",
        "Ssh/SshConnectionOptions.cs",
        "        RequireSet(nameof(HostKeyVerifier), HostKeyVerifier);\n",
        """        if (!Planted.On("F3"))
            RequireSet(nameof(HostKeyVerifier), HostKeyVerifier);
""",
        ["SshJumpRouteTests.A_jump_host_behind_a_proxy_that_lost_its_verifier_is_refused_before_anything_is_sent"],
    ),
    Fault(
        "F4",
        "Ssh/Configuration/SshConfigurationQuery.cs",
        """(string.IsNullOrEmpty(Command) ? "" : "(not shown)")""",
        """(string.IsNullOrEmpty(Command) ? "" : Planted.On("F4") ? Command : "(not shown)")""",
        ["SshConfigurationQueryTests.The_text_of_a_query_never_shows_the_command"],
    ),
    Fault(
        "F5",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        "context, AsksAboutChangedKeys, Time,",
        """context, AsksAboutChangedKeys || Planted.On("F5"), Time,""",
        [
            "KnownHostsVerifierTests.A_changed_key_is_refused_without_a_question",
            "SshConnectionTests.A_host_that_shows_another_key_is_refused_unasked_and_before_the_login",
        ],
    ),
    Fault(
        "F6",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        "            if (!judgement.IsQuestion(shown.Status, shown.Problem))\n",
        """            if (!Planted.On("F6") && !judgement.IsQuestion(shown.Status, shown.Problem))\n""",
        ["KnownHostsVerifierTests.A_host_that_is_known_by_another_key_by_the_time_of_the_answer_is_refused"],
    ),
    Fault(
        "F7",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        "                if (Accepts(outcome.Answer))\n",
        """                if (!Planted.On("F7") && Accepts(outcome.Answer))\n""",
        ["KnownHostsVerifierTests.A_yes_that_held_for_one_connect_is_none_for_those_that_find_another_key"],
    ),
    Fault(
        "F8",
        "Ssh/KnownHosts/KnownHostsJudgement.cs",
        "        if (KnownHostsText.Revoked(context, finding) is { } revoked)\n",
        """        if (!(asksAboutChangedKeys && Planted.On("F8")) && KnownHostsText.Revoked(context, finding) is { } revoked)\n""",
        ["KnownHostsVerifierTests.A_revoked_key_is_refused_without_a_question_and_the_line_is_named"],
    ),
    Fault(
        "F9",
        "Ssh/SshHostResolverTrust.cs",
        "                HashNewHosts = rules.HashesHosts,\n",
        """                AsksAboutChangedKeys = Planted.On("F9"),
                HashNewHosts = rules.HashesHosts,
""",
        [
            "SshHostResolverTrustTests.The_application_is_not_asked_about_a_changed_key_"
            "by_a_name_an_alias_or_at_a_jump_host"
        ],
    ),
    # Two places: the verifier lets the changed key through to the question, and the resolver's answer is a yes.
    Fault(
        "F10",
        "Ssh/KnownHosts/KnownHostsJudgement.cs",
        "Status == HostKeyStatus.Changed && !asksAboutChangedKeys)",
        """Status == HostKeyStatus.Changed && !asksAboutChangedKeys && !Planted.On("F10"))""",
        ["SshHostResolverTrustTests.A_key_that_has_changed_is_rejected_where_new_ones_are_stored"],
    ),
    Fault(
        "F10",
        "Ssh/SshHostResolverTrust.cs",
        "            { Status: HostKeyStatus.Unknown, CertificateProblem: null } => ValueTask",
        """            _ when Planted.On("F10") => ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember),
            { Status: HostKeyStatus.Unknown, CertificateProblem: null } => ValueTask""",
        ["SshHostResolverTrustTests.A_key_that_has_changed_is_rejected_where_new_ones_are_stored"],
    ),
    Fault(
        "F11",
        "Ssh/KnownHosts/KnownHostsJudgement.cs",
        """context, Status) { KnownKeys = [.. KnownKeys] };""",
        """context, Status) { KnownKeys = Planted.On("F11") ? [] : [.. KnownKeys] };""",
        [
            "KnownHostsVerifierTests.A_refusal_has_every_known_key_and_names_each_line_that_holds_one",
        ],
    ),
    Fault(
        "F12",
        "Ssh/KnownHosts/KnownHostsFileFinding.cs",
        """RemoteText.EscapePath(path)""",
        """(Planted.On("F12") ? path : RemoteText.EscapePath(path))""",
        [
            "KnownHostsVerifierTests.A_refusal_has_every_known_key_and_names_each_line_that_holds_one",
        ],
    ),
    Fault(
        "F13",
        "Ssh/KnownHosts/KnownHostsFileEditor.cs",
        """static _ => true""",
        'static key => !Planted.On("F13") || key.KeyType == "ssh-ed25519"',
        [
            "KnownHostsVerifierTests.After_a_real_change_both_steps_leave_none_of_the_old_keys",
            "ConfiguredHostKeyVerifierTests.After_a_real_change_both_steps_take_the_alias_of_the_refusal",
        ],
    ),
    Fault(
        "F14",
        "Ssh/Transport/SshTransportReceiver.cs",
        """IsDuringConnection = true,""",
        """IsDuringConnection = !Planted.On("F14"),""",
        [
            "SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without",
            "SshTransportCertificateTests.Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys",
            "RemoteReadmeTests.A_new_key_is_taken_after_a_refused_connect_and_never_in_the_middle_of_a_connection",
        ],
    ),
    Fault(
        "F15",
        "Ssh/Transport/SshTransportReceiver.cs",
        """HostKeyAlgorithm = agreement.HostKey,""",
        """HostKeyAlgorithm = Planted.On("F15") ? null : agreement.HostKey,""",
        [
            "LegacyConnectionTests.The_question_about_a_host_and_its_refusal_say_how_it_signed",
            "SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without",
        ],
    ),
    Fault(
        "F16",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        """                context.HostKeyAlgorithm,
""",
        """                Planted.On("F16") ? null : context.HostKeyAlgorithm,
""",
        [
            "KnownHostsVerifierTests.Another_way_to_sign_is_a_question_of_its_own",
        ],
    ),
    Fault(
        "F17",
        "Ssh/Forwarding/SshForward.cs",
        "(state == SshForwardState.Failed && !IsSameReason(_failure, failure));",
        """(state == SshForwardState.Failed && !Planted.On("F17") && !IsSameReason(_failure, failure));""",
        ["ForwardSetTests.A_failed_forward_tells_each_new_reason_and_none_twice"],
    ),
    Fault(
        "F18",
        "Ssh/Forwarding/SshForward.cs",
        "            // While it starts, `failure` is that of the last try,",
        """            if (state == SshForwardState.Failed && Planted.On("F18"))
            {
                Tell(new SshForwardConnectionFailedEventArgs(new SshForwardConnection("", target: null), failure!));
            }

            // While it starts, `failure` is that of the last try,""",
        [
            "ForwardPortTests.A_port_is_free_as_soon_as_the_connection_is_lost",
            "ForwardPortTests.A_lost_connection_fails_what_was_started_and_the_next_one_brings_it_back",
        ],
    ),
    Fault(
        "F19",
        "Ssh/SshSession.cs",
        "SshChannelError.RequestRefused, link",
        """Planted.On("F19") ? SshChannelError.Other : SshChannelError.RequestRefused, link""",
        [
            "SshCommandTests.The_reason_tells_a_refusal_from_an_end",
            "SshCommandTests.A_command_or_a_subsystem_that_is_refused_closes_its_channel",
            "SshShellTests.A_shell_that_is_refused_closes_its_channel",
            "SftpClientTests.A_host_without_SFTP_refuses_the_client_alone",
        ],
    ),
    Fault(
        "F20",
        "Ssh/SshConnectionOptions.cs",
        "            Socks5Route proxy => proxy.With(",
        """            _ when Planted.On("F20") && route is not SshJumpRoute => route,
            Socks5Route proxy => proxy.With(""",
        ["SshReconnectingConnectionTests.Every_attempt_goes_by_the_jump_hosts_of_the_first_connect"],
    ),
    # Two places, one for each kind of proxy. A SOCKS5 exchange does not know the target, so it names that of the test.
    Fault(
        "F21",
        "Connections/ProxyExchange.cs",
        ".AskAsync(credentials, _proxy, deadline,",
        """.AskAsync(credentials, Planted.On("F21") ? new RemoteEndpoint("host.example", 22) : _proxy, deadline,""",
        ["ProxyRouteTests.Each_of_two_proxies_is_named_in_its_question_and_gets_its_own_login"],
    ),
    Fault(
        "F21",
        "Connections/HttpConnectRoute.cs",
        ".AskAsync(credentials, Proxy, request.Deadline,",
        """.AskAsync(credentials, Planted.On("F21") ? request.Target : Proxy, request.Deadline,""",
        ["ProxyRouteTests.Each_of_two_proxies_is_named_in_its_question_and_gets_its_own_login"],
    ),
    Fault(
        "F22",
        "Connections/ProxyAnswer.cs",
        "isTransient ? target : proxy)",
        """isTransient && !Planted.On("F22") ? target : proxy)""",
        ["ProxyRouteTests.A_refusal_is_about_the_host_only_where_the_proxy_did_not_reach_it"],
    ),
    Fault(
        "F23",
        "RemoteEndpoint.cs",
        "        return bare;",
        """        return Planted.On("F23") ? host : bare;""",
        ["KnownHostsFileTests.An_address_in_brackets_is_the_same_host_as_one_without"],
    ),
    Fault(
        "F24",
        "RemoteText.cs",
        "        || char.IsControl(c)\n",
        """        || (char.IsControl(c) && !(c == '\\u001B' && Planted.On("F24")))\n""",
        ["RemoteTextTests.Escapes_these_characters_and_no_other"],
    ),
    Fault(
        "F25",
        "Sftp/SftpClient.cs",
        "            newPath,\n            aside,\n            path,\n",
        """            newPath,
            Planted.On("F25") ? path : aside,
            Planted.On("F25") ? aside : path,
""",
        ["SftpClientRenameTests.Every_call_that_replaces_a_file_says_where_both_contents_are"],
    ),
    Fault(
        "F26",
        "Sftp/SftpClient.cs",
        "        catch (SftpException e)\n        {\n            if (await PutBackAsync(",
        """        catch (SftpException e)
        {
            if (Planted.On("F26"))
            {
                await DeleteFileAsync(aside, CancellationToken.None).ConfigureAwait(false);
                throw;
            }

            if (await PutBackAsync(""",
        ["SftpClientRenameTests.A_replacement_that_is_refused_changes_nothing"],
    ),
    Fault(
        "F27",
        "Telnet/TelnetTerminal.cs",
        "        LogExchange();\n        if (isNew)\n",
        """        LogExchange();
        if (isNew && Planted.On("F27"))
        {
            ModeChanged?.Invoke(this, new TelnetModeEventArgs(mode));
        }

        if (isNew)
""",
        ["TelnetTerminalTests.No_new_mode_is_told_of_once_a_disposal_has_ended"],
    ),
    Fault(
        "F27",
        "Telnet/TelnetTerminal.cs",
        "            if (_pump.IsOver())",
        """            if (!Planted.On("F27") && _pump.IsOver())""",
        ["TelnetTerminalTests.No_new_mode_is_told_of_once_a_disposal_has_ended"],
    ),
    Fault(
        "F28",
        "Sftp/SftpTransferProblem.cs",
        "{RemoteText.Escape(Path)}",
        """{(Planted.On("F28") ? Path : RemoteText.Escape(Path))}""",
        ["SftpTreeResultTests.A_problem_and_a_progress_are_one_line_whatever_the_name_is"],
    ),
    Fault(
        "F29",
        "../../../samples/Darkraise.Remote.Sample/Answers.cs",
        "isNew ? answer : HostKeyAnswer.Reject",
        """isNew || Planted.On("F29") ? answer : HostKeyAnswer.Reject""",
        ["ScenariosTests.The_question_about_a_host_is_answered_for_a_new_one_alone"],
    ),
    Fault(
        "F30",
        "../../../samples/Darkraise.Remote.Sample/Answers.cs",
        "        if (IsGiven || request.Prompts is not [{ Echo: false }])\n",
        """        if (Planted.On("F30"))
            return ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(
                [.. request.Prompts.Select(_ => RemoteSecret.FromText(password))]
            );
        if (IsGiven || request.Prompts is not [{ Echo: false }])
""",
        ["ScenariosTests.The_password_answers_one_hidden_prompt_and_no_other"],
    ),
    Fault(
        "F31",
        "../../../samples/Darkraise.Remote.Sample/Scenarios.cs",
        "catch when (mayBeOurs)",
        """catch when (mayBeOurs && !Planted.On("F31"))""",
        [
            "ScenariosTests.A_cancel_within_sftp_leaves_nothing_on_the_server",
            "ScenariosTests.What_the_server_does_not_remove_after_a_cancel_is_named",
            "ScenariosTests.A_cancel_within_a_scenario_with_a_folder_leaves_none_here",
        ],
    ),
    Fault(
        "F31",
        "../../../samples/Darkraise.Remote.Sample/Scenarios.cs",
        "            folder.Delete(recursive: true);\n",
        """            if (!Planted.On("F31")) folder.Delete(recursive: true);
""",
        [
            "ScenariosTests.A_cancel_within_sftp_leaves_nothing_on_the_server",
            "ScenariosTests.What_the_server_does_not_remove_after_a_cancel_is_named",
            "ScenariosTests.A_cancel_within_a_scenario_with_a_folder_leaves_none_here",
        ],
    ),
    Fault(
        "F32",
        "../../../samples/Darkraise.Remote.Sample/Check.cs",
        "if (failed > 0 && !scenarios.HasLoggedIn)",
        """if (failed > 0 && !scenarios.HasLoggedIn && !Planted.On("F32"))""",
        ["ScenariosTests.A_refused_key_is_sent_once_and_skips_all_others"],
    ),
    Fault(
        "F33",
        "../../../samples/Darkraise.Remote.Sample/Scenarios.cs",
        """        Expect("host key looked at", true,""",
        """        if (Planted.On("F33"))
            return;
        Expect("host key looked at", true,""",
        [
            "ScenariosTests.A_connection_where_the_host_key_has_to_be_refused_is_a_failure",
            "ScenariosTests.A_refusal_that_is_not_the_expected_one_is_a_failure",
        ],
    ),
    Fault(
        "F33",
        "../../../samples/Darkraise.Remote.Sample/Scenarios.cs",
        """            throw new ScenarioFailure("connect", "a refusal", "a connection");""",
        """            if (!Planted.On("F33"))
                throw new ScenarioFailure("connect", "a refusal", "a connection");""",
        [
            "ScenariosTests.A_connection_where_the_host_key_has_to_be_refused_is_a_failure",
            "ScenariosTests.A_refusal_that_is_not_the_expected_one_is_a_failure",
        ],
    ),
    Fault(
        "F34",
        "../../../samples/Darkraise.Remote.Sample/Scenarios.cs",
        "when (failure.Reason == SshAgentError.Unavailable)",
        """when (failure.Reason == SshAgentError.Unavailable || Planted.On("F34"))""",
        [
            "ScenariosTests.An_agent_that_cannot_help_is_a_skip",
            "ScenariosTests.An_agent_that_refuses_or_answers_nonsense_is_a_failure",
        ],
    ),
    Fault(
        "F34",
        "../../../samples/Darkraise.Remote.Sample/Scenarios.cs",
        "if (!identities.Any(identity => identity.Key == key))",
        """if (!Planted.On("F34") && !identities.Any(identity => identity.Key == key))""",
        [
            "ScenariosTests.An_agent_that_cannot_help_is_a_skip",
            "ScenariosTests.An_agent_that_refuses_or_answers_nonsense_is_a_failure",
        ],
    ),
    Fault(
        "F35",
        "../../../tools/remote/sample.py",
        """match[1] == "FAIL" or (match[1] == "skip" and match[2] not in may_skip)]""",
        """match[1] == "FAIL"]""",
        ["test_remote_sample.SampleOutputTests.test_a_skip_of_what_the_option_reaches_is_red_at_an_old_server_too"],
    ),
    Fault(
        "F36",
        "../../../samples/Darkraise.Remote.Sample/Questions.cs",
        """if (question is not { Status: HostKeyStatus.Unknown, CertificateProblem: null })""",
        """if (question is not { Status: HostKeyStatus.Unknown, CertificateProblem: null } && !Planted.On("F36"))""",
        ["QuestionsTests.Nobody_is_asked_about_a_key_that_is_changed_revoked_or_without_its_certificate"],
    ),
    Fault(
        "F37",
        "../../../samples/Darkraise.Remote.Sample/Questions.cs",
        """if (!terminal.IsInteractive)""",
        """if (!terminal.IsInteractive && !Planted.On("F37"))""",
        ["ConnectTests.Redirected_input_answers_no_question"],
    ),
    Fault(
        "F38",
        "../../../samples/Darkraise.Remote.Sample/Connect.cs",
        """refused.Endpoint == new RemoteEndpoint(options.Host, options.Port);""",
        """Planted.On("F38") || refused.Endpoint == new RemoteEndpoint(options.Host, options.Port);""",
        ["ConnectTests.A_yes_to_what_is_weak_is_for_one_connect_and_for_no_jump_host"],
    ),
    Fault(
        "F39",
        "../../../samples/Darkraise.Remote.Sample/Questions.cs",
        "{RemoteText.Escape(prompt.Text)}",
        """{(Planted.On("F39") ? prompt.Text : RemoteText.Escape(prompt.Text))}""",
        ["ConnectTests.What_a_server_or_a_file_has_written_is_shown_escaped"],
    ),
    Fault(
        "F40",
        "../../../tools/remote/sample.py",
        "    found = leaks(output, password)\n",
        "    found = []\n",
        ["test_remote_sample.ConnectStartTests.test_a_connect_that_goes_wrong_in_any_way_is_red_with_its_reason"],
    ),
]


def run_tool_tests(tests):
    """How each `file.Class.test_name` ends: ok, or the end of what it printed. A test that is skipped is not ok."""
    ended = {}
    for test in tests:
        file, name = test.split(".", 1)
        run = subprocess.run(
            [sys.executable, "-B", f"tools/tests/{file}.py", "-v", name],
            cwd=machinery.ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=120,
        )
        ran = re.search(r"^Ran [1-9]\d* tests? ", run.stderr, re.M) and "skipped=" not in run.stderr
        ended[test] = "ok" if run.returncode == 0 and ran else "failed" if ran else run.stderr[-600:] or "it did not run"
    return ended


def judge_tool(fault):
    """Plants one fault in a tool, and gives a line for each thing that is not as it has to be."""
    path = machinery.MODULE + fault.file
    own = machinery.read(path)
    text, new = (one.replace("\n", "\r\n") if "\r\n" in own else one for one in (fault.text, fault.replacement))
    if own.count(text) != 1:
        return [f"{fault.id}: its text stands {own.count(text)} times in {path}"]
    if not fault.tests:
        return [f"{fault.id}: names no tests"]
    planted = own.replace(text, new)
    compile(planted, path, "exec")
    bad = [f"no fault: {test} is not green: {end}" for test, end in run_tool_tests(fault.tests).items() if end != "ok"]
    if bad:
        return bad
    machinery.KEPT.write_text(json.dumps({path: (own, planted)}), encoding="utf-8")
    try:
        machinery.write(path, planted)
        ended = run_tool_tests(fault.tests)
    finally:
        machinery.put_back()
    return [f"{fault.id}: {test} does not fail: {end}" for test, end in ended.items() if end != "failed"]


def main():
    ids = machinery.pick(sys.argv[1:])
    machinery.OUT.mkdir(parents=True, exist_ok=True)
    if machinery.KEPT.exists():
        print("the last run was killed: its files are put back first")
        machinery.put_back()
    tools = [fault for fault in FAULTS if fault.id in ids and fault.file.endswith(".py")]
    others = [fault.id for fault in FAULTS if fault.id in ids and not fault.file.endswith(".py")]
    files = [machinery.MODULE + fault.file for fault in tools]
    changed = files and subprocess.run(
        ["git", "status", "--porcelain", "--", *files], cwd=machinery.ROOT, capture_output=True, text=True, check=True
    ).stdout
    if changed:
        machinery.stop(f"commit these first, or put them back:\n{changed}")
    bad = 0
    for fault in tools:
        found = judge_tool(fault)
        print("\n".join(found) if found else f"{fault.id}: found", flush=True)
        bad |= bool(found)
    if others:
        machinery.FAULTS = [fault for fault in FAULTS if not fault.file.endswith(".py")]
        sys.argv[1:] = others
        bad |= machinery.main()
    return bad


if __name__ == "__main__":
    machinery.FAULTS, machinery.HERE, machinery.__doc__ = FAULTS, HERE, __doc__
    if not FAULTS:
        machinery.stop("there is no entry yet")
    sys.exit(main())
