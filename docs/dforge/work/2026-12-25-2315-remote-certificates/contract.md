# Part 8 contract: certificates, PuTTY key files, security keys (R19)

Built on `contract-transport.md` (part 3) and `contract-login.md` (part 4) in `docs/dforge/work/2026-12-23-0110-remote-ssh` and, for the agent forwarder and the resolver, on `docs/dforge/work/2026-12-23-1930-remote-forwarding/contract.md`
(part 6): what part 3's first section says, the notation included, holds here, and so do part 4's path shorthands. Rules of parts 3 and 4 are cited by letter and number (T5, A4), this part's own are plain numbers. A type shown again shows
only what it gains. "PuTTY" is 0.85. (run) marks what was tried on this host with `ssh-keygen` 10.6p2 or on files that PuTTYgen wrote; the programs of these tries are not kept.

**Where this comes from.** The contract of the draft (branch `feat/remote-drafts`, 2026-12-23), amended on 2026-12-25 after the draft was read
(`evidence/draft-*.md`). A builder reads the head, the table and the rules that the phase names, not the whole file. `R/` is `src/Darkraise/Remote/`, `T/` is
`tests/Darkraise.Core.Tests/Remote/`, `D/` is `tests/Darkraise.Remote.Testing/`, `Z/` is `tests/Darkraise.Imaging.Testing/Fuzzing/`. Amended rules carry **(amended)**: 10, 17, 20, 23, 24,
26, 27, 32, 37, 38 and 41; the draft does what 10, 17, 32, 37 and 41 said before.

| `SshSignatureAlgorithm` | key type, and name in a signature | certificate type (first string of the blob) | certificate algorithm (negotiated, requested) |
|---|---|---|---|
| `Ed25519` | `ssh-ed25519` | `ssh-ed25519-cert-v01@openssh.com` | as the type |
| `EcdsaNistP256`, `P384`, `P521` | `ecdsa-sha2-nistp256`, … | `ecdsa-sha2-nistp256-cert-v01@openssh.com`, … | as the type |
| `RsaSha512`, `RsaSha256` | type `ssh-rsa`; signature `rsa-sha2-512`, `rsa-sha2-256` | `ssh-rsa-cert-v01@openssh.com` | `rsa-sha2-512-cert-v01@openssh.com`, `rsa-sha2-256-cert-v01@openssh.com` |
| `SecurityKeyEd25519` (new) | `sk-ssh-ed25519@openssh.com` | `sk-ssh-ed25519-cert-v01@openssh.com` | as the type |
| `SecurityKeyEcdsaNistP256` (new) | `sk-ecdsa-sha2-nistp256@openssh.com` | `sk-ecdsa-sha2-nistp256-cert-v01@openssh.com` | as the type |

A signature carries the plain name, also when a certificate stands in the key's place. The names that draft-ietf-sshm-cert-03 proposes (`ssh-ed25519-cert`) are refused by OpenSSH (run) and not used. "The eight" are the algorithms of this
table, a literal list (`SshSignatureAlgorithms.ForCertificates`) that is never read from the enum, because part 9 adds a member that may not touch a certificate.

`RemoteLimits` gains `MaxCertificateEntries` 256: principals, critical options and extensions, each (OpenSSH caps the principals alone, at 256) · `MaxKeyDerivationMemory` 256 MiB, of Argon2 (PuTTY writes 8 MiB) · `MaxKeyDerivationWork` 4 GiB
(`long`, up to 1 TiB), that memory times the passes: PuTTY aims at 0.1 s, 0.1 to 0.3 GiB; managed code does about 0.6 GiB a second (run), so 7 s at most · `MaxKeyDerivationParallelism` 64 lanes (PuTTY writes 1). A certificate as a whole is
bounded by what carries it: `MaxPacketLength`, `MaxAgentMessageLength`, `MaxKeyFileLength`, `MaxKnownHostsLineLength`.

## `Darkraise.Remote.Ssh.Keys`: certificates and security keys
```csharp
public enum SshCertificateRole { User = 1, Host = 2 }
public sealed class SshCertificate  // immutable, usable from any thread
{   static SshCertificate FromBlob(ReadOnlySpan<byte> blob, RemoteLimits? limits = null);  // SshKeyException: Malformed, TooLarge, or Unsupported for a type that is not in the table
    static SshCertificate Parse(string text, RemoteLimits? limits = null);  // a -cert.pub file, "type base64 [comment]": its first line that is neither blank nor a # comment
    static IReadOnlyList<string> KeyTypes;  // the table's third column: what a verifier of the application returns from GetKnownKeyTypesAsync, in front of its plain types, for a host that one of its authorities covers
    SshPublicKey Key;  SshPublicKey Authority;  SshCertificateRole Role;  ulong Serial;  ReadOnlyMemory<byte> Blob;  // Key: the certified one, whose fingerprint ssh-keygen -l prints for the certificate; Authority: the key that signed it
    string KeyId;  IReadOnlyList<string> Principals;  IReadOnlyList<string> CriticalOptions;  // untrusted text, all three; of the options their names
    DateTimeOffset? ValidAfter;  DateTimeOffset? ValidBefore;  // null: no bound on that side
    bool IsVerified;  internal SshSignatureAlgorithm? AuthorityAlgorithm;  // rule 3; the second: what the authority's signature was verified with, null when it was not
    internal static Task<(SshCertificate? Certificate, Exception? Failure)> ReadFileAsync(string path, RemoteLimits limits, CancellationToken cancellationToken);  // a -cert.pub file, up to MaxKeyFileLength; both null without one. Role and key: the caller checks
    internal static SshCertificate ReadUnverified(ReadOnlySpan<byte> blob, RemoteLimits limits); }  // rules 1, 2 and 4; FromBlob is this and then rule 3
public enum HostCertificateProblem { None, Missing, UntrustedAuthority, AlgorithmNotAllowed, NotForHosts, NotYetValid, Expired, WrongHost, CriticalOption }
public enum HostKeyDecision { Reject, Accept, AcceptCertificate }  // the last: go on, because a trusted authority vouches for the key; the connection checks the certificate itself (rule 23)
public sealed record HostKeyContext  // its Key stays the plain key
{   SshCertificate? Certificate {init};  // what the host showed for Key, when it showed a certificate
    HostCertificateProblem CheckCertificate(IReadOnlyList<SshPublicKey> authorities, DateTimeOffset now);  // None: one of them vouches for Key at this endpoint
    internal IReadOnlyList<SshSignatureAlgorithm> AuthoritySignatures {init} = the eight;  internal int MinimumRsaKeySize {init} = 2048;  internal bool AllowsBareKey {init} = true; }  // the connection's policy, rule 23
public sealed class SshPrivateKey
{   IReadOnlyList<SshCertificate> Certificates;  // those that came with its file (rules 7 and 17), offered before the key itself
    Exception? CertificateFailure;  // why the certificate that came with the file was not taken; null when it was, or there is none
    internal static SshCertificate? ReadCertificate(ReadOnlySpan<byte> file, RemoteLimits limits);  // what a PuTTY file stores (rule 17); null when it does not load, and for every other format
    internal static SshPrivateKey FromMaterial(SshPrivateKeyMaterial material, string comment); }  // for the software security key of the doubles
internal static class SshSignatureAlgorithms  // the table; the members of today keep to the plain names
{   static IReadOnlyList<SshSignatureAlgorithm> ForCertificates;  static string CertificateNameOf(SshSignatureAlgorithm algorithm);  static string CertificateTypeOf(string keyType);  // the eight; the fourth column; the third for a type of the second
    static bool TryParse(string wireName, out SshSignatureAlgorithm algorithm, out bool isCertificate); }  // the second column's signature names and the fourth
```
1. Layout (PROTOCOL.certkeys): string certificate type; string nonce, ignored; the key's own fields as its plain blob has them behind the type (rule 8 for a security key); uint64 serial; uint32 role; string key id; string principals, which are
    strings back to back; uint64 valid after; uint64 valid before; string critical options and string extensions, each of them string name, string data, back to back; string reserved, ignored whatever it holds; string authority key; string
    signature, made over every byte before its own length. The plain type and the key's fields make a plain blob; it and the authority's are read by `SshPublicKey.FromBlob`, so H1 holds for both.
