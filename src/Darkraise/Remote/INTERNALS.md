# Inside Darkraise.Remote

This page is for whoever changes the module. For whoever uses it there is the [README](README.md).

## Layers

Everything is under `src/Darkraise/Remote`, namespace by folder.

| Namespace | Holds | May reference, besides the BCL and `Darkraise.Logging` |
|---|---|---|
| `Darkraise.Remote` | what two or more protocols share: the terminal endpoint, `RemoteEndpoint`, the exception family, the limits, the secret type, `IRemoteSecretStore` (the contract of a store for secrets, which no part of the module calls), the escaping of text, and internal helpers for bytes, deadlines and log lines | nothing |
| `Darkraise.Remote.Cryptography` | the internal kernels and their constant-time helpers; no public type | nothing, and not `Darkraise.Logging` |
| `Darkraise.Remote.Connections` | resolving and connecting: name resolution, the TCP connect, the SOCKS5 and HTTP CONNECT clients, the abstract `ConnectionRoute` and its direct and proxy routes | root |
| `Darkraise.Remote.Ssh.Transport` | packets, key exchange, ciphers, rekeying, keep-alive, the packet seam, `SshAlgorithms` and the members that name an algorithm | root, `Cryptography`, `Connections`, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Keys` | public and private key types, certificates, key file parsers, signatures, the host key verifier contract | root, `Cryptography` |
| `Darkraise.Remote.Ssh.KnownHosts` | the `known_hosts` store and the built-in verifier | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Agent` | the agent protocol client | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Authentication` | the authentication methods | root, `Ssh.Transport`, `Ssh.Keys`, `Ssh.Agent` |
| `Darkraise.Remote.Ssh.Channels` | the channel multiplexer and flow control | root, `Ssh.Transport` |
| `Darkraise.Remote.Ssh.Forwarding` | forwards and the SOCKS5 listener | root, `Ssh.Channels`, `Connections` |
| `Darkraise.Remote.Ssh.Configuration` | the `ssh_config` parser; it produces plain data | root |
| `Darkraise.Remote.Ssh` | the public face: `SshConnection`, its options and sessions | every `Ssh.*` row, root, `Connections` |
| `Darkraise.Remote.Sftp` | the SFTP client, transfers, the remote file system | root, `Ssh` |
| `Darkraise.Remote.Telnet` | the Telnet and raw TCP endpoints | root, `Connections` |

Rules the table implies, each checked by a guard rule below:

- A namespace references only what its row lists, and itself. The lists are complete as written: a row does not
  inherit what the rows it lists may reference, so `Ssh.Authentication` reaches no kernel although `Ssh.Transport`
  does. A sub-namespace takes its parent's row.
- `Cryptography` references nothing else in the module and nothing references it but `Ssh.Transport` and
  `Ssh.Keys`. It has no public type: an application gets cryptography from .NET, not from this module.
- `Telnet` and the `Ssh` rows never reference each other, and nothing references `Sftp`, so the trimmer drops the SSH
  code from an application that uses only Telnet.
- The module references nothing else in core but `Darkraise.Logging`, which every row but `Cryptography` may use
  (a kernel logs nothing): not `Darkraise.Net`, `Darkraise.IO` or `Darkraise.DependencyInjection`.
- Every public type of the module carries `[Experimental("DRREMOTE001")]`.

`Ssh.Transport` hands decrypted packet payloads to the layers above it, and takes payloads from them, through one
internal interface, the packet seam (`ISshPacketLink`). `Ssh.Authentication` and `Ssh.Channels` use only that interface,
so their tests and fuzz targets supply an in-memory implementation of it, and no test-only cipher exists in the module.

The root namespace may reference no protocol namespace. So what a failure carries of one protocol, such as the attempts
of a login, is on a derived type in that protocol's namespace. `RemoteException`, `RemoteConnectionException`,
`RemoteProtocolException` and `RemoteTimeoutException` have public constructors, because a route that an application
writes throws them too. The other two have internal ones.

## Cryptography

- **The BCL first.** `AesGcm`, `ECDiffieHellman`, `ECDsa`, `RSA`, the SHA-2 and HMAC types, `RandomNumberGenerator`
  and `MLKem` where `MLKem.IsSupported` are used as they are. ECDSA and RSA are never hand-written: nonce
  generation stays with the platform (PuTTY's CVE-2024-31497 is the lesson).
- **Hand-written, internal, in `Darkraise.Remote.Cryptography`:** X25519, Ed25519, ChaCha20, Poly1305, AES-CTR as
  a wrapper over the built-in AES, ML-KEM-768 with the SHA-3 and SHAKE functions under it (macOS has none of them,
  and OpenSSL before 3.3 cannot read SHAKE in pieces), finite-field Diffie-Hellman in groups 14, 16 and 18
  (RFC 3526) or in a group of 2,048 to 8,192 bits that the server names (RFC 4419), over a modular exponentiation
  that takes any odd modulus of 1,024 to 8,192 bits, bcrypt-pbkdf for OpenSSH key files, and Argon2 with BLAKE2b for
  PuTTY's. When a runtime gains one of these (X25519 is announced for .NET 11), the kernel defers to it where it is
  supported.
- **Constant time.** No branch and no table index depends on a secret in the curve arithmetic, ChaCha20, Poly1305,
  ML-KEM or the modular exponentiation. The key derivations cannot promise that: bcrypt indexes Blowfish's S-boxes
  with secret values, and Argon2d, and Argon2id after the first half of its first pass, choose the blocks they read
  by what the memory holds. These two run on the passphrase of a key file, on the machine that holds the file, and
  nothing else may use them. Tags and MACs are compared with `CryptographicOperations.FixedTimeEquals` before a byte
  of the payload is used. With encrypt-and-MAC, which `Legacy` alone has, the packet has been decrypted by then, and
  only its length read.
- **Secrets are cleared.** Keys and intermediate secrets are cleared with `CryptographicOperations.ZeroMemory`, and an
  array in which a kernel keeps one is pinned, because a garbage collection that moved it would leave a copy. One key
  is out of reach: on Windows `MLKem.Dispose` leaves the native key to the finalizer, so `MlKem768KeyPair.Dispose`
  drops its reference and the key goes with a later garbage collection.
- **Each kernel is proved by every one of these four that exists for it, and by no fewer than two,** because a
  verifier that accepts a malformed signature passes every test against an honest server:
  - known-answer tests from its specification (RFC 7748, RFC 8032, RFC 8439, FIPS 197 with SP 800-38A, FIPS 202,
    FIPS 203 with the vectors of NIST's ACVP server, RFC 7693, RFC 9106, and OpenBSD's test suite for bcrypt-pbkdf),
    and for the finite-field groups the primes computed from RFC 3526's formulas and the test data of RFC 5114;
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
    key bcrypt-pbkdf derives; the key exchanges with the test servers exercise X25519 and ML-KEM. Without an
    `ssh-keygen` on the PATH the tests that need it are skipped.

  BLAKE2b and Argon2 have only the first of the four, because neither .NET nor OpenSSH has them. Their second proof is
  the answers of other implementations: CPython's `hashlib` for BLAKE2b, the reference implementation and OpenSSL for
  Argon2.
- **Constant time is reviewed, not assumed.** The review of a change names, for each kernel it touches, every line
  where a secret could reach a branch, a table index or a variable-time instruction.
- **Vector kernels follow the existing SIMD rule** (`SimdGuardTests`): a scalar path, a 128-bit twin for every
  wider path, each width exercised by the NativeAOT check app. `Cryptography` may not reference
  `Darkraise.Imaging.Pixels.SimdSupport`, so the kernels read the acceleration flags through a probe of their own,
  `KernelAcceleration`. ChaCha20 has a 128-bit and a 256-bit path and Poly1305 a 128-bit one; the other kernels are
  scalar. A NativeAOT build at the default instruction set has the 128-bit paths alone.

## Buffers and throughput

- One receive loop per connection reads into a pooled buffer and decrypts in place. Channel data is copied once, into
  the channel's receive buffer, and once more into the caller's.
- The receive loop never waits for a channel's reader: a server cannot send more than the window it was given, so a slow
  reader stalls only its own channel.
- A layer that takes a channel's data on the receive loop, without a buffer between them, gives it an `IRemoteByteSink`.
  After the channel's disposal one call that the loop was about to make may still begin, so a sink that lets go of
  something looks at a mark of its own first.
- All sends go through one writer per connection, which serves the channels in turn, one packet each. It gathers what is
  waiting into one output buffer of up to four packets (132 KiB) and writes that at once, because room for two packets
  halves the throughput. So a keystroke waits behind at most one output buffer (four packets) and one packet of each
  other channel, never behind the rest of a queued transfer. When nothing else is waiting it is one packet, sent at once
  (`NoDelay`), without an allocation.
- The receive loop never awaits the socket either. What it must send itself (window adjustments, key exchange replies,
  answers to global requests and to `ping@openssh.com`, refused channels) goes into the writer's queue. The replies owed
  to a server that has stopped reading are capped by `MaxPendingReplies`.
- Rekeying is transparent to channels: writes wait, reads continue.

**The window of a channel** is what the server may send before somebody has read it.

- It is topped up when a quarter of it has been consumed, so the server does not wait while the reader keeps up. Both
  outputs of a command share it. Output that nobody wants is dropped and counts as consumed.
- It doubles, up to `MaxChannelWindow`, when half of it was consumed within two of the smallest round trips seen and the
  reader had been waiting for data. A window carries no more than its size in one round trip, so this is what makes a
  long way fast. A reader that lags has a full buffer already and gets no larger one.
- Data beyond the window is never buffered: it ends the connection with a `RemoteProtocolException`.

**The windows of a connection** never add up to more than `MaxTotalWindow`. A window that was granted cannot be taken
back, so room is kept for the channels that are still to come. With P = `MaxChannelPacketLength`, N = `MaxChannels`, T =
`MaxTotalWindow`, n open channels and S the sum of their windows:

- a channel opens with the smaller of `InitialChannelWindow` and T − S − P·(N − n − 1), which is never below P. So only
  `MaxChannels` refuses one, however far the others have grown;
- a window grows only while S stays within T − P·(N − n), and while what all windows hold above `InitialChannelWindow`
  stays within T/2;
- a channel leaves n and S when both sides have closed it and what it had received was read or dropped.

**A Telnet or a raw TCP session** has a receive loop and a send loop of its own, and no window:

- The receive loop reads up to 16 KiB at a time, whether or not the application reads, so that a dead link and a
  change of the mode show at once. With 256 KiB unread it stops until half of them are read, and TCP holds up the far
  end meanwhile. In the second after a write has failed it takes in up to 16 MiB, so that what the far end had sent
  before it went is not lost.
- What is written gathers in a buffer of 64 KiB while the one before it leaves, and a longer write waits for room. A
  size, a break and a command wait for nobody: they go out between two pieces of such a write. The answers that a
  server asks for come on top, capped by `MaxPendingReplies`.
- A read and a key that is typed allocate nothing once the session is warm.

**An SFTP transfer** has a window of its own beside that of its channel: the bytes that it has asked for and not used
yet, or sent and not seen acknowledged. A tree has one for all its files, and so has each open stream.

- It starts at 2 MiB, which is 64 requests of 32 KiB, or 8 of the 255 KiB that OpenSSH's server gives and takes at a
  time. It doubles, up to `MaxTransferWindow`, when all of it came back within two round trips while the transfer was
  short of room. So the distance to a server does not slow a transfer down, and on a slow line a listing beside it waits
  for no more than 2 MiB.
- The client has no window for all of its transfers, because a stream that the application has stopped reading would
  hold up the others.
- An answer keeps its share of the window until its bytes were written. So a slow disk slows the server down, and never
  the receive loop. What the server has acknowledged holds none, so an upload whose source stands still holds up nobody.
- Whoever holds an answer asks for more only where there is room at once. Files on one window that each held a part of
  it while they waited for more would wait for each other for good.
- Messages of up to 4 KiB that wait together leave in one write of at most 32 KiB. Two writes are under way at a time,
  so that the channel goes from one to the next without waiting for a thread of this side.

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
`InvokeAllowed` for RG2, `SuppressAllowed` for RG3 and `FrameworkAllowed` for RG6, each entry with its reason. RG1 has
none, and those for RG2 and RG3 are empty. The one for RG6 has a single entry: `Ssh.Keys.Parsers.TraditionalPemKey` may
use `MD5`, by which the older encrypted PEM files derive their key. Such a file is only read.

The whole of `Darkraise.dll` is also held to the shared framework by the data module's rule G7, to no native import
by `CorePortabilityTests`, and to zero warnings by the core build.

Known limit: RG6 sees types, not modes. A CBC cipher is `Aes` with a mode, which no metadata scan can tell from counter
mode, and RG6 does not see an algorithm named by value either: `IncrementalHash.CreateHash(HashAlgorithmName.MD5)`, and
every other member that takes a `HashAlgorithmName`, references neither `MD5` nor `HMACMD5`. The tests of the
negotiation hold what a connection offers, and a review holds the rest.

## The public face

`RemoteSurfaceTests` (`tests/Darkraise.Core.Tests/Remote/Surface`) holds every public type to these rules, which
`RemoteSurfaceRules` in the same folder reads from the metadata:

| Rule |
|---|
| S1. A class is sealed, static or abstract. Only the six exceptions of the root namespace are open. |
| S2. A method ends in `Async` exactly when it returns a task or an `IAsyncEnumerable`, and its last parameter is `CancellationToken cancellationToken = default`. Only `IHostKeyVerifier`, which nobody but the module calls, has no default. A task that is a state (`Closed`, `Completion`) is a property. |
| S3. A password, a passphrase or a private key is a `RemoteSecret` or an `SshPrivateKey`, never text or bytes. |
| S4. Collections and bytes are read-only ones: no array, `List` or `IEnumerable`, and no `object`. |
| S5. Every exception is a `RemoteException`. One outside the root namespace is sealed and has a property that says what happened. |
| S6. The properties of `…Options` can be set at any time. Nothing else changes after its construction. |
| S7. The zero of an enum named `…Decision`, `…Answer`, `…Status`, `…State` or `…Outcome` is the harmless member, such as `Reject`. |
| S8. There is no public field and no nested public type. An event is an `EventHandler<T>` on an object with a life of its own. |
| S9. What holds a connection is `IAsyncDisposable`, what holds memory alone `IDisposable`, and nothing is both but a `Stream`. |
| S10. A question to the application is a `Func<TRequest, CancellationToken, ValueTask<T>>`, where the request is one type of the module's own that says who asks, progress an `IProgress<T>`, any other notice an `Action<T>`. There is no public delegate type. |
| S11. Under `Ssh` a name starts with `Ssh`, `HostKey`, `HostCertificate` or `KnownHosts`, under `Sftp` with `Sftp` or `Remote`, under `Telnet` with `Telnet` or `Tcp`. The name of a route ends in `Route`. |

A review holds what no metadata shows. One word stands for one thing: `ConnectAsync` makes a connection, `Open…`
something on it, `Start…` returns what runs, `Run…` its result. What an options type cannot do without is an argument of
its constructor. A test can make whatever a callback receives. The documentation of a member says when it is null, its
unit and default, that a text of the other side is untrusted, and who disposes what.

## Testing

Where each kind of test goes:

- **Unit and protocol tests** go to `tests/Darkraise.Core.Tests/Remote`, on `Darkraise.Testing`, so they run under
  the JIT and as the NativeAOT binary `darkraise-core-tests` on every push. A protocol test drives the module
  against a scripted peer and needs no network. No test speaks to a real Telnet server:
  `Telnet/TelnetTranscriptTests.cs` has what servers in use send, and what a session has to answer.
- **The samples of the [README](README.md)** are the bodies of tests in `tests/Darkraise.Core.Tests/Remote/RemoteReadmeTests.cs`,
  between `// README:<name>` and `// README:end`, run against the scripted server. The one that reads a terminal is in
  `tests/Darkraise.Tests/Remote/TerminalChannelSample.cs`, and the three of Keeping secrets are in
  `SecretStoreSampleTests.cs` beside the first file. A test fails when a block there and its body differ, and when
  a C# block has none. Each block has a heading of its own. The body of Old servers is in
  `tests/Darkraise.Core.Tests/Remote/Ssh/OldServersSampleTests.cs`. The bodies of Certificates and Security keys are in
  `tests/Darkraise.Core.Tests/Remote/Ssh/SshConnectionCertificateTests.cs`. The bodies of the five from Forwarding
  ports to Reading ssh_config are in the test files that the rows of `RemoteReadmeTests` name, and `ReadmeOptionsTests`
  holds the lists of options to the module's own table. The bodies of the two in Telnet and raw TCP are in
  `tests/Darkraise.Core.Tests/Remote/Telnet/TelnetSampleTests.cs`. The whole program of A first program is in
  `FirstProgramTests.cs` beside the first file: its usings and its statements each stand between the markers.
