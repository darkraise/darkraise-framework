# Part 3 contract: root types, routes, host keys, SSH transport, host trust

`S` is the scratch folder of the session that built this (its maps are not kept), "OpenSSH" is 10.6p2, "the README" is `src/Darkraise/Remote/README.md`. For parts 3 and 4 alike:

- Code blocks show signatures, and these bind, parameter names included. A member without an accessibility word has that of its type; `T Name;` is a property with a getter alone, `{init}` or `{set}` its second accessor, `= x` its default unless
  that is null, false or 0. The members of an interface a type names are not repeated. Left out, but needed on disk: `[Experimental("DRREMOTE001")]` on every type, internal ones too; XML documentation on every public and protected member (CS1591
  is an error); `ConfigureAwait(false)` on every await in `src`. Private members, splits below a type (named with its name in front) and the wording of texts are the writer's.
- A namespace is its folder under `src/Darkraise/Remote`. What it may reference is the README's layer table, held by a test that counts every type in a called member's signature. `Ssh.Keys.Parsers` is the one namespace below its rows.
- A null argument is an `ArgumentNullException`. A type that is not options checks its values in its constructor or `init` accessor, names the member and copies its lists. A `RemoteException` about a connection carries the `Endpoint`.
- No `.cs` file under `src/Darkraise/Remote` holds the text `Darkraise.Data`, not even in a comment: two tool tests take it for a reference.
- Each numbered rule is at least one test; "Test:" names one that would be forgotten.

