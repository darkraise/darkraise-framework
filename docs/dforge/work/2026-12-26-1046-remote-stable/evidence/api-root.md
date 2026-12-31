# Public API of today: root files, `Connections`, `Sftp`, `Telnet` (ask 20)

Read in code at `2947c50b7`, all public files of the four folders in full. `R/` = `src/Darkraise/Remote/`, `T/` = `tests/Darkraise.Core.Tests/Remote/`. D*n* = change *n* of list D in the old `api-changes.md`. Nothing was compiled or run.

## 1. Counts

| Folder | Public types | Members | Without XML comment |
|---|---|---|---|
| root | 15 | 72 | 0 |
| `Connections` | 6 | 25 | 0 |
| `Sftp` | 17 | 144 | 0 |
| `Telnet` | 6 | 51 | 0 |

Members: declared `public`/`protected`, enum and interface members; 9 properties that only a positional record makes are not in it (`RemoteProgress` 2, `TerminalExit` 2, `TerminalSize` 4, `SftpTransferProblem.Kind`). Counted by an `awk` over the `.cs` files of each folder: a type is `^public .*(class|record|struct|interface|enum) Name` (each name once), a member `^    (public|protected) ` or a member line of a public enum or interface. The build holds the 0 too: `R/.editorconfig` makes CS1591 an error.

No public array, `List`, `byte[]` (but the overrides of `Stream`), field, nested type or `required` member. No secret shows in a `ToString`: `RemoteSecret`, `ProxyCredentials`, the routes and all options are classes without one. **I would remove nothing.**

## 2. Change, or keep though doubtful

"Now" = a break after part 11. "Can wait" = additive.

