# Part 5 contract: SFTP (R14, R7(a))

Built on `contract-transport.md` (part 3) and `contract-login.md` (part 4) in `docs/dforge/work/2026-12-23-0110-remote-ssh`: what part 3's first section says, the notation included, holds here, and their rules are cited by letter and number
(L3, C14); this part's own are plain numbers. In a signature `ct` stands for `CancellationToken cancellationToken`, in a public member with `= default`; "(documented)" marks what the XML documentation has to tell the caller. The public
surface keeps S1 to S11 of `src/Darkraise/Remote/README.md`. OpenSSH's `sftp-server` was read in its source and run on this host, the other servers named were only read. The probes, the models and the sketch named below are not kept.

## What it takes from parts 3 and 4
- `SshConnection`: `OpenSubsystemAsync(name, sink, ct)`, whose `Stream` only writes, `Endpoint`, `Limits`, `Logger`, `Time` and `Info.ServerIdentification`; `SshSubsystem`. Root: `IRemoteByteSink`, `WireReader`, `RemoteBuffers`, `RemoteText`,
  `RemoteDiagnostics`, `RemoteProtocolException.Exceeds`. In `src` it edits none of their files but `RemoteLimits.cs`. The sink is there for R7(a): on one CPU a byte cost 1.15 ns through it and 1.44 ns through pipe and stream.
- `RemoteLimits` gains, for an SFTP client: `MaxSftpMessageLength` 256 KiB (O), from 34,000 on, the draft's minimum · `MaxSftpRequests` 2,048, not answered yet · `MaxTransferWindow` 32 MiB, asked for or not acknowledged by one transfer ·
  `MaxDirectoryEntries` 1,000,000, in one listing, and held at once by a tree download on all levels · `MaxDirectoryBytes` 256 MiB (O), what the names of those take, two bytes a character and 64 an entry · `MaxDirectoryDepth` 64 (O), of a tree below
  its root. Passing one (`Exceeds`) ends the client or the one call, never the connection (documented); this part logs its warning, since no transport sees it. Constants: a handle has at most 256 bytes (the draft), a listed name 1,024.

## `Darkraise.Remote.Sftp`
`…` is `SftpTransferOptions? options = null, IProgress<SftpProgress>? progress = null`. Untrusted text (documented) is every name and path that a server sent, wherever it comes out: `SftpEntry`, `SftpOwnerNames`, `SftpProgress.Path`,
`SftpTransferProblem.Path`, what `GetRealPathAsync`, `ReadSymbolicLinkAsync` and `TryGetHomeDirectoryAsync` return.
```csharp
public sealed class SftpClient : IAsyncDisposable  // one SFTP session on a channel of its own; every member may be called from any thread, beside others
{   static Task<SftpClient> OpenAsync(SshConnection connection, ct);  SftpExtensions Extensions;  Task Completion;  // the connection stays the caller's; those announced in the version the module knows; rule 8
    IAsyncEnumerable<SftpEntry> EnumerateAsync(string path, ct);  Task<string> GetRealPathAsync(string path, ct);  // one directory, in the server's order, without "." and ".."; absolute, "." is the start directory, and here alone "~", "~/x" and "~user" work
    Task<SftpAttributes> GetAttributesAsync(string path, bool followLinks = true, ct);  Task<SftpAttributes?> TryGetAttributesAsync(string path, bool followLinks = true, ct);  // null: nothing there
    Task<bool> CreateDirectoryAsync(string path, UnixFileMode? permissions = null, ct);  // false: a directory is already there. The server's umask is taken from the bits
    Task<bool> DeleteFileAsync(string path, ct);  Task<bool> DeleteDirectoryAsync(string path, ct);  // a file or link; an empty directory. false: nothing there
    Task RenameAsync(string path, string newPath, bool overwrite = false, ct);  Task CreateHardLinkAsync(string path, string existingPath, ct);  Task CreateSymbolicLinkAsync(string path, string target, ct);  Task<string> ReadSymbolicLinkAsync(string path, ct);
    Task<SftpTransferResult> CopyFileAsync(string path, string newPath, bool overwrite = false, IProgress<SftpProgress>? progress = null, ct);  // on the server where it can
    Task SetPermissionsAsync(string path, UnixFileMode permissions, bool followLinks = true, ct);  Task SetOwnerAsync(string path, uint userId, uint groupId, bool followLinks = true, ct);
    Task SetTimesAsync(string path, DateTimeOffset lastAccess, DateTimeOffset lastWrite, bool followLinks = true, ct);
    Task<SftpVolume?> TryGetVolumeAsync(string path, ct);  Task<string?> TryGetHomeDirectoryAsync(string? userName = null, ct);  // null: the server cannot say, so the next too. No name: the user logged in
    Task<SftpOwnerNames?> TryGetOwnerNamesAsync(IReadOnlyCollection<uint> userIds, IReadOnlyCollection<uint> groupIds, ct);
    Task<SftpFileStream> OpenFileAsync(string path, FileMode mode, FileAccess access, ct);  Task<SftpFileStream?> TryOpenFileAsync(string path, FileAccess access = FileAccess.Read, ct);  // the second: an existing file; null: nothing there
    Task<SftpTransferResult> DownloadFileAsync(string remotePath, string localPath, …, ct);  Task<SftpTransferResult> DownloadFileAsync(string remotePath, Stream destination, IProgress<SftpProgress>? progress = null, ct);
    Task<SftpTransferResult> UploadFileAsync(string localPath, string remotePath, …, ct);  Task<SftpTransferResult> UploadFileAsync(Stream source, string remotePath, …, ct);  // a stream stays the caller's; used from where it stands
    Task<SftpTreeResult> DownloadTreeAsync(string remotePath, string localPath, …, ct);  Task<SftpTreeResult> UploadTreeAsync(string localPath, string remotePath, …, ct); }  // what the first holds goes into the second, made when missing
public sealed class SftpFileStream : Stream  // seekable, asynchronous only, one operation at a time; rules 23 to 27
{   override long Length;  Task<SftpAttributes> GetAttributesAsync(ct);  Task SetLengthAsync(long length, ct);  Task<SftpVolume?> TryGetVolumeAsync(ct);  // Length: as of opening, of the last GetAttributesAsync or of this stream's own writes
    Task<bool> FlushToDiskAsync(ct); }  // every write acknowledged, then fsync; false: the server has no fsync
public sealed class SftpEntry { SftpEntry(string directory, string name, SftpAttributes attributes, string longName = "");  string Name;  string Path;  SftpAttributes Attributes;  string LongName; }  // Path: directory/name, put together when it is read; LongName: the `ls -l` line, cut at 1,024
public enum SftpFileType { Unknown, File, Directory, SymbolicLink, Other }
public sealed record SftpAttributes  // null: the server did not send it, so Type is Unknown without Permissions
{   SftpFileType Type {init};  long? Length {init};  uint? UserId {init};  uint? GroupId {init};  UnixFileMode? Permissions {init};  DateTimeOffset? LastAccessTime {init};  DateTimeOffset? LastWriteTime {init}; }
public sealed record SftpVolume  // Available: to this user
{   long TotalBytes {init};  long FreeBytes {init};  long AvailableBytes {init};  long? TotalFiles {init};  long? AvailableFiles {init};  long MaxNameLength {init};  bool IsReadOnly {init}; }
public sealed record SftpOwnerNames { IReadOnlyDictionary<uint, string> Users {init} = empty;  IReadOnlyDictionary<uint, string> Groups {init} = empty; }  // an id without a name is absent
public static class SftpPath  // '/' on every system. Combine: one '/' between the two, and name never replaces directory, even when it starts with one; an empty directory is "."
{   static string Combine(string directory, string name);  static string GetFileName(string path);  static string? GetDirectoryName(string path); }  // slashes at the end are passed over: "b" for "/a/b/", "" for "/"; "/a" for "/a/b", "/" for "/a", null for "a" and "/"
public sealed class SftpTransferOptions
{   bool Overwrite {set} = true;  bool Resume {set};  // false: an existing target is left alone and reported. Resume: go on with a partial file of an earlier call that is shown to belong; a tree also passes over complete files
    bool InPlace {set};  // uploads: write the target itself, which keeps its owner, hard links and access lists, instead of replacing it
    bool PreserveTimes {set};  bool PreservePermissions {set};  bool FlushToDisk {set};  // the last: before the file takes its name
    bool FollowLinks {set};  int MaxConcurrentFiles {set} = 8; }  // trees: links are passed over and reported unless FollowLinks; 1 to 64 files at once
public sealed record SftpTransferResult { long Length {init};  long ResumedFrom {init};  bool SourceChanged {init};  bool AttributesRefused {init};  bool FlushedToDisk {init}; }  // Length: of the whole file
public sealed record SftpTreeResult  // Files: moved; Directories: walked, the root included; BytesTransferred: of those Files, so without what a failed one had moved, which SftpProgress counts; Problems: the first 1,000
{   int Files {init};  int FilesUnchanged {init};  int Directories {init};  long BytesTransferred {init};  int ProblemCount {init};  IReadOnlyList<SftpTransferProblem> Problems {init} = []; }
public sealed record SftpTransferProblem(string Path, SftpProblemKind Kind) { Exception? Failure {init}; }  // Path: on the side that is read, refused perhaps for its control characters
public enum SftpProblemKind { Failed, Exists, LinkSkipped, LinkLoop, LocalLink, NotRegular, NameRefused, NameCollision, TooDeep, SourceChanged, AttributesRefused }  // with the last two the file is there
public sealed record SftpProgress(string Path) { long FileBytes {init};  long? FileLength {init};  int FilesCompleted {init};  long BytesTransferred {init}; }  // Path: on the side that is read, for a Stream the remote one; FileBytes: what a resume found included; BytesTransferred: moved by this call, no size of the whole
[Flags] public enum SftpExtensions { None = 0, PosixRename = 1, StatVfs = 2, FStatVfs = 4, HardLink = 8, FSync = 16, LSetStat = 32, Limits = 64, ExpandPath = 128, CopyData = 256, HomeDirectory = 512, UsersGroupsById = 1024 }
public enum SftpError { None = 0, EndOfFile = 1, NoSuchFile = 2, PermissionDenied = 3, Failure = 4, BadMessage = 5, NoConnection = 6, ConnectionLost = 7, OperationUnsupported = 8, FileAlreadyExists = 11 }
public sealed class SftpException : RemoteException  // never transient; Reason keeps a code the enum does not name; ServerMessage is escaped, "" where the refusal is the module's own
{   internal SftpException(string message, SftpError reason, string? path, RemoteEndpoint? endpoint, string serverMessage = "");  SftpError Reason;  string? Path;  string ServerMessage; }
```