## Root: `Darkraise.Remote`
`public sealed record RemoteLimits` has `static RemoteLimits Default` and, each as `int … {init}` (`MaxTotalWindow`: `long`), the members below, for both parts. A value is from 1 to 1 GiB (`MaxTotalWindow` to 1 TiB, `MaxPacketLength` from
35,000, RFC 4253 6.1), else an `ArgumentOutOfRangeException`. The documentation of each names its default and, where there is one, OpenSSH's value (marked O).
`MaxIdentificationLength` 255 with the line end (RFC 4253 4.2) · `MaxLinesBeforeIdentification` 1,024 (O) · `MaxLineLengthBeforeIdentification` 8,192 (O) · `MaxPacketLength` 256 KiB (O) · `MaxNameListLength` 32 KiB · `MaxPendingReplies` 1,024
owed to a peer that does not read · `MaxProxyResponseLength` 16 KiB · `MaxKnownHostsLineLength` 64 KiB · `MaxKnownHostsFileLength` 64 MiB · `MaxKeyFileLength` 1 MiB (O) · `MaxKeyDerivationRounds` 2,048, of bcrypt · `MaxKeyDerivationIterations`
10,000,000, of PBKDF2, about a second · `MaxAgentMessageLength` 256 KiB (O) · `MaxAgentIdentities` 2,048 (O) · `MaxAuthenticationPrompts` 64 in one request · `MaxAuthenticationRequests` 64, what the server may ask in one run of a method ·
`MaxBannerLength` 64 KiB in one login · `MaxChannels` 1,024 · `InitialChannelWindow` 2 MiB (O) · `MaxChannelWindow` 32 MiB · `MaxTotalWindow` 256 MiB · `MaxChannelPacketLength` 32 KiB (O).
```csharp
public enum RemotePhase { Resolving, Connecting, ProxyHandshake, Identification, KeyExchange, HostKeyVerification, Authentication, Rekeying, KeepAlive }
public readonly record struct RemoteProgress(RemotePhase Phase, RemoteEndpoint Endpoint);  // a connect entered Phase; Endpoint is the host it is about, a proxy or a jump host included
public sealed class RemoteSecret : IDisposable  // owns a pinned buffer that Dispose clears, once however many calls meet; may be empty; ToString never shows it
{   RemoteSecret(ReadOnlySpan<byte> utf8);  static RemoteSecret FromText(ReadOnlySpan<char> text);  int Length;  ReadOnlySpan<byte> Span; }  // FromText: UTF-8, no copy left behind; Span: ObjectDisposedException after Dispose
public class RemoteException : IOException;  // the new base (L3); its members stay, and so do those of the next four types, which gain:
public class RemoteConnectionException { RemotePhase? Phase {init};  int? DisconnectCode {init};  string? DisconnectMessage {init}; }  // the code's 32 bits as an int; the message escaped
public class RemoteTimeoutException { RemoteTimeoutException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null);  RemotePhase Phase {init}; }  // public now; the message names the phase
public class RemoteProtocolException { RemoteProtocolException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null);  // public now
    internal static RemoteProtocolException Exceeds(string limit, long value, RemoteEndpoint? endpoint);  internal string? Limit {init};  // L2; Limit: the member of RemoteLimits that was passed, null when the protocol itself was broken
    internal int CodeToSend {init} = 2; }  // of the DISCONNECT for it: 3 out of a key exchange, 5 for a tag or MAC
public sealed record RemoteEndpoint(string Host, int Port) { internal IPAddress? Address; }  // computed: the literal without its brackets, null for a name
// Helpers of the module, all internal.
public static class RemoteText { static string Escape(string text, int maxLength = 256, bool keepLineBreaks = false);  internal static string Escape(ReadOnlySpan<byte> utf8, int maxLength = 256); }  // L6; the one public type here
static class RemotePattern { static bool Matches(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, bool ignoreCase); }  // one pattern of * and ?; an iterative walk, no recursion and no Regex, because a line may hold 64 KiB of *
static class RemoteBuffers { static Action<long>? RequestedForTests;  static byte[] Rent(int length);  static void Return(byte[] buffer, bool clear = false); }  // each buffer sized from a peer's or a file's number; the first, a [ThreadStatic] field, sees each request
static class RemoteDiagnostics  // the one door to the application's logger and progress: what either throws is caught here and ends nothing
{   static bool IsEnabled([NotNullWhen(true)] ISimpleLogger? logger, LogLevel level);  static void Log(ISimpleLogger? logger, LogLevel level, string message, Exception? exception = null);
    static void Report(IProgress<RemoteProgress>? progress, RemotePhase phase, RemoteEndpoint endpoint); }  // L4
sealed class AsyncSignal : IValueTaskSource  // wakes one loop: one int (idle, set, parked) and one reusable source with asynchronous continuations, so neither call allocates or takes a lock
{   void Set();  ValueTask WaitAsync(); }  // Set: from any thread, remembered while nobody waits. WaitAsync: one waiter, done at once when Set was called since the last wait ended
interface IRemoteByteSink  // the end of a byte stream that a receive loop pushes instead of buffering it. OnData: in order, never two at once; must not block or throw; the span is valid during the call only
{   void OnData(ReadOnlySpan<byte> data);  void OnEnd(RemoteException? cause); }  // OnEnd: once, after the last OnData; null when the output ended in order
sealed class RemoteDeadline : IDisposable  // the clock of a phase or a round trip, which stands while an application callback runs
{   RemoteDeadline(TimeSpan limit, RemotePhase phase, RemoteEndpoint? endpoint, TimeProvider time, CancellationToken caller);  void Pause();  void Resume();  // Timeout.InfiniteTimeSpan: no limit; a pause is never nested
    CancellationToken Token;  bool IsExpired;  RemotePhase Phase;  void Enter(RemotePhase phase, RemoteEndpoint? endpoint);  // cancelled by the caller's token or by the limit; the limit has fired; what a timeout names, phase and host together, which Enter moves on while the clock runs
    Exception Translate(OperationCanceledException cancelled); }  // for Token alone, never around a callback: the RemoteTimeoutException when the limit fired, else a cancellation with the caller's token
ref struct WireReader  // RFC 4251 5; reads nothing past the end; every failure is a RemoteProtocolException that names `what`
{   WireReader(ReadOnlySpan<byte> data, string what, RemoteEndpoint? endpoint = null);  int Remaining;  bool End;  void ExpectEnd();  byte ReadByte();  bool ReadBoolean();  uint ReadUInt32();  ulong ReadUInt64();  // any byte but 0 is true
    ReadOnlySpan<byte> ReadBytes(int count);  ReadOnlySpan<byte> ReadString();  string ReadText();  string[] ReadNameList(int maxLength);  // ReadText: a string as UTF-8, invalid bytes replaced; name-lists: L7
    ReadOnlySpan<byte> ReadUnsignedMpint(bool strict = false); }  // big-endian without leading zeros, empty for 0; a negative value fails; strict: a needless zero byte too (RFC 4251 5)
sealed class WireBuffer : IDisposable  // a growing builder over RemoteBuffers; Span and Memory are what was written. Cleared: what Reset drops, an array it outgrows, the whole array at Dispose
{   WireBuffer(int capacity = 256);  int Length;  ReadOnlySpan<byte> Span;  ReadOnlyMemory<byte> Memory;  void Reset();  void WriteByte(byte value);  void WriteBoolean(bool value);  void WriteUInt32(uint value);  void WriteUInt64(ulong value);
    void WriteBytes(ReadOnlySpan<byte> value);  void WriteString(ReadOnlySpan<byte> value);  void WriteText(string value);  void WriteUnsignedMpint(ReadOnlySpan<byte> bigEndian);  void WriteNameList(IEnumerable<string> names); }
```
L1. The constructor of `RemoteEndpoint` refuses, with an `ArgumentException`, a host that is longer than 255 bytes in UTF-8, starts with `-`, or holds white space, a control character, one that shows nothing (L6's, U+00AD, U+034F, U+180B to U+180F, U+2061 to U+2064, U+FE00 to U+FE0F, U+1BCA0 to U+1BCA3, U+E0000 to U+E0FFF: a lookup drops them, and known_hosts would not) or one of `` ' ` " $ \ ; & < > | ( ) { } , * ? ! # @ / ``;
    `:` `[` `]` `%` only in an IPv6 literal, bare or whole in one pair of brackets (`[::1]:22` is none, though `IPAddress.TryParse` takes it). Every route, prompt, log line and known_hosts entry has its host from this type, so nothing checks it
    again: `a,*,b.evil.example` would write a line that trusts one key for every host, a CR LF would add headers to a CONNECT. `Host` and `Port` stay get-only. Test: a row for each refused character.
L2. No buffer is sized from a number of a peer or a file before that number was held against its limit. For a peer that passes one, `Exceeds(nameof(RemoteLimits.MaxPacketLength), value, endpoint)` makes the exception: its message names the
    member and the value it has, and `Limit` makes the transport warn (T14).
L3. The module hands out `Stream`s, and who uses a `Stream` catches `IOException`: hence the base. A stream of the module throws the `RemoteException` itself, never a wrapper. Code of the module that catches `IOException` from a stream or a
    socket lets a `RemoteException` pass unchanged first, so that a connection through another one ends with that one's cause.
L4. Phases are reported in order while a connect runs and never afterwards; `Rekeying` and `KeepAlive` only name a failure.
L5. **Application callbacks** (the verifier, every prompt, `ChangePassword`, `Credentials`, `Banner`, `WriteFailed`) run on the connect's own flow, one at a time, on whatever thread that is, never on the receive or the send loop; their
    documentation says so, and that an application with a user interface moves to its own thread. Their token is cancelled when the caller cancels or the connection ends, with `CancelAsync`, for `Cancel` would run its registrations on a loop.
    The connect then fails at once and does not wait for a callback that ignores its token: what that one returns later is disposed, what it throws later is observed. What a callback throws in time closes the connection and comes out of
    `ConnectAsync` unchanged, an `OperationCanceledException` of its own included. `Progress` and `Logger` may be called from a loop: their documentation says that they must not block.
L6. `Escape` replaces what the database drivers' `LogText` replaces: the backslash, CR, LF and TAB by their short forms, and by `\uXXXX` every other control character (C1 included: U+009B alone starts a terminal sequence), U+2028, U+2029,
    U+061C, U+200B to U+200F, U+202A to U+202E, U+2060, U+2066 to U+2069 and U+FEFF. It never splits a surrogate pair and says how much it left out; the cases of `LogTextTests` are repeated. Text of a peer or a file passes through it on its way
    into a message or a log line; a member documented as untrusted gives it as it came and names `Escape`, which is public for that. `keepLineBreaks` leaves LF, CR directly before LF, and TAB, for a banner that is shown in lines.
L7. `ReadNameList` is the only reader of name-lists. One longer than `maxLength` has passed `MaxNameListLength`; a name that is not 1 to 64 printable US-ASCII characters (RFC 4251 6) is left out, so no list carries an escape anywhere.

## `Darkraise.Remote.Connections`
```csharp
public sealed record ConnectionRequest(RemoteEndpoint Target)  // what a route is asked for; one that dials something else first passes on `request with { Target = proxy }`, which keeps the rest
{   RemoteLimits Limits {init} = RemoteLimits.Default;  ISimpleLogger? Logger {init};  IProgress<RemoteProgress>? Progress {init};
    internal TimeProvider Time {init} = TimeProvider.System;  internal RemoteDeadline? Deadline {init}; }  // SshConnection.ConnectAsync sets both; an application that calls a route itself has neither
public abstract class ConnectionRoute { protected ConnectionRoute();  static ConnectionRoute Direct;  abstract Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default); }
public sealed class DirectRoute : ConnectionRoute { DirectRoute();  AddressFamily AddressFamily {init} = Unspecified;  IPAddress? LocalAddress {init}; }  // both families, or InterNetwork or InterNetworkV6; the address to bind, null for any
public sealed class ProxyCredentials : IDisposable { ProxyCredentials(string userName, RemoteSecret password);  string UserName;  RemoteSecret Password; }  // disposes the password with it
public sealed class Socks5Route : ConnectionRoute  // RFC 1928, 1929
{   Socks5Route(RemoteEndpoint proxy);  RemoteEndpoint Proxy;  ConnectionRoute Via {init} = Direct;  Func<CancellationToken, ValueTask<ProxyCredentials?>>? Credentials {init}; }  // Via: how the proxy is reached; an answer of null: no credentials
public sealed class HttpConnectRoute : ConnectionRoute;  // RFC 9110 9.3.6: HttpConnectRoute(RemoteEndpoint proxy) and the same three members
```
N1. `DirectRoute` dials a literal (`Address`) without a lookup. A name goes to `Dns.GetHostAddressesAsync`, awaited with `WaitAsync(token)`, because on Linux and macOS the token is not looked at once getaddrinfo runs. The addresses of the wanted
    family (with a `LocalAddress`, of its family) keep the system's order, the families alternating (RFC 8305 4). An attempt starts every 250 ms on `Time`, at once when the one before it failed; the first to connect wins, the others are
    cancelled, and a socket that connects late is closed.
N2. `DirectRoute` returns a `NetworkStream` that owns its socket, `NoDelay` on. A proxy route opens `Via` to the proxy and returns that very stream, not a wrapper (a relay shuts down one side of the socket, a terminal sets its options), at the
    first byte of the tunnel, so it reads nothing behind the proxy's answer. A failure disposes the stream.
N3. A failed lookup or connect is a transient `RemoteConnectionException` with its phase that names every address tried. A proxy's refusal is one of phase `ProxyHandshake`, with the proxy's words escaped, or its code in words; it is transient when the
    proxy says that it could not reach the host (SOCKS5 1, 3, 4, 5 and 6, HTTP 5xx), as that failure is without a proxy. A refused login is a `RemoteAuthenticationException` whose `Endpoint` is the proxy: `FF`; method 2 for a route without
    `Credentials`, or whose callback gave null; a login status other than 0; HTTP 407; a connection that ends in place of the answer to a user name and a password that were sent (part 6: some proxies hang up on a wrong password without a word, and a reconnect would send it again). An answer that is none of its protocol is a `RemoteProtocolException`, one longer than `MaxProxyResponseLength` its `Exceeds`.
N4. SOCKS5 (bytes in hexadecimal). To the proxy `05 01 00`, with `Credentials` `05 02 00 02`; from it `05` and the method. For method 2 the callback is asked, then `01`, length, user name, length, password, answered by `01 00`. `FF`, a method
    not offered and null are refusals (N3). Then `05 01 00`, type, address, port: type 1 or 4 for a literal, 3 with a length byte for a name. The answer `05`, code, `00`, type, address, port is read whole; 0 is success, 1 to 8 refusals.
N5. HTTP. `CONNECT host:port HTTP/1.1` and `Host: host:port`, an IPv6 literal in brackets, and, when `Credentials` gave some, `Proxy-Authorization: Basic` with the first request. 1xx answers are skipped. Any 2xx is the tunnel, its Content-Length
    and Transfer-Encoding ignored; any other status is a refusal that quotes the status line.
N6. What the proxy's protocol cannot carry is never sent with a cut length. A target with a zone is an `ArgumentException` before the proxy is dialled. Credentials it cannot carry (for SOCKS5 a user name or password that is empty or longer than
    255 bytes in UTF-8, for HTTP a colon in the user name) are what a person typed and no argument of the caller: N3's refused login, which says what is wrong with them. The credentials are disposed as soon as they are sent. The documentation of both routes says that they reach the proxy in the clear and that the proxy resolves the name, so that `localhost` and private names are the proxy's.
N7. A route pauses `Deadline` around `Credentials`. Tests: a callback that takes longer than the connect timeout on a manual clock still connects; a silent proxy is a `RemoteTimeoutException` of phase `ProxyHandshake` that names the proxy, as one that cannot be reached is of phase `Connecting`.

## `Darkraise.Remote.Ssh.Keys`: public halves and the verifier contract
```csharp
public enum SshSignatureAlgorithm { Ed25519, EcdsaNistP256, EcdsaNistP384, EcdsaNistP521, RsaSha512, RsaSha256 }  // later parts add members at the end, here and in the transport's enums
internal static class SshSignatureAlgorithms  // the one table of their names. KeyTypeOf: the type inside a key blob, "ssh-rsa" for both RSA ones, else the name
{   static string NameOf(SshSignatureAlgorithm algorithm);  static bool TryParse(string name, out SshSignatureAlgorithm algorithm);  static string KeyTypeOf(SshSignatureAlgorithm algorithm); }
public sealed class SshPublicKey : IEquatable<SshPublicKey>  // immutable, usable from any thread; equal when the blobs are; ToString: "type base64"
{   static SshPublicKey FromBlob(ReadOnlySpan<byte> blob);  static SshPublicKey Parse(string line);  static bool TryParse(string line, [NotNullWhen(true)] out SshPublicKey? key);  // SshKeyException; a line is "type base64 [comment]"
    string KeyType;  ReadOnlyMemory<byte> Blob;  string Fingerprint;  int KeySize;  bool IsSupported;  // "SHA256:" and the blob's hash in base64 without padding; bits; an unknown type is kept, with 0 and false
    internal IReadOnlyList<SshSignatureAlgorithm> SignatureAlgorithms;  // those it can make, strongest first; none for an unknown type
    internal bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature); }  // signature: the wire blob
