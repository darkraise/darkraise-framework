# The findings of the five reviewers of part 9, at 6844955cc

`R` is `src/Darkraise/Remote`, `T` is `tests/Darkraise.Core.Tests/Remote`. A the wire, B agreement and refusal, C login and keys, D who chooses it and documents, E servers, CI and tools.

- A-F1 Low, `contract.md:134`: rule 13 accepts "one to three seconds an exchange"; a native power of 8,192 bits takes 2,428 ms (plan's Log) and an exchange raises twice, about 4.9 s. The README's "computes for seconds too" is right.
- A-F2 Low, `tests/Darkraise.Tests/Imaging/Fuzzing/RemoteFuzzTargetTests.cs:94`: counts that some seed gets through (`whole > 0`) over all 82 seeds; the seeds of second bytes 254 and 255 could all be refused unnoticed (row P6).
- A-F3 Low, `T/Peers/OpenSshClientTests.cs:51,537`: row K1 says each fixed group works "twice in one connection" with OpenSSH's client too; the test asks for one exchange.
- B-F1 Medium, `R/Ssh/SshConnectionInfo.cs:32`, `TransportLog.cs:46`: `UsesLegacy` and the Warning leave out a certificate authority's RSA key of 1,024 to 2,047 bits, which `Legacy` alone lets count (`HostKeyContext.cs:139`; `Modern` answers AlgorithmNotAllowed). README:1191 and the member's doc ("Whether something in use is there by Legacy alone") promise it.
- B-F2 Medium, `R/Ssh/Transport/KexNegotiation.cs:159`: `Judge` never sees the client's own lists, so the ending "It needs what only SshAlgorithms.Legacy allows: ..." names names the policy already has. (a) `Ciphers aes256-gcm@openssh.com` and all old names in the file, a server with CTR alone: the missing cipher is one of `Modern`, the message names three old names that are there. (b) a server with ChaCha20, CTR and an ETM MAC, no strict: after adding the old kex the same name is asked for again.
- B-F3 Low, `KexNegotiation.cs:187`: no test fails without `|| agreement.CipherToClient == ChaCha20Poly1305`; the ending "no cipher that is safe without strict key exchange" has no test.
- B-F4 Low, `SshTransportExchange.cs:97`: N15 and C12 are shown for the helper `IsSigned`, not for a key exchange; a direct `key.Verify` there would leave all green.
- B-F5 Low, `SshAlgorithmException.cs:68`, README:1160 and 1324 (also D-F3): `LegacyWouldHelp`'s documentation is not true for a host key of 1,024 to 2,047 bits, where it is true although `Modern` has every kind in common.
- B-F6 Low, `KexNegotiation.cs:187`: in a later exchange a strict server with ChaCha20 alone is judged as not strict, and the ending says that no profile reaches it.
- B-F7 Low, `KexNegotiation.cs:126`: for a short key an RSA certificate name counts as a way without SHA-1, though `Legacy` would agree on `ssh-rsa` first.
- C-F1 Medium, `R/Ssh/Authentication/SshAuthenticatorKeys.cs:148` (also D-F2): a short RSA key of the user's that signs with `ssh-rsa` gets the SHA-1 Warning without its size, while README:1194 and 1415, `SshConnectionInfo.cs:91` and D7 promise the size in a Warning. The contract's rule 22 (line 187) asks for the size with SHA-2 only; the Log of phase 7 says "one Warning, that of SHA-1".
- C-F2 Medium, `SshAuthenticatorKeys.cs:28`: on a system without SHA-1 a loaded `SshPrivateKey` is still offered with `ssh-rsa`, a try for a signature that can never be made; rule 24 "What cannot work is not asked for", rule 21 "no try is spent that is sure to be refused". The test `A_key_is_passed_over_on_a_system_that_lets_nobody_sign_with_SHA1` pins it and the Log of phase 7 reads rule 24 so.
- C-F3 Low, `SshAuthenticatorKeyFiles.cs:101`: there an encrypted PEM RSA file without `.pub` still asks for its passphrase in vain.
- C-F4 Low, `SshAuthenticatorKeys.cs:103`: there a key file refused with 512 and 256 ends as `NotTried`; a row of `LegacyLoginTests:518` pins it.
- C-F5 Low, `SshAuthenticatorKeys.cs:174`: a yes to SHA-2 for key B clears the hint for B alone; `LegacyMightHelp` stays true for refused key A although the server has shown that it takes SHA-2.
- C-F6 Low, `T/Ssh/Authentication/LegacyLoginTests.cs:763`: the first test of row L10, "with Legacy it logs in", is refused by the server; another test shows the words.
- C-F7 Low, `R/Ssh/Keys/RsaSha1Signatures.cs:22`: that the system is asked once a process, and that a refusing system gives false, has no test.
- D-F1 Low, README:1240: says that `ssh` has three of the exchanges and two MACs by default; OpenSSH 10.6 has four, and also `hmac-sha2-512` and `hmac-sha1-etm`.
- D-F4 Low, README:813 and 1241, `SshHostResolver.cs:32`: a missing name is said to end in an `SshAlgorithmException` that has it; a missing `PubkeyAcceptedAlgorithms +ssh-rsa` ends in an `SshAuthenticationException` that names neither.
- D-F5 Low, README:1200: "`with { UserKeys = Legacy.UserKeys }` allows that and nothing else" is untrue where `UserKeys` was narrowed.
- D-F6 Low, `T/Ssh/Configuration/SshConfigurationOpenSshTests.cs:568`: N35 and S8 say "the same lists" as `ssh -G`; signature lists are compared sorted.
- E-F1 Low, `tools/remote/images/dropbear/Dockerfile`: the comment on the compiler that contract.md:247 and phase 3 ask for was not written, and the Log does not say so.
- E-F2 Low, `T/Behaviour/LegacyServerTests.cs:100`: the server test of C3 compares kex and host key algorithm with `Modern`'s, not ciphers and MACs.
- E-F3 Low, `tools/tests/test_workflows.py:2038`: the case "in no part" had one test missing (`files("b")`); now an unknown test stands in its place (`files("d")`), so it asks something else.

# The judge on the mends, 45119279d

B-F1, B-F2 (both of its scenarios), C-F1, C-F2 and E-F3: gone. No clause is weaker, no test asks less; the anchors of the 61 planted faults and the ten clauses still stand once each. Built nothing. One new finding:

- G-F1 Low, `R/Ssh/Transport/KexNegotiation.cs:177`: the ending about the order of the ciphers is given to a policy without a counter-mode cipher too (`Ciphers aes256-gcm@openssh.com,chacha20-poly1305@openssh.com`, a server with ChaCha20 and CTR and no strict key exchange); there a line without ChaCha20 leaves nothing in common. The next refusal shows it in its lists and nothing weak is advised. For a server that needs nothing old it was so before the mend.

# Mended after the report, d49b4b051

G-F1, B-F5, D-F1, D-F4 and D-F5: gone, by the owner's word. No reviewer has read these mends. G-F1 and D-F5 have tests that were red before them; the others are text. G-F1 went further than it was found: the same advice was untrue wherever a policy without ChaCha20 has nothing in common with the server, of whatever kind, and is held back there too. The other 15 Lows stand as listed: A-F1 to A-F3, B-F3, B-F4, B-F6, B-F7, C-F3 to C-F7, D-F6, E-F1, E-F2.
