# Part 9 contract: the Legacy profile (R20)

**Where this comes from.** The contract of the draft (branch `feat/remote-drafts`, 2026-12-23), amended on 2026-12-26 after the draft was read against today's tree (`evidence/draft-*.md`). A builder reads the head, the table of the
profile and the rules that the phase names, not the whole file. Amended rules carry **(amended)**: 2, 3, 4, 6, 7, 7a, 13, 21, 22, 23, 24, 26 and 27; the draft does what they said before, and the phase that has the rule mends it. Rule 28
is **(new)**. The words "Tests:" and "Tests of parts 3 and 4 that turn red" tell what the draft brings; what is still missing stands in `gaps.md`. The work packages and the questions for the owner of the draft's contract are gone: `plan.md` has them.

Built on `contract-transport.md` (part 3) and `contract-login.md` (part 4) in `docs/dforge/work/2026-12-23-0110-remote-ssh`, whose first sections, notation and path letters hold here, and on parts 5 to 7, whose contracts are `contract.md`
in `docs/dforge/work/2026-12-23-1930-remote-` with `sftp`, `forwarding` and `telnet` behind it, and on part 8 as it was built, `docs/dforge/work/2026-12-25-2315-remote-certificates/contract.md`. `R/` is `src/Darkraise/Remote/`, `T/` is `tests/Darkraise.Core.Tests/Remote/`, `D/` is `tests/Darkraise.Remote.Testing/`, `Z/` is `tests/Darkraise.Imaging.Testing/Fuzzing/`. Their rules are cited by letter and number or by part (part 6, rule 34), this part's own by number alone. "gains" shows only
what a type of an earlier part gets; what no line here changes stays as it is. (run) marks what was tried on this host: a throwaway loopback server spoke every algorithm of the table to OpenSSH 10.6p2's client, and part 2's kernel was timed
on .NET 10.0.16. What is said of a server was read in its release source or its maker's documentation; for RouterOS, in measurements that its users published in the maker's forum.

## What the profile holds
```csharp
public enum SshKeyExchangeAlgorithm { …, DiffieHellmanGroup16Sha512, DiffieHellmanGroup18Sha512, DiffieHellmanGroup14Sha256, DiffieHellmanGroupExchangeSha256, DiffieHellmanGroup14Sha1 }  // Ssh.Transport; new members stand at the end
public enum SshMacAlgorithm { …, HmacSha1Etm, HmacSha512, HmacSha256, HmacSha1 }  public enum SshSignatureAlgorithm { …, RsaSha1 }  // the second in Ssh.Keys
public sealed record SshAlgorithms  // gains. Legacy: Modern's KeyExchanges and Macs, each followed by the members above in this order; its HostKeys and UserKeys, each followed by RsaSha1; its Ciphers; MinimumRsaKeySize 1,024
{   static SshAlgorithms Legacy;  internal static bool IsLegacy(SshKeyExchangeAlgorithm algorithm);  internal static bool IsLegacy(SshMacAlgorithm algorithm);  internal static bool IsLegacy(SshSignatureAlgorithm algorithm); }  // in Legacy and not in Modern
```
`Legacy` is made from `Modern`'s lists, so what part 8 adds to them is in it too, and stands below them in the file, because static fields run in the order of the text. No other policy, and no list left null, ever has one of these members.

| Member | Wire name | Who needs it | Proved in CI on |
|---|---|---|---|
| `DiffieHellmanGroup16Sha512` | `diffie-hellman-group16-sha512` (RFC 8268) | servers without elliptic curves, by build or by policy; the spec names it | `openssh-8.9` |
| `DiffieHellmanGroup18Sha512` | `diffie-hellman-group18-sha512` | the same | `openssh-8.9` |
| `DiffieHellmanGroup14Sha256` | `diffie-hellman-group14-sha256` | the same | `openssh-8.9`, `dropbear-2026.94` |
| `DiffieHellmanGroupExchangeSha256` | `diffie-hellman-group-exchange-sha256` (RFC 4419) | RouterOS 6 with `strong-crypto=yes` and RHEL 6 set up by Mozilla's guide offer nothing else | `openssh-8.9` |
| `DiffieHellmanGroup14Sha1` | `diffie-hellman-group14-sha1` (RFC 4253) | Cisco IOS with counter mode (15.4(2)T, 15.2(1)SY and later), older Nexus releases, OpenSSH before 5.7, Dropbear before 2013.61 | `dropbear-2013.60` |
| `HmacSha1Etm` | `hmac-sha1-etm@openssh.com` | no server seen; the spec puts it here, and it is part 3's encrypt-then-MAC with another hash | both OpenSSH |
| `HmacSha512` | `hmac-sha2-512` (RFC 6668) | RHEL 6 set up by Mozilla's guide and OpenSSH 5.9 to 6.1: the strongest they have | both OpenSSH |
| `HmacSha256` | `hmac-sha2-256` (RFC 6668) | RouterOS 6 with `strong-crypto=yes` and Dropbear since 2020.79 have no better one | all but `dropbear-2013.60` |
| `HmacSha1` | `hmac-sha1` (RFC 4253) | Nexus 5000 and 6000 have no other; Cisco IOS 15 has it and its 96-bit cut | all but `dropbear-2026.94` |
| `RsaSha1` | `ssh-rsa` | the same devices, Nexus 5000 and 6000 with their newest releases too; at login OpenSSH before 7.2 | `dropbear-2013.60` |

Not in it. Closed as before: CBC, 3DES, RC4, DSA, MD5, compression, and the 1,024-bit group 1. Not needed, because every server seen with one also has something of the table: `diffie-hellman-group-exchange-sha1`, groups 15 and 17,
`hmac-sha1-96`, UMAC, RIPEMD-160. Also left out: `ssh-rsa` in certificates, the old group exchange request (message 30), a table of server versions and their faults.

