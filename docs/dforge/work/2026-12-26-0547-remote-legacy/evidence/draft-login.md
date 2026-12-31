# The draft of part 9, read on 2026-12-26: who chooses the profile, the login, the connection (rules 1, 3 to 7a, 20 to 25)

Read, not built, and none of its tests has run. Lines are those of 2d7ec9368 merged onto 1926cbb6e. A = `src/Darkraise/Remote/Ssh/Authentication`, S =
`src/Darkraise/Remote/Ssh`, T = `tests/Darkraise.Core.Tests/Remote`. LL = `LegacyLoginTests`, LC = `LegacyConnectionTests`, OS = `OldServersSampleTests`, RL =
`SshHostResolverLegacyTests`, RA = `SshHostResolverAlgorithmsTests`, SH = `RsaSha1Tests`, AK = `SshAuthenticatorKeyTests`. "OpenSSH x.y, file" is the source of
that release, read for this note. "Suspicion" marks what no line of code or source shows.

## Does not compile, or turns red

1. `src/Darkraise/Remote/README.md:796-820` and `1359-1365` hold conflict markers. Take both paragraphs of the first. Of the table take the row `Warning` of the
   draft and the row `Debug` of today: each side has changed one of the two.
2. `T/Ssh/Configuration/SshConfigurationOpenSshTests.cs:457,479` is red with an `ssh` of 8.5 to 8.7. The test keeps the names that `TryParse` knows, and from
   now on that is `ssh-rsa` too, which those releases have in their defaults (`myproposal.h` of 8.5 and 8.7; gone in 8.8). The rows `-ecdsa*`,
   `^rsa-sha2-512-cert...` and `-*-cert-v01...` then differ. Mend: skip below 8.8. An `ssh` of 8.8 or later stays green.
3. `T/Ssh/Authentication/SigningAgent.cs:48` asks `SignatureAlgorithms.Single()` at flags 0, which throws for an RSA key now that it has three. No test of today
   gets there with an RSA key, but gaps 5, 6 and 7 need it. Mend: at flags 0 an RSA key signs with `RsaSha1`.
4. Nothing else was found in this area. The members that the draft's tests use of the doubles (`FakeMachine`, `ResolverFace`, `TransportRun`,
   `SshServerPeerOptions`, `RecordedOffer`, `ScriptedLogin`) are there with a fitting signature. That is reading, not compiling.

## Faults

No way was found by which SHA-1 or another old algorithm gets in without the application or the user's own file naming it.

1. **Rule 7a is wrong for every RHEL and Fedora. Medium.** `S/SshHostResolverAlgorithms.cs:219-224` warns whenever a line of the system names an old algorithm.
   The policy that these systems ship names some for every host: DEFAULT of RHEL 8, 9, 10 and Fedora has `hmac-sha1`, `hmac-sha2-256` and
   `diffie-hellman-group14-sha256` among the good ones (fedora-crypto-policies, `tests/outputs/DEFAULT-openssh.txt`). So each resolve of each host writes two
   warnings where nothing is wrong, on RHEL 8 a third for `PubkeyAcceptedKeyTypes`. And `:102-107` advises "The same line in the user's own file can": who does
   that allows all of it for every host. RL.The_cryptographic_policy_... pins the two warnings. Mend: `NotApplied` stays as it is; warn only when nothing else
   is left of the line, or when it adds the name with `+` or `^`; and advise the one name under a `Host` block, never the line.
2. **Rule 21 suggests `Legacy` at a hardened new server. Medium.** `A/SshAuthenticatorKeys.cs:200-205` asks only whether `server-sig-algs` names an `rsa-sha2-`
   algorithm. Since OpenSSH 9.6 (`kex.c`, `kex_set_server_sig_algs`) that list is `PubkeyAcceptedAlgorithms`. A server with an Ed25519 host key and
   `PubkeyAcceptedAlgorithms ssh-ed25519` says with it that it takes no RSA key at all. The person is told that weak algorithms might help, says yes, and is
   refused three times more. The row `"ssh-rsa", ""` of LL.An_RSA_key_is_offered_by_what_the_server_shows_of_its_age (`:36`) pins the wrong answer for an empty
   list. Mend: a list that is there and names no RSA algorithm, `ssh-rsa` included, makes no offer ("The server names no algorithm ...", `:86`) and gives false.
   OpenSSH 7.4 is not hit: its list names `ssh-rsa`.
