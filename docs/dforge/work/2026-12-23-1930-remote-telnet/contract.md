# Part 7 contract: Telnet and raw TCP terminals (R18)

Built on `contract-transport.md` (part 3) and `contract-login.md` (part 4) in `docs/dforge/work/2026-12-23-0110-remote-ssh`: what part 3's first section says, the notation included, holds here, and their rules are cited by letter and
number; this part's own are plain numbers. Everything is in the one namespace `Darkraise.Remote.Telnet`, which may reference the root and `Connections`. Public names and options follow the surface rules S1 to S11 of
`src/Darkraise/Remote/README.md`.

*Tried* marks what a prototype showed. It is not kept and is not the code: its pump reads through a `Pipe` and takes a failed write for the cause, which rules 3 and 5 forbid. *Seen* is what real servers did on 2026-12-22, when the prototype
negotiated its way to the login prompt of a Cisco IOS router (Route Views), a route server with a BSD telnetd (AT&T) and a NetBSD host (SDF), all open to the public. *Modelled* marks what a Python model of the rules showed. *Not verified*:
rule 11 on Linux and macOS (.NET's source maps every option there, only Windows was run); row 2 of rule 5's table on a real Linux socket (read in the kernel's source, 6.12, and in .NET's, 10.0.0); the transcript rows not marked as seen, on
the programs themselves.

## What it takes from parts 3 and 4

- Root: `RemoteDeadline`, `AsyncSignal`, `WireBuffer`, `RemoteBuffers`, `RemoteDiagnostics`, `RemoteProtocolException.Exceeds`, `MaxPendingReplies`. `Connections`: `ConnectionRequest` with its `Time` and `Deadline`, and N2, by which a direct
  route returns a `NetworkStream` and a proxy route that very stream (rule 11). Doubles: `MemoryDuplex` with its capacity, `EndWriting`, `BreakWriting`, and the `IOException` that a disposed end gives the other end's writes.
- `RemoteLimits` gains `MaxSubnegotiationLength`, 4,096 bytes, from 64 on: what a server may put between `IAC SB` and `IAC SE`. BSD's client keeps 256 bytes, inetutils' telnetd 512; both drop the rest silently.

How F2 opens a route is needed twice, and `Telnet` may not name `Ssh`. So it stands in `Connections`, for `SshConnection` and for rule 1; where `SshConnection` still has it inside, package 2 moves it out:
```csharp
internal static class ConnectionRouteOpener { static Task<Stream> OpenAsync(ConnectionRoute route, ConnectionRequest request, RemoteDeadline deadline); }
```
It passes the request on with that `Deadline` and with a progress that moves the deadline's `Phase` and then reports to the request's own, and gives the route the deadline's `Token`. Once that token is cancelled it throws what `Translate` makes of it,
even when the route, which may be the application's own, looks at no token; a stream that comes later is disposed. What a callback threw passes unchanged, a stream that is null is an `InvalidOperationException`, and nothing is reported any more once it
has returned or thrown (L4). Tests: a route that ignores its token, with the clock moved; its stream coming later; its report coming later.

## Public API
```csharp
public sealed class TelnetTerminal : ITerminalChannel  // a Telnet session (RFC 854). Nothing in it is encrypted, a password typed into it included
{   static Task<TelnetTerminal> ConnectAsync(TelnetTerminalOptions options, CancellationToken cancellationToken = default);
    TelnetMode Mode;  ValueTask SendCommandAsync(TelnetCommand command, CancellationToken cancellationToken = default); }  // Mode: what client and server have agreed by now, from any thread
public sealed class TelnetTerminalOptions
{   TelnetTerminalOptions(string host);  string Host {set};  int Port {set} = 23;  ConnectionRoute Route {set} = ConnectionRoute.Direct;  // a proxy, or a jump host's route the application made
    TimeSpan ConnectTimeout {set} = 30 s;  TimeSpan KeepAliveInterval {set} = 30 s;  // the second is TCP's, rule 11
    string TerminalType {set} = "xterm-256color";  TerminalSize Size {set} = new(80, 24);  // 1 to 40 characters from 0x21 to 0x7E (RFC 1091); rule 21 says which sizes
    IReadOnlyDictionary<string, string> Environment {set} = empty;  // sent in the clear when the server asks; no other variable of this machine ever is. No empty name
    bool OfferOptions {set} = true;  // false: nothing is sent before the server asks, for a service that does not speak Telnet
    bool RequestBinary {set};  // also offer BINARY both ways: every byte as it is, line ends included, from the moment Mode says so (rule 23). Not without OfferOptions
    bool LineFeedAfterReturn {set} = true;  // a return goes out as CR LF; false: as CR NUL (rule 23)
    Action<TelnetMode>? ModeChanged {set};  // rule 26
    RemoteLimits Limits {set} = RemoteLimits.Default;  ISimpleLogger? Logger {set};  IProgress<RemoteProgress>? Progress {set};  internal TimeProvider Time {set} = TimeProvider.System; }
public readonly record struct TelnetMode  // the default is how every session starts: no echo, whole lines, text
{   bool ServerEchoes {init};  // false: the application shows what is typed. True: it never does, not even when nothing comes back, as at a password prompt
    bool CharacterAtATime {init};  // the server suppresses go-ahead: send each key. False: let the user edit a line and send it whole
    bool BinaryToServer {init};  bool BinaryToClient {init}; }  // that direction carries bytes as they are, without the rules for line ends
public enum TelnetCommand { NoOperation, InterruptProcess, AbortOutput, AreYouThere, EraseCharacter, EraseLine }  // a break is SendBreakAsync
public sealed class TcpTerminal : ITerminalChannel  // a bare TCP connection as a terminal: no protocol, no encryption
{   static Task<TcpTerminal> ConnectAsync(TcpTerminalOptions options, CancellationToken cancellationToken = default); }
public sealed class TcpTerminalOptions { TcpTerminalOptions(string host, int port);  string Host {set};  int Port {set}; }  // and as above: Route, ConnectTimeout, KeepAliveInterval, Limits, Logger, Progress, Time
```
`ConnectAsync` copies the options, the environment included, then checks the copy before any I/O, each message in F1's form. `Host` and `Port` make a `RemoteEndpoint` (L1). `ConnectTimeout` and `KeepAliveInterval` have F1's bounds, so an infinite
interval is off, as Zero is. `RequestBinary` without `OfferOptions`, a value that its comment above does not allow, and null where the type has none are `ArgumentException`s. No message shows a value of the environment.

## Internal seams
```csharp
interface ITerminalCodec : IDisposable  // wire bytes to terminal bytes and back. No I/O, no lock, no log: the pump calls it under its gate, and disposes it once both loops have ended
{   int Decode(Span<byte> data, WireBuffer output);  // in place: the text of what was read moves to the front of data; returns its length. Answers go to output. Never throws for what the server sent: at a breach it stops and returns the text before it
    RemoteProtocolException? Breach;  long Answers;  // what the last Decode met, which is not called again after it; how many commands Decode has written since the start
    int Encode(ReadOnlySpan<byte> data, WireBuffer output, int limit); }  // takes data until output.Length reaches limit and returns how much it took; never cuts a pair
sealed class PlainCodec : ITerminalCodec;  // raw TCP: Decode leaves everything as it is, Encode copies
sealed record TelnetSettings  // of the options once they are checked; the endpoint is for Breach
{   RemoteEndpoint? Endpoint {init};  string TerminalType {init} = "xterm-256color";  TerminalSize Size {init} = new(80, 24);  IReadOnlyDictionary<string, string> Environment {init} = empty;
    bool OfferOptions {init} = true;  bool RequestBinary {init};  bool LineFeedAfterReturn {init} = true;  int MaxSubnegotiationLength {init} = 4_096; }
sealed class TelnetSession : ITerminalCodec  // the whole protocol, synchronous; the fuzz target enters here
{   TelnetSession(TelnetSettings settings);  TelnetMode Mode;  // from any thread, never torn: it is kept in one int
    void Start(WireBuffer output);  void Resize(TerminalSize size, WireBuffer output);  void Command(byte code, WireBuffer output);  // the offers; rule 21; IAC and the code
    List<TelnetEvent>? Events {init}; }  // when set, Start and Decode add what they read and wrote, for rule 28; nothing else touches it
readonly record struct TelnetEvent(bool Sent, byte Command, byte Option, int Length);  // Option and Length are 0 for a command that has none; Length is a sub-negotiation's, without its option
static class TelnetCodes;  // the numbers of the commands and options below as `const byte`, and `static string NameOf(byte option)`: the names of the table, BINARY to NEW-ENVIRON, else the number
sealed record TerminalDialer  // what the options of either terminal come to. Its init accessors hold the checks that both share, so the messages are the same
{   required RemoteEndpoint Endpoint {init};  required string Protocol {init};  required ConnectionRoute Route {init};  required TimeSpan ConnectTimeout {init};  required TimeSpan KeepAliveInterval {init};  // Protocol: "Telnet" or "raw TCP", for the log
    required RemoteLimits Limits {init};  required TimeProvider Time {init};  ISimpleLogger? Logger {init};  IProgress<RemoteProgress>? Progress {init};
    static RemoteEndpoint EndpointOf(string host, int port);  Task<Stream> OpenAsync(CancellationToken cancellationToken); }  // L1's checks in F1's form; rules 1 and 11
sealed class TerminalReceiveBuffer : IValueTaskSource<int>, IDisposable  // what was received and not yet read; one reader, one appender (rule 3)
{   ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);  bool Append(ReadOnlySpan<byte> text);  // false: as much as the mark or more is unread
    ValueTask WaitForRoomAsync();  void RaiseMark();  // the mark is 256 KiB, after RaiseMark 16 MiB. The wait ends at 128 KiB unread, at RaiseMark, at End and at Dispose
    void End(Exception? failure); }  // reads drain, then return 0 or throw it. Dispose: a waiting read and every later one throw ObjectDisposedException. After either, Append does nothing and returns true
sealed class TerminalPump : IAsyncDisposable  // rules 2 to 10 over any stream and codec, both of which it owns. Its gate is one lock, around the codec, the send buffer and the turns of the writes
{   TerminalPump(Stream stream, ITerminalCodec codec, TerminalDialer dialer, Action? decoded = null);  // decoded: on the receive loop after each read, once its text can be read, outside the gate
    void Start(Action<WireBuffer>? first = null);  // first writes what goes out before anything else, the offers; then the loops start
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);  ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);
    ValueTask PostAsync<TState>(Action<WireBuffer, TState> write, TState state, CancellationToken cancellationToken);  Task<TerminalExit> Completion; }  // PostAsync: a size or a command, written under the gate at once (rule 6), or what rules 8 and 9 throw
```

## Both terminals

1. `ConnectAsync` goes through `TerminalDialer.OpenAsync`. That opens the route by `ConnectionRouteOpener`, with a request that carries `Limits`, `Logger`, `Progress` and `Time`, under a `RemoteDeadline` of `ConnectTimeout` that begins in phase
   `Connecting`, then sets the options of rule 11 and logs that it is connected (rule 28). The connect returns when the stream is open: neither protocol has a handshake to wait for. Too long: `RemoteTimeoutException` of the phase it was in. A failure
   closes what was opened.
2. One receive loop and one send loop, started without the caller's `ExecutionContext`, and a third task that watches both and decides how the session ended (rule 5). The receive loop reads up to 16 KiB into one rented array, decodes them in place
   under the gate, appends the text to the receive buffer, calls `decoded`, and only then, and only while 256 KiB are unread, waits for room, so that TCP stops the server. It never waits for the socket to take an answer. The send loop writes all that has
   gathered in one call and flushes the stream (T3), which may be an application's own.
3. `ReadAsync` returns what is there, at least one byte, and waits only when there is none. One read at a time, a second is an `InvalidOperationException`; an empty buffer is an `ArgumentException` (F5). Every other member may be called from any thread
   at any time. The receive buffer is C1's with a lock of its own, segments of 16 KiB, returned cleared, and marks in the place of a window. Its one wait ends as C1 and C3 say, and it is no `Pipe`, for C1's reason.
4. The far end closes in order: what was received is read first, then every read returns 0; `Completion` completes with `default(TerminalExit)`, since neither protocol says how the far end ended. A command the end cut off is dropped. The stream is
   disposed at once (rule 9), not only by `DisposeAsync`; the reads and `Completion` wait for no more of that than rule 5 says.
5. A failure: what was received is read first, then every read throws the same exception object, and `Completion` faults with it, observed (T15). A `RemoteException` of the stream, such as a jump host's, is that object (F6); anything else becomes a
   transient `RemoteConnectionException` with the endpoint and, when there is one, the `SocketErrorCode`. A write that fails is not yet the cause, as in T12. The third task alone decides, by what the two loops ended with, whichever ended first:

| The receive loop | A write | The session ended |
|---|---|---|
| read 0 | none failed, or one with a `RemoteException`, with no `SocketException` in it, or with one of the code `Shutdown` or `OperationAborted` | in order (rule 4) |
| read 0 | one failed with any other `SocketException`, its own or the inner one | with that write's failure |
| threw, or met a breach (rule 27) | failed or not | with what the receive loop met |
| neither, for 1 s on `Time` after the failed write | one failed | with that write's failure |

   Row 2 is Linux's: it reports a reset once, to whichever call comes first, and behind a write that took the report a read returns 0, as if the server had closed in order. `Shutdown` is what a write gets there after a real close. Such a write may still be
   under way when the 0 comes, so at a 0 the stream is disposed first, which ends that write with `OperationAborted` unless it has failed already; the send loop is told to stop, and its end is waited for, at most 1 s. In the second of row 4 the mark is
   raised, which wakes a loop that waits for room, and what `Decode` answers is dropped: closing the stream at the failed write would throw away what the system has already received. From the failed write on, writes, sizes, breaks and commands throw its
   failure. Tests: over a `MemoryDuplex` the far end writes 300,000 bytes and disposes its stream, the terminal then writes until a write throws, and only after that is everything read: all bytes, then 0. A stream of the test's own whose write fails with
   each kind of rows 1 and 2 and whose read returns 0, before the write has failed and after. A write that fails while the read stays pending, with the clock moved. On loopback a far end that sends a line and, when it was read, resets while 4 MiB are
   being written: never a 0. (On Windows a write under way when the server closes in order may fail with `ConnectionReset`, which is row 2 as well: no test expects 0 there.)
6. `WriteAsync` is done when every byte is in the send buffer, an empty one at once. The buffer takes data up to 64 KiB, a longer write waits for room; writes take turns in the order they were called and are never mixed. They wait for their turn in a queue
   of the pump's own, because a `SemaphoreSlim` promises no order. A size, a break and a command wait for nobody: they enter the buffer at once, between two pieces of a long write and never inside a pair, because a write that a slow server holds up is when
   a user needs them (tried: a break passes a 4 MiB paste). A token cancelled before the call sends nothing.
7. A cancelled read has taken no byte, also when its token was cancelled before the call and text was there. A cancelled write that has not begun leaves the queue without holding up the next one and sends nothing; one in the middle reports the
   cancellation, and what the buffer took is sent. No pair and no command is ever cut, and the session goes on.
8. After the end, writes, sizes, breaks and commands throw the failure, or, when the far end closed in order, a `RemoteConnectionException` that says so and is not transient.
9. `DisposeAsync` gives what was accepted up to 1 s (on `Time`) to leave, no time once a write has failed, and then ends the session; `Completion` completes unless it had ended before. However a session ends, its stream is disposed once, with `DisposeAsync` and
   never with `Dispose`, because a route that made a jump connection of its own ends it with its stream (T12). That ends both loops. The terminal's `DisposeAsync` waits for the stream's and for both loops, another second at most for all three. What has
   not ended by then is left behind, and what it may still use (the read array, the send buffers, the codec) does not go back to the pool. `DisposeAsync` never throws; what the stream throws while it is disposed is logged at Debug. Every pending and
   later call throws `ObjectDisposedException`; a second `DisposeAsync` awaits the same end. No continuation of a caller runs on a loop (T15). Tests: a stream whose pending read ignores its disposal (the clock is moved, the call returns); a stream that
   records which of its two disposals was called and how often, after an end, a failure and a dispose; `await Completion` followed by `await DisposeAsync()`.
10. Once warm, a read, one that waits included, and a write that finds its turn and room free allocate nothing; a write that has to wait may allocate. So no method on a keystroke's way out or on its echo's way back is `async`, not with
    `PoolingAsyncValueTaskMethodBuilder` either, whose cache holds one box a thread and one a core, so that a read completed on another thread misses it: both terminals return the pump's `ValueTask` itself, and the pump the receive buffer's. The send
    loop, a writer that waits for room and a receive loop that waits for the reader park on an `AsyncSignal` each.
11. When the route's stream is a `NetworkStream`, `OpenAsync` sets on its `Socket`: `OutOfBandInline`, because after an interrupt or an abort a server sends one byte of IAC DM as urgent data, and a system that takes this byte out of the stream leaves half
    a command behind. inetutils' and BSD's telnetd send the IAC that way, so that a 0xF2 would be printed; RFC 1123 3.2.4 wants the data mark there, and the IAC left alone would swallow the next byte (both tried). And TCP keep-alive unless the interval is
    off: `KeepAlive`, `TcpKeepAliveTime` and `TcpKeepAliveInterval` of the interval in whole seconds, rounded up and capped at 32,767 (Linux's bound), `TcpKeepAliveRetryCount` 3. A far end that is gone then shows after four intervals, as long as nothing
    sent still waits for its acknowledgement. Once a key was typed into the dead connection the system's own retransmission limit counts instead, on Linux, which sends no probe then, about 15 minutes; the documentation of `KeepAliveInterval` says so.
    `TCP_USER_TIMEOUT` is not set, because it would also end a session whose server is alive and only does not read. A value the system refuses is logged at Debug, and the others are still set. Any other stream, such as a jump host's, is left alone: its
    own connection has a keep-alive.
12. `TcpTerminal` passes every byte as it is. While its session is open `ResizeAsync` does nothing and `SendBreakAsync` returns false; both go through `PostAsync` with a writer that writes nothing, so that after the end and after
    `DisposeAsync` they throw what rules 8 and 9 say, as every `ITerminalChannel` of the module does. Both terminals refuse the sizes of rule 21 and the lengths of rule 24.

Traps of rules 2 to 9. An `AsyncSignal` knows no token: a cancelled writer is woken by setting it and looks at the token then; and its `Set` is remembered, so whoever wakes looks again at what he waited for. Nothing is completed, logged or
called back under the gate. A loop that comes back from the stream or from a wait looks first whether the session is over, and stops then; what it meets while closing is the closing's own doing. The prototype ran 28,000 random schedules of
rules 3 and 6 to 9 (three writers, breaks that pass them, cancellations, a far end that echoes, stalls, ends or breaks off, a dispose at any moment) without a hang or a broken rule, the model 98,000 of rules 2 to 9 and 69,000 of rules 6 and
7 as they stand here; it found every fault planted in rules 5 and 7.

## Telnet: what is read

Commands: SE 240, NOP 241, DM 242, BRK 243, IP 244, AO 245, AYT 246, EC 247, EL 248, GA 249, SB 250, WILL 251, WONT 252, DO 253, DONT 254, IAC 255.

13. Text: `IAC IAC` is the byte 255. A NUL that follows a CR in the data is dropped, also when a read or a command stands between them, unless `BinaryToClient` holds when the NUL comes (RFC 854, 856). Everything else passes as it is, bytes above 127
    included.
14. WILL, WONT, DO and DONT take the next byte as their option. Every other command, one that does not exist included (`IAC 13`), is dropped with its two bytes and never answered: GA, NOP and a data mark have no effect. RFC 1123 3.2.4 would have the output
    before an urgent data mark thrown away; it is not, because a `Stream` does not show TCP's urgent state, and RFC 854 makes a lone DM a no-operation.
15. Between `IAC SB` and `IAC SE` stands the content: the option, then its data, 255 doubled; `IAC SB IAC SE` is empty and ignored. IAC and any other byte end it there, it counts as complete, and the pair is read as a command of its own (as BSD does).
    A content longer than `MaxSubnegotiationLength`, the option's byte counted, is a breach (rule 27), also for an option we refused. It is gathered in one `WireBuffer` that the session keeps, resets at each `IAC SB` and disposes with itself.
16. Reads may cut the stream at any byte: text, answers, mode and a breach come out the same.

## Telnet: options

| Option | the server says WILL | the server says DO | offered at the start, in this order |
|---|---|---|---|
| SUPPRESS-GO-AHEAD (`SGA`) 3, RFC 858 | DO | WILL | DO, WILL |
| `ECHO` 1, RFC 857 | DO | WONT: when both ends echo, it never ends | DO |
| `NAWS` 31, RFC 1073 | DONT | WILL and the size | WILL |
| TERMINAL-TYPE (`TTYPE`) 24, RFC 1091 | DONT | WILL | WILL |
| TERMINAL-SPEED (`TSPEED`) 32, RFC 1079 | DONT | WILL | WILL |
| `NEW-ENVIRON` 39, RFC 1572 | DONT | WILL when `Environment` has an entry, else WONT | WILL, on the same condition |
| `BINARY` 0, RFC 856 | DO | WILL | WILL, DO, with `RequestBinary` |
| any other | DONT | WONT | - |

Names for the log and the transcripts alone: `STATUS` 5, `TM` 6, `LFLOW` 33, `LINEMODE` 34, `XDISPLOC` 35, `OLD-ENVIRON` 36, `AUTHENTICATION` 37, `ENCRYPT` 38.

17. Each side of each option has a state of its own:

| | the server asks for it (WILL, DO) | the server refuses or ends it (WONT, DONT) |
|---|---|---|
| off | on and answered yes when the table allows it; else it stays off, answered no | nothing |
| offered by us | on, no answer | off, no answer, never offered again |
| on | nothing | off, answered no |

   This is RFC 1143's method without its WANTNO and queue states, which only a client that asks to end an option needs. Explored completely against RFC 1143's machine and against BSD's, each changing its mind up to five times: no endless
   exchange, and both sides agree whenever nothing is under way (tried). The test explores the same.
18. A request for an option outside the table is refused once each time it comes; a refusal is never answered. Not once for good: telnetd waits for every answer, and a second one behind a gateway asks the same again. `TM` is refused like the rest:
    inetutils' telnetd takes a WILL as consent to its line mode.
19. A sub-negotiation counts when our side of its option is on or offered and its data begin with SEND (1); any other is ignored. `TTYPE` is answered `IAC SB 24 0 <type> IAC SE`, the type in upper case, as BSD's, inetutils' and PuTTY's clients send it,
    and the same at every SEND, which tells the server that the list ends there; `TSPEED` `IAC SB 32 0 "38400,38400" IAC SE`.
20. `NEW-ENVIRON` is answered `IAC SB 39 0`, then per variable its type (VAR 0 for USER, JOB, ACCT, PRINTER, SYSTEMTYPE and DISPLAY, USERVAR 3 for any other), name, VALUE 1 and value in UTF-8, `IAC SE`; in names and values the bytes 0 to 3 get ESC 2 in
    front; there is no 255 in UTF-8. SEND alone asks for all, those of VAR first; a type without a name for all of that type, a name for that one: answered in the request's order with the type asked, without VALUE when the application gave none. In a request ESC
    makes the next byte part of the name, names are compared byte for byte, and what stands before the first type is ignored. A variable of the application's stands in an answer once, however often it is asked, so that the request and the environment
    bound the answer; another name is answered as often as it comes, and only when it is made of A-Z, a-z, 0-9 and _; any other is left out, because a shell behind a shown file would run what stands before a return in it. The environment is
    encoded once, when the session is made, and an answer allocates nothing.
21. `NAWS`: `IAC SB 31`, columns and rows as big-endian 16-bit numbers, each byte 255 doubled, `IAC SE`: when the option comes on, and at every `ResizeAsync` while it is on. While it is off `ResizeAsync` keeps the size for then. Columns and rows are from 0
    to 65,535, where 0 says that it is not known, and pixels, which are not sent, not negative; anything else is an `ArgumentOutOfRangeException`.
22. The answers to one read enter the send buffer together, in the order of the requests, and `WILL NAWS` stands directly before the size: BusyBox takes a size only when it arrives whole.

## Telnet: what is sent

23. Data: 255 is doubled. Unless `BinaryToServer`, CR LF stays CR LF, a CR that no LF follows in the same write becomes CR LF, or CR NUL without `LineFeedAfterReturn`, and an LF alone stays an LF. All else goes out as it is. What counts is the state when
    the bytes enter the send buffer, where our own WILL or WONT BINARY stands in the same order. With `RequestBinary` this leaves a gap of one round trip: a server that agrees reads what follows our WILL as binary, but until its DO has come a return still
    goes out as text, and such a server takes CR LF for two line ends. The option's documentation says that a program that writes a line on its own waits for `BinaryToServer` first, and for a limited time, because a server that refuses changes no mode;
    that of `WriteAsync` that a CR LF belongs into one write.
24. `SendBreakAsync` sends `IAC 243` and returns true, whatever the length, for which Telnet has no place; a negative one is an `ArgumentOutOfRangeException` (F5). `SendCommandAsync` sends 241, 244, 245, 246, 247 or 248 after IAC, in the enum's order (an
    undefined value is an `ArgumentOutOfRangeException`); a server answers `AreYouThere` with text in the session.
25. No Synch is sent after an interrupt, although RFC 1123 3.2.4 advises it: it needs TCP urgent data, which no stream of a proxy or jump host promises, and BSD's client leaves it off too (`autosynch`).

## What the application learns, limits, log

26. `Mode` changes before `ModeChanged` is called with it. The call comes on the receive loop, once per read that changed it, when the text of that read can be read; the first may come before `ConnectAsync` has returned, none after `DisposeAsync` has. It must
    return at once, as its documentation says (S10, L5); what it throws is logged as a warning and the session goes on. A change undone in the same read is not reported.
27. A limit the server breaks ends the session with `RemoteProtocolException.Exceeds`, which names it and carries the endpoint: `MaxSubnegotiationLength`, which the pump finds in `Breach`, or `MaxPendingReplies`, when more of our answers than that
    (`Answers` less those whose write has ended) wait to be written, because the server asks and does not read. The text before the breach, that of the same read included, is appended first and read first (rule 5).
28. Information: `Connected to <endpoint> over Telnet; the session is not encrypted.` (`over raw TCP` for the other), and the end with its cause. Warning: a broken limit, a `ModeChanged` that threw. Debug: each WILL, WONT, DO, DONT and sub-negotiation
    offered, received or answered, by option name and content length; each change of mode; each size given to `ResizeAsync`; what rules 9 and 11 say. Trace, built only when enabled (rule 10): other commands, the length of each read and write. The phases
    are the routes' to log (T14). Never: data, a variable's name or value, any content. No text of the server enters a message. `Events` is null unless Debug is on when the session starts; what `Start` offers is logged in `first`, before a loop runs, what
    `Decode` read and answered in `decoded`.

## Transcripts

What real servers send and the exact answers, with `OfferOptions` false, 80 x 24 and no environment (tried and modelled, every row). With the default options `DO SGA, WILL SGA, DO ECHO, WILL NAWS, WILL TTYPE, WILL TSPEED` goes out first, and the answers
are the same without those that these offers have given already (DO SGA, DO ECHO, WILL NAWS, WILL TTYPE, WILL TSPEED). `NAWS` alone stands for `SB NAWS 0 80 0 24`, `TTYPE IS` for `SB TTYPE IS 'XTERM-256COLOR'`, `TSPEED IS` for `SB TSPEED IS
'38400,38400'`; a semicolon separates one read from the next.

| Server and source | It sends | We answer | Mode at the end |
|---|---|---|---|
| Cisco IOS: seen, and nmap's fingerprint | WILL ECHO, WILL SGA, DO TTYPE, DO NAWS, 'User Access Verification'; SB TTYPE SEND | DO ECHO, DO SGA, WILL TTYPE, WILL NAWS, NAWS; TTYPE IS | echo, character |
| Cisco IOS with 8 bits: the sample of `debug telnet` in Cisco's command reference | WILL ECHO, WILL SGA, WILL BINARY, DO BINARY, DO NAWS | DO ECHO, DO SGA, DO BINARY, WILL BINARY, WILL NAWS, NAWS | all four |
| inetutils telnetd: its source. A BSD route server: seen, without TM | DO TTYPE, DO TSPEED, DO XDISPLOC, DO NEW-ENVIRON, DO OLD-ENVIRON | WILL TTYPE, WILL TSPEED, WONT XDISPLOC, WONT NEW-ENVIRON, WONT OLD-ENVIRON | |
| its second read | SB TSPEED SEND, SB TTYPE SEND | TSPEED IS, TTYPE IS | |
| its third | WILL SGA, DO ECHO, DO LINEMODE, DO NAWS, WILL STATUS, DO LFLOW | DO SGA, WONT ECHO, WONT LINEMODE, WILL NAWS, NAWS, DONT STATUS, WONT LFLOW | |
| its fourth | WILL ECHO, DO TM, 'login: ' | DO ECHO, WONT TM | echo, character |
| NetBSD telnetd: seen | DO AUTHENTICATION; WILL ENCRYPT and inetutils' first read; its second; its third; WILL ECHO, DO TM, DO BINARY | WONT AUTHENTICATION; DONT ENCRYPT and as there; as there; as there; DO ECHO, WONT TM, WILL BINARY | echo, character, binary to server |
| MikroTik RouterOS 3.23: a log in MikroTik's forum | inetutils' first three reads without OLD-ENVIRON and LINEMODE; WILL SGA, WILL ECHO, 'Login: ' | as there without those two; DO ECHO | echo, character |
| BusyBox telnetd: its source, and nmap's | DO ECHO, DO NAWS, in old ones DO LFLOW, WILL ECHO, WILL SGA, 'login: ' | WONT ECHO, WILL NAWS, NAWS, WONT LFLOW, DO ECHO, DO SGA | echo, character |
| QEMU `-serial telnet:`: its source | WILL ECHO, WILL SGA, WILL BINARY, DO BINARY | DO ECHO, DO SGA, DO BINARY, WILL BINARY | all four |
| a line service | '220 ready' | nothing | none |

## Fuzz target, doubles, tests

- `remote-telnet-stream` (class `RemoteTelnetStreamTarget`). Byte 0: bit 0 `OfferOptions`, bit 1 `RequestBinary`, bit 2 whether there is an environment (`USER` with `joe`, `LANG` with the bytes 3 and 255 in its value, a name that starts with the byte 1
  and has an empty value), bits 4 to 7 the length of a cut less one. The rest, up to 64 KiB, is the server's side, given to one `TelnetSession` in blocks of 4 KiB and to another in cuts of each block. After each block the text, the answers, their number,
  the mode and whether there is a `Breach` must agree, and both answer buffers are reset, so that no buffer grows with the input. A small reader of the target's own must find whole commands in the answers, at most two for each IAC of the block and two more
  for one that began in the block before. The block's text then goes through `Encode` of two more sessions without `LineFeedAfterReturn`, one in text and one in binary, and comes back the same from that reader, which in text takes CR NUL for CR (tried on
  five million random streams, modelled in place and with breaches on 45,000). When both hold a `Breach` the target throws it, which `RemoteRun.IsExpected` takes. `MaxSubnegotiationLength` is 256 there. Budgets: `RemoteRun.Budgets(65_536)`; the worst
  inputs, 64 KiB of `IAC SB 39 1 IAC SE` or of `IAC DO 31 IAC DONT 31`, ask for 32 KiB at once and for less than 200 KiB in all. `SourcePaths` names the six Telnet files of package 1 and not the folder, so that a change of the pump voids no campaign.
  Seeds: the server's side of each transcript, one per rule from 13 to 21, one over the limit.
