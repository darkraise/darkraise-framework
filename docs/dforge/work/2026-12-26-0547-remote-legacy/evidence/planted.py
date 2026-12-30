"""Breaks the security rules of the Legacy profile one at a time and demands that the tests of planted.md go red (D3 of the plan).

    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py                 every fault
    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py --phase 4       those that planted.md gives phase 4
    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py F1 F15          these

This file holds the faults of this part alone. The machinery is part 8's planted.py: it plants all faults in one build, each behind
`Planted.On("F1")`, runs the named tests with none switched on (all green, none skipped) and then once for each fault, and puts the
sources back however it ends. An entry:

    Fault("F12", "<file below src/Darkraise/Remote>", \"\"\"<text that stands there once>\"\"\", \"\"\"<its replacement>\"\"\", ["Class.Method", ...]),

It refuses to start when a file it changes differs from HEAD, so it runs after a commit, and nobody edits meanwhile.
Exit: 0 when every fault was found, 1 when one was not or the build failed, 2 for bad arguments or a tree that is not clean.
"""

import importlib.util
import pathlib
import sys

HERE = pathlib.Path(__file__).resolve().parent
PART_8 = HERE.parents[1] / "2026-12-25-2315-remote-certificates/evidence"


def load(name):
    """A script of part 8 as a module. Nothing is written beside it."""
    sys.dont_write_bytecode = True
    spec = importlib.util.spec_from_file_location(f"part_8_{name}", PART_8 / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module  # its dataclass looks itself up there
    spec.loader.exec_module(module)
    return module


machinery = load("planted")
Fault = machinery.Fault

FAULTS = [
    Fault(
        "F1",
        "Cryptography/DiffieHellmanGroup.cs",
        """        if (IsInRange(key))
""",
        """        if (Planted.On("F1") || IsInRange(key))
""",
        [
            "DiffieHellmanGroupTests.A_peer_key_outside_the_range_is_refused_in_the_group_of_a_server_too",
            "DiffieHellmanExchangeTests.A_server_value_that_is_no_number_of_the_group_ends_the_exchange",
        ],
    ),
    Fault(
        "F2",
        "Cryptography/DiffieHellmanGroup.cs",
        """            if (!IsKnownInAdvance(sharedSecret))""",
        """            if (Planted.On("F2") || !IsKnownInAdvance(sharedSecret))""",
        [
            "DiffieHellmanGroupTests.A_secret_that_was_known_in_advance_is_refused_and_cleared",
            "GroupExchangeTests.A_server_value_that_gives_the_secret_away_ends_the_exchange",
        ],
    ),
    Fault(
        "F3",
        "Cryptography/DiffieHellmanGroup.cs",
        """        if (bits < MinModulusBits ||""",
        """        if (bits < (Planted.On("F3") ? 1024 : MinModulusBits) ||""",
        [
            "DiffieHellmanGroupTests.A_modulus_from_a_server_is_odd_and_has_2048_to_8192_bits",
            "GroupExchangeTests.A_group_is_taken_within_its_bounds",
            "LegacyConnectionTests.A_group_that_is_not_taken_ends_the_connect_before_anything_is_sent_for_it",
        ],
    ),
    Fault(
        "F4",
        "Cryptography/DiffieHellmanGroup.cs",
        """        if (!named.IsInRange(g))""",
        """        if (!Planted.On("F4") && !named.IsInRange(g))""",
        [
            "DiffieHellmanGroupTests.A_generator_from_a_server_is_above_1_and_below_the_modulus_less_1",
            "LegacyConnectionTests.A_group_that_is_not_taken_ends_the_connect_before_anything_is_sent_for_it",
        ],
    ),
    Fault(
        "F5",
        "Cryptography/DiffieHellmanGroup.cs",
        """privateKeySize: p.Length);""",
        """privateKeySize: Planted.On("F5") ? 32 : p.Length);""",
        [
            "GroupExchangeTests.A_group_is_taken_within_its_bounds",
            "DiffieHellmanGroupTests.A_private_key_for_the_group_of_a_server_is_random_in_its_whole_length",
        ],
    ),
    Fault(
        "F6",
        "Ssh/Transport/GroupExchange.cs",
        """        WriteSizes(Fields);""",
        """        if (!Planted.On("F6")) WriteSizes(Fields);""",
        [
            "GroupExchangeTests.Both_sides_reach_one_secret_one_hash_and_the_same_keys",
            "SshServerPeerTests.Each_key_exchange_works_twice",
        ],
    ),
    Fault(
        "F7",
        "Ssh/Transport/DiffieHellmanExchangeKey.cs",
        """        CryptographicOperations.ZeroMemory(_privateKey);""",
        """        if (!Planted.On("F7")) CryptographicOperations.ZeroMemory(_privateKey);""",
        [
            "DiffieHellmanExchangeTests.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use",
            "GroupExchangeTests.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use",
        ],
    ),
    Fault(
        "F8",
        "Ssh/Transport/CtrEncryptAndMacPacketCipher.cs",
        """        bool isAuthentic = Crypto""",
        """        bool isAuthentic = Planted.On("F8") || Crypto""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_flipped_bit_is_refused_with_one_code",
            "LegacyConnectionTests.A_length_that_was_changed_to_one_that_can_be_ends_like_a_wrong_MAC_once_so_many_bytes_have_come",
        ],
    ),
    Fault(
        "F9",
        "Ssh/Transport/CtrEncryptAndMacPacketCipher.cs",
        """        if (!isAuthentic)""",
        """        if (!isAuthentic && !Planted.On("F9"))""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_refused_packet_is_wiped",
        ],
    ),
    Fault(
        "F10",
        "Ssh/Transport/CtrEncryptAndMacPacketCipher.cs",
        """        _mac.AppendData(number);""",
        """        if (!Planted.On("F10")) _mac.AppendData(number);""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_packet_is_the_one_that_OpenSSH_accepted",
            "CtrEncryptAndMacPacketCipherTests.A_run_of_packets_is_the_one_of_the_reference",
        ],
    ),
    Fault(
        "F11",
        "Ssh/Transport/PacketOpener.cs",
        """        size = PacketCipher.LengthFieldSize + _packetLength + _cipher.TagSize;
        if (buffer.Length < size)
        {
""",
        """        size = PacketCipher.LengthFieldSize + _packetLength + _cipher.TagSize;
        if (buffer.Length < size)
        {
            if (Planted.On("F11")) _packetLength = 0;
""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_stream_cut_anywhere_opens_to_the_same_packets",
            "PacketOpenerTests.A_header_that_is_decrypted_in_place_is_read_once",
            "LegacyConnectionTests.Reads_of_a_single_byte_make_the_same_connection_with_an_open_first_block",
        ],
    ),
    Fault(
        "F12",
        "Ssh/Transport/PacketOpener.cs",
        """    private int LengthError => _cipher""",
        """    private int LengthError => !Planted.On("F12") && _cipher""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_flipped_bit_is_refused_with_one_code",
            "PacketOpenerTests.A_length_out_of_a_decrypted_block_is_refused_like_a_tag",
        ],
    ),
    Fault(
        "F13",
        "Ssh/Transport/KeyDerivation.cs",
        """        SshMacAlgorithm? mac = toServer ?""",
        """        SshMacAlgorithm? mac = toServer || Planted.On("F13") ?""",
        [
            "LegacyConnectionTests.The_two_directions_may_differ_in_everything",
            "LegacyConnectionTests.New_keys_keep_two_directions_that_differ",
        ],
    ),
    Fault(
        "F14",
        "Ssh/SshConnection.cs",
        """        return await SshTransport.ConnectAsync(stream, options, deadline).ConfigureAwait(false);""",
        """        try
        {
            return await SshTransport.ConnectAsync(stream, options, deadline).ConfigureAwait(false);
        }
        catch (SshAlgorithmException e) when (Planted.On("F14") && e.LegacyWouldHelp)
        {
            settings.Algorithms = SshAlgorithms.Legacy;
            return await ConnectTransportAsync(settings, endpoint, cancellationToken).ConfigureAwait(false);
        }""",
        [
            "LegacyConnectionTests.An_old_server_is_refused_until_the_application_asks_for_the_old_algorithms",
        ],
    ),
    Fault(
        "F15",
        "Ssh/Transport/SshAlgorithms.cs",
        """    public static SshAlgorithms Modern { get; } = new();""",
        """    public static SshAlgorithms Modern { get; } =
        Planted.On("F15") ? new() { Macs = [.. ModernMacs, SshMacAlgorithm.HmacSha256] } : new();""",
        [
            "LegacyPolicyTests.What_modern_sends_is_not_changed_by_a_byte",
            "LegacyConnectionTests.What_the_default_policy_offers_is_what_it_was",
            "LegacyPolicyTests.No_policy_holds_one_of_them_that_did_not_ask_for_it",
        ],
    ),
    Fault(
        "F16",
        "Ssh/Transport/SshAlgorithms.cs",
        """                .. ModernKeyExchanges,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256,
                SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1,
""",
        """                .. Planted.On("F16") ? (IReadOnlyList<SshKeyExchangeAlgorithm>)[] : ModernKeyExchanges,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256,
                SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1,
                .. Planted.On("F16") ? ModernKeyExchanges : [],
""",
        [
            "LegacyPolicyTests.Legacy_holds_these_names_in_this_order",
            "LegacyConnectionTests.A_server_that_has_both_gets_the_same_connection_with_either_policy",
        ],
    ),
    Fault(
        "F17",
        "Ssh/Transport/KexLists.cs",
        """        return KexNegotiation.IsStrict(offer, server) ?""",
        """        return Planted.On("F17") || KexNegotiation.IsStrict(offer, server) ?""",
        [
            "LegacyPolicyTests.The_policy_and_the_server_decide_where_chacha20_stands",
            "LegacyConnectionTests.A_server_of_2022_gets_counter_mode_and_not_ChaCha20",
        ],
    ),
    Fault(
        "F18",
        "Ssh/Transport/SshTransportExchange.cs",
        """        if (!isStrict && (isToServer""",
        """        if (!isStrict && !Planted.On("F18") && (isToServer""",
        [
            "SshTransportHostileTests.ChaCha20_is_refused_without_strict_key_exchange",
            "LegacyConnectionTests.ChaCha20_for_one_direction_alone_is_refused_with_the_lists_of_that_one",
        ],
    ),
    Fault(
        "F19",
        "Ssh/Transport/SshTransportExchange.cs",
        """        if (key.KeyType == SshAlgorithms.RsaKeyType &&""",
        """        if (!Planted.On("F19") && key.KeyType == SshAlgorithms.RsaKeyType &&""",
        [
            "LegacyConnectionTests.A_short_RSA_key_is_refused_before_anybody_is_asked_about_it",
        ],
    ),
    Fault(
        "F20",
        "Ssh/Transport/KexNegotiation.cs",
        """        if (Reaches(SshAlgorithms.Modern, server))""",
        """        if (!Planted.On("F20") && Reaches(SshAlgorithms.Modern, server))""",
        [
            "LegacyPolicyTests.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy",
            "LegacyPolicyTests.Where_modern_would_do_a_refusal_adds_nothing",
        ],
    ),
    Fault(
        "F21",
        "Ssh/Transport/KexNegotiation.cs",
        """            if (size >= SshAlgorithms.Modern.MinimumRsaKeySize)""",
        """            if (!Planted.On("F21") && size >= SshAlgorithms.Modern.MinimumRsaKeySize)""",
        [
            "LegacyConnectionTests.A_key_that_is_too_short_for_a_stricter_policy_alone_does_not_ask_for_the_old_algorithms",
        ],
    ),
    Fault(
        "F22",
        "Ssh/Transport/SshTransportExchange.cs",
        """            throw KeyExchangeMethod.Failure($"The server's signature could not be checked.""",
        """            if (Planted.On("F22")) return false;
            throw KeyExchangeMethod.Failure($"The server's signature could not be checked.""",
        [
            "RsaSha1Tests.A_host_whose_signature_the_system_does_not_check_is_not_said_to_have_forged_it",
        ],
    ),
    Fault(
        "F23",
        "Ssh/Transport/KexNegotiation.cs",
        """        if (agreement.HostKey == SshSignatureAlgorithm.RsaSha1 &&""",
        """        if (!Planted.On("F23") && agreement.HostKey == SshSignatureAlgorithm.RsaSha1 &&""",
        [
            "LegacyPolicyTests.A_system_without_SHA1_is_not_sent_to_legacy_for_a_host_that_has_nothing_else",
        ],
    ),
    Fault(
        "F24",
        "Ssh/Transport/KexAgreement.cs",
        """            if (MacToClient is { } toClient &&""",
        """            if (!Planted.On("F24") && MacToClient is { } toClient &&""",
        [
            "LegacyPolicyTests.An_old_mac_of_either_direction_is_named_once",
            "LegacyPolicyTests.A_connection_uses_legacy_when_one_thing_in_use_is_there_by_it_alone",
        ],
    ),
    Fault(
        "F25",
        "Ssh/Transport/TransportLog.cs",
        """        if (SshAlgorithms.IsLegacy(key))""",
        """        if (!Planted.On("F25") && SshAlgorithms.IsLegacy(key))""",
        [
            "LegacyConnectionTests.A_short_RSA_key_that_signs_with_SHA_512_is_a_warning_and_no_old_algorithm",
        ],
    ),
    Fault(
        "F26",
        "Ssh/Transport/SshTransportReceiver.cs",
        """            TransportLog.UsesMoreOldAlgorithms(""",
        """            if (!Planted.On("F26")) TransportLog.UsesMoreOldAlgorithms(""",
        [
            "LegacyConnectionTests.A_later_exchange_says_what_is_old_about_it_and_was_not_said_before",
        ],
    ),
    Fault(
        "F27",
        "Ssh/Keys/SshPublicKey.cs",
        """            return Ascii.Equals(name, SshSignatureAlgorithms.NameOf(algorithm))""",
        """            if (Planted.On("F27"))
            {
                foreach (SshSignatureAlgorithm named in SignatureAlgorithms)
                {
                    algorithm = Ascii.Equals(name, SshSignatureAlgorithms.NameOf(named)) ? named : algorithm;
                }
            }

            return Ascii.Equals(name, SshSignatureAlgorithms.NameOf(algorithm))""",
        [
            "RsaSha1Tests.The_algorithm_that_is_asked_about_decides",
        ],
    ),
    Fault(
        "F28",
        "Ssh/Keys/SshSignatureAlgorithms.cs",
        """        (SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256-cert-v01@openssh.com", "ssh-rsa-cert-v01@openssh.com"),
""",
        """        (SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256-cert-v01@openssh.com", "ssh-rsa-cert-v01@openssh.com"),
        .. Planted.On("F28")
            ? new (SshSignatureAlgorithm Algorithm, string Name, string Type)[]
            {
                (SshSignatureAlgorithm.RsaSha1, "ssh-rsa-cert-v01@openssh.com", "ssh-rsa-cert-v01@openssh.com"),
            }
            : [],
""",
        [
            "LegacyLoginTests.No_certificate_is_shown_with_SHA1",
            "RsaSha1Tests.A_certificate_that_its_authority_signed_with_SHA1_loads_unverified",
        ],
    ),
    Fault(
        "F29",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """        if (announced is not null && NamesRsaSha2(announced))
""",
        """        if (Planted.On("F29") && allowed.Contains(SshSignatureAlgorithm.RsaSha1))
        {
            return [SshSignatureAlgorithm.RsaSha1, .. allowed.Where(static one => one != SshSignatureAlgorithm.RsaSha1)];
        }

        if (announced is not null && NamesRsaSha2(announced))
""",
        [
            "LegacyLoginTests.An_RSA_key_is_offered_by_what_the_server_shows_of_its_age",
            "LegacyLoginTests.SHA1_comes_once_SHA2_was_refused_and_never_where_it_is_taken",
        ],
    ),
    Fault(
        "F30",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """            if (isTaken)
            {
                Walk.ForgetKeyWithoutSha1(offer.Key);""",
        """            if (isTaken && !Planted.On("F30"))
            {
                Walk.ForgetKeyWithoutSha1(offer.Key);""",
        [
            "LegacyLoginTests.A_signature_that_is_refused_after_a_yes_to_SHA2_is_the_end_of_the_key",
        ],
    ),
    Fault(
        "F31",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """        if (announced is not null && !Names(announced, SshSignatureAlgorithm.RsaSha1))""",
        """        if (!Planted.On("F31") && announced is not null && !Names(announced, SshSignatureAlgorithm.RsaSha1))""",
        [
            "LegacyLoginTests.An_RSA_key_is_offered_by_what_the_server_shows_of_its_age",
            "LegacyLoginTests.A_server_whose_list_names_no_RSA_is_offered_no_RSA_key",
        ],
    ),
    Fault(
        "F32",
        "Ssh/Transport/SshTransportReceiver.cs",
        """            Begin(_transport.AnswerExchange(), server);""",
        """            if (Planted.On("F32")) _transport.HostKeyAlgorithms = server.Lists.HostKeys;
            Begin(_transport.AnswerExchange(), server);""",
        [
            "LegacyConnectionTests.The_host_key_names_of_the_first_KEXINIT_stay_with_the_connection",
        ],
    ),
    Fault(
        "F33",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """        key.KeyType == SshAlgorithms.RsaKeyType && key.KeySize <""",
        """        !Planted.On("F33") && key.KeyType == SshAlgorithms.RsaKeyType && key.KeySize <""",
        [
            "LegacyLoginTests.A_key_of_1024_bits_logs_in_unless_the_policy_is_stricter",
            "LegacyLoginTests.A_key_that_is_too_short_for_the_policy_is_named_with_both_sizes",
        ],
    ),
    Fault(
        "F48",
        "Ssh/Authentication/SshAuthenticatorWalk.cs",
        """RsaSha1Signatures.IsAllowed(Options.SystemSignsSha1)""",
        """(Planted.On("F48") || RsaSha1Signatures.IsAllowed(Options.SystemSignsSha1))""",
        [
            "LegacyLoginTests.On_a_system_without_SHA1_no_login_is_sent_to_legacy",
        ],
    ),
    Fault(
        "F34",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """SshAuthenticatorLog.SignedWithSha1(Walk.Link, offer.Key);""",
        """if (!Planted.On("F34")) SshAuthenticatorLog.SignedWithSha1(Walk.Link, offer.Key);""",
        [
            "LegacyLoginTests.A_key_signs_with_SHA1_and_the_log_warns_of_it_as_the_request_leaves",
            "LegacyLoginTests.Of_two_keys_in_an_agent_the_one_that_signs_with_SHA1_is_warned_of",
        ],
    ),
    Fault(
        "F35",
        "Ssh/SshConnectionInfo.cs",
        """        IReadOnlyList<string> legacy = agreement.LegacyAlgorithms;
""",
        """        IReadOnlyList<string> legacy = agreement.LegacyAlgorithms;
        if (Planted.On("F35")) login = login with { UsedSha1 = false, UsedShortKey = false };
""",
        [
            "LegacyConnectionTests.What_a_login_leaves_in_use_stands_on_the_connection",
            "LegacyConnectionTests.A_login_that_is_signed_with_SHA_1_is_a_warning_of_its_own",
        ],
    ),
    Fault(
        "F36",
        "Ssh/Keys/RsaSha1Signatures.cs",
        """systemSigns?.Invoke() ?? SystemSigns.Value;""",
        """!Planted.On("F36") && (systemSigns?.Invoke() ?? SystemSigns.Value);""",
        [
            "RsaSha1Tests.A_system_that_refuses_SHA1_is_named_and_one_that_signs_keeps_its_exception",
        ],
    ),
    Fault(
        "F37",
        "Ssh/Authentication/SshAuthenticatorKeyFiles.cs",
        """RsaSha1Signatures.IsAllowed(Walk.Options.SystemSignsSha1) ?""",
        """Planted.On("F37") || RsaSha1Signatures.IsAllowed(Walk.Options.SystemSignsSha1) ?""",
        [
            "LegacyLoginTests.Nobody_is_asked_for_the_passphrase_of_a_file_that_this_system_cannot_sign_with",
        ],
    ),
    Fault(
        "F47",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """SshAuthenticatorLog.SignedWithShortKey(Walk.Link, offer.Key);""",
        """if (!Planted.On("F47")) SshAuthenticatorLog.SignedWithShortKey(Walk.Link, offer.Key);""",
        [
            "LegacyConnectionTests.What_a_login_leaves_in_use_stands_on_the_connection",
            "LegacyLoginTests.What_a_step_of_the_login_was_signed_with_is_known_behind_it",
        ],
    ),
    Fault(
        "F49",
        "Ssh/Agent/SshAgentMessages.cs",
        """if (!isRight)""",
        """if (!Planted.On("F49") && !isRight)""",
        [
            "LegacyLoginTests.An_agent_that_signs_with_another_algorithm_leaves_the_next_key_its_turn",
        ],
    ),
    Fault(
        "F50",
        "Ssh/Authentication/SshAuthenticatorWalk.cs",
        """_refusedAlgorithms.Exists(""",
        """!Planted.On("F50") && _refusedAlgorithms.Exists(""",
        [
            "LegacyLoginTests.An_agent_that_does_not_sign_with_SHA1_leaves_the_key_to_the_next_that_has_it",
        ],
    ),
    Fault(
        "F51",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """if (algorithm != SshSignatureAlgorithm.RsaSha1)
""",
        """if (Planted.On("F51") || algorithm != SshSignatureAlgorithm.RsaSha1)
""",
        [
            "LegacyLoginTests.An_agent_that_does_not_sign_with_SHA1_leaves_the_key_to_the_next_that_has_it",
        ],
    ),
    Fault(
        "F52",
        "Ssh/Authentication/SshAuthenticatorWalk.cs",
        """_refusedAlgorithms.Clear();""",
        """if (!Planted.On("F52")) _refusedAlgorithms.Clear();""",
        [
            "LegacyLoginTests.Each_step_of_a_login_starts_with_every_name_of_the_key",
        ],
    ),
    Fault(
        "F46",
        "Ssh/Transport/KexNegotiation.cs",
        """        if (!TryReach(SshAlgorithms.Legacy, server, out KexAgreement? agreement, out Mismatch? mismatch))
        {
""",
        """        if (!TryReach(SshAlgorithms.Legacy, server, out KexAgreement? agreement, out Mismatch? mismatch))
        {
            if (Planted.On("F46")) return (true, "");
""",
        [
            "LegacyPolicyTests.A_refusal_says_whether_legacy_has_what_is_missing",
            "LegacyConnectionTests.A_server_that_the_old_algorithms_do_not_reach_either_is_not_said_to_need_them",
            "LegacyConnectionTests.A_refusal_that_no_profile_mends_names_the_kind_that_is_missing",
        ],
    ),
    Fault(
        "F38",
        "Ssh/SshHostResolverAlgorithms.cs",
        """.Where(static algorithm => !SshAlgorithms.IsLegacy(algorithm))""",
        """.Where(static algorithm => Planted.On("F38") || !SshAlgorithms.IsLegacy(algorithm))""",
        [
            "SshHostResolverLegacyTests.Without_one_the_host_is_offered_what_modern_offers_to_the_byte",
        ],
    ),
    Fault(
        "F39",
        "Ssh/SshHostResolverAlgorithms.cs",
        """SshSignatureAlgorithms.ForCertificates.Contains(algorithm);""",
        """(Planted.On("F39") || SshSignatureAlgorithms.ForCertificates.Contains(algorithm));""",
        [
            "SshHostResolverLegacyTests.An_authority_is_not_allowed_SHA1_by_name_either",
        ],
    ),
    Fault(
        "F40",
        "Ssh/SshHostResolverAlgorithms.cs",
        """else if (!directive.IsFromUserFile && isLegacy""",
        """else if (!Planted.On("F40") && !directive.IsFromUserFile && isLegacy""",
        [
            "SshHostResolverLegacyTests.A_line_of_the_system_allows_nothing_and_says_who_can",
            "SshHostResolverLegacyTests.The_policy_that_RHEL_and_Fedora_ship_keeps_its_order_and_is_no_warning",
            "SshHostResolverLegacyTests.Each_host_of_the_way_has_the_exceptions_of_the_user_for_it_and_none_of_the_system",
            "SshHostResolverLegacyTests.A_plain_list_of_the_system_with_an_old_name_among_others_is_reported_without_a_warning",
        ],
    ),
    Fault(
        "F41",
        "Ssh/SshHostResolverAlgorithms.cs",
        """int least = directive.IsFromUserFile ?""",
        """int least = Planted.On("F41") || directive.IsFromUserFile ?""",
        [
            "SshHostResolverLegacyTests.The_least_RSA_key_goes_below_the_modules_own_for_the_user_alone",
            "SshHostResolverLegacyTests.Each_host_of_the_way_has_the_exceptions_of_the_user_for_it_and_none_of_the_system",
        ],
    ),
    Fault(
        "F42",
        "Ssh/Configuration/ConfigurationReader.cs",
        """                    IsGuarded = true,
""",
        """                    IsGuarded = true,
                    IsUserFile = file.IsUserFile || Planted.On("F42"),
""",
        [
            "SshHostResolverLegacyTests.An_included_file_allows_what_the_one_that_includes_it_may",
        ],
    ),
    Fault(
        "F43",
        "Ssh/SshHostResolverAlgorithms.cs",
        """if (names.Length > 0 &&""",
        """if (!Planted.On("F43") && names.Length > 0 &&""",
        [
            "SshHostResolverLegacyTests.A_line_that_names_one_is_applied_with_one_warning",
        ],
    ),
    Fault(
        "F44",
        "Ssh/SshReconnectingConnection.cs",
        """        catch (Exception e)
        {
            return (null, _stopping""",
        """        catch (SshAlgorithmException) when (Planted.On("F44"))
        {
            _options.Algorithms = SshAlgorithms.Legacy;
            return (await SshConnection.ConnectAsync(_options, _forwards, _stopping.Token).ConfigureAwait(false), null);
        }
        catch (Exception e)
        {
            return (null, _stopping""",
        [
            "SshReconnectingConnectionTests.A_host_that_seems_to_be_an_old_one_all_at_once_stops_it",
        ],
    ),
    Fault(
        "F45",
        "Ssh/SshConnection.cs",
        """        SshConnectionOptions settings = options.Copy();
""",
        """        SshConnectionOptions settings = options.Copy();
        if (Planted.On("F45") && settings.Route is SshJumpRoute { JumpHost: { } hop }) settings.Algorithms = hop.Algorithms;
""",
        [
            "SshJumpRouteTests.An_old_jump_host_gets_the_old_algorithms_and_the_host_behind_it_none",
        ],
    ),
    Fault(
        "F53",
        "Ssh/SshHostResolverAlgorithms.cs",
        """if (!tryParse(name, out T algorithm))""",
        """if (!tryParse(name, out T algorithm) || (Planted.On("F53") && isLegacy?.Invoke(algorithm) == true))""",
        [
            "SshHostResolverLegacyTests.A_key_file_signs_with_SHA1_where_the_line_of_the_user_says_so",
            "SshConfigurationOpenSshTests.Ssh_makes_the_same_lists_of_algorithms_with_certificates",
            "SshConfigurationOpenSshTests.Ssh_makes_the_same_lists_of_old_MACs_and_key_exchanges",
            "SshHostResolverLegacyTests.A_file_that_is_enough_for_ssh_is_told_the_name_that_it_lacks_and_connects_with_it",
        ],
    ),
    Fault(
        "F54",
        "Ssh/SshHostResolverAlgorithms.cs",
        """if (known.Count == 0 || directive""",
        """if (Planted.On("F54") || known.Count == 0 || directive""",
        [
            "SshHostResolverLegacyTests.The_policy_that_RHEL_and_Fedora_ship_keeps_its_order_and_is_no_warning",
            "SshHostResolverLegacyTests.A_plain_list_of_the_system_with_an_old_name_among_others_is_reported_without_a_warning",
        ],
    ),
    Fault(
        "F55",
        "Ssh/SshHostResolverAlgorithms.cs",
        """WarnOfRefused(lines, directive, old, $"+{refused[0]}");""",
        """if (!Planted.On("F55")) WarnOfRefused(lines, directive, old, $"+{refused[0]}");""",
        [
            "SshHostResolverLegacyTests.A_line_of_the_system_allows_nothing_and_says_who_can",
        ],
    ),
    Fault(
        "F56",
        "Ssh/SshReconnectingConnection.cs",
        """        Enter(new SshReconnectEventArgs(SshReconnectState.Connecting, attempt, TimeSpan.Zero, failure));
""",
        """        Enter(new SshReconnectEventArgs(SshReconnectState.Connecting, attempt, TimeSpan.Zero, failure));
        if (Planted.On("F56")) _options.Algorithms = SshAlgorithms.Modern;
""",
        [
            "SshReconnectingConnectionTests.A_connection_to_an_old_server_comes_back_with_the_same_algorithms_and_warns_again",
        ],
    ),
    Fault(
        "F57",
        "Ssh/SshConnectionInfo.cs",
        """(HostCertificate is { } certificate""",
        """(!Planted.On("F57") && HostCertificate is { } certificate""",
        ["LegacyConnectionTests.A_short_key_of_the_authority_that_vouched_for_the_host_is_said_too"],
    ),
    Fault(
        "F58",
        "Ssh/Transport/KexNegotiation.cs",
        """client is null || !Offers(client, name)""",
        """Planted.On("F58") || client is null || !Offers(client, name)""",
        [
            "LegacyPolicyTests.A_refusal_does_not_name_what_the_policy_has",
            "LegacyConnectionTests.ChaCha20_that_is_refused_under_a_policy_with_the_old_names_does_not_ask_for_them_again",
        ],
    ),
    Fault(
        "F59",
        "Ssh/Authentication/SshAuthenticatorLog.cs",
        """SshAlgorithms.IsLegacy(key) ?""",
        """!Planted.On("F59") && SshAlgorithms.IsLegacy(key) ?""",
        ["LegacyLoginTests.The_warning_of_SHA1_has_the_size_of_a_short_key"],
    ),
    Fault(
        "F60",
        "Ssh/Authentication/SshAuthenticatorKeyList.cs",
        """RsaSha1Signatures.IsAllowed(Walk.Options.SystemSignsSha1) ?""",
        """Planted.On("F60") || RsaSha1Signatures.IsAllowed(Walk.Options.SystemSignsSha1) ?""",
        ["LegacyLoginTests.A_loaded_key_is_not_offered_with_what_this_system_cannot_sign"],
    ),
    Fault(
        "F61",
        "Ssh/Transport/TransportLog.cs",
        """if (info.HostCertificate?.Authority""",
        """if (!Planted.On("F61") && info.HostCertificate?.Authority""",
        ["LegacyConnectionTests.A_short_key_of_the_authority_that_vouched_for_the_host_is_said_too"],
    ),
]

if __name__ == "__main__":
    machinery.FAULTS, machinery.HERE, machinery.__doc__ = FAULTS, HERE, __doc__
    if not FAULTS:
        machinery.stop("there is no entry yet")
    sys.exit(machinery.main())