- **The tables of the README** are held to the code by `RemoteDocumentationTests` beside them: the contents list to the
  headings, the namespaces to the public types, the limits to the defaults of `RemoteLimits`. It also asks each
  enumeration that a program reads for the sentence that it may grow, and the pages of the repository for a link here.
- **The support project** `tests/Darkraise.Remote.Testing` reads the announced servers (`RemoteServers`,
  `RemoteAnnouncement`, `RemoteServer`) and holds the doubles, which are granted core's internals: `MemoryDuplex`, two
  joined streams in memory; `ScriptedAgent`, an SSH agent that holds one key; `MemoryPacketLink`, the packet seam
  without cryptography; `TelnetServerPeer`, the server's end of a Telnet session, with its bytes in the notation of
  `TelnetScript`; and `SshServerPeer`, a scripted SSH server for one connection. That server is correct unless its
  options say otherwise, takes a client's breach of the protocol for an error, and is itself checked by OpenSSH's
  client (`OpenSshClientTests`, skipped without `ssh` on the PATH). `SftpServerPeer` is a scripted SFTP server on files
  in memory (`SftpPeerFiles`), alone or as a program of that server. It answers as OpenSSH's does, or with the habits
  of other servers that `SftpServerHabits` names. `SftpServerProcessTests` takes the steps of its tests with an
  installed `sftp-server`, so that the two cannot drift apart.
