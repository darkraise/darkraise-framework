# Contract of part 10: serial ports, Pageant and the Windows agent, secret storage (asks 15, 16, 17)

It binds the build. It began as the draft's contract (`git show feat/remote-drafts:docs/dforge/work/2026-12-23-1930-remote-windows/contract.md`); three readers held that against the draft, today's
tree and a user, and what they found wrong **in the contract itself** is mended here. Such a rule says **(amended)** or **(new)** behind its number; the draft follows the old words there. A rule without
the mark is what the draft was written to.

It rests on `contract-transport.md` and `contract-login.md` in `docs/dforge/work/2026-12-23-0110-remote-ssh`: their notation holds here, and their rules are cited by letter and number and looked up one
at a time; this part's own are plain numbers. Everything is in the one namespace `Darkraise.Win32UI.Remote` of `Darkraise.Win32UI`, but for the store's interface, which is in core's root, and rule 36.
Public names and options follow the surface rules S1 to S11 of `src/Darkraise/Remote/README.md`.

"(run)" marks what the draft's author tried in a prototype, under the JIT and natively, with a pipe handle for a port and an imitated agent. Nothing of the draft itself has ever been compiled.
*Not verified by anything yet*: `FileStream` over a real COM handle (its source treats every handle but a disk's alike, and the pipe behaves so); the drivers' errors, which are Chromium's, and the number
`usbser.sys` gives for a break it does not have. Verified since by run 51907541593: `CredWriteW` without a user name, and the open of a real port with its settings, `COM2` of GitHub's runner.

## What it takes from parts 3 and 4

Core grants this assembly no internals, so everything it takes is public:

- Root: `ITerminalChannel`, `TerminalSize`, `TerminalExit`; `RemoteException`, `RemoteConnectionException` with its `Phase` and `RemoteProtocolException`, by their public constructors; `RemoteSecret`, by its constructor from bytes and its
  `Span`. What core keeps inside, `RemoteDiagnostics` above all, this half writes again where it needs it (rule 15).
- `Ssh.Agent`: `SshAgentConnector` with its protected constructor, and G1 to G3. What a connector or its stream throws comes out inside an `SshAgentException`, and by A5 a login then goes on with the next key or method, for a machine seldom runs
  both agents.
- For the README's sample: `SshPasswordRequest.Attempt`, A1, A10, A13 and L5.
- Of their rules F1, L3 and T15 hold here too, F5 for an empty buffer and a negative size, and C10 for what `DisposeAsync` does to waiting and later calls.
- `RemoteLimits` gains nothing: rules 7 and 21 bound what is received here.

## Ground rules of this half

`U/` is `src/Darkraise.Win32UI/Remote/`, `P/` `src/Darkraise.Win32UI/Platform/Windows/Remote/`, `C/` `src/Darkraise.Win32UI/Core/`, `V/` `tests/Darkraise.Win32UI.Tests/Remote/`; `R/` and `T/` are part 4's.

- **Places.** Public types, logic and seams stand in `U/`, one type per file, with an `.editorconfig` of two lines: `[*.cs]` and `dotnet_diagnostic.CS1591.severity = error`. Every file that names `NativeMethods`, `NativeConstants` or a native
  struct stands in `P/`: internal types of the same namespace. `P/` is outside the native-reference count; one such name in `U/` fails `Win32UINativeReferenceTests`, and a higher count needs the owner's words (gate 12).
- **Marks.** `[Experimental("DRREMOTE001")]` stands on every type, internal ones too; no `NoWarn` in `Darkraise.Win32UI.csproj`, where a type without it that names a marked one is an error.
- **References.** Of the module a type here names the root and, for Pageant, `Ssh.Agent`; nothing else (gate 19).
- **Threads.** No call into a driver, the Credential Manager or another program runs on the caller's thread, which may be the UI thread. That goes for overlapped calls too: a driver may do its work before such a call returns.
- **Errors.** `Marshal.GetLastPInvokeError()` is read at once and becomes a `Win32Exception`. What is thrown to the application is a `RemoteException` with that one inside; its message carries the number (`Windows error 5`), never Windows'
  localized text.
- **Pointers.** Pointer code stands in methods that are not async: `&local` in an async method is error CS9123.
- **Imports**, their structs and constants stand in five new files of `C/`, inside `NativeMethods`, as `[LibraryImport]`, all in the draft. They are declared as the headers of the Windows SDK have them, and what exists already is
  used as it is; where the table below gives another shape, the table holds. `SetupComm` is declared like `EscapeCommFunction`, with two numbers.

| `NativeMethods.…` | Holds |
|---|---|
| `Kernel32.Comm.cs` | `SetupComm(SafeFileHandle, uint, uint)`, `GetCommState`, `SetCommState`, `SetCommTimeouts`, `SetCommBreak`, `ClearCommBreak`, `EscapeCommFunction`, `ClearCommError(SafeFileHandle, out uint, nint)` (0 for the status, so no `COMSTAT`); `DCB` (28 bytes), `COMMTIMEOUTS` (20); `SETRTS` 3, `CLRRTS` 4, `SETDTR` 5, `CLRDTR` 6, `CE_RXOVER` 1, `CE_OVERRUN` 2 |
| `Kernel32.FileMapping.cs` | `CreateFileMappingW`, `MapViewOfFile`, `UnmapViewOfFile`; `FILE_MAP_WRITE` 2, `ERROR_ALREADY_EXISTS` 183 |
| `User32.CopyData.cs` | `COPYDATASTRUCT` (24 bytes on x64); `WM_COPYDATA` 0x004A, `SMTO_ERRORONEXIT` 0x0020 |
| `Crypt32.cs` | `CryptProtectMemory(byte*, uint, uint)` alone; `CRYPTPROTECTMEMORY_CROSS_PROCESS` 1. `"crypt32"` joins `AllowedNativeLibraries` in `WindowsImagingAssemblyTests` |
| `Advapi32.Credentials.cs` | `CredReadW`, `CredWriteW`, `CredDeleteW`, `CredEnumerateW`, `CredFree`; `CREDENTIALW` (80 bytes on x64); `CRED_TYPE_GENERIC` 1, `CRED_PERSIST_SESSION` 1, `CRED_PERSIST_LOCAL_MACHINE` 2, `ERROR_NOT_FOUND` 1168, `ERROR_NO_SUCH_LOGON_SESSION` 1312 |

## Serial ports

```csharp
public enum SerialParity { None, Odd, Even, Mark, Space }  // the DCB's 0 to 4
public enum SerialStopBits { One, OnePointFive, Two }  // the DCB's 0 to 2
public enum SerialFlowControl { None, RtsCts, XonXoff, DsrDtr }
public sealed class SerialTerminalOptions
{   SerialTerminalOptions(string portName);  string PortName {set};  // "COM3", "COM12", as GetPortNames gives it
    int BaudRate {set} = 9600;  int DataBits {set} = 8;  SerialParity Parity {set};  SerialStopBits StopBits {set};  SerialFlowControl FlowControl {set};
    bool DtrActive {set} = true;  bool RtsActive {set} = true;  // the lines once the port is open; without effect on one the flow control drives. Raising DTR restarts some boards, and RTS raised alone holds others in reset (rule 13)
    ISimpleLogger? Logger {set}; }
public sealed class SerialTerminal : ITerminalChannel  // a serial port. It is opened, not connected: nobody answers, and no read gives 0, for a line has no orderly end
{   static IReadOnlyList<string> GetPortNames();  // the ports there are now, COM3 before COM12; empty when there are none
    static Task<SerialTerminal> OpenAsync(SerialTerminalOptions options, CancellationToken cancellationToken = default);
    string PortName;  ValueTask SetDtrAsync(bool active, CancellationToken cancellationToken = default);  ValueTask SetRtsAsync(bool active, CancellationToken cancellationToken = default);
    internal SerialTerminal(ISerialDevice device, SerialTerminalOptions options, TimeProvider time);  // starts its loops; every delay and limit runs on time
    internal static readonly AsyncLocal<Func<SerialTerminalOptions, ISerialDevice>?> OpenDeviceForTest; }  // when set, OpenAsync calls it in the place of SerialDevice.Open
interface ISerialDevice : IAsyncDisposable  // the open port. A read, a write or a probe that throws, but for the cancellation asked of it, means that it is gone; a break or a line also throws when the device has none (rule 9). The last four block, and throw a Win32Exception
{   ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);  ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);  // a read that gives 0: the driver had nothing, no end
    uint Probe();  void SetBreak(bool active);  void SetDtr(bool active);  void SetRts(bool active); }  // Probe: the line errors since the last call, CE_…
static class SerialPortNames { static bool IsValid(string name);  static IReadOnlyList<string> Order(IEnumerable<object?> values); }  // rules 1 and 14
// in P/
interface ISerialCalls  // in P/, new: the calls into Windows that a port takes and a pipe refuses, one member each: open, SetupComm, GetCommState, SetCommState, SetCommTimeouts, ClearCommError, SetCommBreak, ClearCommBreak, EscapeCommFunction; each returns Windows' error, 0 when it worked
sealed class SerialDevice : ISerialDevice
{   static SerialDevice Open(SerialTerminalOptions options, ISerialCalls? calls = null);  SerialDevice(SafeFileHandle handle, ISerialCalls? calls = null);  // null: Windows' own  // Open blocks. The constructor owns the handle; a test passes one end of a pipe
    static void Apply(ISerialCalls calls, SafeFileHandle handle, SerialTerminalOptions options);  // rule 3 from SetupComm on
    static RemoteConnectionException OpenFailure(string call, int error, SerialTerminalOptions options);  // rule 6; call: the function that failed
    static DCB Configure(DCB current, SerialTerminalOptions options);  static COMMTIMEOUTS Timeouts; }
```

What the rules rest on:

- **`FileStream`, not `ThreadPoolBoundHandle`.** The time-outs belong to the device and rule overlapped calls whoever issues them ("Time-outs", Microsoft Learn). `new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true)` issues
  them over a bound handle of its own, cancels with `CancelIoEx`, lets a read wait while a write runs, allocates less than a byte per warm read and publishes natively without a warning (run).
- The time-outs of rule 5 are documented for this use (COMMTIMEOUTS, Remarks). .NET's `SerialStream` sets exactly these, Chromium 5 minutes as the constant; 0xFFFFFFFF there is refused.
- A device pulled out, as Chromium's `serial_io_handler_win.cc` met it: FTDI and CP210x drivers end the waiting read with error 995; Windows' own `usbser.sys` leaves it waiting and fails the next write with 31; others answer 5, 22 or 1617.
  Neither the read nor its error can be relied on: rules 8 and 9.
- A break and the control lines are optional for a USB device (CDC-ACM), whose driver can say so only when it is asked. PuTTY and Chromium go on when `SetCommBreak` fails, .NET throws and leaves the port open: rule 9's end.
- Windows' own driver starts each open with a receive queue of 4,096 bytes (Microsoft's driver samples, `serial/openclos.c`). At 921,600 baud that is 44 ms, which a garbage collection can outlast, and without flow control the bytes behind it are
  gone.