internal sealed class SshCurve  // the one table of nistp256, nistp384 and nistp521, for keys and for key exchange: their .NET curve; 32, 48, 66 bytes; SHA-256, SHA-384, SHA-512
{   static bool TryGet(string name, [NotNullWhen(true)] out SshCurve? curve);  string Name;  ECCurve Curve;  int FieldSize;  HashAlgorithmName Hash;
    bool TryReadPoint(ReadOnlySpan<byte> encoded, out ECPoint point);  static byte[] WritePoint(ECPoint point); }  // `04 ‖ x ‖ y` of the exact length; whether a point is on the curve the platform says when it is used
public enum SshKeyError { Malformed, Unsupported, WrongPassphrase, PassphraseRequired, TooLarge }
public sealed class SshKeyException : RemoteException { internal SshKeyException(string message, SshKeyError reason, Exception? innerException = null);  SshKeyError Reason; }  // never transient
public enum HostKeyDecision { Reject, Accept }  public enum HostKeyStatus { Unknown, Trusted, Changed, Revoked }  // the second here because Ssh.KnownHosts may name Ssh.Keys and not the other way round
public sealed record HostKeyContext(RemoteEndpoint Endpoint, SshPublicKey Key) { string Fingerprint; }  // computed from Key, the plain key; `with { Endpoint = alias }` keeps what later parts add
public interface IHostKeyVerifier
{   ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken);  // the next: the key types held for the host, by the name inside the blob ("ssh-rsa", not "rsa-sha2-512"), which the transport asks for first
    ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<string>>([]); }
