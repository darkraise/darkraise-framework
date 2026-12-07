# Remote module: programme and architecture — design

**Written 2026-12-07.** Remote programme epic 1 (`docs/dforge/registers/2026-12-07-remote.md`, row 1).
darkraise-framework at `5e166392d`. Research: `docs/dforge/notes/2026-12-07-remote-research/report.md` and the four
note files beside it.

**Execution strategy:** sequential — inline execution; one plan in the workspace `../darkraise-framework-remote`
(branch `feat/remote`, §4.13).

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-07).

1. **Research first.** Owner: "I'm not sure which are currently in darkminal (any related implementations belong to
   darkminal worktree), let check it first. Then do the deep research about current related apps, by group". Done:
   darkminal holds no remote code (built-in SSH is a non-goal of its roadmap; its one transport is ConPTY), the
   framework holds none either, and the research is the report named above.
2. **What the framework implements.** Owner: "Let show me which should we implement in framework, according to the
   research and analyze result". The list presented (twelve epics in three groups, a Windows half, what stays in
   darkminal, what is left out) ended: "This list assumes three of the earlier open decisions go the way I
   recommended: protocol-only scope, hand-written cryptography, and no persistence helper in the first release. If
   you agree with the list, the next step is to record it as the programme's epic register and write the
   architecture spec, in a dedicated worktree. Do you want changes to the scope first, or should I proceed on that
   basis?" Answer: **"proceed"**. That settles:
   - **protocol-only scope**: the terminal engine and the session layer stay in darkminal;
   - **hand-written cryptography** in core for what .NET 10 lacks, with a managed ML-KEM-768 fallback from the start;
   - **no remote persistence helper** in the first release (register row 23);
   - **a dedicated worktree**, `../darkraise-framework-remote`;
   - **the leave-out list** of §3.3;
   - **the process**: the full dforge flow, as a programme with an epic register.

Proposed by the author, to be answered at the spec review:

3. **What this epic delivers** (§2): this document, `src/Darkraise/Remote/README.md`, and guard tests that enforce
   R1, R2, R3 and part of R5 from the first type on; no runtime type. This is what the owner chose for the data
   module's architecture epic ("Spec plus guard tests", data architecture spec decision 2). Contracts are fixed here
   as signatures and first compiled by the epic that implements them.
4. **Failure model** (§4.8): one exception family, as the data module has (`DatabaseException`), not result types.
5. **Where the connector lives** (§4.1): `Darkraise.Remote.Connections`, inside the module, and the existing
   `src/Darkraise/Net` is not touched. The owner's request also says "network polishment"; that folder was listed
   but not read on 2026-12-07, so register row 22 holds a review of it for the owner to confirm or drop.
6. **Algorithm profiles** (§4.4): `Modern` is the default and holds what current OpenSSH enables by default minus
   everything on the never-implemented list; `Legacy` is opt-in per connection.
7. **Performance budget** (R7): the three numbers of §3.1, measured against OpenSSH's own client.
8. **darkminal** (register row 24): adoption is darkminal's roadmap, not an epic here; the programme proves
   consumption with a NativeAOT sample app (R25). When darkminal's framework branch (forked from `master` on
   2026-10-01) is brought up to `master` was asked on 2026-12-07 and is unanswered.
9. **How tasks are verified** (§4.13): as `CLAUDE.md` §CI says for every programme: filtered runs on the dev host,
   one CI push at the end of the epic.

Finish and worktree follow the repository's standing rules (`CLAUDE.md`: keep the branch at the end of a plan; the
workspace is the worktree) and were not asked.

Finish: keep

Worktree: in-place

## 1. Goal

Give the framework a Remote module: a BCL-only, NativeAOT-clean, asynchronous client library for reaching other
machines (SSH first, then SFTP, forwarding, Telnet and serial), with a public API a desktop app builds a remote
client on. This document fixes, before any Remote code exists, what the programme must deliver (§3) and the
structure every later epic builds inside (§4): where each kind of code lives and what it may reference, the
contracts an application sees, the security and performance rules, and how failures surface. And it makes the rules
that are cheapest to break silently fail a test from the first type added.

## 2. Scope

In: the programme's requirements, epics and non-goals (§3); the architecture (§4); `src/Darkraise/Remote/README.md`
and `src/Darkraise/Remote/.editorconfig`; the guard tests of §4.11 with their fixtures; the `CLAUDE.md` entries for
the module and its worktree rule.