- **A test that starts an installed program,** `ssh` or `ssh-keygen` say, does it through `LimitedProgram`, which bounds
  how many run at a time, how many there are in all and how long each may take.
- **Published vectors** for the kernels, and whole key files of PuTTY and signatures of security keys for their
  readers, are under `tests/assets/verification/remote-vectors`, whose README names each origin and says how a case
  reads; `python3 tools/remote/vectors.py` writes them from pinned originals, and `--check` compares them with their
  recorded hashes.
- **Fuzz targets** feed each parser what a server, a proxy, an agent or a file could send: `remote-connections-proxies`,
  `remote-telnet-stream`, `remote-ssh-transport-packets`, `remote-ssh-keys-public`, `remote-ssh-keys-private`,
  `remote-ssh-keys-putty`, `remote-ssh-keys-certificate`, `remote-ssh-knownhosts-file`, `remote-ssh-agent-messages`,
  `remote-ssh-configuration-files`, `remote-ssh-forwarding-requests`, `remote-ssh-authentication-messages`,
  `remote-ssh-channels-messages` and `remote-sftp-replies`.
- **The NativeAOT check app** (`tests/Darkraise.AotTests`) checks the root namespace's types and the kernels, each
  kernel on a known answer and the vector kernels at every width, and nothing else of this module.