public sealed class SshHostKeyException : RemoteHostKeyException  // Status: null when the verifier only said Reject
{   internal SshHostKeyException(string message, HostKeyContext context, HostKeyStatus? status = null, Exception? innerException = null);  HostKeyContext Context;  HostKeyStatus? Status; }
```
| Key type | Blob: `string type` and | Signature blob `string name, string bytes` |
|---|---|---|
| `ssh-ed25519` | string key, 32 bytes | the type's name; 64 bytes |
| `ecdsa-sha2-nistp256`, `384`, `521` | string `nistp256`, …; string `04 ‖ x ‖ y`, 65, 97 or 133 bytes | the type's name; `mpint r, mpint s`; over SHA-256, SHA-384, SHA-512 |
| `ssh-rsa` | mpint e, mpint n | `rsa-sha2-512` or `rsa-sha2-256`; PKCS#1 v1.5 with that hash, padded on the left when shorter than the modulus |
H1. `FromBlob` takes exactly one encoding per key, so that equal keys are equal blobs, fingerprints and known_hosts entries. RSA: strict mpints, the modulus odd and of 1,024 to 16,384 bits, the exponent odd, at least 3 and at most 64 bits.
    ECDSA: the curve of the type, a point of that length. Nothing after the last field. Anything else of a known type is `Malformed`, or `TooLarge` for the modulus. The type name of any blob, an unknown type's too, is 1 to 64 printable US-ASCII
    characters without a comma or a space, else `Malformed`: it is shown and written to files. `Parse` demands that the type in the text is the one in the blob.
H2. `Verify` returns false, never throws, for a bad signature, an algorithm of another key type, another name in the blob than the algorithm's, and bytes behind it. Test: a revoked RSA key with a zero byte before its exponent never prompts.

## `Darkraise.Remote.Ssh.Transport`: algorithms, and the wire
```csharp
public enum SshKeyExchangeAlgorithm { MLKem768X25519Sha256, Curve25519Sha256, Curve25519Sha256LibSsh, EcdhNistP256, EcdhNistP384, EcdhNistP521 }
public enum SshCipherAlgorithm { Aes256Gcm, Aes128Gcm, ChaCha20Poly1305, Aes256Ctr, Aes128Ctr }  public enum SshMacAlgorithm { HmacSha512Etm, HmacSha256Etm }
public sealed record SshAlgorithms  // a policy; `new()` holds Modern's lists, so an initializer that sets one leaves the others whole. A list is not empty and has defined members, each once
{   static SshAlgorithms Modern;  IReadOnlyList<SshKeyExchangeAlgorithm> KeyExchanges {init};  IReadOnlyList<SshCipherAlgorithm> Ciphers {init};  IReadOnlyList<SshMacAlgorithm> Macs {init};
    IReadOnlyList<SshSignatureAlgorithm> HostKeys {init};  IReadOnlyList<SshSignatureAlgorithm> UserKeys {init};  // what a server may prove itself with; what this side signs a login with, a list of its own, never derived from the first
    int MinimumRsaKeySize {init} = 2048;  // from 1,024 to 16,384; host keys and login keys both. NameOf: the wire name, for display
    static string NameOf(SshKeyExchangeAlgorithm algorithm);  static string NameOf(SshSignatureAlgorithm algorithm);  static string NameOf(SshCipherAlgorithm algorithm);  static string NameOf(SshMacAlgorithm algorithm); }
internal static class SshAlgorithmNames;  // the one table of the names of the three enums above: for each, `static string NameOf(TEnum algorithm)` and `static bool TryParse(string name, out TEnum algorithm)`
```
| Key exchange | Hash | `Q_C` | `Q_S` | `K` |
|---|---|---|---|---|
| `mlkem768x25519-sha256` | SHA-256 | 1,216 bytes: ML-KEM key 1,184 ‖ X25519 key 32 | 1,120: ciphertext 1,088 ‖ X25519 key 32 | string of SHA-256(ML-KEM secret ‖ X25519 secret), 32 bytes each |
| `curve25519-sha256`, `curve25519-sha256@libssh.org` | SHA-256 | 32 | 32 | mpint of the 32 bytes, read as big-endian |
| `ecdh-sha2-nistp256`, `384`, `521` | SHA-256, SHA-384, SHA-512 | `04 ‖ x ‖ y`: 65, 97, 133 | the same | mpint of the x coordinate, 32, 48 or 66 bytes |

| Cipher | Key, IV | A multiple of the block | Tag or MAC |
|---|---|---|---|
| none yet (before NEWKEYS) | - | `4 + packet_length` of 8 | 0 |
| `aes256-gcm@openssh.com`, `aes128-gcm@openssh.com` | 32 or 16, 12 | `packet_length` of 16 | 16. Nonce: the IV, its last 8 bytes a big-endian counter that goes up by one after each packet; `packet_length` is in the clear, as associated data |
| `chacha20-poly1305@openssh.com` | 64, 0 | `packet_length` of 8 | 16; `OpenSshChaChaPoly`, the sequence number as its nonce |
| `aes256-ctr`, `aes128-ctr` | 32 or 16, 16 | `packet_length` of 16 | HMAC over uint32 sequence number, `packet_length` in the clear and the ciphertext: `hmac-sha2-512-etm@openssh.com` key and MAC 64, `hmac-sha2-256-etm@openssh.com` 32 |
A packet is `uint32 packet_length, byte padding_length`, payload, padding, then the tag; `packet_length` counts what stands between it and the tag. A payload starts with its number, a `const byte` of `internal static class SshMessage` by the
name given here and in part 4: 1 `Disconnect` uint32 code, string text, string language · 2 `Ignore` string · 3 `Unimplemented` uint32 sequence number · 4 `Debug` boolean, string, string · 5 `ServiceRequest`, 6 `ServiceAccept` string service · 7
`ExtInfo` uint32 count, then so often string name, string value · 20 `KexInit` 16 random bytes, ten name-lists (key exchange, host key, cipher to the server and to the client, MAC, compression and languages likewise), boolean
first_kex_packet_follows, uint32 0 · 21 `NewKeys` · 30 `KexFirst` string `Q_C` · 31 `KexReply` string `K_S`, string `Q_S`, string signature over `H` · 49 `KexLast` · 192 `Ping`, 193 `Pong` string data. A message ends where its fields end, else
it is a breach; T11 and A12 (part 4) name the exceptions.
`H` = hash(string `V_C`, string `V_S`, string `I_C`, string `I_S`, string `K_S`, string `Q_C`, string `Q_S`, `K`): `V` the identification lines, `I` the whole KEXINIT payloads. The first `H` is the session id for good. A key is hash(`K` ‖ `H` ‖
letter ‖ session id), a longer one goes on with hash(`K` ‖ `H` ‖ all bytes so far): A and B the IV to the server and to the client, C and D the cipher key, E and F the MAC key. No code assumes that `H` or the session id has 32 bytes.

### Packets (internal)
```csharp
abstract class PacketCipher : IDisposable  // one direction under one set of keys; no call allocates. Clear: the framing before the first NEWKEYS, which no list names
{   static PacketCipher Clear();  static (int Key, int Iv, int MacKey) SizesOf(SshCipherAlgorithm cipher, SshMacAlgorithm? mac);
    static PacketCipher Create(SshCipherAlgorithm cipher, SshMacAlgorithm? mac, ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> macKey);
    abstract int HeaderSize;  abstract int BlockSize;  abstract bool CountsLengthField;  abstract int TagSize;  // HeaderSize: the bytes ReadLength needs, 4 here, the first block where a cipher encrypts the length with the rest (part 9); then the table
    abstract uint ReadLength(uint sequenceNumber, Span<byte> header);  // once a packet; may decrypt the header in place
    abstract bool TryOpen(uint sequenceNumber, Span<byte> packet);  abstract void Seal(uint sequenceNumber, Span<byte> packet); }  // packet: from packet_length to the end of the tag, in place; false: the tag does not hold
sealed class PacketSealer : IDisposable  // the sending half of one direction: framing, padding, sequence number; starts in the clear at 0
{   const int PayloadOffset = 5, MaxOverhead = 136;  // where a payload stands in its packet, and what a packet has besides it at most: 5, 67 of padding, 64 of MAC
    PacketSealer();  uint SequenceNumber;  long Packets;  long Bytes;  void ChangeKeys(PacketCipher cipher, bool restartSequence);  // of the next packet; counts since the last change of keys, tags included; right after NEWKEYS was sealed, disposes the old cipher
    int Seal(Span<byte> packet, int payloadLength); }  // the payload stands at PayloadOffset; completes the packet around it, in place, and returns its size with the tag
