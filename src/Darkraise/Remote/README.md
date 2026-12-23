# Darkraise.Remote

The Remote module is the framework's client for remote hosts: SSH (shells, commands, forwarding), SFTP, Telnet and
raw TCP, written against .NET only, with no package and no native import, and publishable with NativeAOT.

**Status.** The module is being built epic by epic. Its public types today are the root namespace's contracts, which
two or more protocols share:

- `ITerminalChannel`, the endpoint a terminal emulator drives;
- `TerminalSize`, a terminal's size in cells and, optionally, pixels;
- `TerminalExit`, how a session ended: an exit status, a signal name, or neither;
- `RemoteEndpoint`, a host and a port from 1 to 65535;
- `RemoteException` and the five exceptions derived from it: `RemoteConnectionException`,
  `RemoteProtocolException`, `RemoteHostKeyException`, `RemoteAuthenticationException` and `RemoteTimeoutException`.

Beside them it holds the cryptography the protocols need and .NET 10 lacks, all of it internal (Cryptography below). No
protocol or parser code exists yet, so nothing uses that cryptography but its tests. Every public type carries
`[Experimental("DRREMOTE001")]`, so a project that uses the module adds `DRREMOTE001` to its `NoWarn`. The sections
from Algorithm policy to Untrusted text, secrets and diagnostics state rules the module is built to; apart from the
cryptography, the code they bind arrives with later epics.

## Layers

Everything is under `src/Darkraise/Remote`, namespace by folder. Only the first two rows hold types today.

| Namespace | Holds | May reference, besides the BCL and `Darkraise.Logging` |
|---|---|---|
| `Darkraise.Remote` | what two or more protocols share: the terminal endpoint, `RemoteEndpoint`, the exception family, and later the limits and the secret type | nothing |
| `Darkraise.Remote.Cryptography` | the internal kernels and their constant-time helpers; no public type | nothing, and not `Darkraise.Logging` |
| `Darkraise.Remote.Connections` | resolving and connecting: name resolution, the TCP connect, the SOCKS5 and HTTP CONNECT clients, the abstract `ConnectionRoute` and its direct and proxy routes | root |
| `Darkraise.Remote.Ssh.Transport` | packets, key exchange, ciphers, rekeying, keep-alive, the packet seam, `SshAlgorithms` and the members that name an algorithm | root, `Cryptography`, `Connections`, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Keys` | public and private key types, key file parsers, signatures, certificates, the host key verifier contract | root, `Cryptography` |
| `Darkraise.Remote.Ssh.KnownHosts` | the `known_hosts` store and the built-in verifier | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Agent` | the agent protocol client | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Authentication` | the authentication methods | root, `Ssh.Transport`, `Ssh.Keys`, `Ssh.Agent` |
| `Darkraise.Remote.Ssh.Channels` | the channel multiplexer and flow control | root, `Ssh.Transport` |
| `Darkraise.Remote.Ssh.Forwarding` | forwards and the SOCKS5 listener | root, `Ssh.Channels`, `Connections` |
| `Darkraise.Remote.Ssh.Configuration` | the `ssh_config` parser; it produces plain data | root |
| `Darkraise.Remote.Ssh` | the public face: `SshConnection`, its options, sessions, the resolver from `ssh_config` data to options | every `Ssh.*` row, root, `Connections` |
| `Darkraise.Remote.Sftp` | the SFTP client, transfers, the remote file system | root, `Ssh` |
| `Darkraise.Remote.Telnet` | the Telnet and raw TCP endpoints | root, `Connections` |

Rules the table implies, each checked by a guard rule below:

- A namespace references only what its row lists, and itself. The lists are complete as written: a row does not
  inherit what the rows it lists may reference, so `Ssh.Authentication` reaches no kernel although `Ssh.Transport`
  does. A sub-namespace takes its parent's row.
- `Cryptography` references nothing else in the module and nothing references it but `Ssh.Transport` and
  `Ssh.Keys`. It has no public type: an application gets cryptography from .NET, not from this module.
- `Telnet` and the `Ssh` rows never reference each other, and nothing references `Sftp`: an application that uses
  only Telnet reaches no SSH code, and the trimmer drops the rest.
- The module references nothing else in core but `Darkraise.Logging`, which every row but `Cryptography` may use
  (a kernel logs nothing): not `Darkraise.Net`, `Darkraise.IO` or `Darkraise.DependencyInjection`.
- Every public type of the module carries `[Experimental("DRREMOTE001")]` until the module's API is declared
  stable.

`Ssh.Transport` hands decrypted packet payloads to the layers above it, and takes payloads from them, through one
internal interface (the packet seam). `Ssh.Authentication` and `Ssh.Channels` use only that interface, and SFTP
reaches the transport only through a channel, so their tests and fuzz targets supply an in-memory implementation of
it and no test-only cipher exists in the module.

## Reading a terminal channel

`ITerminalChannel` is what a terminal emulator drives, whatever is at the other end: an SSH shell, a Telnet
session, a raw TCP session or a serial port. Reading into the caller's buffer is the shape that costs no
allocation per read. The rules every implementer keeps:

- `ReadAsync` returns 0 only at an orderly end of output. When the link fails, output already received is
  returned first; once it is drained `ReadAsync` throws the `RemoteException` that names the cause, on that call
  and every later one, and `Completion` faults with the same exception.
- Output received before the end stays readable after `Completion` has completed: a reader drains until 0 or an
  exception, and does not stop at `Completion`.
- A break is a serial line condition, the Telnet break command and SSH's `break` channel request; a raw TCP session
  has none and `SendBreakAsync` returns false.

A reader therefore drains the channel first and asks how the session ended afterwards:

```csharp
byte[] buffer = new byte[4096];
int read;
while ((read = await channel.ReadAsync(buffer, cancellationToken)) > 0)
    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
