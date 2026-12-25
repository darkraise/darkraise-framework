# Part 6 contract: forwarding, jump hosts, agent forwarding, reconnect, ssh_config

Built on `contract-transport.md` (part 3) and `contract-login.md` (part 4) in `docs/dforge/work/2026-12-23-0110-remote-ssh`: what the first section of part 3 says, the notation included, holds here, and the rules of both are cited by letter
and number. "OpenSSH" is 10.6p2, read in its source; what is said of `ssh_config` was tried with `ssh -G`. `Ssh.Forwarding` names only the root, `Ssh.Channels` and `Connections`, `Ssh.Configuration` only the root, so neither calls a member
whose signature has an `ISshPacketLink`.

`RemoteLimits` gains, each as `int … {init}`: `MaxConfigurationLength` 4 MiB and `MaxConfigurationFiles` 1,024, both of what one pass over the files reads for one host, a file read twice counting twice · `MaxConfigurationLineLength` 64 KiB ·
`MaxConfigurationDepth` 16 nested `Include`s (O) · `MaxJumpHosts` 16. A forwarded connection is a channel and counts against `MaxChannels`.

## `Darkraise.Remote.Ssh.Channels`: channels the server opens
```csharp
internal delegate void SshChannelOfferHandler(SshChannelOffer offer, ReadOnlySpan<byte> extra);  // on the receive loop, under no lock: parse, start the work, return; what it throws ends the connection (S2). extra: what stands behind the maximum packet
internal sealed class SshChannelOffer { string ChannelType;  SshChannel Accept();  void Refuse(SshChannelOpenFailure reason, string message); }  // answered once, from any thread, now or later; a second answer is an InvalidOperationException
internal sealed class SshChannelMultiplexer  // gains
{   void HandleOffers(string channelType, SshChannelOfferHandler handler);  RemoteLimits Limits;  RemoteEndpoint Endpoint;  ISimpleLogger? Logger;  TimeProvider Time;  // one handler per type; the rest is its link's, for layers that may not name the link
    Task<ReadOnlyMemory<byte>?> RequestAsync(string name, ReadOnlyMemory<byte> extra, CancellationToken cancellationToken, Action<ReadOnlyMemory<byte>?>? onReply = null); }  // part 4's with one more parameter, not an overload
```
1. From its arrival an offer counts against `MaxChannels` and has its window reserved (C7); `Refuse` gives both back. Reserved only at `Accept` it could be 0 by then, and such a channel never carries a byte. At the cap the multiplexer itself
   answers 4, for a type without a handler 3 (C12). `Accept` returns a channel that discards extended data (C13), once the connection has ended one that failed with the cause; `Refuse` then does nothing.
2. `onReply` runs on the receive loop before the next packet is handled, under no lock, with null for a refusal, so an open sent right behind the reply finds what that set up. It runs also when the call was cancelled after its request had left
   (C8), because rule 9 has to take back what the server then grants. Test: a `tcpip-forward` with port 0, cancelled after it left and then granted, is followed by a `cancel-tcpip-forward` with that port.

## `Darkraise.Remote.Ssh.Forwarding`
```csharp
public enum SshForwardKind { Local, Remote, Dynamic }  public enum SshForwardState { Stopped, Starting, Listening, Failed }
public enum SshForwardError { CannotListen, RefusedByServer, UnusableRequest }  // the last: a SOCKS client that sent anything but a CONNECT
public sealed record SshForwardAddress  // one end of a forward; a port is from 0 to 65,535. ToString: "localhost:8080", "*:8080", "[::1]:80", "/run/app.sock"
{   static SshForwardAddress Loopback(int port);  static SshForwardAddress Any(int port);  static SshForwardAddress UnixSocket(string path);  // Host is "localhost" and "*" for the first two; a path is not empty and holds no NUL
    static SshForwardAddress Tcp(string host, int port);  // takes the hosts a RemoteEndpoint takes (L1), so neither "*" nor "", and keeps a literal without its brackets
    string? Host;  int Port;  string? Path; }  // for a socket Host is null and Port 0, for the others Path is null
public sealed record SshForwardRequest  // a target that is Any, or TCP with port 0, is an ArgumentException, and so is a socket path longer than 4,096 bytes in UTF-8
{   static SshForwardRequest Local(SshForwardAddress listen, SshForwardAddress target);  static SshForwardRequest Remote(SshForwardAddress listen, SshForwardAddress target);  static SshForwardRequest Dynamic(SshForwardAddress listen);
    SshForwardKind Kind;  SshForwardAddress Listen;  SshForwardAddress? Target;  bool ReplaceSocketFile {init}; }  // Target: null for Dynamic. ReplaceSocketFile: a socket listener on this side first deletes a file at its path
public sealed class SshForward : IAsyncDisposable  // made by AddForward, stopped at first; every member may be called from any thread. DisposeAsync stops it and takes it off its connection's list
{   SshForwardRequest Request;  SshForwardState State;  RemoteException? Failure;  SshForwardAddress? BoundTo;  // Failure: why State is Failed, else null. BoundTo: while Listening what was asked, with the port in use, else null
    IReadOnlyList<SshForwardConnection> Connections;  long BytesSent;  long BytesReceived;  // each from the accept, or the server's open, to its end; bytes to and from the server since AddForward, ended connections included
    Task StartAsync(CancellationToken cancellationToken = default);  Task StopAsync(CancellationToken cancellationToken = default);
    event EventHandler<SshForwardStateEventArgs>? StateChanged;  // each state it enters, in order; after a reconnect the only word that it listens again, and on which port
    event EventHandler<SshForwardFailedEventArgs>? Failed; }  // the forward itself, or one connection through it
public sealed class SshForwardConnection { string Originator;  SshForwardAddress? Target;  long BytesSent;  long BytesReceived;  SshForwardConnection(string originator, SshForwardAddress? target); }  // Originator: escaped, for a server may supply it, "" for a socket. Target: null until a SOCKS client has named one
public sealed class SshForwardStateEventArgs : EventArgs { SshForwardStateEventArgs(SshForwardState state, SshForwardAddress? boundTo);  SshForwardState State;  SshForwardAddress? BoundTo; }
public sealed class SshForwardFailedEventArgs : EventArgs { SshForwardFailedEventArgs(SshForwardConnection? connection, RemoteException failure);  SshForwardConnection? Connection;  RemoteException Failure; }  // Connection: null when the forward itself failed
public sealed class SshForwardException : RemoteException  // CannotListen has the SocketException inside and is transient for a port in use; the other two never are
{   internal SshForwardException(string message, SshForwardError reason, bool isTransient, RemoteEndpoint? endpoint = null, Exception? innerException = null);  SshForwardError Reason; }
internal sealed class ForwardSet  // the forwards of one connection, or of a reconnecting one
{   ForwardSet(ISimpleLogger? logger, TimeProvider time, Func<int, TimeSpan>? retryDelay);  // retryDelay: how long before try n, from 1, of a forward that failed to start again; null for one connection's, whose forwards do not start by themselves
    IReadOnlyList<SshForward> Snapshot();  SshForward Add(SshForwardRequest request);  void Remove(SshForward forward);
    void Attach(SshChannelMultiplexer channels);  // sets the two handlers of rule 8 and starts again what was started and not stopped; returns at once
    void Detach(RemoteException cause);  // started forwards are Failed with the cause; their listeners are closed when it returns
    void End(Exception cause); }  // nothing will be attached any more: from now on StartAsync throws the cause, to those that wait too. Called by whoever made the set: a connection for its own, a reconnecting one when it stops
internal static class ForwardRelay { static Task RunAsync(Socket socket, SshChannel channel, SshForwardConnection counters, CancellationToken stop); }  // rule 10; done when both are closed
internal static class Socks5Handshake  // rule 6. ReadRequestAsync answers what it cannot take itself and throws an SshForwardException, for a client that left an EndOfStreamException; the final reply is the caller's
{   static Task<SshForwardAddress> ReadRequestAsync(Stream client, CancellationToken cancellationToken);  static void WriteReply(Span<byte> tenBytes, byte code); }
internal static class AgentRequests  // rule 20; it stands here because RG8 asks no fuzz target of Ssh. A request: uint32 length, then so many bytes from the type byte on
{   static ValueTask<int> ReadLengthAsync(Stream channel, Memory<byte> fourBytes, RemoteLimits limits, CancellationToken cancellationToken);  // 0 at the end of the stream; a length outside 1 to MaxAgentMessageLength: RemoteProtocolException. Only then the caller rents
    static bool IsPassedOn(ReadOnlySpan<byte> request); }  // the whole message from its type byte on
internal static class ForwardMessages  // what a server sends about forwards, synchronous. A port above 65,535, or 0 from ReadPort, is a RemoteProtocolException
{   static (string Address, int Port, string Originator) ReadTcpIp(ReadOnlySpan<byte> extra, RemoteEndpoint? endpoint);  // Originator: address and port, escaped and not judged, for it is only shown
    static string ReadStreamLocal(ReadOnlySpan<byte> extra, RemoteEndpoint? endpoint);  static int ReadPort(ReadOnlySpan<byte> reply, RemoteEndpoint? endpoint); }
```
3. **Listening here** (Local, Dynamic). `localhost` binds 127.0.0.1 and ::1, `*` binds 0.0.0.0 and ::, a literal itself, a name every address it resolves to: one socket each, IPv6 ones for IPv6 only, `ExclusiveAddressUse`, backlog 128 (O), one
   port. An address the machine lacks is left out; none left fails the start, so does a port in use on any of them, for a program that dials the other family would meet a stranger. With port 0 the others take the first one's port (ten tries).
