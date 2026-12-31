Paths are below D:/Repositories/Personal/darkraise-framework-remote. W = docs/dforge/work/2026-12-25-2315-remote-certificates. T = tests/Darkraise.Core.Tests/Remote.

F1 [Medium] T/Ssh/Forwarding/ForwardPortTests.cs:10: the test that push 3 showed red was moved into a collection that runs alone, on a cause that was never reproduced, while four tests bind a just-freed port the same way and still run beside all others; if the cause is what the Log names (another test's starting program holds the socket, or is given the port), the same red returns through one of the four; if not, nothing is mended. evidence: `[CollectionDefinition(nameof(ForwardPortTests), DisableParallelization = true)]`; the same statement with no collection at ForwardSetTests.cs:69 `using Socket thief = ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port));`, LocalForwardTests.cs:325, SshForwardTests.cs:170 and :211.
  Note of the session: push 4, with the move, is green everywhere. The four stand in tests of part 6.
F2 [Low] T/Behaviour/SshKeyFileTests.cs:61: nothing asserts that the "old" files are version 2 or that the two extra files use Argon2i and Argon2d; only counts of files and of encrypted files; row P3 stays green if puttygen ignores `--ppk-param` together with `--reencrypt`. evidence: `Assert.Equal((5 * 4) + 2, files.Count);`
F3 [Low] T/Behaviour/SshHostCertificateTests.cs:176: row H7 of flows.md says a `@revoked` authority "refuses without a question", but under a policy that also takes bare keys the person is asked with `Missing` and a yes goes through. The row promises more than the test; contract rules 20, 26, 29 say what the test does. evidence: `Assert.Equal(HostCertificateProblem.Missing, question.CertificateProblem);`
F4 [Low] T/Behaviour/SshUserCertificateTests.cs:66: the server test named for row A4 (host-bound login) cannot tell a host-bound request from a plain one. evidence: `Assert.Equal(accepted, Assert.Single(connection.Info.AuthenticationAttempts));`
F5 [Low] W/flows.md:85: "What a server cannot do" leaves out what the images lack: H1 covers three of five host key types, P3 and K4 have no Dropbear row. evidence: T/Behaviour/SshHostCertificateTests.cs:36, SshKeyFileTests.cs:27.
F6 [Low] W/evidence/controls.md:6: the six tests of T/Behaviour/ServerProgramsTests.cs have no line there, three of them hold no refusal.
F7 [Low] T/Behaviour/AuthorizedLines.cs:10: the helper's own rule ("each line names a key that no other test logs in with") is broken by tests that authorize fixed keys; after one timeout one red becomes several. evidence: SshUserCertificateTests.cs:335 and :38/:41; SshSecurityKeyTests.cs:32.
F8 [Low, named by two reviewers] T/Ssh/Authentication/SshAuthenticatorCertificateFileTests.cs:353: commit bf025c79d made The_certificate_in_a_PuTTY_file_is_offered_first ask less: the server now refuses everything, so no test shows that the bare key of a PuTTY file that stores a certificate signs and logs in once its certificates are refused; the Log does not say so. evidence: `git show bf025c79d -- <the file>` removes `message => message.Algorithm == Ed25519Certificate ? Refuse(message) : Take(message)` and `Assert.Equal([$"{Ed25519Certificate}?", $"{Ed25519Certificate}?", "ssh-ed25519?", "ssh-ed25519!"], _application.Asked);`
  Note of the session: the owner's rule for this run is that no test is loosened.
F9 [Low] src/Darkraise/Remote/Ssh/Authentication/SshAuthenticatorKeyFiles.cs:236: a -cert.pub over a security key beside a key file that shows no public half is dropped without the Debug line that rule 42 asks for. evidence: `: key is not null && !beside.Key.Equals(key) ? "It is over another key."`
F10 [Low] src/Darkraise/Remote/Ssh/SshHostResolverKeyFiles.cs:260: ParseCertificate's line loop (and the older one at :236) has no CancellationToken check and no fuzz target reaches it; linear in MaxKeyFileLength (1 MiB); gate 7's clauses "in its line loops" and "the registered fuzz target that reaches it" (docs/dforge/gates.md) cannot be named for it.
F11 [Low] src/Darkraise/Remote/README.md:1110: says `AuthoritySignatures` "is `HostKeys` as well"; with an empty list of keys the code allows an authority all eight algorithms. evidence: src/Darkraise/Remote/Ssh/Transport/SshAlgorithms.cs:216-219.
F12 [Low] T/Ssh/SshHostResolverCertificateTests.cs, A_login_uses_a_certificate_as_far_as_the_lines_allow: the row with certificates alone expects what the row without a line expects, so it stays green when the line is ignored; gap N57 rests in that direction on a unit row. evidence: `[InlineData("PubkeyAcceptedAlgorithms *-cert-v01@openssh.com", "beside Accepted")]` and `[InlineData("", "beside Accepted")]`
F13 [Low] T/Ssh/SshCertificateLogTests.cs: row G2 says "every log line it lists is written"; the class holds only the lines of rule 42, not those of the earlier parts.
F14 [Low] W/flows.md:38: row H9's clause "a host without one cannot be agreed with" is proved by C3's test, not by one that H9 names.
F15 [Low] W/flows.md:31: row H2 says "bare and with a certificate"; its named peer test has the bare key only, the certificate stands in H1's theory.
F16 [Low] src/Darkraise/Remote/Ssh/Transport/SshTransportReceiver.cs:348: a host whose bare key was accepted and that shows a certificate over the same key at a later exchange is said to have shown "another host certificate", though it had shown none.
F17 [Low] src/Darkraise/Remote/Ssh/KnownHosts/KnownHostsVerifier.cs:189: a Debug log line was added so that the tests of N18 have something to wait for, and the run wrote it into rule 42 of the contract, which D1 says binds the build.
F18 [Low] T/Ssh/Keys/PuttyKeyFileTests.cs:371: the row "a line of 68 characters" passes without the limit of 64, because the buffer has room for 48 bytes; :465 holds the clause.
F19 [Low] T/Ssh/Keys/PuttyKeyFileTests.cs:259: A_stored_certificate_is_read_once pins the mend for Parse of a file that is not encrypted; LoadAsync of an encrypted file verifies the stored certificate once more for each passphrase. The plan's table asks that it is not "read and verified twice". evidence: src/Darkraise/Remote/Ssh/Keys/SshPrivateKey.cs:356 and :383 both reach Parsers/PuttyKeyFile.cs:85.
F20 [Low] tests/Darkraise.Tests/Imaging/Fuzzing/FuzzReplayTests.cs:42 (unchanged since the base): the replay skips an empty store; no test holds that no Remote store is empty. None is empty today, and push 4's run skipped none.

# The judge's rulings (judge-opus) and what became of each

F1 confirmed Medium, fixed in 278284b99 and 3e5dcbd0d; the judge read both: gone, nothing asks less.
F8 confirmed Low, fixed in 278284b99 for the owner's rule; the judge: gone, it asks more than the old one.
Confirmed Low, listed and not fixed: F2, F3, F4, F5, F6, F7, F9, F10, F11, F12, F13, F14, F16, F17, F19.
Refuted: F15 (row H2 also names the server test A_host_proves_itself_with_a_security_key, which connects bare and with a certificate, for both kinds).
Beyond the asks: F18 (the plan asked for another test that fails without the limit, and it is there), F20 (the skip of an empty store is older; no Remote store was skipped).
F11 is the one Low that a reader of the README meets: with `HostKeys = []` the authorities are not narrowed.
F13: a departure without an `Owner choice` line: the log lines of earlier parts are not held to the README's list.

# What the reviewers confirmed

A1: every row and gap is proved by its tests but for the Lows above (H7, H9, P3, A4, G2, N57 in part by the row's own test). Ten clauses T1 to T10 seen red, T11 for the fix.
A4: each refusal at a server has its twin and its reason; the reviewer's table is in evidence/controls.md's order, no refusal lacks both.
A7: the targets reach the new code; no Remote store is empty (22 to 96 inputs each).
A8: every fault of the plan's table and every line of trial.md is mended, most in 9c692109b; the one left is the guard JxlDecodeTargetTests.Worst_seed_runs_within_the_bound (Timing), not of this work, which before_push.sh and the push run leave out.
Gates 7, 8, 19: green by the review, but for F10 (gate 7: two line loops in SshHostResolverKeyFiles without a token check and without a fuzz target) and F11 (gate 8).
Not checked by them: whether a slow runner always reaches the 10 s certificate of New_keys_come_after_the_time_of_the_certificate_has_run_out in time.

# Measured (push 4, 1cb8447b0, run 51863335903)

8.2 minutes; remote 203/203 JIT and native, 0 skipped; core-tests 12,230 (12,172 passed, 58 skipped), native 5,472 + 6,758; 13,361 uids and 12,230 outcomes agree; test-remote 37,742 (4 skipped, none of a Remote target).
At 1.6 times its time every job stays in its limit; closest: publish of framework-aot (others) 7.7 of 8, test-remote 12.2 of 15.
Fuzz: fuzz-certificate.json, fuzz-putty.json, fuzz-private.json beside this file: 0 findings each.
Local gates: scripts 2, 3 and 12 pass (2 s); tables pass; local check 5,440 passed, 0 failed, 110 skipped, 39 s; planted faults 57 of 57 in 56 s (on 0872ffcc8; only tests changed since); start gate fails, also at the base (start.txt, start-base.txt).