Out: every runtime type of the module. No protocol, parser or cryptography code is written here (register rows 4 to
21), nor the test servers and gates (row 3). Member lists of the contracts below are fixed by the epic that first
compiles them, inside the rules given here.

## 3. Programme

### 3.1 Requirements

Rules that hold for every epic:

- **R1. Core, zero dependency.** Everything portable is in `src/Darkraise/Remote`, inside `Darkraise.csproj`: no
  package reference, no native import, no new `src` project (gate 2). What needs Windows calls lives in
  `Darkraise.Win32UI` (§4.2).
- **R2. NativeAOT and trimming.** No type built from a runtime `Type`, no reflection invoke, no trim or AOT
  suppression. The module publishes with zero trim and AOT warnings, and its tests run under the JIT and as a
  NativeAOT binary.
- **R3. Public API.** Asynchronous only, `CancellationToken` last, every public member documented (CS1591 is an
  error in the folder), every public type `[Experimental("DRREMOTE001")]` until R27 removes it.
- **R4. Bounded input.** Every length and count that a peer or a file supplies is checked against `RemoteLimits`
  before memory is allocated for it, and every parser of such bytes has a fuzz target.
- **R5. Secure by default.** A connection is never made without a host key decision; strict key exchange is used
  whenever the server offers it; the `Modern` algorithm profile is the default; nothing on the never-implemented
  list of §4.4 exists in the module; no public member takes or returns a secret as `string`; the hand-written
  cryptography is constant-time where a secret is involved (§4.5).
- **R6. Interoperability.** One behaviour suite, written once, passes against every server of the CI matrix:
  current OpenSSH, an OpenSSH release from before strict key exchange and the post-quantum default, and Dropbear;
  later epics add servers.
- **R7. Performance.** Measured on the bench job against a local OpenSSH server, with OpenSSH's own client as the
  reference: (a) an SFTP download and an upload of a 1 GiB file reach at least 0.9 times the throughput of
  OpenSSH's `sftp` with the same cipher; (b) after warm-up, 10,000 one-byte writes on a shell channel, each echoed
  back by a scripted in-process peer that itself allocates nothing, change `GC.GetTotalAllocatedBytes(true)` by 0;
  (c) connecting and authenticating with an Ed25519 key takes at most 1.25 times the wall time of `ssh` in batch
  mode.
- **R8. One failure model.** §4.8.

What the epics deliver:

| R | Requirement | Register row |
|---|---|---|
| R9 | The cryptography .NET 10 lacks: X25519, Ed25519, ChaCha20 and Poly1305 in OpenSSH's construction, AES-CTR over the built-in AES, ML-KEM-768 where the runtime has none; each with published test vectors and a cross-check (§4.5) | 4 |
| R10 | SSH transport: identification exchange, key exchange (`mlkem768x25519-sha256`, `curve25519-sha256`, NIST ECDH), strict key exchange, the ciphers of `Modern`, rekeying, keep-alive | 5 |
| R11 | Host trust: Ed25519, ECDSA and RSA-SHA2 host keys; `known_hosts` read and written, hashed entries and the `@revoked` and `@cert-authority` markers included; the verifier contract of §4.3 | 6 |
| R12 | Authentication: password, public key and keyboard-interactive; OpenSSH and PEM key files; a client for the OpenSSH agent | 7 |
| R13 | Channels: shell, command and subsystem sessions with terminal request, resize, signals and environment; many channels on one connection; windows that grow; the terminal endpoint of §4.3 | 8 |
| R14 | SFTP version 3 with the OpenSSH extensions, pipelined requests, transfers with resume, recursion and progress, a remote file-system abstraction | 9 |
| R15 | Forwarding: local, remote, dynamic (a SOCKS5 listener) and Unix-socket; a forward is an object an application lists, starts and stops | 10 |
| R16 | Reaching the host: jump-host chains, outbound SOCKS5 and HTTP CONNECT proxies, agent forwarding, a reconnect policy | 11 |
| R17 | The `~/.ssh/config` parser: `Host`, `Match` and `Include` with token expansion, resolved into connection options | 12 |
| R18 | Telnet (window size, terminal type and echo negotiation) and raw TCP as terminal endpoints | 13 |
| R19 | Modern authentication: OpenSSH user and host certificates, PuTTY key files, security keys through the agent | 14 |
| R20 | The `Legacy` profile for old network gear, opt-in per connection | 15 |
| R21 | Serial ports as a terminal endpoint (Windows half) | 16 |
| R22 | Pageant as an agent (Windows half) | 17 |
| R23 | Secret storage: an interface in core, a Windows-protected store in the Windows half | 18 |
| R24 | Benchmark rows against OpenSSH's client, on the existing harness | 19 |
| R25 | A NativeAOT sample app that uses only the public API and checks itself against a server in CI | 20 |
| R26 | The Remote gates declared in `docs/dforge/gates.md`: the client audit of `ssh-audit`, the Terrapin scanner, the fuzz floor for the module's targets | 3 |
| R27 | Stable API: `[Experimental]` removed, the README complete | 21 |