- In `tests/Darkraise.Remote.Testing`, internal: `static class TelnetScript { static byte[] Parse(string script);  static string Format(ReadOnlySpan<byte> bytes); }`, the notation of the transcripts. Items are separated by commas: a verb with an option, by
  name or number (`DO NAWS`, `WONT 99`); a command alone (`NOP`, `BRK`, …); `SB`, an option and its content, made of numbers, `IS`, `SEND` and quoted text; `'text'` in printable US-ASCII for data, with `\r`, `\n`, `\0`, `\'` and `\\`; and `#` with
  hexadecimal digits for bytes as they stand (`#FF0D`). `Parse` doubles 255 in a content. `Format` writes with `#` what fits nothing else, and `Parse(Format(x))` is `x` for any bytes.
- `TelnetServerPeer` beside it, the server's end over a `MemoryDuplex`:
```csharp
sealed class TelnetServerPeer
{   TelnetServerPeer(int capacity = 262_144);  MemoryDuplex Wire;  ConnectionRoute Route;  // the duplex's capacity: with 1 every read of either side gets one byte. Route hands the client First
    Task SendAsync(string script, CancellationToken cancellationToken);  void End();  void Break(Exception error);  // End and Break are EndWriting and BreakWriting of Second
    Task ExpectAsync(string script, CancellationToken cancellationToken);  // exactly these bytes come next; other bytes, the end of the stream, or the token before all have come give an exception that shows, in the notation, what was expected and what came
    Task EchoAsync(CancellationToken cancellationToken); }  // sends back what it reads, byte for byte, until the end or the token; without an allocation once warm
```
- Tests in `T/Telnet`, under two seconds together, time on `ManualClock`, each network wait with `TestContext.Current.CancellationToken` and a `Timeout` of 30 s. Rules 13 to 23 as tables whose every row also runs cut at each byte. The transcripts through
  `TelnetTerminal`, each with `OfferOptions` false and true and with a capacity of 262,144 and of 1. Rules 3 to 9 as one theory over both terminals, and 60 of the random schedules above from fixed seeds, a failing one printing its seed; the test moves the
  clock on while a dispose waits. Rule 10 for both terminals as F7's test, with `OfferOptions` false over `EchoAsync`, in its collection `RemoteAllocations`. Rule 27 with a peer of capacity 16 that reads nothing and asks `DO 99` 1,100 times (the duplex
  itself takes the first five answers). On loopback sockets, between two texts, an urgent IAC with the data mark behind it and an IAC with an urgent data mark; the keep-alive values read back; rule 5's reset; and a session over the `NetworkStream` of a
  Unix-domain socket, which refuses some of rule 11's values.