2. `Malformed`, and refused by OpenSSH too (run): a role other than 1 and 2, an authority key of a type in the third column, bytes behind the end, a list that ends inside an entry, a NUL in the key id or a principal (OpenSSH lets one stand at
    the very end); for `Parse` also a type in the text that is not the blob's. More than `MaxCertificateEntries` of a kind: `TooLarge`. Accepted, as by OpenSSH (run): no principals, options out of order or repeated, a filled reserved field, an
    authority on a security key that signed without a touch.
3. The authority's signature names one of the eight that its key can make, and it verifies; else the certificate is `Malformed`. Three cases alone load unverified (`IsVerified` false, `AuthorityAlgorithm` null): an authority of a type the
    module lacks (`ssh-mldsa44-ed25519`); an `ssh-rsa` one that signed as `ssh-rsa`, which is SHA-1; an `sk-ecdsa-sha2-nistp256@openssh.com` one that signed as `webauthn-sk-ecdsa-sha2-nistp256@openssh.com`. Such a certificate never vouches for
    a host (rule 5) and can still be presented at a login, which only the server judges. The documentation of `IsVerified` and of `AlgorithmNotAllowed` says that nobody vouches for anything in it, `Authority` included, because anyone on the
    path can write one: a prompt must not show it as issued by that authority. Tests: a certificate that names a trusted Ed25519 authority over a signature named `ssh-mldsa44-ed25519`, `rsa-sha2-512` or `x` is `Malformed`, and as a host key it
    ends the connect with a `RemoteProtocolException`; one of an RSA authority with random bytes named `ssh-rsa` loads with `IsVerified` false.
4. Times are seconds since 1970 UTC. 0 in valid after and 2^64 - 1 in valid before are no bound; a time beyond `DateTimeOffset.MaxValue` reads as that. A certificate is valid while after <= now < before.
5. `CheckCertificate` returns the first that applies: `Missing` (no certificate, or one over another key than `Key`), `UntrustedAuthority` (`Authority` equals none of those given), `AlgorithmNotAllowed` (`AuthorityAlgorithm` null or not in
    `AuthoritySignatures`, or an RSA authority shorter than `MinimumRsaKeySize`), `NotForHosts`, `NotYetValid`, `Expired`, `WrongHost` (no principal matches the endpoint's host; an empty list matches nothing), `CriticalOption` (any at all, for
    none is defined for hosts), else `None`.
6. A principal is one pattern for `RemotePattern.Matches`: `*` is any run of characters, dots included, `?` one character; no negation, comma list or port; case ignored; a host that is an IP literal is compared in its canonical text
    (`Address`). `*.example.org` matches `a.b.example.org` and not `example.org`; `*` matches every host, an address too, as in OpenSSH.
7. `LoadAsync(path)` also reads `<path>-cert.pub` when it exists, by `SshCertificate.ReadFileAsync`, which the login and the resolver call too. Whatever is wrong with that file, the key loads without it, so a stale certificate never locks out
    a good key, and `CertificateFailure` says why: what the file system threw, or an `SshKeyException`, `Malformed` for a host's certificate and for one over another key.
8. Security keys (PROTOCOL.u2f). Public blobs: string `sk-ssh-ed25519@openssh.com`, string key of 32 bytes, string application; string `sk-ecdsa-sha2-nistp256@openssh.com`, string `nistp256`, string point, string application. The application,
    `ssh:` as a rule, is kept as bytes. `IsSupported` is true, `KeySize` 256.
9. Signature blob: string name, string signature (Ed25519: 64 bytes; ECDSA: mpint r, mpint s), byte flags, uint32 counter, nothing behind it. Signed is SHA-256(application) ‖ flags ‖ counter ‖ SHA-256(data), with Ed25519 or ECDSA over SHA-256.
    `SshPublicKey.Verify` does it, for the two signatures a client has to verify: an authority's in a certificate (such keys often live in a security key) and a host's in the key exchange. Flags and counter are signed but judged by nobody
    there, as in OpenSSH (run). A user's signature is passed on, not verified. `SshPublicKeyMaterial.Verify`, which on disk gets the one string behind the name, gets everything behind it, the mirror of `SshPrivateKeyMaterial.Sign`, and each
    key type expects its own end (H2).
10. A private key file of an `sk-` type holds a handle, no key: `SshKeyException`, `Unsupported`, with a message that sends the user to `ssh-add`, since only an agent can sign with it. It is thrown as soon as the public half was read, before a
    passphrase is asked for or anything is derived, for an encrypted file too; rule 8 makes the type supported, so the check on disk no longer stops it. `ReadPublicHalf` still gives the public half, because `OnlyKeys` needs it to pick the key
    from the agent. A login with the file itself is `NotTried` with that message, and the server is not asked; **(amended)** when an agent has already offered that key in the walk, the file adds no attempt (rule 41). Tests: an encrypted and an unencrypted file of both types through `Parse`, through `LoadAsync` with a callback that must not be
    called, and through a login that sends no query.