3. **Rules 6 and 22: no API says that the login used SHA-1. Medium.** `S/SshConnectionInfo.cs:29,88-89` leaves it out, `SshAuthenticationAttempt` has no
   algorithm, and only a log line has it. An OpenSSH 5.7 to 7.1 is reached with modern algorithms and takes RSA keys with `ssh-rsa` alone: the list is empty
   there and a user interface shows nothing. The README (`:1180`) says that what is in use stands in the list. Mend: the algorithm on
   `SshAuthenticationAttempt`, or its name in `LegacyAlgorithms`. The short RSA host key is left out too.
4. **Rule 21: SHA-1 after the server took the key with SHA-2. Medium.** `A/SshAuthenticatorKeys.cs:108-147` goes on to the next algorithm also when the query
   was answered with PK_OK and only the signature was refused (a locked account, a bad agent). The answer has shown that the server knows `rsa-sha2-512`, yet
   under `Legacy` two more signatures are made, the last with SHA-1, and under `Modern` `:143` still notes a server that "might want SHA-1". Mend: after a PK_OK
   for SHA-2 no `ssh-rsa` and no note.
5. **Rule 21 spends too many tries. Medium.** Refusals for one RSA key that the server does not know:

   | Server | `Legacy` | `Modern` | OpenSSH's own client, at most |
   |---|---|---|---|
   | KEXINIT with `rsa-sha2-`, list without (OpenSSH 7.4) | 3 | 2 | 1 |
   | list with `rsa-sha2-` | 1 | 1 | 1 |
   | no RSA name in the KEXINIT, no list | 3 | 2 | 1 |
   | `ssh-rsa` alone in the KEXINIT, no list (before 7.2, old devices) | 1 | 2 | 1 |

   An RSA certificate adds one. sshd counts each and hangs up AT the sixth (`auth2.c`, `failures >= max_authtries`), a device that allows three at the third. So
   two unknown RSA keys in the agent end a `Legacy` login at OpenSSH 7.4 before the password is asked for. Sure refusals are: `ssh-rsa` in row 1, whose KEXINIT
   shows that the software has SHA-2 (`A/SshAuthenticatorKeys.cs:181-186`); both tries of `Modern` in row 4, where one is enough to set `LegacyMightHelp`; and
   an RSA certificate in row 4 (`:173-176`), because the names for it came after 7.2. Mend: leave these out. The client's column is `sshconnect2.c`,
   `key_sig_algorithm`.
6. **Rule 24: on RHEL 9 the person is sent to a profile that cannot work. Medium.** `LegacyWouldHelp` and `LegacyMightHelp` do not ask whether this system makes
   SHA-1 signatures. The person agrees to weak algorithms and then reads "could not be checked. The cryptographic policy of this system refuses ..."
   (`S/Transport/SshTransportExchange.cs:131-134`), without what to do. With a key file the passphrase is asked for first
   (`A/SshAuthenticatorKeyFiles.cs:170-188`), for a signature that nobody can make. Mend: ask `RsaSha1Signatures` whether the system signs before the two
   properties say true for `ssh-rsa`, and before the file is opened.
7. **Rule 24 and part 8's rule 37: an agent that cannot do SHA-1 counts as a user who said no. Low to medium.** OpenSSH's agent answers FAILURE when signing
   fails (`ssh-agent.c`, `process_sign_request2`), and `A/SshAuthenticatorAgent.cs:277` takes each FAILURE for the user's no: `NotSigned`, "The SSH agent
   refused the request." The names that the server refused before are not remembered, because only a recorded refusal is (`A/SshAuthenticatorWalk.cs:135-137`).
   So the file of the same key offers all of them again and asks for its passphrase. That the agent of RHEL 9 answers so is a suspicion. Mend: for `ssh-rsa` do
   not mark the key as declined, and remember the refused algorithms.
