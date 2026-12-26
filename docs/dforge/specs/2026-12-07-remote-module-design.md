# Remote module: programme and architecture — design

**Written 2026-12-07.** Remote programme epic 1 (`docs/dforge/registers/2026-12-07-remote.md`, row 1).
**Tracking since 2026-12-22:** `docs/dforge/work/2026-12-22-0433-remote-module/design.md` (dforge 6) replaces the
register and orders the remaining work in parts; its "Old rows" says which part a "row n" of this document means. The
requirements, the architecture and the rules below still hold.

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

Proposed by the author and answered by the owner at the spec review (2026-12-07); each answer is the option the
owner chose, quoted:

3. **What this epic delivers** (§2). Asked: the spec, the README and guard tests with no runtime type, or also the
   shared contracts as code. Owner: **"Also compile the contracts"**, and of the three sets offered,
   **"Endpoint, terminal, exceptions (Recommended)"**: `ITerminalChannel` with `TerminalSize` and `TerminalExit`,
   `RemoteEndpoint`, and the six-type exception family, in the root namespace. `RemoteLimits` and the secret type
   wait for rows 5 and 7. The guard tests enforce R1, R2, R3 and parts of R4 and R5 from these first types on.
4. **Failure model** (§4.8): one exception family, as the data module has (`DatabaseException`), not result
   types, although `CLAUDE.md` prefers results. Owner: **"Exception family (Recommended)"**.
5. **Where the connector lives** (§4.1): `Darkraise.Remote.Connections`, inside the module; the existing
   `src/Darkraise/Net` is not touched by it. The owner's request also says "network polishment". Owner:
   **"In module; review Net later (Recommended)"**: register row 22 is a review epic of that folder at the end of
   the programme (R28).
6. **Algorithm profiles** (§4.4): `Modern` is the default: a subset of what current OpenSSH enables by default,
   holding nothing on the never-implemented list and leaving out what §4.4 names with a reason each; `Legacy` is
   opt-in per connection. Owner: **"Approve, add libssh.org name (Recommended)"**: `Modern` also offers
   `curve25519-sha256@libssh.org`.
7. **Performance budget** (R7): the three numbers of §3.1, measured against OpenSSH's own client. Each lands with
   the epic that builds its path; the two timed ones are reported against their bars and not gated, as every
   benchmark row is today. Owner: **"Accept, reported (Recommended)"**.
8. **darkminal** (register row 24): adoption is darkminal's roadmap, not an epic here; the programme proves
   consumption with a NativeAOT sample app (R25). Asked when darkminal's framework branch (forked from `master` on
   2026-10-01) is brought up to `master`. Owner: **"Not in this programme (Recommended)"**.
9. **How tasks are verified** (§4.13): as `CLAUDE.md` §CI says for every programme: filtered runs on the dev host,
   one CI push at the end of the epic. Asked whether CI also runs early on the pushed branch, Windows and macOS
   being run only by dispatch. Owner: **"No early run (Recommended)"**.
10. **The data module's guard files** (§4.11). The Remote guards reuse `GuardScanner`, which means editing
    `GuardScanner.cs`, `LayerTable.cs`, `GuardRules.cs` and `GuardFixtures.cs` under
    `tests/Darkraise.Tests/Data/Guards`, a folder the owner's rule of 2026-11-29 reserves for the worktree
    `../darkraise-framework-ef`. Owner: **"Grant an exception (Recommended)"**: this epic edits those four files in
    the Remote worktree, and no other file of the data module.
11. **More evidence** (R7, Riskiest assumption). Three additions the spec review proposed. Owner: all three,
    **"Transport zero-allocation test, Bar for the key-exchange spike, ML-KEM in the spike"**.
12. **A guard for the forbidden .NET types** (RG6, A6). Owner: **"Guard test, allow list (Recommended)"**.
13. **No dependency injection registration** (§3.3), which departs from `CLAUDE.md`'s rule that each feature has a
    `*Registration.cs`. Owner: **"Keep the non-goal (Recommended)"**.

Finish and worktree follow the repository's standing rules (`CLAUDE.md`: keep the branch at the end of a plan; the
workspace is the worktree) and were not asked. The execution strategy was not asked either: inline, as the owner's
own instructions say.

Early CI: none

Finish: keep

Worktree: in-place

## 1. Goal

Give the framework a Remote module: a BCL-only, NativeAOT-clean, asynchronous client library for reaching other
machines (SSH first, then SFTP, forwarding, Telnet and serial), with a public API a desktop app builds a remote
client on. This document fixes, before any Remote code exists, what the programme must deliver (§3) and the
structure every later epic builds inside (§4): where each kind of code lives and what it may reference, the
contracts an application sees, the security and performance rules, and how failures surface. It compiles the
contracts every protocol shares, and it makes the rules that are cheapest to break silently fail a test from those
first types on.

## 2. Scope

In: the programme's requirements, epics and non-goals (§3); the architecture (§4); the shared contracts of the root
namespace as code (§4.3, §4.8): `ITerminalChannel`, `TerminalSize`, `TerminalExit`, `RemoteEndpoint` and the
exception family, with their tests and the module's check in the NativeAOT check app;
`src/Darkraise/Remote/README.md` with its first sample, and `src/Darkraise/Remote/.editorconfig`; the guard tests
of §4.11 with their fixtures; the `CLAUDE.md` entries for the module and its worktree rule.

Out: every other runtime type of the module. No protocol, parser or cryptography code is written here (register
rows 4 to 21), nor the test servers and gates (row 3), nor `RemoteLimits` (row 5) and the secret type (row 7).
Member lists of the contracts this epic does not compile are fixed by the epic that first compiles them, inside the
rules given here.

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
  list of §4.4 is offered or negotiated; no public member takes or returns a secret as `string`; the hand-written
  cryptography is constant-time where a secret is involved (§4.5).
- **R6. Interoperability.** One behaviour suite, written once, passes against every server of the CI matrix:
  current OpenSSH, an OpenSSH release from before strict key exchange and the post-quantum default, and Dropbear;
  later epics add servers.