## Inside: the seams between packages (internal)
```csharp
// Darkraise.Remote.Sftp.Protocol
[Flags] enum SftpOpenFlags : uint { Read = 1, Write = 2, Append = 4, Create = 8, Truncate = 0x10, Exclusive = 0x20 }
enum SftpMessageType : byte { Init = 1, Version, Open, Close, Read, Write, LStat, FStat, SetStat, FSetStat, OpenDir, ReadDir, Remove, MkDir, RmDir, RealPath, Stat, Rename, ReadLink, SymLink, Status = 101, Handle, Data, Name, Attributes, Extended = 200, ExtendedReply }
static class SftpText { static string Decode(ReadOnlySpan<byte> name);  static byte[] Encode(string name, string parameter); }  // rule 9; Encode throws its ArgumentException for that parameter
sealed class SftpMessage  // an outgoing message in a rented buffer (length, type, id, body); each writer returns this; the session owns it from Start on
{   SftpMessage(SftpMessageType type, int room = 256);  SftpMessage UInt32(uint value);  SftpMessage UInt64(ulong value);  SftpMessage Bytes(ReadOnlySpan<byte> value);  SftpMessage Text(string value);  // Bytes, Text, Path: a string with its length
    SftpMessage Path(string path, [CallerArgumentExpression(nameof(path))] string? parameter = null);  SftpMessage Attributes(SftpAttributes? attributes = null);  // ATTRS: the members that are not null, the bits of a known Type among the permissions
    Memory<byte> Reserve(int count);  void Commit(int count);  ReadOnlyMemory<byte> Seal(uint id);  void Release(); }  // Reserve: room for the last string, a WRITE's data read straight behind its header; Commit writes its length. Seal: the whole message, with its length and id
sealed class SftpRefusedNames { int Count;  string? First;  void Add(string name);  void Log(ISimpleLogger? logger, string directory); }  // rule 10
static class SftpAnswers  // static, synchronous readers of every body: the client and the fuzz target call the same ones; each has a last parameter `RemoteEndpoint? endpoint = null`
{   static SftpHello Version(uint version, ReadOnlySpan<byte> body, RemoteLimits limits);  static SftpHello Limits(ReadOnlySpan<byte> body, SftpHello hello, RemoteLimits limits);  static byte[] Handle(ReadOnlySpan<byte> body);  static string Name(ReadOnlySpan<byte> body);
    static SftpAttributes Attributes(ReadOnlySpan<byte> body);  static int Entries(ReadOnlySpan<byte> body, string directory, List<SftpEntry> into, SftpRefusedNames refused);  static SftpVolume Volume(ReadOnlySpan<byte> body);  // Entries: how many arrived, dropped ones included
    static (string[] Users, string[] Groups) Owners(ReadOnlySpan<byte> body, int users, int groups);  static SftpError Code(ReadOnlySpan<byte> status);  static SftpException Refusal(ReadOnlySpan<byte> status, string operation, string? path); }
sealed record SftpHello(SftpExtensions Extensions, int MaxReadLength, int MaxWriteLength, int MaxRequestLength);  // the last: a whole message to the server
interface ISftpLink : IAsyncDisposable { ValueTask WriteAsync(ReadOnlyMemory<byte> data);  Task<TerminalExit> Completion; }  // SshSubsystemLink; in tests a peer or streams. WriteAsync takes overlapping calls and keeps their order; no token, for a write cut short leaves half a message (C16)
sealed record SftpSessionSettings(RemoteEndpoint? Endpoint, string ServerIdentification, RemoteLimits Limits, ISimpleLogger? Logger, TimeProvider Time);
sealed class SftpReply : IDisposable { SftpMessageType Type;  ReadOnlyMemory<byte> Body;  void KeepShare(int bytes); }  // a DATA's Body is the file's bytes alone. Dispose returns the buffer and the share, less what KeepShare took for another request
sealed class SftpCall { Task<SftpReply> Answer;  void Abandon(); }  // Abandon: nobody waits any more; the answer is read past, or disposed when it is there; a handle it brings is closed
sealed class SftpHandle(SftpSession session, string path, byte[] value)  // Path: for messages; Leave: a CLOSE by Post
{   SftpSession Session;  string Path;  ReadOnlyMemory<byte> Value;  Task<SftpAttributes> GetAttributesAsync(ct);  Task SetAttributesAsync(SftpAttributes attributes, ct);  Task CloseAsync(ct);  void Leave(); }
sealed class SftpSession : IRemoteByteSink, IAsyncDisposable
{   static Task<SftpSession> OpenAsync(Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> open, SftpSessionSettings settings, ct);  SftpSession(ISftpLink link, SftpSessionSettings settings, SftpHello hello);  // the second: past its opening, for unit tests and the fuzz target
    SftpHello Hello;  SftpSessionSettings Settings;  TimeSpan RoundTrip;  Task Completion;  // RoundTrip: the smallest seen, from Start to the answer's header, on Settings.Time
    bool TryTakePlace();  ValueTask TakePlaceAsync(ct);  // a place in MaxSftpRequests, given back when the answer has arrived, awaited or not
    SftpCall Start(SftpMessage request, SftpMessageType answer, int maxData = 0, SftpWindow? window = null, int share = 0);  // place and share are taken already, and given back when it throws; a STATUS may come in place of `answer`; on an ended session the call has failed
    Task<SftpReply> CallAsync(SftpMessage request, SftpMessageType answer, ct);  void Post(SftpMessage request);  void Fail(RemoteException cause);  // CallAsync: takes a place, starts, waits; cancelled, it abandons. Post: nobody waits, a refusal is logged at Debug
    Task<T> AskAsync<T>(SftpMessage request, SftpMessageType answer, Func<ReadOnlySpan<byte>, T> read, string operation, string? path, ct);  // CallAsync, the body read, the reply disposed. A STATUS but 0 is thrown as its Refusal; a 0 where more was due, and what `read` throws, end the client
    Task<SftpHandle> OpenHandleAsync(string path, SftpOpenFlags flags, UnixFileMode? permissions, ct); }  // OPEN, and rule 13's LSTAT behind a refused EXCL; null: no bits
sealed class SftpWindow(SftpSession session) { long Size;  bool TryTake(int bytes);  ValueTask TakeAsync(int bytes, ct);  void Give(int bytes); }
// Darkraise.Remote.Sftp.Transfers
sealed class SftpReadPipeline : IAsyncDisposable { SftpReadPipeline(SftpWindow window, SftpHandle handle, long offset, long? end, int pieceLength, bool rampUp);  ValueTask<SftpReply?> ReadAsync(ct); }  // the file's next bytes, in order; null at its end. Disposing abandons what was asked for
sealed class SftpWritePipeline
{   SftpWritePipeline(SftpWindow window, SftpHandle handle, long offset, long maxUnacknowledged = long.MaxValue);  SftpMessage Rent(out Memory<byte> data);  ValueTask WriteAsync(SftpMessage message, int length, ct);  // a second WRITE only while both fit maxUnacknowledged
    ValueTask CompleteAsync(ct);  long Acknowledged; }  // every byte below it
static class SftpPartialName { static string For(string targetName, params ReadOnlySpan<string> fingerprint);  static string Random(string targetName, string extension = "part"); }  // rules 15, 30 and 34
static class SftpLocalNames { static string? Refusal(string name, bool windows);  static bool TryResolve(string directory, string name, [NotNullWhen(true)] out string? path); }  // rule 37; Refusal: why not, else null
sealed class SftpProgressMeter(IProgress<SftpProgress>? progress, TimeProvider time) { SftpFileMeter Begin(string path, long? length, long resumedFrom); }  sealed class SftpFileMeter { void Add(long bytes);  void End(bool completed); }
sealed record SftpTransferContext(SftpClient Client, SftpTransferOptions Options, SftpWindow Window, SftpProgressMeter Meter);  // of one call, a whole tree included; Options is its own checked copy
static class SftpDownload { static Task<SftpTransferResult?> RunAsync(SftpTransferContext context, string remotePath, SftpAttributes? listed, string localPath, ct); }  // listed: what a tree's listing said, in place of the STAT. Null: the target is there and Overwrite is false
static class SftpUpload { static Task<SftpTransferResult?> RunAsync(SftpTransferContext context, string localPath, string remotePath, bool isNew, ct); }  // isNew: nothing can be there yet
// SftpFileStream: static Task<SftpFileStream> OpenAsync(SftpSession session, string path, FileMode mode, FileAccess access, ct), rule 23.  SftpTransferOptions: static SftpTransferOptions Checked(SftpTransferOptions? options, bool isUpload, bool isStream), rule 28
// SftpClient: static Task<SftpClient> OpenAsync(Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> open, SftpSessionSettings settings, ct);  SftpSession Session;  Task MoveAsync(string path, string newPath, bool overwrite, ct), rule 15 for renames, uploads and copies
```