## `Darkraise.Remote.Ssh.Keys.Parsers`: PuTTY key files, read by `SshPrivateKey.Parse` and `LoadAsync`
```csharp
internal static class PuttyKeyFile  // the four members of part 4's readers, and two of its own
{   static bool Matches(ReadOnlySpan<byte> file);  static bool IsEncrypted(ReadOnlySpan<byte> file);  // Matches: it starts with "PuTTY-User-Key-File-", whatever the version
    static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits);  // the certified key when the file stores a certificate; null when the clear part is damaged
    static SshPrivateKey Read(ReadOnlySpan<byte> file, RemoteSecret? passphrase, RemoteLimits limits, CancellationToken cancellationToken);
    static SshCertificate? ReadCertificate(ReadOnlySpan<byte> file, RemoteLimits limits);  // rule 17's; it stands in the clear, so the login offers it before it asks for the passphrase (A4)
    static SshPrivateKey ReadPrivatePart(string algorithm, ReadOnlySpan<byte> publicBlob, ReadOnlySpan<byte> privatePart, string comment, RemoteLimits limits); }  // rule 16, after the MAC; for the fuzz target too
// KeyFileErrors: TooLarge takes the limit's value as a long; Unsupported takes one more argument, what to do about it (rule 12)
```
11. LF, CR LF or CR ends a line; a header is a name, `: ` and a value of any bytes but CR and LF. Each stands once, in this order: `PuTTY-User-Key-File-2` or `-3` (the key algorithm); `Encryption` (`none`, `aes256-cbc`); `Comment`;
    `Public-Lines` (a count, then that many base64 lines of at most 64 characters); in an encrypted version 3 file `Key-Derivation` (`Argon2id`, `Argon2i`, `Argon2d`), `Argon2-Memory` (KiB), `Argon2-Passes`, `Argon2-Parallelism`, `Argon2-Salt`
    (hex); `Private-Lines` (as the public ones); `Private-MAC` (hex: 40 digits in version 2, 64 in 3). What follows is ignored, as by PuTTY. Anything else is `Malformed`.
12. `Unsupported`, with a message that says what to do: version 1 (only snapshots before PuTTY 0.52 wrote it: save it again with PuTTYgen), a version above 3, another encryption, a key algorithm other than Ed25519, the three ECDSA ones and
    RSA, each plain or as a certificate; `ssh-dss` and `ssh-ed448` by name.
13. Before anything is derived: passes and parallelism of at least 1, memory of at least 8 KiB a lane, a salt of 8 to 64 bytes, else `Malformed`; then the three limits, else `TooLarge` naming the member. The three numbers are read as uint32
    and compared in 64 bits, the memory first, so that memory times passes cannot overflow. Passes have no cap of their own, because memory times passes is the time. `PassphraseRequired`, for an encrypted file without a passphrase, comes last,
    after this rule and the two before it: nobody is asked about a file that cannot be opened.
14. Version 3: `Argon2.Derive`, secret and associated data empty, gives 80 bytes: AES-256 key 32, IV 16, HMAC-SHA-256 key 32. Not encrypted: nothing is derived and the MAC key is empty. Version 2: the AES key is the first 32 bytes of SHA-1(00
    00 00 00 ‖ passphrase) ‖ SHA-1(00 00 00 01 ‖ passphrase), the IV zero, the MAC HMAC-SHA-1 under SHA-1("putty-private-key-file-mac-key" ‖ passphrase); not encrypted, the same MAC key with an empty passphrase.
15. The MAC comes first. The private lines are decrypted (AES-256-CBC, `PaddingMode.None`; a length that is no multiple of 16 is `Malformed`) into a buffer of P5's kind; the MAC over string algorithm, string encryption, string comment (its raw
    bytes), string public blob, string decrypted private part with its padding is compared with `FixedTimeEquals`; only then is the private part parsed. A mismatch is `WrongPassphrase`, in a file that is not encrypted `Malformed`.
16. Private parts: `ssh-rsa` mpint d, p, q, q^-1 mod p; ECDSA mpint d; `ssh-ed25519` a string of at most 32 bytes, the seed, filled with zero bytes at its end when shorter (PuTTY up to 0.74 dropped trailing zeros, one key in 256). What follows
    is padding, ignored. The public blob has the header's type and gives n and e, or the point. The key is made by `SshPrivateKey.FromRsa`, `FromEcdsa` and `FromEd25519`, and halves that do not belong together are `Malformed`: an ECDSA or RSA
    key signs and verifies once as it loads (P6), and the Ed25519 public key derived from the seed is compared with the blob's. p x q is not multiplied out: that signature covers it, and P5 allows no `BigInteger` on a prime.
17. An algorithm of the table's third column: PuTTYgen stored a certificate as the public blob. It is read with `FromBlob`, and one that does not load makes the file `Malformed`, since the key has no other public half; **(amended)** one past a limit is `TooLarge`, as in a `-cert.pub` file. A certificate over a security key is
    `Unsupported` (rule 12). The key loads with it in
    `Certificates`, in front of the one beside the file (rule 7); a host's is left out, with `CertificateFailure`.
18. `Comment` is UTF-8 with bad bytes replaced. A passphrase is the bytes of its `RemoteSecret`, so one typed in an old code page can be given.

SHA-1 and CBC here belong to a file, not to a connection. SHA-1 is named by value (`HashAlgorithmName.SHA1`), as in `EncryptedPkcs8`, for the types `SHA1` and `HMACSHA1` raise CA5350, an error in core. RG6 gets no entry: its list names
neither, and PPK has no MD5. Gate 19's reviewer names the calls: its clause forbids both "in anything a connection negotiates", which nothing here is.