sealed class PacketOpener : IDisposable  // the receiving half
{   PacketOpener(RemoteLimits limits, RemoteEndpoint? endpoint = null);  uint SequenceNumber;  long Packets;  long Bytes;
    bool TryOpen(Span<byte> buffer, out ReadOnlySpan<byte> payload, out int size);  void ChangeKeys(PacketCipher cipher, bool restartSequence); }  // ChangeKeys: right after NEWKEYS was opened; no byte behind it has been looked at
```
B1. The `buffer` of `TryOpen` starts with the next packet and holds a part of it or more than it. True: opened in place, `size` its bytes with the tag. False: `size` bytes have to be there before the next call, which starts with the same ones.
B2. A packet is judged in this order, each breach a `RemoteProtocolException`. (a) `packet_length` is from 6 (its padding length, one byte of payload, four of padding) to `MaxPacketLength` and fits the table's third column; this comes before
    `size` asks for more than the header, so before any buffer grows. The 16-byte minimum of RFC 4253 6 is not enforced: OpenSSH sends 12-byte packets under ChaCha20. (b) The tag or MAC holds, compared with
    `CryptographicOperations.FixedTimeEquals` where it is ours, before any byte behind the length is decrypted or used. (c) `padding_length` is from 4 to `packet_length - 2`, so a payload always has its type byte, and type 0 is refused.
B3. A sent packet is aligned the same way with at least 4 bytes of padding, written before it is sealed, from `RandomNumberGenerator`, drawn in batches and used once: the pooled buffer still holds what its last user left. A payload that starts
    with 50 or 61 is padded until `packet_length` is a multiple of 64, as OpenSSH does, because its length would otherwise tell that of a password. Test: a buffer filled with 0xA5 beforehand shows none of it in the opened packets.
B4. Tests: padding that leaves no payload, padding longer than the packet, one flipped bit in length, body and tag, for each cipher and in the clear; packets cut at every offset, and several in one buffer, NEWKEYS among them.

### Negotiation and key exchange (internal)
```csharp
sealed class SshIdentification(RemoteLimits limits, int maxLinesBefore, RemoteEndpoint? endpoint = null)  // reads a peer's identification out of what was received; the scripted server allows no line before it
{   static string Client;  // "SSH-2.0-Darkraise_" and the version of Darkraise.dll in digits and dots (RFC 4253 4.2 forbids a space or a hyphen there)
    bool TryRead(ReadOnlySpan<byte> received, out int consumed);  ReadOnlyMemory<byte> Line;  string? LastLine; }  // takes whole lines, true once it was among them; its bytes without the line end; the last line before it, escaped
enum ChaChaPlace { AsListed, BehindGcm, Absent }  // of ChaCha20 in the offer, T2
sealed record KexLists  // the names in a KEXINIT, in their order; languages are sent empty and not kept. Offer: X3; ForRekey: the same without the markers
{   required IReadOnlyList<string> KeyExchanges {init};  required IReadOnlyList<string> HostKeys {init};  required IReadOnlyList<string> CiphersToServer {init};  required IReadOnlyList<string> CiphersToClient {init};
    required IReadOnlyList<string> MacsToServer {init};  required IReadOnlyList<string> MacsToClient {init};  IReadOnlyList<string> CompressionToServer {init} = ["none"];  IReadOnlyList<string> CompressionToClient {init} = ["none"];
    static KexLists Offer(SshAlgorithms policy, IReadOnlyList<string> knownKeyTypes, ChaChaPlace chaCha);  KexLists ForRekey(); }
sealed class KexInit { ReadOnlyMemory<byte> Payload;  KexLists Lists;  bool FirstPacketFollows;  // Payload: from the type byte on, as H takes it. Create: a new random cookie each time
    static KexInit Create(KexLists lists, bool firstPacketFollows = false);  static KexInit Read(ReadOnlySpan<byte> payload, RemoteLimits limits, RemoteEndpoint? endpoint = null); }
sealed record KexAgreement  // the MACs are null under an AEAD cipher; GuessIsWrong: the first names of the two key exchange lists, or of the two host key lists, differ
{   required SshKeyExchangeAlgorithm KeyExchange {init};  required SshSignatureAlgorithm HostKey {init};  required SshCipherAlgorithm CipherToServer {init};  required SshCipherAlgorithm CipherToClient {init};
    SshMacAlgorithm? MacToServer {init};  SshMacAlgorithm? MacToClient {init};  bool GuessIsWrong {init}; }
static class KexNegotiation  // pure, and the same for both sides. IsStrict: both hold the standard marker (`kex-strict-c`, `kex-strict-s`), or both the older one (`…-v00@openssh.com`)
{   static KexAgreement Negotiate(KexLists client, KexLists server, RemoteEndpoint? endpoint = null);  static bool IsStrict(KexLists client, KexLists server); }
abstract class KeyExchangeMethod : IDisposable  // the client's half of one exchange. It owns the numbers 30 to 49, what stands in H between K_S and K, and how K is encoded; Dispose clears its secrets
{   static KeyExchangeMethod Create(SshKeyExchangeAlgorithm algorithm);  abstract HashAlgorithmName Hash;  abstract void Start(WireBuffer output);  // its first message
    abstract bool Receive(ReadOnlySpan<byte> payload, WireBuffer output, RemoteEndpoint? endpoint);  // one message of 30 to 49; what it leaves in output is sent next; true: done, and the rest is set
    ReadOnlyMemory<byte> HostKey;  ReadOnlyMemory<byte> Signature;  ReadOnlySpan<byte> HashFields;  ReadOnlySpan<byte> Secret; }  // K_S and the signature blob; `string Q_C, string Q_S`; K. The last two encoded, with their lengths
static class ExchangeHash { static byte[] Compute(HashAlgorithmName hash, ReadOnlySpan<byte> clientLine, ReadOnlySpan<byte> serverLine, ReadOnlySpan<byte> clientKexInit, ReadOnlySpan<byte> serverKexInit, ReadOnlySpan<byte> hostKey,
    ReadOnlySpan<byte> hashFields, ReadOnlySpan<byte> secret); }
static class KeyDerivation { static void Derive(HashAlgorithmName hash, ReadOnlySpan<byte> secret, ReadOnlySpan<byte> exchangeHash, ReadOnlySpan<byte> sessionId, char letter, Span<byte> key);
    static PacketCipher CreateCipher(KexAgreement agreement, bool toServer, HashAlgorithmName hash, ReadOnlySpan<byte> secret, ReadOnlySpan<byte> exchangeHash, ReadOnlySpan<byte> sessionId); }  // clears the keys it derived