## The protocol: draft-ietf-secsh-filexfer-02 and OpenSSH's PROTOCOL, section 4
A message is `uint32 length, byte type, uint32 id, body`; the length counts from the type. INIT and VERSION carry a version where the id stands. A string is `uint32 length, bytes`. A STATUS may answer every request, and always one without an arrow.
| | |
|---|---|
| files | 3 OPEN path, pflags, ATTRS → HANDLE · 4 CLOSE handle · 5 READ handle, uint64 offset, uint32 length → DATA · 6 WRITE handle, uint64 offset, string data |
| attributes | 7 LSTAT path, 8 FSTAT handle, 17 STAT path → ATTRS · 9 SETSTAT path, ATTRS · 10 FSETSTAT handle, ATTRS |
| directories | 11 OPENDIR path → HANDLE · 12 READDIR handle → NAME · 14 MKDIR path, ATTRS · 15 RMDIR path · 13 REMOVE path · 18 RENAME old, new |
| paths, links | 16 REALPATH path → NAME of one · 19 READLINK path → NAME of one · 20 SYMLINK **target, link** (OpenSSH's order, which ProFTPD, Go's `pkg/sftp`, Apache MINA and paramiko copied), but the draft's **link, target** for a server whose identification holds `AsyncSSH`, `libssh` or `ssh2js`, which read that order from every client that does not call itself OpenSSH |
| the rest | 1 INIT version → 2 VERSION version, {name, value}… · 200 EXTENDED string name, … → 201 EXTENDED_REPLY or as below |
| answers | 101 STATUS uint32 code, string message, string language · 102 HANDLE string · 103 DATA string · 104 NAME uint32 count, {name, long name, ATTRS}… · 105 ATTRS |
| pflags | the values of `SftpOpenFlags`; TRUNC and EXCL only with CREAT |
| ATTRS | uint32 flags, then in this order: 1 uint64 size · 2 uint32 uid, uint32 gid · 4 uint32 permissions · 8 uint32 atime, uint32 mtime · 0x80000000 uint32 count, {type, data}… |
| file type | permissions `& 0170000`: 0040000 directory, 0100000 file, 0120000 link, others Other; not sent: Unknown |

Extensions, version "1" and the two statvfs "2": `limits@openssh.com` → uint64 packet, read, write, handles · `posix-rename@openssh.com` old, new · `hardlink@openssh.com` existing, new · `fsync@openssh.com` handle · `lsetstat@openssh.com` path, ATTRS
· `statvfs@openssh.com` path, `fstatvfs@openssh.com` handle → uint64 bsize, frsize, blocks, bfree, bavail, files, ffree, favail, fsid, flag (1: read-only), namemax; blocks, bfree and bavail count units of frsize, or of bsize where a server sends 0
for it · `expand-path@openssh.com` path, `home-directory` user → NAME of one · `copy-data` handle, uint64 offset, uint64 length (0: to the end), handle, uint64 offset · `users-groups-by-id@openssh.com` string of uint32 uids, string of uint32 gids →
string of strings, string of strings, an empty one for an unknown id.

What OpenSSH means: **1** a READ that starts at the end, a `copy-data` that reaches behind it (what there was is copied; 0 when the end falls into the last 64 KiB asked for), READDIR after the last name · **2** also a path through a file, RMDIR of a
file, a loop of links, a *handle* that was opened the other way, and CLOSE, `fsync` or `copy-data` on a closed one (READ, WRITE, FSTAT and READDIR on a closed one get **4**) · **3** also a request the administrator denied · **4** everything else: the
target exists, a directory is not empty or is no file, disk full, too many handles · **5** READLINK of no link, a name too long, an offset above 2^63 · **8** an unknown extension. Its server is one thread: it answers in order, stops reading requests
while 1.75 MiB of answers wait, and does nothing else during a `copy-data`, an `fsync` or the open of a FIFO. A READ brings at most 261,120 bytes, a READDIR 100 names.

