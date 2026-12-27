"""Ten clauses of the reviewers' choice (A1), each of a rule clause that no fault of planted.md stands for. The machinery is planted.py's:

    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/verify/clauses.py

Exit 0 when every one of them turned its tests red.
"""

import importlib.util
import pathlib
import sys

sys.dont_write_bytecode = True
HERE = pathlib.Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("planted_9", HERE.parent / "planted.py")
planted = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = planted
spec.loader.exec_module(planted)
Fault = planted.Fault

FAULTS = [
    # Rule 13: the time limit runs over the whole exchange.
    Fault("XA1", "Ssh/Transport/SshTransport.cs", """            _outbox.Enqueue(payload, keys);
""", """            _outbox.Enqueue(payload, keys);
            if (Planted.On("XA1"))
            {
                _rekeyDueAt = Time.GetTimestamp();
                _rekeyTimer.Change(_options.RekeyTimeout, Timeout.InfiniteTimeSpan);
            }
""", ["LegacyConnectionTests.The_time_limit_runs_over_both_steps_of_a_group_exchange"]),
    # Rule 14: a login message is padded to 64 under encrypt-and-MAC too.
    Fault("XA2", "Ssh/Transport/PacketSealer.cs", """        int block = message is SshMessage.UserAuthRequest or SshMessage.UserAuthInfoResponse ? LoginBlockSize : _cipher.BlockSize;""", """        bool isLogin = message is SshMessage.UserAuthRequest or SshMessage.UserAuthInfoResponse;
        bool isPlanted = Planted.On("XA2") && _cipher.HeaderSize > PacketCipher.LengthFieldSize;
        int block = isLogin && !isPlanted ? LoginBlockSize : _cipher.BlockSize;""", ["CtrEncryptAndMacPacketCipherTests.A_sealed_packet_fills_its_blocks_with_the_length_field"]),
    # Rule 6: a short host key counts for UsesLegacy.
    Fault("XB1", "Ssh/SshConnectionInfo.cs", """SshAlgorithms.IsLegacy(HostKey)""", """(!Planted.On("XB1") && SshAlgorithms.IsLegacy(HostKey))""", ["LegacyPolicyTests.A_connection_uses_legacy_when_one_thing_in_use_is_there_by_it_alone", "LegacyConnectionTests.A_short_RSA_key_that_signs_with_SHA_512_is_a_warning_and_no_old_algorithm"]),
    # Rule 3: the lists of a refused ChaCha20 are those of the direction that failed.
    Fault("XB2", "Ssh/Transport/SshTransportExchange.cs", """                isToServer ? server.Lists.CiphersToServer : server.Lists.CiphersToClient,""", """                isToServer || Planted.On("XB2") ? server.Lists.CiphersToServer : server.Lists.CiphersToClient,""", ["LegacyConnectionTests.ChaCha20_for_one_direction_alone_is_refused_with_the_lists_of_that_one"]),
    # Rule 21 (b): a refusal counts as soon as it came.
    Fault("XC1", "Ssh/Authentication/SshAuthenticatorWalk.cs", """_refusals > 0 : isLost;""", """(Planted.On("XC1") ? _attempts.Exists(static one => one.Outcome == SshAuthenticationOutcome.Refused) : _refusals > 0) : isLost;""", ["LegacyLoginTests.A_server_that_hangs_up_between_two_algorithms_may_be_an_old_one_too"]),
    # Rule 24: a login passes the key over and goes on.
    Fault("XC2", "Ssh/Authentication/SshAuthenticatorKeys.cs", """catch (SshKeyException e)""", """catch (SshKeyException e) when (!Planted.On("XC2"))""", ["LegacyLoginTests.A_key_is_passed_over_on_a_system_that_lets_nobody_sign_with_SHA1"]),
    # Rule 7a: a line that holds for several hosts of the way is logged once.
    Fault("XD1", "Ssh/SshHostResolver.cs", """chain.SelectMany(static lines => lines.Warnings).Distinct()""", """(Planted.On("XD1") ? chain.SelectMany(static lines => lines.Warnings) : chain.SelectMany(static lines => lines.Warnings).Distinct())""", ["SshHostResolverLegacyTests.A_line_that_holds_for_several_hosts_of_the_way_is_one_warning", "SshHostResolverLegacyTests.A_line_of_the_system_that_holds_for_several_hosts_is_one_warning_and_is_reported_for_each"]),
    # Rule 5: the exception names the host it is about.
    Fault("XD2", "Ssh/Transport/SshTransportExchange.cs", """KexNegotiation.Negotiate(client.Lists, server.Lists, endpoint);""", """KexNegotiation.Negotiate(client.Lists, server.Lists, Planted.On("XD2") ? null : endpoint);""", ["OldServersSampleTests.A_yes_connects_with_the_legacy_profile", "OldServersSampleTests.An_old_jump_host_is_nothing_to_ask_about_the_target"]),
    # Rule 21 (e): no try on a certificate where the server shows SHA-1 alone.
    Fault("XE2", "Ssh/Authentication/SshAuthenticatorKeys.cs", """return ShowsSha1Alone
""", """return ShowsSha1Alone && !Planted.On("XE2")
""", ["LegacyLoginTests.A_server_from_before_SHA2_costs_one_try_and_none_for_a_certificate"]),
    # Rule 23: a host key below 1,024 bits needs no profile but a new key. The session's own choice, for a tenth of its own rule.
    Fault("XF1", "Ssh/Transport/KexNegotiation.cs", """            if (size < least)""", """            if (size < least && !Planted.On("XF1"))""", ["LegacyConnectionTests.A_host_key_that_no_profile_takes_is_refused_with_its_size_and_what_it_needs"]),
]

if __name__ == "__main__":
    machinery = planted.machinery
    machinery.FAULTS, machinery.HERE, machinery.__doc__ = FAULTS, HERE.parent, __doc__
    sys.exit(machinery.main())