- `Pipe`, in its source of v10.0.0: `PipeWriter.Complete(exception)` hides from the reader the bytes already written (run), so the cause is kept in a field; `WriteAsync` and `FlushAsync` with a token that is already cancelled return before they
  copy or publish a byte.

1. A name is 1 to 64 US-ASCII letters, digits, `_`, `-` or `#`; anything else, a backslash above all, is an `ArgumentException` (`\\host\pipe\x` would make Windows log on to that host). It is opened as `\\.\` + name whatever its number, the form
   that COM10 and above need.
2. **(amended)** `OpenAsync` copies the options, then checks the copy before any I/O: the name (rule 1), a baud rate of at least 1, 5 to 8 data bits, defined enum members, each message in F1's form. The constructor refuses a null name;
   the setters check nothing. It opens on the thread pool, because a Bluetooth port can block for seconds. Cancelled, it returns at once; a port that opens afterwards is closed (run), and an open that fails afterwards leaves no unobserved
   exception.
3. **(amended)** `CreateFileW` with read and write access, share mode 0, `OPEN_EXISTING`, `FILE_FLAG_OVERLAPPED`; then `Apply`, at every open, because Windows hands on what the last program left: `SetupComm` with a queue of 65,536 bytes for
   what is received and 4,096 for what is sent; `GetCommState` into a `DCB` whose `DCBlength` is 28; `SetCommState(Configure(…))`; `SetCommTimeouts`; and `ClearCommError` once, so that a driver without it fails here and not at the first
   probe. `SetupComm` comes first, because the driver sets the two flow-control limits that `GetCommState` reads from the length of the queue (`serial/read.c`); a driver may refuse it, which is no failure. Any other failure closes the handle.
   All of it goes through `ISerialCalls`, because no computer of ours has a port: a test passes calls that record what they get and fail with a number, over one end of a pipe, and so the good open is proved call by call. The class behind the
   interface holds no logic: each member is one import and its error.
4. `Configure` sets `BaudRate`, `ByteSize`, `Parity`, `StopBits`, `XonChar` 0x11, `XoffChar` 0x13 and bits 0 to 14 of `Flags` from zero, and leaves the rest as read. Bit 0 `fBinary` always; 1 `fParity` unless `None`; 2 `fOutxCtsFlow` and bits
   12-13 `fRtsControl` = 2 for `RtsCts`; 3 `fOutxDsrFlow` and bits 4-5 `fDtrControl` = 2 for `DsrDtr`; 8 `fOutX` and 9 `fInX` for `XonXoff`; a line that no flow control drives has 1 when active, else 0. Windows does not hand bit 1 on to the driver, so it reads back as 0; `Parity` is kept (run 51907541593, `COM2`). With both lines active: `None` 0x1011,
   `RtsCts` 0x2015, `XonXoff` 0x1311, `DsrDtr` 0x1029; parity adds 2. `fAbortOnError`, `fNull`, `fErrorChar` and the others stay 0: a line error never stops the port, no byte received is dropped or replaced.
5. `Timeouts`: `ReadIntervalTimeout` and `ReadTotalTimeoutMultiplier` 0xFFFFFFFF, `ReadTotalTimeoutConstant` 0xFFFFFFFE, both write values 0. A read returns what is there, else waits for the first byte; a write waits as long as the flow control
   holds it. Nothing polls.
6. **(amended)** A failed open is a `RemoteConnectionException` of phase `Connecting`. Its message names the port and the number; `Endpoint` is null, for a port is no host. `IsTransient` means what core's README says, "the same call,
   unchanged, may succeed later". The old table called a port that is not there final, so an application that opens again while `IsTransient` gave up at its first try after each pull-out and each restart of a board with USB of its own; and it
   took every error of a port that is just coming or going for "no serial port".

| The call that failed, its error | The message also says | Transient |
|---|---|---|
| `CreateFileW`, 2 or 3 | there is no such port now | yes |
| `CreateFileW`, 5 or 32 | it is open already, here or in another program | yes |
| `GetCommState` or `ClearCommError`, 1 or 50 | it is no serial port | no |
| `SetCommState`, 87 | the driver refuses these settings, and names them | no |
| `SetCommState`, any other | the settings | yes |
| anything else, such as 22, 31, 995, 1167 | - | yes |

7. **Receiving.** One loop, started without the caller's `ExecutionContext`, reads the device into a pinned buffer of 4 KB and copies into a `Pipe` (pause at 1 MiB, resume at 512 KiB). So output leaves the driver's queue whether or not anyone
   reads, a cancelled `ReadAsync` never touches the driver and loses nothing, and a loss shows without a reader. With 1 MiB unread the loop rests; the driver's queue fills, and the flow control, where there is one, holds the far end. What a read
   gave goes into the pipe whatever has happened meanwhile, also when the loss was found elsewhere or the read was being cancelled: the write to the pipe gets no token, and the end frees a resting loop with `CancelPendingFlush()`. Test: a fake
   whose read gives `last` only once it is cancelled, after a probe has failed: `ReadAsync` gives those bytes, then the exception. **(amended)** `ReadAsync` clears what it has copied out of the pipe before it advances, for the pipe
   gives its memory back to the shared pool and a session may show a secret; core's terminals do the same (`TerminalReceiveBuffer.ReturnFirst`).
   What nobody read never goes back either: the pipe's reader is not completed at the end, so its memory is left to the collector.
8. A device read that gives 0 bytes is no end: `Probe()`, 50 ms, then the next read, so that a driver which keeps answering with nothing cannot spin the loop (run).
9. **The loss.** `Probe()` (`ClearCommError`) also runs every 2 s. The first failure of a probe, a read or a write, an unasked cancellation included, is the loss: one transient `RemoteConnectionException` without a phase, `The serial port COM3
   was lost (Windows error 31).` What was thrown is inside; the number is that of the `Win32Exception`, for one of `FileStream`'s the low word of its `HResult`, and 995 for the cancellation. A break or a line change that fails is not the loss by
   itself, because a device may have neither: `Probe()` runs at once, and only when it fails too is the port lost. **(amended)** The same holds for a write whose caller has cancelled it and that the driver ends with another error than the cancellation: `Probe()` decides.
   A driver that hangs inside `ClearCommError` or in the call of a read stops the watch: what waits then learns of a loss only when it is disposed, within rule 10's 2 s, and writes go on meanwhile. The README of Win32UI says so.
10. **The end**, by a loss or by `DisposeAsync`, runs once, in this order: stop the loops and cancel what is pending, a break's time included; wait at most 1 s for the loops and for the break to be cleared; close the device on the thread pool,
    waiting 1 s at most; end the received output; settle `Completion`. So a driver that hangs costs 2 s and leaves nobody waiting (run), the port is free when `Completion` settles, and a replugged adapter can have its name back, which it cannot
    while the old handle is open. No `FlushFileBuffers`: on a held line it waits for ever.
11. After a loss `ReadAsync` gives what was received, then throws the exception, the same object at each call; waiting and later calls of every other member throw it at once; `Completion` faults with it and is observed (T15). `DisposeAsync`
    never throws; every waiting and later call then throws `ObjectDisposedException` (C10), `Completion` gives an empty `TerminalExit` unless the port was lost before, and a second `DisposeAsync` awaits the same end.
12. **Sending.** Writes take turns in the order they were called, in a queue of the terminal's own, because a `SemaphoreSlim` promises no order (part 7, rule 6). Their bytes go to the driver in pieces of 4 KB at most, one after the other, each
    copied into a second pinned buffer. So the driver never holds memory of a caller, and no caller waits for a driver that keeps a piece: a write that is cancelled or cut off by the end returns at once, the piece under way is cancelled in the
    driver, and the next write waits until the driver has let go of it. A write completes when the driver has taken every byte; closing right after it can cut off the last ones. A cancelled one reports the cancellation, what was sent stays sent,
    and the terminal goes on (run). An empty write is done at once. **(amended)** Core's terminals give what was accepted a second to leave; this one cannot know when the line has it. The README says so in both places.
13. **(amended)** **Breaks and lines.** `SendBreakAsync` calls `SetCommBreak`, waits the time, calls `ClearCommBreak`, this also when it was cancelled or the terminal disposed meanwhile, and returns true. When `SetCommBreak` fails and the port is still there
    (rule 9) it returns false, for the endpoint has no break, and logs the number at Debug. A `ClearCommBreak` that fails is the loss: a line left in a break carries nothing. Breaks take turns among themselves, but neither a break nor a line
    change waits for a write: a write held by the flow control is when a user needs them, and a break only suspends it. `TimeSpan.Zero` is 400 ms, PuTTY's length; negative or above 60 s is an `ArgumentOutOfRangeException`. `SetDtrAsync` and
    `SetRtsAsync` go through `EscapeCommFunction`; a line that the flow control drives is an `InvalidOperationException`, one that the device refuses while the port is still there a `RemoteException`, not transient, that names the line and the
    number. Tests: a fake whose `SetBreak` fails with 31 and whose `Probe` succeeds gives false, and a write after it arrives; the same for `SetDtr`; with a failing `Probe` both are the loss. The numbers of `EscapeCommFunction` are proved through `ISerialCalls`: raise and lower are not swapped. The README says of boards whose reset hangs on both lines, as an ESP32's does, that
    `DtrActive = false` alone leaves RTS raised, which holds them in reset: they need both false.
14. `ResizeAsync` refuses a negative number (F5) and does nothing else while the port is open. `ReadAsync` refuses an empty buffer (F5), and a second read beside a waiting one is an `InvalidOperationException`. After the end and after
    `DisposeAsync` all of them, the empty write too, throw what rule 11 says. `GetPortNames` gives the values, not the value names, of `HKLM\HARDWARE\DEVICEMAP\SERIALCOMM` that are strings and pass rule 1, once each, ordered by the text before
    the digits at the end, then by the number these make, however many they are. No key: no ports. **(amended)** A value is cut at its first NUL before rule 1 looks at it: Bluetooth drivers are reported to leave characters behind it. The key to read is an argument of an internal overload, so a
    test reads a key of its own under `HKCU\Software`, deleted in `finally`.
15. Logged: Information, the port opened (name, baud rate, framing, flow control) and closed (its cause, when lost); Warning, received bytes were lost before they were read (`CE_RXOVER` or `CE_OVERRUN` from a probe), once until a probe is clean
    again; Debug, a break with its length, a line set, a driver that refuses `SetupComm`. Never data. What the logger throws, in `IsEnabled` too, is caught and ends nothing: core's `RemoteDiagnostics` is internal, so the terminal has the same
    few lines of its own. The line for the end is written after `Completion` has settled. Test: a logger that always throws, over an open, a break and a loss.

Traps of rules 7 to 13. The end waits for the loops, so no loop waits for the end. What comes back from the driver after the output has ended is dropped, not written into a completed pipe. A piece of a write is copied under the lock that its
cancellation takes too, or the terminal sends from memory the caller has back. Nothing is completed, logged or called back under that lock, and no continuation of a caller runs on a loop (T15).

## Pageant

```csharp
public sealed class PageantConnector : SshAgentConnector  // an application lists it beside the default one: [new SshAgentAuthentication(), new SshAgentAuthentication(new PageantConnector())]
{   PageantConnector();  internal PageantConnector(Func<IReadOnlyList<string>> findPipes, Func<nint> findWindow, Func<nint, string, int> send);
    internal SecurityIdentifier User {init};  internal PageantTurn Turn {init};  internal TimeProvider Time {init}; }  // the second is for tests, which pass all three; the first passes PageantPipes.Find, PageantWindow.Find for class and title Pageant, and Send. The defaults of the three: the user of this process, PageantTurn.OfThisProcess, the system's clock