### 3.2 Why these and not more

The research (report §"What this means for darkminal and the Remote module") finds that R10 to R18 are what every
remote client has, that R19 and the security defaults of R5 are where few clients are current, and that no existing
.NET SSH library is free of third-party code: SSH.NET and Tmds.Ssh both ship BouncyCastle for exactly the primitives
of R9. Measured on the dev host on 2026-12-07 (.NET 10.0.15, a probe that asks `System.Security.Cryptography` for
each type): `X25519DiffieHellman`, `Ed25519`, a standalone `ChaCha20`, a standalone `Poly1305`, `Argon2id` and
`Blake2b` are absent, `CipherMode` has no counter mode, and `MLKem.IsSupported` is true on that machine (Windows
build 26300, an Insider-channel build; the research found retail Windows and macOS unsupported, which is why R9
keeps a managed fallback).

### 3.3 Non-goals

- An X server, native RDP, VNC and Mosh: each is months to years of work and of declining value; an application
  launches external tools.
- SCP and FTP/FTPS: SCP is deprecated in favour of SFTP; FTP waits for a consumer that needs it.
- An SSH server.
- Anything a user sees: the session tree, the SFTP panel, the tunnel screen and agent status stay in the
  application. So does the terminal engine, and with it ZMODEM and every other transfer that runs inside the
  terminal stream.
- A remote persistence helper in the first release (register row 23).
- Dependency injection registration: a connection is created by the code that uses it. A `RemoteRegistration` is
  added when a consumer needs one.

## 4. Design

### 4.1 Namespaces and layering

Everything is under `src/Darkraise/Remote`, namespace by folder:

| Namespace | Holds | May reference, besides the BCL |
|---|---|---|
| `Darkraise.Remote` | what two or more protocols share: the terminal endpoint (§4.3), `RemoteEndpoint`, `RemoteLimits`, the exception family (§4.8), the secret type (§4.10) | `Darkraise.Logging` |
| `Darkraise.Remote.Cryptography` | the internal kernels of R9 and their constant-time helpers; no public type | nothing |
| `Darkraise.Remote.Connections` | resolving and connecting: name resolution, the TCP connect, the SOCKS5 and HTTP CONNECT clients, `ConnectionRoute` | root |
| `Darkraise.Remote.Ssh.Transport` | packets, key exchange, ciphers, rekeying, keep-alive | root, `Cryptography`, `Connections` |
| `Darkraise.Remote.Ssh.Keys` | public and private key types, key file parsers, signatures, certificates | root, `Cryptography` |
| `Darkraise.Remote.Ssh.KnownHosts` | the `known_hosts` store and the built-in verifier | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Agent` | the agent protocol client | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Authentication` | the authentication methods | root, `Ssh.Transport`, `Ssh.Keys`, `Ssh.Agent` |
| `Darkraise.Remote.Ssh.Channels` | the channel multiplexer and flow control | root, `Ssh.Transport` |
| `Darkraise.Remote.Ssh.Forwarding` | forwards and the SOCKS5 listener | root, `Ssh.Channels`, `Connections` |
| `Darkraise.Remote.Ssh.Configuration` | the `ssh_config` parser; it produces plain data | root |
| `Darkraise.Remote.Ssh` | the public face: `SshConnection`, its options, sessions, `SshAlgorithms` | every `Ssh.*` row, root, `Connections` |
| `Darkraise.Remote.Sftp` | the SFTP client, transfers, the remote file system | root, `Ssh` |
| `Darkraise.Remote.Telnet` | the Telnet and raw TCP endpoints | root, `Connections` |