## Rules
### The session
1. **Opening.** `OpenAsync` opens the subsystem `sftp`, sends INIT 3 without extensions, expects VERSION 3 and asks for the limits where they are announced. Another version is a `RemoteProtocolException` that names it, and so are bytes that are no
   message, with up to 64 of them, escaped, and the usual cause (a login script that prints). An end before VERSION is a `RemoteConnectionException`, not transient, with the exit status when `Completion` has it within a second on `Time` (127: no
   server program). A refused subsystem leaves as part 4's `SshChannelException`, which this namespace may not name. A failed or cancelled opening closes the channel.
2. **Extensions, limits.** An extension counts only in the version above. A refused request for the limits, and a 0 in its answer, mean the default: 32 KiB a READ and a WRITE, 34,000 a message. READ and WRITE are kept between 512 and
   `MaxSftpMessageLength` − 1,024 (261,120 by default), a message between 34,000 and `MaxSftpMessageLength`, and a WRITE is cut to fit one with a handle of 256 bytes.
3. **Malformed answers.** These are: a length below 5 or above `MaxSftpMessageLength`, found before anything is rented; an answer to no open request; a type neither expected nor STATUS; code 0 where something had to come; a handle over 256 bytes;
   more DATA than asked for; a NAME count above the bytes left / 12; a count of attribute pairs above the bytes left / 8; a body that ends early (a STATUS may end after its code). Each ends *the client*, whether `OnData` or a caller reads it: its
   channel closes, open and later calls throw that `RemoteProtocolException`, `Completion` faults; the SSH connection and its other channels go on. Bytes after the last field are ignored, as in OpenSSH.
4. **Receiving.** `OnData` copies a byte once: a DATA's into a buffer rented when its header has come, another body's into one of its length, an abandoned answer's nowhere. It completes calls without running their continuations (T15). What is thrown
   inside it ends the client, if need be inside a `RemoteProtocolException`, and never leaves it, for that would end the connection (part 3's S2).
5. **Sending.** Ids count up modulo 2^32 and skip those still open. Messages leave whole, in the order of the calls, through one writer; small ones that wait together (up to 4 KiB each) go in one write of at most 32 KiB. The writer hands the link the
   next write while the last one still waits there, two at a time, and awaits them in turn, because the channel then goes from one to the next without a scheduler hop (C3). A buffer goes back when its own write has ended. The link is never called
   under the session's lock, since a peer may answer on the same stack.
6. **Cancelling.** A cancelled wait for a place or a window leaves no trace. A started request is always sent and may be carried out (documented): its caller gets the `OperationCanceledException` at once, its late answer is read past, a late handle
   is closed. It keeps its place until the answer has come, so calls against a silent server stay bounded. `Post` neither waits nor drops: its message goes out at once and takes a place even when none is free, so a REMOVE stays behind its CLOSE.
7. **Deadlines.** None of its own, since `fsync` and `copy-data` may take minutes: a dead link ends by the keep-alive (T9), a slow server by the caller's token.
8. **Ending.** `DisposeAsync` closes the channel and waits for nobody; open and later calls throw `ObjectDisposedException`, and `Completion` completes. Any other end is thrown by them and faults `Completion`: the connection's cause; when
   the server ended the session, a transient `RemoteConnectionException`; when this side disposed the connection, what C10 makes of a null cause, which is not transient. `OnData` and `OnEnd` may run before `open` has returned the link,
   because the receive loop goes on while that task's continuation waits for a thread: the failure is kept, and `OpenAsync` disposes the link it then gets and throws that failure. The message being put together and its buffer belong to the
   receive loop: a dispose lets go of them and returns nothing to the pool, since an `OnData` may still be copying and one more call may start behind it (C14): `OnData` and `OnEnd` look at the session's own disposed mark first and do
   nothing then. The exceptions of `Completion` and of every answer that a failing session ends are observed (T15), for nobody may be awaiting a piece read ahead. Tests: `OnEnd` before the link, a dispose in the middle of a DATA, a disposed
   connection.
### Names, numbers, refusals
9. **Names.** A name is bytes, read and written as UTF-8. A byte that is not valid UTF-8 becomes a lone surrogate, U+DC80 to U+DCFF, and that byte on the way back, so every listed name can be opened, renamed and deleted. Any other unpaired surrogate
   stands for no byte. A path or link target that holds one or NUL, is empty, or makes a message longer than the server's packet (NUL and length end OpenSSH's server) is an `ArgumentException` before anything is sent, never a U+FFFD.
10. **Listed names.** A listed name that is empty, longer than 1,024 bytes or holds `/` or NUL is dropped, `.` and `..` too; every other one is delivered as it is. A listing that dropped any but `.` and `..` logs one warning when it ends, with their
    number and the first of them; so does a tree for the names rule 37 refused.
11. **Numbers.** A length above 2^63 − 1 is null; a volume's product saturates, and its file counts are null when the total is 0 or 2^64 − 1; unknown flag bits are ignored. A length from the server makes no buffer, window or local file larger.
12. **Attributes.** One SETSTAT carries one group of attributes: OpenSSH applies several and reports only the last failure. Permissions are the low 12 bits. Times are whole seconds, brought into 1970 to 2106-02-07.
13. **Refusals.** A refusal is an `SftpException`: `The server refused to open "/etc/shadow": permission denied.`, and what the server said when that is not its standard text; one of the module's own has `Failure` where no other code is
    named. The Try forms take code 2 as their ordinary no (10 of later drafts, "no such path", becomes `NoSuchFile` where a code is read), only from the request that names the path. So do the two deletes, but RMDIR only when an LSTAT says 2
    as well: OpenSSH answers 2 for a regular file too, and then the call throws (`Failure`; the message says that it is no directory). After code 4 or 11 (Apache MINA sends 11 in version 3) to a request that makes a name (OPEN with EXCL,
    SYMLINK, `hardlink`, RENAME without `overwrite`) an LSTAT asks what is there, because a link that leads nowhere is in the way too; after any refusal of a MKDIR a STAT does, as in `sftp`. `Reason` is then `FileAlreadyExists`, and
    `CreateDirectoryAsync` returns false for a directory.
14. **Missing extensions.** Without the extension the Try forms give null, `FlushToDiskAsync` and `FlushedToDisk` false, a hard link and `followLinks: false` in a setter throw `OperationUnsupported` unasked, `overwrite` goes by rule 15 and
    `CopyFileAsync` through the client. One announced but answered 8 counts as missing for that call. `~`, and a home asked for without a name, is REALPATH of `.`, `~/x` that of `./x`, as in OpenSSH. `~user` goes to `expand-path`, and only without it
    to `home-directory` and REALPATH, because OpenSSH 9.1 to 9.7 answers that one with the caller's own directory whatever the name; without both it is `OperationUnsupported`. `TryGetHomeDirectoryAsync` makes that null, and an unknown user (2, from
    `home-directory` 4).
15. **Taking a name.** With `overwrite` a file takes its new name by `posix-rename`. Without that extension it tries RENAME, and after a refusal with code 4 or 11, and no other, asks LSTAT for the new name: a directory there, or nothing, leaves the
    refusal as it is; anything else is moved aside by RENAME to `<name>.<16 hex digits>.old`, the file takes its place by RENAME, and the old one is removed. When the second RENAME is refused the first is undone and the refusal thrown, unless it was
    2 and an LSTAT finds the source again: then both names are one file (`a` and `./a`, `a` and `A` on a disk without case), and the call is done, as with `rename(2)`. A plain delete would cost the target there, and when the source is missing.
    Once the old file has been moved the caller's token no longer counts, and a failure is a `RemoteException` that names the files that are left, the cause inside (documented: not atomic). Without `overwrite` an LSTAT goes before the RENAME:
    anything under the new name is `FileAlreadyExists`. OpenSSH refuses an existing target without a race; other servers in use replace it (SFTPGo; Go's `pkg/sftp` up to 1.13.10), so for them the LSTAT is all the protection there is (documented, and
    that a change of case alone wants `overwrite`). Tests: a peer whose RENAME replaces; one without `posix-rename` in each of these cases, and a session that ends between any two steps: one of the two contents is always there, under a name the
    exception gives.