- No behaviour test and no change to `tools/remote`: every service there must speak SSH.

## Documents and pins

- README section *Telnet and raw TCP*, below the terminal sample. Its first sentence says that nothing is encrypted; then when to choose which, what `Mode` asks of the application, what `LineFeedAfterReturn` is for, how a dead link shows (rule 11), and that
  a session through a proxy or jump host which drops silent connections is kept with `NoOperation` on the application's own timer. Two samples, each the body of a test against the peer: `### A Telnet session` (options with a route and `ModeChanged`, a line
  written, a resize) and `### A raw TCP session` (a line written, the answer read to its end). Edited too: Status, Layers, Bounded input, Buffers and throughput (a terminal holds at most 256 KiB unread and one read, 16 MiB in the second after
  a failed write, and 64 KiB to send), the lines of rule 28 under diagnostics; `CLAUDE.md`'s entry of the module and its namespace list.
- `Remote/Telnet` in the three folder lists (`tests/Darkraise.Tests/Aot/ModuleGuardTests.cs`, and `aot-matrix.acceptance.cs` and `remote-module.acceptance.cs` of `tests/Darkraise.Acceptance.Tests`), unless part 4 entered all four; the
  target in `FuzzTargets.cs`, `Ids` of `PngDecodeTargetTests.cs`, `AllIds` of `fuzz-harness.acceptance.cs`, `register.json` and the fuzz README, and its row in `RemoteFuzzTargetTests.cs`.