```
X1. This side's line ends in CR LF; the lines it reads end in LF, a CR before it dropped. The first that starts with `SSH-` is the identification and goes on with `2.0-` or `1.99-`, else the exception quotes it. Each limit holds as soon as it is
    passed, whether or not the line has ended.
X2. `Modern` is written out, one literal list per kind, never read from an enum, because part 9 adds members it must not take; a test pins its names as text. Key exchanges, MACs and, for `HostKeys` and `UserKeys` each, the signature algorithms:
    all members, in the order the enums show them here. Ciphers: that order too where `KernelAcceleration.Aes` is true, else ChaCha20Poly1305 before the four AES ones.
X3. `Offer`. Host keys, as OpenSSH orders them: when the type of the policy's first algorithm is among the known types, or none is known, the policy's order; else the algorithms of the known types first and the rest after them, each group in the
    policy's order. `ssh-rsa` stands for both RSA algorithms; a type the policy does not allow is ignored. So the known key is shown, and an observer learns nothing about a host known by the preferred type (CVE-2020-14145). The key exchange list
    ends with `ext-info-c`, `kex-strict-c` and `kex-strict-c-v00@openssh.com`.
X4. `Negotiate` is RFC 4253 7.1: the first name of the client's list that the server's has too, for each kind, compression included, with one exception: in a direction whose cipher is an AEAD (GCM, ChaCha20) the MAC lists are not looked at
    (draft-miller-sshm-aes-gcm 2). Nothing in common is a `RemoteProtocolException` that names the kind, the direction and both lists. Test: the server of `offers.json` that shares no MAC with `Modern`.
X5. A message of the method out of its order or a second time, a wrong length, a point off its curve, a `TryDecapsulate` that says no and an all-zero X25519 result are `RemoteProtocolException`s.
X6. Where a peer's point, key or signature enters a BCL type, `CryptographicException`, `ArgumentException` and `PlatformNotSupportedException` all mean that its bytes were bad (Windows reports a point off the curve with the last one): in an
    exchange a `RemoteProtocolException`, in `Verify` false. Tests on every system: an off-curve point in the reply and in an ECDSA host key.

### The packet seam (internal): all that login and channels see of the transport
```csharp
interface ISshPacketLink
{   ReadOnlyMemory<byte> SessionId;  RemoteEndpoint Endpoint;  RemoteLimits Limits;  SshAlgorithms Algorithms;  ISimpleLogger? Logger;  TimeProvider Time;  SshServerExtensions Extensions;  // what EXT_INFO announced so far, replaced as a whole
    int MaxPayloadLength;  Task Closed;  // the length of the span TakePacket is given: 32,777, a CHANNEL_DATA of 32 KiB with its 9 bytes of header; completes when this side closed the link, else faults with the cause
    void Attach(ISshPacketHandler handler);  // the next packet, the next TakePacket and OnClosed are the new one's; allowed inside OnPacket; on a closed link it calls handler.OnClosed before it returns
    void RequestSend();  // at least one TakePacket that starts after this call follows it, once no key exchange is under way; from any thread; takes no lock, allocates nothing; does nothing on a closed link
    void Abort(RemoteException cause); }  // the peer broke a rule of the layer above: notes the cause if it is the first, starts the close (T12) and returns; from any thread; never calls the handler
interface ISshPacketHandler
{   bool OnPacket(ReadOnlySpan<byte> payload);  // on the receive loop, one at a time; must not block; the span is valid during the call only; false: a number this layer does not know
    int TakePacket(Span<byte> destination);  // on the send loop, while OnPacket may run on the other; writes the next payload and returns its length, 0 when none waits
    void OnClosed(RemoteException? cause); }  // once, after the last OnPacket and the last TakePacket have returned and before Closed completes; null when this side closed the link
sealed record SshServerExtensions  // later parts add members. Read takes an EXT_INFO: values are bytes, names it does not know are passed over (RFC 8308 2.5)
{   static SshServerExtensions None;  IReadOnlyList<string>? SignatureAlgorithms {init};  static SshServerExtensions Read(ReadOnlySpan<byte> payload, RemoteLimits limits, RemoteEndpoint? endpoint); }  // server-sig-algs; null: not announced
```
S1. (S1 to S3 bind `MemoryPacketLink` of part 4 too.) The send loop waits on an `AsyncSignal` that `RequestSend` sets, so a request made during a round starts another. `Attach` counts as one, and after its own NEWKEYS the loop pulls unasked.
S2. The link calls a handler with none of its own locks held, so a handler may take its locks in all three methods and call `RequestSend` and `Abort` under them. An exception that leaves a handler, or anything else on either loop, ends the
    connection: a `RemoteException` as the cause, any other inside a `RemoteProtocolException`. No loop ends without closing the link, so `Closed` always completes.
S3. A close and an `Attach` that meet are ordered by a lock, not held during the call, so exactly one delivers `OnClosed`, to the handler attached last. A replaced one gets nothing more, but a `TakePacket` running on it may outlast `Attach`.

### The transport (internal)
```csharp
sealed record SshTransportInfo { required string ServerIdentification {init};  required SshPublicKey HostKey {init};  required KexAgreement Agreement {init};  bool StrictKeyExchange {init}; }  // of the first exchange; the first is untrusted text
sealed class SshTransportOptions
{   required RemoteEndpoint Endpoint {init};  required IHostKeyVerifier HostKeyVerifier {init};  SshAlgorithms Algorithms {init} = Modern;  RemoteLimits Limits {init} = Default;  long RekeyAfterBytes {init} = 1 GiB;  TimeSpan RekeyAfter {init} = 1 h;
    TimeSpan RekeyTimeout {init} = 60 s;  TimeSpan KeepAliveInterval {init} = Zero (off);  int KeepAliveMaxUnanswered {init} = 3;  ISimpleLogger? Logger {init};  IProgress<RemoteProgress>? Progress {init};  TimeProvider Time {init} = System; }
