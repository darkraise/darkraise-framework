# The clauses that no test of the draft proves

Found by the three readers (`evidence/draft-*.md`), and one row or more for each amended rule of `contract.md`; one row a gap. The phase fills **Tests** with `Class.Method`, several with `;`, in its commit; `evidence/work_check.py` holds it to that.
"A system without SHA-1" is one whose policy refuses such signatures, as RHEL 9 does; the tests have it by the seam of `RsaSha1Signatures`, never by a setting of the machine.

| Id | Rule | What has to be shown | Phase | Tests |
|---|---|---|---|---|
| N1 | 15, 16 | Under `aes256-ctr` with `hmac-sha1` a transport that reads single bytes makes the same connection, over new keys too, and one whose buffer has to grow while the first block is open gets its packet | 4 | LegacyConnectionTests.Reads_of_a_single_byte_make_the_same_connection_with_an_open_first_block |
| N2 | 11 | A server that names a group of 1,024 bits, an even modulus or the generator 1 ends the connect with DISCONNECT 3 and the endpoint; no message 32 leaves and nobody is asked | 4 | LegacyConnectionTests.A_group_that_is_not_taken_ends_the_connect_before_anything_is_sent_for_it |
| N3 | 18 | New keys while the two directions differ in kind and hash, with and without strict key exchange, and several packets each way | 4 | LegacyConnectionTests.New_keys_keep_two_directions_that_differ |
| N4 | 17 | A length that was changed to another one that can be: nothing happens until as many bytes have come, and then the end is that of a wrong MAC | 4 | LegacyConnectionTests.A_length_that_was_changed_to_one_that_can_be_ends_like_a_wrong_MAC_once_so_many_bytes_have_come |
| N5 | 13 | How long a power with a full exponent of 3,072 and of 8,192 bits takes is a line in the output of a test, without a bound, so that the native run of CI shows it | 4 | DiffieHellmanGroupTests.How_long_a_power_with_a_full_exponent_takes_is_said |
| N6 | 10, 13 | `RekeyTimeout` runs over both steps of a group exchange: a server that stops between 32 and 33 is a timeout in the phase `Rekeying` | 4 | LegacyConnectionTests.The_time_limit_runs_over_both_steps_of_a_group_exchange |
| N7 | 8 | With known key types, and with certificates that a verifier asked for, no list has more names or bytes than rule 8 allows | 4 | LegacyPolicyTests.No_list_of_the_offer_is_too_long_for_an_old_server |
| N8 | 2 | A Dropbear of today whose KEXINIT comes after 600 ms gets `aes256-ctr` with `hmac-sha2-256` under `Legacy`, and it is said; under `Modern` it gets ChaCha20 | 5 | |
| N9 | 4 | A server with ChaCha20, counter mode and an encrypt-then-MAC MAC, without GCM and strict key exchange, on both kinds of processor: what `LegacyWouldHelp` says, and that the connection under `Legacy` then names nothing old | 5 | |
| N10 | 3 | ChaCha20 agreed on for the direction to the client alone, without strict key exchange: kind `Cipher`, and the two lists are those of that direction | 5 | |
| N11 | 3 | The message of a refusal that `Legacy` would mend names what is needed, `diffie-hellman-group14-sha1`, `ssh-rsa` and `hmac-sha1` for the server of 2013, and nothing that `Modern` holds | 5 | |
| N12 | 3 | The message about a server that no profile reaches says so and names the kind that is missing: the ciphers for one with CBC alone, although its key exchange fails first | 5 | |
| N13 | 3 | Where `Modern` would do, the message adds neither sentence | 5 | |
| N14 | 23 | A host key of 768 bits, under both profiles: an `SshAlgorithmException` of the kind `HostKey` with its size, `LegacyWouldHelp` false, the words about a new key, nobody asked | 5 | |
| N15 | 24 | A key exchange signed with `ssh-rsa` on a system without SHA-1: the message names the system's policy, and nothing is called forged | 5 | |
| N16 | 4, 24 | On such a system `LegacyWouldHelp` is false when the host has `ssh-rsa` alone and true when it has another algorithm that `Legacy` reaches; the system is not asked while anything else says false; and the message of the refusal ends in the sentence about the policy of this system | 5 | |
| N17 | 6 | A later exchange that agrees on an old name which the first had not writes one Warning with that name alone; one with the same names writes none | 5 | |
| N18 | 6 | `UsesLegacy` is false for all that `Modern` holds, and true for an old key exchange, an old host signature, an old MAC in either direction and a short RSA host key, each by itself | 5 | |
| N19 | 21 | Row 2 of the table, a `server-sig-algs` without any RSA name and an empty one: no offer, the attempt says why, `LegacyMightHelp` false, with either profile | 6 | |
| N20 | 21 | The server took the key with `rsa-sha2-512` and refused the signature: no signature with SHA-1, `LegacyMightHelp` false | 6 | |
| N21 | 21 | How many tries an unknown RSA key costs with `Legacy`: one in row 6 and two in rows 3, 4 and 5, so that a key and then a password reach a device that hangs up at the third refusal; three in row 7, where two such keys end the login at a server that hangs up at the sixth, and the exception has all six and `LegacyMightHelp` false | 6 | |
| N22 | 21 | Where the KEXINIT names an `rsa-sha2-` algorithm no `ssh-rsa` is offered (row 4), but for a list that names `ssh-rsa` and no `rsa-sha2-` one (row 3). There, and where the KEXINIT names no RSA algorithm (row 5), it comes after 512 was refused: a server that takes SHA-1 alone is logged in to, and one that takes 512 gets no SHA-1 | 6 | |
| N23 | 21 | Row 6: one try with `Modern`'s user keys and one with `Legacy`'s, and an RSA certificate costs none under either and says why | 6 | |
| N24 | 21 | A server that hangs up after the first refused name of the first key: an `SshAuthenticationException` that is not transient, with `LegacyMightHelp` true | 6 | |
| N25 | 21, 24 | `LegacyMightHelp` is false on a system without SHA-1 | 6 | |
| N26 | 21, 23 | A user's key of 1,024 bits under `Modern`: not tried, and both sizes stand in the reason; the same for a key file and a key of the agent | 6 | |
| N27 | 24 | A key FILE whose only way in is `ssh-rsa`, on a system without SHA-1: nobody is asked for the passphrase | 7 | |
| N28 | 24 | An agent that says no to `ssh-rsa`, and then the file of the same key: the key does not count as declined, no name goes to the server twice, and the attempts tell both | 7 | |
| N29 | 22 | An agent that signs with another algorithm than it was asked for, SHA-1 in place of SHA-2 and the other way round: passed over, no Warning, and the next key has its turn | 7 | |
| N30 | 22 | Two keys in an agent, one unknown to the server and one that signs with `ssh-rsa`: one Warning, with the fingerprint of the second | 7 | |
| N31 | 6, 22 | `LegacyAlgorithms` has `ssh-rsa` when only the login used it, not when it was offered and refused; `UsesLegacy` is true for that and for a short RSA key that logged in with SHA-2, and the latter is one Warning with its fingerprint and size | 7 | |
| N32 | 7a | With the policies that RHEL 8, 9 and 10 and Fedora ship (`evidence/policies.md`; the first says `PubkeyAcceptedKeyTypes`) no Warning is written, the lists keep their order without the old names, and `NotApplied` has the lines | 8 | |
| N33 | 7a | A line of the system that adds such a name with `+` or `^`, or that has nothing else, is one Warning, which advises that one name under a `Host` block of the user's file | 8 | |
| N34 | 7, 21 | `PubkeyAcceptedAlgorithms +ssh-rsa` in the user's file, resolved, with a key file that is read again at the login: it signs with `ssh-rsa` | 8 | |
| N35 | 7 | `ssh -G` makes the same lists for `HostKeyAlgorithms` with `+ssh-rsa`, `^ssh-rsa` and `-ssh-rsa` and for `PubkeyAcceptedAlgorithms +ssh-rsa` | 8 | |
| N36 | 7 | `ssh -G` makes the same lists for `MACs` and `KexAlgorithms` with old names, as far as this module has them | 8 | |
| N37 | 3, 7 | A user's file that names the key exchange and `ssh-rsa` for an old device, as `ssh` needs it, ends in a message that names `hmac-sha1`; with that `MACs` line added it connects | 8 | |
| N38 | 1, 6 | A hop with `Legacy` and a target with `Modern`: the target is offered `Modern` to the byte, and the Warning names the hop | 8 | |
| N39 | 1 | An `SshReconnectingConnection` with `Legacy` comes back with it and warns again; one with `Modern` stops at an `SshAlgorithmException` and never takes the other profile | 8 | |
| N40 | 3, 5, 21 | The README's sample of what to tell the user has a text for a server that needs `Legacy`, for one that no profile reaches and for a login that might | 8 | |
| N41 | 7a | On the way through a hop the lines of the system count for no host of the chain, and the user's lines for theirs alone | 8 | |
| N42 | 28 | Each of the three set-ups of rule 28 starts at the version it is for, ends by itself, and says in words why it did not start; the container's own `ssh`, told to allow what is old, logs in to each | 3 | ServerProgramsTests.A_server_that_takes_a_login_with_SHA1_alone_starts; ServerProgramsTests.A_server_with_nothing_but_a_cipher_in_CBC_mode_starts; ServerProgramsTests.A_server_with_a_host_key_of_1024_bits_starts; ServerProgramsTests.A_server_of_the_users_own_ends_by_itself_and_says_why_it_did_not_start |
| N43 | 26 | The key of the old server, 1,039 or 1,040 bits, goes through a `known_hosts` file: stored at a yes, found at the second connect with nobody asked, and a changed one refused | 9 | |
| N45 | 27 | Each connection of the theory writes its algorithm and its time to the output, so that a time-out names the slow one | 3 | LegacyServerTests.Each_legacy_algorithm_that_a_server_has_works |
| N44 | 1 | A policy that holds an old name which `Modern` is not to have is found by the names written out, and not by `IsLegacy`, which goes by `Modern` itself | 5 | |
| N46 | 3 | The two endings of a refusal that `Legacy` mends without a name to add: a server it reaches by the order of the ciphers, whose message says so, and a host key of 1,024 bits, whose message has both sizes and `RequiredRSASize` | 5 | |