Rules the table implies, each checked by §4.11:

- A namespace references only what its row lists, and itself. The lists are complete as written: a row does not
  inherit what the rows it lists may reference, so `Ssh.Authentication` reaches no kernel although `Ssh.Transport`
  does. A sub-namespace takes its parent's row.
- `Cryptography` references nothing else in the module and nothing references it but `Ssh.Transport` and
  `Ssh.Keys`. It has no public type: an application gets cryptography from .NET, not from this module.
- `Telnet` and the `Ssh` rows never reference each other, and nothing references `Sftp`: an application that uses
  only Telnet reaches no SSH code, and the trimmer drops the rest.
- The module references nothing else in core but `Darkraise.Logging`: not `Darkraise.Net`, `Darkraise.IO` or
  `Darkraise.DependencyInjection`.
- Every public type of the module carries `[Experimental("DRREMOTE001")]` until R27 removes it.

### 4.2 The Windows half

Namespace `Darkraise.Win32UI.Remote`, in `Darkraise.Win32UI`: the serial endpoint (configuring a COM port needs
Win32 calls), Pageant's window-message transport, and the Windows-protected secret store. Each implements a contract
of the core module (`ITerminalChannel`, the agent connection, the secret store interface) and references only the
core namespaces that declare it. The OpenSSH agent on Windows is a named pipe and stays in core
(`NamedPipeClientStream`).

### 4.3 Contracts

Fixed here as shapes; the epic that first compiles one fixes its member list.

The terminal endpoint is what a terminal emulator drives, whatever is at the other end:

```csharp
namespace Darkraise.Remote;

public interface ITerminalChannel : IAsyncDisposable
{
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);   // 0: no more output
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
    ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default);
    Task<TerminalExit> Completion { get; }   // the exit status or signal; faulted when the link failed
}

public readonly record struct TerminalSize(int Columns, int Rows, int PixelWidth = 0, int PixelHeight = 0);
```

An SSH shell, a Telnet session, a raw TCP session and a serial port implement it. Reading into the caller's buffer
is the shape that costs no allocation per read. darkminal adapts it to its `ISessionTransport` in the application;
the module knows nothing of darkminal's types.

The SSH face:

```csharp
namespace Darkraise.Remote.Ssh;

public sealed class SshConnection : IAsyncDisposable
{
    public static Task<SshConnection> ConnectAsync(SshConnectionOptions options, CancellationToken cancellationToken = default);
    public SshConnectionInfo Info { get; }   // the host key, the negotiated algorithms, the server's identification
    public Task Closed { get; }              // completes when the transport ends, faulted with the cause
    public Task<SshShell> OpenShellAsync(SshShellOptions options, CancellationToken cancellationToken = default);
    public Task<SshCommand> StartCommandAsync(string command, SshCommandOptions? options = null, CancellationToken cancellationToken = default);
    public Task<SshSubsystem> OpenSubsystemAsync(string name, CancellationToken cancellationToken = default);
    public Task<Stream> OpenTcpAsync(RemoteEndpoint target, CancellationToken cancellationToken = default);
}
```

- `SshShell` is an `ITerminalChannel`. `SshCommand` exposes standard input, output and error as streams and the
  exit status. `OpenTcpAsync` is what a jump host and a local forward are built on.
- `SshConnectionOptions` is a plain options class: host, port, user name, `HostKeyVerifier`, an ordered list of
  authentication methods, `Algorithms` (default `SshAlgorithms.Modern`), `Route` (default direct), `Limits`,
  keep-alive interval, connect timeout, logger.
- The transport runs over a `Stream`. `ConnectionRoute` yields that stream: directly, through a SOCKS5 or HTTP
  CONNECT proxy, or through `OpenTcpAsync` of another connection. A jump chain is therefore connections whose routes
  name each other, with no special case in the transport.
- Host trust is one interface:

```csharp
public interface IHostKeyVerifier
{
    ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken);
}

public enum HostKeyDecision { Reject, AcceptOnce, AcceptAndRemember }
```

  `HostKeyContext` carries the endpoint, the offered key and its SHA-256 fingerprint, and whether the store holds
  nothing for the host, the same key, a different key, or a revocation. The module ships a verifier over
  `known_hosts` that asks the application only for an unknown or a changed key; it rejects a revoked key without
  asking, and it never turns a changed key into "remember" without the application's explicit answer. No built-in
  verifier accepts every key. `ConnectAsync` with no verifier throws `InvalidOperationException` before any I/O.
- Authentication methods are tried in the order given. A method the server refuses is not an error; when every
  method is exhausted the connect fails with `RemoteAuthenticationException`, which lists the methods tried and the
  methods the server still accepts.

### 4.4 Algorithm policy

`SshAlgorithms` is two named profiles and a way to build a list from the algorithms the module implements; an
algorithm is named by a member, never by a string the module might not know.

- **`Modern`**, the default. Key exchange: `mlkem768x25519-sha256`, `curve25519-sha256`,
  `ecdh-sha2-nistp256/384/521`. Host keys and signatures: `ssh-ed25519`, `ecdsa-sha2-nistp256/384/521`,
  `rsa-sha2-512`, `rsa-sha2-256`. Ciphers: `aes256-gcm@openssh.com`, `aes128-gcm@openssh.com`,
  `chacha20-poly1305@openssh.com`, then `aes256-ctr` and `aes128-ctr` with `hmac-sha2-512-etm@openssh.com` or
  `hmac-sha2-256-etm@openssh.com`. AES-GCM leads where the processor has AES instructions, ChaCha20 otherwise.
  The transport epic fixes the final order inside this list.
- **`Legacy`**, opt-in per connection, never a global switch: what R20's interoperability run shows old gear needs
  (finite-field Diffie-Hellman groups 14, 16 and 18, MACs that are not encrypt-then-MAC, `ssh-rsa` with SHA-1). Its
  list is fixed by its epic, from servers it actually tests.
- **Strict key exchange** is offered always and enforced whenever the server offers it. Without it,
  `chacha20-poly1305@openssh.com` is not negotiated (the Terrapin attack, CVE-2023-48795).
- **Never implemented**: SSH protocol 1; the `none` cipher and MAC; CBC ciphers; RC4; 3DES; DSA; MD5-based MACs;
  compression; GSSAPI; host-based authentication. Recent client vulnerabilities cluster in exactly these, and
  OpenSSH has removed or disabled most of them. An epic that needs one amends this list in its own spec.

### 4.5 Cryptography