- **R7. Performance.** Three numbers, each landing with the epic that builds its path; row 19 gathers them into one
  report and adds no first measurement.
  (a) Row 9, on the bench job against a local OpenSSH server: an SFTP download and an upload of a 1 GiB file reach
  at least 0.9 times the throughput of OpenSSH's `sftp`, measured once with `aes256-gcm@openssh.com` and once with
  `chacha20-poly1305@openssh.com` forced on both clients (the first runs the platform's AES, the second the
  hand-written kernel).
  (b) Row 8, as a test of the NativeAOT `darkraise-core-tests` binary: with keep-alive off and after warm-up,
  10,000 one-byte writes on a shell channel, each echoed back by the scripted peer of §4.12, which itself allocates
  nothing, change `GC.GetTotalAllocatedBytes(true)` by 0 in the best of five runs (the counter is process-wide, so
  a single run can include an allocation of the runtime's own). The test runs alone (`RunsAlone`). Under the JIT
  the same test runs and asserts nothing about the counter, so it is a passed test on both hosts and never a
  skipped one. Row 5 adds the transport's share under the same rules: one packet each way through the transport
  over the in-memory stream, framing and cipher included, changes the counter by 0.
  (c) Row 7, on the bench job against the server of (a): connecting and authenticating with an Ed25519 key, with
  `curve25519-sha256` forced on both clients, takes at most 1.25 times the wall time of `ssh` in batch mode. A
  second run with `mlkem768x25519-sha256` on both clients is reported beside it and has no bar.
  (a) and (c) are rows of `tests/Darkraise.Benchmarks` with these bars, reported and not gated, as every row there
  is today (the hosted runner is the only bench machine and its noise is not known for these rows); an epic whose
  row misses its bar says so when it closes, and the owner decides. (b) is a test and fails the run.
- **R8. One failure model.** §4.8.

What the epics deliver:

| R | Requirement | Register row |
|---|---|---|
| R9 | The cryptography .NET 10 lacks: X25519, Ed25519, ChaCha20 and Poly1305 in OpenSSH's construction, AES-CTR over the built-in AES, ML-KEM-768 where the runtime has none; each with published test vectors and a cross-check (§4.5) | 4 |
| R10 | SSH transport: identification exchange, key exchange (`mlkem768x25519-sha256`, `curve25519-sha256` under both its names, NIST ECDH), strict key exchange, the ciphers of `Modern`, rekeying, keep-alive; host key parsing and signature verification for Ed25519, ECDSA and RSA-SHA2, and the verifier contract of §4.3 | 5 |
| R11 | Host trust: `known_hosts` read and written, hashed entries and the `@revoked` and `@cert-authority` markers included; the built-in verifier | 6 |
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
| R24 | Benchmark rows against OpenSSH's client, on the existing harness: the rows of R7 gathered and the remaining ones added | 19 |
| R25 | A NativeAOT sample app that uses only the public API and checks itself against a server in CI | 20 |
| R26 | The Remote gates declared in `docs/dforge/gates.md`: the client audit of `ssh-audit`, the Terrapin scanner, the fuzz floor for the module's targets; gate 7 amended to accept a `RemoteException` subclass from a Remote parser and gate 8 to name `src/Darkraise/Remote/README.md`; and one judgment gate, "Remote review", whose clauses are the cryptography review of §4.5 and the parts of R5 no guard reads (no secret as `string`, escaping before text is logged, no connect without a host key decision) | 3 |
| R27 | Stable API: `[Experimental]` removed, the README complete | 21 |
| R28 | A review of the existing `src/Darkraise/Net` folder (the owner's "network polishment"), its findings fixed or registered | 22 |

Note (2026-12-09), R26, refined by the test servers spec (`docs/dforge/specs/2026-12-09-remote-test-servers-design.md`
§3.9): the client audit with `ssh-audit` and the Terrapin scan are part of gate 5's push run on a `feat/remote*`
branch, of OpenSSH's client as a stand-in until row 5 swaps in the module's; the fuzz floor of the module's targets
is gate 4; the amendments are gates 7 (a Remote parser's caps, loops, deadlines and `RemoteException`) and 8
(`src/Darkraise/Remote/README.md`); and the judgment gate "Remote review" is gate 11, whose fifth clause (no MD5, and
no SHA-1 or CBC in anything a connection negotiates, named by value or by mode) also closes register row 25.

Note (2026-12-22): "Remote review" is gate 19, because `master` had taken gates 11 to 18 when this landed; read gate 11
as gate 19 here and in §4.14.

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

| Namespace | Holds | May reference, besides the BCL and `Darkraise.Logging` |
|---|---|---|
| `Darkraise.Remote` | what two or more protocols share: the terminal endpoint (§4.3), `RemoteEndpoint`, `RemoteLimits`, the exception family (§4.8), the secret type (§4.10) | nothing |
| `Darkraise.Remote.Cryptography` | the internal kernels of R9 and their constant-time helpers; no public type | nothing, and not `Darkraise.Logging` |
| `Darkraise.Remote.Connections` | resolving and connecting: name resolution, the TCP connect, the SOCKS5 and HTTP CONNECT clients, the abstract `ConnectionRoute` and its direct and proxy routes | root |
| `Darkraise.Remote.Ssh.Transport` | packets, key exchange, ciphers, rekeying, keep-alive, the packet seam (below), `SshAlgorithms` and the members that name an algorithm | root, `Cryptography`, `Connections`, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Keys` | public and private key types, key file parsers, signatures, certificates, the host key verifier contract (§4.3) | root, `Cryptography` |
| `Darkraise.Remote.Ssh.KnownHosts` | the `known_hosts` store and the built-in verifier | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Agent` | the agent protocol client | root, `Ssh.Keys` |
| `Darkraise.Remote.Ssh.Authentication` | the authentication methods | root, `Ssh.Transport`, `Ssh.Keys`, `Ssh.Agent` |
| `Darkraise.Remote.Ssh.Channels` | the channel multiplexer and flow control | root, `Ssh.Transport` |
| `Darkraise.Remote.Ssh.Forwarding` | forwards and the SOCKS5 listener | root, `Ssh.Channels`, `Connections` |
| `Darkraise.Remote.Ssh.Configuration` | the `ssh_config` parser; it produces plain data | root |
| `Darkraise.Remote.Ssh` | the public face: `SshConnection`, its options, sessions, the resolver from `ssh_config` data to options | every `Ssh.*` row, root, `Connections` |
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
- The module references nothing else in core but `Darkraise.Logging`, which every row but `Cryptography` may use
  (a kernel logs nothing): not `Darkraise.Net`, `Darkraise.IO` or `Darkraise.DependencyInjection`.
- Every public type of the module carries `[Experimental("DRREMOTE001")]` until R27 removes it.

Four flows, walked through the table before it became tests:

- **Key exchange with host key verification.** `Ssh.Transport` parses the server's host key into a key type of
  `Ssh.Keys`, verifies the signature over the exchange hash with it, and calls the `IHostKeyVerifier` it was given.
  That interface, `HostKeyContext` and `HostKeyDecision` are declared in `Ssh.Keys`, where the key they carry is;
  `Ssh.KnownHosts` implements the interface, and the face passes the application's verifier down. This is why
  `Ssh.Transport` lists `Ssh.Keys`.
- **A jump-host connect.** `ConnectionRoute` is an abstract class in `Connections` with one operation: open a
  stream to an endpoint. The direct, SOCKS5 and HTTP CONNECT routes are in `Connections`; the route through
  another connection is a subclass in `Darkraise.Remote.Ssh`, over `OpenTcpAsync`. The transport and `Telnet` see
  only the base type, so a Telnet session through a jump host is the application passing an SSH route, with no
  reference from `Telnet` to `Ssh`.
- **A log call from the transport.** Allowed by the `Darkraise.Logging` rule above.
- **The algorithm policy.** `SshAlgorithms` is declared in `Ssh.Transport`, which negotiates from it. The face
  passes `SshConnectionOptions.Algorithms` to the transport unchanged, and `Ssh.Authentication` reads the
  signature algorithms from the transport.

**The packet seam.** `Ssh.Transport` hands decrypted packet payloads to the layers above it, and takes payloads
from them, through one internal interface. `Ssh.Authentication` and `Ssh.Channels` use only that interface, and
SFTP reaches the transport only through a channel. Their tests and fuzz targets supply an in-memory implementation
of it, so they need no key exchange, and no test-only cipher exists in the module (the `none` cipher stays on the
never-implemented list).

### 4.2 The Windows half

Namespace `Darkraise.Win32UI.Remote`, in `Darkraise.Win32UI`: the serial endpoint (configuring a COM port needs
Win32 calls), Pageant's window-message transport, and the Windows-protected secret store. Each implements a contract
of the core module (`ITerminalChannel`, the agent connection, the secret store interface) and references only the
core namespace that declares it and the root, whose exceptions it throws. A type that calls Windows itself is in
`src/Darkraise.Win32UI/Platform/Windows/Remote/`, in the same namespace and under the same rules; the others are in
`src/Darkraise.Win32UI/Remote/`. The secret store interface, `IRemoteSecretStore`, is in the root namespace, so §4.1's
table needs no row for it. The reference rule and the `[Experimental("DRREMOTE001")]` marking of this half's public types are
held by review, since §4.11 scans `Darkraise.dll` only. The OpenSSH agent on Windows is a named pipe and stays in
core (`NamedPipeClientStream`).

### 4.3 Contracts

The root namespace's contracts below are compiled by this epic, with exactly the members shown. The SSH contracts
are fixed here as shapes; the epic that first compiles one fixes its member list.

The terminal endpoint is what a terminal emulator drives, whatever is at the other end:

```csharp
namespace Darkraise.Remote;

public interface ITerminalChannel : IAsyncDisposable
{
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);   // 0: no more output
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
    ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default);
    ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default);   // false: the endpoint has no break
    Task<TerminalExit> Completion { get; }   // the exit status or signal; faulted when the link failed
}

public readonly record struct TerminalSize(int Columns, int Rows, int PixelWidth = 0, int PixelHeight = 0);

// How a session ended: an exit status, a signal name, or neither when the endpoint has no such notion.
public readonly record struct TerminalExit(int? ExitCode = null, string? Signal = null);

// A host, as a DNS name or an IP literal, and a port from 1 to 65535; the constructor throws ArgumentException
// for an empty host or a port outside that range. ToString is "host:port", an IPv6 literal in brackets.
public sealed record RemoteEndpoint(string Host, int Port);
```

An SSH shell, a Telnet session, a raw TCP session and a serial port implement it. Reading into the caller's buffer
is the shape that costs no allocation per read. The rules every implementer keeps:

- `ReadAsync` returns 0 only at an orderly end of output. When the link fails, output already received is
  returned first; once it is drained `ReadAsync` throws the `RemoteException` that names the cause, on that call
  and every later one, and `Completion` faults with the same exception.
- Output received before the end stays readable after `Completion` has completed: a reader drains until 0 or an
  exception, and does not stop at `Completion`.
- A break is a serial line condition, the Telnet break command and SSH's `break` channel request; a raw TCP session
  has none and returns false.

darkminal adapts the interface to its `ISessionTransport` in the application; the module knows nothing of
darkminal's types. Checked on paper against that interface as it is on 2026-12-07
(`darkminal/src/Darkminal.Sessions/ISessionTransport.cs`: a stream of `TransportEvent`s that own their bytes,
`Output`, `RootExited` with an exit code, `EndOfOutput` and `Failed`, beside `WriteAsync`, `ResizeAsync` and
`StopAsync` with a grace period): the adapter is a loop that reads into a buffer it owns and yields `Output`,
yields `EndOfOutput` on 0, `Failed` on an exception and `RootExited` from `Completion`, and stops by disposing the
channel. Pulling into the caller's buffer lets it read straight into the bytes it hands on, where a pushed buffer
would cost a copy.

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
  exit status. `OpenTcpAsync` is what a jump host is built on; a local forward opens the same `direct-tcpip`
  channel through `Ssh.Channels`, the row `Ssh.Forwarding` may reference.
- `SshConnectionOptions` is an options class, whose constructor takes what has no default: host, user name,
  `HostKeyVerifier`. The rest are properties: port, an ordered list of authentication methods, `Algorithms`
  (default `SshAlgorithms.Modern`), `Route` (default direct), `Limits`, keep-alive interval, the deadlines below, logger.
- Deadlines are per phase, because a connect includes the time a person spends answering. The connect timeout
  bounds the network connect, the identification exchange and the whole key exchange, its clock stopped while the
  verifier runs; each server round trip of authentication has its own deadline; a rekey has one too. Time spent
  inside an application callback (the verifier, a password or keyboard-interactive prompt) counts against none of
  them. A server that closes while the verifier waits fails the connect with a `RemoteConnectionException` that
  names the phase; one that closes during an authentication prompt, as it does when its login grace period ends,
  is the authentication failure of §4.8, carrying the attempts made so far and the connection failure as its
  inner exception.
- The transport runs over a `Stream`. `ConnectionRoute` yields that stream: directly, through a SOCKS5 or HTTP
  CONNECT proxy, or through `OpenTcpAsync` of another connection (§4.1). A jump chain is therefore connections
  whose routes name each other, with no special case in the transport.
- Host trust is one interface, in `Darkraise.Remote.Ssh.Keys`:

```csharp
public interface IHostKeyVerifier
{
    ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken);
}

public enum HostKeyDecision { Reject, Accept, AcceptCertificate }
```

  The transport asks only whether to go on, so the verifier answers accept or reject; remembering a key is the
  business of a store, not of the interface. `HostKeyContext` carries the endpoint, the offered key and its SHA-256
  fingerprint, and in `HostKeyAlgorithm` how the host signed. The module ships one verifier, over `known_hosts`
  (`Ssh.KnownHosts`). It accepts a key the store holds. It rejects without asking a revoked key and, unless the
  application sets `AsksAboutChangedKeys`, the changed key of a known host; about an unknown key, and with that option
  a changed one, it asks the application through a prompt callback of its own, which is told which of the two it is
  and answers reject, accept once, or accept and remember. The refusal, an `SshHostKeyException`, has in `KnownKeys`
  the keys the host is known by, and its message names the file and line of each. The verifier never stores a
  changed key without that explicit answer, and then replaces the host's old entry for that key type. Its rules for the file, which the user's own OpenSSH shares:
  - a write re-reads the file and replaces it atomically, keeping every line it does not understand;
  - a failed write does not fail a connection the user accepted: the connection goes on as accepted once, a
    warning is logged, and the verifier reports the failed write through a member of its own;
  - two connects that the same unknown host offers the same key ask once: the second waits for the first's answer
    and takes it; a different key asks again;
  - a `@cert-authority` line names an authority whose certificates are trusted for the hosts it covers. Such a host
    whose certificate does not count is unknown, and the prompt is told what was wrong with the certificate.

  No built-in verifier accepts every key. Options cannot be made without a verifier
  (`ArgumentNullException`); one set to null later is an `ArgumentException` before any I/O.
- Authentication methods are tried in the order given. A method the server refuses is not an error; when every
  method is exhausted the connect fails with `RemoteAuthenticationException`, which lists the methods tried and the
  methods the server still accepts.

### 4.4 Algorithm policy

`SshAlgorithms` is two named profiles and a way to build a list from the algorithms the module implements; an
algorithm is named by a member, never by a string the module might not know.

- **`Modern`**, the default. Key exchange: `mlkem768x25519-sha256`, `curve25519-sha256` and its older
  name `curve25519-sha256@libssh.org`, `ecdh-sha2-nistp256/384/521`. Host keys and signatures: `ssh-ed25519`, `ecdsa-sha2-nistp256/384/521`,
  `rsa-sha2-512`, `rsa-sha2-256`, `sk-ssh-ed25519@openssh.com`, `sk-ecdsa-sha2-nistp256@openssh.com`, and for host keys
  the certificate algorithm of each of these eight behind them. Ciphers: `aes256-gcm@openssh.com`,
  `aes128-gcm@openssh.com`, `chacha20-poly1305@openssh.com`, then `aes256-ctr` and `aes128-ctr` with
  `hmac-sha2-512-etm@openssh.com` or `hmac-sha2-256-etm@openssh.com`. AES-GCM leads where the processor has AES
  instructions, ChaCha20 otherwise. The transport epic fixes the final order inside this list, after row 3 has recorded
  what each server of the CI matrix offers. `Modern` is narrower than OpenSSH's default lists. Left out, with the
  reason: finite-field Diffie-Hellman and MACs that are not encrypt-then-MAC (in `Legacy`); `sntrup761x25519-sha512` (a
  second hand-written lattice kernel for a method OpenSSH now ranks below ML-KEM); `ssh-mldsa44-ed25519` (no consumer,
  and a login of today cannot be forged later); `aes192-ctr` (every server that offers it offers the 128- or 256-bit
  one); the UMAC MACs (one more hand-written kernel); `hmac-sha1-etm@openssh.com` (SHA-1, in `Legacy`). A server that
  needs one of these fails with an `SshAlgorithmException`, a `RemoteProtocolException` that names both lists and says
  whether `Legacy` would reach it.
- **`Legacy`**, opt-in per connection, never a global switch: `Modern` first, and behind it what old gear needs:
  finite-field Diffie-Hellman (`diffie-hellman-group16-sha512`, `diffie-hellman-group18-sha512`,
  `diffie-hellman-group14-sha256`, `diffie-hellman-group-exchange-sha256`, `diffie-hellman-group14-sha1`), the MACs
  `hmac-sha1-etm@openssh.com`, `hmac-sha2-512`, `hmac-sha2-256` and `hmac-sha1`, `ssh-rsa` with SHA-1 for host keys and
  logins and never for a certificate, and RSA keys from 1,024 bits. Each of them is tested against a server of the CI
  matrix that has it. The module never chooses it by itself, and a connection that uses something of it says so.
- **Strict key exchange** is offered always and enforced whenever the server offers it. Without it,
  `chacha20-poly1305@openssh.com` is not negotiated (the Terrapin attack, CVE-2023-48795).
- **Never offered or negotiated by a connection** (the never-implemented list): SSH protocol 1; the `none` cipher and MAC; CBC ciphers; RC4; 3DES; DSA; MD5-based MACs;
  compression; GSSAPI; host-based authentication. Recent client vulnerabilities cluster in exactly these, and
  OpenSSH has removed or disabled most of them. An epic that needs one amends this list in its own spec.
  Decrypting a key file is not negotiation: AES-256-CBC inside a PuTTY key file (R19) is outside this list, and
  whether row 7 reads traditional encrypted PEM files, whose key derivation is MD5, is fixed by row 7 through
  RG6's allow list.
- **A configuration file never weakens a connection silently.** The `ssh_config` parser (R17) returns every
  directive it did not apply, with its file and line; the resolver in `Darkraise.Remote.Ssh`, which turns the
  parser's plain data into connection options, maps algorithm names to members and reports a name it does not
  know. The module starts no process, so `ProxyCommand` and `Match exec` are never applied. The resolver fails
  when a directive of a security-relevant set was not applied (how the host is reached, which algorithms are
  allowed, how its key is checked), unless the application says to go on; the README of the module lists the set
  under Reading ssh_config.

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
- **Each kernel is proved by every one of these four that exists for it, and by no fewer than two,** because a
  verifier that accepts a malformed signature passes every test against an honest server:
  - known-answer tests from its specification (RFC 7748, RFC 8032, RFC 8439, FIPS 203);
  - the Project Wycheproof vector sets for X25519, Ed25519, ChaCha20-Poly1305 and ML-KEM, which hold the cases the
    specifications' own vectors lack (low-order and non-canonical points, a non-canonical `S`, carry edges), kept
    as test assets with their notice. An all-zero X25519 result and an Ed25519 signature whose `S` is not below the
    group order are rejected;
  - a cross-check against the platform wherever the running platform has the same function: the ChaCha20 and
    Poly1305 kernels composed as the standard AEAD must equal `ChaCha20Poly1305`; managed ML-KEM must interoperate
    with `MLKem`; AES-CTR must equal a counter mode built block by block; X25519 must equal the runtime's own type
    once a runtime has one. Row 3 records `MLKem.IsSupported` for each CI runner; where it is false the ML-KEM
    cross-check is a skipped test on both hosts, and row 4's spec says on which machines it ran;
  - a differential test against OpenSSH in the CI matrix for the two the platform cannot check: signatures made by
    the Ed25519 kernel verify with `ssh-keygen -Y verify` and signatures made by `ssh-keygen -Y sign` verify with
    the kernel, and an altered signature is rejected by both; X25519 is exercised by every key exchange of the behaviour suite.
- **Constant time is reviewed, not assumed.** The "Remote review" gate (R26) has the reviewer name, for each kernel
  a change touches, every line where a secret could reach a branch, a table index or a variable-time instruction,
  as gate 7 names bounds checks. Row 2's spike reads the code the JIT and the NativeAOT compiler emit for the field
  arithmetic first.
- **Vector kernels follow the existing SIMD rule** (`SimdGuardTests`): a scalar path, a 128-bit twin for every
  wider path, each width exercised by the NativeAOT check app. That rule lets one type of core read the
  acceleration flags, `Darkraise.Imaging.Pixels.SimdSupport`, which `Cryptography` may not reference: the kernels
  read the flags through a probe of their own in `Darkraise.Remote.Cryptography`, and row 4 adds that type's name
  to the list `SimdGuardTests` pins.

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
  allocation (R7b). The writer serves channels in turn, one packet each, so a keystroke waits behind at most one
  packet of each other channel, never behind a queued transfer.
- The receive loop never awaits the socket either. What it must send itself (window adjustments, key exchange
  replies, answers to global requests and to `ping@openssh.com`, channel-open failures) goes into the writer's
  queue, and the replies owed to a peer that has stopped reading are capped in `RemoteLimits`; a breach ends the
  connection with `RemoteProtocolException`.
- Data a peer sends beyond the window it was given is never buffered. Whether the rest of the connection survives
  it (OpenSSH discards the excess) is fixed by row 8 from its interoperability runs.
- What a connection buffers for receive is at most the sum of its channels' windows. `RemoteLimits` caps the
  channel count, the window of one channel and that sum; windows stop growing at the sum's cap. The same cap
  holds at a channel's opening; whether an open that would pass it is refused or opens with a smaller window is
  fixed by row 8.
- Rekeying is transparent to channels: writes wait, reads continue. A key exchange the peer does not finish
  within the rekey deadline (§4.3) ends the connection with `RemoteTimeoutException`.

Note (2026-12-23), what the transport and the channels decided. The writer serves the channels in turn, one packet
each, and gathers what is waiting into one output buffer of 132 KiB, which it writes at once: room for two packets
instead of four halved the throughput of a large transfer. So a keystroke waits behind at most one output buffer
(four packets) and one packet of each other channel, never behind the rest of a queued transfer. When nothing else is
waiting it is one packet, sent at once. Data beyond a channel's window ends the connection with
`RemoteProtocolException`. An open that would pass the cap on the sum of the windows gets a smaller window, never
below one packet (`RemoteLimits.MaxChannelPacketLength`), and only the cap on the number of channels refuses one.

### 4.8 Failure model

One exception family, as in the data module:

| Type | Raised when | `IsTransient` |
|---|---|---|
| `RemoteException` | the base; carries `IsTransient`: the same call, unchanged, may succeed later | |
| `RemoteConnectionException` | name resolution, connect, a proxy's refusal, a lost link, a disconnect the server sent (its reason code and its message, escaped, are carried) | true, but false for a proxy's refusal and by reason code for a server's disconnect (row 5 fixes the mapping) |
| `RemoteProtocolException` | the peer broke the protocol or a limit, or no algorithm could be agreed (both lists named) | false |
| `RemoteHostKeyException` | the verifier rejected the key; carries the context | false |
| `RemoteAuthenticationException` | every method was refused, or the server disconnected during authentication; carries each attempt made (the method, and the key's fingerprint for a key) and the methods the server still accepted | false |
| `RemoteTimeoutException` | a deadline of §4.3 or a keep-alive deadline passed; names the phase | true |

A server that disconnects during authentication, as one does when an agent offers more keys than it allows, is an
authentication failure with the attempts made so far, not a lost link.

This epic compiles the six types in the root namespace, each with a message, an optional inner exception, the
`RemoteEndpoint` it concerns when there is one, and `IsTransient`: fixed by the type for four of them as the
table says, and given to the constructor of `RemoteException` and `RemoteConnectionException`, whose constructors
are public because the Windows half throws them too. The root namespace may reference no protocol namespace, so
what the table says a type carries beyond that (a disconnect's reason code and message, the attempts made, the
host key's context, the phase) is added by the epic that first throws it, row 5 or row 7, as members of plain
types or on a derived type in its own namespace.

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

### 4.10 Untrusted text, secrets and diagnostics

- Text a peer supplies (the identification string, banners, disconnect and SFTP status messages,
  keyboard-interactive prompts, file names) is data. Before it enters a log line or an exception message its
  control characters are escaped, by a helper of the module's own that does what the data module's internal
  `LogText` does for server messages (the module may not reference `Darkraise.Data`, so the few lines are
  repeated). An application that shows it in a terminal gets it through a member documented as untrusted.
- A password, passphrase or private key never crosses the public API as a `string`. The root namespace holds one
  secret type that owns a buffer and clears it on disposal; callbacks hand secrets over in it. Nothing logs it.
- What is logged is fixed here, so that no epic invents its own and a trace never becomes the place a secret
  leaks. Information: connected (the endpoint, the server's identification, the negotiated algorithms),
  authenticated (the method), closed (the cause). Warning: an unanswered keep-alive, a `Legacy` algorithm
  negotiated, a limit breached, a host key that could not be stored. Debug: the start and the end of each phase
  (resolve, connect, identification, key exchange with both algorithm lists, the wait for the verifier, each
  authentication attempt with its method, key fingerprint and outcome, a rekey), a channel opened or closed, a
  window reaching zero. Trace: the type and length of each packet. Payload bytes and secrets are logged at no
  level.
- A connect in progress reports its phase to the application through a callback in the options, so a caller that
  logs nothing can still say where a stalled connect stands.

### 4.11 Guard tests

`tests/Darkraise.Tests/Remote/Guards`, on xUnit, where the reflection guards live. They reuse the data module's
`GuardScanner`, which stays where it is (`tests/Darkraise.Tests/Data/Guards`); editing it from this worktree is
the exception of decision 10, and it covers four files only. The scanner is bound to the data
module in more than its layer table, so the plan puts each of these behind the rules it is given, with the data
module's values as they are today, and the data guard tests stay green unchanged:

- the root namespace (a parameter already);
- the experimental diagnostic id, a constant `DRDATA001` today;
- the names the rules are reported under, a mapping and not a prefix: G1 and G2 as RG1, G3 as RG2, G4 as RG3, G5
  as RG4, G6 as RG5;
- the layer table, a static class with the data module's provider cases today: the scanner takes the question
  "may this type reference that one" from its rules, and the Remote table of §4.1 is a second answer to it, with
  its own outside-namespace rule (`Darkraise.Logging` for every row but `Cryptography`, nothing else in core);
- two kinds of rule the scanner does not have: a namespace that may hold no public type (RG5) and framework types
  no member may reference (RG6; today the scanner judges no type of another assembly).

As for the data module, two sets of tests use each rule: over `Darkraise.dll` filtered to `Darkraise.Remote` and
`Darkraise.Remote.*` (zero violations, binding from this epic's own types on), and over fixture types that
each break one rule or come close without breaking it. The Remote fixtures live under a root of their own,
`Darkraise.Tests.Remote.Guards.Fixtures`, never under the data fixtures' root, whose list of names a data test
pins. A typo in the production filter would pass forever, so the
production scan asserts that it saw `Darkraise.Remote.RemoteException`, as the data fuzz guard pins its first
driver.

| Rule | Requirement |
|---|---|
| RG1. No reference to `System.Reflection.Emit`, `Type.MakeGenericType`, `MethodInfo.MakeGenericMethod`, `Activator.CreateInstance(Type, …)`, `Type.GetType(string, …)` or the `Compile` members of expression trees (the data module's G2, here with no allow list) | R2 |
| RG2. The reflection invoke members of the data module's G3 only from the types on a list in the test, which starts empty | R2 |
| RG3. `UnconditionalSuppressMessage` only on the members on a list in the test, which starts empty | R2 |
| RG4. The layer table of §4.1, in every position metadata can hold a type (the positions of the data module's G5) | R1 |
| RG5. Every top-level public type carries `[Experimental("DRREMOTE001")]`; no public type is declared in `Darkraise.Remote.Cryptography` | R3, §4.1 |
| RG6. No reference to `DSA` and its subclasses, `MD5`, `HMACMD5`, `TripleDES`, `DES`, `RC2` or any type of `System.IO.Compression`, except from the types on a list in the test, each with its reason; the list starts empty | R5, §4.4 |
| RG7. Every `.cs` file under `src/Darkraise/Remote` declares exactly one namespace, file-scoped, `Darkraise.Remote` or one that starts with `Darkraise.Remote.`; a block-scoped namespace is a fault, as in the data rule it copies | R1, R2 |
| RG8. Each of the eleven parsing namespaces (`Connections`, `Ssh.Transport`, `Ssh.Keys`, `Ssh.KnownHosts`, `Ssh.Agent`, `Ssh.Authentication`, `Ssh.Channels`, `Ssh.Forwarding`, `Ssh.Configuration`, `Sftp`, `Telnet`) that holds a type, a type in a sub-namespace counting for its parent as in the layer table, has a fuzz target of its own: a target in `FuzzTargets.All` whose id starts with `remote-`, the namespace below `Darkraise.Remote` in lower case with its dots as hyphens, and `-` (`remote-ssh-transport-packets` for `Ssh.Transport`), and the asset `fuzz.<that id>` in the verification register | R4 |

The whole of `Darkraise.dll` is already held to the shared framework by the data module's G7, to no native import by
`CorePortabilityTests`, and to zero warnings by the core build.

Known limit: RG6 sees types, not modes. A CBC cipher is `Aes` with a mode, which no metadata scan can tell from
counter mode; that part of the never-implemented list is left to the transport epic's negotiation tests and to
review. RG6 does not see an algorithm named by value either: `IncrementalHash.CreateHash(HashAlgorithmName.MD5)`,
and every other member that takes a `HashAlgorithmName`, references neither `MD5` nor `HMACMD5`, so MD5 reached that
way is left to the key file and transport epics' tests and to review as well.

### 4.12 How the later epics are tested

Fixed here so every epic lands in the same places: row 3 creates the support project, the behaviour-suite harness
and the servers; row 5 adds both scripted peers.

- **Unit and protocol tests** go to `tests/Darkraise.Core.Tests/Remote`, on `Darkraise.Testing`, so they run under
  the JIT and as the NativeAOT binary on every push. A protocol test drives the module against a scripted peer; no
  test needs a network. The peer has two forms: for the layers above the transport, an in-memory implementation of
  the packet seam (§4.1), which runs no cryptography and is what R7(b) measures against; for the transport itself,
  a scripted server side over an in-memory stream, written by row 5 with the module's own kernels.
- **The support project**, `tests/Darkraise.Remote.Testing`, created by row 3, holds the behaviour suite and,
  from row 5, both peers, and is
  granted the core library's internals, as `Darkraise.Data.Testing` is. The benchmark app has no such grant and
  needs none: its rows use the public API against a real server.
- **The behaviour suite** (R6) is written once there and runs against servers started in containers by a
  `tools/remote/servers.py` beside the data module's. The servers are announced through
  `DARKRAISE_REMOTE_SERVERS`; unset, the server tests skip; set and wrong, they fail.
- **Fuzz targets** are added to `FuzzTargets.All` (`tests/Darkraise.Imaging.Testing/Fuzzing`), which
  `tests/Darkraise.Fuzzing` runs; gate 4's floor then covers them. A target of a layer above the transport enters
  at the packet seam.
- **Benchmarks** (R24) are rows of `tests/Darkraise.Benchmarks` with OpenSSH's client as the native reference.
- **The NativeAOT check app** checks the root namespace's types and the kernels, and nothing else of this module. `ModuleGuardTests` demands a
  check for every folder under a CS1591-error `.editorconfig` that holds a `.cs` file; a check covers its own
  folder and the folders above it, which would be twelve checks for this module. This epic adds one check, registered under `Remote`, that exercises the
  root namespace's types natively; it covers that folder alone. The kernels' checks register under
  `Remote/Cryptography`, added by row 4 with the folder's first `.cs` file. The other folders take allow-list entries that do not overlap it (`Remote/Connections`, `Remote/Ssh`,
  `Remote/Sftp`, `Remote/Telnet`), each added by the epic that adds the folder's first `.cs` file, because their
  tests run natively on every push in `darkraise-core-tests`. One entry `Remote` would not do: the guard reports
  a folder that is both allow-listed and covered.
- **Negative tests** start from the 2026 advisories against SSH.NET (zero remote packet size, unbounded
  identification read, path traversal, unchecked collection sizes) and the fixes OpenSSH 10.4 to 10.6 made in its
  client.

Note (2026-12-09), refined by the test servers spec (§3.4, §3.5, decisions 7, 14 and 16): the behaviour suite has
no hand-written list or runner. A behaviour test is an ordinary theory of `darkraise-core-tests` in
`Darkraise.Tests.Remote.Behaviour`, with the trait `Category=RemoteServer` and one row per announced server, so it
runs under the JIT and as the NativeAOT binary like every other test of the host. The support project
`tests/Darkraise.Remote.Testing` holds the servers-file reader (`RemoteServers`) and the identification probe and,
from row 5, both scripted peers; it is granted the core library's internals by row 5, with the peers that need
them, not by row 3. `DARKRAISE_REMOTE_REQUIRE` names the server ids that must be announced.

### 4.13 Delivery of this epic

One plan in the workspace `../darkraise-framework-remote`. It adds:

- `src/Darkraise/Remote`: the root namespace's contracts of §4.3 and §4.8, one type per file, each public type
  documented and marked `[Experimental("DRREMOTE001")]`;
- `src/Darkraise/Remote/README.md`: the module's status, the layer table, the rules of §4.4 to §4.10, the guard
  rules with their empty allow lists, the path of this spec, and one sample section, the loop that reads an
  `ITerminalChannel` to its end under the rules of §4.3, equal to the body of a test as gate 8 asks;
- `src/Darkraise/Remote/.editorconfig` making CS1591 an error;
- `tests/Darkraise.Core.Tests/Remote`: the tests of the contracts, on `Darkraise.Testing`, so they run under the
  JIT and natively; the test projects that use the module silence `DRREMOTE001` as they do `DRDATA001`;
- `tests/Darkraise.AotTests`: the `Remote` check of §4.12;
- `tests/Darkraise.Tests/Remote`: the README sample's test and the test that holds the README to it, and under
  `Guards` the layer table, the rules, their fixtures and the tests;
- `tests/Darkraise.Tests/Data/Guards`: the four scanner files of decision 10;
- `CLAUDE.md`: the module under Project Architecture and Namespace Conventions (saying which types it holds so
  far), and under Git Workflow the rule that Remote work has one worktree, `../darkraise-framework-remote`.

Each task is verified by a filtered `tools/test.sh --project core` run on the dev host, and the branch is pushed for
CI once, at the end of the epic (`ALLOW_PUSH=1`, as the standing rule allows for a `feat/**` branch). The branch's
last commit passes the push run on `ubuntu-24.04`. The contracts are plain portable types and the guard tests read
metadata and source files only, so this epic needs no Windows or macOS dispatch (decision 9).

### 4.14 Handed to later epics

- Row 2 (the spike) answers the riskiest assumption before row 4's spec is written: the four measurements named
  there.
- Row 3 decides the trait and the count-agreement rule of the behaviour suite, the server images and their digests,
  and declares R26's gates and gate amendments before the first parser epic. No client of the module exists until
  row 5, so row 3 proves its servers with OpenSSH's own client and records what each offers (key exchange, host
  key, cipher and MAC lists), which row 5 fixes `Modern`'s order from.

  Note (2026-12-09), what row 3 decided (test servers spec): the trait is `Category=RemoteServer` and the two runs
  agree when the JIT and NativeAOT runs of those tests have the same counts (`Remote runs agree`); the servers are
  OpenSSH 10.6p2, OpenSSH 8.9p1 and Dropbear 2026.94, built from tarballs pinned by SHA-256 on a `debian:bookworm-slim`
  base pinned by digest (`tools/remote/compose.yml` and its Dockerfiles); the record of what each offers is
  `tools/remote/offers.json`; the gates are gate 11 and the Remote clauses of gates 2, 4, 5, 7 and 8. Row 3 hands row 5
  the swap of the client audit command and of gate 5's stand-in clause for the module's client, with the exact
  comparison with `Modern`, the compression list included; the deletion of the probe and its test; the internals
  grant; raising `--minimum-expected-tests 4` of the Remote tests steps; and register rows 31 and 32.
- Row 5 adds `RemoteLimits` with its transport defaults, `ConnectionRoute` with its direct route, and what the
  connection and timeout exceptions carry beyond this epic's members (§4.8); R4 binds every row from row 5 on and
  R8 from this epic on. It fixes the final order of `Modern` and adds the transport's zero-allocation test
  (R7(b)).
- Row 8 fixes what a peer's data beyond its window does to the connection, and what opening a channel does when
  the sum of windows is at its cap (§4.7).
- Row 7 fixes the secret type of §4.10 and with it the callbacks of password and keyboard-interactive, and what
  the authentication exception carries (§4.8).
- Row 9 fixes the remote file-system abstraction; whether Win32UI's file-dialog browsing logic can take it as a
  provider is checked there, not assumed here.
- Row 18 begins with its own research: Windows credential storage was not covered on 2026-12-07.

## Acceptance

A1. [test, high] Scanned with the filter `Darkraise.Remote` and `Darkraise.Remote.*`, `Darkraise.dll` has zero violations of rules RG1 to RG6, and the scan saw `Darkraise.Remote.RemoteException`.
A2. [test, neg, high] For each of RG1 to RG3, one fixture per member the rule names is reported with its type and the member's name, and fixtures that use near neighbours of the forbidden members are not reported; for RG2 and RG3, a fixture on the rule's allow list is not reported for the member the list allows.
A3. [test, neg, high] With fixture namespaces standing for the rows of §4.1, every reference the table does not allow is reported when made by a call in a method body, and for one such pair the reference is reported in each metadata position RG4 lists.
A4. [test, high] Fixtures for every reference §4.1 allows are not reported, a sub-namespace is checked as its parent's row, a reference to `Darkraise.Logging` is allowed from every fixture row but `Cryptography` and reported from that one, and a reference from any fixture row to another core namespace is reported.
A5. [test, neg, high] A public fixture type without `[Experimental("DRREMOTE001")]`, one with a different diagnostic id, and a public type in the fixture `Cryptography` namespace, with the attribute and without it, are reported by RG5; a non-public type and a public nested type inside an attributed type are not.
A6. [test, neg, high] One fixture per type of RG6's list (`DSA`, `MD5`, `HMACMD5`, `TripleDES`, `DES`, `RC2`), one that references a subclass of `DSA`, and one that references `System.IO.Compression.ZLibStream` are each reported by RG6; a fixture that references `SHA256`, `Aes` and `HMACSHA1` is not; a fixture on RG6's allow list is not reported for the type the list allows.
A7. [test, neg, high] A source file planted under a copy of the module folder that declares a namespace outside `Darkraise.Remote`, one that declares two namespaces, one that declares no namespace, and one that declares a block-scoped namespace are reported by RG7; `src/Darkraise/Remote` itself reports nothing.
A8. [test, neg, high] Given namespace, target and asset lists, RG8 reports a parsing namespace (`Ssh.Authentication` and `Ssh.Forwarding` among them) that holds a type and has no target whose id carries its prefix, one whose target has no `fuzz.` asset, and one whose only target carries another namespace's prefix; it reports nothing for a namespace that has both or holds no type, nor for `Darkraise.Remote.Cryptography` or the root namespace. Run over the namespaces of `Darkraise.dll`, `FuzzTargets.All` and the verification register, RG8 reports nothing.
A9. [test, high] After the scanner takes its experimental id, rule names and layer table from its rules, the data module's guard tests pass with no edit to a `*Tests.cs` or `*.acceptance.cs` file of `tests/Darkraise.Tests/Data/Guards`; only `GuardScanner.cs`, `LayerTable.cs`, `GuardRules.cs` and `GuardFixtures.cs` change.
A10. [test, high] `CorePortabilityTests` passes and the core project builds with zero warnings on the push run.
A11. [demo, high] `src/Darkraise/Remote/README.md` holds the module's status, the layer table of §4.1, the rules of §4.4 to §4.10, the guard rules with their empty allow lists and the path of this spec; `CLAUDE.md` lists the module and its namespaces, says which types the module holds so far, and states the one-worktree rule for Remote work.
A12. [test, high] `src/Darkraise/Remote/.editorconfig` sets `dotnet_diagnostic.CS1591.severity = error`, read by a test with the rule `ModuleGuard` applies.
A13. [test, neg, high] `new RemoteEndpoint(host, port)` throws `ArgumentException` for an empty host, for port 0 and for port 65536, and accepts ports 1 and 65535; `ToString` gives `example.org:22` for a name and `[::1]:22` for an IPv6 literal; two endpoints with the same host and port are equal.
A14. [test, high] Each of the five derived exception types is a `RemoteException` and keeps its message, inner exception and endpoint; `IsTransient` is false for the protocol, host key and authentication types and true for the timeout type, and for `RemoteException` and `RemoteConnectionException` it is what the constructor was given.
A15. [test, high] The README's sample section equals the body of its test, and that test, run against an in-test `ITerminalChannel`, reads every byte written before an orderly end and then 0, and for a channel that fails reads the bytes received before the failure and then sees the `RemoteException` that `Completion` faults with.
A16. [test, high] `ModuleGuardTests` passes with a check registered under `Remote` in the NativeAOT check app and no allow-list entry for the folder, and the check constructs an endpoint and each exception type and verifies what A13 and A14 state for them.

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

- that the hand-written kernels are correct, constant-time in shape and fast enough. Register row 2 is a throwaway
  spike that measures four things under the JIT and as a NativeAOT binary before row 4's spec is written, and row
  4 does not start without it: (1) X25519 against the RFC 7748 vectors, the code both compilers emit for its field
  arithmetic, and its cost per exchange; (2) the cost of one Ed25519 signature and one verification, which with
  (1) is the cryptography's share of R7(c); (3) the throughput of ChaCha20 and Poly1305 in OpenSSH's construction
  on 32 KiB packets, beside the platform's `ChaCha20Poly1305` and beside the rate OpenSSH's own `sftp` reaches
  with that cipher on the same machine; (4) managed ML-KEM-768 key generation and decapsulation against the
  FIPS 203 vectors, with their cost and the code both compilers emit, where a division on a secret is the known
  failure. (1) fails when a vector fails under either compiler, or when the code
  either compiler emits for the field multiplication, the squaring, the conditional swap or the ladder step holds
  a conditional branch, a table index or a division whose operand derives from the scalar; (4) fails the same way for a division or branch on a secret coefficient. (1) and (2)
  together pass when one key generation, one agreement, one signature and one verification take at most 0.25
  times the wall time `ssh` needs to connect and authenticate on the same machine, the whole headroom of R7(c).
  (3) is measured on
  Linux x64 against the OpenSSH that R7(a) is measured against, and passes when the kernel alone runs at 1.5
  times that `sftp` rate or more, the margin the rest of the receive path needs to reach R7(a); below it, R7(a)
  is restated for ChaCha20 at the next spec review instead of being found missed at row 9.
- that managed ML-KEM-768 interoperates with OpenSSH's `mlkem768x25519-sha256`. The spike measures its cost and
  shape (4); row 4's first task checks it against `MLKem` on a platform that has it, and row 5 against a real
  server.
- R7's numbers. They are proposals until rows 7, 8 and 9 measure them; no published throughput figure for a managed
  SSH client against OpenSSH was found by the research.

Row 2's spike measured these on 2026-12-08 (docs/dforge/notes/2026-12-08-remote-crypto-spike.md): measurement 1 pass,
the cost of measurements 1 and 2 pass (0.005 against 0.25), measurement 3 fail (1.354 against 1.5: the default
NativeAOT build misses the bar in both attempts), measurement 4 pass.

## Critic findings

The architecture critic (2026-12-07): 0 Blocker, 3 High, 14 Medium, 7 Nit. Its code citations were checked against
the repository before anything was changed.

High, all fixed:

- R7 was measured only at row 19 and the spike covered curve25519 alone — fixed: each number lands with the epic
  that builds its path, the cipher of R7(a) is named, gated or reported is stated (§3.1), and the spike measures
  Ed25519 and ChaCha20-Poly1305 throughput with a pass bar (Riskiest assumption).
- X25519 and Ed25519 rested on RFC vectors only and constant time had no check — fixed: Wycheproof vectors, a
  differential test against OpenSSH, the rejection rules, and a review clause in the "Remote review" gate (§4.5,
  R26).
- The layer table had not been walked through with the contracts — fixed: `Ssh.Transport` may reference
  `Ssh.Keys`, the verifier contract is in `Ssh.Keys`, `ConnectionRoute` is abstract with its SSH route in `Ssh`,
  `Darkraise.Logging` is allowed from every row but `Cryptography`, and the three flows are written out (§4.1).

Medium:

- With no `none` cipher every scripted peer is a server-side SSH — fixed: the packet seam (§4.1) and the two peers
  and the support project (§4.12).
- The write side of the receive loop was undefined — fixed: five rules in §4.7.
- One connect timeout spanned the user's answers — fixed: deadlines per phase (§4.3).
- A server's disconnect had no place in the failure model — fixed: §4.8, with `IsTransient` per type.
- What is logged was not stated — fixed: §4.10.
- `HostKeyDecision` mixed the transport's question with the store's action — fixed: accept or reject, and the
  `known_hosts` verifier's prompt and file rules (§4.3).
- `Modern` was not what decision 6 said — fixed: decision 6 reworded, the omissions listed with reasons (§4.4),
  row 3 records what each server offers (§4.14).
- R26 left gates 7 and 8 unable to pass a Remote change — fixed: R26.
- Reusing `GuardScanner` needs more than the table as a parameter — fixed: the list in §4.11.
- RG8 did not say which asset satisfies which namespace — fixed: the id form, and the target as well as the asset
  (§4.11, A8).
- `ITerminalChannel`'s failure signal was ambiguous and had no consumer check — fixed: the three rules, the break,
  and the paper check against darkminal's interface (§4.3).
- `ssh_config` directives that cannot be honoured had no policy — fixed: §4.4.
- R7(b) demanded exactly zero from a process-wide counter — fixed: the NativeAOT binary, keep-alive off, best of
  five (§3.1).
- A `Remote` module check understated what `ModuleGuardTests` demands — fixed: checks under `Remote/Cryptography`
  and allow-list entries for the other folders (§4.12, as the spec review ruled).

Nit:

- R23's secret store has no caller inside the module — not changed: the scope list is the owner's, and row 18's
  spec names the caller.
- Row 3 builds servers before any client exists — fixed: it proves them with OpenSSH's own client (§4.14).
- Nothing pins the production scan's filter — fixed: §4.11.
- "As `LogText` does" means a second copy — fixed: said so (§4.10).
- The Windows half's reference rule is checked by nothing — fixed: said to be held by review (§4.2).
- Fuzz targets register in `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs` — fixed: §4.12.
- A6 carried its question inside the acceptance item — answered at the spec review: the owner kept the guard
  (decision 12) and A6 lost its question; RG7's block-scoped case — fixed (§4.11, A7).

## Review rulings

The spec review (2026-12-07, one round; no Blocker or High finding left open). Each ruling is applied above.

- Decision 3 and register row 1 — RG8 enforces R4, so both name R4.
- R7, closing paragraph — "misses its bar", since (a) is a floor and (c) a ceiling.
- R7(b) — the test runs alone, and under the JIT it runs and asserts nothing about the counter, so both hosts count it as passed.
- R7(c) — measured against the server of (a) with `curve25519-sha256` forced on both clients.
- R10 and R11 — host key parsing, signature verification and the verifier contract move to row 5, which no key exchange completes without; row 6 keeps `known_hosts` and the built-in verifier.
- R4 and R8, §4.14 — row 5 adds the root namespace's first types and the direct route; R4 and R8 bind every row from row 5 on. Superseded in part by decision 3: this epic adds the terminal endpoint, `RemoteEndpoint` and the exception family, and R8 binds from this epic on.
- §4.1 and §4.4 — `SshAlgorithms` is declared in `Ssh.Transport`; a fourth flow covers the algorithm policy; the resolver in `Darkraise.Remote.Ssh`, not the parser, maps algorithm names to members.
- §4.3, `OpenTcpAsync` — a local forward opens its channel through `Ssh.Channels`, not through the face.
- §4.2 — row 18 fixes the namespace of the secret store interface; the Windows half's reference rule and `[Experimental]` marking are held by review.
- §4.3 deadlines — the connect timeout bounds the whole key exchange, its clock stopped while the verifier runs.
- §4.3 deadlines against §4.8 — a server that closes during an authentication prompt is an authentication failure with the connection failure as its inner exception.
- §4.3, a failed `known_hosts` write — reported through a member of the verifier, not through `SshConnectionInfo`.
- §4.3, two connects to an unknown host — asked once only when the same key is offered; a different key asks again.
- §4.3 `ITerminalChannel` — output received before a link failure is returned before `ReadAsync` throws.
- §4.4 `Modern` — `aes192-ctr`, the UMAC MACs and `hmac-sha1-etm@openssh.com` are named among the omissions, each with its reason.
- §4.4 never-implemented list and R5 — the list is what a connection never offers or negotiates; decrypting a key file is outside it.
- §4.5, the four proofs — each kernel is proved by every one that exists for it and by no fewer than two; row 3 records `MLKem.IsSupported` per CI runner.
- §4.5 vector kernels — the kernels read the acceleration flags through a probe of their own, which row 4 adds to the list `SimdGuardTests` pins.
- RG8 and §4.6 — `Ssh.Authentication` and `Ssh.Forwarding` are parsing namespaces; a type in a sub-namespace counts for its parent.
- §4.7 — the cap on the sum of windows holds at a channel's opening; row 8 fixes what an open at the cap does.
- §4.11 — the rule names are a mapping (G1 and G2 as RG1, and so on), and the Remote fixtures have a root of their own.
- §4.12 NativeAOT check app — checks register under `Remote/Cryptography` and the other folders take allow-list entries that do not overlap it; one entry `Remote` would fail the guard. Decision 3 adds a check under `Remote` itself in this epic.
- §4.12 and register row 3 — row 3 creates the support project, the harness and the servers; row 5 adds both scripted peers.
- A2 — the allow-list clause applies to RG2 and RG3 only; RG1 has no allow list.
- A5 — a public type in the fixture `Cryptography` namespace is reported with the attribute and without it.
- A7 — a file that declares no namespace is among the planted files.
- A8 — RG8 also reports nothing over the real namespaces, targets and register.
- A9 — no `*Tests.cs` or `*.acceptance.cs` file of the data guards is edited; four named support files change.
- A11 and A12 — A11 names the module's status; A12 holds the `.editorconfig`.
- Riskiest assumption — what fails measurement (1) is stated, and (3) is measured on Linux x64 against the OpenSSH of R7(a).
- Register row 2 — retitled for the three kernels it measures.