8. **A server that hangs up without a word in the middle of a key. Low to medium.** Refusals are recorded behind the loop only
   (`A/SshAuthenticatorKeys.cs:149`), so `A/SshAuthenticatorWalk.cs:163-166` finds none after the first or second name of the first key. The login ends as a
   transient `RemoteConnectionException`: a program tries again, which counts against the account, and `LegacyMightHelp` is lost. The draft's own comment says
   that some hang up at the third (`:178-179`). LL.A_server_that_hangs_up_... has only an end that is not transient. Mend: let `SendAsync` note that something
   was refused. Which devices do so is a suspicion.
9. **Rules 21 and 23: a user's RSA key of 1,024 to 2,047 bits gets no hint. Low to medium.** `Legacy` would take it. `Modern` passes it over with "The algorithm
   policy does not allow the key SHA256:..." (`A/SshAuthenticatorKeys.cs:83-88`), without its size, and `LegacyMightHelp` is false: the rule says so. Mend: name
   both sizes, as for a host's key.
10. **Rule 23: a host key of 512 or 768 bits. Low.** The person agrees to `Legacy` and then reads "The server's host key was refused. An ssh-rsa key has an odd
    modulus of at least 1024 bits." (`S/Keys/SshPublicKeyRsa.cs:47-56`, `SshTransportExchange.cs:167-174`). It is no `SshAlgorithmException` and does not say
    that the device needs a new key.
11. **No message says what to do. Low to medium.** `S/Transport/KexNegotiation.cs:24` names two lists and `A/SshAuthenticatorWalk.cs:221-239` counts refusals;
    neither has a word of an old server. "What to tell the user" (`README.md:1304`) shows `failure.Message` for both, and has no arm for
    `SshAlgorithmException`. For a device with CBC alone the first kind that fails is named (key exchange), and not the cipher that no profile has. Mend: two
    arms in the sample, with a third text for "no profile reaches it".
12. **Rule 6: a rekey that agrees on something weaker is not told. Low.** `Info` and the warning come from the first exchange, and
    `S/Transport/TransportLog.cs:112` writes "has new keys" at Debug, without names. Only the server itself can bring that about. Mend: the warning once more
    when the list of the new agreement differs.
13. **Rule 6: a jump host's old algorithms reach the log alone. Low.** `S/SshJumpRoute.cs:81-85` keeps the connection to itself, so nobody can read its `Info`.
    To be said in the README.
14. **The advice is wider than the need. Low.** After `LegacyMightHelp` only `ssh-rsa` in `UserKeys` is missing, and the documentation names the whole profile.
    The sample (`README.md:1168`) sets `Legacy` over whatever the user's file has narrowed. Mend: `Modern with { UserKeys = ... }` in the first text, a sentence
    on the second.
15. **Low.** `HostKeyContext` does not say that the host signed with SHA-1, so whoever is asked about the key does not see it; the warning comes after the
    answer. One attempt stands for up to three refusals, so "refused 1 of 1 attempts" does not explain why the server hung up.

Looked at and found right:

- Flags 0 is `ssh-rsa` for the agents of OpenSSH (`ssh-agent.c`, `agent_decode_alg`), GnuPG (`command-ssh.c`, SHA-1 as the default) and PuTTY (`crypto/rsa.c`;
  `pageant.c` refuses only flags it does not know). An agent that answers with another name than was asked for is caught
  (`S/Agent/SshAgentMessages.cs:150-177`).
- The server's names come from the first KEXINIT, which the exchange hash covers, and a stripped EXT_INFO brings no SHA-1 forward where the KEXINIT names
  `rsa-sha2-`.