sealed class PageantTurn  // new, rule 20: one exchange over the window at a time
{   static PageantTurn OfThisProcess; }
sealed class PageantStream : Stream  // agent messages over a transport that takes one whole request and gives one whole answer
{   PageantStream(Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> exchange); }  // both with their length in front
// in P/
static class PageantPipes
{   static IReadOnlyList<string> Find();  static IReadOnlyList<string> Find(string suffix);  static IReadOnlyList<string> Match(IEnumerable<string> paths, string suffix);  // the names, without \\.\pipe\, that rule 17 lets in
    static string Suffix();  static string SuffixOf(ReadOnlySpan<byte> block);  // Suffix: SuffixOf the 16 bytes as CryptProtectMemory left them, or as they were when it failed
    static bool IsOwnedBy(PipeStream pipe, SecurityIdentifier user); }
static class PageantWindow
{   const int MaxMessage = 262_144;  // the mapping's size: length and message
    static nint Find(string className, string title);  static nint FirstOf(Func<nint, nint, nint> next, Func<nint, bool> isOurs);  // rule 18; 0: none
    static bool IsOwnedBy(nint window, SecurityIdentifier user);
    static int Send(nint window, string mappingName);  static byte[] Exchange(ReadOnlySpan<byte> request, Func<string, int> send, string? mappingName = null); }  // both block until Pageant has answered; Send: 0 when it did, else Windows' error, and -1 when the window gave 0 without one. The name is for a test