4. A socket listener binds, sets mode 0600 and only then listens: before that a connect is refused, so nobody slips in. On Windows the access list of the directory holds. A file already there fails the start unless `ReplaceSocketFile`; .NET
   deletes the file when the listener is disposed. A path too long, or no socket support: `CannotListen`.
5. An accepted TCP socket gets `NoDelay` (a Unix socket refuses that option). It opens `direct-tcpip` with the accepted peer's address and port as the originator, for a socket listener `127.0.0.1` and 65535 as OpenSSH, or
   `direct-streamlocal@openssh.com`: string path, string "", uint32 0. The client's data is not read before the channel is open. A refusal ends the socket (rule 10; for SOCKS rule 6) and raises `Failed` with its exception.
6. SOCKS5 (RFC 1928) reads exact lengths, never past the request: `05`, a count of at least 1, the methods; then `05 cmd 00 type`, address, port. Method 0 offered: `05 00`, else `05 FF`. Taken: CONNECT with type 1 (4 bytes), 3 (a length of 1 to
   255, bytes 0x21 to 0x7E) or 4 (16 bytes), a host that L1 takes, a port above 0. The reply `05 code 00 01 00000000 0000` goes out once the server has answered (OpenSSH answers before it knows): 0 open; 2 for reason 1, 4 for reason 2, 1 for the
   others; 7 for BIND and UDP ASSOCIATE, 8 for another type, 1 for anything malformed, a host that L1 refuses included. A first byte other than 5 (SOCKS4, HTTP) gets no answer. An unusable request raises `Failed` and says what came. After any
   refusal the socket is closed in order, so that the answer arrives. A client that leaves before its request is whole, or takes longer than 30 s from the accept on the connection's clock, raises nothing. What one client sends ends that client's
   connection, never the forward. The server resolves names. Test: the host `a,b` is answered with 1, and the next client is served.
7. **Listening on the server** (Remote). `tcpip-forward` (string address, uint32 port) or `streamlocal-forward@openssh.com` (string path), with a reply. The address is `localhost` for Loopback, empty for Any, else as given. The reply to port 0
   is the uint32 port chosen, taken in `onReply`; another reply's body is ignored. Refused: `RefusedByServer`; the server gives no reason, nor does it say what it bound: OpenSSH with `GatewayPorts no` binds loopback whatever is asked.
8. `forwarded-tcpip` (string address, uint32 port, string originator, uint32 originator port) is accepted only for a listening forward of that port and, when two have it, the one whose sent address is equal, and never when the server names the address of a stopped one and not its own; `forwarded-streamlocal@openssh.com`
   (string path, string reserved) only for that exact path; all else is refused with 1. The first open of each type that nobody asked for is a warning, the later ones, and all for a stopped forward, are Debug, for a server can send them without
   end; so in rule 18. The target is dialled first (`ConnectionRoute.Direct` or the socket, 30 s) and then the offer accepted; a target that fails refuses it with 2 and raises `Failed` (a `RemoteConnectionException`).
9. Stopping sends `cancel-tcpip-forward` (address as sent, port in use) or `cancel-streamlocal-forward@openssh.com` (path) and waits for the reply (OpenSSH asks for none), at most 10 s on the connection's clock, since `DisposeAsync` has no
   token. Opens may come until then (RFC 4254 7.1) and are refused. A server that refuses the cancel or does not answer keeps its listener (Dropbear 2026.94 refuses every cancel of a socket): the forward is Stopped all the same, a warning says
   so, and what still comes is refused by rule 8. OpenSSH's server leaves the file of a socket behind, after a stop and after a lost link, and refuses that path until somebody deletes the file, unless it has `StreamLocalBindUnlink yes`; the
   documentation of `UnixSocket` says so. A start cancelled after its request went out is cancelled at the server when the success comes.
10. **Every forward.** The relay is two loops over pooled 32 KiB buffers, cleared when they go back. The socket's end of input sends EOF on the channel, the channel's end shuts down the socket's sending side, and when both have ended both are
    closed: a side that is done sending goes on reading, in both directions. The server's CLOSE (`Completion`) ends both directions: what arrived before it is written, then the socket is closed, although its program may still hold it open. The
    pending receive is cancelled and awaited before that, for on Unix .NET resets a socket that is disposed with one pending. A TCP socket that is closed for any other reason (the SSH connection lost, a stop, an open that was refused, a channel
    that failed) is reset (`LingerState` on, 0 seconds), so that the program here never takes a cut stream for a whole one (C10); a Unix socket knows no reset and is just closed. A connection that breaks once open closes the other side and is
    logged at Debug, not raised: a client that resets is ordinary use. Tests: a CLOSE while the local client keeps its side open gives it every byte and an end in order, ends the relay and empties `Connections`; the link cut in the middle of a
    transfer makes the client's read fail.
11. `StartAsync` returns at once when Listening, joins a start under way, waits for a stop under way and then starts, and else throws the `SshForwardException` or the connection's cause; State is then Failed, and it may be called again; a
    forward whose first `StartAsync` threw stays Failed and does not start by itself. A caller's token ends that caller's wait only. The start itself is given up when nobody waits for it any more, or by `StopAsync`, which gives those that
    wait an `OperationCanceledException`; State is then Stopped, unless the forward would have made that try by itself too (rule 23): then it goes on as if nobody had asked. `StopAsync` closes the listener, refuses what still comes, ends
    the live connections and waits for their relays; it may be called twice, its token too ends the wait only. `Closed` of a connection, and so its `DisposeAsync` and that of a reconnecting one, ends once the listeners of its forwards are
    closed, so the next connection can have the same ports. Tests: start, stop and dispose from eight threads end in Stopped, the port free; a second connection has the port right after the first is disposed.