sealed class SshTransport : ISshPacketLink, IAsyncDisposable  // ConnectAsync owns the stream, also when it throws; RequestRekey: one is made as soon as T7 allows it
{   static Task<SshTransport> ConnectAsync(Stream stream, SshTransportOptions options, RemoteDeadline deadline);  SshTransportInfo Info;  void RequestRekey(); }
```
T1. `ConnectAsync` returns when both sides' first NEWKEYS have passed. It registers on `deadline.Token`, aborts the half-made connection when that fires and disposes the registration before it returns; the token goes neither to the loops nor to
    the stream. So it returns a transport that neither the deadline nor the caller can end, or it throws, for that token what `Translate` makes of it, after the stream was closed and both loops have ended (T12). It sets `deadline.Phase` to, and
    reports, `Identification`, `KeyExchange` and `HostKeyVerification`.
T2. This side's identification leaves at once. Both lines enter `H` as the bytes on the wire, never as a string encoded again. When the stream ends before the server's, the `RemoteConnectionException` quotes `LastLine`: there a server says why
    it refuses. The verifier is then asked for its known key types, once per connection, and the KEXINIT leaves without waiting for the server's, but for one case: when ChaCha20 leads the policy's ciphers and is not the only one, it waits for
    it, at most 500 ms on `Time`. A server without strict key exchange then gets `ChaChaPlace.Absent`; when nothing came in time, `BehindGcm`: it moves
    behind the last GCM cipher and stays in front of counter mode, so that an old server picks AES-GCM, while a Dropbear, which shares no MAC for counter mode with `Modern`, is not lost. Tests: an old peer whose KEXINIT comes after 600 ms connects with
    AES-GCM, one with the lists of `dropbear-2026.94` in `offers.json` with ChaCha20.
T3. One receive loop reads into one pooled buffer (132 KiB, grown only for a declared packet that needs more), opens packets in place and calls `OnPacket` synchronously. It never awaits the socket for sending. One send loop owns the sealer. A
    round fills one output buffer of 132 KiB, room for four full packets, and writes and flushes it in one go: before each packet the transport's own come first (key exchange, DISCONNECT, owed replies, keep-alive), then `TakePacket`, until it
    returns 0 or a full packet no longer fits. Any message but a CHANNEL_DATA has at most 32,768 bytes of payload (RFC 4253 6.1): one that would be longer fails its caller with an `ArgumentException` before it is queued.
T4. The first exchange and every later one run through the same code, but what the first settles holds for the connection: the session id, the accepted host key, the lists, which a rekey sends again without the markers and without T2's wait, and
    strict or not. What the peer may send depends on where its side of an exchange stands; anything else ends the connection and reaches neither `Extensions` nor a handler.
- Until its first NEWKEYS nothing is authenticated: KEXINIT, the messages of the method and NEWKEYS, each once and in that order, and DISCONNECT. Without strict key exchange IGNORE, DEBUG and UNIMPLEMENTED are dropped. 6, 7, 192 and every number
  from 50 up are refused, strict or not (CVE-2023-46445).
- In a rekey, from its KEXINIT to its NEWKEYS: the same messages, and IGNORE, DEBUG and UNIMPLEMENTED. What arrives between this side's KEXINIT and the peer's was under way and is delivered.
- A guess: when the peer's first_kex_packet_follows is true and `GuessIsWrong`, exactly one packet is dropped, which still counts in the sequence number.
- Strict: the server's KEXINIT was its first packet; IGNORE, DEBUG and UNIMPLEMENTED before its first NEWKEYS end the connection as well; the send sequence number restarts at zero after every NEWKEYS this side sends, the receive one after every
  NEWKEYS it receives, rekeys included. A marker that is there or missing in a later KEXINIT means nothing, for OpenSSH leaves it out of those. ChaCha20 agreed without strict key exchange ends the connection (CVE-2023-48795). Test: a peer whose
  second KEXINIT has none stays strict, under ChaCha20.
T5. The host key: its type is that of the agreed algorithm, the signature over `H` verifies, an RSA key has at least `MinimumRsaKeySize` bits, each else a `RemoteProtocolException`; only then is the verifier asked, before this side's NEWKEYS.
    While an answer is awaited, here and for the known key types, the deadline is paused and the loop reads on, raw, until its buffer is full: the buffer does not grow for this, no packet is opened, and the read that is pending when the answer
    comes is the loop's next read. When the server closes, the stream fails or the caller cancels, the verifier's token is cancelled and the connect fails at once, for a close with a `RemoteConnectionException` of phase `HostKeyVerification`.
    Nothing but a returned `Accept` goes on: any other answer is an `SshHostKeyException` without a status, and what the verifier throws comes out unchanged. Test: a peer that sends without pause meanwhile makes the buffer grow no further.
T6. At a rekey the verifier is not asked again. The signature is verified as before, and `K_S` must equal the accepted blob byte for byte before this side sends NEWKEYS and before a packet under the new keys is opened (the line gate 19 asks for
    there); another key is an `SshHostKeyException` that carries it.
T7. A rekey starts at `RekeyAfterBytes` or 2^31 packets in either direction, at `RekeyAfter`, on request, and when the peer asks. This side starts none before USERAUTH_SUCCESS was delivered (`OnPacket` returned true for a 52), because OpenSSH
    ends a connection that asks for a second exchange during the login; one the peer starts is answered at any time. From this side's KEXINIT to its NEWKEYS only key exchange messages, DISCONNECT and UNIMPLEMENTED are sent; `TakePacket` is not
    called, every other owed reply waits. `RekeyTimeout` runs from the moment the exchange is due, not from the KEXINIT on the wire, because a peer that does not read never lets it leave: past it a `RemoteTimeoutException` of phase `Rekeying`.
T8. After the first NEWKEYS the transport keeps the numbers 1 to 4, 7, 20, 21, 30 to 49, 192 and 193; 6 and 50 to 127 go to the handler, and while none is attached they end the connection, because no server speaks first. IGNORE, DEBUG and PONG
    are dropped, UNIMPLEMENTED is logged. An EXT_INFO before USERAUTH_SUCCESS replaces `Extensions` (RFC 8308 2.4), a later one is dropped. 20 outside an exchange starts one, 21 and 30 to 49 outside one end the connection. Any other number, and
    one for which `OnPacket` returned false, is answered with UNIMPLEMENTED and the sequence number of its packet. A PING (`ping@openssh.com`) is answered with its data in a PONG after USERAUTH_SUCCESS, outside an exchange, while the PONG fits
    T3's 32,768 bytes and the PONGs owed hold at most 64 KiB, this one included; any other is dropped, as OpenSSH does. A reply more than `MaxPendingReplies` owed is that limit passed.
T9. Keep-alive runs from the delivery of USERAUTH_SUCCESS: a server must end a connection that sends a global request earlier (RFC 4252 6). It rests while an exchange is under way, which `RekeyTimeout` bounds. The first interval with nothing
    received sends the global request `keepalive@openssh.com` that wants a reply; each further one counts one unanswered, logged as a warning, and sends another unless one still waits to leave. It counts whether or not the request could be
    written, so that a peer that stopped reading is found too. Anything received sets the count to zero; the interval that brings it to `KeepAliveMaxUnanswered` ends the connection with a `RemoteTimeoutException` of phase `KeepAlive`. Test: a
    password callback that waits ten intervals sends nothing and succeeds.
T10. Answers to global requests come in order and carry no name. As the send loop seals a GLOBAL_REQUEST that wants one, its own or the handler's, it notes whose it is and the packet's sequence number, before the packet is written. 81 and 82
     take the oldest note and stop here when it is the transport's own; an UNIMPLEMENTED that names a noted packet is its refusal, which the handler gets as an 82; an answer without a note is dropped.
T11. The peer's DISCONNECT is a `RemoteConnectionException` with its code and escaped text, the only two fields read: a missing language or bytes after it are no error. It is transient but for the codes 1, 2, 3, 5, 7, 8, 9, 13, 14 and 15. The
     end of the stream is a transient one. `Phase` is the deadline's while `ConnectAsync` runs, then `Authentication` until the user is logged in, null afterwards.
T12. Closing happens once, for the first of `DisposeAsync`, `Abort`, a loop that fails, a DISCONNECT and the end of the stream. From then on no `TakePacket` starts. The write under way and one DISCONNECT behind it (`CodeToSend` of a
     `RemoteProtocolException`, 9 for a `RemoteHostKeyException`, else 11; a fixed text, never the exception's; none after the peer's own or an end of stream) get one second together on `Time`, because the peer of a breach or a timeout may not
     read. Then the stream is disposed with `DisposeAsync`, on every path: a route that made a jump connection of its own ends it with its stream. This ends both loops; one whose stream ignores it for another second is left behind, its buffer
     never returned to the pool, because the pending call may still use it. A write that fails is not yet the cause: the receive loop reads on within that second, and the DISCONNECT, the end or the breach it finds is the cause; only when it
     finds none, the write's error in a transient `RemoteConnectionException`. A `RemoteException` the stream throws is the cause unchanged. Then comes `OnClosed`, then `Closed`. `DisposeAsync` never throws; another call waits for the same end.
T13. After warm-up one packet each way allocates nothing (R7(b)), under AES-GCM and under ChaCha20.
T14. Both parts log what the README's diagnostics section lists, at its levels and nothing else, each line where it is seen. The transport: connected, and closed with its cause (Information); a passed `Limit`, an unanswered keep-alive (Warning);
     identification, key exchange, the wait for the verifier, a rekey (Debug); each packet's type and length on the wire, never the payload's, which would be a password's (Trace, built only when enabled). The routes: resolve and connect. The
     verifier: a key it could not store (Warning). The login: each attempt (Debug), authenticated (Information). The multiplexer: a channel opened or closed, a window that reached zero (Debug).
T15. No continuation of a caller runs on a loop, in both parts: every `TaskCompletionSource` is made with `RunContinuationsAsynchronously` and every value-task source sets that property, whose default is false; else `await shell.Completion;
     await connection.DisposeAsync();` waits on the receive loop for the receive loop. A task the module makes fault (`Closed`, `Completion`) has its exception observed as it is set, for nobody may be awaiting it.
T16. Ephemeral keys, `K` and derived keys are cleared on every path, and both loops clear their buffers before they return them to the pool. A kernel's `Dispose` must not overlap a call of it (a cipher would go on under a key of zeros), so
     ciphers and the exchange under way are disposed by the loop that uses them, or once both loops have ended; those of a loop left behind (T12) are left with it.

## `Darkraise.Remote.Ssh.KnownHosts`
```csharp
public sealed class KnownHostsFile  // one file in OpenSSH's format, read again on each use; Path is absolute
{   KnownHostsFile(string path, RemoteLimits? limits = null);  string Path;
    static string DefaultPath;  // ~/.ssh/known_hosts from GetFolderPath(UserProfile, DoNotVerify), always absolute; without a home directory an InvalidOperationException, never a file in the current directory
    Task<HostKeyStatus> LookupAsync(RemoteEndpoint endpoint, SshPublicKey key, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SshPublicKey>> GetKeysAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken = default);  // those of the host's own lines
    Task AddAsync(RemoteEndpoint endpoint, SshPublicKey key, bool hashHost, CancellationToken cancellationToken = default);  // replaces the host's keys of that type
    Task<int> RemoveAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken = default); }  // how many of the host's own lines