```

The two ways in, read in PuTTY 0.83 and again in 0.85 (`windows/utils/agent_named_pipe_name.c`, `utils/cryptoapi.c`, `agent-client.c`, `pageant.c`); russh's `pageant` crate does both alike:

- **Pipe**, Pageant 0.75 and later: `\\.\pipe\pageant.<user>.<suffix>`. The suffix comes from the constant `Pageant`, not from the user's name: its 7 bytes padded with zeros to 16 (`CRYPTPROTECTMEMORY_BLOCK_SIZE`), encrypted in place by
  `CryptProtectMemory` with `CRYPTPROTECTMEMORY_CROSS_PROCESS`, whose key every process of the computer shares until it restarts, other users' too; then the SHA-256 of `00 00 00 10` and those 16 bytes, in lower-case hex. When the call fails the
  16 plain bytes are hashed. `<user>` is the user principal name up to `@`, else the account name. Every user can list the pipes and can make one with this suffix: the suffix finds a Pageant and proves nothing, only the owner does. On the pipe
  runs the plain agent protocol, a uint32 length before each message.
- **Window**, every version, and gpg-agent's `enable-putty-support`: class and title `Pageant`. The client makes a named file mapping, writes length and message at its start and sends `WM_COPYDATA`, `wParam` 0, `dwData` 0x804E50BA, `lpData` the
  mapping's name in ANSI, `cbData` with its NUL. A result above 0: the answer stands at the start of the mapping. The sender waits while Pageant asks its user for a passphrase.

16. `ConnectAsync` looks for the pipe, then for the window, both on the thread pool. It keeps no state, so it may be called any number of times, also at once: agent forwarding opens one connection for each channel (part 6, rule 19). Whatever
    fails on the way to the pipe, but for a cancellation, leads on to the window. Neither there: `No Pageant answers for this user.`, a `RemoteConnectionException` of phase `Connecting`, transient as `Unavailable` is.
    **(amended)** One object serves a login, every `ForwardAgent`, the jump hosts and each reconnect, and finds a Pageant that was started, ended or started again meanwhile.
17. **Pipe.** `Match` lets in a name that starts with `pageant.`, ends with `.` and the suffix and has at least one character between the two, none of them `/`, `\` (Windows lists `pageant.x\..\..\UNC\host\share\x.<suffix>` as a pipe and
    opens a file on another computer for it) or a control character; `Find` applies it to `Directory.EnumerateFiles(@"\\.\pipe\")` (run: 1 ms). So `<user>` need not be built again, which would take one library more. .NET puts the path
    together with `Path.GetFullPath`, which would turn `pageant./../../UNC/host/share/x.<suffix>`, a name any user here can give a pipe, into `\\.\UNC\host\share\x.<suffix>`, and Windows would log on to that host: nothing is opened that
    `Match` did not return. The pipes are opened with `NamedPipeClientStream(".", name, InOut, Asynchronous, TokenImpersonationLevel.Anonymous)` and have 2 s all together, not each: first the one whose `<user>` is `Environment.UserName`
    (case ignored), then the others, each once with `ConnectAsync(1, token)`; then those that threw a `TimeoutException`, busy or gone since, in turn until the time is over. Never with 0, which Windows reads as the time the pipe's maker has
    set. Before a byte is sent the owner (`GetAccessControl().GetOwner`) must be `WindowsIdentity.GetCurrent().User`, as PuTTY demands (run). One that does not open or is somebody else's is passed over. Not `PipeOptions.CurrentUserOnly`: it
    compares with the token's `Owner`, a group in an elevated program. Test: five pipes whose one instance is taken stand in front of the right one, which answers.
    **(amended)** The user is `User`, so a test plays the stranger without another account: it gives the connector another SID, and its own pipe is then somebody else's.
18. **Window.** `Find` walks the top-level windows with `FindWindowExW(0, previous, …)` and then the message-only ones with `FindWindowExW(HWND_MESSAGE, previous, …)`, because gpg-agent's is one and the first walk never reaches it behind another
    window (run). `FirstOf` is that double walk over `next(parent, previous)`, 64 windows each at most. A window is ours when its process runs as the user of rule 17: `GetWindowThreadProcessId`, `OpenProcess` with
    `PROCESS_QUERY_LIMITED_INFORMATION`, `OpenProcessToken` with `TOKEN_QUERY`, `new WindowsIdentity(token).User` (run). A process or token that does not open is somebody else's; Windows would refuse the message as well.
    **(amended)** A walk that found none is done once more, for a stranger's window that closes in the middle ends the walk before ours. The window is looked for anew **at each exchange**, not kept from the connect: Pageant may have been
    started again since.
19. The mapping is called `PageantRequest` and 32 random hex digits, is 262,144 bytes long and has the descriptor `O:{sid}D:P(A;;GA;;;{sid})` with the SID of rule 17's user: Pageant compares its owner with the user, and an elevated program's
    default owner is the Administrators group. `ERROR_ALREADY_EXISTS` is a failure: somebody else made it.
20. **(amended)** An exchange runs on a thread of its own (`TaskCreationOptions.LongRunning`) through `SendMessageTimeoutW` with `SMTO_ERRORONEXIT` and 10 minutes, not `SMTO_ABORTIFHUNG`: the window's thread looks hung while its user types.
    A cancelled exchange returns at once; its thread keeps the mapping until Pageant lets go, then drops the answer, and what it throws is observed. The request's buffer is never pooled, for that thread may still read it.
    **One exchange at a time in the process** (`PageantTurn`), for the window answers one at a time in any case and none while it asks its user. The turn is awaited with the caller's token *before* there is a thread or a mapping, and the thread
    gives it back when the window has let go. When the caller of the exchange that holds the turn has left (cancelled or disposed), those that wait and those that come fail at once with a transient `RemoteConnectionException`, `Pageant
    still waits for its user.`, until the thread is back. Without it a server with a forwarded agent can cause one question and then open and close channels, each of which keeps a thread and 256 KiB for ten minutes; and a login that was
    cancelled at the question makes every later one wait 120 s without a word, which is `sshd`'s whole grace time, so that no other method gets its turn. Test: 100 streams given up while the window holds the first: one thread, one mapping.
    A window that did not answer is named with its number: refused (5), timed out (1460), gone (1400).
21. `PageantStream` gathers what is written into whole messages, runs one exchange for each inside that write and hands the answer to the reader; a read may wait before the first write (run). Core asks one thing at a time and reads its answer
    (G2; part 6, rule 20), so no more than one answer waits here. A length outside 1 to 262,140, asked or answered, is a `RemoteProtocolException`, judged before a byte is copied; a message that could not be handed over (rule 19) or that nobody
    answered is a transient `RemoteConnectionException`. Each says which, because of an exception of any other type `SshAgentClient` shows the type's name alone. After a failed or cancelled exchange the stream is over: a read gives 0, a write
    throws `ObjectDisposedException`. `Dispose` and `DisposeAsync` end a waiting read and a waiting write at once with an `ObjectDisposedException`, also while an exchange is under way, whose thread goes on alone: `SshAgentClient.DisposeAsync`
    promises that to its callers, and a forwarded agent channel that closes needs it. `FlushAsync` is done at once, the array overloads go to those with `Memory`, the synchronous reads and writes throw `NotSupportedException`. What the bytes
    mean is for core's agent client. Test: `send` waits, and `DisposeAsync` of an `SshAgentClient` over the connector ends its `GetIdentitiesAsync` at once.

## Secret storage

What Windows has, and who uses it (looked up 2026-12-22):

- **Credential Manager** keeps a generic credential per user: a case-insensitive name and up to 2,560 bytes, for the session, for this computer or roaming
  ([CREDENTIALW](https://learn.microsoft.com/en-us/windows/win32/api/wincred/ns-wincred-credentialw)).
- **DPAPI** encrypts any length under the user's logon and keeps nothing: the file is the program's. It opens on that computer, or on others with a roaming profile
  ([CryptProtectData](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata)).
- **Neither hides a secret from another program of the same user:** "Generic credentials can be read and written by user processes" ([Kinds of Credentials](https://learn.microsoft.com/en-us/windows/win32/secauthn/kinds-of-credentials)); Electron
  says it of DPAPI ([safeStorage](https://www.electronjs.org/docs/latest/api/safe-storage)).
- A network logon, such as an SSH session into Windows, has no credential set: error 1312 ([CredWriteW](https://learn.microsoft.com/en-us/windows/win32/api/wincred/nf-wincred-credwritew)).
- PuTTY stores no password ([FAQ A.2.2](https://www.chiark.greenend.org.uk/~sgtatham/putty/faq.html)); WinSCP stores them recoverably unless a master password is set ([docs](https://winscp.net/eng/docs/security_credentials)); VS Code uses
  Electron's safeStorage, so DPAPI ([docs](https://code.visualstudio.com/api/extension-capabilities/common-capabilities)); Windows Terminal the PasswordVault for its Azure tokens
  ([source](https://github.com/microsoft/terminal/blob/main/src/cascadia/TerminalConnection/AzureConnection.cpp)); Git Credential Manager the Credential Manager, DPAPI files by choice
  ([docs](https://github.com/git-ecosystem/git-credential-manager/blob/main/docs/credstores.md)).

```csharp
namespace Darkraise.Remote;  // core's root, beside RemoteSecret
public interface IRemoteSecretStore  // secrets kept between runs, each under a name the application chooses; safe for concurrent use
{   ValueTask<RemoteSecret?> GetAsync(string name, CancellationToken cancellationToken = default);  // null: none; the caller disposes it
    ValueTask SetAsync(string name, RemoteSecret secret, CancellationToken cancellationToken = default);  // replaces; the secret stays the caller's, who keeps it until the task ends
    ValueTask<bool> RemoveAsync(string name, CancellationToken cancellationToken = default);  // false: there was none
    ValueTask<IReadOnlyList<string>> GetNamesAsync(CancellationToken cancellationToken = default); }  // in ordinal order, never a secret
namespace Darkraise.Win32UI.Remote;
public sealed class WindowsSecretStore : IRemoteSecretStore  // the user's Credential Manager
{   WindowsSecretStore(string application);  string Application;  static int MaxSecretLength;  // 1 to 64 characters, no control character, '/', '*' or '?': what sets its entries apart; 2,560 bytes
    internal WindowsSecretStore(string application, ICredentialVault vault); }
interface ICredentialVault  // each call returns the Windows error, 0 when it worked
{   int Read(string target, out RemoteSecret? secret);  int Write(string target, ReadOnlySpan<byte> secret);  int Delete(string target);  int List(string filter, out IReadOnlyList<string> targets); }
sealed class CredentialVault : ICredentialVault  // in P/
{   static CredentialVault Computer;  static CredentialVault Session; }  // how long what it writes is kept: CRED_PERSIST_LOCAL_MACHINE, the product's; CRED_PERSIST_SESSION, its test's
```

**No part of the module calls the store.** It is a library for the application, which hands what it reads to the callbacks that ask for a secret (`SshPasswordAuthentication`, `SshPrivateKey.LoadAsync`, the proxies' `Credentials`) and decides
when to keep one: after a login that worked, with the user's word. The README's sample shows it, and rules 27 to 34 bind the sample.

22. **(amended)** For every store: a name has 1 to 512 characters, so that a user, a host of 255 bytes and a port fit, no control character, `*` or `?` (else an `ArgumentException`), and is compared without regard to case. Spaces at its ends are a part of it. Windows itself does both (run 51907541593): it keeps such spaces, the name without them being another one, and takes two cases for one also in Latin, Greek and Cyrillic letters beyond ASCII, where the later write replaces the entry. A secret too long for the store is
    an `ArgumentException` that names the limit. A store that cannot be used is a `RemoteException`, not transient, never null or an empty list.
23. **(amended)** An entry: target `{application}/{name}`, `CRED_TYPE_GENERIC`, no user name, no comment, the secret's bytes as they are; an empty secret is kept as one. An application may have `:` and `=` in its name, which Windows keeps as they are, but not `:target=` in any case, which is an `ArgumentException`: `LegacyGeneric:target=a` is found as `a` too (the same run), so two applications would share their entries, and Windows has more starts of that form. The name of a secret has no `:target=` either: Windows took `{application}/a:target=b` and did not list it under the application (run 51929442124). The user sees and deletes it in the Control Panel; the README says "delete it there, change it in the application", for the
    editor there is believed to write the text as UTF-16, and the store hands out the bytes as they are. `List` asks for `{application}/*` and
    takes generic entries only; the store cuts the prefix off by its length, for its case may differ, and leaves out what rule 22 would refuse.
24. `ERROR_NOT_FOUND` is null, false or an empty list. Any other error is the `RemoteException`, with its number, the name escaped in it for `get`, `set` and `remove` alike; 1312 says that this logon session has no credential store.
25. The blobs in what Windows returns, a list's too, are cleared before `CredFree`; `Read` makes the `RemoteSecret` from Windows' memory. `SetAsync` copies the secret into a pinned array of its own, cleared in `finally`, and reads `Span` once
    more before it calls the vault: when the application has disposed the secret meanwhile, that throws the `ObjectDisposedException` and the old entry stays, where a cleared buffer would be kept as the password. Test: a secret disposed before
    the call runs leaves the entry as it was.
26. Each call runs on the thread pool; the token counts until it starts. Nothing is logged: a name tells the host and the user. A message holds the name and the number.

Not promised, and said in the README: protection from other programs of the same user or an administrator; that an entry survives (the user removes it, an administrator resets the password, Windows is installed anew: null means ask); another
computer; a network logon; more than 2,560 bytes, so a private key stays a file and its passphrase goes here.

### A login that keeps its password: what the README's sample shows (all new)

The draft's sample was wrong in ways that lose a password or lock an account, and the old contract had asked for it. The sample becomes one class of the application, `LoginSecrets`, of 90 lines at most, which core's README shows whole
(`secret-login`), with ten lines that use it (`secret-login-use`); `SecretStoreSampleTests` runs both. It is no type of the module: whether the module should have one is decided when part 11 builds an application on it (`deferred.md` 2).

27. Each secret is held with the entry it belongs to, `$"{Uri.EscapeDataString(request.UserName)}@{request.Endpoint}"`, in a map, because a jump host and its target ask through the same callback. What is typed for one is never kept under, or sent to,
    the other. Two hosts with one private address behind two jump hosts share an entry; the README says to put the route into the name.
28. At attempt 1 the callback gives the secret it holds for the entry, else the stored one. A question above attempt 1 for the same entry says that the one before was refused: it is remembered for the life of the object, and a refused stored
    password is **never given again**, not at a reconnect either, whose attempts begin at 1 anew. It is removed from the store when another password was accepted for the entry and the user does not want that one kept; a store that fails there costs nothing.
29. What was typed is offered to be kept only when it is known to be right: for the target when `Info.AuthenticationAttempts` holds a `password` that is `Accepted` or `PartiallyAccepted` (so also with a second factor, and not when a key let the user in);
    for a jump host, whose attempts nobody reports, when no question for the same entry came after it and it was not the last of `MaxAttempts`.
30. The accepted secrets live as long as the object, which lives as long as the connection: `SshReconnectingConnection` asks again at each reconnect, and the user is not asked for what they typed already. `Dispose` clears all. With nobody to ask, and
    when the connect was cancelled while the user typed, the callback gives null and clears what was typed.
31. `ChangePassword` puts a copy of the new password in the place of the old one, with the same entry; it is then what rule 29 offers, for the stored one has expired.
32. A server that takes the password by keyboard-interactive alone never gets the stored one by this sample. The README says what an application may do about it: answer the one hidden prompt of the first round, and never a later one or a second prompt,
    which may ask for a code.
33. A passphrase is known to be right only when `SshPrivateKey.LoadAsync` has returned with it; a login proves nothing about it. The entry is the path through `Uri.EscapeDataString`, since a path can hold `?` (`\\?\`); a path that is too
    long is an `ArgumentException`, which is caught and costs only the keeping. A sample of its own, `secret-passphrase`.
34. The proxies' `Credentials` has no attempt number: a stored wrong one would fail for ever. After a `RemoteAuthenticationException` whose `Endpoint` is the proxy the entry counts as refused (rule 28) and the next connect asks. The user name is part of
    the entry. One paragraph in the README and a test; no sample.

## Pageant and Windows' agent in a login (new)

35. One `PageantConnector` for the login and for every `ForwardAgent` of a connection: sessions of one connection that forward different connector objects are refused (`SshAgentForwarder.cs:70`). The README's sample makes the object first and uses it in both
    places. For a host from `ssh_config` it is added to the resolved host: `Options.Authentication`, each of `JumpHosts`, and `Shell.ForwardAgent`; the README shows it in four lines and a test runs them against scripted servers.
36. `IdentityAgent` with a pipe's path reaches Pageant through core's `SshAgentPipeConnector`; `pageant.exe --openssh-config FILE` writes that line for an `Include`. In core a pipe's name with a segment `.` or `..`, by either slash, is refused as an option is
    (`ArgumentException`, and by the resolver as a line that cannot be applied): .NET would turn it into the path of another computer and Windows would log on there. The file is written in the ANSI code page, so with a user name that is not ASCII core reports
    the line it cannot read, by file and number; the README says so. An `Include` of a file that is not there is no error.
    **What this way does not check:** core's connector asks nobody who owns the pipe, as Windows' own `ssh.exe` does not, so rule 17's promise holds for `PageantConnector` alone: on a computer with other users one of them could stand in for a Pageant
    that does not run and learn which hosts and users are logged in to; it gets no key. Both READMEs say so and name `PageantConnector` as the way there (`deferred.md` 4).
37. Windows' own OpenSSH agent is core's `SshAgentConnector.Default`. Where its service is off, which is how Windows ships, the pipe is not there, the login goes on with the next method within 250 ms, and `WhyNotTried` says why. Beside it Pageant: either may be
    missing, both may hold the same key, and one that was declined is not asked for in the other's place: core's decision, a sentence in the README, as are gpg-agent's 16,384 bytes for a message and that Pageant's question may open behind other windows.

## Tests

Levels, as `flows.md` names them. `fake`: a stand-in for the device, the vault, the pipe list or the window. `real`: Windows itself, on any PC, with nothing that has to be plugged in or installed; it leaves nothing behind, and never writes to the Credential Manager.
`vault`: Windows' own Credential Manager, the class `CredentialManagerTests` alone, and only where the switch below is on. `core`: in `Darkraise.Core.Tests`. `runner`: only on GitHub's Windows runner, where a real Pageant, Windows' agent service and a kept credential are fair game. They run when three things hold together: `GITHUB_ACTIONS` is `true`, `RUNNER_ENVIRONMENT` is `github-hosted`, and
`DARKRAISE_RUNNER_PROGRAMS` names the folder of the programs; else they skip, and the job fails when one skips. No variable set by mistake lets them near a person's agent. `port`: a runner test that needs a COM port and skips where there is none; the job prints whether there was. `device`: a person with an adapter; it proves nothing until they have done it.

- No test starts a program but the `runner` ones, which start Pageant and `ssh-add` with a limit and end what they started by its PID. They take their own key out of
  Windows' agent (`ssh-add -d`) and never empty it, and refuse to run when it holds a key already; the service is started and stopped by a step of the job, by no test, and
  the tests that need it off (`RunnerAgentOffTests`) run in a step before that. None opens a port or looks for a Pageant that the machine has, but for `port`, `runner` and `device`. None leaves a handle,
  thread, window, registry value or credential behind; what a test holds back it lets go in `finally`, and a `finally` never hides the first failure.
- **The switch** (the owner's word, 2026-12-26): a test that reaches the Credential Manager, to write, read, list or delete, runs only where `DARKRAISE_CREDENTIAL_TESTS` is `1`. The CI job `remote-windows` sets it and nothing else does: no script, no guide's command, no
  session. Everywhere else the test skips, and its reason names the variable: `Assert.SkipUnless` is its first line, before the conditions of the `runner` tests. `before_push.sh` and `planted.py` take the variable out of their environment. It is set on a PC only after its owner has said yes.
- Credentials: `CredentialManagerTests` with `CredentialVault.Session` and a target `Darkraise.Tests/{guid}` (that of a server's password `darkraise-{guid}.example` or `TERMSRV/darkraise-{guid}`), deleted in `finally`, gone at the latest when the user logs off; `RunnerCredentialTests` with `CRED_PERSIST_LOCAL_MACHINE`, under the switch and the runner's conditions together.
  A logon without a store (1312) fails them: where the switch is on, there has to be one. `CredentialVaultTests` stays for what reads memory of its own, and runs everywhere.
- `FakeSerialDevice` with `FakeTimeProvider`; `SerialDevice` over one end of a pipe pair (`PipeHandles`), whose calls are `ISerialCalls`'; `OpenAsync` through `OpenDeviceForTest`, never with the name of a real port. `Open` itself: `no-such-port-{guid:N}` fails with 2, `NUL`
  opens and `GetCommState` fails with 1.
- Pipes in the tests are called `pageant.test {guid}.` and 64 random hex digits, never the real suffix. `PumpedTestWindow` in its collection `AutomationWindows`, with a random title. No test makes a message-only window, and no window of a test answers `WM_COPYDATA`: a
  real Pageant on the runner proves the message.
- `SuffixOf` of `Pageant` and nine zero bytes is `2e9e7389b30cd8240bf15518e9a228d6537dc38d64b2070a189ca2fe5452d492`. That the suffix is the same in another process is proved by finding the real Pageant's pipe on the runner.
- Of core's test helpers `V/` names those of `Darkraise.Remote.Testing` alone and `RemoteSurfaceRules`, for the real `Darkraise.Win32UI.Tests` has no others; the quick program would let more through, so `work_check.py` looks.
- Real time in a test is a limit against a hang and never what is measured; waits of 20 or 50 ms that show that nothing happens give way to a clock of the test where a phase touches them.
- `RemoteMarkingTests`, `RemoteSurfaceTests` (part 11's rules, `RemoteSurfaceRules.cs`, linked) and `RemoteReadmeTests` hold the types, the names and the samples. A test file has no `using Xunit;`, so it builds on `Darkraise.Testing` too.
- `SerialHardwareTests`, `device`, unless `DARKRAISE_SERIAL_PORT` names a port: opens it, refuses a second open, writes and reads back when `DARKRAISE_SERIAL_LOOP` is 1, which says that TX is tied to RX, sends a break, sets both lines, waits up to 2 minutes for the pull-out, and opens again while `IsTransient`, up to 2
  minutes. `PageantHardwareTests` goes: the runner has the real one.
- No fuzz target: RG8 reads core alone, and an agent's answers reach core's agent target. The lengths that this half reads itself (rule 21) have tests.

## Documents

- README of Win32UI: **Serial ports**, **Pageant**, **Secret storage** before *Requirements*, a line under *Highlights*; samples `serial-port`, `pageant`, `pageant-config` (rule 35), `secret-store`. Text that rules 6, 7, 9, 12, 13, 20, 23, 35, 36 and 37 ask for. `RemoteText.Escape(name, 512)` in the
  sample of names, for its default cuts at 256.
- Core's README: **Keeping secrets** (rules 27 to 34; samples `secret-login`, `secret-login-use`, `secret-passphrase`), **On Windows** with links; the layer table's root row names the interface. `IRemoteSecretStore.SetAsync` says that of two calls for one name that are not awaited either may win.
- `src/Darkraise.Win32UI/CLAUDE.md` and `src/Darkraise/Remote/CLAUDE.md` get what the draft put into the root `CLAUDE.md`, each guide under its 20,000 bytes; `docs/guides/projects.md`, `commands.md` and `ci.md` the quick program, the option and the job; `CHANGELOG.md` a line under `[Unreleased]`.
- Gate 19 in `docs/dforge/gates.md`: `Paths`, `Applies` and the last clause also name `src/Darkraise.Win32UI/Platform/Windows/Remote/`, and the clause asks for "no other Remote namespace but the root", for a connector throws the root's exceptions. Every word of today's
  text on SHA-1 and CBC, or of part 9's, stays. `tools/tests/test_remote_gates_acceptance.py` and `test_remote_test_servers_qa_acceptance.py` pin all three texts. The spec's §4.2 says the same.

## Decisions taken

- **Secrets go into the Credential Manager, not into DPAPI files.** It needs no file format, place, lock or parser of ours, the user finds and deletes the entries where Windows shows them, and DPAPI would protect them no better. The price is 2,560 bytes, enough for what the
  callbacks take; a private key stays an encrypted file, whose passphrase goes here.
- **The interface is in core's root:** it is made of `RemoteSecret` alone, and a namespace for one interface would need a row, a place in RG8's rule and an entry in the folder guard.
- **The terminal reads on its own,** as part 7's do, and never passes a caller's buffer to the driver: a loss must show without a reader, and a cancelled driver read may lose bytes. The copies are nothing at serial speed.
- **A break the device refuses is an answer, not a loss:** a session on a healthy port does not end because a key was pressed.
- **The Pageant connector is a stream like every other:** agent forwarding needs no second path.
- Left out, no requirement asks: friendly names of ports, the input lines (CTS, DSR, DCD, RI), new settings on an open port, RTS/CTS together with XON/XOFF, reconnecting to a replugged adapter by itself, adding keys to Pageant, asking whether it runs, a master password, Windows
  Hello, a user name beside a secret, a store in memory or for Linux and macOS, registration, a demo page.