## Choosing it, and seeing it
```csharp
public enum SshAlgorithmKind { KeyExchange, HostKey, Cipher, Mac, Compression }  // Ssh.Transport, like the next; the order in which X4 looks at them
public sealed class SshAlgorithmException : RemoteProtocolException  // rule 3; CodeToSend 3. Both lists: of Kind, copied, without the markers of X3; of the direction that failed, to the server when both did
{   internal SshAlgorithmException(string message, SshAlgorithmKind kind, IReadOnlyList<string> clientAlgorithms, IReadOnlyList<string> serverAlgorithms, bool legacyWouldHelp, RemoteEndpoint? endpoint);
    SshAlgorithmKind Kind;  IReadOnlyList<string> ClientAlgorithms;  IReadOnlyList<string> ServerAlgorithms;  bool LegacyWouldHelp; }  // ServerAlgorithms: printable ASCII (L7) but untrusted, for nobody has vouched for the server yet; the last: rule 4
public sealed class SshAuthenticationException { bool LegacyMightHelp {internal init}; }  // gains; rule 21
public sealed class SshConnectionInfo { IReadOnlyList<string> LegacyAlgorithms;  bool UsesLegacy; }  // gains; rule 6. The first: the names of the first exchange's agreement and what the accepted login signed with, each once. The second: something in use is there by the profile alone
sealed record KexAgreement { IReadOnlyList<string> LegacyAlgorithms; }  // gains, computed: the names of key exchange, host key, MAC to the server, and MAC to the client when it is another, as far as IsLegacy is true
static class KexNegotiation { static bool Reaches(SshAlgorithms policy, KexLists server);  static bool NeedsLegacy(KexLists server); }  // gains. The first: whether Offer(policy, [], PlaceFor(policy, server)) has something of every kind in common with the
    // server, where ChaCha20 without strict key exchange does not count; the second: Legacy reaches it and Modern does not. Negotiate and they share one private function that says what failed and throws nothing, so that neither builds the other's exception
enum ChaChaPlace { …, BehindCtr }  // gains: behind the last cipher in counter mode
sealed record KexLists { static bool WaitsForServer(SshAlgorithms policy);  static ChaChaPlace PlaceFor(SshAlgorithms policy, KexLists? server);  static bool IsMarker(string name); }  // gains; rule 2; the last was private
interface ISshPacketLink { IReadOnlyList<string> HostKeyAlgorithms => []; }  // gains: the host key names of the server's first KEXINIT, for rule 21. No part of Extensions, which T8 replaces as a whole
```
1. One connection gets the profile through `SshConnectionOptions.Algorithms` and in no other way: no switch for the process, and no second attempt of the module's own with another profile. A single name can come back through the user's
   `ssh_config` alone (rule 7).
2. In every list `Modern`'s part stands first, so a server that has both gets the connection it would have got under `Modern`. Two things are to be said of that.
   (a) X3 moves the known key types to the front, each with its algorithms in the profile's order: a host known by its RSA key alone shows that key, signed with SHA-1 when it can do no better. Else `ssh-rsa` is the last of the plain names, and
   part 8's rule 20 puts behind it the certificate names that no verifier asked for.
   (b) ChaCha20 stands in front of counter mode. A server that has both, but neither GCM nor strict key exchange, would take it and be refused (T4): every Dropbear from 2020.79 to 2022.83, which `Modern` cannot reach either. So the wait and
   the place of T2 come from two pure functions, by which `Modern` behaves as before. `WaitsForServer`: ChaCha20 leads the policy's ciphers and is not the only one (T2), or `Macs` has a member for which `IsLegacy` is true and a cipher in
   counter mode stands behind ChaCha20. `PlaceFor` with the server's lists: `AsListed` when the policy does not wait or the server has strict key exchange, else `Absent`; with null, when nothing came within T2's 500 ms: `AsListed` when the
   policy does not wait, `BehindCtr` when it has such a MAC and such a cipher, else `BehindGcm`. The wait costs next to nothing: the server's KEXINIT comes right behind its identification, and this side's next message needs it anyway. Tests,
   with `CiphersFor(true)` and `CiphersFor(false)`: the lists of Dropbear 2022.83 (key exchange `curve25519-sha256`, host keys `ssh-ed25519`, ciphers `chacha20-poly1305@openssh.com, aes128-ctr, aes256-ctr`, MACs `hmac-sha1, hmac-sha2-256`, no
   marker) connect with `aes256-ctr` and `hmac-sha2-256`, the KEXINIT sent at once and after 600 ms (`KexInitDelay`, a manual clock); those of `dropbear-2026.94` get ChaCha20 when it comes at once.
   **(amended)** (c) When the KEXINIT of such an up-to-date server comes after the 500 ms, it gets `aes256-ctr` with `hmac-sha2-256` under this profile, and the Warning of rule 6 with it, where `Modern` gives ChaCha20 late or not. A slow line does it, and so can
   somebody on the path. The connection is sound. The code stays; the remarks of `Legacy` and the README say it, and a row pins it.
3. `SshAlgorithmException` is thrown when a kind has nothing in common (X4, a direction of compression included), when ChaCha20 was agreed on without strict key exchange (T4; kind `Cipher`), and when the host's RSA key has fewer bits than
   `MinimumRsaKeySize` (T5, whichever algorithm it signs with; kind `HostKey`; the message has both sizes). All of it comes before the verifier is asked. A rekey that finds nothing in common ends the connection with it.
   **(amended)** Its message ends in what a person can do. One function chooses the ending, from what `Negotiate`, `NeedsLegacy` and `Prove` know:

   | When | The message ends in |
   |---|---|
   | `LegacyWouldHelp`, and `Legacy` would agree on names that `Modern` does not hold | "It needs what only SshAlgorithms.Legacy allows: " and those names, which are also what a user's `ssh_config` has to add (rule 7) |
   | `LegacyWouldHelp`, and there is no such name: the order of the ciphers alone (rule 4) | "SshAlgorithms.Legacy reaches it, with a cipher in counter mode and nothing old", and that a `Ciphers` line without `chacha20-poly1305@openssh.com` does the same |
   | `LegacyWouldHelp` for a host key of 1,024 to 2,047 bits | both sizes, that only `SshAlgorithms.Legacy` allows so short a key, and `RequiredRSASize` with the key's size, which is the line of an `ssh_config` |
   | the host's RSA key has fewer than 1,024 bits (rule 23) | its size, that no profile takes it, and that the device needs a new key |
   | only the system's refusal of SHA-1 stands in the way (rules 4, 24) | that the policy of this system allows no signature with SHA-1, which is all the server has |
   | no profile reaches the server for another reason | "No profile of this module reaches it: " and the first kind in which `Legacy` has nothing in common with it, so that the owner of a router with CBC alone reads of its ciphers and not of its key exchange |
   | `Modern` would do | nothing is added, the two lists say it |

   **(Verify)** The names in the first row are those that the connection's own policy did not offer. Where none is left: the second row's ending without "and nothing old" when ChaCha20 without strict key exchange was refused, else nothing is added, because the two lists show it. That a `Ciphers` line without ChaCha20 does the same is said only where the rest of the policy then agrees with the server.
   A server's names are escaped as before.
4. `LegacyWouldHelp` is what `NeedsLegacy` says of the server's KEXINIT: `Legacy` reaches the server and `Modern` does not, whatever policy the connection had. For a short key it is whether the key has fewer bits than
   `Modern.MinimumRsaKeySize`; one below 1,024 bits, which no profile takes, has failed in `FromBlob` (H1). It speaks of the whole of `Legacy` and of the negotiation
   alone: the host key, its size when it was not seen yet, and the login can still fail. For a connection that had `Legacy` it comes out false, since its offer was the same, unless the server's KEXINIT came after T2's 500 ms and ChaCha20 stood
   elsewhere for that. Tests: the lists of rule 2 give, under `Modern`, `Cipher` with `CiphersFor(true)` and `Mac` with `CiphersFor(false)`, and true in both; a server that has ChaCha20 alone and no strict key exchange gives false.
   **(amended)** It is false, too, when `ssh-rsa` is all that the server's host key can sign with and this system makes no such signatures (rule 24): the profile does not help there, and the message says that the system's policy stands in the way. The system is
   asked only when all else says true. The remarks say that `Legacy` may reach a server by the order of its ciphers alone and then use nothing old: ChaCha20 beside counter mode, without GCM and strict key exchange, on a processor with AES instructions.