- Certificates: `ssh-rsa` has no certificate name, is not among the eight of `ForCertificates`, and is dropped from `CASignatureAlgorithms`.
- A reconnecting connection copies its options, keeps the profile, and stops at an `SshAlgorithmException`, which is not transient.
- `+`, `-`, `^`, patterns, `Match`, `Match final` and `Include` keep whose file it is. `ssh` differs in one point on purpose: its `*` includes `ssh-rsa` (seen
  with `ssh -G` of 10.6).

## Rules and their tests

- 1, no other way to the profile: LC.An_old_server_is_refused_until_the_application_asks_for_the_old_algorithms,
  LC.What_the_default_policy_offers_is_what_it_was
- 3, nothing in common, before the verifier: LC.An_old_server_is_refused_... (key exchange), LC.The_default_policy_refuses_a_server_of_2022_... (cipher, MAC,
  code 3)
- 3, a short host key: LC.A_short_RSA_key_is_refused_before_anybody_is_asked_about_it
- 3, a rekey with nothing in common: LC.A_later_exchange_with_nothing_in_common_ends_the_connection
- 4, false where `Legacy` does not reach or `Modern` would: LC.A_server_that_the_old_algorithms_do_not_reach_either_...,
  LC.A_key_that_is_too_short_for_a_stricter_policy_alone_..., `LegacyPolicyTests.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy`
- 5, a person decides, the jump host is another host: OS, all four tests
- 5, a host seen under `Modern` before: `none`, words of the README only
- 6, the list: LC.Each_old_algorithm_carries_a_connection_that_names_it, LC.The_two_directions_may_differ_in_everything
- 6, the warning and its place: LC.A_server_of_2013_is_reached_..., LC.A_short_RSA_key_that_signs_with_SHA_512_...; nothing where all is modern:
  LC.A_server_that_has_both_...
- 7, a name in the user's file: RL.A_line_that_names_one_is_applied_with_one_warning, RA.Each_list_works_on_the_one_of_the_module
- 7, a pattern stands for none: RL.Without_one_the_host_is_offered_what_modern_offers_to_the_byte
- 7, the size: RL.The_least_RSA_key_goes_below_the_modules_own_for_the_user_alone, RL.An_RSA_key_that_no_profile_takes_...
- 7, authorities: RL.An_authority_is_not_allowed_SHA1_by_name_either; its host alone: RL.The_exception_holds_for_its_host_and_for_what_it_names
- 7, nothing more is read into the file: RL.An_old_server_that_needs_more_than_the_lines_name_is_refused
- 7a, the system allows nothing: RL.A_line_of_the_system_allows_nothing_and_says_who_can, RL.A_block_of_the_system_..., RA.A_list_of_the_system_goes_without_...
- 7a, whose file it is: RL.An_included_file_allows_what_the_one_that_includes_it_may, RL.The_application_says_which_of_its_files_is_the_users
- 7a, the warning at a policy of the distribution: RL.The_cryptographic_policy_...; `proves nothing` of use, it pins fault 1
- 20, format and hash: SH.A_key_signs_the_hash_of_SHA1_under_the_name_ssh_rsa, SH.A_signature_under_a_key_of_an_odd_size_...
- 20, the algorithm decides: SH.The_algorithm_that_is_asked_about_decides
- 20, no certificate: LL.No_certificate_is_shown_with_SHA1, SH.A_certificate_that_its_authority_signed_with_SHA1_loads_unverified
- 21, the order: LL.An_RSA_key_is_offered_by_what_the_server_shows_of_its_age, AK.An_rsa_key_is_offered_as_the_policy_and_the_server_allow
- 21, `LegacyMightHelp`: the same test, LL.Only_a_refused_RSA_key_makes_a_server_look_old, LL.An_RSA_key_that_was_taken_in_the_end_...,
  LL.A_server_that_hangs_up_...