## Work packages

`R/`, `T/`, `D/` and `Z/` as in part 4, a fuzz id for its folder with its seeds. All of it lands in one commit: the first type in `Telnet` turns the fuzz guard and the folder guards red until 4 is there.

| Package | Owns | Needs |
|---|---|---|
| 1 session | `R/Telnet/{ITerminalCodec,TelnetCodes,TelnetSettings,TelnetEvent,TelnetMode,TelnetSession}.cs`; `R/RemoteLimits.cs` and `T/RemoteLimitsTests.cs` (the new member, its row, its smallest value 64, the sentence on bounds); `D/TelnetScript.cs`; `T/Telnet/{TelnetScript,TelnetSession,TelnetNegotiation,TelnetEncoding}Tests.cs` (rules 13 to 23); `Z/RemoteTelnetStreamTarget.cs`, `remote-telnet-stream` | parts 3 and 4 |
| 2 pump | `R/Telnet/{TerminalPump,TerminalReceiveBuffer,TerminalDialer,TerminalLog,PlainCodec,TcpTerminal,TcpTerminalOptions}.cs`; `R/Connections/ConnectionRouteOpener.cs`, with the call in `R/Ssh/SshConnection.cs`, and `T/Connections/ConnectionRouteOpenerTests.cs`; `T/Telnet/{TerminalReceiveBuffer,TerminalPump,TcpTerminal,TerminalSocket}Tests.cs` (text, end, dispose and token racing for one wait; rules 2 to 9 on the pump with `PlainCodec`, each `Test` above; rules 1, 8, 9 and 12 and the options on `TcpTerminal`; rules 5 and 11 on sockets) and their `T/Telnet/StreamRoute.cs`, a route that returns the stream it was given and keeps the request | `ITerminalCodec.cs` of 1, which is written first, as it stands here |
| 3 telnet | `R/Telnet/{TelnetTerminal,TelnetTerminalOptions,TelnetCommand,TelnetLog}.cs`; `D/TelnetServerPeer.cs`; `T/Telnet/{TelnetTerminal,TelnetTranscript,TerminalChannelRules,TerminalAllocation,TelnetSample}Tests.cs` (rules 24 to 28 and the options; the transcripts; rules 3 to 9 over both terminals with the schedules; rule 10; the bodies of the README's samples) | 1, 2 |
| 4 wiring | `Z/FuzzTargets.cs`, both id lists, `RemoteFuzzTargetTests.cs`, `register.json`, the fuzz README, the three folder lists, the module README and the table of its test (`T/RemoteReadmeTests.cs`), `CLAUDE.md` | 1 to 3 |

`TerminalLog` has the lines both terminals write (connected, ended, a broken limit, reads and writes, what rules 9 and 11 log), `TelnetLog` the others.

## Decisions taken

The roadmap left no question open for this part; these are its own.

- **A receive loop, not reads straight into the caller's buffer.** When the far end resets, Windows drops what the socket still held (tried), so only what the module has read can be read before the failure; and a dead link or a change of echo must show while
  the application reads nothing. The price is two copies at most, one when a read waits, because decoding is in place.
- **The receive buffer is C1's written again,** not shared: the channel's keeps its lock and its window with the channel, and `Telnet` may not name it.
- **Whether a session ended in order is decided in one place,** and a 0 is not trusted behind a write that a reset ended: an application closes the tab of a session that ended, and keeps that of a link that was lost to connect again.
- **The keep-alive is TCP's**, for both terminals and on by default, since it adds nothing to the session. `IAC NOP` does: QEMU's console reads every command but IAC and BRK as three bytes and loses the next key; AYT prints on the screen. `NoOperation` is
  there for the application that needs it.
- **Clear text shows** in the summary of both types, in the line at Information and in the README's first sentence. The module takes no user name or password for these sessions and never logs in by itself, so what crosses in clear is what the user types; the
  environment is what the application gives, never the process's own, which was the leak of CVE-2005-0488.
- **Return goes out as CR LF**, RFC 1123 3.3.1's default and that of PuTTY and of Cisco's client; a console server that hands the LF on to a serial line needs the other setting.
- **Our offers go first** by default, because a session has been known to fail when neither side began, and can be turned off, as RFC 1123 3.3.4 asks. **Binary only on request**: BSD's telnetd turns its output processing off with it.
- **TERMINAL-SPEED is answered**, with one fixed value: every telnetd of BSD's line asks for it.
- **`ModeChanged` is in the options**, not an event: the first changes come while `ConnectAsync` runs, and none can be missed there.
- **`TcpTerminal`**, not `RawTcpTerminal`: S11 wants `Telnet` or `Tcp` in front.
- Left out, no requirement asks: LINEMODE, remote flow control, X display, STATUS, END-OF-RECORD, CHARSET, COM-PORT (RFC 2217), AUTHENTICATION and ENCRYPT, Telnet over TLS, TN3270, rlogin; throwing output away after an interrupt; a list of terminal types;
  switching BINARY during a session; an automatic login; closing one direction of a raw TCP session.

## For the owner

- **Telnet and raw TCP need no opt-in** beyond choosing the type; a warning to the user is the application's. The other choice is an option without which `ConnectAsync` refuses, as `Legacy` is opted into for SSH.
- **CI runs no real Telnet server.** The transcripts stand in, three of them seen on real servers. The other choice is a telnetd inside the OpenSSH image, reached through a `direct-tcpip` channel, which would also prove a session through a jump host.