- **Behaviour tests** run the module's client against real servers: a login by key file, by password, by answering a
  question, by a certificate over each type of key, by the files that PuTTYgen writes and by a security key, in a
  scripted agent and in OpenSSH's own; what a server refuses of these, by the reason in its log; a host that is trusted
  by the authority of its certificate, and one whose certificate does not count; every algorithm that a server shares
  with `Modern`, and each one that `Legacy` adds; an old server, and OpenSSH set up as one; commands with their status
  and both outputs, signals and the size of a terminal; many channels at once and one after another; a tunnel; forwards of every kind, both ways; a login over one jump host and over two; a
  forwarded agent; a connection that is cut and made again, with its forwards; a host that is known from an `ssh_config`
  file; large transfers both ways while the keys are replaced; keep-alive questions; and over SFTP listings, links,
  renames and attributes, 64 MiB each way with the AEAD ciphers, a transfer that is cut off and goes on over a new
  connection, and a tree with odd names. Each is an ordinary theory of the same host, in
  `Darkraise.Tests.Remote.Behaviour`, with the trait `Category=RemoteServer`, the collection `RemoteServers` and one row
  per announced server; with no server announced it has the one placeholder row `(none)`, which skips. A theory about
  certificates has rows for the OpenSSH servers alone (`AnnouncedServers.OpenSshIds`), because Dropbear knows none.
  `RemoteServer.ConnectOptions()` gives the options for one: a login with its key file, and a verifier that takes the
  announced host keys and no other. For a server of the legacy profile (`IsLegacy`) they name `SshAlgorithms.Legacy`.
  Such a server has no row in `AnnouncedServers.Ids`; a theory that it can take part in has its rows from `AllIds`.