- **The BCL first.** `AesGcm`, `ECDiffieHellman`, `ECDsa`, `RSA`, the SHA-2 and HMAC types, `RandomNumberGenerator`
  and `MLKem` where `MLKem.IsSupported` are used as they are. ECDSA and RSA are never hand-written: nonce
  generation stays with the platform (PuTTY's CVE-2024-31497 is the lesson).
- **Hand-written, internal, in `Darkraise.Remote.Cryptography`:** X25519, Ed25519, ChaCha20, Poly1305, AES-CTR as
  a wrapper over the built-in AES, ML-KEM-768, and later bcrypt-pbkdf (R12) and Argon2 with BLAKE2b (R19). When a
  runtime gains one of these (X25519 is announced for .NET 11), the kernel defers to it where it is supported.
- **Constant time.** No branch and no table index depends on a secret in the curve arithmetic, Poly1305 or ML-KEM.
  Tags and MACs are compared with `CryptographicOperations.FixedTimeEquals` before the payload is touched. Keys and
  intermediate secrets are cleared with `CryptographicOperations.ZeroMemory`.
- **Every kernel has two kinds of proof.** Known-answer tests from its specification (RFC 7748, RFC 8032, RFC 8439,
  FIPS 203), and a cross-check against the platform wherever the platform has the same function: the ChaCha20 and
  Poly1305 kernels composed as the standard AEAD must equal `ChaCha20Poly1305`; managed ML-KEM must interoperate
  with `MLKem` where it is supported; AES-CTR must equal a counter mode built block by block.
- **Vector kernels follow the existing SIMD rule** (`SimdGuardTests`): a scalar path, a 128-bit twin for every
  wider path, each width exercised by the NativeAOT check app.

### 4.6 Bounded input

`RemoteLimits` holds a cap for every quantity a peer or a file controls: the identification line and the lines
before it, packet length, name-list length, the number of channels, channel packet size (zero included), SFTP
message length, directory entry counts, key file size, and line lengths of `known_hosts` and `ssh_config`. Each
default is documented with the value the reference implementation uses (OpenSSH accepts packets and SFTP messages up
to 256 KiB). The rules:

- no buffer is sized from a peer's number before that number is checked against its limit;
- a breach ends the connection with `RemoteProtocolException` naming the limit, never with an out-of-memory or an
  index error;
- every namespace that parses peer or file bytes registers a fuzz target (guard RG8, §4.11).

### 4.7 Buffers and throughput

- One receive loop per connection reads into a pooled buffer and decrypts in place. Channel data is copied once,
  into the channel's receive buffer, and once more into the caller's.
- The receive loop never waits for a channel's reader: a peer cannot send more than the window it was given, so a
  slow reader stalls only its own channel.
- A channel's window starts at OpenSSH's 2 MiB and grows while its reader keeps up, to a cap in `RemoteLimits`;
  SFTP keeps up to 64 requests of 32 KiB in flight and adopts the sizes a server announces with
  `limits@openssh.com`. Window and pipeline depth grow together, since a fixed window caps throughput at window
  size divided by round-trip time.
- Sends go through one writer per connection; a keystroke is one packet, sent at once (`NoDelay`), with no
  allocation (R7b).
- Rekeying is transparent to channels: writes wait, reads continue.

### 4.8 Failure model

One exception family, as in the data module:

| Type | Raised when |
|---|---|
| `RemoteException` | the base; carries `IsTransient` |
| `RemoteConnectionException` | name resolution, connect, a proxy's refusal, a lost link |
| `RemoteProtocolException` | the peer broke the protocol or a limit, or no algorithm could be agreed (both lists named) |
| `RemoteHostKeyException` | the verifier rejected the key; carries the context |
| `RemoteAuthenticationException` | every method was refused |
| `RemoteTimeoutException` | a connect or keep-alive deadline passed |

Protocol-specific types derive from these (an SFTP status, a refused channel). An answer that is part of normal use
is a return value, never an exception: a refused authentication method moves on to the next, and "no such file" has
a `Try` form. Cancellation surfaces as `OperationCanceledException`. Invalid options throw
`ArgumentException` or `InvalidOperationException` before any I/O.

### 4.9 Lifetimes and concurrency

- An `SshConnection` owns its stream and its receive loop. Disposing it fails every channel, forward and SFTP
  client on it with `RemoteConnectionException`, and closes connections routed through it.
- A channel is owned by whoever opened it. One reader and one writer may use it at the same time, which is what a
  terminal does; concurrent writers are serialized; any number of channels run concurrently.
- A connection is not pooled or shared behind the application's back: sharing one transport among many sessions is
  the application opening many channels on one `SshConnection`.

### 4.10 Untrusted text and secrets

- Text a peer supplies (the identification string, banners, disconnect and SFTP status messages,
  keyboard-interactive prompts, file names) is data. Before it enters a log line or an exception message its
  control characters are escaped, as the data module's `LogText` does for server messages. An application that
  shows it in a terminal gets it through a member documented as untrusted.
- A password, passphrase or private key never crosses the public API as a `string`. The root namespace holds one
  secret type that owns a buffer and clears it on disposal; callbacks hand secrets over in it. Nothing logs it.

### 4.11 Guard tests

`tests/Darkraise.Tests/Remote/Guards`, on xUnit, where the reflection guards live. They reuse the data module's
`GuardScanner` (`tests/Darkraise.Tests/Data/Guards`); where the scanner is bound to the data layer table, the plan
puts the table behind a parameter and the data guard tests stay green unchanged. As for the data module, two sets of
tests use each rule: over `Darkraise.dll` filtered to `Darkraise.Remote` and `Darkraise.Remote.*` (zero violations;
vacuous today, binding for every later epic), and over fixture types that each break one rule or come close without
breaking it.

| Rule | Requirement |
|---|---|
| RG1. No reference to `System.Reflection.Emit`, `Type.MakeGenericType`, `MethodInfo.MakeGenericMethod`, `Activator.CreateInstance(Type, …)` or `Type.GetType(string, …)` | R2 |
| RG2. The reflection invoke members of the data module's G3 only from the types on a list in the test, which starts empty | R2 |
| RG3. `UnconditionalSuppressMessage` only on the members on a list in the test, which starts empty | R2 |
| RG4. The layer table of §4.1, in every position metadata can hold a type (the positions of the data module's G5) | R1 |
| RG5. Every top-level public type carries `[Experimental("DRREMOTE001")]`; no public type is declared in `Darkraise.Remote.Cryptography` | R3, §4.1 |
| RG6. No reference to `DSA` and its subclasses, `MD5`, `HMACMD5`, `TripleDES`, `DES`, `RC2` or any type of `System.IO.Compression`, except from the types on a list in the test, each with its reason; the list starts empty | R5, §4.4 |
| RG7. Every `.cs` file under `src/Darkraise/Remote` declares exactly one file-scoped namespace, `Darkraise.Remote` or one that starts with `Darkraise.Remote.` | R1, R2 |
| RG8. Each of the parsing namespaces (`Connections`, `Ssh.Transport`, `Ssh.Keys`, `Ssh.KnownHosts`, `Ssh.Agent`, `Ssh.Channels`, `Ssh.Configuration`, `Sftp`, `Telnet`) that holds a type has a `fuzz.remote-…` asset in the verification register | R4 |

The whole of `Darkraise.dll` is already held to the shared framework by the data module's G7, to no native import by
`CorePortabilityTests`, and to zero warnings by the core build.

Known limit: RG6 sees types, not modes. A CBC cipher is `Aes` with a mode, which no metadata scan can tell from
counter mode; that part of the never-implemented list is left to the transport epic's negotiation tests and to
review.

### 4.12 How the later epics are tested

Fixed here so every epic lands in the same places; row 3 builds it.

- **Unit and protocol tests** go to `tests/Darkraise.Core.Tests/Remote`, on `Darkraise.Testing`, so they run under
  the JIT and as the NativeAOT binary on every push. A protocol test drives the module against a scripted peer over
  an in-memory stream; no test needs a network.
- **The behaviour suite** (R6) is written once in a support project, as `Darkraise.Data.Testing` is, and runs
  against servers started in containers by a `tools/remote/servers.py` beside the data module's. The servers are
  announced through `DARKRAISE_REMOTE_SERVERS`; unset, the server tests skip; set and wrong, they fail.
- **Fuzz targets** register on `tests/Darkraise.Fuzzing`; gate 4's floor then covers them.
- **Benchmarks** (R24) are rows of `tests/Darkraise.Benchmarks` with OpenSSH's client as the native reference.
- **The NativeAOT check app** gets a `Remote` module check when the first runtime type lands: `ModuleGuardTests`
  demands one for every folder whose `.editorconfig` makes CS1591 an error, which §4.13 sets.
- **Negative tests** start from the 2026 advisories against SSH.NET (zero remote packet size, unbounded
  identification read, path traversal, unchecked collection sizes) and the fixes OpenSSH 10.4 to 10.6 made in its
  client.

### 4.13 Delivery of this epic

One plan in the workspace `../darkraise-framework-remote`. It adds:

- `src/Darkraise/Remote/README.md`: the module's status, the layer table, the rules of §4.4 to §4.10, the guard
  rules with their empty allow lists, and the path of this spec;
- `src/Darkraise/Remote/.editorconfig` making CS1591 an error;
- `tests/Darkraise.Tests/Remote/Guards`: the layer table, the rules, their fixtures and the tests;
- `CLAUDE.md`: the module under Project Architecture and Namespace Conventions (saying it holds no type yet), and
  under Git Workflow the rule that Remote work has one worktree, `../darkraise-framework-remote`.

Each task is verified by a filtered `tools/test.sh --project core` run on the dev host, and the branch is pushed for
CI once, at the end of the epic (`ALLOW_PUSH=1`, as the standing rule allows for a `feat/**` branch). The branch's
last commit passes the push run on `ubuntu-24.04`. The tests read metadata and source files only and behave the same
on every platform, so this epic needs no Windows or macOS dispatch.

### 4.14 Handed to later epics

- Row 2 (the spike) answers the riskiest assumption before row 4's spec is written.
- Row 3 decides the trait and the count-agreement rule of the behaviour suite, the server images and their digests,
  and declares R26's gates.
- Row 5 fixes `RemoteLimits`' transport defaults and the final order of `Modern`.
- Row 7 fixes the secret type of §4.10 and with it the callbacks of password and keyboard-interactive.
- Row 9 fixes the remote file-system abstraction; whether Win32UI's file-dialog browsing logic can take it as a
  provider is checked there, not assumed here.
- Row 18 begins with its own research: Windows credential storage was not covered on 2026-12-07.

## Acceptance

A1. [test, high] Scanned with the filter `Darkraise.Remote` and `Darkraise.Remote.*`, `Darkraise.dll` has zero violations of rules RG1 to RG6.
A2. [test, neg, high] For each of RG1 to RG3, one fixture per member the rule names is reported with its type and the member's name, a fixture on that rule's allow list is not reported for the member the list allows, and fixtures that use near neighbours of the forbidden members are not reported.
A3. [test, neg, high] With fixture namespaces standing for the rows of §4.1, every reference the table does not allow is reported when made by a call in a method body, and for one such pair the reference is reported in each metadata position RG4 lists.
A4. [test, high] Fixtures for every reference §4.1 allows are not reported, a sub-namespace is checked as its parent's row, and a reference from a fixture module namespace to `Darkraise.Logging` is allowed while one to any other core namespace is reported.
A5. [test, neg, high] A public fixture type without `[Experimental("DRREMOTE001")]`, one with a different diagnostic id, and a public type in the fixture `Cryptography` namespace are reported by RG5; a non-public type and a public nested type inside an attributed type are not.
A6. [test, neg, medium] A fixture that references `MD5`, one that references `DSA`, and one that references `System.IO.Compression.ZLibStream` are each reported by RG6; a fixture that references `SHA256`, `Aes` and `HMACSHA1` is not; a fixture on RG6's allow list is not reported for the type the list allows. Q: Is a guard test that forbids these .NET types in the module (with an allow list an epic can extend) wanted, or should the never-implemented list be held by review only?
A7. [test, neg, high] A source file planted under a copy of the module folder that declares a namespace outside `Darkraise.Remote`, and one that declares two namespaces, are reported by RG7; `src/Darkraise/Remote` itself reports nothing.
A8. [test, neg, high] Given namespace lists, RG8 reports a parsing namespace that holds a type and has no `fuzz.remote-…` asset, reports nothing for one that has an asset or holds no type, and reports nothing for `Darkraise.Remote.Cryptography` or the root namespace.
A9. [test, high] The data module's guard tests pass unchanged after the scanner takes its layer table as a parameter.
A10. [test, high] `CorePortabilityTests` passes and the core project builds with zero warnings on the push run.
A11. [demo, high] `src/Darkraise/Remote/README.md` holds the layer table of §4.1, the rules of §4.4 to §4.10, the guard rules with their empty allow lists and the path of this spec; `CLAUDE.md` lists the module and its namespaces, says the module holds no type yet, and states the one-worktree rule for Remote work.

## Riskiest assumption

That the cryptography .NET 10 lacks can be written by hand in C#, inside the core library, correct, constant-time
where a secret is involved, and fast enough for R7, under both the JIT and NativeAOT. If it cannot, the programme
either takes a third-party library (breaking R1) or drops the algorithms current OpenSSH prefers.

Evidence that it is achievable in principle: SSH.NET, with 410.5 million NuGet downloads, runs these same primitives
as managed C# through BouncyCastle (`https://www.nuget.org/packages/SSH.NET`, read 2026-12-07 by the research); the
primitives have complete public specifications with test vectors (RFC 7748, RFC 8032, RFC 8439, FIPS 203); and the
platform offers an independent implementation to cross-check three of them against (§4.5). Evidence that the gap is
real: the probe of §3.2, run on the dev host on 2026-12-07.

Not yet shown, and not shown by this epic's plan, which builds guards only:

- that a hand-written curve25519 in C# keeps a constant-time shape through the JIT and the NativeAOT compiler, and
  what it costs per key exchange. Register row 2 is a throwaway spike that answers this before row 4's spec is
  written; row 4 does not start without it.
- that managed ML-KEM-768 interoperates with OpenSSH's `mlkem768x25519-sha256`. Row 4's first task checks it against
  `MLKem` on a platform that has it, and row 5 against a real server.
- R7's numbers. They are proposals until row 19 records a baseline.