5. At that moment the server has proved nothing: anyone on the path can send such a list and hope that the user gives in. So the module does not decide, and the README says what an application does: ask a person, keep the answer with the
   host, and treat a host that has connected under `Modern` before and now "needs" `Legacy` like one with a changed host key. `Endpoint` names the host it is about, for a jump host that one (part 6, rule 15).
6. `LegacyAlgorithms` names what the first key exchange chose and only `Legacy` holds; it is empty when everything in use is in `Modern`. Right behind T14's "connected" goes one Warning when it is not empty or the host's RSA key has fewer than
   2,048 bits: `<endpoint>: in use for an old server: diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1, an RSA host key of 1039 bits`, with what applies. What the policy allows and the connection does not use is not logged.
   **(amended)** A connection that uses what is weak says so to the application, and not to the log alone. `LegacyAlgorithms` also has `ssh-rsa` when the login that the server accepted was signed with it, whatever the host signed with. `UsesLegacy` is true when that list is
   not empty, or when the host's RSA key, or the RSA key that logged in, has fewer bits than `Modern.MinimumRsaKeySize`: the one thing an application asks to show a mark. A later exchange that agrees on such a name that was not said before writes the Warning once
   more with the names that are new; `Info` stays that of the first exchange, and its documentation says so. The `Info` of a hop is not reachable; the Warning names the hop, and the README says it.
   **(Verify)** The RSA key of the authority in `Info.HostCertificate` counts like the host's, in `UsesLegacy` and in the Warning ("a certificate authority's RSA key of 1024 bits"); one that the host was not accepted by does not.
7. Part 6's resolver knows the new names, for they stand in the tables of X2 and of `SshSignatureAlgorithms`. A name for which `IsLegacy` is true is applied like any other where a directive in a file of the user writes it out, since that
   file makes the exception for that host; what stands in the system-wide file goes by rule 7a. A pattern never stands for one (part 6, rule 34): the resolver leaves these names out of the `all` that it gives `ConfigurationValues.Assemble`.
   A `RequiredRSASize` from 1,024 to 2,047 is applied, in place of rule 34's 2,048; one below that is 1,024 and reported as rule 34 does. Each directive that brings such a name or such a size into effect is one Warning on the resolver's
   `Logger`, with the file, the line and the names, and no entry of `NotApplied`. In `CASignatureAlgorithms` (part 8, rule 41a) such a name counts as one the table lacks: dropped and reported. Nothing more is read into the file: a host that
   also needs a MAC which the file does not name ends in rule 3, and the person is asked. Tests: `HostKeyAlgorithms +ssh-rsa` gives the member and one Warning; `HostKeyAlgorithms *` and `PubkeyAcceptedAlgorithms +ssh-*` give neither;
   `CASignatureAlgorithms +ssh-rsa` gives no more than the eight; part 6's tests that take a name of this profile for an unknown one use `hmac-md5` or `diffie-hellman-group1-sha1` instead.
   **(amended)** A file with which `ssh` reaches an old device often names less than this module needs, because `ssh` has `hmac-sha1`, `hmac-sha2-256` and three of the key exchanges in its own defaults. That connect ends in rule 3, whose message names what is missing;
   the README shows the block of an old device whole, with `KexAlgorithms`, `HostKeyAlgorithms`, `PubkeyAcceptedAlgorithms`, `MACs` and `RequiredRSASize`.