| id | Today | Should be | Why | Cost (lines) | Severity |
|---|---|---|---|---|---|
| AR-1 | A replacement in steps that stopped half way is thrown as a plain `RemoteException` (`R/Sftp/SftpClient.cs:236`, `:337`) by `RenameAsync`, `UploadFileAsync` (both), `CopyFileAsync`, and is a `SftpTransferProblem.Failure` | `public sealed class SftpReplaceException : RemoteException { public string Path { get; } public string OldContentPath { get; } public string? NewContentPath { get; } }`, constructor internal. `Path`: the target. `OldContentPath`: the `.old` name; the old content is there, or still or again at `Path`. `NewContentPath`: where the new content was, null once it is at `Path` | The user's file lies under a random name, and a program learns the name only from an English sentence. The documents tell it to test for "a `RemoteException` and of no type below it" (`SftpTransferProblem.cs:9-11`, README:504), so a type that is added later breaks who obeyed. **Now.** The old list refused it (SFTP-3): "properties can be added to `SftpException` later"; but what is thrown is no `SftpException` | src: 2 throws, 2 tests by type (`SftpLog.cs:132`, `SftpTreeReport.cs:30`), 5 comments (`SftpClient.Browsing.cs:314,338`, `.Files.cs:46,348,411`), `SftpTransferProblem.cs`; tests: `T/Sftp/SftpClientRenameTests.cs:258,281,303,326`, `SftpTreeUploadProblemTests.cs:300`; README 2; samples 0 | High |
| AR-2 | `RemoteEndpoint.Host` keeps the brackets of an IPv6 literal: `new("[::1]", 22) != new("::1", 22)`, though both print `[::1]:22` | The constructor takes one pair of brackets off; `Host` never has any. The remarks (`RemoteEndpoint.cs:19-27`) lose "the brackets" | `Uri.Host` gives brackets, a person types none. The README's own sample decides by `refused.Endpoint == host` (README:1171), and a dictionary by endpoint has a host twice. `SshForwardAddress.Tcp` takes them off already. **Now** (value and equality) | src: 1 constructor; four places that strip can go: `SshConnection.cs:444`, `KnownHostsFileName.cs:98`, `HostKeyContext.cs:167`, `SshForwardAddress.cs:78`; tests: none breaks by reading; one new | Medium |
| AR-3 | `TelnetTerminalOptions.ModeChanged { get; set; }` : `Action<TelnetMode>?` | On `TelnetTerminal`: `public event EventHandler<TelnetModeEventArgs>? ModeChanged;` with `public sealed class TelnetModeEventArgs : EventArgs { public TelnetModeEventArgs(TelnetMode mode); public TelnetMode Mode { get; } }`. Its comment, as at `SshReconnectingConnection.StateChanged`: read `Mode` after adding a handler | The options promise that "one object serves any number of connects, also at the same time" (`:11-13`), but the callback does not say which session changed: with two tabs on one profile the wrong tab begins to show what is typed, a password too. Rule S8 asks for an event on an object with a life of its own. **Now.** Cheapest mend if the owner keeps the callback: the sentence "Use one options object for each session when this is set" | src: `TelnetTerminalOptions.cs:149`, `TelnetTerminal.cs` 4 places; tests: 10 in `TelnetTerminalTests.cs`, `TelnetSampleTests.cs:26`; README 900, 913-919; samples 0 | Medium |
| AR-4 | `SftpTreeResult.Files`, `.FilesUnchanged`, `.Directories` : `int` | `FileCount`, `UnchangedFileCount`, `DirectoryCount` | In the same record `ProblemCount` is the number and `Problems` the list, so `Files` reads as a list, and the name is gone for a list of files. **Now** | src: 3 declarations, `SftpTreeReport.cs` 3, 1 `cref`; tests about 23 in 8 files; README 1; samples 0 | Medium |
| AR-5 | `RemoteText.Escape(string text, int maxLength = 256, bool keepLineBreaks = false)` | `int maxLength = int.MaxValue`; the module's own calls go through an internal `Escape` that keeps 256 | A method called Escape cuts, and it cuts the end, where a path has its file name: README:470 shows a problem's path in this way, and deep paths then look alike. The SFTP code passes `path.Length` to get round it (`SftpClient.cs:326`, `SftpLog.cs:165`). The default is compiled into callers. **Now** | src: about 48 calls rely on 256; README 1402-1405; `RemoteTextTests.Caps_without_splitting_a_surrogate_pair`. Smaller mend: the two README samples pass a length | Medium |
| AR-6 | `SftpTransferProblem.ToString()`, `SftpProgress.ToString()`, made by the compiler, print `Path` raw | Override both: `$"{Kind}: {RemoteText.Escape(Path, Path.Length)}"`, and the escaped path with `FileBytes` | `$"{problem}"` in a log line lets a server's file name forge lines or drive the terminal. Nothing says that `ToString` is raw | src 2, tests 2 new | Medium |
| AR-7 | `SftpTransferOptions.Overwrite = true`; `RenameAsync` and `CopyFileAsync` have `overwrite = false` | KEEP, but get the owner's word | Q1 and Q2 of the old list have an answer, **Q3 (this one) has none**, and part 5's `verify.md:12` still says "Open for the owner". Who expects `File.Copy` loses a file without a word, and the default cannot change later | 0, or `SftpTransferOptions.cs:21`, `SftpClient.Files.cs`, `.Trees.cs`, README, tests | Medium |
| AR-8 | `ITerminalChannel` does not say who may implement it | One sentence: "An application may implement it, for a terminal of its own or a test. A member that is added later has a body." | `ConnectionRoute` says so, the interface does not, and the old contract's compatibility rule 41 needs it. | comment only | Low |
| AR-9 | `SftpClient.SetTimesAsync(string path, DateTimeOffset lastAccess, DateTimeOffset lastWrite, …)` | parameters `lastAccessTime`, `lastWriteTime` | Two neighbours of one type want named arguments; the attributes say `LastWriteTime`. **Now** | src 1; nobody names them | Low |
| AR-10 | `RemoteProtocolException.Limit` : `internal string?` | `public string? Limit { get; init; }`, the name of the member of `RemoteLimits` | A directory that is too large gives this type and the client lives on; a dead client gives it too. Only the text tells them apart. Can wait (refused as R5 before) | src 1; tests read it already | Low |

Kept though doubtful:

- `SftpExtensions` (enum): in .NET and in this library `…Extensions` is a class of extension methods. The comments explain it, the protocol says extension; 45 lines in src, 159 in tests.
- `TerminalExit`: also the end of a command without a terminal. It stands in the spec's code (§4.3); 121 lines use it.
- `TcpTerminal` lies in `Darkraise.Remote.Telnet` though it speaks no Telnet: rule S11 says so on purpose. Moving it later breaks every `using`.
- `MaxKeyDerivationRounds` (bcrypt) beside `MaxKeyDerivationIterations` (PBKDF2): only the comments say which.
- `SftpException`, `RemoteHostKeyException`: internal constructors, so an application cannot throw one from a fake in its own tests. An internal one can be opened later.
- `SftpClient` has no interface, so an application's test needs a wrapper of its own. Part 5 left that open for the owner (its plan, D2).
- `DownloadFileAsync(string, Stream, IProgress?, CancellationToken)` takes no options, the upload of a stream does. No option means anything there today. A later overload must have `options` **without** a default, or `DownloadFileAsync(a, b)` becomes ambiguous.
- `ConnectionRequest`: a route of the application's own cannot stop the clock of the connect while it asks a person (`Deadline` is internal; `SshJumpRoute.cs:102` can). D36 says so in words; a member can come later.
- `SftpFileStream.Flush()` throws, that of a tunnel does nothing (`SshChannelStream.cs:72`): here a no-op would hide unsent bytes.

Seen on my own, and in list D already: D29 (`Credentials` does not say which proxy asks), D30 (`RemoteTimeoutException.Phase` says `Resolving` when nobody set it), D32 (`RemoteAuthenticationException` has no public constructor, though `ConnectionRoute.OpenAsync` tells an author to throw it), D43 (`ITerminalChannel`: writes at the same time, the memory, `TimeSpan.Zero`), D45 (`KeepAliveInterval` and `InfiniteTimeSpan`). None of them is in the code yet; I agree with each.

## 3. Fine as they are

- Root: `RemoteException`, `RemoteConnectionException`, `RemotePhase`, `RemoteProgress`, `RemoteSecret`, `RemoteLimits`, `TerminalSize`.
- `Connections`: `ConnectionRoute`, `ConnectionRequest`, `DirectRoute`, `ProxyCredentials`; `Socks5Route` and `HttpConnectRoute` once D29 is in.
- `Sftp`: `SftpClient` but for AR-1 and AR-9, `SftpFileStream`, `SftpEntry`, `SftpAttributes`, `SftpFileType`, `SftpVolume`, `SftpOwnerNames`, `SftpPath`, `SftpProblemKind`, `SftpTransferResult`, `SftpTransferOptions` (AR-7 apart), `SftpError`.
- `Telnet`: `TelnetTerminal`, `TcpTerminal`, `TcpTerminalOptions`, `TelnetCommand`, `TelnetMode`; `TelnetTerminalOptions` but for AR-3.

Enums that a caller switches over (`RemotePhase`, `SftpError`, `SftpProblemKind`, `SftpFileType`) do not say in their comments that they can gain members. `SshAlgorithms` does; the old contract has it only for the README's *Compatibility* (rule 41). One sentence on each is cheap.

## 4. Two ways to say one thing

1. Replace a file: true for a transfer, false for a copy and a rename (AR-7).
2. A change of state is an event at `SshReconnectingConnection`, a callback in the options at Telnet (AR-3).
3. A count is `ProblemCount`, `Files`, and `FilesCompleted` in `SftpProgress` (AR-4; the last may stay).
4. IPv6 brackets: kept in `RemoteEndpoint`, off in `SshForwardAddress` (AR-2).
5. A 32-bit number without a sign is an `int` that can be negative in `TerminalExit.ExitCode` and `DisconnectCode`, a `uint` in `SftpAttributes.UserId`. Documented; `ExitCode` follows `Process.ExitCode`. Keep.
6. A number of bytes is `…Length`, `…Bytes`, `…Memory` or `…Window` in `RemoteLimits`. The comments have the unit. Keep.
7. The way to a host is `Route` in the options, `Via` at a proxy route. Keep.
8. Null of `SftpClient.TryGetVolumeAsync` and `TryGetHomeDirectoryAsync` means "the server cannot say" and "not there"; `Extensions` tells them apart. Keep.

## Not settled by reading

- `IsTransient` of AR-1: after a lost answer to the second rename it is true (`SftpClientRenameTests.cs:259-262` holds that), but the same `RenameAsync` then finds no source if the server had done it. Settled by one row: repeat the call in that test.
- Whether an application shares one `TelnetTerminalOptions` between sessions (AR-3): the owner's terminal application shows it.
- That AR-2 breaks no test: a run of `tools/remote-check.sh`.

## Not read

The internals of `Sftp/Protocol`, `Sftp/Transfers` and the Telnet session, but for the places named here; the Windows half; the draft sample but for its calls into these folders.