public sealed record HostKeyPrompt(HostKeyContext Context, HostKeyStatus Status, IReadOnlyList<SshPublicKey> KnownKeys);  // Unknown or Changed; all keys of the host's own lines, none for Unknown
public enum HostKeyAnswer { Reject, AcceptOnce, AcceptAndRemember }  public sealed record KnownHostsWriteFailure(HostKeyContext Context, Exception Exception);
public sealed class KnownHostsVerifier : IHostKeyVerifier  // no file: an accepted key is stored nowhere; no prompt: unknown and changed keys are rejected
{   KnownHostsVerifier(KnownHostsFile? file, Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? prompt = null);  bool HashNewHosts {init};  ISimpleLogger? Logger {init};
    Action<KnownHostsWriteFailure>? WriteFailed {init};  // before the connect goes on as accepted once
    IReadOnlyList<KnownHostsFile> ReadOnlyFiles {init}; }  // by default, on Unix, /etc/ssh/ssh_known_hosts and /etc/ssh/ssh_known_hosts2, so that an administrator's @revoked line holds; on Windows none, for any user can create %ProgramData%\ssh. Tests always set it
```
K1. Matching. Host patterns: comma lists, `*` and `?`, `!` negation, `[host]:port`, hashed `|1|salt|hash` in base64: HMAC-SHA1 of the name under 20 random bytes. The name is `host` for port 22, else `[host]:port`; a `@revoked` line is matched
    against the bare host too, so it holds on every port. ASCII letters are lowered on both sides, also before hashing; a literal is matched in its canonical form (`Address`). A line covers a host when one of its patterns matches and none of its
    negated ones does. A `#` starts a comment only where the line starts; behind a marker it belongs to the patterns. A `@cert-authority` line is kept, and a host covered only by one is unknown. A line with another marker, or one the module cannot read (its written type is not its blob's, say), is kept and never matches.
K2. Status. The verifier's one answer covers every file (`LookupAsync` gives the same for its one), and no walk stops at the first match. It compares keys, not types, over the host's own lines, those without a marker, in this order. `Revoked`: a
    `@revoked` line that covers the host holds the offered key; it is rejected without asking. `Trusted`: one of the host's own lines holds it. `Changed`: the host has lines of its own and none holds it, whatever the types, because the transport
    asked for the known types first: a server that shows an Ed25519 key for a host known by its RSA key has changed, as in OpenSSH. `Unknown`: the host has no line of its own. The documentation of `HostKeyPrompt` says that `Changed` is what an
    attack looks like and must not be shown as a first contact. Tests: a file with only the RSA key and a server that offers only Ed25519; trusted in the user's file and revoked in a read-only one; revoked without a port and connected on 2222.
K3. For every no the verifier throws the `SshHostKeyException` itself, with the status it found and, for a revoked key, file and line in the message.
K4. A file that does not exist holds nothing. One that exists and cannot be read to its end, or that passes `MaxKnownHostsFileLength` or `MaxKnownHostsLineLength`, never makes a host unknown: the methods of `KnownHostsFile` throw what the file
    system threw, or a `RemoteException`, not transient, that names the limit, and `VerifyAsync` an `SshHostKeyException` with that inside, whose message names the file and the exception's type. `GetKnownKeyTypesAsync` answers with none then: there is no key yet that the exception could carry.
K5. Two connects that the same host offers the same key, through one verifier, ask once: the first asks under its own token, the others wait, each under its own, and take its answer. When the first ends without one (cancelled, its server gone,
    an exception from the prompt), that end stays its own and the next one waiting asks. A different key asks again. So an application makes one verifier for all its connections; the documentation and the README's sample say so.
    An answer that accepts holds for the status that was shown: the verifier judges once more before it acts on it, and when the status has changed meanwhile it asks again, with the new one. Test: a first contact that another program stores
    under another key while the question is open is asked again as `Changed`.
K6. Writes. A write re-reads the file and replaces it atomically, keeping every line it does not change byte for byte, line ends included. Writes to one file take turns in the process, one gate per full path, and read the file inside it. The
    path is resolved through symbolic links first (`ResolveLinkTarget(returnFinalTarget: true)`), since a rename over a link would cut the user off from the file it names. The temporary file is made new beside the real one, mode 0600 until it
    takes the old file's mode, flushed, and renamed over it. A new file is 0600, a new `~/.ssh` 0700. Right before the rename the file is read once more: when it is not what the edit was made from, another program has written to it, and the
    edit starts again from the new content, five times at most, then it is an `IOException` (no program that writes this file takes a lock, so a gap of microseconds stays; documented). On Unix a path under `/dev/` is refused before anything
    is made, or root would replace `/dev/null` by a file; on Windows the file is opened for writing first, so that access rules which forbid it hold.
K7. After `AddAsync` the host's other keys of that type are no longer trusted for it, and no other host's answer has changed: a line that names this host alone is replaced, in a list its name is taken out, and a line that covers it by a wildcard
    gets `,!name` appended; an entry already there is not written again. `RemoveAsync` does the same to all the host's own lines. Marker lines never change. A failed write leaves the connection accepted once, is logged and calls `WriteFailed`.