- 21, against a count of tries: `none`; the scripted server never hangs up by itself
- 21, the names of the first KEXINIT: LC.The_host_key_names_of_the_first_KEXINIT_stay_with_the_connection
- 22, warned as the request leaves: LL.A_key_signs_with_SHA1_and_the_log_warns_..., LL.A_refused_signature_was_warned_of_...,
  LC.A_login_that_is_signed_with_SHA_1_...
- 22, an agent: LL.An_agent_signs_with_SHA1_when_no_flag_asks_for_more; a real one:
  `SshAgentOpenSshTests.Keys_that_ssh_add_gave_to_ssh_agent_are_listed_and_sign`
- 23, 1,024 bits: SH.A_key_below_1024_bits_is_none, LL.A_key_of_1024_bits_logs_in_unless_the_policy_is_stricter
- 24, the exception: SH.A_system_that_refuses_SHA1_is_named_..., SH.The_refusal_of_a_system_leaves_a_public_key_...,
  SH.The_system_is_not_asked_while_nothing_fails
- 24, a login goes on: LL.A_key_is_passed_over_on_a_system_that_lets_nobody_sign_with_SHA1, with a key in memory only
- 24, the key exchange: `none`; nothing reaches the `catch` of `SshTransportExchange.cs:131`
- 25, no `SHA1` or `HMACSHA1` type: `none`; the build has CA5350 as an error, and gate 19's reviewer

## Gaps

What has to be shown:

1. (7a) with the shipped policies of RHEL 8, 9, 10 and Fedora no warning is written and the lists keep their order. Unit.
2. (21) a list without any RSA name: no offer, `LegacyMightHelp` false, with both profiles. Unit.
3. (21) a PK_OK for `rsa-sha2-512` and a refused signature: no SHA-1 signature, `LegacyMightHelp` false. Unit.
4. (21) two unknown RSA keys and a password against a server that hangs up at the sixth refusal, and one key against one that does so at the third: the password
   gets its turn. Peer.
5. (24) an agent that says no at flags 0, and then the file of the same key: what is offered, what is asked, what the attempts say. Unit.
6. (21, 22) two keys in an agent, one unknown and one that signs with `ssh-rsa`: one warning, with the right fingerprint. Unit.
7. (22) an agent that signs with SHA-1 when it was asked for SHA-2: passed over, no warning, and the next key is tried. Unit.
8. (24) a KEY FILE on a system that refuses SHA-1: nobody is asked for the passphrase. Unit.
9. (24) a key exchange on such a system: the message names the policy, and it is not called a forged signature. Unit.
10. (24) `LegacyWouldHelp` and `LegacyMightHelp` on such a system. Unit.
11. (21) a connection that is cut after the first refused name of the first key, with a transient end: an `SshAuthenticationException` with `LegacyMightHelp`.
    Unit.
12. (3, 23) a host key of 768 bits under `Legacy`: which exception, and that it says the device needs a new key. Peer.
13. (21, 23) a user's key of 1,024 bits under `Modern`: the message has both sizes. Unit.
14. (6) after a rekey that agrees on an old algorithm where the first exchange had none: a warning. Peer.
15. (1, 5) a hop with `Legacy` and a target with `Modern`: the target offers `Modern` to the byte, and the hop's warning names the hop. Peer.
16. (1) a reconnecting connection with `Legacy`: the second connect has the profile, warns again, and one that ends in an `SshAlgorithmException` is the last.
    Peer.
17. (7, 21) `PubkeyAcceptedAlgorithms +ssh-rsa` in the user's file, resolved, with a key file that is read again at the login: signs with `ssh-rsa`. Peer.
18. (7) `ssh -G` makes the same lists for `HostKeyAlgorithms +ssh-rsa`, `^ssh-rsa`, `-ssh-rsa` and `PubkeyAcceptedAlgorithms +ssh-rsa`. Tool.
19. (7) `MACs` and `KexAlgorithms` with old names against the lists of `ssh -G`. Tool.
20. (3, 22) which of the two properties a user interface needs to show that a login used SHA-1, once fault 3 is settled. Peer, and the old server in CI.
21. (21) an RSA certificate at a server whose KEXINIT names `ssh-rsa` alone: no try is spent on it, and the attempt says why. Unit.
22. (5) the sample with a policy that the user's file has narrowed: what is left of it after a yes. Unit.

