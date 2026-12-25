# Part 4 contract: private keys, agent, login, channels, the public SSH face

Built on `part3.md` (same folder): what its first section says, the notation included, holds here, its rules are cited by letter and number, and it has every member of `RemoteLimits`.

## `Darkraise.Remote.Ssh.Keys`: private keys
```csharp
public sealed class SshPrivateKey : IDisposable  // one lock covers Sign and Dispose
{   static SshPrivateKey Parse(ReadOnlySpan<byte> file, RemoteSecret? passphrase = null, RemoteLimits? limits = null);  SshPublicKey PublicKey;  string Comment;  // the file's, untrusted; "" without one
    static Task<SshPrivateKey> LoadAsync(string path, Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase = null, RemoteLimits? limits = null, CancellationToken cancellationToken = default);
    internal static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits);  // what the file shows in the clear, as the OpenSSH format does encrypted or not; else null
    internal byte[] Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data); }  // the wire blob
public sealed record SshPassphraseRequest(string Path, int Attempt);  // Attempt is 1 for the first question
internal static class OpenSshKeyFile  // in Ssh/Keys/Parsers; PemKeyFile beside it has the same four members, and so will part 8's PuTTY reader
{   static bool Matches(ReadOnlySpan<byte> file);  static bool IsEncrypted(ReadOnlySpan<byte> file);  static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits);
    static SshPrivateKey Read(ReadOnlySpan<byte> file, RemoteSecret? passphrase, RemoteLimits limits, CancellationToken cancellationToken); }
internal static class RsaExponents { static void Derive(ReadOnlySpan<byte> d, ReadOnlySpan<byte> p, ReadOnlySpan<byte> q, Span<byte> dp, Span<byte> dq); }  // d mod (p - 1) and d mod (q - 1), for part 8 too
```
P1. Formats, by PEM label. `OPENSSH PRIVATE KEY`: cipher `none`, or kdf `bcrypt` with aes128, aes192 or aes256 in `-ctr` or `-cbc`, `aes128-gcm@openssh.com`, `aes256-gcm@openssh.com` or `chacha20-poly1305@openssh.com`. PKCS#8 `PRIVATE KEY`
    (Ed25519: RFC 8410) and `ENCRYPTED PRIVATE KEY`, PKCS#1 `RSA PRIVATE KEY`, SEC 1 `EC PRIVATE KEY`; the last two also with `Proc-Type: 4,ENCRYPTED` and `DEK-Info: AES-128-CBC,` (192, 256) and the IV in hex. That form's key is D1 ‖ D2 ‖ …, Dn
    = MD5(Dn-1 ‖ passphrase ‖ the IV's first 8 bytes); it is read because every key `ssh-keygen` made with a passphrase before 2018 has it, in `Parsers/TraditionalPemKey` alone, the one entry of RG6's allow list. Key types: Ed25519, ECDSA P-256,
    P-384, P-521, RSA of 1,024 to 16,384 bits. Any other label, type or cipher (3DES, DSA) is `Unsupported`, named in the message; a file without a PEM block is `Malformed`.
P2. The OpenSSH file: `openssh-key-v1` and a zero byte, string cipher, string kdf, string options (string salt, uint32 rounds), uint32 number of keys, string public blob, string section. The section: uint32 check, uint32 check, string type,
    fields, string comment, then the bytes 1, 2, 3, … to the cipher's block (8 for `none` and ChaCha20). Fields: Ed25519 string public key, string seed ‖ public key; ECDSA string curve, string point, mpint d; RSA mpint n, e, d, q^-1 mod p, p, q.
    bcrypt gives key, then IV. With an AEAD cipher the 16-byte tag follows the section, outside its length, and ends the file: AES-GCM with a 12-byte IV and no associated data; ChaCha20-Poly1305 with 64 bytes of key and no IV, as packet 0
    without a length field, its tag over the ciphertext alone.
P3. `ENCRYPTED PRIVATE KEY` is opened by the module's own reader (`System.Formats.Asn1`), not by `ImportEncryptedPkcs8PrivateKey`, which runs any iteration count and takes MD5 with DES. It accepts PBES2 with PBKDF2 (HMAC with SHA-1, SHA-256,
    SHA-384 or SHA-512) and AES-128, AES-192 or AES-256 in CBC; PBES1, DES, 3DES, RC2 and scrypt are `Unsupported`, each named.
P4. A file over `MaxKeyFileLength` is `TooLarge`. Before it derives: at least one round and a salt that is not empty, else `Malformed`; at most `MaxKeyDerivationRounds` or `MaxKeyDerivationIterations`, else `TooLarge`. `LoadAsync` derives on the
    thread pool and stops with its token.
P5. The file never becomes a `string`: PEM is found with `PemEncoding.TryFindUtf8` and decoded from bytes. Every buffer that held the file, its decoded form, the derived key, the decrypted section or a private field of `RSAParameters` or
    `ECParameters` is pinned, belongs to the module and is cleared in `finally`, also when parsing fails; `Dispose` clears the private half. An OpenSSH RSA key has no dp and dq, which `RSA.ImportParameters` demands: `RsaExponents` divides on
    spans that are cleared, not with `BigInteger`, whose arrays cannot be.
P6. The check integers and the padding are verified, and the halves must belong together, else `Malformed`: every copy of the public half in the file is the same, an Ed25519 one is the one derived from the seed, and an ECDSA or RSA key signs and
    verifies once as it loads. An OpenSSH file with a key count other than one is `Unsupported`.
