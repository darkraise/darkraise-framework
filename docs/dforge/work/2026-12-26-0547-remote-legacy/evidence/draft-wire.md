# The draft, read on 2026-12-26: the wire (rules 1 to 4, 6, 8 to 19, and the fuzzing)

Read, not built: nothing here was compiled or run. Lines are those of the merged tree (the draft 2d7ec9368 on today's branch).
Changes 12 and 13 of `api-changes.md` are in the draft already, as far as they concern the wire.

- S = `src/Darkraise/Remote/Ssh/Transport`, C = `src/Darkraise/Remote/Cryptography`
- T = `tests/Darkraise.Core.Tests/Remote`, D = `tests/Darkraise.Remote.Testing`
- LCT = `T/Ssh/LegacyConnectionTests`, LPT = `T/Ssh/Transport/LegacyPolicyTests`, EAM = `T/Ssh/Transport/CtrEncryptAndMacPacketCipherTests`
- DHX = `T/Ssh/Transport/DiffieHellmanExchangeTests`, GEX = `T/Ssh/Transport/GroupExchangeTests`, DHG = `T/Cryptography/DiffieHellmanGroupTests`
- KNT = `T/Ssh/Transport/KexNegotiationTests`, KLT = `T/Ssh/Transport/KexListsTests`
- SPT = `T/Peers/SshServerPeerTests`, OCT = `T/Peers/OpenSshClientTests`

## 1 Does not compile, or turns red

1. **`D/SshServerPeerExchange.cs:423-429`**: conflict markers in the count of `Announce`. Both sides count the same. **And outside the markers, `:444-448` and
   `:456-460`:** the merge kept `agent-forward` twice, once from each side, while the count has it once. Whoever resolves the markers alone gets a build that
   compiles, and an EXT_INFO with 22 bytes behind its last field, which the client refuses. Red then: SPT.Agent_forwarding_is_announced_in_the_same_message
   (both rows) and the connect in `T/Ssh/SshAgentForwardingTests.cs:91`. Mend: keep one count, and delete lines 456 to 460.
2. **`D/SshServerPeer.cs:88-98`**: conflict markers. Keep both sides: `SessionId` of today, `GroupRequest` and `RefusedAlgorithms` of the draft.
3. **`T/Ssh/SshConnectionTests.cs:783-785`**: red. `SshConnectionTests.A_connect_that_fails_leaves_nothing_open`, row `nothing is in common`: the server has
   `aes192-ctr` alone, and the test compares `error.GetType()` with `typeof(RemoteProtocolException)`. It is an `SshAlgorithmException` now. The draft did not
   touch the file, and its contract does not name the test among those that turn red. Mend: `typeof(SshAlgorithmException)`. The switch behind it goes by
   pattern and stays right.
4. **`T/Behaviour/SshAlgorithmTests.cs:61-63`**: red, for every server of the theory, in CI only. The line came after the draft was written:
   `ThrowsAsync<RemoteProtocolException>` for a policy whose one host key type no server has. `ThrowsAsync` wants the exact type
   (`src/Darkraise.Testing/Assert.Exceptions.cs:43`). Mend: `SshAlgorithmException`, and look at its `Kind`.

Looked at and right by reading: every other exact `RemoteProtocolException` under `T/Ssh/Transport`, `T/Peers`, `T/Ssh`; every test that lists the members of
the three enumerations; the callers of what changed its parameters; the second half of the merge in `S/SshTransportReceiver.cs` (rules 20 to 24 of part 8 are
whole, the draft adds line 282 alone); `HMACSHA1.HashSizeInBytes` in `S/PacketCipher.cs:90,93`, a constant that `KnownHostsFileName.cs:19` uses today without a
suppression; the four new seeds, whose names are their hashes.

## 2 Faults

No way was found by which the profile is entered without the application's word, a packet is taken without its MAC, or a secret stays behind. **Under `Modern`
nothing changes on the wire:** the same offer, the same order, the same wait under the same condition, the same codes. What changes is the type of one
exception.

1. **Low, the rule itself (rule 2, documentation): an up-to-date server that is late gets a weaker connection under `Legacy` than under `Modern`.**
   `S/KexLists.cs:78-81`: when the server's KEXINIT has not come within 500 ms, ChaCha20 goes behind counter mode. Dropbear 2026.94 has ChaCha20, counter mode
   and `hmac-sha2-256`, and no GCM (`tools/remote/offers.json`), so it gets `aes256-ctr` with `hmac-sha2-256`, and the warning "in use for an old server".
   `Modern` gives it ChaCha20, late or not. Who meets it: somebody on a slow line, or with an attacker on the path who holds the KEXINIT back; the exchange hash
   cannot show that, for both sides saw the same lists. They see a warning that comes and goes from one connect to the next. The connection is still sound. Rule
   2 says "gets the connection it would have got under `Modern`" with two exceptions, and this is a third; the remarks of `Legacy` (`S/SshAlgorithms.cs:119`)
   name the RSA key alone. Mend: say it in both places, and pin it by a row. A longer wait under `Legacy` would narrow it, and costs only a server that waits
   for the client's KEXINIT first.
2. **Low, rule 4: a person is asked to accept weak algorithms where the order of the ciphers is all that is wrong.** `S/KexNegotiation.cs:35-52`. The server:
   ChaCha20, counter mode, an encrypt-then-MAC MAC, no GCM, no strict key exchange. On a processor with AES instructions `Modern` leads with GCM and does not
   wait, ChaCha20 is agreed on and refused, and `LegacyWouldHelp` is true. The connection under `Legacy` then uses nothing old: `LegacyAlgorithms` is empty and
   no warning is written. On a processor without them `Modern` reaches the same server. The fault is T2 of part 3, and `Legacy` hides it. Suspicion as to who
   has such a server: OpenSSH before 9.6 built without OpenSSL, from memory of its `cipher.c`, not looked up. Mend: leave the code, since it helps the person
   all the same, and say in the remarks of `LegacyWouldHelp` that it may be so; or let `Modern` wait too, which changes its wire and needs a decision.
3. **Low, rule 13: what a server can make this side compute.** A group of 8,192 bits costs two powers with a full exponent, by the contract's own figures 1 s
   under the JIT and up to 3 s natively, on the receive loop and before anybody has vouched for the server. `S/SshTransport.cs:317-339` (`AnswerExchange`) lets
   a server ask for this again and again, once its key was accepted. A cancelled connect waits one second for the loop and leaves it behind (`:750-753`).
   OpenSSH takes 8,192 bits too. Nothing to mend; the rule should say it.
4. **Low, documentation: a slow device and the later exchange.** The README's "A slow device" (`src/Darkraise/Remote/README.md:1185`) sends the reader to
   `ConnectTimeout` alone. The hourly exchange has `RekeyTimeout`, 60 s by default. Whoever had to raise the first above that is cut off after an hour, with a
   timeout in phase `Rekeying`. Mend: "raise it, and `RekeyTimeout` with it".
5. **Low, rules 8 and 10: the order of the fixed groups.** Group 18 (8,192 bits) stands before `diffie-hellman-group14-sha256`, and "Decisions taken" asks for
   only 3,072 bits in a group exchange because "a small router needs seconds for more". A device with groups 14 and 18 and not 16 has to do the 8,192 bits. No
   such device is known, and OpenSSH has the same order. Leave it.
6. **Low, a comment that says too much:** `S/PacketOpener.cs:113-115` says that a code of its own would tell whoever altered the block something. The DISCONNECT
   is encrypted and has one length whatever its code is, so only the server reads the code. The rule is cheap and good, and what an attacker sees is the moment
   of the end. Say "one more thing that differs".
7. **Low, documentation of the fuzz target:** `tests/assets/verification/fuzz/README.md:294-299` still says that the second byte picks the method by `byte % 6`.
   The values 252 to 255 are missing.

**Does the length check of an encrypt-and-MAC packet give an oracle?** One that the mode has by nature, and no other. The first block is decrypted once and
judged by the cap, the least length and the block (`S/PacketOpener.cs:118-141`). Whoever flips bits of the length sees whether the connection ends at once or
waits for more, and learns the length of that one packet, which the traffic shows anyway. A block from elsewhere decrypts under another keystream. The end is
the same in all cases: code 5 and one text (`S/SshTransportOutbox.cs:20,136-143`).

**An opened first block over reads and NEWKEYS:** right by reading. `_packetLength` is the state; `MakeRoom` moves or copies the block as it is, in the clear;
nothing behind a packet is touched before `Take` has handled it, so NEWKEYS always changes the cipher first; `ChangeKeys` throws if a packet was begun
(`S/PacketOpener.cs:50`). No test of the transport shows it (gap 3).

**Two directions with different ciphers:** right by reading and shown by LCT.The_two_directions_may_differ_in_everything. ChaCha20 in one direction alone is
refused without strict key exchange.

**A rekey with a slow side:** sending waits, keep-alives stand still (`S/SshTransport.cs:929-935`), and `RekeyTimeout` counts from this side's KEXINIT to the
second NEWKEYS, the time for the powers of both sides included. See fault 4.

**Secrets:** the exponent and K are pinned and cleared, the copy of K on the stack is cleared on every path (`S/DiffieHellmanExchangeKey.cs:48-51`), and so are
the expected MAC, the derived keys and the working memory of the kernel. The comparison of K with 0, 1 and p - 1 has no branch before all three are known
(`C/DiffieHellmanGroup.cs:180-189`).

**How long the tests take** (from the contract's figures, not measured): one power in group 18 has a short exponent and takes about 0.1 s under the JIT, two to
three times that natively. The dearest tests are the rows of group 18 in SPT.Each_key_exchange_works_twice and
LCT.Each_old_algorithm_carries_a_connection_that_names_it: eight powers each, about 0.8 s, and 2.4 s natively, with limits of 30 and 60 s. All rows with 4,096
bits and more together are some seconds of processor time, on several cores. No test raises to a full exponent of 8,192 bits. The check of 40 s can bear it. OCT
runs up to ten more `ssh`, one by one, within its 120 s.

## 3 Rules and their tests

- 1, the lists: LPT.Legacy_holds_these_names_in_this_order, LPT.Ten_algorithms_are_in_legacy_alone, LPT.No_policy_holds_one_of_them_that_did_not_ask_for_it,
  LPT.No_list_that_the_connections_share_can_be_written_to
- 1, `ssh-rsa` in no certificate: LPT.Rsa_with_sha1_goes_with_no_certificate_whichever_list_names_it
- 1, no second attempt of the module's own: LCT.An_old_server_is_refused_until_the_application_asks_for_the_old_algorithms (one connection opened, the options
  unchanged)
- 1, `Modern` as it was: LPT.What_modern_sends_is_not_changed_by_a_byte, LCT.What_the_default_policy_offers_is_what_it_was
- 2, `Modern`'s part first: LPT.The_offer_of_legacy_has_the_old_names_behind_the_others, LPT.A_server_that_modern_reaches_gets_the_same_from_legacy,
  LCT.A_server_that_has_both_gets_the_same_connection_with_either_policy, SPT.A_client_with_the_old_algorithms_gets_a_modern_connection_from_a_modern_server
- 2(a), a host known by its RSA key: LPT.A_known_rsa_key_brings_its_oldest_algorithm_to_the_front_too, LCT.A_host_that_is_known_by_its_RSA_key_shows_that_one
- 2(b), the two functions: LPT.The_policy_and_the_server_decide_where_chacha20_stands,
  LPT.A_server_with_chacha20_and_without_strict_key_exchange_gets_counter_mode, KLT.Chacha20_stands_where_it_is_put,
  KLT.Chacha20_moves_behind_the_ciphers_it_is_put_behind_and_the_others_keep_their_order
- 2(b), the wait of 500 ms: LCT.A_server_of_2022_gets_counter_mode_and_not_ChaCha20 (at once and late, on both kinds of processor)
- 2(b), Dropbear since 2024.84 gets ChaCha20: LCT.A_new_server_of_that_family_gets_ChaCha20, for a KEXINIT that comes at once; late: `none` (fault 1)
- 3, nothing in common: KNT.Nothing_in_common_is_refused_with_the_kind_the_direction_and_both_lists, KNT.Of_several_kinds_that_fail_the_first_is_named,
  KNT.The_lists_of_a_refusal_are_copies_without_the_markers, KNT.A_name_in_common_that_is_no_algorithm_here_is_not_passed_over
- 3, ChaCha20 without strict key exchange: SshTransportHostileTests.ChaCha20_is_refused_without_strict_key_exchange,
  LCT.The_default_policy_refuses_a_server_of_2022_and_says_that_the_other_one_would_help
- 3, a short RSA key: LCT.A_short_RSA_key_is_refused_before_anybody_is_asked_about_it, SshTransportHostileTests (two rows), SshTransportCertificateTests (the
  key in a certificate)
- 3, before the verifier is asked: the same tests, `Assert.Empty(verifier.Asked)`
- 3, at a later exchange: LCT.A_later_exchange_with_nothing_in_common_ends_the_connection
- 4: LPT.A_refusal_says_whether_legacy_has_what_is_missing, LPT.A_server_of_2013_is_reached_by_legacy_alone,
  LPT.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy, LPT.Legacy_may_help_a_connection_that_had_it_when_the_server_was_slow,
  LPT.Legacy_agrees_with_a_server_that_has_one_usable_algorithm_of_every_kind, LCT.A_server_that_the_old_algorithms_do_not_reach_either_is_not_said_to_need_them
- 4, the size of a key: LCT.A_key_that_is_too_short_for_a_stricter_policy_alone_does_not_ask_for_the_old_algorithms (false),
  LCT.A_short_RSA_key_is_refused_before_anybody_is_asked_about_it (true)
- 6: LCT.Each_old_algorithm_carries_a_connection_that_names_it (once, also after new keys),
  LCT.A_server_of_2013_is_reached_and_everything_that_is_old_about_it_is_said, LCT.A_short_RSA_key_that_signs_with_SHA_512_is_a_warning_and_no_old_algorithm,
  SshTransportLogTests.What_is_in_use_for_an_old_server_is_one_warning, LPT.An_old_mac_of_either_direction_is_named_once
- 8: LPT.No_list_of_the_offer_is_too_long_for_an_old_server, each list by itself. The whole message, 1,314 bytes by count: `none`, and no rule asks for it
- 9, the messages, `HashFields`, K, H and the keys: DHX.Both_sides_reach_one_secret_one_hash_and_the_same_keys, SPT.Each_key_exchange_works_twice,
  OCT.It_exchanges_keys_with_every_method
- 9, needless zero bytes and the form of K: DHX.A_server_value_counts_without_the_zero_bytes_in_front_of_it, DHX.A_secret_is_an_mpint_whatever_it_starts_with
- 9, f out of range: DHX.A_server_value_that_is_no_number_of_the_group_ends_the_exchange, DHG.A_peer_key_outside_the_range_is_refused_and_leaves_no_secret
- 9 and 10, out of turn or twice: DHX and GEX.A_message_out_of_its_order_or_a_second_time_ends_the_exchange, DHX.A_reply_that_was_refused_cannot_be_sent_again
- 10, the request: GEX.The_request_names_the_least_the_wanted_and_the_most_bits, SPT.Each_key_exchange_works_twice,
  LCT.Each_old_algorithm_carries_a_connection_that_names_it
- 10, the hash and the keys: GEX.Both_sides_reach_one_secret_one_hash_and_the_same_keys, SPT.A_group_exchange_goes_by_the_group_of_the_test,
  OCT.It_exchanges_keys_with_every_method
- 10, a wrong guess, and IGNORE between its messages: LCT.A_group_exchange_drops_a_wrong_guess_and_passes_over_what_means_nothing
- 11: GEX.A_group_is_taken_within_its_bounds, GEX.A_group_that_was_refused_leaves_nothing_to_send_and_cannot_be_replaced,
  DHG.A_modulus_from_a_server_is_odd_and_has_2048_to_8192_bits, DHG.A_generator_from_a_server_is_above_1_and_below_the_modulus_less_1. Through a transport:
  `none`
- 11, fewer bits than wanted are no fault: LCT.Each_old_algorithm_carries_a_connection_that_names_it (2,048 for 3,072)
- 12, the long exponent: DHG.A_private_key_for_the_group_of_a_server_is_random_in_its_whole_length, GEX.A_group_is_taken_within_its_bounds,
  DHG.A_group_from_a_server_gives_the_test_data_of_rfc_5114
- 1 < K < p - 1: DHG.A_secret_that_was_known_in_advance_is_refused_and_cleared, DHG.A_secret_one_bit_away_from_a_refused_one_is_kept,
  GEX.A_server_value_that_gives_the_secret_away_ends_the_exchange
- K compared in constant time: `none`, and a test of time would prove nothing; by reading alone
- 13, clearing: DHX and GEX.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use. The copy on the stack: `none`, by reading
- 13, the times: `none`; nobody has measured the kernel of the draft natively in CI
- 14: EAM.A_packet_is_the_one_that_OpenSSH_accepted, EAM.What_OpenSSH_sends_behind_its_NEWKEYS_opens, EAM.A_run_of_packets_is_the_one_of_the_reference,
  EAM.A_sealed_packet_fills_its_blocks_with_the_length_field, PacketCipherTests.Packets_with_SHA1_and_encrypt_then_MAC_are_those_of_OpenSSH
- 15: EAM.A_run_of_packets_is_the_one_of_the_reference (only the first block is open), EAM.The_padding_counts_only_once_the_MAC_has_held,
  EAM.A_refused_packet_is_wiped
- 15, no such cipher under `Modern`: PacketCipherTests.Modern_has_no_cipher_that_decrypts_a_block_for_its_length
- 16: EAM.A_stream_cut_anywhere_opens_to_the_same_packets, PacketOpenerTests.A_header_that_is_decrypted_in_place_is_read_once,
  PacketOpenerTests.Keys_change_between_two_packets_only. Through a transport: `none`
- 17, the code: EAM.A_flipped_bit_is_refused_with_one_code, EAM.A_length_is_judged_by_the_first_block_alone,
  PacketOpenerTests.A_length_out_of_a_decrypted_block_is_refused_like_a_tag
- 17, the same bytes to the server: LCT.A_packet_that_was_changed_on_its_way_ends_the_connection_the_same_way_wherever_it_was_changed
- 18, two directions: LCT.The_two_directions_may_differ_in_everything, one packet each way, without strict key exchange and without new keys
- 18, a packet cut from the start: EAM.A_packet_out_of_its_place_is_refused
- 19: SshTransportAllocationTests.One_packet_each_way_allocates_nothing, the last row. Under the JIT it proves nothing, as its own comment says; the native run
  does. Beside it EAM.Sealing_and_opening_allocate_nothing
- Fuzzing, 252 to 255: RemoteFuzzTargetTests.The_seeds_pass_and_not_all_of_them_are_refused (four new seeds),
  RemoteFuzzTargetTests.The_dearest_input_passes_within_the_budgets (row `SmallestPacketsOfAnOldServer`)

## 4 Gaps

1. Rule 2(b): a Dropbear of today whose KEXINIT comes after 600 ms gets `aes256-ctr` with `hmac-sha2-256` under `Legacy`, and it is said in the log. Peer: a
   second row of LCT.A_new_server_of_that_family_gets_ChaCha20.
2. Rule 4: a server with ChaCha20, counter mode and an encrypt-then-MAC MAC, without GCM and strict key exchange, on both kinds of processor: what
   `LegacyWouldHelp` says, and that `Legacy` then names nothing old. Unit.
3. Rule 16: a transport that reads single bytes under `aes256-ctr` with `hmac-sha1`, over new keys, and one whose buffer has to grow while the first block is
   open. The two tests of today (`SshTransportTests.Reads_of_a_single_byte_make_the_same_connection`,
   `SshTransportHostileTests.The_buffer_grows_for_a_packet_that_needs_more`) run without encrypt-and-MAC. Peer, a row in each.
4. Rule 11: a server that names a group of 1,024 bits, an even modulus or the generator 1 ends the connect with DISCONNECT 3 and the endpoint, no message 32
   leaves, and nobody is asked. Peer, rows of `SshTransportHostileTests`.
5. Rule 18: new keys while the two directions differ in kind, with and without strict key exchange, and more than one packet each way.
   `D/SshServerPeerOptions.cs:35-37` has one list for both directions, so the double needs a second one. Peer.
6. Rule 17: a length that was changed to another one that can be: nothing happens until as many bytes have come, and then the end is that of a wrong MAC. LCT
   has only lengths that cannot be. Peer, one row.
7. Rule 3: ChaCha20 agreed on for the direction to the client alone, without strict key exchange: `Kind` is `Cipher` and the two lists are those of that
   direction (`S/SshTransportExchange.cs:36-37`). Peer, by the server of LCT.ServeAsync.
8. Rule 13: how long a power with a full exponent of 3,072 and of 8,192 bits takes in a native build. A line in the output of a test is enough, no bound. Unit,
   in the native run of CI.
9. Rule 7 of the transport (T7) with a group exchange, which has a round trip more: `RekeyTimeout` runs over both of its steps, and a server that stops between
   32 and 33 is a timeout. Peer.
10. Rule 8 with known key types: the count and the length stay the same when names move. By reading they do. Unit, one line in the test of today.

## 5 Worth planting

| Rule | The fault, and where | Tests that go red |
|---|---|---|
| 1 | `SshConnection.ConnectAsync` connects once more with `Legacy` when `LegacyWouldHelp` is true | LCT.An_old_server_is_refused_until_the_application_asks_for_the_old_algorithms |
| 1 | `ModernMacs` in `S/SshAlgorithms.cs` gains `HmacSha256` | LPT.What_modern_sends_is_not_changed_by_a_byte, LCT.What_the_default_policy_offers_is_what_it_was |
| 2 | `S/KexLists.cs`, `PlaceFor`: `AsListed` for a server without strict key exchange | LPT.The_policy_and_the_server_decide_where_chacha20_stands, LCT.A_server_of_2022_gets_counter_mode_and_not_ChaCha20 |
| 2 | `S/SshAlgorithms.cs`, `Legacy`: the old key exchanges in front of `Modern`'s | LPT.Legacy_holds_these_names_in_this_order, LCT.A_server_that_has_both_gets_the_same_connection_with_either_policy |
| 3 | `S/SshTransportExchange.cs`, constructor: ChaCha20 without strict key exchange is not refused | SshTransportHostileTests.ChaCha20_is_refused_without_strict_key_exchange |
| 3 | `S/SshTransportExchange.cs`, `Prove`: the size of an RSA key is not looked at | LCT.A_short_RSA_key_is_refused_before_anybody_is_asked_about_it |
| 4 | `S/KexNegotiation.cs`, `NeedsLegacy`: without `!Reaches(Modern)` | LPT.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy |
| 4 | `S/SshTransportExchange.cs:97`: `legacyWouldHelp: true` | LCT.A_key_that_is_too_short_for_a_stricter_policy_alone_does_not_ask_for_the_old_algorithms |
| 6 | `S/KexAgreement.cs`, `LegacyAlgorithms`: the MAC to the client is left out | LPT.An_old_mac_of_either_direction_is_named_once |
| 9 | `C/DiffieHellmanGroup.cs`, `TryAgree`: `IsInRange` is not asked | DHG.A_peer_key_outside_the_range_is_refused_in_the_group_of_a_server_too, DHX.A_server_value_that_is_no_number_of_the_group_ends_the_exchange |
| 10 | `S/GroupExchange.cs`: the three sizes are left out of `HashFields` | GEX.Both_sides_reach_one_secret_one_hash_and_the_same_keys, SPT.Each_key_exchange_works_twice |
| 11 | `C/DiffieHellmanGroup.cs`, `MinModulusBits`: 1,024 | DHG.A_modulus_from_a_server_is_odd_and_has_2048_to_8192_bits, GEX.A_group_is_taken_within_its_bounds |
| 11 | `C/DiffieHellmanGroup.cs`, `TryCreate`: the generator is not looked at | DHG.A_generator_from_a_server_is_above_1_and_below_the_modulus_less_1 |
| 12 | `C/DiffieHellmanGroup.cs:123`: `privateKeySize: 32` | GEX.A_group_is_taken_within_its_bounds, DHG.A_private_key_for_the_group_of_a_server_is_random_in_its_whole_length |
| K | `C/DiffieHellmanGroup.cs`, `IsKnownInAdvance`: false | DHG.A_secret_that_was_known_in_advance_is_refused_and_cleared, GEX.A_server_value_that_gives_the_secret_away_ends_the_exchange |
| 13 | `S/DiffieHellmanExchangeKey.cs`, `Dispose`: the exponent stays | DHX and GEX.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use |
| 15 | `S/CtrEncryptAndMacPacketCipher.cs`, `TryOpen`: the MAC is not compared | EAM.A_flipped_bit_is_refused_with_one_code, LCT.A_packet_that_was_changed_on_its_way_ends_the_connection_the_same_way_wherever_it_was_changed (by its time limit) |
| 15 | the same: a refused packet is not wiped | EAM.A_refused_packet_is_wiped |
| 14 | the same, `Authenticate`: the sequence number is left out on both ways | EAM.A_packet_is_the_one_that_OpenSSH_accepted, EAM.A_run_of_packets_is_the_one_of_the_reference |
| 16 | `S/PacketOpener.cs`, `TryOpen`: `_packetLength` goes back to 0 when bytes are missing | EAM.A_stream_cut_anywhere_opens_to_the_same_packets, PacketOpenerTests.A_header_that_is_decrypted_in_place_is_read_once |
| 17 | `S/PacketOpener.cs`, `LengthError`: always 2 | EAM.A_flipped_bit_is_refused_with_one_code, PacketOpenerTests.A_length_out_of_a_decrypted_block_is_refused_like_a_tag, LCT.A_packet_that_was_changed_on_its_way_ends_the_connection_the_same_way_wherever_it_was_changed |
| 18 | `S/KeyDerivation.cs`, `CreateCipher`: the MAC of the direction to the server for both | LCT.The_two_directions_may_differ_in_everything |

Two faults that no test would find today: the comparison of K by `SequenceEqual`, and a copy of K left on the stack. Both are for the reader of the change.