## Worth planting

- 1: `Copy` or the constructor of `S/SshConnectionOptions.cs` starts with `Legacy`: LC.What_the_default_policy_offers_is_what_it_was
- 3: the size of the host key (`Prove` in `S/Transport/SshTransportExchange.cs`) is checked behind the verifier's answer:
  LC.A_short_RSA_key_is_refused_before_anybody_is_asked_about_it
- 4: `NeedsLegacy` in `S/Transport/KexNegotiation.cs` without its second half: `LegacyPolicyTests.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy`
- 4: `legacyWouldHelp: true` in `Prove`: LC.A_key_that_is_too_short_for_a_stricter_policy_alone_does_not_ask_for_the_old_algorithms
- 5: the sample without `refused.Endpoint == host`: OS.An_old_jump_host_is_nothing_to_ask_about_the_target
- 6: `UsesOldAlgorithms` in `S/Transport/TransportLog.cs` without the short key: LC.A_short_RSA_key_that_signs_with_SHA_512_is_a_warning_and_no_old_algorithm
- 6: `LegacyAlgorithms` in `S/Transport/KexAgreement.cs` looks at one direction only: LC.The_two_directions_may_differ_in_everything
- 7: the old names left in `all` in `ReadSignatures` of `S/SshHostResolverAlgorithms.cs`: RL.Without_one_the_host_is_offered_what_modern_offers_to_the_byte
- 7: `TryParseAuthority` without `ForCertificates`: RL.An_authority_is_not_allowed_SHA1_by_name_either
- 7a: `ReadList` without `IsFromUserFile`: RL.A_line_of_the_system_allows_nothing_and_says_who_can
- 7a: `ReadRsaKeySize` without it: RL.The_least_RSA_key_goes_below_the_modules_own_for_the_user_alone
- 7a: an included file counts as the user's when it lies in the home directory: RL.An_included_file_allows_what_the_one_that_includes_it_may
- 20: `Verify` in `S/Keys/SshPublicKey.cs` takes the algorithm from the name in the signature: SH.The_algorithm_that_is_asked_about_decides
- 20: `RsaSha1` in the table of certificates in `S/Keys/SshSignatureAlgorithms.cs`: LL.No_certificate_is_shown_with_SHA1 and
  SH.A_certificate_that_its_authority_...
- 21: `AlgorithmsFor` in `A/SshAuthenticatorKeys.cs` puts `ssh-rsa` first, or offers it beside a list with `rsa-sha2-`:
  LL.An_RSA_key_is_offered_by_what_the_server_shows_...
- 21: `AllowedFor` without the size: LL.A_key_of_1024_bits_logs_in_unless_the_policy_is_stricter
- 21: `MayWantSha1` without the clause of the KEXINIT: LL.An_RSA_key_is_offered_by_what_the_server_shows_of_its_age
- 21: `OnKexInit` in `S/Transport/SshTransportReceiver.cs` takes the names of each KEXINIT: LC.The_host_key_names_of_the_first_KEXINIT_stay_with_the_connection
- 22: the warning behind the server's answer: LL.A_key_signs_with_SHA1_and_the_log_warns_of_it_as_the_request_leaves
- 24: `RsaSha1Signatures` without the question to the system: SH.A_system_that_refuses_SHA1_is_named_and_one_that_signs_keeps_its_exception
- 24: `SignWith` without its `catch`: LL.A_key_is_passed_over_on_a_system_that_lets_nobody_sign_with_SHA1
- 24: `IsSigned` in `SshTransportExchange.cs` without its `catch`: nothing turns red today (gap 9)