## `Darkraise.Remote.Ssh.Transport`
```csharp
public sealed record SshAlgorithms  // HostKeys and UserKeys may be empty from now on: certificates alone. A null is worked out when a connection reads it, so the order of an initializer does not matter
{   IReadOnlyList<SshSignatureAlgorithm>? HostCertificates {init};  // the host key algorithms offered as certificates too; null: those of HostKeys; empty: none
    IReadOnlyList<SshSignatureAlgorithm>? AuthoritySignatures {init};  // what an authority may sign a host certificate with; null: those of HostKeys, or all eight when it has none of them; a list is not empty
    IReadOnlyList<SshSignatureAlgorithm>? UserCertificates {init};  // the user key algorithms a certificate may be presented with; null: those of UserKeys; empty: none
    internal IReadOnlyList<SshSignatureAlgorithm> HostCertificatesInEffect, AuthoritySignaturesInEffect, UserCertificatesInEffect; }  // the one place that works a null out; each holds none but the eight
sealed record KexAgreement { bool IsHostCertificate {init}; }  // the agreed name was one of the fourth column; HostKey stays the plain algorithm
sealed record SshServerExtensions { bool HostBoundPublicKey {init}; }  // true for `publickey-hostbound@openssh.com` with the value `0`, the only version, read as part 6's AgentForward
sealed record SshTransportInfo { SshCertificate? HostCertificate {init}; }  // rule 23. ISshPacketLink.HostKeyBlob (part 6) is K_S as sent, the whole certificate when it was one
```
19. `Modern.HostKeys` and `Modern.UserKeys`, two literal lists (X2), each gain the two security key algorithms at their end, so a security key logs in under the default policy. By the null defaults the eight host key algorithms are also
    offered as certificates and allowed for authorities, sixteen names in the KEXINIT (part 9's rule 8 allows twenty), and the eight user key algorithms hold for user certificates. An application that narrowed `HostKeys` or `UserKeys` stays as
    narrow, authorities included, until it names them. The test that pins `Modern`'s names as text pins both lists.
20. The host key list is three groups: the certificate names whose type the verifier named (`GetKnownKeyTypesAsync`), the plain names in the order X3 gives them for the plain types it named, and the other certificate names; the first and the
    last group in the policy's order. X3's exception therefore holds: when the type of the policy's first plain algorithm is known, the plain names stand in the policy's order, whatever else is known (CVE-2020-14145). A host known through an
    authority shows its certificate, every other host its key, and a server that has only certificates (Teleport) stays reachable. An empty list of the policy is an empty group.
    **(amended)** So whoever listens learns that this client has an authority for the host, as he learns today that it knows the host; the README says it. `KexNegotiation` reads host key names with the three-argument
    `TryParse`. Tests: known by Ed25519 and RSA, the plain names are the policy's; an authority and a known RSA key, the certificates lead, then RSA, then the rest.
21. `K_S` has the certificate type when `IsHostCertificate`, else the plain one, and a certificate loads (`FromBlob`, the connection's limits); else T5's `RemoteProtocolException`, the `SshKeyException` inside.
22. The exchange hash takes `K_S` as sent; the signature names the plain algorithm and verifies with the certified key. `MinimumRsaKeySize` holds for it as T5 says. A shorter authority is no breach: its certificate does not count (rule 5).
23. The verifier gets the certified key as `Key` and the certificate beside it, and with them the policy: `AuthoritySignaturesInEffect`, `MinimumRsaKeySize`, and `AllowsBareKey`, which is false when `HostKeys` has no algorithm of the key's
    type. The connect goes on with `Accept` and with `AcceptCertificate` (T5 knew only the first), and with the second only when the certificate holds: it calls `CheckCertificate` with the certificate's own authority and the clock of the
    connection, and takes `None`, and `WrongHost` when the certificate has no critical option. Whether the authority is trusted for the host and whether the certificate names it, the verifier alone knows. Any other problem, `Missing` for a
    bare key included, is an `SshHostKeyException` that names it. An `Accept` for a key that came in a certificate trusts the bare key, so where `AllowsBareKey` is false it is an `SshHostKeyException` without a status all the same.
    `SshTransportInfo.HostCertificate` is set only when the answer was `AcceptCertificate` for a certificate.
    **(amended)** With `WrongHost` let through, a verifier of the application's own that does not look at the principals takes any host of that authority for any other: the README says that this look is the verifier's.
24. T6 holds as it stands: at a rekey `K_S`, the whole certificate when it was one, equals the accepted blob byte for byte, and nothing in it is judged again. Another key has the status `Changed`, another certificate over the same key none.
    **(amended)** The same key without its certificate has none either, and the message says that the certificate is missing, not that the key is another.
    A certificate that expires while the connection is up does not end it. Test: a rekey after `ValidBefore` has passed goes on; another certificate over the same key is an `SshHostKeyException`.

## `Darkraise.Remote.Ssh.KnownHosts`
```csharp
public sealed record HostKeyPrompt { HostCertificateProblem? CertificateProblem {init}; }  // rule 25; ArgumentOutOfRangeException for None and for a value that the enum has not
public sealed class KnownHostsVerifier { internal TimeProvider Time {init} = TimeProvider.System; }  // rule 5's now
```
25. `CertificateProblem` says why no certificate settled the question: null when no authority covers the host, whatever it showed, else what `CheckCertificate` returned, `Missing` included, and never `None`. The documentation of `HostKeyPrompt` tells an
    application whose callback accepts new hosts by itself to look at it first.
26. A `@cert-authority` line is matched as K1 matches a `@revoked` one, against the bare host too, so one without a port covers the host on every port. Its key is an authority when it is a plain key of a type the module has and no covering
    `@revoked` line holds it; else the authority does not count, but its line still covers the host for rule 25: `CertificateProblem` is then `Missing` or `UntrustedAuthority`, never null, so no resolver stores the key of such a host
    unasked. A line that cannot be read covers nothing. **(amended)** A `@revoked` line that covers the host and whose key or certificate cannot be read revokes nothing, and the verifier warns of it. `LookupAsync` and `GetKeysAsync` go on as K1 says: a host covered only by an authority is unknown.
27. A verification judges by one reading of the files, `ReadOnlyFiles` included, and answers in this order. (a) A covering `@revoked` line holds the host's key or the authority's key: K3's `SshHostKeyException` with the status `Revoked`, file and line, and
    which of the two keys it was; nobody is asked. A revoked line that holds a certificate revokes the key in it, as in OpenSSH, also when its signature does not verify (`ReadUnverified`). (b) `CheckCertificate` with the authorities of rule 26
    gives `None`: `AcceptCertificate`, nobody is asked, nothing is stored; **(amended)** also when the files know the host by another key. (c) The host's key on its own, by K2: known is `Accept`; unknown or changed is the prompt, which now also says what was wrong with the certificate. `Missing` counts too: a host that
    should show a certificate and shows a bare key deserves a second look. This is OpenSSH's way: a certificate that fails leaves the bare key to be judged. Where `AllowsBareKey` is false nobody is asked and the bare key is not judged: K3's exception, its status null, says that the policy takes only a certificate from this host, and why this one does not count. **(amended)** Without a prompt callback an unknown or changed key is refused, and the message names the
    certificate's problem. K5's question is one of host, key and `CertificateProblem`. Test: `HostKeys = []`, a valid certificate
    connects, an expired one is refused without a prompt.
28. `AcceptAndRemember` stores the host's key, never a certificate and never an authority.
29. `GetKnownKeyTypesAsync` names `SshCertificate.KeyTypes` for a host that an authority of rule 26 covers, then the types of its own keys. Its documentation and that of `CheckCertificate` say that a host which has a key and a certificate
    shows the certificate only to a verifier that names its type here.

## `Darkraise.Remote.Ssh.Agent` and `Darkraise.Remote.Ssh.Authentication`
```csharp
// Ssh.Agent
public sealed class SshAgentIdentity  // Key is the certified key when there is a certificate
{   internal SshAgentIdentity(SshPublicKey key, string comment, SshCertificate? certificate = null);  SshCertificate? Certificate;  internal ReadOnlyMemory<byte> Blob; }  // Blob: as the agent listed it
public sealed class SshAgentClient { internal static SshAgentClient Over(Stream agent, RemoteLimits limits); }  // takes the stream over
internal static class SshAgentBinding  // part 6's
{   static Task<(Stream Agent, bool IsBound)> OpenAsync(SshAgentConnector connector, ReadOnlyMemory<byte> hostKey, ReadOnlyMemory<byte> sessionId, ReadOnlyMemory<byte> signature, bool forwarding, RemoteLimits limits, CancellationToken cancellationToken); }
// Ssh.Authentication
public sealed class SshAgentAuthentication  // Certificates: from files, for keys the agent holds
{   IReadOnlyList<SshCertificate> Certificates {init} = [];  Action<SshSecurityKeyWait>? SecurityKeyWait {init}; }
public sealed class SshPublicKeyAuthentication  // each is offered in front of the key it certifies, whether that key is loaded or still in its file; a loaded key brings its own besides
{   IReadOnlyList<SshCertificate>? Certificates {init}; }  // null: for a key file rule 7's file. With a list, an empty one too, no such file is looked for
internal sealed record SshLoginFiles(IReadOnlyList<SshPublicKey> PublicHalves, IReadOnlyList<SshCertificate> Certificates);  // (amended) what the resolver's files hold now; rule 41
// both methods above: internal Func<CancellationToken, Task<SshLoginFiles>>? ReadFiles {init};  called at the method's first turn in a login; an agent method takes OnlyKeys from it too when OnlyKeys is set
public sealed class SshSecurityKeyWait  // the agent is being asked to sign with a security key: tell the user to touch it
{   SshSecurityKeyWait(RemoteEndpoint endpoint, string userName, SshPublicKey key, string comment, Task completion);  RemoteEndpoint Endpoint;  string UserName;  SshPublicKey Key;  string Comment;  // Comment: the agent's, untrusted text
    Task Completion; }  // never faults; done when the wait is over in whatever way: take the message away
public enum SshAuthenticationOutcome { NotTried, Refused, PartiallyAccepted, Accepted, NotSigned }
public sealed record SshAuthenticationAttempt { string? CertificateId {init}; }  // the key id of the certificate offered, already escaped (RemoteText.Escape), because a record prints its members; null without one. The raw text is SshCertificate.KeyId
```
Both `Certificates` members refuse a host's certificate with an `ArgumentException` and copy the list.
30. An identity of a certificate type is read with `FromBlob`; one that does not load is listed as an unsupported key and skipped (G1). A sign request sends `Blob`, by which the agent finds the key; G1's flags hold for an RSA certificate too.
31. The answer's name is the plain algorithm's; for `SecurityKeyEcdsaNistP256` `webauthn-sk-ecdsa-sha2-nistp256@openssh.com` is taken as well, the one exception to G1 (an agent that signs through a browser interface). The blob goes into the
    request unchanged: its flags and counter are the server's to judge.
32. Order of A4's offers. A loaded key: its own `Certificates`, those of the method that certify it, the key. **(amended)** A certificate that comes from two of these places is offered once, compared by its blob. A key file: the certificate it stores (rule 17), those of the method that certify it or, without a list, rule 7's, then the key.
    Where neither the key file nor `<path>.pub` shows a public half, the key in rule 7's certificate is taken for it. When neither that certificate nor its key was accepted and the server still names the method, the file is opened, unless
    it did not open in this turn already, and when it holds another key, that one is offered: rule 7's stale certificate never locks out a good key. The file is loaded once for all its offers, so nobody is asked twice for one passphrase.
    The agent: identities that are not security keys, then security keys; in each half certificates before keys, first its own, then those of `Certificates` that it does not list itself and whose key it lists bare; else the agent's order.
    `OnlyKeys` compares `Key`, so a key listed there admits its certificates. Wherever it comes from, a certificate that does not load, is a host's or certifies another key is passed over, which is no attempt. What the server has refused in
    a walk (A1) is remembered by the blob it was shown, so a refused certificate keeps neither the key nor another certificate over it from its turn. What it has accepted in this login is remembered by `Key`: after a partial success neither
    the key nor any certificate over it is offered again, because sshd takes a key once in a login, whichever way it is shown. Tests: a server that refuses the certificate and accepts the bare key, with a key file, a loaded key and an agent
    that lists both; a server that needs two keys and got the first by certificate is not offered that key again.
33. A certificate's request has the certificate algorithm as its algorithm and the certificate as key blob, in the signed data too (RFC 4252 7); a PK_OK must carry that blob, its algorithm name is not compared (A3). `NotTried` are a
    certificate whose algorithm `UserCertificatesInEffect` does not allow and an RSA one whose key is below `MinimumRsaKeySize`. `server-sig-algs` is asked for RSA alone, by the plain names: an RSA certificate is offered once, with the
    strongest allowed algorithm the list names, or with the strongest allowed one when the server sent no list; when the list names neither RSA name (OpenSSH 7.4, which does not know the two certificate algorithms either) it is `NotTried`. An
    Ed25519, ECDSA or security key certificate is offered whatever the list says, as A3 offers such a key and now a security key too, because OpenSSH 7.2 and 7.3 announce the two RSA names only. A certificate of `Certificates` is signed for
    with the blob of the agent's bare identity.
34. A user certificate's validity, principals and critical options (`force-command`, `source-address`, `verify-required`) are the server's to judge: one that looks expired here is offered all the same, and the attempt's log line says so. Each
    certificate and the key itself are attempts of their own with the same `KeyFingerprint`. Test: a key id with U+009B and a line break in it, and the attempt's `ToString`.
34a. An offer whose query, or whose signed request with certificate, host key and signature, is longer than the 32,768 bytes of T3 is `NotTried`, with its length in the log line, and the walk goes on; it never leaves `ConnectAsync` as an
    exception. The query is measured before it is sent, the signed request once the signature is there. Test: an agent that lists a certificate with 256 principals of 130 bytes in front of a good key logs in with the key.
35. The touch. When the server has answered the query with PK_OK, so that nobody touches a key it does not want, `SecurityKeyWait` is called, for every security key, because an identity does not say whether the key wants a touch, a PIN or
    neither. It is a callback of L5 like `Banner`: on the connect's own flow, never beside another callback, called before the sign request leaves; nothing of it is awaited; what it throws ends the connect unchanged, and nothing is then sent
    to the agent. `Completion` belongs to a source made with `RunContinuationsAsynchronously` (T15) and completes on every way out: an answer, a refusal, a lost agent, the link's end, the caller's token, an exception of the callback.
36. A5's deadline of a round trip covers connecting, binding and listing together, a second connect of rule 38 included. A sign request has none; one given up closes the agent's connection (G2).
37. An agent that answers FAILURE to a sign request (declined, not touched in time) makes the attempt `NotSigned`, where A5 had `NotTried`. A signature of another algorithm, an agent that hangs up and every other fault of A5 stay
    `NotTried`. `NotSigned` carries its sentence in `WhyNotTried` too, whose documentation says since part 4 that it is null for an attempt the server has judged. `NotSigned` stands at the end of the enum, so the numbers of the other four
    stay. For A1 it is like `NotTried`: the server has judged nothing, the offer counts neither as refused nor as accepted. **(amended)** For the rest of the walk no agent is asked for that key
    again, bare or by a certificate, by this method or another, because its user has said no; a key file that holds it still offers it, and a new walk after a partial success asks again. The log says that the agent did not sign. Tests: part 4's row of an
    agent that says no becomes `NotSigned`; a key declined by the agent is then offered from its file and logs in.
38. Session binding. An agent connection that logs in is opened by `SshAgentBinding.OpenAsync` with `HostKeyBlob`, `SessionId`, `HostKeySignature` and `forwarding` false, before it lists anything, and handed to the client by `Over`; part 6's
    forwarded connection (its rule 19) is opened by the same function with `forwarding` true. It connects, a failure being G3's `SshAgentException`, and calls `BindAsync`. The answer is read as one whole message, by its length (1 to
    `MaxAgentMessageLength`), and nothing in it is an error: 6 means bound, and so do the five bytes `00 00 00 01 06`, with which Windows' agent answers a success from 8.9 on. Everything else means not bound, and the stream stays in use. An
    agent that hangs up in place of an answer, or whose length breaks that bound (`BindAsync` ends in an `IOException` either way), is connected once more and left unbound: Windows' agent up to 8.6 closes the pipe on every message number it
    does not know, and later ones close it when they refuse a binding. With an empty `HostKeyBlob` nothing is bound. **(amended)** An agent that never answers the binding uses up the
    deadline of rule 36 and is passed over; the README says so, and there is no second timer. Without the binding OpenSSH's agent lists a key added with `ssh-add -h` and then refuses to sign with it. Tests, each ending
    in a login: `ScriptedAgent` answers 27 with 6, with 5, with 28 and with those five bytes over one connection; it hangs up on 27 and gets a second connection.
39. Host-bound login. When `Extensions.HostBoundPublicKey` is true as the request is written and `HostKeyBlob` is not empty, a signed request is byte 50, string user, string `ssh-connection`, string `publickey-hostbound-v00@openssh.com`,
    boolean TRUE, string algorithm, string key blob, string `HostKeyBlob`, string signature, and everything before the signature is signed behind the session id. The query without a signature stays `publickey`, as does the attempts' `Method`.

## `Darkraise.Remote.Ssh`
40. `SshConnectionInfo` gains `SshCertificate? HostCertificate`: the certificate whose authority vouched for the host, null when the key itself was accepted. `HostKey` and `HostKeyAlgorithm` stay the plain key and signature algorithm. F1 also
    refuses, as an `ArgumentException` about `Algorithms`, a policy with neither a host key nor a host certificate algorithm in effect, because an `init` accessor sees only its own list.
41. `SshHostResolver` gains `Action<SshSecurityKeyWait>? SecurityKeyWait {init}`, which it gives to both its agent methods. It now applies `CertificateFile`, which joins `IdentityFile` in the Applied group, and `CASignatureAlgorithms`, which
    joins the group that stops when it cannot be applied. `CertificateFile` takes the tokens, the variables and the `~` of `IdentityFile` (part 6's rule 32). Certificates are read as the host is resolved: every `CertificateFile`, or, for a
    host without that directive, `<path>-cert.pub` beside each `IdentityFile`, as in OpenSSH. A `CertificateFile` that is missing, does not load or is a host's is passed over and reported, as a missing `IdentityFile` is; one found beside a key
    file is passed over with a line at Debug. **(amended)** These files are read once as the host is resolved, to report what is wrong with them, and
    again at the start of each login, because a connection may come back after a certificate was renewed or a key replaced: the resolver gives both `SshAgentAuthentication`s and the `SshPublicKeyAuthentication` the internal `ReadFiles`, and
    leaves their public `Certificates`, which are fixed lists, alone. An agent method uses the certificates it reads for the keys it has, and under `OnlyKeys` the public halves it reads. The method over key files gets `ReadFiles` only when the
    host has a `CertificateFile` line, `none` or a missing file included; else rule 7's file does it. A file that cannot be read at a login is passed over with a line at Debug and never ends it.
    Which login methods a host has is settled as it is resolved: a named key file that was missing then, or a first certificate or public half under `IdentitiesOnly` where there was none, is found by resolving the host again, and the README says so. Under a `CertificateFile` line nothing ties a
    certificate to a file that shows no public half, so an encrypted PEM file without its `.pub` is opened, and its passphrase asked for, first; the README says so. In all other cases a certificate beside a key file is
    offered with the agent's key, before anybody is asked for a passphrase. `OnlyKeys` gains the keys they certify, so that under `IdentitiesOnly` a certificate finds its key in the agent. An `IdentityFile` of an `sk-` type goes to `OnlyKeys`
    **(amended)** and stays among the key files, where rule 10 says without a question what to do when no agent has it; when an agent has already offered that key in this walk, judged or declined, the file adds no attempt; without `IdentityFile` the default files gain `id_ecdsa_sk` and `id_ed25519_sk`. Principals are compared with a `HostKeyAlias`, as in OpenSSH: `context with { Endpoint = … }` of part 6's rule 36 keeps the
    certificate and the policy by itself. Test: the key in the agent, encrypted in its file, the certificate beside it; the login succeeds and nobody is asked.
41a. Algorithm lists. Part 6's rule 34 assembles `HostKeyAlgorithms` and `PubkeyAcceptedAlgorithms` over the names of the table's second and fourth column, `Modern`'s certificate names in front of its plain ones, and the result is split, each
    part in its order: plain names to `HostKeys` or `UserKeys`, certificate names to `HostCertificates` or `UserCertificates`. A directive in effect sets both members, an empty part as an empty list: `HostKeyAlgorithms ssh-ed25519` offers no
    certificate, `HostKeyAlgorithms *-cert-v01@openssh.com` no bare key. With both parts empty no algorithm is left, and the resolver stops. `AuthoritySignatures` is set for every host, to `CASignatureAlgorithms` (plain names, patterns too,
    assembled over the eight) or else to the eight: OpenSSH's does not follow `HostKeyAlgorithms`. Tests: those two lines, and `HostKeyAlgorithms ssh-ed25519,ssh-ed25519-cert-v01@openssh.com` against a host with an ECDSA authority.
41b. With `StrictHostKeyChecking accept-new`, `no` or `off` (part 6's rule 35) an unknown key whose `CertificateProblem` is not null is not stored unasked: it goes to `ConfirmHostKey`, and without one, or with `BatchMode yes`, it is
    rejected, because a host that an authority covers is not simply new. This is stricter than `ssh`, which stores it; the README says so, and that a line `@cert-authority *` covers every host. Tests: a covered host with a bare key and one
    with an expired certificate under `accept-new`, with and without `ConfirmHostKey`; a host no authority covers is stored as before.
42. Added to the README's list (T14), texts through `RemoteText`. Debug: a host certificate shown (authority fingerprint, key id, serial, validity) and the file and line that trusted it; a covered host that showed none; each attempt's
    certificate; an agent bound or not; a wait for a security key begun and ended; a certificate file passed over, with its reason. Warning: a host certificate that does not count although an authority covers the host, with its problem;
    a `@revoked` line that covers the host and cannot be read, by file and line. Debug too: a connect that waits for the answer to the question of another one.

## What changes in the parts before, and why nothing breaks
| Type | Change | Code written before |
|---|---|---|
| `RemoteLimits` | four members | init-only, with defaults |
| `SshSignatureAlgorithm`, `HostKeyDecision`, `SshAuthenticationOutcome` | two, one and one member, at the end | the old names and numbers stay; a verifier that wraps another and knows only `Accept` refuses a host its authority vouches for: it fails closed; a key an agent would not sign with is `NotSigned`, before it `NotTried` |
| `HostKeyContext`, `HostKeyPrompt`, `SshConnectionInfo`, `SshAgentIdentity`, `SshAgentAuthentication`, `SshPublicKeyAuthentication`, `SshAuthenticationAttempt`, `SshHostResolver` | get-only or init-only members | constructors and positional parameters stay |
| `IHostKeyVerifier` | none | a verifier that knows nothing of certificates sees what it saw: `Key` is the plain key, a host shows its bare key unless the verifier names a certificate type |
| `SshPrivateKey` | members; one more file format; `LoadAsync` looks for one more file | a file refused before is read; the extra file never fails a load |
| `SshPublicKey` | the two `sk-` types become usable | no member changes; a certificate's blob is still a key of an unsupported type, `SshCertificate` reads it |
| `SshAgentIdentity.Key` | for a certificate the certified key, before it an unsupported one | nothing could be done with such an identity |
| `SshAlgorithms` | three nullable lists; `HostKeys` and `UserKeys` may be empty, and `Modern`'s have two more members at their end; its KEXINIT names ten more host key algorithms, behind the old ones | a server that shares an old name negotiates as before |

Edits of earlier code that no signature above shows, each made by the package that owns the file: T5 goes on with `AcceptCertificate` and fills the context's policy (rule 23) · `KexNegotiation` parses with the three-argument `TryParse` ·
`SshPublicKeyMaterial.Verify` reads everything behind the name (rule 9) · `OpenSshKeyFile.Read` refuses `sk-` types behind the public half (rule 10) · `KnownHostsFileLine.TryRead` gives `@cert-authority` lines, which it skips on disk; K5's
question (rule 27) · A1's memory (rule 32), A5's refusal (rule 37), G1's one exception (rule 31) · F1's check (rule 40) · part 6's rule 19 opens with `OpenAsync` (rule 38), its rules 32, 34, 35, 37 and its table of directives as rules 41 to
41b say · `SshPublicKeyTests` and `OpenSshKeyFileTests`, whose unknown type is `sk-ssh-ed25519@openssh.com`, take `ssh-mldsa44-ed25519`; the certificate that `SshAgentClientTests`' recorded agent lists is an identity one can use;
`RemotePublicKeyTarget` makes signatures of rule 9's form for the two new algorithms. There already: `RemotePattern`; `HostKeyBlob` and `HostKeySignature` (part 6); A4's offers; the `From…` functions of `SshPrivateKey`; K1 and K7 for marker
lines; `HostKeyContext` as a record, whose `with` copies the internal members too.

## Fuzzing, doubles, tests, servers
- New targets, one class and store each: `remote-ssh-keys-certificate` (byte 0 picks: a blob through `ReadUnverified`, then `CheckCertificate` with its own authority, which must say `AlgorithmNotAllowed`; the same blob through `FromBlob`; a
  text through `Parse`; a signature blob through `Verify` with two fixed security keys) and `remote-ssh-keys-putty` (byte 0 picks: a whole file through `ReadPublicHalf`, `ReadCertificate` and `Read`, passphrase `fuzz`, limits 64 KiB of memory,
  256 KiB of work, 4 lanes; or algorithm, public blob and private part through `ReadPrivatePart`, which no fuzzer reaches through a MAC). `remote-ssh-knownhosts-file` also asks about one fixed certificate; `remote-ssh-agent-messages` takes
  rule 31's second name for right and, by a new value of its selector, reads the answer to a binding first. `Expected`: `RemoteException`. Every Remote target loses its ledger line, because all name `Ssh/Keys` or `RemoteLimits.cs`: run them once, at the end
  of the part.
- Doubles, in `D/`; `MemoryPacketLink` needs nothing: its `Extensions`, `HostKeyBlob` and `HostKeySignature` can be set.
```csharp
sealed class CertificateBuilder(SshPublicKey key, SshPrivateKey authority)  // each member {init}; the defaults make a valid user certificate. It writes the format itself and shares no code with SshCertificate
{   uint Role = 1;  ulong Serial;  string KeyId = "test";  IReadOnlyList<string> Principals = ["user"];  ulong ValidAfter;  ulong ValidBefore = ulong.MaxValue;
    IReadOnlyList<(string Name, byte[] Data)> CriticalOptions = [];  IReadOnlyList<(string Name, byte[] Data)> Extensions = [];  SshSignatureAlgorithm? SignsWith;  // null: the authority's first
    Func<string, byte[], byte[]>? Field;  byte[] Behind = [];  // sees each field by its name in rule 1 ("principals", "authority key", "signature", …) with its content and returns what is written; bytes behind the end
    byte[] Blob();  SshCertificate Certificate();  string Line(string comment = ""); }  // the last as a -cert.pub file has it
static class SoftwareSecurityKey  // a security key without the device: signs as rule 9 says, from a fixed seed, and serves as host key, authority, user key and an agent's key
{   static SshPrivateKey Create(SshSignatureAlgorithm algorithm, byte flags = 1, uint counter = 7, string application = "ssh:"); }
sealed class ScriptedAgent  // gains, each {init}
{   IReadOnlyList<SshPrivateKey> OtherKeys = [];  IReadOnlyList<SshCertificate> Certificates = [];  // the second: identities of their own, listed in front of the keys and signed for with the key they certify
    Task SignsAfter = Task.CompletedTask;  // no signature leaves before it has completed
    Func<ReadOnlyMemory<byte>, byte[]?>? Answers; }  // sees each message from its type byte on and returns what is sent in place of the agent's answer, without its length; null: the agent's own answer; empty: the agent hangs up
sealed class SshServerPeerOptions  // gains, each {init}
{   IReadOnlyList<SshCertificate> HostCertificates = [];  // each over one of HostKeys; offered in front of the plain names while HostKeyAlgorithms is null
    IReadOnlyList<SshPublicKey> UserAuthorities = [];  // a user certificate that one of them signed, valid on Time, without critical options and with UserName among its principals, logs in
    bool AnnouncesHostBound; }  // in an EXT_INFO, which is sent for this alone too; a host-bound request whose host key is not K_S ends the connection
```
- Against OpenSSH's tools, each run through `LimitedProgram` and in no other way, none in a loop without a fixed count, skipped with a reason where a program is absent, at most 20 runs in package 2 and 20 in package 4 (one `ssh-keygen -s`
  signs several files, one `-L` prints every line of a file): certificates of `ssh-keygen -s` for every key type of the table (it certifies the public half of a security key without the device, run) under Ed25519, ECDSA and RSA authorities
  load with the fields `ssh-keygen -L` prints; it reads the builder's, a security key authority's among them (run); `ssh-keygen -Y verify` accepts `SoftwareSecurityKey` (run); `ssh` trusts the peer's host certificate by a `@cert-authority`
  line and logs in to it with a user certificate (D1).
- Recorded, for hosts without a program: `tools/remote/vectors.py` takes files whole into two new extracts of `remote-vectors`, each an `origin` and an array `files` of `name` and `content` (base64). `security-keys.json`:
  `{ed25519_sk,ecdsa_sk}.{pub,sig}`, `signed-data` and `namespace` of `regress/unittests/sshsig/testdata` at OpenSSH's tag `V_10_6_P2`; both signatures verify (run) once unpacked from SSHSIG (the six bytes `SSHSIG`, uint32 1, string public
  key, string namespace, string reserved, string hash name, string signature, made over `SSHSIG`, string namespace, string reserved, string hash name, string hash of the data). `ppk.json`: the thirteen `test/Data/Key.PuTTY*.ppk` of SSH.NET at
  commit `395519167fa0f1a4cc17b0e9d35a92e50e07de24` (MIT, made with PuTTYgen, passphrase `12345`; versions 2 and 3, RSA, P-256, Ed25519, all three Argon2 kinds; rules 11 to 16 hold for all, run). P-384, P-521, the short seed, a stored
  certificate and every refusal come from an encoder in the test. One flipped byte in any field fails.
- `tools/remote`: `images/openssh/entrypoint.sh` gets four runs of `ssh-keygen` more, each, like the three it has, only while the file it makes is missing: an Ed25519 authority `/opt/openssh/etc/host_ca`, and a certificate over each host key
  (`ssh-keygen -s … -h -I <type> -n 127.0.0.1 -V always:forever`), which three `-o HostCertificate=…` give to `sshd`; no rule of `servers.py` names that option. `offers.json`: `hostKeys` of both OpenSSH entries becomes `["rsa-sha2-512",
  "rsa-sha2-256", "rsa-sha2-512-cert-v01@openssh.com", "rsa-sha2-256-cert-v01@openssh.com", "ecdsa-sha2-nistp256", "ecdsa-sha2-nistp256-cert-v01@openssh.com", "ssh-ed25519", "ssh-ed25519-cert-v01@openssh.com"]`, in sshd's order, each key and
  then its certificate, which the run's `remote-offers` artifact confirms. `modern.json` gains, behind the six host key names, the two `sk-` ones and then the eight of the fourth column, and so does `MODERN_HOST_KEYS` in the two tool tests.
- Behaviour tests. Both OpenSSH servers: a login with a certificate over each key type whose bare key is not authorized; an expired one refused and the walk going on; a host trusted by its authority with nobody asked; the name `localhost`
  asked about with `WrongHost`; a certificate on a security key. All three servers: both security key types through `ScriptedAgent`; a signature without the touch flag refused. Rule 39's host key field is proved by every one of these logins on
  OpenSSH, for a bare host key and a host certificate: `sshd` ends the connection on a wrong one. The certificates come from `CertificateBuilder`. The rest a test does with commands over a connection of its own: it reads `host_ca.pub`, and it
  adds its `cert-authority …` or `sk-…` line to the user's `~/.ssh/authorized_keys` and takes it out again at its end. No test here starts a program on this side.

## Documents
README sections, each sample the body of a test against the scripted server (both in package 7's `SshConnectionCertificateTests`), below the terminal section: "Certificates" (a key with its `-cert.pub`, a verifier over a known_hosts file with
a `@cert-authority` line, a prompt that shows `CertificateProblem`) and "Security keys" (an agent login with `SecurityKeyWait`). "PuTTY key files", without a sample: versions, the limits, and this sentence, which the Algorithm policy section
takes too: "Decrypting a key file is not negotiation: a PuTTY file uses AES-256-CBC, and a version 2 file also SHA-1 and HMAC-SHA-1, because its format says so; these uses are in the key file readers alone, and no connection reaches them."
Edited: Algorithm policy (`Modern`'s lists; why `ssh-mldsa44-ed25519` is left out), Cryptography (Argon2 and BLAKE2b are in use), Bounded input, the diagnostics list (rule 42), part 6's directives (rules 41, 41b); in `CLAUDE.md` the
module's entry.

## Decisions taken
- **`ssh-mldsa44-ed25519` stays out.** A login of today cannot be forged tomorrow, so unlike a key exchange it needs no protection yet, and OpenSSH makes the three classical host keys beside the new one (`ssh-keygen -A`, run). It would take a
  second lattice kernel, signing included: .NET's `MLDsa` is missing on macOS, wants OpenSSL 3.5 on Linux and an Insider build on Windows, and the composite with Ed25519 exists on no platform. The IETF text is a draft; the name changed between
  OpenSSH 10.4 and 10.6. An authority with such a key breaks nothing (rule 3).
- **`Key` is the plain key everywhere** and the certificate stands beside it, in the context, the agent identity, the private key and the connection's info. That is what keeps parts 3 and 4 whole.
- **A host trusted by certificate is reported by the verifier's answer**, because the verifier alone knows which of the two it trusted. A failed certificate becomes the question about the bare key, with its reason.
- **Certificate algorithms stand behind the plain ones until the verifier names them** (rule 20). OpenSSH puts them first for every host; for a host no authority covers that only makes it show a certificate nobody can check.
- **One check for every verifier**: `CheckCertificate` and `KeyTypes` are public because an application's own verifier would else repeat eight checks and seven names by hand.
- **A loaded key does not change.** Its certificates come with its file, any other goes to `Certificates` of the method. A renewed one is found by itself where a login reads the key file or asks the agent, a reconnect's too. A member that adds
  one to a loaded key would leave the expired ones in front of it, and each costs one of the six tries `sshd` allows.
- **Security keys as host keys are offered**, last: their verification has to exist for authorities. **Signing with one is the agent's**, since it needs the device (USB HID, Windows Hello), which core cannot reach. In an agent they come last
  too, which OpenSSH does not do: nobody touches a key while another one would do.
- **`SecurityKeyWait` is a callback with host and key**, not a phase of `Progress`: the message must say which key for which host, and it must go away.
- **`session-bind@openssh.com` and `publickey-hostbound-v00@openssh.com` are in.** An agent learns only from the client that a connection is a forwarded one, and OpenSSH's and Windows' refuse to load a library for a remote host only then
  (CVE-2023-38408), so part 6 binds what it forwards. The login's half is what lets a key restricted with `ssh-add -h` sign at all, and from the second hop on only for a host-bound request.
- **Argon2 is bounded by memory, work and lanes**, not by passes, which say nothing about time without the memory.
- Left out, no requirement asks: issuing certificates; writing PPK files or `@cert-authority` lines; revocation lists (KRL); SSHFP; `sk-ecdsa-sha2-nistp384` and `webauthn-sk-` as algorithms of their own; SHA-1 certificates and RSA certificates
  for servers older than OpenSSH 7.8; DSA and Ed448; adding keys to an agent.