16. **Listing.** `EnumerateAsync` keeps two READDIR open, takes their answers in the order of the requests, whichever comes first, and ends at code 1 or at an empty NAME. The token is looked at for every message and entry; leaving the loop, a failure
    and a cancellation close the handle. Passing `MaxDirectoryEntries`, dropped ones counted, ends the enumeration alone. Owner names are asked for in lots of 1,000 ids; an answer with more or fewer names is malformed.
17. **Copying.** `CopyFileAsync` is an upload of a file that the server has already: target, partial name, bits, checks, rename and result go by rules 29 to 33. FSTAT gives the source's length, and `copy-data` copies slices of 32 MiB up to it, one at
    a time, the last one exact, so that the server answers in between and progress and cancellation work. No slice starts at or behind the end, because servers answer that differently: OpenSSH 1, ProFTPD and AsyncSSH 0 each time, for ever. Code 1
    before that length is the end of a source that shrank (rule 33), not a sign that nothing was copied: OpenSSH gives it for nearly every slice that reaches behind the end. A source without a length, or of length 0, is one `copy-data` of length 0,
    which goes to the end. Through the client a copy takes two windows, one each way, for what was read would hold the room its WRITEs need. Test: a peer that answers 0 behind the end.
### Moving bytes
18. **Transfer windows.** A transfer, a whole tree and a file stream each have their own `SftpWindow`: bytes asked for and not consumed, or sent and not acknowledged. Not one for the client: a reader the application has paused would starve everybody.
    It starts at 2 MiB (64 requests of 32 KiB, or 8 of 255 KiB) and doubles up to `MaxTransferWindow` when a whole window came back within twice `RoundTrip` while somebody was short of room. A waiter is served before any `TryTake`; one request always
    fits when nothing is taken. Simulated with C6 it fills 1 Gbit/s at 200 ms, and stays at 2 MiB on 10 Mbit/s, where a listing beside it waits for just that much.
19. **Reading ahead.** The read pipeline asks for pieces at consecutive offsets up to the expected end, the last one exact, and once behind it to see the end, then one at a time while the file goes on. Without an expected end (null or 0), and with
    `rampUp`, it never asks ahead for more than was read in sequence so far, one piece at least.
20. **Order.** Answers may come in any order and are handed on in file order. After a short one the rest is asked for first, and later pieces shrink to what came (512 at least). A DATA of 0 bytes is asked for once more, then a
    `RemoteProtocolException` (`sftp` looped here until 10.4). Code 1 is the end.
21. **Memory, and who waits.** An answer with bytes of a file keeps its share of the window until it is disposed, after they were written: a slow disk slows the server, never the receive loop. The STATUS for a WRITE gives its share back as
    it arrives, but for its own length, since nothing of the file is under way any more: a source that stands still would hold up the other files of a tree with acknowledgements that nobody reads. A pipeline has at most `MaxTransferWindow`
    unacknowledged, which bounds how many it keeps. A READ that is answered with a STATUS keeps its share until its reader comes to it: a file that ends long before its length would be asked for without end otherwise. An abandoned call's
    share comes back when its answer has been read past, or at once when that had come. A loop that holds answers never waits for room: what is read ahead is started with `TryTake` and `TryTakePlace` alone, the rest of a short answer goes
    out under the share it already has (`KeepShare`), and `TakeAsync` is for a first piece, when nothing is asked for; else files on one window hold each other's room for good (a model showed it). A transfer never rents more than its window
    and two messages a file; 256 MiB through the peer allocate less than 16 MiB (`RunsAlone`). Test: answers of at most 64 KiB and of random lengths, with one file, two and eight.
22. **Writing behind.** A WRITE is one buffer: header, then the data read from the disk behind it; the next is read while the last is sent. The first refusal stops the pipeline and is thrown after the open answers have come.
### File streams
23. **Opening.** `FileMode`: Open adds no flag, CreateNew CREAT|EXCL, Create CREAT|TRUNC, OpenOrCreate CREAT, Append CREAT|APPEND, Truncate as Open, then FSETSTAT size 0; `FileAccess` gives READ and WRITE. Pairs of the two that `FileStream` refuses
    are an `ArgumentException`. An FSTAT gives `Length` (0 where it has none; Append is then `OperationUnsupported`) and refuses a directory. No STAT goes first, so a FIFO holds up the whole client until somebody writes to it (documented).
24. **Appending.** Append is for writing only: each WRITE carries the offset of the end as this stream knows it, the FSTAT's length and what it has written since, because servers in use ignore the flag and write at the offset (Go's `pkg/sftp`), while
    OpenSSH ignores the offset and would never show the mistake. `Position` starts at the end, and a seek before it is an `IOException`, as in `FileStream`. Two appenders at once are safe only where the server honours the flag (documented).
25. **Reading.** Reads ask in pieces of 32 KiB with `rampUp`; one `ReadAsync` gives at most what the next answer holds. A seek elsewhere abandons what was asked for. The end is not remembered: a read there asks again, as for a growing file.
26. **Writing.** Writes gather to 32 KiB and go out behind the caller, with Append one at a time (`maxUnacknowledged` 1). Every asynchronous member but the next write waits for them first, and so does a write behind a seek, which itself only notes
    the position. The other way round a write and `SetLengthAsync` first abandon what was read ahead: it holds the shares of the stream's one window, which only reads give back, so a write after 2 MiB read in sequence would wait for ever, and behind
    a shortened end it would still be handed out. A failed write is thrown by the next call and every later one; `Position` says how much of a cancelled one was taken. `DisposeAsync` waits for the CLOSE too and throws its failure; `Dispose` sends the
    rest, waits for nothing and logs a failure as a warning. Test: read 4 MiB, write 32 KiB, shorten the file, read on.
27. **Other members.** `Read`, `Write`, `Flush`, `SetLength` and `CopyTo` throw `NotSupportedException` with the asynchronous member's name, as C15 has it. A call beside another one is an `InvalidOperationException`. Failures are those of L3.
### Files
28. **Local work, progress.** The local name is the caller's: no name a server sends decides where a single file goes, as it could in `sftp` until 10.4. Local file work runs on the thread pool, never on the caller's thread or the receive loop, by
    `RandomAccess` on handles opened `Asynchronous`; its failures leave as the BCL's `IOException` and `UnauthorizedAccessException`. Progress comes from there, at most every 100 ms and at each file's end, one call at a time; what `Report` throws is
    caught by `SftpProgressMeter` and ends nothing, as for a connect's progress; an upload counts acknowledged bytes. `InPlace` for a download or with `Resume`; `Resume`, `PreserveTimes` or `PreservePermissions` with a `Stream`; a
    `MaxConcurrentFiles` out of its range: each is an `ArgumentException` in F1's form.
29. **Before the first byte.** A download asks STAT and refuses what is no regular file: OpenSSH opens a directory without a complaint, and a FIFO would block it for good. An upload asks for its target by LSTAT; only for a link does
    REALPATH follow, and then a STAT of what it gave, because a server may refuse REALPATH for a name that is not there yet. A type the server does not send counts as a file. With `Overwrite` false an existing target ends the call here:
    `FileAlreadyExists`, with the local path for a local one, `Exists` in a tree. On Windows a local target that is read-only ends it too (`UnauthorizedAccessException`), because no rename replaces it. A target that is a directory, or
    written as one (`dir/`), ends it too, on either side and with a message that says so, in a tree as `Failed`: the rename would refuse it only after the last byte. So does a remote one that is neither file nor link, unless `InPlace`: a
    file would replace a device. An LSTAT refused with another code than 2 (a drop box) counts as nothing there; without `Overwrite` it is thrown.
