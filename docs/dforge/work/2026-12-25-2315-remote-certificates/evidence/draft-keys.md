# The draft, read on 2026-12-25: keys, certificates, PuTTY's files (rules 1 to 18)

Read, not built. K = `src/Darkraise/Remote/Ssh/Keys`, T = `tests/Darkraise.Core.Tests/Remote`. Lines are those of 189f0d76d. No High or Medium defect was
found, no security fault, and nothing that does not compile.

## Red or in the way when built in steps

- The two security key names in the enum turn `T/Ssh/SshHostResolverAlgorithmsTests.cs:39` (`PubkeyAcceptedAlgorithms *`) and `:54` (`HostKeyAlgorithms sk-*`)
  red, because `SshHostResolverAlgorithms.cs:55` takes `Enum.GetValues`. Their edit goes into the same commit.
- A `cref` to `SshCertificate` in `SshPublicKey.cs` waits for the commit that adds that type.
- `AcceptCertificate` is safe before the transport knows it: `SshTransportHandshake.cs:54` of the base refuses everything but `Accept`.
- The base README, line 1170, says that only the tests use Argon2; that goes with PuTTY's files.

## To mend in the code, all Low

- `K/Parsers/PuttyKeyFile.cs:29`: `IsEncrypted` has no caller but tests and the fuzz target; the two older readers have the same.
- `K/SshPrivateKey.cs:403-404`: a stored certificate is read and verified twice at each load.
- `K/Parsers/PuttyKeyFile.cs:221`: a stored certificate over a limit is `Malformed`, while the same one in a `-cert.pub` file is `TooLarge`.
- `K/SshCertificate.cs:313`: a NUL in an option's name is accepted.

## Clauses without a test, or with one that proves nothing

- Rule 2: `ReadUnverified` past `MaxCertificateEntries`.
- Rule 3: no unverified user certificate (an authority that signed with SHA-1, or of a newer type) goes through `LoadAsync`, a PuTTY file or a login. If
  `Take` (`K/SshPrivateKey.cs:455`) dropped it, everything would stay green.
- Rule 7: a `-cert.pub` past `MaxCertificateEntries`; one beside a PEM or PKCS#8 key.
- Rule 11: `T/Ssh/Keys/PuttyKeyFileTests.cs:305`, "a line of 68 characters", stays green without the limit of 64: it joins two lines and leaves the count at 2.
  It has to set the count to 1. Nothing says what base64 padding in the middle of the lines means.
- Rule 12: a certificate over a security key as the algorithm of a PuTTY file (`Unsupported`).
- Rule 16: an RSA key in which only q^-1 is wrong.
- Rules 11 to 18, the main gap: no encrypted PuTTY file goes through `LoadAsync` with a callback. Untested: a wrong passphrase, asked again, then the right one;
  a null answer; nobody asked for an encrypted file that is too large, damaged or encrypted in an unknown way; a login with such a file.
- Rule 17 rests on the tests' own writer: no file in the recorded set holds a certificate, none is P-384 or P-521, none has a short seed, CR LF or a comment
  that is not ASCII. `puttygen` of Ubuntu's `putty-tools` could write them on CI (from memory, not tried).
- Secrets: `PuttyKeyFileTests.cs:773` has no row for a derivation that was cancelled.

## Verdict

- Taken as they stand: every source file of the area, `RemoteLimits.cs`, `CertificateBuilder.cs`, `SoftwareSecurityKey.cs`; the tests `SshCertificateTests` (its seven
  recorded certificates print in `ssh-keygen` 10.6 as the records say), `CertificateCheckTests`, `HostKeyContractTests`, `SecurityKeySignatureTests`,
  `SoftwareSecurityKeyTests`, `SshCertificateOpenSshTests`, `RemoteLimitsTests`, `SshPublicKeyTests`, `SshPublicKeySignatureTests`, `OpenSshKeyFileTests`.
- Changed: `PuttyKeyFileTests` (row 305, the rows above, `KeyWire` in place of its own `Field`), `SshPrivateKeyTests` (the flows of `LoadAsync`),
  `CertificateFileTests` (the unverified certificate, the limit). The three writers of PuTTY files (`PuttyKeyFileTests.cs:1027`, `CertificateFileTests.cs:286`,
  `SshAuthenticatorCertificateFileTests.cs:475`) become one.
- Dropped: `CertificateBuilderTests.Ssh_keygen_reads_them` (`:235`), whose two rows of its own, empty lists and an empty key id, move to
  `SshCertificateOpenSshTests.cs:62`; one of the two tests of a host certificate in a PuTTY file (`CertificateFileTests.cs:242`, `PuttyKeyFileTests.cs:165`).

## Times, estimated

- Five recorded files derive with 8 MiB and 58 passes in all: about a second in Release, perhaps ten in Debug.
- Eight starts of `ssh-keygen`. No test makes an RSA key.