P7. In an encrypted file unequal check integers, a tag that does not hold and, in the PEM forms, a decrypted key that does not parse are `WrongPassphrase`. `LoadAsync` asks only for an encrypted file, again after a wrong passphrase, three times
    in all (OpenSSH's NumberOfPasswordPrompts), then throws that. An encrypted file without a passphrase, a callback that returns null included, is `PassphraseRequired`. The file system's own exceptions pass unchanged.

## `Darkraise.Remote.Ssh.Agent`
```csharp
public abstract class SshAgentConnector  // how an agent is reached; Pageant (part 10) is another one
{   protected SshAgentConnector();  abstract Task<Stream> ConnectAsync(CancellationToken cancellationToken = default);
    static SshAgentConnector Default;  // SSH_AUTH_SOCK, read at each connect; not set: on Windows the pipe openssh-ssh-agent, elsewhere no agent
    static SshAgentConnector UnixSocket(string path);  static SshAgentConnector NamedPipe(string name); }  // the name, or the whole \\.\pipe\ path
public sealed class SshAgentIdentity { internal SshAgentIdentity(SshPublicKey key, string comment);  SshPublicKey Key;  string Comment; }  // Comment: untrusted text
public sealed class SshAgentClient : IAsyncDisposable
{   static Task<SshAgentClient> ConnectAsync(SshAgentConnector? connector = null, RemoteLimits? limits = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SshAgentIdentity>> GetIdentitiesAsync(CancellationToken cancellationToken = default);
    internal Task<byte[]> SignAsync(SshAgentIdentity identity, SshSignatureAlgorithm algorithm, ReadOnlyMemory<byte> data, CancellationToken cancellationToken); }  // the signature blob
public enum SshAgentError { Unavailable, Refused, Malformed }
public sealed class SshAgentException : RemoteException { internal SshAgentException(string message, SshAgentError reason, Exception? innerException = null);  SshAgentError Reason; }  // transient only for Unavailable
```
G1. Messages (RFC 9987): uint32 length (1 to `MaxAgentMessageLength`, both ways), a type byte, fields. 11 is answered by 12: uint32 count (at most `MaxAgentIdentities`), then so often string key blob, string comment. 13 string key blob as the
    agent listed it, string data, uint32 flags (4 for `RsaSha512`, 2 for `RsaSha256`, else 0) is answered by 14: string signature. 5 is a refusal (`Refused`). Any other answer, one that breaks a limit, and a signature that names another
    algorithm than the one asked for are `Malformed`. A key the module cannot use is listed (`IsSupported` false); one whose blob `FromBlob` refuses is left out.
G2. A request and its answer are one turn, because the protocol has no request numbers. A turn cancelled while it waits for its place changes nothing. One cancelled or failed after its first byte was written closes the stream, because the answer
    on its way would be read as the next request's, and every later call throws an `SshAgentException`.
G3. Whatever a connector or, later, its stream throws, except an `OperationCanceledException`, becomes `Unavailable` with it inside, so a connector outside core needs no exception of ours.
G4. On Windows an `SSH_AUTH_SOCK` that starts with `\\.\pipe\` or `//./pipe/` names a pipe, any other value a Unix socket. A pipe is opened with a limit of 250 ms (`ConnectAsync(250, token)`), because without one a pipe that does not exist is
    waited for without end, which is every Windows host whose `ssh-agent` service is off; and with `TokenImpersonationLevel.Identification`, as Win32-OpenSSH opens it, because .NET's shorter constructors let whoever made the pipe act as the
    user. `CurrentUserOnly` is not used: the service runs as SYSTEM. Test (Windows): a pipe server of the test sees the client's token at identification level.

## `Darkraise.Remote.Ssh.Authentication`
```csharp
public abstract class SshAuthenticationMethod { private protected SshAuthenticationMethod();  abstract string Name; }  // "password", "publickey" (keys and agent), "keyboard-interactive"
public sealed record SshPasswordRequest(RemoteEndpoint Endpoint, string UserName, int Attempt);  // Attempt is 1 for the first question, in each of these requests
public sealed class SshPasswordAuthentication : SshAuthenticationMethod  // a given password is offered once a walk; MaxAttempts: how often a callback is asked in one login (NumberOfPasswordPrompts)
{   SshPasswordAuthentication(RemoteSecret password);  SshPasswordAuthentication(Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>> password);  int MaxAttempts {init} = 3;
    Func<SshPasswordChangeRequest, CancellationToken, ValueTask<RemoteSecret?>>? ChangePassword {init}; }  // the new password; the module sends the one just used as the old
public sealed class SshPasswordChangeRequest  // classes, not records, where a member is the server's text: a record's ToString would print it
{   SshPasswordChangeRequest(RemoteEndpoint endpoint, string userName, int attempt, string prompt);  RemoteEndpoint Endpoint;  string UserName;  int Attempt;  string Prompt; }  // Prompt: untrusted text
public sealed class SshPublicKeyAuthentication : SshAuthenticationMethod  // the second reads each file when its turn comes
{   SshPublicKeyAuthentication(params IReadOnlyList<SshPrivateKey> keys);
    SshPublicKeyAuthentication(IReadOnlyList<string> keyFiles, Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase = null); }
public sealed class SshAgentAuthentication : SshAuthenticationMethod { SshAgentAuthentication(SshAgentConnector? connector = null);  IReadOnlyList<SshPublicKey>? OnlyKeys {init}; }  // null: every key the agent lists
public sealed class SshKeyboardInteractiveAuthentication : SshAuthenticationMethod  // MaxAttempts: how often the method is started in one login, which is what Attempt counts
{   SshKeyboardInteractiveAuthentication(Func<SshInteractiveRequest, CancellationToken, ValueTask<IReadOnlyList<RemoteSecret>?>> answer);  int MaxAttempts {init} = 3; }
public sealed class SshInteractiveRequest  // Name, Instruction and Prompts: untrusted text
{   SshInteractiveRequest(RemoteEndpoint endpoint, string userName, int attempt, string name, string instruction, IReadOnlyList<SshInteractivePrompt> prompts);
    RemoteEndpoint Endpoint;  string UserName;  int Attempt;  string Name;  string Instruction;  IReadOnlyList<SshInteractivePrompt> Prompts; }
public sealed class SshInteractivePrompt { SshInteractivePrompt(string text, bool echo);  string Text;  bool Echo; }
public enum SshAuthenticationOutcome { NotTried, Refused, PartiallyAccepted, Accepted }
public sealed record SshAuthenticationAttempt(string Method, string? KeyFingerprint, SshAuthenticationOutcome Outcome) { string? WhyNotTried {init}; }  // a sentence that a user can read, null for an attempt that the server has judged
public sealed class SshAuthenticationException : RemoteAuthenticationException  // AcceptedMethods: the server's latest list
{   internal SshAuthenticationException(string message, IReadOnlyList<SshAuthenticationAttempt> attempts, IReadOnlyList<string> acceptedMethods, RemoteEndpoint endpoint, Exception? innerException = null);
    IReadOnlyList<SshAuthenticationAttempt> Attempts;  IReadOnlyList<string> AcceptedMethods; }
internal sealed class SshAuthenticationOptions { required string UserName {init};  required IReadOnlyList<SshAuthenticationMethod> Methods {init};  required TimeSpan RoundTripTimeout {init};  Action<string>? Banner {init}; }  // the link has the rest
internal sealed class SshAuthenticator : ISshPacketHandler  // returns the name of the method that succeeded; `next` is attached inside the OnPacket of USERAUTH_SUCCESS, so no packet falls between the two
{   static Task<SshAuthenticationResult> AuthenticateAsync(ISshPacketLink link, SshAuthenticationOptions options, ISshPacketHandler next, CancellationToken cancellationToken); }  // internal sealed record SshAuthenticationResult(string Method, IReadOnlyList<SshAuthenticationAttempt> Attempts)
```
Messages (RFC 4252, 4256): 5 and 6 with `ssh-userauth` · 50 `UserAuthRequest` string user, string `ssh-connection`, string method, then for `none` nothing; `publickey`: boolean FALSE, string algorithm, string blob, or TRUE, the same two and
string signature; `password`: FALSE, string password, or TRUE, string old, string new; `keyboard-interactive`: string "", string "" · 51 `UserAuthFailure` name-list, boolean partial success · 52 `UserAuthSuccess` · 53 `UserAuthBanner` string
text, string language · 60 `UserAuthReply60`: after a query PK_OK string algorithm, string blob; after a password PASSWD_CHANGEREQ string prompt, string language; in keyboard-interactive INFO_REQUEST string name, string instruction, string
language, uint32 count, then so often string prompt, boolean echo · 61 `UserAuthInfoResponse` uint32 count, then so often string answer. A key signs string session id and the request up to its signature.
A1. The walk. It asks for `ssh-userauth`, tries `none` once to learn the accepted methods, then goes through the configured methods in order and tries each one that the server's latest list names (an empty list means any). A plain refusal goes
    on with the method's next key, or asks its callback again with `Attempt` one higher until that returns null or `MaxAttempts` is reached, and then with the next method; a run of
    keyboard-interactive that is refused before it has asked anything is not started again. A partial success starts the walk again at the first configured method
    with the new list: what the server has refused may be offered once more, what it has accepted in this login is not offered again, and `MaxAttempts` counts for the whole login. A key the server refused under one method is not offered again by
    the next in the same walk, because it counts every refusal; one an agent would not sign with still is. When nothing is left the login fails with an `SshAuthenticationException`.
A2. `Attempts` holds in order what the server judged (a key, a password, a run of keyboard-interactive) and what was `NotTried`; the `none` probe is no attempt. A configured method no list named is one `NotTried` at the end.
    `WhyNotTried` is what the log says of it (which key file did not open and the type of its exception, that no agent answered, that the server names no such method), and the exception's message ends with the first three.
    The attempts of a login that succeeded stand in `SshConnectionInfo.AuthenticationAttempts`, in the same order; the last of them is the accepted one, and with `none` there is none.
A3. Public keys: the query without a signature first, then the signed request, with an algorithm of `Algorithms.UserKeys`. An Ed25519 or ECDSA key has one algorithm and is offered with it whatever `server-sig-algs` says. An RSA key is offered
    with the strongest allowed algorithm among those `server-sig-algs` lists; when the server sent no such list, or one that holds neither RSA name (OpenSSH 7.4), each allowed one in turn. A key without an allowed algorithm, or an RSA key below
    `MinimumRsaKeySize`, is `NotTried`. A PK_OK must carry the blob of the key asked about, else the connection ends with a `RemoteProtocolException` and nothing is signed; its algorithm name is not compared: some servers send the key type.
A4. The walk goes over offers (key blob, algorithm, signer), not keys. A key file is read when its turn comes. Its public half (`ReadPublicHalf`, else `<path>.pub`) is offered first, and the passphrase is asked for only when the server has
    answered PK_OK; a file without one is loaded before it is offered. `NotTried` are a missing or unreadable file, one that holds no key or, once loaded, another than was offered, and one whose passphrase is not given or wrong.
A5. An agent never ends a login. Where there is none, or one that does not answer in time, hangs up, answers nonsense or holds no usable key, `SshAgentAuthentication` is one attempt `NotTried`; a key it refuses to sign with (the user said no),
    or for which it signs with another algorithm than asked, is `NotTried` too. The walk goes on with the next key or method. Connecting and listing are bounded by the round trip's deadline; a signature is not, because the agent may be asking
    its user: it ends with the answer, the connect's token or the link. `SshAgentException` reaches an application only from `SshAgentClient` used directly.
    A login offers only keys of the first list the agent gave it: one that turns up in a later walk is passed over, else an agent and a server that work together keep the login going for ever.
A6. Every answer belongs to the one request that waits for it. 51, 52 and 60 with nothing outstanding, 60 after `none` or after a signed request, a second SERVICE_ACCEPT and any number from 80 up before 52 (RFC 4252 6) end the connection with a
    `RemoteProtocolException`; for any other number `OnPacket` returns false. The method that succeeded is that of the answered request, `none` when the server let the first probe in; the documentation of `SshConnectionInfo.AuthenticationMethod`
    says that no method proves that the server checked the user: `none` asked for nothing, and a server can accept a key without a signature or keyboard-interactive without a question. A password prompt in its shell is always the server's own.
A7. The receive loop and the walk meet in one place that holds one message: `OnPacket` copies an answer there, which it takes only while a request waits for one, and wakes the walk. Banners (untrusted) queue apart, each counted against
    `MaxBannerLength` with its whole payload, for empty ones are not free either. A banner wakes the walk too, which calls `Banner` as soon as no other callback is running, and before the prompt that follows it.
A8. Password change (RFC 4252 8): on PASSWD_CHANGEREQ `ChangePassword` is asked; null, or no callback, makes the attempt `NotTried` with `The password has expired, and no new one was given.` (`The password has expired, and the server took no new one.` when the limit of new passwords is used up): the server has
    neither accepted nor refused it, so nobody is asked for the password again and the walk goes on with the next method. The answer is the password request with TRUE, the password just sent as the old one, and the new
    one. Another PASSWD_CHANGEREQ (the new one was not good enough) asks again, `MaxAttempts` times in all. 51 with partial success means changed and more to come, without it not changed.
A9. Keyboard-interactive. A request without prompts is answered with zero responses by the method itself (sshd sends one at the end of every successful PAM conversation); the callback is asked for it only when `Name` or `Instruction` is not
    empty, so that they can be shown, and what it returns then is disposed and ignored. A list whose length is not that of the prompts is an `InvalidOperationException` out of the connect, and nothing is sent; null gives the method up. More
    prompts in a request than `MaxAuthenticationPrompts`, or more requests in a run than `MaxAuthenticationRequests`, is that limit passed.
A10. `Endpoint` and `UserName` of a request come from the options, never from the server. The documentation tells the application to show them beside the server's text, as OpenSSH does (`(user@host) prompt`), because behind a jump host two
     servers ask through the same code; and that a callback with a stored password returns null when `Attempt` is above 1, because the server counts every refusal.
A11. Each server round trip has `RoundTripTimeout` on the link's `Time`, else a `RemoteTimeoutException` of phase `Authentication`; time in a callback does not count, and a banner does not restart the clock. When the server closes or the caller
     cancels while a prompt is open, the walk ends at once. A `RemoteConnectionException` that ends the link during the login comes out inside an `SshAuthenticationException` with the attempts so far when the server had refused one, when the link ended
     in place of the answer to a password or to typed answers, or when the cause is not transient (too many failures); else it comes out as it is, with phase `Authentication`, for a link that is lost while a person types is no refused login. After a refusal
     a round trip that takes too long, or any other transient end of the link, is an `SshAuthenticationException` too, for the next connect would send the refused password again; without a refusal it comes out as it is, as every other cause does. The empty answer to a request without prompts is no typed answer. When the link has closed, the login waits at
     most 5 s for the application to have shown the last banners.
A12. Two messages are read leniently, because servers in use send them so: bytes after the language of a banner are ignored (Huawei), and a SERVICE_ACCEPT without a name is accepted.
A13. Ownership. What an application passes in stays its own: the `RemoteSecret` of `SshPasswordAuthentication`, the keys of `SshPublicKeyAuthentication`, the passphrase of `Parse`, a connector. What a callback returns is the module's, which
     disposes it as soon as it is used or not needed, on every path. Once `ConnectAsync` has returned or thrown, no key, secret or method of the options is touched again (a rekey needs none), so `using` around the connect is right. One options
     object, method, `RemoteSecret` or `SshPrivateKey` serves many connects at once: a method keeps no state of one. Disposing a key or a secret a connect needs ends it with an `ObjectDisposedException`, never a signature from a cleared key.
A14. Password, password change and INFO_RESPONSE messages are built in buffers that are cleared. No secret is logged.

## `Darkraise.Remote.Ssh.Channels`
```csharp
public enum SshChannelOpenFailure { AdministrativelyProhibited = 1, ConnectFailed = 2, UnknownChannelType = 3, ResourceShortage = 4 }
public sealed class SshChannelException : RemoteException  // a refused open or request, or a channel that has closed; the server's text escaped. Transient for ConnectFailed and ResourceShortage. A code outside 1 to 4: null, and in the message
{   internal SshChannelException(string message, SshChannelOpenFailure? reason, RemoteEndpoint? endpoint, Exception? innerException = null);  SshChannelOpenFailure? Reason; }
internal enum SshErrorOutput { Separate, Merge, Discard }  // where extended data of type 1 goes, C13
internal sealed class SshChannelMultiplexer(ISshPacketLink link) : ISshPacketHandler  // Count: the channels C7 counts
{   Task<SshChannel> OpenAsync(string type, ReadOnlyMemory<byte> extra, SshErrorOutput errorOutput, IRemoteByteSink? sink, CancellationToken cancellationToken);  int Count;  // extra: what stands behind the maximum packet; sink: C14; a second overload takes `string? what` behind the type, the name used in the message of a refusal
    Task<ReadOnlyMemory<byte>?> RequestAsync(string name, ReadOnlyMemory<byte> extra, CancellationToken cancellationToken); }  // a global request with a reply; what the server added to it, null when refused
internal sealed class SshChannel : IAsyncDisposable
{   ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);  ValueTask<int> ReadErrorAsync(Memory<byte> buffer, CancellationToken cancellationToken);  // 0 at the end, after all that was received; the second only with Separate
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);  ValueTask SendEofAsync(CancellationToken cancellationToken);  // done when every byte, or the EOF, is in a packet
    Task<bool> RequestAsync(string type, ReadOnlyMemory<byte> extra, CancellationToken cancellationToken);  ValueTask NotifyAsync(string type, ReadOnlyMemory<byte> extra, CancellationToken cancellationToken);  // with a reply; without
    Task<TerminalExit> Completion; }
internal enum SshStreamKind { Input, Output, Error, Tunnel }  internal sealed class SshChannelStream(SshChannel channel, SshStreamKind kind) : Stream;  // C15
```
Messages (RFC 4254), the id always the recipient's but in 90: 80 `GlobalRequest` string name, boolean want reply, … · 81 `RequestSuccess` … · 82 `RequestFailure` · 90 `ChannelOpen` string type, uint32 sender's id, uint32 window, uint32 maximum
packet, … · 91 `ChannelOpenConfirmation` uint32 id, then as 90 behind the type · 92 `ChannelOpenFailure` uint32 id, uint32 reason, string text, string language · 93 `ChannelWindowAdjust` uint32 id, uint32 bytes · 94 `ChannelData` uint32 id,
string data · 95 `ChannelExtendedData` uint32 id, uint32 type, string data · 96 `ChannelEof`, 97 `ChannelClose` uint32 id · 98 `ChannelRequest` uint32 id, string type, boolean want reply, … · 99 `ChannelSuccess`, 100 `ChannelFailure` uint32 id.
C1. `OnPacket` never blocks. Data goes into the channel's receive buffer, written for this and not a `Pipe`, whose reader allocates whenever it waits (R7(b)). There are two, for data and for extended data of type 1, inside the one window: each a
    queue of 32 KiB segments, rented when the first byte arrives and returned when read empty, so that an idle channel holds none and a busy one at most its window and two segments. `ReadAsync` copies what is there under the channel's lock, at
    most 64 KiB a call, and returns synchronously. With nothing there it parks the buffer's one reusable `IValueTaskSource<int>`, and `OnPacket` copies straight into the waiting destination under the same lock. Whoever ends the wait under the
    lock (data, an end, the token) completes it after leaving the lock; the token's registration is disposed before the source is used again. A cancelled read has taken no byte. An empty data packet wakes nobody, because 0 means the end; an
    empty destination returns 0 at once; a second read while one waits is an `InvalidOperationException`.
C2. The send side is pulled. The messages of one channel leave in this order: window adjustment, owed replies, its requests in the order they were made, its data, its EOF behind the last write made before it, its CLOSE last. `TakePacket` serves
    first what belongs to no channel (global requests, replies owed to the peer's, refusals of opens), then the ready channels in turn, each with everything it has that is not data and then one data packet. EOF is an operation in the queue of
    writes, not control: sent ahead of a write that waits for window it would cut the input off. After it `WriteAsync` is an `InvalidOperationException`. A CLOSE waits for no window: `DisposeAsync` and the peer's CLOSE drop the writes still
    queued. From the peer's EOF or CLOSE on no window is adjusted, although a reader may still drain what is buffered.
C3. A write is an operation in its channel's queue, in arrival order: a second writer waits there, not at a semaphore, and `TakePacket` goes from one write to the next without a scheduler hop. An operation is an `IValueTaskSource` with
    asynchronous continuations; the channel keeps one for reuse, gets it back in `GetResult`, and makes a new one while it is out, so a write nobody awaited costs an allocation and blocks nothing, and a keystroke allocates nothing (R7(b)). An
    empty write completes at once. `TakePacket` copies from the caller's memory while it holds the channel's lock. Whoever takes the operation out of the queue under that lock (`TakePacket` with the last byte, the token's callback, a close) is
    the one that completes it, after leaving the lock: once `WriteAsync` has ended in any way, its memory is not read again. The token's registration is disposed in `GetResult`, not just unregistered, and never under the lock its callback takes.
C4. Locks. The multiplexer's lock guards the channel table, the ids, the ready queue and the replies that belong to no channel; a channel's lock guards its queue of writes, windows, receive buffers, replies and state. No code holds both. Nothing
    is completed, logged or called back under either, `RequestSend` and `Abort` excepted. A channel is in the ready queue at most once, but at its end it is queued again before anybody hears of that end, and later places are passed over: a flag under its lock is set by whatever makes it sendable (a write, a request, an adjustment from the peer,
    a confirmation, something owed) and cleared by `TakePacket` when it leaves nothing sendable; the channel is queued after its lock was left, and `RequestSend` comes after that. `TakePacket` returns 0 only when the ready queue and the
    multiplexer's own replies are empty: a channel that has nothing to send any more is skipped.
C5. These end the connection with a `RemoteProtocolException`: data beyond the granted window, a zero maximum packet, a window that passes 2^32 - 1 (that value itself is valid: ProFTPD opens with it, so windows are held as `long`), data after
    EOF, and 91 to 97 but 93 for an id that is not in the state for it. 93, 98, 99 and 100 for an id that names no open channel are dropped without an answer: OpenSSH's server sends its keep-alive also on a channel it has already closed. A 99 or
    100 that no request waits for is dropped. A data packet longer than the maximum this side announced is taken while it fits the window.
C6. A window is topped up when a quarter of it is consumed. It doubles, up to `MaxChannelWindow`, when half of it was consumed within twice the smallest round trip seen (channel opens and answered requests measure it, on the link's `Time`) and
    the reader kept up: a read had to wait for data in that time, or the data goes to a sink. A reader that lags gains nothing from a larger window.
C7. The sum. With P = `MaxChannelPacketLength`, N = `MaxChannels`, T = `MaxTotalWindow`, n channels of both sides counted and S the sum of their windows, an open of either side gets min(`InitialChannelWindow`, T - S - P·(N - n - 1)), which is
    never below P. A window grows only while S stays within T - P·(N - n) and all that windows hold above `InitialChannelWindow` within T/2. So only `MaxChannels` refuses an open, with `ResourceShortage`, here in an `SshChannelException` that
    names it. A channel leaves n and S when both sides have closed it and what it had buffered was read or dropped, so that a server cannot pile up closed channels that hold data. S is reserved with a compare-exchange.
C8. Replies come in order, per channel and, for global requests, per connection. `RequestAsync` and `NotifyAsync` copy `extra` and queue the message before they return, so messages leave in the order of the calls; one too long for T3 is refused
    there. A waiter joins its reply queue when `TakePacket` writes its request, under the queue's lock, so the queue has the wire's order. Cancelled before that, the request is not sent; cancelled later, its place stays until the reply.
C9. EOF and CLOSE as RFC 4254 5.3: a close is answered once, a local id is used again only after both closes. Once this side has sent CLOSE no packet names the channel again. What still arrives is checked against the window and dropped.
C10. How a channel ends, and what its callers see. Each of these sets the state under the channel's lock and completes the waiters after leaving it; a later call finds the state and gets the same answer, so none waits for an event that has
     passed. Test: dispose the connection while a read waits on another task, and the read throws.
- The peer's EOF: reads drain what is buffered, then return 0; writes go on.
- The peer's CLOSE: reads as after EOF; waiting and later writes, EOFs and requests throw an `SshChannelException` that says the channel is closed; `Completion` completes, once this side's CLOSE is queued, so that the open
  which follows it leaves behind that CLOSE.
- The connection's end (`OnClosed`): reads drain, then throw the cause on that call and every later one, or return 0 when EOF or CLOSE had come first; writes, requests and opens throw the cause; `Completion` faults with it unless the channel had
  closed. A null cause, this side disposed the connection, becomes a `RemoteConnectionException` that says so, not transient: a cut stream never looks like a whole one.
  Every caller gets the same instance, and its stack trace does not grow with the calls: one faulted task is made when the end is set, and the late paths await that one. Test: the trace after 10 and after 1,000 late calls is as long.
- `DisposeAsync` of the channel, or of what stands over it: waiting and later reads, writes and requests throw `ObjectDisposedException`, the buffered segments go back to the pool, CLOSE is sent, and `Completion`, when still open, completes at
  once with the exit that has come, else empty. It only sets state and requests a send, so it completes synchronously, never throws, and may be called again and from any thread.
C11. `exit-status` and `exit-signal` complete `Completion` when the channel closes, on every kind of session; a close without either gives an empty `TerminalExit`. `ExitCode` is the 32 bits of the status as an int, unchecked (0xC000013A from a
     Windows server is -1073741510, the number `Process.ExitCode` shows). `Signal` is the name as sent, without SIG, through `RemoteText`.
C12. For a number that is not listed above `OnPacket` returns false. A CHANNEL_OPEN of the server, `auth-agent@openssh.com` and `x11` included, is refused with `UnknownChannelType` and logged at Debug. `keepalive@openssh.com` and any unknown
     request, global or on a channel, that wants a reply get a failure reply, except on a channel this side has closed. What the multiplexer owes the peer (failure replies, refusals of opens) counts together against `MaxPendingReplies` until
     `TakePacket` has written it, held as numbers and never as the peer's bytes. Adjustment, EOF and CLOSE are flags of their channel and do not count. Test: `HoldsSends`, and a server that repeats an open and both kinds of request.
C13. Extended data shares the channel's one window (RFC 4254 5.2) and is never left lying in it. `Separate`: read with `ReadErrorAsync` (`SshCommand`). `Merge`: into the data, in the order it came (`SshShell`, as OpenSSH's client shows it).
     `Discard` (`SshSubsystem`, `OpenTcpAsync`, forwards), and any other type everywhere: dropped as it arrives, its window given back at once, so that log lines never stop a channel. Test: 5 MiB each of type 1 and type 7 on a subsystem.
C14. A sink takes the place of the data's receive buffer, which `ReadAsync` then refuses with an `InvalidOperationException`: `OnData` gets each packet's bytes on the receive loop, under no lock, and they count as consumed when it returns; it
     may write to the channel or dispose it. `OnEnd` comes at the peer's EOF or CLOSE with null, or with the connection's cause: when this side disposed the connection, that is the `RemoteConnectionException` of C10, never null and never
     silence, because null reads as an end that the server chose. After the channel's own `DisposeAsync` at most one call still starts, the one that the receive
     loop was about to make: a sink looks at a mark of its own first. Test: dispose the connection, and the sink has that exception.
C15. `SshChannelStream`. Reads and writes are the channel's `ValueTask`s. `Flush` and `FlushAsync` do nothing, since nothing is held back; the synchronous `Read` and `Write` throw `NotSupportedException` with the asynchronous member's name (R3);
     seeking, `Length` and `Position` are not supported, nor the direction a kind or a sink does not have. Disposing `Input` sends EOF: `Dispose` queues it without waiting, `DisposeAsync` waits until it is in a packet. Disposing `Output` or
     `Error` stops reading that one: what still arrives is discarded and its window given back, and the channel stays open. Disposing `Tunnel`, in either way, closes the channel.
C16. Cancelling a read, a write that has not started, an open or a request leaves the channel usable; an open cancelled after it was sent closes the channel when its confirmation comes. A write cancelled part-way reports the cancellation and
     what was sent stays sent, so a layer that frames messages over a channel (SFTP) passes no token to `WriteAsync`.

## `Darkraise.Remote.Ssh`
```csharp
public sealed class SshConnectionOptions
{   SshConnectionOptions(string host, string userName);  string Host {set};  string UserName {set};  int Port {set} = 22;  IHostKeyVerifier? HostKeyVerifier {set};  IReadOnlyList<SshAuthenticationMethod> Authentication {set} = [];
    SshAlgorithms Algorithms {set} = SshAlgorithms.Modern;  ConnectionRoute Route {set} = ConnectionRoute.Direct;  RemoteLimits Limits {set} = RemoteLimits.Default;  TimeSpan ConnectTimeout {set} = 30 s;
    TimeSpan AuthenticationTimeout {set} = 120 s;  TimeSpan RekeyTimeout {set} = 60 s;  TimeSpan RekeyAfter {set} = 1 h;  long RekeyAfterBytes {set} = 1 GiB;  TimeSpan KeepAliveInterval {set} = 30 s;  int KeepAliveMaxUnanswered {set} = 3;
    ISimpleLogger? Logger {set};  IProgress<RemoteProgress>? Progress {set};  Action<string>? Banner {set};  internal TimeProvider Time {set} = TimeProvider.System; }  // 120 s is OpenSSH's LoginGraceTime: a server may wait for a push approval
public sealed class SshConnectionInfo  // internal constructor; SshAlgorithms.NameOf gives the texts; the identification is untrusted; a MAC is null under an AEAD cipher; AuthenticationMethod: A6, AuthenticationAttempts: A2
{   string ServerIdentification;  SshPublicKey HostKey;  SshKeyExchangeAlgorithm KeyExchange;  SshSignatureAlgorithm HostKeyAlgorithm;  SshCipherAlgorithm CipherToServer;  SshCipherAlgorithm CipherToClient;  SshMacAlgorithm? MacToServer;
    SshMacAlgorithm? MacToClient;  bool StrictKeyExchange;  string AuthenticationMethod;  IReadOnlyList<SshAuthenticationAttempt> AuthenticationAttempts; }
public sealed class SshConnection : IAsyncDisposable
{   static Task<SshConnection> ConnectAsync(SshConnectionOptions options, CancellationToken cancellationToken = default);  SshConnectionInfo Info;  Task Closed;  // the link's
    Task<SshShell> OpenShellAsync(SshShellOptions? options = null, CancellationToken cancellationToken = default);
    Task<SshCommand> StartCommandAsync(string command, SshCommandOptions? options = null, CancellationToken cancellationToken = default);
    Task<SshCommandResult> RunCommandAsync(string command, SshCommandOptions? options = null, CancellationToken cancellationToken = default);
    Task<SshSubsystem> OpenSubsystemAsync(string name, CancellationToken cancellationToken = default);
    Task<Stream> OpenTcpAsync(RemoteEndpoint target, CancellationToken cancellationToken = default);
    internal Task<SshSubsystem> OpenSubsystemAsync(string name, IRemoteByteSink output, CancellationToken cancellationToken);  // these for Sftp, which may name neither channels nor transport; with a sink the subsystem's Stream only writes
    internal RemoteEndpoint Endpoint;  internal RemoteLimits Limits;  internal ISimpleLogger? Logger;  internal TimeProvider Time; }
public sealed class SshTerminalOptions { string TerminalType {set} = "xterm-256color";  TerminalSize Size {set} = new(80, 24);  IReadOnlyDictionary<SshTerminalMode, uint> Modes {set} = Iutf8: 1; }
public sealed class SshShellOptions  // Command: null for the login shell, else what the terminal runs, as `ssh -t host command`: `pty-req`, then `exec` instead of `shell`
{   string? Command {set};  SshTerminalOptions Terminal {set} = new();  IReadOnlyDictionary<string, string> Environment {set} = empty; }
public sealed class SshCommandOptions  // Terminal: a pty for a program that insists on one (sudo); its size stays, for what a person drives is OpenShellAsync with Command. MaxOutputLength: RunCommandAsync's, of each output
{   IReadOnlyDictionary<string, string> Environment {set} = empty;  SshTerminalOptions? Terminal {set};  int MaxOutputLength {set} = 16 MiB; }
public sealed class SshShell : ITerminalChannel { ValueTask SendSignalAsync(string signal, CancellationToken cancellationToken = default); }
public sealed class SshCommand : IAsyncDisposable  // its documentation: the outputs share the window, so both are read or the unwanted one is disposed; 2 MiB nobody reads stop the other one
{   Stream StandardInput;  Stream StandardOutput;  Stream StandardError;  Task<TerminalExit> Completion;  ValueTask SendSignalAsync(string signal, CancellationToken cancellationToken = default); }
public sealed class SshCommandResult  // IsTruncated: MaxOutputLength cut an output
{   SshCommandResult(TerminalExit exit, ReadOnlyMemory<byte> output, ReadOnlyMemory<byte> error, bool isTruncated = false);  TerminalExit Exit;  ReadOnlyMemory<byte> Output;  ReadOnlyMemory<byte> Error;  bool IsTruncated; }
public sealed class SshSubsystem : IAsyncDisposable { Stream Stream;  Task<TerminalExit> Completion; }
public enum SshTerminalMode : byte  // the opcodes of RFC 4254 8 and RFC 8160; the encoder ends them with byte 0
{   VIntr = 1, VQuit = 2, VErase = 3, VKill = 4, VEof = 5, VEol = 6, VEol2 = 7, VStart = 8, VStop = 9, VSusp = 10, VDsusp = 11, VReprint = 12, VWerase = 13, VLnext = 14, VFlush = 15, VSwtch = 16, VStatus = 17, VDiscard = 18, IgnPar = 30, ParMrk = 31,
    Inpck = 32, Istrip = 33, Inlcr = 34, IgnCr = 35, Icrnl = 36, Iuclc = 37, Ixon = 38, Ixany = 39, Ixoff = 40, Imaxbel = 41, Iutf8 = 42, Isig = 50, Icanon = 51, Xcase = 52, Echo = 53, EchoE = 54, EchoK = 55, EchoNl = 56, NoFlsh = 57, ToStop = 58,
    Iexten = 59, EchoCtl = 60, EchoKe = 61, Pendin = 62, Opost = 70, Olcuc = 71, Onlcr = 72, Ocrnl = 73, Onocr = 74, Onlret = 75, Cs7 = 90, Cs8 = 91, ParEnb = 92, ParOdd = 93, InputSpeed = 128, OutputSpeed = 129 }
```
Bodies of requests on a `session` channel: `pty-req` string terminal type, uint32 columns, rows, pixel width, pixel height, string modes (each a byte and a uint32) · `env` string name, string value · `shell` · `exec` string command · `subsystem`
string name · `window-change` uint32 columns, rows, pixel width, pixel height · `signal` string name · `break` uint32 milliseconds (RFC 4335) · from the server `exit-status` uint32, `exit-signal` string name, boolean core dumped, string text,
string language. `direct-tcpip` opens with string host, uint32 port, string originator, uint32 originator port: `127.0.0.1` and 65535, as `ssh -W` sends them.
F1. Options are plain; `ConnectAsync`, and each open with its own, copies them, then checks the copy, before any I/O. No verifier is an `InvalidOperationException`; a bad value an `ArgumentException` whose message starts with the property and
    the value and never holds a secret. `Host` and `Port` make a `RemoteEndpoint` (L1), `UserName` is not empty. `ConnectTimeout`, `AuthenticationTimeout`, `RekeyTimeout` and `RekeyAfter` are above zero and at most `uint.MaxValue - 1` ms, or
    `Timeout.InfiniteTimeSpan` for none, which is what `RekeyAfter` needs for a server that ignores a rekey (PuTTY's manual knows some). `KeepAliveInterval` has the same bounds or is Zero for off; `KeepAliveMaxUnanswered` is at least 1.
    `RekeyAfterBytes` is from 1 MiB to 64 GiB, what AES may encrypt under one key (RFC 4344 3.2). In `Limits`, `MaxChannelPacketLength` is at most `InitialChannelWindow` and `MaxPacketLength` - 1,024, `InitialChannelWindow` at most
    `MaxChannelWindow`, and `MaxTotalWindow` at least `MaxChannels` times `MaxChannelPacketLength`. An empty `Authentication` list is allowed: `none` is still tried, and its refusal names the methods the server accepts.
F2. The connect: the route's stream, `SshTransport.ConnectAsync` over it, a multiplexer on that link, `SshAuthenticator.AuthenticateAsync` with it as `next`. A `RemoteDeadline` of `ConnectTimeout` spans the first two; the login has its round
    trips' alone. The route's request carries `Limits`, `Logger`, `Time`, that deadline and a progress that moves its `Phase` too, for a timeout to name. The login is reported as `Authentication`. Every failure closes what was opened.
F3. The requests that start a session are sent without waiting for one another: `pty-req`, every `env`, then `shell`, `exec` or `subsystem`, their replies awaited afterwards, so a session opens in two round trips whatever the number of
    variables. Only an `exec` waits for the answer to its `pty-req`, because a command must not run without the terminal it was to have. A variable the server refuses is logged at Debug and is no error; a refused pty, shell, exec or subsystem is
    an `SshChannelException`. An open that fails or is cancelled after its channel was confirmed disposes that channel before it throws, or it would hold one of the server's sessions (OpenSSH allows ten) until the connection ends. A refused `session` says in its
    message that servers limit the sessions of one connection; the documentation of `SshConnection` and of each open says so too, with OpenSSH's ten and that one counts until shortly after it has closed.
F4. `RunCommandAsync` sends EOF on standard input as soon as the command is accepted, reads both outputs at the same time to their end and returns when the channel has closed. A non-zero status or a signal is a result, not an exception. Of each
    output the first `MaxOutputLength` bytes are kept; the rest is read and dropped, so that the command still ends and its status is known, and `IsTruncated` is true. Cancelling closes the channel before it throws; that does not kill the remote
    process (`StartCommandAsync` and `SendSignalAsync` do). Test: a command one byte over the limit.
F5. `SshShell.ReadAsync` refuses an empty buffer with an `ArgumentException`, as every `ITerminalChannel` of the module does; else it and `WriteAsync` return the channel's `ValueTask` itself, for an async method in between allocates on every
    wait. `ResizeAsync` (a negative number is an `ArgumentOutOfRangeException`) and `SendSignalAsync` have no reply: they are done when in a packet. A signal is named without SIG (`TERM`), in 1 to 64 printable US-ASCII characters without a
    comma, else an `ArgumentException`. `SendBreakAsync` sends `break` with a reply and returns it; the length goes out in milliseconds, Zero as 0, which leaves it to the server; one that no uint32 holds is an `ArgumentOutOfRangeException`.
F6. `Closed` completes on `DisposeAsync` and faults with the cause otherwise. After `DisposeAsync` every call on the connection itself throws `ObjectDisposedException`. Nothing links a connection to the one its route runs through: when a jump
    host is disposed or lost, reads and writes of the tunnel throw its `RemoteException`, and the routed transport ends with that exception unchanged, and so does its `Closed`. That holds behind a proxy route and for Telnet too.
F7. R7(b): 10,000 one-byte writes on an `SshShell`, each echoed, over `MemoryPacketLink` and over `SshServerPeer`, change `GC.GetTotalAllocatedBytes(true)` by 0 in the best of five runs, natively; under the JIT it runs and asserts nothing.

## The doubles: `tests/Darkraise.Remote.Testing` (internal, granted core's internals)
```csharp
sealed class MemoryDuplex  // two joined streams in memory; a read or a write allocates nothing once warm
{   MemoryDuplex(int capacity = 262_144, TimeSpan delay = default, TimeProvider? time = null);  MemoryDuplexStream First;  MemoryDuplexStream Second; }  // capacity: the unread bytes of a direction past which a write waits; delay: added to each write's arrival
sealed class MemoryDuplexStream : Stream  // disposing an end ends its direction and fails the other end's writes with an IOException, waiting ones too
{   void EndWriting();  void BreakWriting(Exception error); }  // behind what was written the other end reads 0, or throws that very exception
sealed class MemoryPacketLink : ISshPacketLink, IAsyncDisposable  // the packet seam without cryptography, by S1 to S3; OnPacket and TakePacket run on two loops of its own, never inside RequestSend
{   MemoryPacketLink(SshAlgorithms? algorithms = null, RemoteLimits? limits = null, TimeProvider? time = null, ISimpleLogger? logger = null);  // the session id is 32 fixed bytes, the endpoint peer.test:22
    void Deliver(ReadOnlySpan<byte> payload);  ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken);  int Unknown;  // a payload of the server, for OnPacket; the handler's next one; how often OnPacket returned false
    SshServerExtensions Extensions {set};  bool HoldsSends {set};  bool Echoes {set};  void End(RemoteException? cause); }  // D2; End closes the link as the transport does
sealed class SshServerPeerOptions  // each member {init}; what is not set makes a correct server that allows everything
{   string Identification = "SSH-2.0-Peer_1.0";  IReadOnlyList<string> LinesBefore = [];  IReadOnlyList<SshPrivateKey> HostKeys = [PeerKeys.Ed25519Host];  TimeProvider Time = System;  RemoteLimits Limits = Default;
    IReadOnlyList<string>? KeyExchanges;  IReadOnlyList<string>? HostKeyAlgorithms;  IReadOnlyList<string>? Ciphers;  IReadOnlyList<string>? Macs;  // null: Modern's, for host keys those HostKeys can make
    IReadOnlyList<string> Markers = ["ext-info-s", "kex-strict-s", "kex-strict-s-v00@openssh.com"];  IReadOnlyList<string>? SignatureAlgorithms;  // server-sig-algs in an EXT_INFO behind its first NEWKEYS; null: no EXT_INFO
    IReadOnlyList<string> LaterMarkers = [];  // the markers of its later KEXINITs, where they mean nothing
    TimeSpan KexInitDelay;  bool Guesses;  long? RekeyAfterPackets;  // counted from the client's identification; first_kex_packet_follows with a KexReply behind it; a rekey of its own after so many packets sent
    string UserName = "user";  string Password = "password";  IReadOnlyList<SshPublicKey> UserKeys = [PeerKeys.Ed25519User.PublicKey];  // what the login takes; keyboard-interactive asks for the password in one prompt, "Password: "
    IReadOnlyList<string> Methods = ["publickey", "password", "keyboard-interactive"];  bool RequiresAllMethods;  string? Banner;  // one of them suffices, or all are needed, with partial successes between
    Func<PeerSession, Task>? Program;  Func<string, bool>? Refuses;  int MaxSessions = 1_024;  // null: D3's echo; true refuses that channel type (reason 1) or request type; more sessions are refused with reason 4
    Func<ReadOnlyMemory<byte>, IReadOnlyList<ReadOnlyMemory<byte>>>? Outgoing; }  // sees each payload before it is sealed and returns what is sent in its place: none drops it, more repeat or inject
sealed class SshServerPeer : IAsyncDisposable  // one scripted server for one connection
{   SshServerPeer(SshServerPeerOptions? options = null);  MemoryDuplex Wire;  ConnectionRoute Route;  // First is the client's end; a route that starts the peer on Second and returns First
    Task ServeAsync(Stream stream, CancellationToken cancellationToken);  Task Completion;  // instead of Route, over a socket; ends with the connection, faults with the peer's own error
    Task<byte[]> ReceivedAsync(byte number, CancellationToken cancellationToken);  int OpenSessions;  // the client's next payload with that number, from the first on, each handed out once
    Task SendAsync(ReadOnlyMemory<byte> payload);  Task RekeyAsync();  Task DisconnectAsync(uint code, string text);  IReadOnlyList<SshPrivateKey> HostKeys {set};  // any payload, past Outgoing; done when both NEWKEYS have passed; a rekey uses the keys set then
    void PauseReading();  void ResumeReading();  void Cut(Exception? error = null); }  // Cut ends the stream without a DISCONNECT, or breaks it with the exception
sealed class PeerSession  // what a program works with; ids and windows are the peer's business
{   string ChannelType;  string? Start;  string Argument;  RemoteEndpoint? Target;  TerminalSize? Size;  string? TerminalType;  IReadOnlyDictionary<string, string> Environment;  IReadOnlyList<string> Signals;  // Start: shell, exec or subsystem; the last request's values
    Stream Input;  Stream Output;  Stream Error;  Task ExitAsync(uint status);  Task ExitBySignalAsync(string signal); }  // a program that returns without either closes its channel with neither
static class PeerKeys { static SshPrivateKey Ed25519Host, EcdsaP256Host, EcdsaP384Host, EcdsaP521Host, RsaHost, Rsa1024Host, OtherEd25519Host, Ed25519User, RsaUser; }  // fixed test keys, RSA of 2,048 bits
```
D1. The peer is a correct server first: its half of each exchange is its own code over the kernels and the BCL, not the client's method classes; framing, negotiation, hash and derivation are the module's. OpenSSH's client checks it, on this host
    and on CI (`ssh` on PATH, else skipped): every key exchange, cipher, MAC, host key type and login method of the module that this client knows (`ssh -Q kex`, `-Q cipher`, `-Q mac`), one connection each over a loopback socket. A name it lacks
    is written to the test's output and left out: Ubuntu 24.04 has 9.6, and ML-KEM came with 9.9.
D2. `HoldsSends`: no `TakePacket` is called, as in a key exchange or before a peer that does not read. `Echoes`: the link plays a server of its own that confirms every open under the client's number (window 2 MiB, packets of 32 KiB), answers
    every request that wants a reply with success, and sends each CHANNEL_DATA back with its window.
D3. The program by default sends its input back and ends with status 0 at its end. That path, and D2's, allocate nothing once warm, because the counter of R7(b) is process-wide. A zero-allocation test keeps its loop and its buffers in one async
    method: a helper awaited in each run allocates its own state machine.

## Tests and tools
- Tests drive time with `ManualClock` and wait for no real time. Every parser is fed each input whole and one byte at a time.
- Hostile peers, each a row in the tests of the package that owns the rule, with and without strict key exchange where that differs, ending as the rule says, within the manual clock's deadline and with no buffer request over its limit. They end
  the connection with a `RemoteException`. Transport, over the peer: before NEWKEYS an EXT_INFO, SERVICE_ACCEPT, USERAUTH_SUCCESS, channel message, second KEXINIT, second reply, NEWKEYS before the reply, IGNORE before KEXINIT (strict only), an
  endless identification, a packet without a payload, an off-curve point; a host key of another type than agreed, a signature named `ssh-rsa`, a wrong one, a 1,024-bit RSA key, another key at a rekey; a channel message after the peer's KEXINIT.
  Login, over the link: a success nobody asked for, a PK_OK for another key, partial successes without end (each key is signed for once), 65 prompts, 65 rounds, a banner without end. Channels, over the link: C5's rows, a second confirmation,
  requests without end from a peer that does not read. Answered or dropped, and the connection lives: PINGs without end from a peer that does not read, an open of `auth-agent@openssh.com`, a request on a channel already closed.
- Fuzz targets, one per parsing namespace, on the caller's thread (`S/maps/fuzz.md`), so parsing stays in synchronous readers; login's and channels' bring a small `ISshPacketLink` of their own, for that project does not see the doubles:
  `remote-connections-proxies`, `remote-ssh-keys-public`, `remote-ssh-keys-private`, `remote-ssh-knownhosts-file`, `remote-ssh-transport-packets`, `remote-ssh-agent-messages`, `remote-ssh-authentication-messages`, `remote-ssh-channels-messages`.
- Behaviour tests against the three CI servers, with options, host keys and key file from `RemoteServer.ConnectOptions()` (public; key login; a verifier that takes the announced keys and no other): every key exchange, host key type and cipher
  each server shares with `Modern`, where an AES-CTR cipher counts as shared only when the server also has a MAC of `Modern` (Dropbear 2026.94 has none, so ChaCha20-Poly1305 is its only one); password and key login; a refused password; shell
  with a resize, exec with exit status and stderr, a signal, many channels at once, 64 MiB each way with a rekey in the middle, keep-alive.
- The client audit runs the module's client and compares its lists with `tools/remote/modern.json`, compression included; a test keeps that file equal to `KexLists.Offer` of `Modern`.
- The servers go on running where they run today: on pushes of `feat/remote*` branches.

## Work packages
`R/` is `src/Darkraise/Remote/`, `T/` `tests/Darkraise.Core.Tests/Remote/`, `D/` `tests/Darkraise.Remote.Testing/`, `Z/` `tests/Darkraise.Imaging.Testing/Fuzzing/`; a fuzz id stands for its folder under `tests/assets/verification/fuzz/`, seeds
included. "Needs" names whose signatures a package calls, its tests included; the text of both contracts is enough to write against.
| Package | Owns | Needs |
|---|---|---|
| 1 root types | `R/*.cs`; `T/{RemoteEndpoint,RemoteException,RemoteLimits,RemoteSecret,RemoteText,RemotePattern,RemoteDiagnostics,AsyncSignal,RemoteDeadline,Wire}Tests.cs`; `Z/RemoteRun.cs` (`S/maps/fuzz.md` 3) and `DRREMOTE001` in that project's `NoWarn` | - |
| 2 routes | `R/Connections/*`, `T/Connections/*`, `Z/RemoteProxiesTarget.cs`, `remote-connections-proxies` | 1 |
| 3 host keys | `R/Ssh/Keys/{SshSignatureAlgorithm,SshSignatureAlgorithms,SshPublicKey*,SshCurve,SshKeyError,SshKeyException,HostKeyDecision,HostKeyStatus,HostKeyContext,IHostKeyVerifier,SshHostKeyException}.cs`; `T/Ssh/Keys/{SshPublicKey,SshPublicKeySignature,HostKeyContract}Tests.cs`; `Z/RemotePublicKeyTarget.cs`, `remote-ssh-keys-public` | 1 |
| 4 known_hosts | `R/Ssh/KnownHosts/*`, `T/Ssh/KnownHosts/*`, `Z/RemoteKnownHostsTarget.cs`, `remote-ssh-knownhosts-file` | 1, 3 |
| 5 packets | `R/Ssh/Transport/{SshMessage,SshCipherAlgorithm,SshMacAlgorithm,PacketCipher,ClearPacketCipher,GcmPacketCipher,ChaChaPacketCipher,CtrEtmPacketCipher,PacketSealer,PacketOpener}.cs`; `T/Ssh/Transport/Packet*Tests.cs` | 1 |
| 6 key exchange, and the seam's types | `R/Ssh/Transport/{SshKeyExchangeAlgorithm,SshAlgorithms,SshAlgorithmNames,SshIdentification,ChaChaPlace,Kex*,KeyExchangeMethod,CurveKeyExchange,EcdhKeyExchange,MlKemKeyExchange,ExchangeHash,KeyDerivation,ISshPacketLink,ISshPacketHandler,SshServerExtensions}.cs`; `T/Ssh/Transport/{SshAlgorithms,SshIdentification,Kex*,KeyExchangeMethod,KeyDerivation,SshServerExtensions}Tests.cs` | 1, 3, 5 |
| 7 private keys | `R/Ssh/Keys/{SshPrivateKey*,SshPassphraseRequest,RsaExponents}.cs`, `R/Ssh/Keys/Parsers/*`; `T/Ssh/Keys/{SshPrivateKey,OpenSshKeyFile,PemKeyFile}Tests.cs`; `Z/RemotePrivateKeyTarget.cs`, `remote-ssh-keys-private` | 1, 3 |
| 8 agent | `R/Ssh/Agent/*`, `T/Ssh/Agent/*`, `Z/RemoteAgentTarget.cs`, `remote-ssh-agent-messages` | 1, 3 |
| 9 scripted server, in-memory streams | `D/{MemoryDuplex*,MemoryPacketLink,SshServerPeer*,Peer*}.cs`; its project file, with internals for `darkraise-core-tests`; core's grant to it: `src/Darkraise/Darkraise.csproj`, `tests/Darkraise.Tests/Imaging/Architecture/ImagingAssemblyTests.cs`; `T/Peers/{MemoryDuplex,MemoryPacketLink,SshServerPeer,OpenSshClient}Tests.cs` | 1, 2, 3, 5, 6, 7 |
| 10 transport | `R/Ssh/Transport/{SshTransport*,TransportLog}.cs`, `T/Ssh/Transport/SshTransport*Tests.cs`, `Z/RemoteTransportTarget.cs`, `remote-ssh-transport-packets` | 1, 3, 5, 6, 9 |
| 11 channels | `R/Ssh/Channels/*`, `T/Ssh/Channels/*`, `Z/RemoteChannelsTarget.cs`, `remote-ssh-channels-messages` | 1, 5, 6, 9 |
| 12 login | `R/Ssh/Authentication/*`, `T/Ssh/Authentication/*`, `Z/RemoteAuthenticationTarget.cs`, `remote-ssh-authentication-messages` | 1, 3, 5 to 9 |
| 13 public face | `R/Ssh/*.cs`, `T/Ssh/Ssh{Connection,ConnectionLifetime,Shell,Command}Tests.cs` | 1 to 3, 7, 9 to 12 |
| 14 wiring | the list below | 1 to 13 |
| 15 benchmark rows | `remote.connect-ed25519` and `remote.connect-mlkem` (R7(c)): the files of packages A1 and A2 of `part11.md` | 13 |

What 14 owns; it lands in one commit with the types, since the guards are red in between:
- Fuzz lists (`S/maps/fuzz.md` 1): `Z/FuzzTargets.cs`; in `tests/Darkraise.Tests/Imaging/Fuzzing/` `PngDecodeTargetTests.cs`, `FuzzStoreTests.cs` and a new `RemoteFuzzTargetTests.cs` (seeds and budgets of all eight, same map 6);
  `tests/Darkraise.Acceptance.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs`; `register.json`; the fuzz README; the seeds line of `ci.yml` and of `test_workflows.py`.
- Guards (`S/maps/guards-remote.md` 1 and 5): in `tests/Darkraise.Tests/` `Aot/ModuleGuardTests.cs` and `Remote/Guards/{RemoteGuardRules,RemoteModuleGuardTests}.cs`, with RG6's `Darkraise.Remote.Ssh.Keys.Parsers.TraditionalPemKey ->
  System.Security.Cryptography.MD5`; in `tests/Darkraise.Acceptance.Tests/` `Remote/remote-module.acceptance.cs` (not the file of that name under `T/`) and `Aot/aot-matrix.acceptance.cs`; the surface rules, package C1 of `part11.md`.
- CI (`S/maps/ci-pins.md` 1 and 2): `portable-tests.yml` (audit command, floors), `tools/remote/{audit.py,modern.json,compose.yml,images/openssh/entrypoint.sh}` (the last two for `PerSourcePenaltyExemptList` on `openssh-10.6`), the tool tests
  these sections name, gate 5's clause in `docs/dforge/gates.md`.
- Tests: `T/Behaviour/*`, `D/RemoteServer.cs`, `T/Ssh/ClientAuditTests.cs`, `T/RemoteReadmeTests.cs`, `T/remote-test-servers.acceptance.cs`; the probe goes: `D/ServerProbe.cs`, `D/ServerProbeException.cs`, `T/Servers/ServerProbeTests.cs`.
- Documents: `CLAUDE.md`; the README, each new entry point with a sample that is the body of a test (connecting, with one verifier for all connections; a command; a shell; a proxy), its Status, Bounded input (the limits), Failure model (the
  base, the public constructors, what each type carries), Guard rules, Testing, and in Buffers and throughput the window rules C6 and C7 and "so a keystroke waits behind at most one output buffer (four packets) and one packet of each other
  channel, never behind the rest of a queued transfer", which the spec's 4.7 gets as a dated note.