30. **Partial files.** Bytes go to `<name>.<16 hex digits>.part` beside the target (`<name>` cut so that the whole name passes where the target's own does, and nowhere else: to 255 bytes of UTF-8 when the target's has no more, else to 255
    units of UTF-16, one-byte characters first, when it has no more of those, else not at all; a target whose name is too long is then refused by the OPEN and not by the rename behind the last byte), in file order, so that a partial file is
    always a prefix; it is a new file (`CreateNew`, EXCL) unless rule 34 finds one. Then come attributes, flush, close and a rename over the target (`File.Move` with the value of `Overwrite`; rule 15 on the server). A cancelled or failed
    call deletes it, as far as the link still allows, or keeps it with `Resume`. When only the rename fails (on Windows, a target in use) it is kept and the message names it. When the server refuses a new file in that directory, or the
    rename with code 3 or 8 (a drop box that allows neither renames nor deletes), the message names `InPlace`. A download replaces a link at the target; an upload follows it.
31. **Permission bits.** A partial file is never open to more people than the finished one will be, and always to its owner, or nobody could go on with it: OPEN, and for a new local file on Unix `FileStreamOptions.UnixCreateMode` (`File.OpenHandle`
    takes none), carry the finished file's bits and `0600`. The finished file's bits are those of the file it replaces, remote or local, as if that had been written in place; with `PreservePermissions` the source's; when nothing is replaced (a link
    that a download replaces has no bits) the source's as far as the umask granted them, which an FSTAT behind the OPEN shows. Where none of these is known (an upload from Windows under a new name) OPEN carries none. Some servers ignore the bits of
    an OPEN (Go's `pkg/sftp` up to 1.13.6): unless everybody may read the finished file, that FSTAT is awaited before the first WRITE, and what it shows beyond the bits asked for is taken away first. Bits that differ after the last byte are set then,
    before the rename. On Windows a downloaded file has the access list its folder gives it, also when it replaces one with a list of its own (documented). Only `0777` ever travels. A refused time or mode sets `AttributesRefused`; the bytes stand.
    Tests: the partial of a 0600 target while it is written; a 0444 source cut off and resumed, both ways.
32. **The end of an upload.** An upload reads its source to the end it finds and awaits the answers to all its WRITEs, then sends together its FSETSTATs, `fsync`, CLOSE and a STAT of the path it wrote. It does not trust the draft's promise that
    requests to one file run in order: Go's `pkg/sftp`, and SFTPGo on it, run WRITEs beside everything else but CLOSE, so that an FSTAT behind them can be too short and a late WRITE can undo the time just set, and some stores know a file's length
    only once it is closed. A STAT that is refused or has no length is passed over, since the WRITEs were acknowledged. Only when every WRITE, `fsync` and CLOSE succeeded and the STAT gave no other length than what was sent does it rename; another is
    an `SftpException` of `Failure` that names both. `InPlace` opens the target with CREAT|TRUNC, without `Overwrite` with CREAT|EXCL, leaves an old one its bits, and ends before the rename; a failure leaves it cut short (documented).
33. **A source that changes.** Its length and time are taken once it is open (FSTAT, or the local handle) and again behind the last byte. A download that ends before the first length while neither length nor time has changed is an `SftpException` of
    `EndOfFile`. When one of them changed `SourceChanged` is true, for an upload and a copy too: a growing log arrives up to the end it had, not as a copy of one moment. `PreserveTimes` sets the times of the start, so rule 36 takes it again.
34. **Resume.** With `Resume` the 16 digits start a SHA-256 over the endpoint, both paths (the local one made absolute), the source's length and its time, so another version of the file never meets this name; without a time, or with 0, they
    are random, and nothing is resumed or kept. The transfer goes on at P (`ResumedFrom`): the partial's length for a download; for an upload 4 MiB less, and such an upload keeps at most 4 MiB unacknowledged, so all below P was
    acknowledged: a server that writes out of order may have left a hole of zeros above it. It goes on only when the partial is a regular file (LSTAT; locally one whose `LinkTarget` is null), for the name stands in the directory for all to
    see and an OPEN without EXCL follows a link planted under it; when it is no longer than its source; when it can be opened again, read, and written at P; and when the 256 KiB before P are the same on both sides. Any other is deleted and
    the transfer starts again at 0; else every later call would fail on it. But a local one that is in use (`FileShare.None` makes that an `IOException`, missing rights are an `UnauthorizedAccessException`) is left alone and the call
    throws: on Unix the other transfer would go on without its name, and then move the new file, half written, over the target. Not seen (documented): a rewrite within one second with equal size and equal bytes there; one through a memory
    mapping, whose time Windows may leave; a partial planted by somebody else who may write to the directory; and a crash or power cut of the machine that holds the partial, after which it may have its length without all its bytes, because
    an acknowledged WRITE is not yet on the disk. Its test: the peer executes writes in any order and dies at random, several times a file (a model of this was run: none of 20,000 uploads was damaged, 14,551 when resumed at the partial's
    end).
### Trees
35. **Directories.** The target is exactly the caller's path. Directories are made as they are met, with the source's bits less the umask and writable for their owner meanwhile (`0700` added), and entered when they exist. An LSTAT sent with the MKDIR
    shows what the server gave: anything beyond the bits asked for (Go's `pkg/sftp` up to 1.13.10 ignores them) is taken away before a file goes in, as in `CreateDirectoryAsync`. After everything in them a directory made here gets its own bits, those
    of the source that the umask left, and with `PreservePermissions` or `PreserveTimes` every one gets the source's (by `lsetstat` where it exists, as `sftp`). One that was there keeps its bits and times otherwise: an upload of a folder of 0755 must
    not open a private one of 0700. An existing *local link* where a directory is needed is not entered: `LocalLink`.
36. **Walking.** A remote directory is listed whole and its handle closed before its files start; the walk keeps an entry's name, the attributes it uses and whether the local folder had the name, and all it holds counts against `MaxDirectoryEntries` and `MaxDirectoryBytes`. The listing's
    attributes save the STAT; an entry of unknown type is asked for (LSTAT). In a directory made by this call an upload asks for no target. A local folder is read with its hidden and system files, which `EnumerationOptions` leaves out by default. A
    directory deeper than `MaxDirectoryDepth` is `TooDeep`, and so is a link to one inside eight others that were followed. With `Resume` a file whose target has the same length and, to the second, the same time is passed over (`FilesUnchanged`), which wants `PreserveTimes`.
37. **Local names**, by the system the module runs on. Refused everywhere: `.`, `..`, `/`, control characters (C0, DEL, C1), lone surrogates. On Windows also `< > : " \ | ? *`, a dot or space at the end, and a name whose part before the first dot,
    spaces at its end left out, is CON, PRN, AUX, NUL, CONIN$, CONOUT$ or COM or LPT with 0 to 9, ¹, ² or ³, in any case. There `Path.Combine(dir, "C:x")` leaves `dir`: so, last, the full path must be the directory's, a separator and the name. A name
    equal to an earlier one of its directory is a `NameCollision`, ignoring case on Windows and macOS and the Unicode form on macOS. What the disk alone knows (a short name of Windows, a disk without
    case on Linux) shows by itself: a download reads what a local folder holds when it enters it, and when something is at a name that was not among those, before the file starts or when it takes its name, that is a `NameCollision` too and
    nothing is replaced; so is a listed name that is the short one of a file that was there. Files that take such a name look and rename under one lock, on Windows by a rename that refuses to replace. A local folder that
    does not let itself be listed (`UnauthorizedAccessException`: a drop box) has no name that is known to be there: new files arrive, and what is there stays and is a `NameCollision`. Windows says of a file there
    that may not be looked at that it does not exist, and a rename would replace it. A name with U+FFFE, which .NET does not normalize, is compared as it is. Such entries are reported, never renamed. In an upload a name that cannot be sent (rule 9) is a `NameRefused`.
38. **Links, sources.** With `FollowLinks` a link counts as what it names (STAT); a directory whose real path is one of those it lies in is a `LinkLoop`. No server is believed there: a link whose REALPATH is
    only the path of its directory and its own name is `Failed`, for the server does not resolve it; a directory at or below a link whose listing (names, types, lengths, times) is that of one above it is a `LinkLoop` before any of its files start;
    and eight links inside one another are the most. Where a server says no types READLINK tells a link to a directory: a refusal with 5 (OpenSSH) or 4 (the draft's code
    for what has none of its own) says that it is no link, so that `a/a` with equal listings arrives; after any other, 8 and 3 above all, it may be one and counts as one here. Every directory behind what is or may be a link is asked for its
    real path, also without `FollowLinks`. Not caught but by `MaxDirectoryDepth`: a server that sends no types, resolves no path and says 4 because it reads no links at all. What is neither file, directory nor link is `NotRegular`. A local link is what has a
    `LinkTarget`, not every reparse point: a file that OneDrive keeps is one too. A local source, of a single upload as well, is opened shared (`FileShare.ReadWrite | FileShare.Delete`), because the program that writes a log has it open, and its
    length is the handle's, never the one in a directory listing: NTFS lists a file that is being written with the length of its last close, often 0. On Unix alone, where opening a FIFO would block for good and .NET cannot tell one beforehand, a file
    whose own length is 0 is uploaded without being opened, so files of `/proc` and `/sys` arrive empty and want the `Stream` overload (documented). Test (Windows): a tree with a file still being written.
39. **Problems.** A refusal (`SftpException`) or a local failure (`UnauthorizedAccessException`, or an `IOException` that is no `RemoteException`, which derives from it since L3) of one entry is a problem and the walk goes on; anything else, a lost
    connection first of all, or a failure of the root, stops the running files and is thrown. Test: the connection ends in the middle of a tree of 100 files, and the call throws its cause.

## The doubles: `tests/Darkraise.Remote.Testing` (internal)
```csharp
[Flags] enum SftpServerHabits { None = 0, WritesInParallel = 1, IgnoresAppend = 2, RenameReplaces = 4, CopyDataNeverEnds = 8, CodesAboveEight = 16, ShortAnswers = 32, DraftSymlinkOrder = 64, AnswersOvertake = 128, NoPermissions = 256, IgnoresPermissions = 512 }
sealed class SftpServerPeerOptions  // each member {init}; what is not set makes OpenSSH's server, its codes included; modes are written in octal
{   SftpExtensions Extensions = all;  SftpServerHabits Habits;  UnixFileMode Umask = 0022;  bool OwnLoop;  bool KeepsNothing;  TimeProvider Time = System;  // OwnLoop: answers come from a loop of its own, else on the stack of WriteAsync; KeepsNothing: a WRITE is compared with AddPattern's bytes and not kept
    Func<SftpPeerRequest, SftpPeerAnswer?>? Script; }  // sees each request first; null: the peer does what was asked
sealed class SftpPeerRequest { SftpMessageType Type;  uint Id;  string? Path;  long Offset;  int Length;  ReadOnlyMemory<byte> Body;  byte[] Serve(); }  // Serve carries it out and returns the peer's own answer
sealed record SftpPeerAnswer(params IReadOnlyList<ReadOnlyMemory<byte>> Bytes) { Task? After {init}; }  // sent in place of the peer's own, whole messages or not; none: it stays silent. After: not before that task is done, while later answers overtake it
sealed class SftpPeerFiles  // what outlives a session: files, directories and links in memory, with bits and times; a session starts in /home/user
{   void AddFile(string path, ReadOnlySpan<byte> content, UnixFileMode permissions = 0644, DateTimeOffset? time = null);  void AddPattern(string path, long length);  void AddDirectory(string path, UnixFileMode permissions = 0755);  void AddLink(string path, string target);
    byte[] Read(string path);  SftpAttributes? Find(string path);  IReadOnlyList<string> Paths; }  // AddPattern: bytes computed from their offset. Find does not follow links
sealed class SftpServerPeer : ISftpLink  // one session. Open is what SftpSession.OpenAsync takes; ConnectAsync opens a client over it
{   static Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> Open(SftpPeerFiles files, SftpServerPeerOptions? options = null, Action<SftpServerPeer>? opened = null);
    static Task<(SftpClient Client, SftpServerPeer Peer)> ConnectAsync(SftpPeerFiles files, SftpServerPeerOptions? options = null, SftpSessionSettings? settings = null);  static Task ServeAsync(PeerSession session, SftpPeerFiles files);  // the last: as the `sftp` subsystem of an SshServerPeer
    IReadOnlyList<SftpPeerRequest> Requests;  int OpenHandles;  long MostInFlight;  void Send(ReadOnlySpan<byte> bytes);  void End(RemoteException? cause); }  // MostInFlight: the most bytes asked for or sent and not answered; End: as the channel's end reaches the sink
sealed class SftpStreamLink(IRemoteByteSink sink, Stream toServer, Stream fromServer, Task<TerminalExit> completion) : ISftpLink;  // pumps a process's or a command's streams; queues its writes
```
The habits are those of servers in use, which no other test meets, for the CI servers and the process tests all run OpenSSH's `sftp-server`: requests other than CLOSE overtake open WRITEs, which run in any order; the APPEND flag is ignored; RENAME
replaces; 0 to every `copy-data` behind the end; 11 for what exists; at most 64 KiB a READ; SYMLINK reads link, target (`ConnectAsync` then says `AsyncSSH`); answers overtake one another; no permissions in ATTRS; those of OPEN and MKDIR are ignored.
Its buffers are pooled, since rule 21 counts for the whole process.

## Logging, tests, tools
- Debug: the session's opening (extensions, lengths) and end; each transfer's end (paths, bytes, `ResumedFrom`, time) and why a partial was not used. Warning: rule 10's, a passed limit, a failure after `Dispose`. Trace: type, id and length of each
  message. Paths and server text through `RemoteText`; a file's bytes at no level.
- One theory, over the peer: browsing, an append, an upload with times, a resumed one, a copy, both renames and a tree each way, under each habit and without any extension.
- `SftpServerProcessTests`, every push, both hosts: its steps over the real `sftp-server`, so that peer and server are held to one behaviour, where one is installed (`/usr/lib/openssh`, `/usr/libexec`, Git's `usr/lib/ssh`, which keeps no links and
  bits; else skipped), in a temporary directory with relative paths, as it is and with `-P` and the eleven extensions' short names (`sftp-server -Q requests`), which makes it an old server. Server-less tests of this part: under 6 s a host.
- Hostile server, one theory: the names of rule 37 in a tree of two levels, one name as link, directory and file, a listing without end, one of long names that meets `MaxDirectoryBytes` first, counts and lengths of 2^32 − 1, sizes of 2^64 − 1,
  handles of 257 and 100,000 bytes, answers twice, to closed ids and in reverse. After each, nothing exists outside the target folder.
- Behaviour tests on the three servers: the announced extensions (8.9 lacks `copy-data`, `home-directory` and `users-groups-by-id`); browsing, links, both renames, attributes, root's home directory (Dropbear's image gets the server of 9.2, whose
  `home-directory` is wrong); 64 MiB each way with each AEAD cipher the server has; a transfer cut by disposing the connection and resumed over a new one; a tree of 200 files with odd names each way; two clients on one connection.
- Fuzz target `remote-sftp-replies`, over a small `ISftpLink` of its own: byte 0 is the cut (0: whole), byte 1 picks VERSION or a session past its opening with one started request of each answer kind and two abandoned ones; the rest goes into
  `OnData`. Every completed answer is read by its `SftpAnswers` reader, every name put through `SftpLocalNames` under both rule sets; a path outside its directory is an `InvalidOperationException`. Nothing is awaited, only `Answer.IsCompleted` read.
- `tools/remote`: the last stage of Dropbear's Dockerfile installs Debian's `openssh-sftp-server` and links `/usr/libexec/sftp-server`, where Dropbear looks, to `/usr/lib/openssh/sftp-server`. OpenSSH's images serve `sftp` already. No id, offer or
  pin changes. R7(a): the four rows `remote.sftp-*` of part 11's contract (its package A3), over `DownloadFileAsync` and `UploadFileAsync` with their defaults, bar 1.1111 in time.
- README, after the terminal section, samples as bodies of tests against `SshServerPeer`: *SFTP* with `### Browsing` (`sftp-browse`) and `### Transfers` (`sftp-download`: resume, times, progress), rules 9, 15, 30, 33, 34 and 37 in words, and that a
  browser beside a transfer takes a second client, because the server answers in order. Edited: Status, Bounded input (the limits; a breach in SFTP ends the client, not the connection), Buffers and throughput (rules 18 and 21), Failure model,
  Lifetimes, diagnostics. `CLAUDE.md`: the module's entry, the test projects.

## Work packages
`R/`, `T/`, `D/` and `Z/` as in part 4; `P/` is `R/Sftp/Protocol/`, `M/` `R/Sftp/Transfers/`. "Needs" names whose signatures a package calls; the text above is enough to write against.
| Package | Owns | Needs |
|---|---|---|
| 1 wire | `P/{SftpMessageType,SftpOpenFlags,SftpMessage,SftpHello,SftpAnswers,SftpText,SftpRefusedNames}.cs`; `R/Sftp/{SftpAttributes,SftpFileType,SftpEntry,SftpVolume,SftpOwnerNames,SftpExtensions,SftpError,SftpException,SftpPath}.cs`; `R/RemoteLimits.cs` and `T/RemoteLimitsTests.cs` (edits); `T/Sftp/{SftpMessage,SftpAnswers,SftpText,SftpPath}Tests.cs` | parts 3, 4 |
| 2 session | `P/{ISftpLink,SshSubsystemLink,SftpSessionSettings,SftpSession*,SftpReply,SftpCall,SftpHandle,SftpWindow,SftpLog}.cs`; `T/Sftp/{SftpSession*,SftpWindow}Tests.cs` | 1, 3 |
| 3 peer | `D/{SftpServerPeer*,SftpServerHabits,SftpPeer*,SftpStreamLink}.cs`; `T/Peers/SftpServerPeerTests.cs` | 1, 2; 4 for `ConnectAsync` |
| 4 client | `R/Sftp/{SftpClient,SftpClient.Browsing}.cs`, `M/SftpPartialName.cs`; `T/Sftp/SftpClient{,Browsing,Refusal,Rename,Extension}Tests.cs` | 1 to 3 |
| 5 streams | `M/{SftpReadPipeline,SftpWritePipeline}.cs`, `R/Sftp/SftpFileStream.cs`; `T/Sftp/{SftpReadPipeline,SftpWritePipeline,SftpFileStream}Tests.cs` | 1 to 3 |
| 6 files | `R/Sftp/SftpClient.Files.cs` (with `OpenFileAsync` and `TryOpenFileAsync`), `M/{SftpTransferContext,SftpDownload,SftpUpload,SftpCopy,SftpProgressMeter,SftpFileMeter}.cs`, `R/Sftp/{SftpTransferOptions,SftpTransferResult,SftpProgress}.cs`; `T/Sftp/{SftpDownload,SftpUpload,SftpCopy,SftpResume,SftpProgress,SftpAllocation}Tests.cs` | 1 to 5 |
| 7 trees | `R/Sftp/SftpClient.Trees.cs`, `M/{SftpTree*,SftpLocalNames}.cs`, `R/Sftp/{SftpTreeResult,SftpTransferProblem,SftpProblemKind}.cs`; `T/Sftp/{SftpLocalNames,SftpTree*,SftpHostileServer,SftpHabits}Tests.cs`, `T/Sftp/SftpSteps.cs` (what the last shares with 8) | 1 to 6; names and walk start at once |
| 8 servers | `T/Sftp/SftpServerProcessTests.cs`, `T/Behaviour/Sftp*Tests.cs`, `tools/remote/images/dropbear/Dockerfile` | 3, 4, 6, 7 |
| 9 wiring | `Z/RemoteSftpTarget.cs`, the store `remote-sftp-replies` and the fuzz lists of part 4's package 14; `Remote/Sftp` in the three folder lists unless part 4 entered it; `RemoteSurfaceRules.cs` (below) with a fixture; the two counts in `T/remote-test-servers.acceptance.cs` and the floors of the server tests (`portable-tests.yml`, `test_workflows.py`, `test_remote_test_servers_qa_acceptance.py`); README, its samples in `T/RemoteReadmeTests.cs`, `CLAUDE.md` | 1 to 8 |
| part 11's A3 | the four benchmark rows | 6 |

The fuzz target, its register entry and the folder entries are in the commit that holds the first file under `Sftp`; the edit of the surface rules is in the one that adds `SftpFileStream`.

## Decisions taken
- **The remote file system is a shape, not an interface** (roadmap, Open). The one other candidate, Win32UI's file dialogs, calls `System.IO` synchronously on the UI thread with Windows path rules (`FileBrowserView`, `FileBrowserLogic`,
  `FileBrowserCommands`): a provider under it rewrites 2,500 lines and their tests, and no requirement asks for that. `SftpClient`'s browsing members take and return plain data that a test can construct and name no SSH type, so an interface over them
  can come later without changing a caller; it could not be taken back.