return await channel.Completion;
```

`channel` is the `ITerminalChannel`, `output` any `Stream`; the method returns the `TerminalExit`. When the link
fails, the loop has written everything that arrived before the failure and the `RemoteException` leaves through
`ReadAsync`. `tests/Darkraise.Tests/Remote/TerminalChannelSample.cs` runs these lines, and a test fails when they
and this block differ.

## Algorithm policy

`SshAlgorithms` is two named profiles and a way to build a list from the algorithms the module implements; an
algorithm is named by a member, never by a string the module might not know.

- **`Modern`**, the default. Key exchange: `mlkem768x25519-sha256`, `curve25519-sha256` and its older name
  `curve25519-sha256@libssh.org`, `ecdh-sha2-nistp256/384/521`. Host keys and signatures: `ssh-ed25519`,
  `ecdsa-sha2-nistp256/384/521`, `rsa-sha2-512`, `rsa-sha2-256`. Ciphers: `aes256-gcm@openssh.com`,
  `aes128-gcm@openssh.com`, `chacha20-poly1305@openssh.com`, then `aes256-ctr` and `aes128-ctr` with
  `hmac-sha2-512-etm@openssh.com` or `hmac-sha2-256-etm@openssh.com`. AES-GCM leads where the processor has AES
  instructions, ChaCha20 otherwise. The transport epic fixes the final order inside this list. `Modern` is narrower
  than OpenSSH's default lists. Left out, with the reason: finite-field Diffie-Hellman and MACs that are not
  encrypt-then-MAC (in `Legacy`); `sntrup761x25519-sha512` (a second hand-written lattice kernel for a method
  OpenSSH now ranks below ML-KEM); certificate and security-key host key algorithms (added with certificates);
  `ssh-mldsa44-ed25519` (no consumer yet); `aes192-ctr` (every server that offers it offers the 128- or 256-bit
  one); the UMAC MACs (one more hand-written kernel); `hmac-sha1-etm@openssh.com` (SHA-1, in `Legacy`). A server
  that needs one of these fails with a `RemoteProtocolException` naming both lists until the epic that adds it.
- **`Legacy`**, opt-in per connection, never a global switch: what the interoperability run shows old gear needs
  (finite-field Diffie-Hellman groups 14, 16 and 18, MACs that are not encrypt-then-MAC, `ssh-rsa` with SHA-1).
  Its list is fixed by its epic, from servers it actually tests.
- **Strict key exchange** is offered always and enforced whenever the server offers it. Without it,
  `chacha20-poly1305@openssh.com` is not negotiated (the Terrapin attack, CVE-2023-48795).
- **Never offered or negotiated by a connection** (the never-implemented list): SSH protocol 1; the `none` cipher
  and MAC; CBC ciphers; RC4; 3DES; DSA; MD5-based MACs; compression; GSSAPI; host-based authentication. Recent
  client vulnerabilities cluster in exactly these, and OpenSSH has removed or disabled most of them. An epic that
  needs one amends this list in its own design. Decrypting a key file is not negotiation: AES-256-CBC inside a
  PuTTY key file is outside this list, and whether traditional encrypted PEM files, whose key derivation is MD5,
  are read is decided by the key file epic through RG6's allow list.
- **A configuration file never weakens a connection silently.** The `ssh_config` parser returns every directive it
  did not apply, with its file and line; the resolver in `Darkraise.Remote.Ssh`, which turns the parser's plain
  data into connection options, maps algorithm names to members and reports a name it does not know. The module
  starts no process, so `ProxyCommand` and `Match exec` are never applied. The resolver fails when a directive of
  a security-relevant set was not applied (how the host is reached, which algorithms are allowed, how its key is
  checked), unless the application says to go on.

## Cryptography

- **The BCL first.** `AesGcm`, `ECDiffieHellman`, `ECDsa`, `RSA`, the SHA-2 and HMAC types, `RandomNumberGenerator`
  and `MLKem` where `MLKem.IsSupported` are used as they are. ECDSA and RSA are never hand-written: nonce
  generation stays with the platform (PuTTY's CVE-2024-31497 is the lesson).
- **Hand-written, internal, in `Darkraise.Remote.Cryptography`:** X25519, Ed25519, ChaCha20, Poly1305, AES-CTR as
  a wrapper over the built-in AES, ML-KEM-768 with the SHA-3 and SHAKE functions under it (macOS has none of them,
  and OpenSSL before 3.3 cannot read SHAKE in pieces), finite-field Diffie-Hellman in groups 14, 16 and 18
  (RFC 3526) over a modular exponentiation that takes any odd modulus of 1,024 to 8,192 bits, bcrypt-pbkdf for
  OpenSSH key files, and Argon2 with BLAKE2b for PuTTY's. When a runtime gains one of these (X25519 is announced for
  .NET 11), the kernel defers to it where it is supported.
- **Constant time.** No branch and no table index depends on a secret in the curve arithmetic, ChaCha20, Poly1305,
  ML-KEM or the modular exponentiation. The key derivations cannot promise that: bcrypt indexes Blowfish's S-boxes
  with secret values, and Argon2d, and Argon2id after the first half of its first pass, choose the blocks they read
  by what the memory holds. These two run on the passphrase of a key file, on the machine that holds the file, and
  nothing else may use them. Tags and MACs are compared with `CryptographicOperations.FixedTimeEquals` before the
  payload is touched.
- **Secrets are cleared.** Keys and intermediate secrets are cleared with `CryptographicOperations.ZeroMemory`, and an
  array in which a kernel keeps one is pinned, because a garbage collection that moved it would leave a copy. One key
  is out of reach: on Windows `MLKem.Dispose` leaves the native key to the finalizer, so `MlKem768KeyPair.Dispose`
  drops its reference and the key goes with a later garbage collection.
- **Each kernel is proved by every one of these four that exists for it, and by no fewer than two,** because a
  verifier that accepts a malformed signature passes every test against an honest server:
  - known-answer tests from its specification (RFC 7748, RFC 8032, RFC 8439, FIPS 197 with SP 800-38A, FIPS 202,
    FIPS 203 with the vectors of NIST's ACVP server, RFC 7693, RFC 9106, and OpenBSD's test suite for bcrypt-pbkdf),
    and for the finite-field groups the primes computed from RFC 3526's formulas;
  - the Project Wycheproof vector sets for X25519, Ed25519, ChaCha20-Poly1305 and ML-KEM, which hold the cases the
    specifications' own vectors lack (low-order and non-canonical points, a non-canonical `S`, carry edges), kept
    as test assets with their notice. An all-zero X25519 result and an Ed25519 signature whose `S` is not below the
    group order are rejected;
  - a cross-check against the platform wherever the running platform has the same function: the ChaCha20 and
    Poly1305 kernels composed as the standard AEAD must equal `ChaCha20Poly1305`; managed ML-KEM must interoperate
    with `MLKem`, and its hashes must equal the platform's SHA-3 and SHAKE; AES-CTR must equal a counter mode built
    block by block; the modular exponentiation must equal `BigInteger.ModPow`; X25519 must equal the runtime's own
    type once a runtime has one. Where the platform lacks the function, as macOS lacks `MLKem`, the cross-check is a
    skipped test;
  - a differential test against OpenSSH in the CI matrix for what the platform cannot check: signatures made by
    the Ed25519 kernel verify with `ssh-keygen -Y verify` and signatures made by `ssh-keygen -Y sign` verify with
    the kernel, and an altered signature is rejected by both; a key file that `ssh-keygen` encrypted opens with the
    key bcrypt-pbkdf derives; X25519 will be exercised by every key exchange of the behaviour suite, once there is a
    transport to make one. Without an `ssh-keygen` on the PATH these are skipped tests.

  BLAKE2b and Argon2 have only the first of the four, because neither .NET nor OpenSSH has them. Their second proof is
  the answers of other implementations: CPython's `hashlib` for BLAKE2b, the reference implementation and OpenSSL for
  Argon2.
- **Constant time is reviewed, not assumed.** The review of a change names, for each kernel it touches, every line
  where a secret could reach a branch, a table index or a variable-time instruction.
- **Vector kernels follow the existing SIMD rule** (`SimdGuardTests`): a scalar path, a 128-bit twin for every
  wider path, each width exercised by the NativeAOT check app. `Cryptography` may not reference
  `Darkraise.Imaging.Pixels.SimdSupport`, so the kernels read the acceleration flags through a probe of their own,
  `KernelAcceleration`. ChaCha20 has a 128-bit and a 256-bit path and Poly1305 a 128-bit one; the other kernels are
  scalar.

## Bounded input

`RemoteLimits` will hold a cap for every quantity a peer or a file controls: the identification line and the lines
before it, packet length, name-list length, the number of channels, channel packet size (zero included), SFTP
message length, directory entry counts, key file size, and line lengths of `known_hosts` and `ssh_config`. Each
default is documented with the value the reference implementation uses (OpenSSH accepts packets and SFTP messages
up to 256 KiB). The rules:

- no buffer is sized from a peer's number before that number is checked against its limit;
- a breach ends the connection with `RemoteProtocolException` naming the limit, never with an out-of-memory or an
  index error;
- every namespace that parses peer or file bytes registers a fuzz target (guard rule RG8).

## Buffers and throughput

- One receive loop per connection reads into a pooled buffer and decrypts in place. Channel data is copied once,
  into the channel's receive buffer, and once more into the caller's.
- The receive loop never waits for a channel's reader: a peer cannot send more than the window it was given, so a
  slow reader stalls only its own channel.
- A channel's window starts at OpenSSH's 2 MiB and grows while its reader keeps up, to a cap in `RemoteLimits`;
  SFTP keeps up to 64 requests of 32 KiB in flight and adopts the sizes a server announces with
  `limits@openssh.com`. Window and pipeline depth grow together, since a fixed window caps throughput at window
  size divided by round-trip time.
- Sends go through one writer per connection; a keystroke is one packet, sent at once (`NoDelay`), with no
  allocation. The writer serves channels in turn, one packet each, so a keystroke waits behind at most one packet
  of each other channel, never behind a queued transfer.
- The receive loop never awaits the socket either. What it must send itself (window adjustments, key exchange
  replies, answers to global requests and to `ping@openssh.com`, channel-open failures) goes into the writer's
  queue, and the replies owed to a peer that has stopped reading are capped in `RemoteLimits`; a breach ends the
  connection with `RemoteProtocolException`.
- Data a peer sends beyond the window it was given is never buffered.
- What a connection buffers for receive is at most the sum of its channels' windows. `RemoteLimits` caps the
  channel count, the window of one channel and that sum; windows stop growing at the sum's cap, and the same cap
  holds at a channel's opening.
- Rekeying is transparent to channels: writes wait, reads continue. A key exchange the peer does not finish
  within the rekey deadline ends the connection with `RemoteTimeoutException`.

## Failure model

One exception family, as in the data module:

| Type | Raised when | `IsTransient` |
|---|---|---|
| `RemoteException` | the base; carries `IsTransient`: the same call, unchanged, may succeed later | |
| `RemoteConnectionException` | name resolution, connect, a proxy's refusal, a lost link, a disconnect the server sent (its reason code and its message, escaped, are carried) | true, but by reason code for a server's disconnect, and for a proxy's refusal only when the proxy says that it could not reach the host |
| `RemoteProtocolException` | the peer broke the protocol or a limit, or no algorithm could be agreed (both lists named) | false |
| `RemoteHostKeyException` | the verifier rejected the key; carries the context | false |
| `RemoteAuthenticationException` | every method was refused, or the server disconnected during authentication; carries each attempt made (the method, and the key's fingerprint for a key) and the methods the server still accepted. Also a proxy that did not take the login, or wants one that there is not: `Endpoint` is the proxy then | false |
| `RemoteTimeoutException` | a connect, authentication, rekey or keep-alive deadline passed; names the phase | true |

A server that disconnects during authentication, as one does when an agent offers more keys than it allows, is an
authentication failure with the attempts made so far, not a lost link.

Today each of the six types carries a message, an optional inner exception, `Endpoint` (the `RemoteEndpoint` it
concerns, when there is one) and `IsTransient`. `IsTransient` is fixed by the type for four of them, as the table
says, and given to the constructor of `RemoteException` and `RemoteConnectionException`, whose constructors are
public because the Windows half throws them too; the other four have internal constructors. The root namespace may
reference no protocol namespace, so what the table says a type carries beyond that (a disconnect's reason code and
message, the attempts made, the host key's context, the phase) is added by the epic that first throws it, as
members of plain types or on a derived type in its own namespace.

Protocol-specific types derive from these (an SFTP status, a refused channel). An answer that is part of normal use
is a return value, never an exception: a refused authentication method moves on to the next, and "no such file" has
a `Try` form. Cancellation surfaces as `OperationCanceledException`. Invalid options throw `ArgumentException` or
`InvalidOperationException` before any I/O.

## Lifetimes and concurrency

- An `SshConnection` owns its stream and its receive loop. Disposing it fails every channel, forward and SFTP
  client on it with `RemoteConnectionException`, and closes connections routed through it.
- A channel is owned by whoever opened it. One reader and one writer may use it at the same time, which is what a
  terminal does; concurrent writers are serialized; any number of channels run concurrently.
- A connection is not pooled or shared behind the application's back: sharing one transport among many sessions is
  the application opening many channels on one `SshConnection`.

## Untrusted text, secrets and diagnostics

- Text a peer supplies (the identification string, banners, disconnect and SFTP status messages,
  keyboard-interactive prompts, file names) is data. Before it enters a log line or an exception message its
  control characters are escaped, by `RemoteText.Escape`, a helper of the module's own (the module may not reference
  `Darkraise.Data`, whose internal `LogText` does the same for server messages). An application that shows it in a
  terminal gets it through a member documented as untrusted, and passes it through the same helper, which is public
  for that and can keep the line breaks of a banner.
- A password, passphrase or private key never crosses the public API as a `string`. The root namespace will hold
  one secret type that owns a buffer and clears it on disposal; callbacks hand secrets over in it. Nothing logs it.
- What is logged is fixed here, so that a trace never becomes the place a secret leaks. Information: connected (the
  endpoint, the server's identification, the negotiated algorithms), authenticated (the method), closed (the
  cause). Warning: an unanswered keep-alive, a `Legacy` algorithm negotiated, a limit breached, a host key that
  could not be stored. Debug: the start and the end of each phase (resolve, connect, identification, key exchange
  with both algorithm lists, the wait for the verifier, each authentication attempt with its method, key
  fingerprint and outcome, a rekey), a channel opened or closed, a window reaching zero. Trace: the type and
  length of each packet. Payload bytes and secrets are logged at no level.
- A connect in progress reports its phase to the application through a callback in the options, so a caller that
  logs nothing can still say where a stalled connect stands.

## Guard rules

`tests/Darkraise.Tests/Remote/Guards` holds the rules as tests. RG1 to RG6 run through the data module's
`GuardScanner` (`tests/Darkraise.Tests/Data/Guards`), given the Remote module's values by
`RemoteGuardRules.Production`: over `Darkraise.dll` filtered to `Darkraise.Remote` and below, where they must find
nothing, and over fixture types under `Darkraise.Tests.Remote.Guards.Fixtures` that each break one rule or come
close without breaking it.

| Rule | Test class |
|---|---|
| RG1. No reference to `System.Reflection.Emit`, `Type.MakeGenericType`, `MethodInfo.MakeGenericMethod`, `Activator.CreateInstance(Type, …)`, `Type.GetType(string, …)` or the `Compile` members of expression trees; no allow list | `RemoteMemberRuleTests` |
| RG2. The reflection invoke members (`PropertyInfo.GetValue` and `SetValue`, `FieldInfo.SetValue`, `MethodBase.Invoke`, `ConstructorInfo.Invoke`, `MethodInvoker.Invoke`, `ConstructorInvoker.Invoke`, `Delegate.DynamicInvoke`, `Type.InvokeMember`) only from the types on an allow list | `RemoteMemberRuleTests` |
| RG3. `UnconditionalSuppressMessage` only on the members on an allow list | `RemoteMemberRuleTests` |
| RG4. The layer table above, in every position metadata can hold a type | `RemoteLayerRuleTests` |
| RG5. Every top-level public type carries `[Experimental("DRREMOTE001")]`; no public type is declared in `Darkraise.Remote.Cryptography` | `RemoteSurfaceRuleTests` |
| RG6. No reference to `DSA` and its subclasses, `MD5`, `HMACMD5`, `TripleDES`, `DES`, `RC2` or any type of `System.IO.Compression`, except from the types on an allow list, each with its reason | `RemoteSurfaceRuleTests` |
| RG7. Every `.cs` file under `src/Darkraise/Remote` declares exactly one namespace, file-scoped, `Darkraise.Remote` or one that starts with `Darkraise.Remote.` | `RemoteNamespaceGuardTests` |
| RG8. Each of the eleven parsing namespaces (`Connections`, `Ssh.Transport`, `Ssh.Keys`, `Ssh.KnownHosts`, `Ssh.Agent`, `Ssh.Authentication`, `Ssh.Channels`, `Ssh.Forwarding`, `Ssh.Configuration`, `Sftp`, `Telnet`) that holds a type, a type in a sub-namespace counting for its parent, has a fuzz target of its own in `FuzzTargets.All`, whose id starts with `remote-`, the namespace in lower case with its dots as hyphens, and `-` (`remote-ssh-transport-`), and that target's asset `fuzz.<id>` is in the verification register | `RemoteFuzzGuardTests` |

`RemoteModuleGuardTests` runs RG1 to RG6 over the module itself, asserts that the scan saw
`Darkraise.Remote.RemoteException` (a typo in the root would otherwise pass forever) and pins the lists.

RG8 asks only the namespaces on its list, so `RemoteFuzzGuardTests` also fails for a namespace of the module that
nobody has classified: each one is the root, a parsing namespace or under one, `Cryptography` or under it, or `Ssh`
itself. A new namespace, such as another child of `Ssh`, is added to `RemoteFuzzRule` before it holds a type.

The lists are edited in `RemoteGuardRules.Production` (`tests/Darkraise.Tests/Remote/Guards/RemoteGuardRules.cs`):
`InvokeAllowed` for RG2, `SuppressAllowed` for RG3 and `FrameworkAllowed` for RG6, each entry with its reason. All
three are empty today, and RG1 has none.

The whole of `Darkraise.dll` is also held to the shared framework by the data module's rule G7, to no native import
by `CorePortabilityTests`, and to zero warnings by the core build.

Known limit: RG6 sees types, not modes. A CBC cipher is `Aes` with a mode, which no metadata scan can tell from
counter mode; that part of the never-implemented list is left to the transport epic's negotiation tests and to
review. RG6 does not see an algorithm named by value either: `IncrementalHash.CreateHash(HashAlgorithmName.MD5)`,
and every other member that takes a `HashAlgorithmName`, references neither `MD5` nor `HMACMD5`, so MD5 reached that
way is left to the key file and transport epics' tests and to review as well.

## Testing

Where each kind of test goes:

- **Unit and protocol tests** go to `tests/Darkraise.Core.Tests/Remote`, on `Darkraise.Testing`, so they run under
  the JIT and as the NativeAOT binary `darkraise-core-tests` on every push. A protocol test drives the module
  against a scripted peer and needs no network.
- **Published vectors** for the kernels are extracts under `tests/assets/verification/remote-vectors`, whose README
  names each origin and says how a case reads; `python3 tools/remote/vectors.py` writes them from pinned originals, and
  `--check` compares them with their recorded hashes.
- **The NativeAOT check app** (`tests/Darkraise.AotTests`) checks the root namespace's types and the kernels, each
  kernel on a known answer and the vector kernels at every width, and nothing else of this module.
- **Behaviour tests** run the module against real servers. Each is an ordinary theory of the same host, in
  `Darkraise.Tests.Remote.Behaviour`, with the trait `Category=RemoteServer`, the collection `RemoteServers` and one
  row per announced server; with no server announced it has the one placeholder row `(none)`, which skips.
- **Guards and the README sample** stay in `tests/Darkraise.Tests/Remote` (Guard rules above).
- **The support project** `tests/Darkraise.Remote.Testing` reads the announced servers (`RemoteServers`,
  `RemoteAnnouncement`, `RemoteServer`) and a server's identification line (`ServerProbe`); the transport epic adds
  its scripted peers and the grant of the core library's internals.

The servers are three SSH daemons in containers, defined by `tools/remote/compose.yml` and built from pinned upstream
tarballs on one pinned Debian base, each with its release's default algorithm lists: OpenSSH 10.6p2
(`openssh-10.6`), OpenSSH 8.9p1 (`openssh-8.9`, before the post-quantum default and strict key exchange) and
Dropbear 2026.94 (`dropbear-2026.94`). `python3 tools/remote/servers.py up` builds and starts them, proves each with
OpenSSH's own client by key and by password, and writes the servers file. They run only in the Linux CI job, on a push
of a branch whose name starts with `feat/remote`; Windows and macOS skip them until the transport epic has a client to
run there. `tools/remote/offers.json` records what each server offers (key exchange, host key, cipher and MAC lists,
strict key exchange), read by `ssh-audit` and checked on every such push.

Two variables announce the servers to the tests. `DARKRAISE_REMOTE_SERVERS` names the servers file and
`DARKRAISE_REMOTE_REQUIRE` the comma-separated ids that must be in it. With neither set the behaviour tests skip
with `no remote server announced (DARKRAISE_REMOTE_SERVERS)`; with either set, a missing or unreadable file or a
required id that is absent fails them.

The gates of `docs/dforge/gates.md` hold the module to its rules: gate 5's push run carries the guard rules, the
behaviour tests under the JIT and natively with matching counts, the comparison with the record, and the client audit
and the Terrapin scan (of OpenSSH's client as a stand-in until the transport epic swaps in the module's); gate 4 is the
fuzz floor of each parsing namespace's target; gates 7 and 8 name what a Remote parser and a new entry point must
show; gate 19, "Remote review", is what no guard reads (constant time, secrets, escaping, host key decisions, named
algorithms, the Windows half's rules).

## Design

`docs/dforge/specs/2026-12-07-remote-module-design.md`

Test servers, the behaviour suite and the Remote gates: `docs/dforge/specs/2026-12-09-remote-test-servers-design.md`
