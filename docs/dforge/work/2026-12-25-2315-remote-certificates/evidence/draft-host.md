# The draft, read on 2026-12-25: known_hosts, transport and the scripted server (rules 19 to 29)

Read, not built. S = `src/Darkraise/Remote/Ssh`, T = `tests/Darkraise.Core.Tests/Remote`, D = `tests/Darkraise.Remote.Testing`. Lines are those of 189f0d76d.
KHC = `T/Ssh/KnownHosts/KnownHostsCertificateTests.cs`, STC = `T/Ssh/Transport/SshTransportCertificateTests.cs`, SPC = `T/Peers/SshServerPeerCertificateTests.cs`.
Nothing that does not compile was found, and no way by which a host is accepted that should be refused. The changes 8, 9 and 10 of `api-changes.md` are in the
draft already, and the sentence of its change 11 about equality too.

## To mend

- **High, in the double:** `D/SshServerPeerExchange.cs:326,341-345` put `publickey-hostbound@openssh.com` in the place of `agent-forward`, so
  `AnnouncesAgentForward` (`D/SshServerPeerOptions.cs:48`) does nothing. Red with it: `T/Peers/SshServerPeerTests.cs:254` (both rows),
  `T/Ssh/SshAgentForwardingTests.cs:41` and `T/Ssh/Transport/SshTransportMessageTests.cs:43` (the row `true` of each). Write all three extensions, with rows in SPC:157.
- Low: `S/Transport/SshTransportReceiver.cs:347-350`: the same key without its certificate at a later exchange is called "another host key". STC:511 pins that text.
- Low: `S/Transport/TransportLog.cs:123`: the key id is escaped and not cut; the other lists of that file are cut at 1,024.
- Low: `S/KnownHosts/KnownHostsFileFinding.cs:112`: a `@revoked` line whose certificate cannot be read is dropped without a log line. KHC:255 pins the silence.
- Low: `HostKeyContext.CanonicalHost` and `KnownHostsFileName.TextOf` write some rare IPv6 forms in two ways off Windows.

## Clauses without a test, or with one that proves too little

- Rule 21: a malformed certificate at a later exchange.
- Rule 22: `rsa-sha2-512-cert-v01@openssh.com` agreed and the proof signed with `rsa-sha2-256`.
- Rule 23: `NotYetValid` with a verifier that always answers `AcceptCertificate`; an authority's signature that `AuthoritySignatures` leaves out; `AllowsBareKey` by
  the type of the key (`HostKeys = [RsaSha256]`, `HostCertificates = [RsaSha512]`, answer `Accept`: goes on). "The clock of the connection" is not proved: the
  expired row ends in 1970, so the system's clock passes as well.
- Rule 24: `Changed` only from bare key to bare key. Missing: from a certificate to one over another key, from a certificate to another bare key, from a bare key to
  a certificate over another key.
- Rule 26: a `@revoked` line for the authority that does not cover this host or port has to leave it counting (only `KnownHostsOpenSshTests` has it, and that skips
  without `ssh-keygen`); a security key as the authority of a line.
- Rule 27: **a host known by another key that shows a valid certificate**: accepted, nobody asked, the file unchanged; no prompt callback and a certificate that
  fails: refused, with status and reason; a revoked authority where `AllowsBareKey` is false. The test the rule itself names (`HostKeys = []`, valid connects,
  expired is refused without a question) exists in halves; `T/Ssh/SshConnectionCertificateTests.cs:208` needs the row with the real `KnownHostsVerifier`.
- KHC `WaitForWarningsAsync` yields a hundred times and hopes: on a loaded machine it may pass without reaching `KnownHostsVerifier.cs:188-197`.

## The rules themselves

- 20: certificates lead only for a host that an authority covers, so whoever listens learns that this client has one. To be said in the rule and the README.
- 23: with a verifier of the application's own `WrongHost` goes on, so the README sentence of change 9 is needed.
- 24: say what the message is when the same key comes back without its certificate.
- 27: "each file once" and "no file is looked up for the bare key" cannot be seen from outside: "the bare key is not judged". Say outright that a valid certificate
  wins over other known keys of the host, silently, and stores nothing; and what a program without a prompt gets.

## Verdict

- Taken as they stand: `HostKeyContext`, `HostKeyDecision`, `HostCertificateProblem`, `IHostKeyVerifier`, `SshHostKeyException`; all of `S/KnownHosts` but
  `KnownHostsFileFinding`; all of `S/Transport` but `SshTransportReceiver` and `TransportLog`; `SshServerPeer`, `SshServerPeerLogin`, `SshServerPeerOptions`; the tests
  `KnownHostsPerson`, `KnownHostsVerifierTests`, `KnownHostsOpenSshTests`, `KexListsTests`, `KexNegotiationTests`, `SshAlgorithmsTests`, `SshServerExtensionsTests`,
  `SshTransportHostileTests`, `SshTransportConnectTests`, `OpenSshClientTests`.
- Changed: `SshTransportReceiver`, `TransportLog`, `KnownHostsFileFinding`, `SshServerPeerExchange`; KHC, STC and SPC get the rows above. Dropped: nothing.

## What has to go together when built in steps

- known_hosts before the transport: the base transport shows no certificate and refuses `AcceptCertificate`, and the base `KexLists` ignores the certificate types
  that the verifier then names. Nothing can show a certificate before something can judge it.
- With the names of the policy (`SshAlgorithms`): the guard for an empty list of `KexLists.cs:114` (the base indexes `algorithms[0]`); the two security key names in
  `tools/remote/modern.json`, `tools/tests/test_remote_offers_record.py`, `test_remote_test_servers_qa_acceptance.py` and the rows of `KexListsTests`; the rows of
  `SshHostResolverAlgorithmsTests` that start from the module's list (`-ecdsa*`, `^rsa-*`, `+ssh-dss`, `-*`).
- With the certificates on the wire (the rest of `KexLists`, `SshTransportExchange`, `SshTransportHandshake`, `SshTransportReceiver`, `SshTransportInfo`): the double's
  host certificates, and the eight certificate names in the same four files.
- With the login: `SshServerPeerLogin`, `UserAuthorities`, `AnnouncesHostBound`; SPC:157 to the end; STC:597; the second new fact of `OpenSshClientTests`.
- The new check for `accept-new` in the resolver has to follow the known_hosts step: until then the key of a covered host is stored unasked, as today.
- `OpenSshClientTests` gains up to 13 runs of `ssh`, `KnownHostsOpenSshTests` 4 of `ssh-keygen`; nothing else in the area is slow.