- **Guards** stay in `tests/Darkraise.Tests/Remote` (Guard rules above).
- **The Windows half** has its tests in `tests/Darkraise.Win32UI.Tests/Remote`. The guards here read `Darkraise.dll`
  alone; `RemoteMarkingTests` and `RemoteSurfaceTests` there hold that half to its marks and to the rules of the public
  face.
- **Speed** is measured beside OpenSSH's own programs by the `remote.*` rows (`tests/Darkraise.Benchmarks/README.md`,
  Remote rows): the time to connect, large files over SFTP with two ciphers, a keystroke and its echo, 32 channels at
  once, and a key exchange by its method. The bars, 1.25 for `remote.connect-ed25519` and 1.1111 for the SFTP rows, are
  reported and not gated.

The servers are four SSH daemons in containers, defined by `tools/remote/compose.yml` and built from pinned upstream
tarballs on one pinned Debian base, each with its release's default algorithm lists: OpenSSH 10.6p2 (`openssh-10.6`),
OpenSSH 8.9p1 (`openssh-8.9`, before the post-quantum default and strict key exchange), Dropbear 2026.94
(`dropbear-2026.94`) and Dropbear 2013.60 (`dropbear-2013.60`, of the profile `legacy`: it offers what old network
devices offer, with an RSA host key of 1,039 or 1,040 bits, and `Modern` does not reach it). `python3
tools/remote/servers.py up` builds and starts them, proves each with OpenSSH's own client by key and by password, and
writes the servers file. Both OpenSSH servers are built with PAM, so that they ask by
keyboard-interactive, and `openssh-10.6` exempts every address from its connection penalties, which refused logins would
earn the tests. Their start script also makes an authority of hosts and its certificate over each host key, for the
address 127.0.0.1. Their image has the programs that tests run on the server over a connection of their own:
`ssh-keygen`, `ssh-agent`, `puttygen`, and OpenSSH's security key in software. Dropbear has no SFTP server of its own,
so its image has that of Debian's OpenSSH. The servers run only on Linux in CI, in the jobs `remote` and `remote-sample`, for a
branch whose name starts with `feat/remote`: on each push of it, and in a dispatch on it that asks for the whole
portable suite. Windows and macOS skip these tests. `tools/remote/offers.json` records what each server
offers (key exchange, host key, cipher and MAC lists, strict key exchange), read by `ssh-audit` and checked on every
such push. The same job points the module's own client at `ssh-audit` and at the Terrapin scanner, and compares what it
offers with `tools/remote/modern.json`.

Two variables announce the servers to the tests. `DARKRAISE_REMOTE_SERVERS` names the servers file and
`DARKRAISE_REMOTE_REQUIRE` the comma-separated ids that must be in it. With neither set the behaviour tests skip
with `no remote server announced (DARKRAISE_REMOTE_SERVERS)`; with either set, a missing or unreadable file or a
required id that is absent fails them.

The gates of `docs/dforge/gates.md` hold the module to its rules: gate 5's push run carries the guard rules, the
behaviour tests under the JIT and natively with matching counts, the comparison with the record, and the audit and the
Terrapin scan of the module's client; gate 4 is the fuzz floor of each parsing namespace's target; gates 7 and 8 name
what a Remote parser and a new entry point must show; gate 19, "Remote review", is what no guard reads (constant time,
secrets, escaping, host key decisions, named algorithms, the Windows half's rules).

## Design

`docs/dforge/specs/2026-12-07-remote-module-design.md`

Test servers, the behaviour suite and the Remote gates: `docs/dforge/specs/2026-12-09-remote-test-servers-design.md`