7a. What only `Legacy` holds comes in through a file of the user alone. A name for which `IsLegacy` is true, and a `RequiredRSASize` under 2,048, that stands in the system-wide `ssh_config`, or in a file which that one includes, allows
    nothing: nobody who uses the application made that exception. The name counts as one the module does not have; the line is in `SshResolvedHost.NotApplied` with its reason and logged once as a Warning that says how the user gets the same
    (the line in the user's own file) and that the application can choose `SshAlgorithms.Legacy`. Everything else of the system's line is applied as rule 7 says, and a list that would be empty without the name leaves the module's default in
    force, never an empty list. "A file of the user" is one that the application passed to `SshConfiguration` as the user's, or that such a file includes. OpenSSH makes no such difference, so `ssh` may reach an old server that the resolver
    then refuses with an `SshAlgorithmException`.
    **(amended)** The policy that RHEL 8 to 10 and Fedora ship as a part of the system's file names some of these for every host, in plain lists (`hmac-sha1`, `hmac-sha2-256`, `diffie-hellman-group14-sha256` and more). A Warning about each host on each such system would say
    nothing. So the entry of `NotApplied` stays for every such line, and the Warning comes only where somebody meant the exception: the line adds the name with `+` or `^`, or nothing else is left of it, or it is a `RequiredRSASize`. It advises that one name under a `Host`
    block of the user's own file, never the line as it stands, which would allow all of it for every host.
8. No list of the KEXINIT passes 20 names or 1,300 bytes, markers included: Dropbear 2019.78 and older look at no more than 20 names and find no match at all in a longer text. The longest is the host key list: with part 8, 17 names and
   471 bytes (key exchange 14 and 333, MACs 6 and 123). A test counts all of them under `Legacy`.

## Key exchange
```csharp
sealed class DiffieHellmanGroup  // Cryptography; gains. Big-endian, leading zeros allowed; false unless the modulus is odd and has 2,048 to 8,192 bits and 1 < generator < modulus - 1. PrivateKeySize is then ModulusSize; PublicKey raises the
{   static bool TryCreate(ReadOnlySpan<byte> modulus, ReadOnlySpan<byte> generator, [NotNullWhen(true)] out DiffieHellmanGroup? group); }  // group's own generator, 2 in the three fixed groups
sealed class DiffieHellmanExchange(DiffieHellmanGroup group, HashAlgorithmName hash) : KeyExchangeMethod;  // Ssh.Transport, like the next two; KeyExchangeMethod.Create makes both
sealed class GroupExchange(HashAlgorithmName hash) : KeyExchangeMethod  // the numbers 32 to 34 are its own constants
{   const int MinimumBits = 2048, PreferredBits = 3072, MaximumBits = 8192;  static DiffieHellmanGroup ReadGroup(ReadOnlySpan<byte> message, RemoteEndpoint? endpoint = null); }  // message 31 whole, with its number; rule 11
readonly ref struct DiffieHellmanReply  // 31 of a fixed group, 33 of a group exchange: the number, then string K_S, mpint f, string signature. Neither reader raises to a power: the fuzz target enters there
{   ReadOnlySpan<byte> HostKey;  ReadOnlySpan<byte> PublicValue;  ReadOnlySpan<byte> Signature;  static DiffieHellmanReply Read(ReadOnlySpan<byte> message, RemoteEndpoint? endpoint = null); }
```
`TryAgree` is false, and the secret cleared, also unless 1 < K < p - 1 (RFC 4419 3). K is secret and already below p: it is compared whole with 0, 1 and p - 1 by `CryptographicOperations.FixedTimeEquals`, the three results joined with `|`,
never by `SequenceCompareTo`, which is for the public f.

9. Fixed groups (RFC 4253 8). To the server 30, mpint e; from it 31, string K_S, mpint f, string signature. `HashFields` is mpint e, mpint f; K is an mpint; the hash is SHA-512 for groups 16 and 18, SHA-256 or SHA-1 for group 14, so `H` and
   the session id have 64, 32 or 20 bytes (run). f is refused unless 1 < f < p - 1 (RFC 8268 4; the kernel does it), as X5 says. A number enters `H` and K encoded anew, whatever zeros the server put before it.
10. Group exchange (RFC 4419, RFC 8270). To the server 34, uint32 2,048, 3,072, 8,192: the least, the wanted and the most bits; from it 31, mpint p, mpint g; to it 32, mpint e; from it 33, string K_S, mpint f, string signature. `HashFields` is
    uint32 least, wanted, most, mpint p, g, e, f. So 31 is a reply in rule 9 and a group here: `Receive` returns false for it and leaves 32 in `output`. A message out of turn or sent twice is X5's breach.
11. The group is taken when p is odd and has 2,048 to 8,192 bits (OpenSSH's `DH_GRP_MIN` and `DH_GRP_MAX`) and 1 < g < p - 1. Otherwise a `KeyExchangeMethod.Failure` with the endpoint names the size and the bounds before anything is raised
    to a power. Fewer bits than wanted are no fault: RouterOS answers 2,048 whatever is asked.
12. p is not tested for being a safe prime; the reason stands under "Decisions taken". The private exponent for a group the server named is as long as p: with a prime that is not safe a short one can be computed from e (RFC 4419 7).
13. T16 holds for the exponent, K and every copy of them. An exchange raises to a power twice; with a full exponent one power takes about 25 ms at 3,072 bits and 0.5 s at 8,192 under the JIT, two to three times that in a default NativeAOT
    build, and in the fixed groups, with their short exponents, 1 to 100 ms (run, on a busy machine). It is computed inside `Receive`, on the receive loop, like that of every other method: no data waits for it then (T7).
    **(amended)** So a server can make this side compute for one to three seconds an exchange, before anybody has vouched for it and as often as it asks for new keys. OpenSSH takes 8,192 bits too; it is accepted. `RekeyTimeout` counts the powers of both sides, so the
    README sends the owner of a slow device to it beside `ConnectTimeout`.

## Packets with encrypt-and-MAC
```csharp
sealed class CtrEncryptAndMacPacketCipher : PacketCipher;  // Ssh.Transport; the parameters of CtrEtmPacketCipher; HeaderSize 16, BlockSize 16, CountsLengthField true, TagSize that of the hash
class RemoteProtocolException { internal static RemoteProtocolException Exceeds(string limit, long value, RemoteEndpoint? endpoint, int codeToSend = 2); }  // the code is given where the object is made
```
`PacketCipher.SizesOf` and `Create` take the new MACs: key and tag have 20 bytes for SHA-1, 32 for SHA-256, 64 for SHA-512. `HmacSha1Etm` goes to `CtrEtmPacketCipher`, which takes any hash; the other three go to the new class.

14. `4 + packet_length` is a multiple of 16, so the least `packet_length` is 12. The MAC is HMAC over uint32 sequence number and the packet in the clear, from `packet_length` to the last byte of padding; then the whole packet, its length too,
    is encrypted, and the MAC follows as it is. B3's multiple of 64 counts the length field here as well.
15. Opening is the one exception to B2(b): `ReadLength` decrypts the first block in place, and only the four bytes of the length are read from it; `TryOpen` decrypts the rest, compares the MAC with `FixedTimeEquals`, and only then is
    `padding_length` read (B2(c)) and the payload handed on.
16. The opened first block is state: `PacketOpener` keeps the length and asks for it once a packet, so nothing is decrypted twice when more bytes come. No byte of the next packet is touched before the one ahead of it has been handled, because
    that one may be NEWKEYS. Tried on 10,000 packets in random pieces over changing keys, and with every bit of one flipped (run).
17. Until the MAC has verified, the code branches on the four length bytes and on nothing else of the plaintext. A length out of bounds, one off the block and a wrong MAC look the same on the wire: the connection ends at once with DISCONNECT 5
    and T12's one text. So `PacketOpener` gives the code 5 to both breaches of a length when the cipher's `HeaderSize` is larger than the length field, and 2 under every other one. Only the local exception says which it was, a length over the
    cap by its `Limit`.
18. The two directions may differ in kind and hash. Strict key exchange is not a condition here: when a packet is cut from the start the counter is out of step and the MAC over the plaintext fails; the authors of Terrapin exclude this mode too.
19. T13's test gets a row: under `aes256-ctr` with `hmac-sha1` one packet each way allocates nothing. `IncrementalHash` allocates nothing per MAC (run).

## RSA with SHA-1
```csharp
static class RsaSha1Signatures  // Ssh.Keys; the one place that verifies and makes them. systemSigns: whether this system makes such signatures at all; null asks the system, once a process, by one SignData with a new RSA.Create(2048)
{   static bool Verify(RSA key, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, Func<bool>? systemSigns = null);  static byte[] Sign(RSA key, ReadOnlySpan<byte> data, Func<bool>? systemSigns = null); }  // the bare number s; rule 24
```
20. The signature blob is string `ssh-rsa`, string s: PKCS#1 v1.5 with SHA-1. The key type has the same name, so the negotiated algorithm decides (H2): a server that agreed on `rsa-sha2-256` and signs as `ssh-rsa` is refused. `RsaSha1` is the
    last of an RSA key's `SignatureAlgorithms`; key files make it, agents too (G1's flags 0). It never touches a certificate: those go by part 8's literal list of eight (`ForCertificates`), so its three `…InEffect` lists have no `RsaSha1`, also
    where they are null and follow the plain keys; the name `ssh-rsa-cert-v01@openssh.com` stays unknown; and a certificate whose authority signed as `ssh-rsa` still loads with `IsVerified` false (part 8, rule 3), even when that signature is
    right.
21. **(amended)** What a bare RSA key signs a login with, within A3; an RSA certificate stays with part 8's rule 33 but for (e). Two things tell the age of a server: the RSA names among the link's `HostKeyAlgorithms`, and those in `server-sig-algs`. Each name that the server refuses is a try: `sshd` hangs up at the sixth,
    some devices at the third (Cisco IOS). So no try is spent that is sure to be refused, and no SHA-1 is signed where the server has shown that it takes SHA-2. The table holds, each entry as far as `UserKeys` has it; where 512 stands without 256 it means the stronger of the two that `UserKeys` has, so a policy with `RsaSha256` alone offers that. The draft had 512, 256 and then `ssh-rsa` in every row but 1 and 6, and for `Modern` 512, then 256, in rows 2, 5 and 6 too:

    | Row | RSA names among the host keys of the KEXINIT | RSA names in `server-sig-algs` | With the `UserKeys` of `Legacy` | With those of `Modern` | `LegacyMightHelp` with the latter |
    |---|---|---|---|---|---|
    | 1 | any | an `rsa-sha2-` one | the strongest that list and policy both name | the same | false |
    | 2 | any | none, also in an empty list | no offer | no offer | false |
    | 3 | an `rsa-sha2-` one (OpenSSH 7.4) | `ssh-rsa` alone | 512, then `ssh-rsa` | 512, then 256 | false |
    | 4 | an `rsa-sha2-` one | no list | 512, then 256 | 512, then 256 | false |
    | 5 | none (a server of today set up for logins with SHA-1, rule 28; an OpenSSH 7.4 that has no RSA key of its own) | `ssh-rsa` alone | 512, then `ssh-rsa` | 512 | true |
    | 6 | `ssh-rsa` alone (OpenSSH 6.5 to 7.1, which `Modern` reaches by its other keys) | `ssh-rsa` alone, or no list | `ssh-rsa` | 512 | true |
    | 7 | none | no list | 512, 256, then `ssh-rsa` | 512, then 256 | true |

    Row 2: OpenSSH since 9.6 sends its `PubkeyAcceptedAlgorithms`, so such a list is the word of a server that takes no RSA key; `NotTried` says so. Row 3: OpenSSH 7.4 (RHEL 7) takes RSA with SHA-2 without announcing it, and a server of today that wants SHA-1 alone looks the same. `Legacy` logs in at both; the hint stays
    false, because at each RHEL 7 it would be wrong, and the remarks of `LegacyMightHelp` say so. Row 5 looks the same at both kinds of server too, so SHA-2 comes first there as well, and a system that makes no signatures with SHA-1 still reaches the older one; the hint is true, for without it the newer one gives none, and the remarks say that it can be wrong. Row 6 with the `UserKeys` of `Modern` is also what a policy gives whose `HostKeys` alone has `RsaSha1`, as `HostKeyAlgorithms +ssh-rsa` makes it. Row 7: the server shows nothing, for its host has no RSA key, so an unknown key costs three
    tries; two of them end the login at an `sshd`. That is stated and not mended: the README says to name the one key or to put the password first.
    `LegacyMightHelp` is true when a bare RSA key was refused in a row that says true and `UserKeys` has no `RsaSha1`; a certificate does not set it, nor does a key passed over for its size. Besides:
    (a) Once the server has said to a query that it takes the key with SHA-2, a refused signature is the end of that key: no `ssh-rsa`, and no note for `LegacyMightHelp`. (b) A refusal counts as soon as it came: a server that hangs up without a word before the key's last name ends the login in an `SshAuthenticationException` with
    `LegacyMightHelp` as far as it was known, and not in a transient loss of the connection. (c) `LegacyMightHelp` is false on a system that makes no such signatures (rule 24). (d) A user's key that is too short for the policy is `NotTried` with both sizes in its reason. (e) In row 6 an RSA certificate is `NotTried` under every policy: its
    algorithms came later than such a server.

22. A login signed as `ssh-rsa` is a Warning of its own with the key's fingerprint, written as the signed request leaves. **(amended)** Rule 6 says it on the connection too. It is not written when an agent answered with another algorithm than it was asked for: nothing leaves then.
    An RSA key under `Modern.MinimumRsaKeySize` that signs with SHA-2 is a Warning too, with its fingerprint and its size, since it makes `UsesLegacy` true and `LegacyAlgorithms` has no name for it. **(Verify)** One that signs with SHA-1 has its size in the one Warning of that.
23. A host's RSA key needs 1,024 bits under this profile, OpenSSH's own minimum. Shorter ones no profile takes: Cisco IOS allows 768, and OpenSSH refuses those too (run). `Legacy with { MinimumRsaKeySize = 2048 }` is stricter.
    **(amended)** A host key below 1,024 bits ends the connect in the `SshAlgorithmException` of rule 3 as well, kind `HostKey`, with the size it has and `LegacyWouldHelp` false; its message says that no profile takes it and that the device needs a new key.
24. RHEL 9 and Fedora refuse SHA-1 signatures by system policy, not HMAC-SHA1 and not the hash itself: OpenSSL says `invalid digest` and .NET throws a `CryptographicException`, which X6 would read as a bad signature. `RsaSha1Signatures`
    catches it and asks `systemSigns`. When the system signs, the old reading stands, so no bytes of a peer earn another message. When it does not, an `SshKeyException` (`Unsupported`) names the system's cryptographic policy: the one exception to
    H2's "never throws". The key exchange puts it inside a `KeyExchangeMethod.Failure` with the endpoint; a login passes the key over (`NotTried`, with its message) and goes on. Tested with an `RSA` subclass that throws, for both answers.
    **(amended)** What cannot work is not asked for. On such a system both hints are false (rules 4 and 21 c), and a key file whose only way in is `ssh-rsa` is `NotTried` before anybody is asked for its passphrase. An agent that answers FAILURE to `ssh-rsa` may only be unable
    to make such a signature, so that is `NotSigned` and no word of its user: part 8's rule 37 does not count the key as declined for it, and the file of the same key is offered with what the server has not refused yet, no name twice.
25. SHA-1 is named by value (`HashAlgorithmName.SHA1` in `IncrementalHash`, `CryptographicOperations.HashData` and `RSA`), for the types `SHA1` and `HMACSHA1` raise CA5350, an error in core (run). RG6 sees neither form; gate 19's reviewer names
    the lines.

## Limits, fuzzing, doubles and tests
`RemoteLimits` gets no member: the group sizes are constants of the algorithm, and every mpint lies in a packet that is bounded already. Logged are rules 6, 7 and 22, nothing else.

Fuzzing: no new target, since every namespace touched has one (RG8). In `remote-ssh-transport-packets` a second byte below 252 still picks one of the six old methods (`byte % 6`, whatever the enum gained), so the corpus keeps its meaning; no
Diffie-Hellman method is started there, because one power costs more than an input may. The four values from 252 on take the rest of the input otherwise. 252 and 253: packets in the clear, each as long as its own length says, cut to what is left
and to whole blocks of 16. The target encrypts and authenticates them itself, under `aes256-ctr` with `hmac-sha1` or `hmac-sha2-256` and fixed keys, and a `PacketOpener` gets them in reads of at most byte 0 / 16 bytes (0: all at once): a packet
that keeps B2 comes back with its payload unchanged; any other is a `RemoteProtocolException`, or the opener waits for bytes that its length promised. 254: one message for `GroupExchange.ReadGroup`. 255: one for `DiffieHellmanReply.Read`. One
valid seed for each value, in the target's `seeds/`. `RemotePublicKeyTarget.SignatureFor` gives `RsaSha1` the number it gives the other two RSA algorithms, else the row falls among the ECDSA ones. Edits under `Ssh/Transport`, `Ssh/Keys` and
`Ssh/Authentication` void the ledger lines of the targets that name them, and `RemoteProtocolException.cs`, which every Remote target names, those of all. **(amended)** The hour that gate 4 wants of each is run once, on the programme's last branch; this part runs 20 minutes of the two targets whose input or code it
changes, `remote-ssh-transport-packets` and `remote-ssh-keys-public`.
```csharp
sealed class SshServerPeerOptions  // gains, each {init}
{   DiffieHellmanGroup ExchangeGroup = DiffieHellmanGroup.Group14;  // what message 31 of a group exchange carries, whatever was asked for; group 14, so that no test waits for a long power
    IReadOnlyList<string>? LoginAlgorithms;  // the signature names this login knows; a publickey request with another one is refused like an unknown key. Null: Modern's
    Action<Memory<byte>>? Sealed; }  // gets each packet as it leaves, tag included, and may change it in place
sealed class SshServerPeer { (uint Least, uint Wanted, uint Most)? GroupRequest;  IReadOnlyList<string> RefusedAlgorithms; }  // gains: the last message 34, null before one; the names of the refused publickey requests, in order
sealed class MemoryPacketLink { IReadOnlyList<string> HostKeyAlgorithms {set}; }  // gains
```
The peer speaks every member of the table as a server. Its half of the Diffie-Hellman methods is code of its own over the kernel (D1), and lists left null stay `Modern`'s, so it names `ssh-rsa` only where `HostKeyAlgorithms` does.
`SshServerPeerTests` gets a row for each member. `OpenSshClientTests` goes over `Legacy`'s lists instead of `Modern`'s and gets a row for the host key algorithm `ssh-rsa`: ten runs of `ssh` more at most, one after another, each through
`LimitedProgram`, a name the client does not know left out as D1 says (all pass against the throwaway server, run). No other new test starts a program.

Server-less tests, in `T/`, on both hosts:
- `LegacyPolicyTests`: the names of `Legacy` as text, `IsLegacy` of every member, the two functions of rule 2 row by row, `Reaches` and `NeedsLegacy`, rule 8. `LegacyOffersTests`: each member of the table is offered by a server of `tools/remote/offers.json`
  (`RepositoryFiles.Path`), so the profile cannot hold what CI does not prove.
- `DiffieHellmanGroupTests`, rows for `TryCreate` and `TryAgree`: 2,047, 2,048, 8,192 and 8,193 bits, an even modulus, g and f at 0, 1, p - 1 and p. For K, with a number a of 1,024 bits as f: the modulus a² + a + 1 and an exponent that is a
  multiple of 3 give 1; a² + 1, a even, and twice an odd number give p - 1; a², a odd, and any exponent above 1 give 0 (run). `DiffieHellmanExchangeTests`, `GroupExchangeTests`: `H` and the first keys against a computation of the test's own,
  rule 11's sizes, every message out of turn, f and p with needless zero bytes.
- `CtrEncryptAndMacPacketCipherTests`: byte-exact packets, delivery cut at every offset, every flipped bit of the first block, the MAC and the padding length, NEWKEYS and the next packet in one read.
- `RsaSha1Tests`: rules 20, 23 and 24; a fixed SHA-1 signature under a key of 1,039 bits verifies, and with one bit flipped it does not. `LegacyLoginTests`: rules 21, 22 and 24.
- `LegacyConnectionTests`, over the peer: rules 1 to 6, 17, 18 and 22. `RemoteReadmeTests` runs the README's sample against peers with the lists of `dropbear-2013.60`. As the host itself, a new peer for each connect through a route of the test's
  own: the person is asked once, a yes connects, a no lets the exception out. As the hop of an `SshJumpRoute`: the hop's exception comes out, nobody is asked, and the target's `Algorithms` are `Modern` still.
- Tests of parts 3 and 4 that turn red, each changed by the package that owns the file: `SshAlgorithmsTests` (its unknown names `hmac-sha2-256` and `diffie-hellman-group14-sha256` become `hmac-md5` and `diffie-hellman-group1-sha1`),
  `KexNegotiationTests` and `SshTransportHostileTests` (`Assert.Throws` wants the exact type), and for the third algorithm of an RSA key `SshPublicKeyTests`, `SshAuthenticatorKeyTests`, `SshAgentOpenSshTests` (its expected list ends with
  `RsaSha1`) and `SshPrivateKeyTests` (`Ssh_keygen_verifies_the_signatures_of_every_algorithm` leaves `RsaSha1` out, because `ssh-keygen -Y verify` takes no SHA-1 from an RSA key).

No NativeAOT check is added: the tests above run natively too, `TryCreate`'s among them.

## The old server
`dropbear-2013.60`, the last release without elliptic curves (16 October 2013). It offers what classic IOS and Nexus offer, and `Modern` shares only its counter mode. In `compose.yml` it is the last service, a copy of `dropbear-2026.94` with
`"VERSION": "2013.60"`, `"SHA256": "4c0c52453b4dd96ef79e5968ed3676de008ee0cf133632acae12bbad588681bb"` (equal to the line of upstream's `SHA256SUM.asc`), a fourth label `"darkraise.profile": "legacy"` and, beside the password,
`"DARKRAISE_HOST_KEYS": "rsa"`, `"DARKRAISE_RSA_BITS": "1024"`. That number gives a key of 1,039 or 1,040 bits, because every Dropbear before 2014.63 makes both primes a byte too long; such devices show the same. Its entry in `offers.json`, read
from its `common-algo.c` and `options.h`, which `Remote offers` confirms on the first push:
```json
"dropbear-2013.60": { "identification": "SSH-2.0-dropbear_2013.60", "kex": ["diffie-hellman-group1-sha1", "diffie-hellman-group14-sha1", "kexguess2@matt.ucc.asn.au"], "hostKeys": ["ssh-rsa"],
  "ciphers": ["aes128-ctr", "3des-ctr", "aes256-ctr", "aes128-cbc", "3des-cbc", "aes256-cbc", "twofish256-cbc", "twofish-cbc", "twofish128-cbc"], "macs": ["hmac-sha1-96", "hmac-sha1", "hmac-md5"], "strictKex": false }
```
- The Dockerfile serves it unchanged, part 5's link to `sftp-server` too (the same built-in path). It was not built here, since this host runs no Docker, but read for what today's compiler and C library refuse: each variable is defined once, no
  header defines one, every optional header stands behind a check of `configure`. If it fails all the same, `CFLAGS` becomes a build argument: `-DLTC_NO_BSWAP`
  when a hash comes out wrong (the inline assembler of its libtomcrypt names no memory clobber), `-std=gnu99 -fpermissive` once the base image has GCC 14 or later. A comment in the Dockerfile says so, for `compose.yml` is JSON. `images/dropbear/entrypoint.sh` makes the keys named in
  `${DARKRAISE_HOST_KEYS:-ed25519 ecdsa rsa}`, the RSA one with `${DARKRAISE_RSA_BITS:-3072}` bits; `set -eu` stays.
- `servers.py`: the label `darkraise.profile` is optional, `modern` when absent; any value but `modern` and `legacy` breaks a rule. A legacy service has the host key `ssh-rsa` alone; its client key is `client_rsa` (`ssh-keygen -t rsa -b 2048`, made
  only when such a service is started), since it knows no Ed25519; both proofs add `-o KexAlgorithms=+diffie-hellman-group14-sha1 -o HostKeyAlgorithms=+ssh-rsa -o PubkeyAcceptedAlgorithms=+ssh-rsa`. These are one `ssh-keygen` and two `ssh` more,
  each through `_call` with its limit (120 s, 60 s) and none in a loop. Each entry of the servers file gains `"profile"`; `keyFile` names the key to use.
- `RemoteServer` gains `bool IsLegacy {init}`, no parameter of its constructor, since tests build the record with the eight it has: false when `profile` is absent or `modern`; any other value than `legacy` is a problem of the entry.
  `ConnectOptions` picks the profile by it.
- What reacts, in the same commit: both `DARKRAISE_REMOTE_REQUIRE` lines and `REMOTE_IDS` (`test_workflows.py`); in `test_remote_servers.py` `SERVICES`, `PORTS` and `UpTests` (two `ssh-keygen` calls, this service's one host key and own key file,
  the new field) and a case for an unknown profile; in `test_remote_test_servers_qa_acceptance.py` `SERVICES`, the exact label set, its case A2 (key count, host keys, key file), A10 (the servers of the legacy profile share nothing of `Modern`
  but counter mode), and for A7 and A17, which read recorded runs, a list of their own with the three ids of then; the same A10 rule in `test_remote_offers_record.py`; `RemoteServersTests`.
- `AnnouncedServers`: `Ids`, the source of the existing theories, leaves legacy servers out; `AllIds` has every server, `LegacyIds` those of the profile, all three through `Rows(RemoteAnnouncement announcement, Func<RemoteServer, bool>? which = null)`,
  which gives `(none)` when no row is left. `Get("(none)")` skips also when servers are announced and none is of the wanted profile; it still fails when the announcement has no usable server at all.
- These theories move to `AllIds`: logins by password and key, a refused password, shell, command, signal, several channels, the large transfer with a rekey, and SFTP's browsing and its tree of files each way. The others stay: this release has no AEAD
  cipher, no server-chosen port for a remote forward, no Unix socket forwarding and at most 100 channels.

New behaviour tests: the two theories of `LegacyServerTests`, with the trait `Category=RemoteServer`, the collection `RemoteServers` and a limit of at most 60 s, which a test asks of each. Each adds one to both counts of
`T/remote-test-servers.acceptance.cs`, and so does each server test of rules 26 and 28 that is written later.

26. `LegacyIds`: under `Modern` the connect throws `SshAlgorithmException`, kind `KeyExchange`, `LegacyWouldHelp` true. Under `Legacy` both logins work, `Info` names `diffie-hellman-group14-sha1`, `ssh-rsa`, `aes256-ctr` and `hmac-sha1`,
    `LegacyAlgorithms` all of them but the cipher, `HostKey.KeySize` is 1,039 or 1,040, strict key exchange is off, each connection writes the Warning of rule 6 and the login by key that of rule 22. With a minimum of 2,048 bits it is refused,
    kind `HostKey`.
    **(amended)** `UsesLegacy` is true. The same server is reached by the lines that most people will use, a `Host` block of the user's `ssh_config`, and not without one of them, nor with the same lines in the system's file; its key goes through a `known_hosts` file, stored, found again and
    refused when it has changed; a user with a certificate over an RSA key logs in with the bare key and spends no try on the certificate; a reconnect keeps the profile.
27. `AllIds`: for each member of the table that `offers.json` lists for the server, one connection under `Legacy` with the member's own list narrowed to it and, for a MAC, `Ciphers` narrowed to `Aes256Ctr` (else an AEAD cipher is agreed on
    and the MAC is never used, X4). It runs a command, rekeys (`RekeyAfterBytes` at its least value, for a connection offers no `RequestRekey`), runs another, and `Info` names the member. That is 4 connections to `openssh-10.6`, 8 to
    `openssh-8.9`, 2 and 3 to the two Dropbears, one after another. Estimated, not measured: this part adds 10 to 20 s of tests a host, and 20 s for the image to a first push.
    **(amended)** Each connection writes its algorithm and its time to the output of the test, so that a time-out says which one was slow.
28. **(new)** What Dropbear 2013.60 cannot show, a server that `Modern` reaches and whose login wants SHA-1, is shown by an OpenSSH of today that is set up as an old one: a second `sshd` inside the container, started as part 8's tests start theirs, as the test's user and with
    `timeout 60`, and reached over a connection of the test's own. Three of them, whose behaviour was read in the sources of the pinned releases (`evidence/openssh.md`). (a) At `openssh-10.6` alone, an ECDSA host key and `PubkeyAcceptedAlgorithms ssh-rsa`: under `Modern` the connect gets as far as the login, the RSA key is refused and `LegacyMightHelp` is true;
    under `Legacy` it logs in, `LegacyAlgorithms` is `ssh-rsa` alone, and the Warning of rule 22 is there. OpenSSH 8.9 announces every algorithm it has, whatever its settings, so there it proves nothing and is left out. (b) At both, `Ciphers aes256-cbc`: refused under both
    profiles, `LegacyWouldHelp` false, the message names the ciphers. (c) At both, a host key of 1,024 bits that signs with SHA-2: refused under `Modern` with both sizes; under `Legacy` it connects, `LegacyAlgorithms` is empty and `UsesLegacy` true.
    A set-up that does not start at a version, which phase 3 and push 1 show, is mended in phase 4; when the release cannot do it, `flows.md` names it with the line of `sshd`'s log, under "What a server cannot do", and the row runs at the other version.

## Documents
README: *Algorithm policy* gets the profile's list and what stays closed, and a subsection *Old servers* with this sample, held by `T/RemoteReadmeTests.cs` like the others (marker `README:old-servers`):
```csharp
var host = new RemoteEndpoint(options.Host, options.Port);
SshConnection connection;
try
{
    connection = await SshConnection.ConnectAsync(options, cancellationToken);
}
catch (SshAlgorithmException refused) when (refused.LegacyWouldHelp && refused.Endpoint == host)
{
    // It may be an old device, or somebody on the path: a person decides, once for each host.
    if (!await askUser(refused, cancellationToken))
    {
        throw;
    }

    options.Algorithms = SshAlgorithms.Legacy;
    connection = await SshConnection.ConnectAsync(options, cancellationToken);
}
```
- Behind it: a jump host that is too old is refused in the same call, and `Endpoint` names it: change that hop's options, never the target's. Rule 5 in the reader's words. Raise `ConnectTimeout` for a slow device. A server that cannot exchange
  keys twice hangs or hangs up after an hour, or after 1 GiB in one direction (PuTTY's manual knows such servers): set `RekeyAfter` to `Timeout.InfiniteTimeSpan` and `RekeyAfterBytes` to 64 GiB, its largest value. What the profile does not
  reach: Cisco IOS before 15.4(2)T and 15.2(1)SY, which has CBC only. A system whose policy refuses SHA-1 (rule 24).
- *Algorithm policy* also: a server that needs what `Modern` leaves out ends in an `SshAlgorithmException`. *Failure model* names that type among the derived ones, and `LegacyMightHelp`. *Cryptography*: tags and MACs are compared before a
  byte of the payload is used; with encrypt-and-MAC the packet has been decrypted by then, and only its length read. Finite-field Diffie-Hellman runs in a group of the server's choice too. *Untrusted text, secrets and diagnostics*: in the
  list of log lines, by which T14 goes, rules 6, 7 and 22 stand in place of "a `Legacy` algorithm negotiated". *Reading ssh_config* gets rules 7 and 7a. *Testing* and the guides say four
  servers: `docs/guides/commands.md` (the command of `servers.py`), `docs/guides/ci.md` (the job `remote`), `src/Darkraise/Remote/CLAUDE.md` (the servers of the tests, `SshAlgorithms`, `DiffieHellmanGroup`, which is no longer used by tests alone). The root `CLAUDE.md` gets nothing,
  and no guide a number of tests, which `test_guides.py` forbids.
- **(amended)** The README also says: what an application shows its user for each ending of rule 3's table and for `LegacyMightHelp`, as arms of one sample: `LegacyWouldHelp`, which asks the person, and all others, which show the message as it is (the marker `README:old-servers` holds it); that a server which wants SHA-1 at the login alone needs no more than
  `options.Algorithms with { UserKeys = [.. options.Algorithms.UserKeys, SshSignatureAlgorithm.RsaSha1] }` (Verify: the list of `Legacy` would bring back what was narrowed); rule 2 (c); that `Info` is that of the first exchange and a hop's is not reachable (rule 6); the whole `Host` block of an old device (rule 7); `RekeyTimeout` beside `ConnectTimeout` (rule 13); that a Dropbear of any
  age asks for new keys itself after 8 hours or 1 GiB of both directions together, so the advice for a server that cannot exchange keys twice is about this side's exchanges alone; that a server which shows nothing of its age counts three tries for each RSA key it does not know (rule 21, row 7), so name the one key or put the password first;
  and that SHA-1 in the exchange hash is weak against somebody who can find a collision within one handshake.
- XML documentation and comments that stop being true change with their file: the packet length is in the clear in counter mode with encrypt-then-MAC alone (`SshCipherAlgorithm`), an RSA key makes three kinds of signature
  (`SshSignatureAlgorithm`, `Z/RemoteAgentTarget.cs`), `SshAlgorithms` refuses with an `SshAlgorithmException`. Each member of the table says in its own documentation that it is for old servers, that `Legacy` alone holds it, and what is weak
  about it; `Legacy` says what rule 5 says.
- Gate 19, word for word in `docs/dforge/gates.md`, `GATE_19` of `test_remote_gates_acceptance.py` and the QA acceptance test: "before the payload is touched" becomes "before a byte of the payload is used", and "and not SHA-1 or CBC in anything a
  connection negotiates" becomes "that nothing a connection negotiates has CBC, and that SHA-1 is there only for an algorithm that `SshAlgorithms.Legacy` holds and `Modern` does not".

## Decisions taken
- **Group 14 with SHA-1 and `hmac-sha1` are in.** Without them the profile reaches neither Cisco IOS 15 nor Nexus nor OpenSSH before 5.7. HMAC does not suffer from SHA-1's collisions; the exchange hash and `ssh-rsa` do, but only from a collision
  found inside one handshake.
- **Group exchange with SHA-256 is in, after the fixed groups**, because it costs a round trip more and its group is not vetted. RouterOS and the hardened RHEL 6 offer nothing else.
- **No test for a safe prime.** The server signs p and g within `H`, so nobody on the path can put in another group, and a server that wants to give away its own session can do so without a bad prime. A test that holds against a chosen number (20
  rounds on p and on (p - 1) / 2) costs 2.5 s at 3,072 bits and 44 s at 8,192 (run, from one round). OpenSSH, PuTTY and Go's client do not test either; PuTTY and Go draw the exponent from the whole range, as rule 12 does.
- **3,072 bits are asked for, not OpenSSH's 8,192**: that is about the strength of a 256-bit curve, and a small router needs seconds for more.
- **A corrupt packet ends the connection at once** instead of reading on to 256 KiB first, OpenSSH's countermeasure. That one is for CBC, where waiting for the declared length gave plaintext away (CVE-2008-5161), and OpenSSH applies it to CBC
  alone. In counter mode whoever flips bits of the length learns the length of that one packet, which the traffic shows anyway, and a block moved from elsewhere decrypts under another keystream.
- **`hmac-sha1-96` and group exchange with SHA-1 are out**: no server was found that has one of them and nothing of the table.
- **T2 waits; ChaCha20 does not stand last in `Legacy`**: Dropbear since 2024.84 has strict key exchange and should get under `Legacy` what it gets under `Modern`.
- **The server's host key names stand on the link, not in `Extensions`**, because T8 replaces those as a whole when an EXT_INFO comes.
- **That a system refuses SHA-1 is found when it happens**, not by a check at the start, which every process would pay for and few need. A login key that is too short does not suggest `Legacy`: the server is not the old one there.
- **A real old server, not OpenSSH 8.9 with options**: 8.9 as released proves the other members already, and only a release of the time shows how such a server treats today's KEXINIT and key names.
- Left out, no requirement asks: an audit of this profile's offer with `ssh-audit` (the peer reads the lists of both directions, the tool only one), a second attempt by the module itself, a store of old hosts, a quirk switch per server.