- Streams ramp up by what was read and not by the round trip: in the sketch that way read 16 MiB/s and this one 156, because one server's latency is not even.
- A breach in SFTP ends the client and not the connection, as in Bitvise's client since 9.69: a listing must not take the shells down.
- Resume trusts length and time, as `rsync`'s quick check, and a compared tail; `sftp` compares lengths alone, and SFTP 3 has no checksum.
- No call falls back from a partial file to writing in place by itself: it would trade the old content for a half one without a word.
- For part 11's surface rules, whose test exists since parts 3 and 4: `SftpFileStream` is the first public `Stream`, and its overrides break S2 (no default on the token), S4 (`byte[]`), S6 (`Position`) and S9 (both dispose interfaces). The rules pass
  over members that override one of the BCL's, and S9 over subclasses of `Stream`.
- Left out, no requirement asks: other protocol versions, `check-file`, text mode, access lists, a server program started by path, recursive delete, missing parents, patterns, mirroring that deletes, renaming names Windows cannot hold, recreating
  links, rate limits, preallocation, one file over several channels, synchronous members.

## For the owner
- **R14's "remote file-system abstraction" is `SftpClient` itself, without an interface.** The other choice is `ISftpFileSystem` with its browsing members now; an application could then fake the server in its own tests.
- **An upload replaces an existing remote file by a new one**, with the old permission bits but the uploading user as its owner. The other choice is to write in place, as `sftp` does, and to lose the old content when the connection breaks.
- **On Windows a tree download leaves out the files whose names it cannot hold** (`a:b`, `CON`, `x.`) and reports them. The other choice is a built-in rule that renames them.
