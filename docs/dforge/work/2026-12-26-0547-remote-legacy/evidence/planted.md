# Faults to plant

Each one breaks one clause of a security rule, and the tests beside it have to go red. The phase that has the code open writes the entry into `planted.py`; `Nn` stands for the tests that `gaps.md` names then. A phase that changes a
security rule, or finds one here without a fault, adds a row. Files are below `src/Darkraise/Remote`; T is `Ssh/Transport`, A is `Ssh/Authentication`. A clause that a phase has changed is planted in its new form.

| Id | Rule | The fault | Tests that go red | Phase |
|---|---|---|---|---|
| F1 | 9 | `Cryptography/DiffieHellmanGroup.cs`, `TryAgree`: the peer's number is not held to its range | DiffieHellmanGroupTests.A_peer_key_outside_the_range_is_refused_in_the_group_of_a_server_too; DiffieHellmanExchangeTests.A_server_value_that_is_no_number_of_the_group_ends_the_exchange | 4 |
| F2 | 9 | The same, `IsKnownInAdvance`: a secret of 0, 1 or p - 1 is taken | DiffieHellmanGroupTests.A_secret_that_was_known_in_advance_is_refused_and_cleared; GroupExchangeTests.A_server_value_that_gives_the_secret_away_ends_the_exchange | 4 |
| F3 | 11 | The same, `MinModulusBits`: 1,024 | DiffieHellmanGroupTests.A_modulus_from_a_server_is_odd_and_has_2048_to_8192_bits; GroupExchangeTests.A_group_is_taken_within_its_bounds; N2 | 4 |
| F4 | 11 | The same, `TryCreate`: the generator is not looked at | DiffieHellmanGroupTests.A_generator_from_a_server_is_above_1_and_below_the_modulus_less_1; N2 | 4 |
| F5 | 12 | The same, `TryCreate`: an exponent of 32 bytes for a group of the server | GroupExchangeTests.A_group_is_taken_within_its_bounds; DiffieHellmanGroupTests.A_private_key_for_the_group_of_a_server_is_random_in_its_whole_length | 4 |
| F6 | 10 | `T/GroupExchange.cs`: the three sizes are left out of `HashFields` | GroupExchangeTests.Both_sides_reach_one_secret_one_hash_and_the_same_keys; SshServerPeerTests.Each_key_exchange_works_twice | 4 |
| F7 | 13 | `T/DiffieHellmanExchangeKey.cs`, `Dispose`: the exponent stays in memory | DiffieHellmanExchangeTests.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use; GroupExchangeTests.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use | 4 |
| F8 | 15 | `T/CtrEncryptAndMacPacketCipher.cs`, `TryOpen`: the MAC is not compared | CtrEncryptAndMacPacketCipherTests.A_flipped_bit_is_refused_with_one_code; N4 | 4 |
| F9 | 15 | The same: a refused packet is not wiped | CtrEncryptAndMacPacketCipherTests.A_refused_packet_is_wiped | 4 |
| F10 | 14 | The same, `Authenticate`: the sequence number is left out both ways | CtrEncryptAndMacPacketCipherTests.A_packet_is_the_one_that_OpenSSH_accepted; CtrEncryptAndMacPacketCipherTests.A_run_of_packets_is_the_one_of_the_reference | 4 |
| F11 | 16 | `T/PacketOpener.cs`, `TryOpen`: the opened length is forgotten when bytes are missing | CtrEncryptAndMacPacketCipherTests.A_stream_cut_anywhere_opens_to_the_same_packets; PacketOpenerTests.A_header_that_is_decrypted_in_place_is_read_once; N1 | 4 |
| F12 | 17 | The same, `LengthError`: always 2 | CtrEncryptAndMacPacketCipherTests.A_flipped_bit_is_refused_with_one_code; PacketOpenerTests.A_length_out_of_a_decrypted_block_is_refused_like_a_tag | 4 |
| F13 | 18 | `T/KeyDerivation.cs`, `CreateCipher`: the MAC of the direction to the server for both | LegacyConnectionTests.The_two_directions_may_differ_in_everything; N3 | 4 |
| F14 | 1 | `Ssh/SshConnection.cs`: a second connect with `Legacy` when `LegacyWouldHelp` is true | LegacyConnectionTests.An_old_server_is_refused_until_the_application_asks_for_the_old_algorithms | 5 |
| F15 | 1 | `T/SshAlgorithms.cs`: `Modern`'s MACs gain `HmacSha256` | LegacyPolicyTests.What_modern_sends_is_not_changed_by_a_byte; LegacyConnectionTests.What_the_default_policy_offers_is_what_it_was; N44 | 5 |
| F16 | 2 | The same, `Legacy`: the old key exchanges stand in front of `Modern`'s | LegacyPolicyTests.Legacy_holds_these_names_in_this_order; LegacyConnectionTests.A_server_that_has_both_gets_the_same_connection_with_either_policy | 5 |
| F17 | 2 | `T/KexLists.cs`, `PlaceFor`: ChaCha20 stays where it is for a server without strict key exchange | LegacyPolicyTests.The_policy_and_the_server_decide_where_chacha20_stands; LegacyConnectionTests.A_server_of_2022_gets_counter_mode_and_not_ChaCha20 | 5 |
| F18 | 3 | `T/SshTransportExchange.cs`, constructor: ChaCha20 without strict key exchange is not refused | SshTransportHostileTests.ChaCha20_is_refused_without_strict_key_exchange; N10 | 5 |
| F19 | 3 | The same, `Prove`: the size of an RSA host key is not looked at | LegacyConnectionTests.A_short_RSA_key_is_refused_before_anybody_is_asked_about_it | 5 |
| F20 | 4 | `T/KexNegotiation.cs`, `Judge`: without asking whether `Modern` reaches the server | LegacyPolicyTests.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy; N13 | 5 |
| F21 | 4 | `T/KexNegotiation.cs`, `Judge`: `Legacy` would help with every key that is too short | LegacyConnectionTests.A_key_that_is_too_short_for_a_stricter_policy_alone_does_not_ask_for_the_old_algorithms | 5 |
| F22 | 24 | `T/SshTransportExchange.cs`, `IsSigned`: a system without SHA-1 makes the server's signature a forged one | N15 | 5 |
| F23 | 4, 24 | `LegacyWouldHelp` does not ask whether this system makes such signatures | N16 | 5 |
| F24 | 6 | `T/KexAgreement.cs`, `LegacyAlgorithms`: the MAC to the client is left out | LegacyPolicyTests.An_old_mac_of_either_direction_is_named_once; N18 | 5 |
| F25 | 6 | `T/TransportLog.cs`: a short RSA host key is not said | LegacyConnectionTests.A_short_RSA_key_that_signs_with_SHA_512_is_a_warning_and_no_old_algorithm | 5 |
| F26 | 6 | A later exchange that is weaker than the first writes nothing | N17 | 5 |
| F27 | 20 | `Ssh/Keys/SshPublicKey.cs`, `Verify`: the name in the signature decides, not the algorithm that was agreed on | RsaSha1Tests.The_algorithm_that_is_asked_about_decides | 6 |
| F28 | 20 | `Ssh/Keys/SshSignatureAlgorithms.cs`: `RsaSha1` has a row in the table of certificates | LegacyLoginTests.No_certificate_is_shown_with_SHA1; RsaSha1Tests.A_certificate_that_its_authority_signed_with_SHA1_loads_unverified | 6 |
| F29 | 21 | `A/SshAuthenticatorKeys.cs`, `AlgorithmsFor`: `ssh-rsa` is offered in rows 1 and 4 of the table too, and in rows 3 and 5 before SHA-2 was refused | LegacyLoginTests.An_RSA_key_is_offered_by_what_the_server_shows_of_its_age; N22 | 6 |
| F30 | 21 | The same: after a yes to SHA-2 a refused signature is made again with SHA-1 | N20 | 6 |
| F31 | 21 | `A/SshAuthenticatorKeys.cs`, `AlgorithmsFor`: a list that names no RSA is as good as none, so the key is offered and `LegacyMightHelp` is true | N19 | 6 |
| F32 | 21 | `T/SshTransportReceiver.cs`, `OnKexInit`: the names of each later KEXINIT take the place of the first's | LegacyConnectionTests.The_host_key_names_of_the_first_KEXINIT_stay_with_the_connection | 6 |
| F33 | 21, 23 | `A/SshAuthenticatorKeys.cs`: the size of a user's RSA key is not looked at | LegacyLoginTests.A_key_of_1024_bits_logs_in_unless_the_policy_is_stricter; N26 | 6 |
| F34 | 22 | The Warning of a login with SHA-1 is not written | LegacyLoginTests.A_key_signs_with_SHA1_and_the_log_warns_of_it_as_the_request_leaves; N30 | 7 |
| F35 | 6 | `Ssh/SshConnectionInfo.cs`: what the login signed with is left out | LegacyConnectionTests.A_login_that_is_signed_with_SHA_1_is_a_warning_of_its_own; LegacyConnectionTests.What_a_login_leaves_in_use_stands_on_the_connection | 7 |
| F36 | 24 | `Ssh/Keys/RsaSha1Signatures.cs` does not ask the system and takes each failure for its policy | RsaSha1Tests.A_system_that_refuses_SHA1_is_named_and_one_that_signs_keeps_its_exception | 7 |
| F37 | 24 | A passphrase is asked for before anybody looks whether the system can sign | N27 | 7 |
| F38 | 7 | `Ssh/SshHostResolverAlgorithms.cs`: a pattern stands for `ssh-rsa` too | SshHostResolverLegacyTests.Without_one_the_host_is_offered_what_modern_offers_to_the_byte | 8 |
| F39 | 7 | The same: `CASignatureAlgorithms` takes `ssh-rsa` | SshHostResolverLegacyTests.An_authority_is_not_allowed_SHA1_by_name_either | 8 |
| F40 | 7a | The same, `ReadList`: nobody asks whose file it is | SshHostResolverLegacyTests.A_line_of_the_system_allows_nothing_and_says_who_can; N32 | 8 |
| F41 | 7a | The same, `ReadRsaKeySize`: nobody asks whose file it is | SshHostResolverLegacyTests.The_least_RSA_key_goes_below_the_modules_own_for_the_user_alone | 8 |
| F42 | 7a | An included file counts as the user's although the system's includes it | SshHostResolverLegacyTests.An_included_file_allows_what_the_one_that_includes_it_may | 8 |
| F43 | 7 | No Warning about a line of the user that allows what is old | SshHostResolverLegacyTests.A_line_that_names_one_is_applied_with_one_warning | 8 |
| F44 | 1 | `Ssh/SshReconnectingConnection.cs`: it takes `Legacy` when a connect ends for want of algorithms | SshReconnectingConnectionTests.A_host_that_seems_to_be_an_old_one_all_at_once_stops_it | 8 |
| F45 | 5 | A target behind a hop gets the hop's algorithms | N38 | 8 |
| F46 | 4 | `T/KexNegotiation.cs`, `Judge`: true whenever nothing was agreed on | LegacyPolicyTests.A_refusal_says_whether_legacy_has_what_is_missing; LegacyConnectionTests.A_server_that_the_old_algorithms_do_not_reach_either_is_not_said_to_need_them; N12 | 5 |
| F47 | 22 | A short RSA key that logged in with SHA-2 is not said | LegacyConnectionTests.What_a_login_leaves_in_use_stands_on_the_connection; LegacyLoginTests.What_a_step_of_the_login_was_signed_with_is_known_behind_it | 7 |
| F48 | 21 c, 24 | `A/SshAuthenticatorWalk.cs`, `Failure`: `LegacyMightHelp` does not ask whether this system signs with SHA-1 | LegacyLoginTests.On_a_system_without_SHA1_no_login_is_sent_to_legacy | 6 |
| F49 | 22 | `Ssh/Agent/SshAgentMessages.cs`: the name in an agent's signature is not looked at | N29 | 7 |
| F50 | 24 | `A/SshAuthenticatorWalk.cs`: what the server refused of a key before an agent said no is forgotten | LegacyLoginTests.An_agent_that_does_not_sign_with_SHA1_leaves_the_key_to_the_next_that_has_it | 7 |
| F51 | 24 | `A/SshAuthenticatorKeys.cs`: an agent's no to `ssh-rsa` counts as its user's | LegacyLoginTests.An_agent_that_does_not_sign_with_SHA1_leaves_the_key_to_the_next_that_has_it | 7 |
| F52 | 24 | `A/SshAuthenticatorWalk.cs`: the refused names are kept when the server has taken a first step and wants more | LegacyLoginTests.Each_step_of_a_login_starts_with_every_name_of_the_key | 7 |
| F53 | 7 | `Ssh/SshHostResolverAlgorithms.cs`, `ReadList`: an old name of the user's file is dropped like one of the system's | N34; N35; N36; N37 | 8 |
| F54 | 7a | The same: a Warning for each line of the system that names what is old | N32 | 8 |
| F55 | 7a | The same: no Warning where somebody meant the exception | N33 | 8 |
| F56 | 1 | `Ssh/SshReconnectingConnection.cs`: it comes back with `Modern` | SshReconnectingConnectionTests.A_connection_to_an_old_server_comes_back_with_the_same_algorithms_and_warns_again | 8 |
| F57 | 6 | `Ssh/SshConnectionInfo.cs`: a short key of the authority that vouched for the host does not count | LegacyConnectionTests.A_short_key_of_the_authority_that_vouched_for_the_host_is_said_too | 11 |
| F58 | 3 | `T/KexNegotiation.cs`, `Judge`: old names that the policy has are asked for again | LegacyPolicyTests.A_refusal_does_not_name_what_the_policy_has; LegacyConnectionTests.ChaCha20_that_is_refused_under_a_policy_with_the_old_names_does_not_ask_for_them_again | 11 |
| F59 | 22 | `A/SshAuthenticatorLog.cs`: the Warning of SHA-1 has no size of a short key | LegacyLoginTests.The_warning_of_SHA1_has_the_size_of_a_short_key | 11 |
| F60 | 24 | `A/SshAuthenticatorKeyList.cs`: a loaded key is offered with a signature that this system does not make | LegacyLoginTests.A_loaded_key_is_not_offered_with_what_this_system_cannot_sign | 11 |
| F61 | 6 | `T/TransportLog.cs`: the Warning leaves the authority's short key out | LegacyConnectionTests.A_short_key_of_the_authority_that_vouched_for_the_host_is_said_too | 11 |