12. An accept that fails for one connection is ignored, without free descriptors the listener pauses 1 s (O), any other error makes State Failed. A forward with `MaxChannels` connections takes no further one: the accept waits, an open is
    refused with 4. A connection that failed counts until its `Failed` was raised, so that no server piles up events before a slow handler. When the SSH connection ends, its started forwards are Failed with its cause and their listeners
    closed: a client is refused, not left hanging. `Failed` is raised for the loss of the connection under a forward that listened, for a listener that breaks, for the first failure after a reconnect and for a connection that could not be
    passed on. `StateChanged` and `Failed`, and the `StateChanged` of a reconnecting connection, are raised on the thread pool, one at a time per object and in order; a handler that throws is logged. Known and left open, both named in the
    README: at exactly `MaxChannels` a program accepted between the end of a relay and the server's CLOSE is refused with `ResourceShortage` instead of waiting; a program whose accept completes in the very moment of `Detach` is reset a
    moment later.

## `Darkraise.Remote.Ssh`: forwards, jump hosts, the agent, reconnect
```csharp
public sealed class SshConnection  // gains. forwards: the set of a reconnecting connection, null for one of its own
{   IReadOnlyList<SshForward> Forwards;  SshForward AddForward(SshForwardRequest request);
    internal static Task<SshConnection> ConnectAsync(SshConnectionOptions options, ForwardSet? forwards, CancellationToken cancellationToken); }
// SshShellOptions and SshCommandOptions gain `SshAgentConnector? ForwardAgent {set}`; null, the default: the agent is not forwarded
internal static class SshAgentBinding  // in Ssh.Agent; part 8 uses it for the login too. True when the agent answered 6
{   static Task<bool> BindAsync(Stream agent, ReadOnlyMemory<byte> hostKey, ReadOnlyMemory<byte> sessionId, ReadOnlyMemory<byte> signature, bool forwarding, RemoteLimits limits, CancellationToken cancellationToken); }
public sealed class SshJumpRoute : ConnectionRoute
{   SshJumpRoute(SshConnection jumpHost);  // shared: whoever made it disposes it
    SshJumpRoute(SshConnectionOptions jumpHost); }  // connected anew for each connection through it, with what the options hold by then, and disposed with it
public sealed record SshReconnectPolicy { TimeSpan FirstDelay {init} = 1 s;  TimeSpan LongestDelay {init} = 60 s;  int? MaxAttempts {init}; }  // times above zero, at most uint.MaxValue - 1 ms; MaxAttempts at least 1, null: no limit
public enum SshReconnectState { Stopped, Waiting, Connecting, Connected }
public sealed class SshReconnectEventArgs : EventArgs  // Attempt: from 1, 0 for Stopped. Delay: how long Waiting lasts, else zero. Failure: why the last connection or attempt ended; null for Connected and for a stop in order
{   SshReconnectEventArgs(SshReconnectState state, int attempt, TimeSpan delay, Exception? failure);  SshReconnectState State;  int Attempt;  TimeSpan Delay;  Exception? Failure; }
public sealed class SshReconnectingConnection : IAsyncDisposable
{   static Task<SshReconnectingConnection> ConnectAsync(SshConnectionOptions options, SshReconnectPolicy? policy = null, CancellationToken cancellationToken = default);
    SshReconnectState State;  event EventHandler<SshReconnectEventArgs>? StateChanged;  SshConnection? Current;  Task Closed;  // Current: null while there is none
    Task<SshConnection> WaitForConnectionAsync(CancellationToken cancellationToken = default);  // the current or the next one
    IReadOnlyList<SshForward> Forwards;  SshForward AddForward(SshForwardRequest request); }  // the same forwards as Current's
```
13. **Jump hosts.** The route is `OpenTcpAsync` to the target on the jump host, a literal without its brackets. Chains nest through the jump host's own `Route`. Before any I/O `ConnectAsync` checks the options of every hop it sees through
    `Route` and the proxies' `Via` like its own (F1); more than the target's `MaxJumpHosts`, so a circle too, is an `ArgumentException` about `Route`. Each hop is a whole connection with a verifier, login, algorithms and deadlines of its own.
14. The target's `Deadline` is paused while a hop of its own connects, prompts included, and runs again while the channel opens. A hop reports its phases to the `Progress` of its own options, so one `IProgress` given to all of them shows the
    whole chain. The route reports `Connecting` for its target as it opens the channel, which is what a timeout then names. Test: two hops with a proxy in front of the first.
15. A jump host that refuses the channel: `RemoteConnectionException` of phase `Connecting` for the target, transient for reasons 2 and 4, the `SshChannelException` inside. A hop's own failure passes unchanged; its `Endpoint` names the hop. A
    shared route whose jump host has ended throws the first kind, not transient, with that end inside.
16. When a jump connection ends, reads and writes of the tunnel throw its cause unchanged (C10, F6): a `RemoteException` whose `Endpoint` is the jump host's, not transient when this side disposed it. The target ends with the same object; the
    route wraps no exception and nothing is registered. The stream over a hop of the route's own adds one thing: disposing it closes the tunnel, then the hop, as a failed open does. No session runs on a hop, so no agent reaches one.
17. **Agent forwarding** (RFC 9987 section 7). After the session channel opens and before any other request: `agent-req` when `Extensions.AgentForward`, else `auth-agent-req@openssh.com`, without fields, its reply awaited with the others (F3). A
    refusal is logged and the session goes on: OpenSSH's server accepts only the first of a connection and shares that socket with its later sessions.
18. The server opens `auth-agent@openssh.com` or `agent-connect` (no extra bytes). Accepted only while a session that asked is open, else refused with 1. A session asks from before its channel is opened until that has closed, whatever the server
    answered, because of rule 17's last fact. When the last of them has closed, the agent channels still open are closed as well: the connection may go on without a terminal, and the server would keep the use of the keys. An open names no
    session, so opening a session with another connector (another object) while one asks is an `InvalidOperationException` before anything is sent. The connection sets both handlers when it is made, so the warning of rule 8 comes also when
    nobody ever asked. Test: an agent channel is open, the shell is disposed, the channel closes and the connection lives.
19. Each such channel gets an agent connection of its own, made and bound within 30 s on the connection's clock (none: refused with 2), and before anything of the server reaches it `BindAsync` with `forwarding` true: byte 27, string
    `session-bind@openssh.com`, string `HostKeyBlob`, string `SessionId`, string `HostKeySignature`, byte 1. The answer is read, a refusal ignored. Without it OpenSSH's agent takes the server's requests for local ones (CVE-2023-38408).
20. One request at a time: uint32 length (1 to `MaxAgentMessageLength`), type byte. Passed on: 11 (list), 13 (sign), and 27 (extension) when its name is `session-bind@openssh.com`, which the next `ssh` of a chain sends, or `query`. Everything
    else, such as adding, removing or locking keys, and any other extension (Pageant's `add-ppk@putty.projects.tartarus.org` adds a key), is answered with failure (length 1, byte 5, as RFC 9987 5.8 asks for an unknown extension) and never
    reaches the agent. Another length closes the channel alone, so does an agent that hangs up or breaks that bound; its answer has no deadline (A5). Test: a row for each type and for `add-ppk@…`; no refused one reaches `ScriptedAgent`.
21. **Reconnect.** The first connect fails as `SshConnection.ConnectAsync` does and is not repeated. Later, a `Current.Closed` that faulted with `IsTransient` true reconnects with the same copy of the options; any other failure, of the
    connection or of an attempt, stops it at once: authentication, host key, protocol, a final disconnect code, and whatever else an attempt throws, such as a callback's own exception or the `ObjectDisposedException` of a key that was
    disposed too early. A login that broke off with no attempt refused and no password unanswered (A11) and a proxy's refusal that says the host is away (N3) are transient, so it goes on after them. A proxy that refuses the login or the
    target stops it: a stale password sent once a minute locks the account. Disposing the object itself stops it in order, and so does disposing `Current`, also when its link is just breaking: what counts is that it was disposed before its
    `Closed` ended. Disposing one that has closed changes nothing. Once stopped, `Closed` completes, or faults with the failure, and `WaitForConnectionAsync` throws that failure, after a stop in order an `ObjectDisposedException`. What the
    options hold (keys, `RemoteSecret`s, connectors, the verifier) is used again at every attempt and may be disposed only once `Closed` has ended: A13's `using` around the connect is wrong here, and the documentation and the sample of
    *Reconnecting* say so. Tests: the key is disposed after the first connect, the link is cut, and `Closed` faults; a scripted SOCKS5 proxy answers 5 twice and then 0, another refuses the password and is asked once.
22. Attempt n waits min(`FirstDelay` x 2^(n-1), `LongestDelay`) times a random factor from 0.5 to 1, on the options' `Time`. n starts again at 1 only after a connection that lasted `LongestDelay`: a server that accepts and drops is not hammered.
    `MaxAttempts` counts n, so a connection that ended sooner is a failed attempt too; after so many it stops with the last failure. The options' callbacks are asked again at each attempt.
23. `Current` is set and `Connected` raised once the login is done. The same `SshForward` objects move over: those started and not stopped start again, counts and handlers kept; one asked for with port 0 asks for the port it had, else for a new
    one. One that fails is tried again after the policy's delays while the connection is up, because a server holds the old port until it notices the loss; a socket on the server is asked for once, for its file does not go away by itself.
    `Failed` is raised for the first failure after a reconnect alone, and State stays Failed until a try succeeds. `StartAsync` without a connection, or cut off by its loss, waits for the next. Shells, commands, subsystems and SFTP stay failed.

## `Darkraise.Remote.Ssh.Configuration`
```csharp
public sealed class SshConfiguration  // files in OpenSSH's format, read again for each host; usable from any thread
{   SshConfiguration();  // the user's file, then the system's
    SshConfiguration(string userFile, string? systemFile = null);  // as `ssh -F` reads a file; null: no system file
    static string DefaultUserFile;  static string DefaultSystemFile;  // the first without a home directory: an InvalidOperationException, as KnownHostsFile.DefaultPath
    RemoteLimits Limits {init} = RemoteLimits.Default;  ISimpleLogger? Logger {init};  internal ConfigurationMachine Machine {init} = ConfigurationMachine.Current;  // the resolver takes its paths, variables and addresses from Machine too
    Task<SshHostConfiguration> EvaluateAsync(SshConfigurationQuery query, CancellationToken cancellationToken = default);  // on the thread pool
    internal Task<SshHostConfiguration> EvaluateHereAsync(SshConfigurationQuery query, CancellationToken cancellationToken); }  // the same on the caller's thread, for the fuzz target
public sealed record SshConfigurationQuery  // what is asked, and what `ssh`'s command line would say of it; whoever runs a command sets Command and SessionType
{   SshConfigurationQuery(string host);  string Host;  string? UserName {init};  int? Port {init};  string? Tag {init};  string Command {init} = "";  SshSessionType? SessionType {init};  // null: Exec with a Command, else Shell; a value outside the enumeration is an ArgumentOutOfRangeException
    internal SshDirective? Jump {init}; }  // rule 39: the part of a ProxyJump list in front of a middle host
public sealed class SshHostConfiguration  // plain data: what is in effect for the host, tokens expanded, in the files' order. NotApplied: what could not be evaluated (rules 28, 32) or is in a group below that is not applied. UserName: else the local user
{   string OriginalHost;  string HostName;  string UserName;  int Port;  IReadOnlyList<SshDirective> Directives;  IReadOnlyList<SshUnappliedDirective> NotApplied; }
public sealed record SshDirective(string Keyword, IReadOnlyList<string> Arguments, string File, int Line);  // Keyword: as the manual spells it, an unknown one as it was written
public sealed record SshUnappliedDirective(SshDirective Directive, string Reason) { string Host {init} = "";  bool IsSecurityRelevant {init}; }  // Host: the one it was read for, which may be a hop
public sealed class SshConfigurationException : RemoteException  // never transient; "<file> line <n>: <what>". Directives: those that stopped a resolver, else empty
{   internal SshConfigurationException(string message, IReadOnlyList<SshUnappliedDirective> directives, Exception? innerException = null);  IReadOnlyList<SshUnappliedDirective> Directives; }
internal sealed record ConfigurationMachine  // all that is taken from the machine: tests and the fuzz target pass their own. Every member is `required … {init}`; UserId and Home are null where there is none
{   static ConfigurationMachine Current;  string? Home;  string SystemDirectory;  string LocalUser;  string LocalHost;  string? UserId;  bool IsWindows;
    string SoftwareVersion;  // for `Match version`: "Darkraise_" and the version of Darkraise.dll in digits and dots; a test holds it to SshIdentification.Client, which this layer may not name
    Func<string, string?> Variable;  Func<IReadOnlyList<string>> VariableNames;  // the second for SendEnv's patterns
    Func<string, bool, Stream?> OpenFile;  Func<string, IReadOnlyList<string>> ListDirectory;  // the path, and whether rule 24's guard holds for it; null: no such file. The names in a directory, none when it does not exist
    Func<string?, IReadOnlyList<IPAddress>> LocalAddresses;  // of every interface that is up, or of the named one (BindInterface), empty when there is none
    Func<string, CancellationToken, Task<string?>> CanonicalName; }  // rule 31; null: the name does not resolve
internal static class ConfigurationValues  // readers of one value, for both evaluator and resolver; false or null: malformed
{   static bool TryReadTime(string text, out TimeSpan time);  static bool TryReadSize(string text, out long size);  static bool TryReadFlag(string text, out bool flag);  static bool TryReadPort(string text, out int port);  // "none": infinite; "default": 0; yes, true, no, false
    static bool TryReadForwardEnd(string text, out string? host, out int port, out string? path);  // host: null when none was given
    static IReadOnlyList<(string? User, string Host, int? Port)>? ReadJump(string text);  static bool Matches(string text, string patternList, bool ignoreCase);
    static IReadOnlyList<string> Assemble(string list, IReadOnlyList<string> defaults, IReadOnlyList<string> all, bool wildcards); }  // rule 34; the caller drops the names it does not know
```
24. Paths: `~/.ssh/config` and `/etc/ssh/ssh_config`; on Windows `%USERPROFILE%\.ssh\config` and `%ProgramData%\ssh\ssh_config`. A default file that does not exist is empty, a named one fails, and so does any file that exists and cannot be
    read: an `SshConfigurationException` with the system's exception inside. `EvaluateAsync` and `ResolveAsync` end with their token although a file does not open (a named pipe, a dead server); the thread stays behind until the system lets
    it go. The buffer that the files are read into is cleared. A default or included file that others can write is refused, judged on the open handle: on Unix by a write bit for others, or by one for the group unless the folder of the file
    itself, links resolved, keeps the group out (no group execute bit, as a `~/.ssh` of 0700; the umask of Debian and Ubuntu is 002, so their users' files are 0664, and their `ssh` takes them). .NET cannot read the owner, which OpenSSH
    checks too; the README says so. The message names the file and `chmod go-w`. On Windows by an owner, or an allow entry with a write right, other than the user, SYSTEM, Administrators or TrustedInstaller (any Windows user can create
    `%ProgramData%\ssh`). Tests: 0664 in a folder of 0700 is read, in one of 0775 refused, 0646 always refused.
25. A line is UTF-8; CRLF and a byte order mark are accepted, a NUL is malformed, an empty line and a `#` line are nothing. A keyword, any case, up to white space, `"` or `=`; at most one `=`; arguments. `"` and `'` quote; a backslash escapes
    `\`, `"`, `'` and, unquoted, a space, else it stays (`C:\Users`); `#` at the start of an argument ends the line. `ProxyCommand`, `KnownHostsCommand`, `LocalCommand`, `RemoteCommand` and `VersionAddendum` take the rest of the line, `#` too,
    `ProxyJump` up to a `#`, without white space around its commas. `LocalForward` has two arguments, `RekeyLimit` and `RemoteForward` one or two, and `Host`, `Match`, `Include`, `UserKnownHostsFile`, `GlobalKnownHostsFile`, `CanonicalDomains`,
    `CanonicalizePermittedCNAMEs`, `SendEnv` and `SetEnv` at least one, all others that are applied one. Aliases: `ChallengeResponseAuthentication`, `SkeyAuthentication`, `TISAuthentication` are `KbdInteractiveAuthentication`,
    `DSAAuthentication` `PubkeyAuthentication`, `PubkeyAcceptedKeyTypes` and `HostbasedKeyTypes` the `…AcceptedAlgorithms`, `IdentityFile2` `IdentityFile`, `KeepAlive` `TCPKeepAlive`, `SmartcardDevice` `PKCS11Provider`.
26. The first value of a keyword wins: the query's, then the user's file's, then the system's. `IdentityFile`, `CertificateFile` and the three forwards add up without duplicates, `SendEnv` adds up and `-pattern` removes. `ProxyJump` and
    `ProxyCommand` close each other out, `none` included, except that `ProxyJump none` leaves a later `ProxyCommand` in force.
27. `Host`: patterns with `*` and `?`, case-sensitive; one match suffices, a matching `!pattern` makes it not match. `RemotePattern.Matches` is the one matcher of rules 26 to 34 but for `Include`, which has `[...]` too. An evaluation may
    spend 2^28 comparison steps (name length times pattern length); beyond them the file is refused with its line. That is a private constant, no member of `RemoteLimits`.
28. `Match`: all criteria must hold; `!` negates one; `name=value` is accepted (`ssh` refuses it for `sessiontype` alone); `all` comes last, after at most one other. `host` (the name in effect) and `originalhost` ignore case, `user`,
    `localuser`, `tagged` and `command` do not; all take comma lists with `!`; an empty `tagged` or `command` matches none given, any other empty value is malformed. `user` compares before tokens are replaced. `localnetwork`: a CIDR list
    against the addresses of the interfaces that are up. `sessiontype` and `command` are the query's, `version` is `SoftwareVersion`. `exec` is never run: when every other criterion holds, the block is not applied and its `Match` line is
    reported; so is one with an unknown criterion.
29. `Include`: paths with `~` (user's file only), tokens, variables, and `*`, `?`, `[...]` in any part (a leading dot only by name), in ordinal order; relative ones under `~/.ssh`, or the system file's directory. It starts in the state of
    the block it stands in, and a `Host` or `Match` in it ends with the file. In a block that does not match the files are read and nothing in them applies, but a `Match final` still counts. No file found is nothing. A token other than `%d`
    whose value holds `*`, `?` or `[` leaves the line out, is reported and stops the resolver unless `AllowUnapplied` is set; ssh would search with it.
30. A second, final pass over the files runs when canonicalization is on or a `Match final` was met: values stay, new ones are added, `canonical` and `final` hold, `Host` sees the name in effect, lower-case, an address in canonical form.
31. `CanonicalizeHostname yes` (without a proxy or jump; `always` also with one): an address stays, and so does a name with more than `CanonicalizeMaxDots` (1) dots. Else the first `CanonicalDomains` suffix under which it resolves is appended.
    The name is looked up with a final dot, so that the system's search list has no say, and kept without it; a name that already ends in a dot is looked up as it is, whatever its dots. Its CNAME is followed when a `CanonicalizePermittedCNAMEs`
    pair (`source list:target list`, or `*` for all) allows, lower-case, and ignored when it is not a valid domain name (letters, digits, `-`, `_`, single dots), because %h goes into paths. The CNAME of a name that stays is followed the same
    way, the name looked up without a final dot. Nothing found under a suffix: it stays; with `CanonicalizeFallbackLocal no` an `SshConfigurationException`.
32. A `~` or `~/` at the start of `IdentityFile`, `IdentityAgent`, `ForwardAgent`, `UserKnownHostsFile`, `GlobalKnownHostsFile` and `Include` is the home directory, put in before the tokens, in `Include` behind them, so that a variable may
    hold it (readconf.c does the same); a forward's path keeps it as it is. Tokens. `Hostname`: %% %h (the name asked for). `ProxyJump`: %% %h %n %p %r, not in a port. `User`: all but %r and %C. `IdentityFile`, `IdentityAgent`,
    `UserKnownHostsFile`, `ForwardAgent`, `SetEnv` values, the forwards' socket paths, `RemoteCommand`, `Include`: %% %C %d %h %i %j %k %L %l %n %p %r %u. `${VAR}` in all of these but `Hostname`, `ProxyJump` and `RemoteCommand`; in a
    forward it is put in first, into both arguments, so that a variable can hold the path. %n is the name asked for, %h the one in effect, %p the port, %r the user, %k the lower-case `HostKeyAlias` or else %n (in `Include` the alias as it
    is written or else %h, as in readconf.c), %j the last jump host; %d the home directory, %u the local user, %i the user id (`/proc/self/status`; none elsewhere), %l this machine's name, %L its first label, %C the hex SHA-1 of %l%h%p%r%j.
    Expanded once. An unknown token, an unset variable or `~user`: the directive is not applied. `GlobalKnownHostsFile` takes no token.
33. A malformed line in effect, a malformed `Host`, `Match` or `Include` anywhere, a wrong number of arguments or a broken limit: `SshConfigurationException`, as `ssh` refuses the file. So is a value of the file that a constructor of the
    module refuses (a `Hostname`, `HostKeyAlias` or hop with a character of L1, a forward's address, a path that no socket has, a `RemoteCommand` or `SetEnv` that no message holds): it is checked when the host is resolved and named with
    file and line, never as an `ArgumentException`, and never in the middle of a connect. Any other malformed or unknown line in a block that does not hold is passed over. The message about a malformed `SetEnv` does not quote its value. The
    query's host and user are refused (`ArgumentException`) when they are empty, start with `-` or hold a control character, the host also for white space and ``'"`$\;&<>|(){},/``, because %h goes into paths. OpenSSH refuses more in a user,
    for its shell. %r goes into paths too, so a user holds no `/` and at most one `\` (`CORP\alice` is a domain user of a Windows server), and neither the host nor a part of the user is `.` or `..`. A query's host that is dialled is held to
    L1 too.

## The resolver, in `Darkraise.Remote.Ssh`
```csharp
public sealed class SshHostResolver  // one serves the whole application and any number of calls at once
{   SshHostResolver(SshConfiguration? configuration = null);  ISimpleLogger? Logger {init};  // null: the default files. Logger and the configuration's Limits also go into the options it makes
    Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? ConfirmHostKey {init};  // null: a key that is not known is rejected
    Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? AskPassphrase {init};  // null: a key file that needs one is passed over
    Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>>? AskPassword {init};  // null: no password login
    Func<SshInteractiveRequest, CancellationToken, ValueTask<IReadOnlyList<RemoteSecret>?>>? AnswerPrompts {init};  // null: no keyboard-interactive login
    Func<SshPasswordChangeRequest, CancellationToken, ValueTask<RemoteSecret?>>? ChangePassword {init};  // null: an expired password ends the login
    Action<KnownHostsWriteFailure>? WriteFailed {init};  // an accepted key that could not be stored
    bool AllowUnapplied {init};  // go on although a security-relevant directive was not applied
    Task<SshResolvedHost> ResolveAsync(string host, CancellationToken cancellationToken = default);  Task<SshResolvedHost> ResolveAsync(SshConfigurationQuery query, CancellationToken cancellationToken = default); }
public sealed class SshResolvedHost  // internal constructor. Options and JumpHosts may still be changed before connecting: Progress, Banner, Limits, timeouts
{   SshConnectionOptions Options;  IReadOnlyList<SshConnectionOptions> JumpHosts;  // the hops in the order they are dialled, empty without one. The Route of each, and of Options, is already the jump through the one before it,
                                                                                    // so a proxy of the application goes to the Route of the first one dialled: JumpHosts[0], or Options when there is none
    IReadOnlyList<SshForwardRequest> Forwards;  SshShellOptions Shell;  SshCommandOptions CommandOptions;  string? RemoteCommand;  IReadOnlyList<SshUnappliedDirective> NotApplied; }  // NotApplied: the hops' too
internal sealed class ConfiguredHostKeyVerifier(KnownHostsVerifier files, RemoteEndpoint alias) : IHostKeyVerifier;  // rule 36
```
A directive is security-relevant when leaving it out could send the connection elsewhere, offer an algorithm the file excludes, or check the host key less. If one was not applied, `ResolveAsync` throws an `SshConfigurationException` with all of
them; with `AllowUnapplied` it logs a warning for each and goes on with the module's default in its place. What only makes the module stricter than the file has `IsSecurityRelevant` false and stops nothing. One table in `Ssh.Configuration` holds
the groups; a test compares it with the README. The set, by name:

- **Never applied, so in effect at all it stops:** `ProxyCommand`, `KnownHostsCommand`, `RevokedHostKeys`, `CheckHostIP`; a `Match` line that rule 28 reports; a keyword OpenSSH does not know, as `ssh` refuses the file, unless an `IgnoreUnknown`
  above it names it (comma patterns, case ignored) or it is one of the vendors' `UseKeychain` and `GSSAPI{KeyExchange,KexAlgorithms,ClientIdentity,ServerIdentity,RenewalForcesRekey,TrustDns}`: these are only reported.
- **Applied, and it stops when that is impossible** (rule 32, no algorithm left, no such interface): `Include`, `Hostname`, `Port`, `User`, `ProxyJump`, `AddressFamily`, `BindAddress`, `BindInterface`, `CanonicalDomains`,
  `Canonicalize{Hostname,FallbackLocal,MaxDots,PermittedCNAMEs}`, `Ciphers`, `MACs`, `KexAlgorithms`, `HostKeyAlgorithms`, `PubkeyAcceptedAlgorithms`, `RequiredRSASize`, `UserKnownHostsFile`, `GlobalKnownHostsFile`, `StrictHostKeyChecking`,
  `HostKeyAlias`. **`RefuseConnection`** stops always, with its text.

The manual's others. **Applied:** `Host`, `Match`, `Tag`, `IgnoreUnknown`, `ConnectTimeout`, `ServerAlive{Interval,CountMax}`, `RekeyLimit`, `HashKnownHosts`, `PreferredAuthentications`, `{Pubkey,Password,KbdInteractive}Authentication`,
`NumberOfPasswordPrompts`, `IdentityFile`, `IdentityAgent`, `IdentitiesOnly`, `BatchMode`, `{Local,Remote,Dynamic}Forward`, `GatewayPorts`, `ClearAllForwardings`, `StreamLocalBindUnlink`, `ForwardAgent`, `SetEnv`, `SendEnv`, `RemoteCommand`,
`RequestTTY`. **Reported:** `CASignatureAlgorithms` and `CertificateFile` (until part 8), `AddKeysToAgent`, `ChannelTimeout`, `Compression`, `ConnectionAttempts`, `Control{Master,Path,Persist}`, `EnableEscapeCommandline`, `EnableSSHKeysign`,
`EscapeChar`, `ExitOnForwardFailure`, `FingerprintHash`, `ForkAfterAuthentication`, `ForwardX11`, `ForwardX11{Timeout,Trusted}`, `GSSAPI{Authentication,DelegateCredentials}`, `Hostbased{AcceptedAlgorithms,Authentication}`, `IPQoS`,
`KbdInteractiveDevices`, `LocalCommand`, `PermitLocalCommand`, `LogLevel`, `LogVerbose`, `NoHostAuthenticationForLocalhost`, `ObscureKeystrokeTiming`, `PermitRemoteOpen`, `PKCS11Provider`, `ProxyUseFdpass`, `SecurityKeyProvider`, `SessionType`,
`StdinNull`, `StreamLocalBindMask`, `SyslogFacility`, `TCPKeepAlive`, `Tunnel`, `TunnelDevice`, `UpdateHostKeys`, `VerifyHostKeyDNS`, `VersionAddendum`, `VisualHostKey`, `WarnWeakCrypto`, `XAuthLocation`, and OpenSSH's own deprecated or
unsupported `Protocol`, `Cipher`, `FallBackToRsh`, `GlobalKnownHostsFile2`, `UserKnownHostsFile2`, `RhostsAuthentication`, `UseRoaming`, `UseRsh`, `UsePrivilegedPort`, `AFSTokenPassing`, `KerberosAuthentication`, `KerberosTGTPassing`,
`RSAAuthentication`, `RhostsRSAAuthentication`, `CompressionLevel`.

A directive that is not applied and whose argument is `no`, `none` or `false` asks for what the module does anyway: it neither stops nor is reported. For `ProxyCommand`, `KnownHostsCommand` and `RevokedHostKeys`, two commands and a file,
that is `none` alone: `ssh` runs the command `false`. Two are reported all the same: `SessionType none` and `RequestTTY no`, since `Shell` opens a shell on a terminal. With `RequestTTY` `yes` or `force` `Shell.Command` is the
`RemoteCommand`, which `ssh` too runs in a terminal; else the application starts that itself. What a file does not set keeps the module's default, not OpenSSH's.

34. Algorithm lists work on `Modern`: a plain list replaces, `+` appends, `-` removes by pattern, `^` moves to the front. Names are looked up in the tables of names (X2, `SshSignatureAlgorithms`); one they lack is dropped and reported with
    `IsSecurityRelevant` false, for the list only shrinks; a removal reports nothing. An entry of `HostKeyAlgorithms` or `PubkeyAcceptedAlgorithms` with `*` or `?` stands, in a plain list and after `+` or `^`, for every name of the table it
    matches, in the table's order; the other lists take names only. `HostKeyAlgorithms` sets `HostKeys`, `PubkeyAcceptedAlgorithms` `UserKeys`. `RequiredRSASize` below 2,048 keeps 2,048 and is reported, above 16,384 it is 16,384.
35. What is asked about a host key. `StrictHostKeyChecking` unset: `ConfirmHostKey` is asked about unknown and changed keys. `ask`: only about unknown ones, a changed key is rejected. `yes`: both are rejected. `accept-new`: unknown ones are
    stored, changed ones rejected. `no` and `off`: the same, and reported with `IsSecurityRelevant` false, for the module is only stricter. `BatchMode yes` asks nothing anywhere: what would be asked is refused.
36. The first `UserKnownHostsFile` is written, the others and `GlobalKnownHostsFile` are read; `none`, `/dev/null` and `NUL` are no file, and an accepted key is then stored nowhere. Defaults: `~/.ssh/known_hosts` and `~/.ssh/known_hosts2`, and
    on Unix `/etc/ssh/ssh_known_hosts` and `/etc/ssh/ssh_known_hosts2`. On Windows no system file is read unless `GlobalKnownHostsFile` names it, as in part 3, because any user can create `%ProgramData%\ssh`. The resolver always sets
    `ReadOnlyFiles`, to an empty list too, so that the verifier's own default never adds a file. It keeps one `KnownHostsVerifier` for each combination of files, `HashKnownHosts` and rule 35's answers, so that several connects through one new
    bastion ask once (K5). `HostKeyAlias` stands for host and port in look-ups, stores, prompts and refusals: the host's `ConfiguredHostKeyVerifier` passes on `context with { Endpoint = new RemoteEndpoint(alias, 22) }`, which keeps what part 8
    adds, and asks `GetKnownKeyTypesAsync` about the alias too. Tests: two hosts resolved through one new jump host and connected at once ask once about its key; on a machine with `IsWindows` nothing in the system directory is opened for host
    keys; `GlobalKnownHostsFile none` opens none anywhere.
37. Login: the agent's keys that an `IdentityFile` names, its other keys, the key files, keyboard-interactive, password, or `PreferredAuthentications`' order, names the module lacks passed over; a method without its callback is left out. The
    first two are two `SshAgentAuthentication`, the first with `OnlyKeys`, which holds the files' public halves (in the file, else in `<path>.pub`), read as the host is resolved: a server counts what it is offered, and the key the file names may
    not come last. Without `IdentityFile`: `id_rsa`, `id_ecdsa`, `id_ed25519`; an `IdentityFile none` is no file and turns these off. A missing file is passed over, a named one reported. `AskPassword` is called, and keyboard-interactive started,
    at most `NumberOfPasswordPrompts` (3) times (`MaxAttempts`). `IdentitiesOnly` leaves only the first of the two agent methods, and that one goes too when no file shows a public half, for an `OnlyKeys` of null would mean every key. A file with
    only a public key picks it from the agent. `PubkeyAuthentication` `unbound` and `host-bound` are `yes`. `IdentityAgent`: `none`, `SSH_AUTH_SOCK` (the default connector), `$VAR`, a path, or a Windows pipe (`\\.\pipe\x`, `//./pipe/x`, and
    `\.\pipe\x`, which rule 25 makes of the first); one that could not be expanded is `none`, never the default agent, whose keys the file did not mean for this host. `ForwardAgent yes` is that agent, a path or `$VAR` another one; it goes into
    `Shell`. Test: an agent with seven keys, the sixth named by `IdentityFile`, against a peer that hangs up after six.
38. Times: `90`, `1m30s`, `2h` (s, m, h, d, w in either case); sizes: `512M`, `1G` (K, M, G of 1,024), `default`; a port in digits, not a service's name. `ConnectTimeout` 0 and `none` are infinite, `ServerAliveInterval 0` is off. A value that
    OpenSSH takes and F1 does not is moved to the nearest one F1 takes, and never makes the connect throw: `RekeyLimit` to 1 MiB or 64 GiB (`default` and 0 leave the module's own value; its second argument 0 or `none` is no time limit), a time
    to 4,294,967,294 ms, `ServerAliveCountMax 0` to 1. `NumberOfPasswordPrompts 0` leaves out password and keyboard-interactive. `BindAddress` takes a literal (a name is not applied) and wins over `BindInterface`, which takes the interface's
    first address that is neither loopback nor link-local, else any; these two and `AddressFamily` have no effect on a host behind a jump, as in OpenSSH. A forward's end is `[address:]port` or, with a `/` in it, a path; brackets keep a field
    whole; port 0 only for `RemoteForward`. A `LocalForward` or `DynamicForward` without a listen address is `Loopback`, or `Any` with `GatewayPorts yes`. A `RemoteForward` without one is `Loopback` whatever `GatewayPorts` says, for the option
    concerns listeners on this side only. For all three an empty address or `*` is `Any`. `RemoteForward` without a destination asks for a SOCKS server here and is reported. `SetEnv TERM=x` is the terminal type of `Shell`; `SetEnv` wins over
    `SendEnv`. Tests: each moved value through `ResolveAsync` and the options' own check; `GatewayPorts yes` with `RemoteForward 8080 localhost:80` sends `tcpip-forward` with the address `localhost`.
39. `ProxyJump a,b,c` dials a, then b, then c: `[user@]host[:port]` or `ssh://` forms, IPv6 in brackets. Each hop is evaluated as a host of its own (session type `none`, forwards dropped) with the user and port given here; the part of the
    list before it, which `SshConfigurationQuery.Jump` carries, replaces its own `ProxyJump` or `ProxyCommand`, and the first hop follows its own. The same host, port and user twice, or more than `MaxJumpHosts`: `SshConfigurationException`.

## Logging, fuzzing, tests, documents
- Information: a forward listening or stopped (kind, bound address, target); a link lost, each attempt, the reconnect. Warning: a forward that failed, a listener the server kept (rule 9), an open nobody asked for (rules 8, 18), a
  security-relevant directive let pass. Debug: a forwarded connection's start and end (originator, target, bytes, failure), an agent bound or not, each agent request's type, each configuration file read.
- Fuzz targets, one class and store each: `remote-ssh-forwarding-requests` (byte 0 picks the SOCKS5 exchange, whole or a byte a read, `ForwardMessages`' three readers, or the agent's requests over a stream of the target's own; it has a heap
  ceiling of its own, to be measured); `remote-ssh-configuration-files` (split at NUL into user, system and included files on a fixed `ConfigurationMachine`; 16 KiB a pass, 32 files, depth 4, 2^28 comparison steps in all; two evaluations
  with `EvaluateHereAsync` agree; then every value through `ConfigurationValues`).
- Doubles, in `D/`; `MemoryPacketLink` also gets a `{set}` for both members its interface gains. The peer grants both agent requests. A jump host is a peer whose `Program` serves a second one on its channel. Listeners are tested on loopback.
```csharp
sealed class SshServerPeerOptions  // gains, each {init}. RefusalReason: of what Refuses refuses. GlobalRequest: gets name and body, returns what the success carries, null refuses; not set: nothing, for a tcpip-forward of port 0 the port 40,000
{   uint RefusalReason = 1;  bool AnnouncesAgentForward;  Func<string, ReadOnlyMemory<byte>, ReadOnlyMemory<byte>?>? GlobalRequest; }
sealed class SshServerPeer  // gains: opens a channel to the client and runs the program on it; false when the client refused, true when the program has returned and both sides have closed
{   Task<bool> OpenAsync(string type, ReadOnlyMemory<byte> extra, Func<PeerSession, Task> program, CancellationToken cancellationToken); }
sealed class ScriptedAgent(SshPrivateKey key) : SshAgentConnector { IReadOnlyList<byte[]> Requests;  int Connections; }  // lists and signs with the key, answers 27 with 6 and the rest with 5; Requests: each message from its type byte on
```
- Differential test: a fixed set of files (22, and 6 that both sides refuse) through `ssh -G -F file host` (skipped without `ssh`; no `Match exec` in them), compared with `EvaluateAsync`, option names without regard to case. Each file
  carries the version that first knew what it holds, and a client below it (`ssh -V`) leaves the file out with a line in the test's output, as in D1: 9.4 for `Tag` and `localnetwork`, 9.9 for tokens in `Include`, 10.0 for `Match version`,
  `sessiontype`, `command`, `name=value` and tokens in `User` and `SetEnv`. At least eight files hold nothing newer than 9.4, for CI's Ubuntu 24.04 has 9.6. A sketch of rules 25 to 32 but 31, which is not kept, agreed with `ssh -G` on 2,450
  random files.
- Behaviour tests against the three servers, under 30 s a host together, no change to `tools/remote`: a local forward and a SOCKS client reach the server's own port 22 by address and by the name `localhost`; a closed port is reported and the
  forward lives; a remote forward on port 0, and one on a socket under `/tmp` (a new path each time, the file deleted with a command, since a server may keep it), dialled back through a local one, carry 1 MiB each way with a half close; stopping
  frees the port; a login over one and two jumps through the server to itself, each hop's key checked; a reconnect, forward included, after a loopback relay in the test cut the link. OpenSSH only: in a session with `ForwardAgent`,
  `/opt/openssh/bin/ssh-add -l` prints `ScriptedAgent`'s key and `ssh` to `127.0.0.1` logs in with it.
- README, each sample the body of a test against the peers, below the terminal section: *Forwarding ports*, *Connecting through a jump host*, *Forwarding the agent*, *Reconnecting*, *Reading ssh_config* (with the lists above). Edited:
  Algorithm policy (the set is fixed), Bounded input, Lifetimes, diagnostics; `CLAUDE.md`'s entry.

## What parts 3 and 4 still lack
All additive, beside the members of `SshChannelMultiplexer` above. Package 1 makes them, package 4 the last. The rest that this part uses is there.
- `ISshPacketLink`: `ReadOnlyMemory<byte> HostKeyBlob => default;  ReadOnlyMemory<byte> HostKeySignature => default;`, `K_S` and the signature blob of the first key exchange as they came, for rule 19 and for part 8. `SshTransport` keeps both;
  the default bodies leave the links of other tests and of the fuzz targets as they are.
- `SshServerExtensions`: `bool AgentForward {init}`, true when the EXT_INFO had `agent-forward` with the value `0`, the only version there is (rule 17).
- `SshConnection.Closed` ends as the link's does, but only once `ForwardSet.Detach` has run, and `DisposeAsync` waits for it (rule 11).

## Work packages
`R/`, `T/`, `D/` and `Z/` as in part 4; a fuzz id stands for its folder.
| Package | Owns | Needs |
|---|---|---|
| 1 seams | `R/Ssh/Channels/SshChannelOffer*.cs` and what the section above and the doubles change: `R/RemoteLimits.cs`, `R/Connections/*`, `R/Ssh/{Channels,Transport}/*`, `D/*` but `ScriptedAgent.cs`; their tests: `T/RemoteLimitsTests.cs`, `T/Connections/*`, `T/Ssh/{Channels,Transport}/*`, `T/Peers/*` | - |
| 2 forwards | `R/Ssh/Forwarding/*` but package 3's files, `T/Ssh/Forwarding/*` but package 3's | 1, 3 |
| 3 requests | `R/Ssh/Forwarding/{SshForwardAddress,SshForwardError,SshForwardException,Socks5Handshake,AgentRequests,ForwardMessages}.cs`, `T/Ssh/Forwarding/{SshForwardAddress,Socks5Handshake,AgentRequests,ForwardMessages}Tests.cs`, `Z/RemoteForwardingTarget.cs`, `remote-ssh-forwarding-requests` | - |
| 4 face | edits of `R/Ssh/{SshConnection,SshConnectionOptions,SshShellOptions,SshCommandOptions,SshSession,SshSessionStart}.cs`; `R/Ssh/{SshJumpRoute,SshAgentForwarder}*.cs`, `R/Ssh/Agent/SshAgentBinding.cs`, `D/ScriptedAgent.cs`, `T/Ssh/{SshConnectionForwards,SshJumpRoute,SshAgentForwarding}Tests.cs`, `T/Ssh/Agent/SshAgentBindingTests.cs` | 1, 2, 3 |
| 5 reconnect | `R/Ssh/SshReconnect*.cs`, `T/Ssh/SshReconnect*Tests.cs` | 1, 2, 4 |
| 6 configuration | `R/Ssh/Configuration/*`, `T/Ssh/Configuration/*` with the differential test, `Z/RemoteConfigurationTarget.cs`, `remote-ssh-configuration-files` | 1 (limits) |
| 7 resolver | `R/Ssh/{SshHostResolver*,SshResolvedHost,ConfiguredHostKeyVerifier}.cs`, `T/Ssh/{SshHostResolver,ConfiguredHostKeyVerifier}*Tests.cs` | 2, 3, 4, 6 |
| 8 wiring | `T/Behaviour/*`, the counts in `T/remote-test-servers.acceptance.cs`, `T/RemoteReadmeTests.cs`, `Z/FuzzTargets.cs`, both id lists and `RemoteFuzzTargetTests.cs` (part 4, what 14 owns), `register.json`, the fuzz README, the module README, `CLAUDE.md` | all |

The bodies of the README's samples stand in the tests of packages 2, 4 (two), 5 and 7. Fuzz targets, register entries and the first file of each new namespace land in one commit (RG8).

## Decisions taken
- The security-relevant set, which the roadmap left to this part, follows one criterion and is given by name; what only makes the module stricter than the file, or changes a display, is reported.
- One SOCKS5 listener, no SOCKS4a: no requirement asks for it.
- Forwards outlive a link when the connection reconnects; what has a remote process behind it is not restored, because it would be another process.
- A local program sees a reset, not an end, when the SSH side breaks off. OpenSSH closes such a socket in order; a protocol that ends with its connection then takes half a body for a whole one.
- `ssh_config` is evaluated in one pass from the top, because `Match` and `Include` read what stands above them. Canonicalization is applied: companies turn it on in the system file, and to stop there would teach people `AllowUnapplied`.
- Left out, no requirement asks: SOCKS BIND, UDP and credentials, a SOCKS server for a remote forward, X11 and tun forwarding, a stream to a remote socket outside a forward, `ControlMaster`, revocation lists, a list of the file's hosts.

## For the owner
- **A keyword `ssh` does not know stops the resolver** unless `IgnoreUnknown` names it. The other choice is to report it only; a misspelt `StrictHostKeyChecking` would then pass with a notice.
- **A forwarded agent lists keys and signs, nothing more:** `ssh-add` on the server cannot add keys to the agent here. OpenSSH passes every request on; the other choice is to do the same.
- **`StrictHostKeyChecking no` acts as `accept-new`:** a changed host key is still rejected, where OpenSSH goes on without passwords and forwards. The spec decides it (no built-in verifier accepts every key); the other choice changes the spec.
