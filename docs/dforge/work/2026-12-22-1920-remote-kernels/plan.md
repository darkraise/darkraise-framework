# Remote part 2: the cryptography kernels

**Asked:** 3. The cryptography .NET 10 lacks (R9)
**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 2 of 12
**Approved:** 2026-12-22, by the owner's instruction of that day: "analyze remaining plans for framework remote
programme, use ultracode and dynamic workflows to implement all the programme. Sync worktree with base branch first".
The owner did not read this plan before it was built.
**Branch:** feat/remote-kernels, cut from `feat/remote-rm0` after it merged `master` at `94977d8fe`
**Closed:** -

## What reading the code found

- The spike (`feat/remote-spike`, `spikes/remote-crypto`) holds working X25519, Ed25519, ChaCha20, Poly1305 and
  ML-KEM-768 with its vectors. X25519 runs on a 26-bit field and on a 51-bit one; Ed25519 on the 51-bit one only.
- A default NativeAOT build has no `mulx`, so a wide product is a call there: the 26-bit field costs half of the 51-bit
  one in that build and a quarter more under the JIT. Poly1305 in 26-bit limbs, two blocks at a time in 128-bit
  vectors, is the fastest candidate in every build.
- macOS has neither `MLKem` nor SHA-3 nor SHAKE, and OpenSSL 3.0 has no incremental SHAKE, so ML-KEM needs its own Keccak.
- Measured here on .NET 10.0.16: `AesGcm`, `IncrementalHash` HMAC and an ECB `ICryptoTransform` allocate nothing per
  call; the one-shot `Aes.EncryptEcb` allocates 88 bytes. AES-CTR therefore holds a transform (R7(b)).
- Git for Windows on this host carries OpenSSH 10.6p2 with `ssh-keygen -Y`, so the Ed25519 differential test runs here too.

## Design decisions

- D1: One field, `Field25519`, in ten limbs of 26 and 25 bits, for X25519 and Ed25519 both: the library's consumers
  publish the default NativeAOT build, and one field is one constant-time review.
- D2: Every kernel the programme needs lands here, not only this part's row: bcrypt-pbkdf (part 4), BLAKE2b and Argon2
  (part 8) and the finite-field Diffie-Hellman of groups 14, 16 and 18 (part 9). They share the folder, the kinds of
  proof, the NativeAOT checks and the constant-time review, and depend on nothing else.
- D3: `MlKem768` is the managed kernel; `MlKem768KeyPair` is what the key exchange uses, and it takes the platform's
  `MLKem` where it is supported and the managed kernel elsewhere (spec 4.5, "the BCL first").
- D4: The ladder, the scalar arithmetic, the field, Poly1305, ML-KEM and the modular exponentiation are constant-time.
  Blowfish reads its S-boxes by secret values, as every bcrypt does: it runs on a passphrase the user typed, against a
  file on the same machine, and the README says so. Argon2i's and the first half of Argon2id's addressing is
  data-independent; Argon2d's is not, by definition.
- D5: The vector files are kept as extracts that a script makes from pinned originals (origin, commit and SHA-256 each)
  and checks again, because the originals hold 5 MB of parameter sets nothing here implements.
- D6: Wycheproof and ACVP cases run as one test per file and group kind, which reports every failing case id, not as one
  test per case: 4,000 more tests would cost the CI jobs their time bound.
- Out of scope: any public type; any protocol code.

## Contract

Everything is `internal` in `Darkraise.Remote.Cryptography`; a kernel validates its spans' lengths with
`ArgumentException` (a caller's fault), returns `false` for a peer's bad input, and clears every secret it copied.

| File | Members |
|---|---|
| `KernelAcceleration.cs` | the module's one reader of the acceleration flags; has `Aes`, which part 3 orders the ciphers by |
| `Field25519.cs` | the field element: `Add`, `Sub`, `Neg`, `Mul`, `Square`, `SquareTimes`, `Mul121665`, `Invert`, `PowP58`, `CSwap`, `CMove`, `IsZero`, `IsNegative`, `FromBytes`, `ToBytes` |
| `X25519.cs` | `KeySize`; `GeneratePrivateKey(Span)`; `PublicKey(privateKey, publicKey)`; `bool TryAgree(privateKey, peerPublicKey, sharedSecret)`, false and cleared for an all-zero result |
| `Ed25519.cs`, `Ed25519Scalar.cs`, `Ed25519Point.cs` | `SeedSize`, `PublicKeySize`, `SignatureSize`; `PublicKey(seed, publicKey)`; `Sign(seed, publicKey, message, signature)`; `bool Verify(publicKey, message, signature)` |
| `ChaCha20.cs` | the state layout of the spike, `SetKey`, `Block`, `Xor`; scalar, 128-bit and 256-bit paths |
| `Poly1305.cs` | a struct with `Init`, `Update`, `Finish`; the vector path takes two blocks at a time |
| `OpenSshChaChaPoly.cs` | `sealed class : IDisposable` over the 64-byte key: `uint DecryptLength(sequenceNumber, encryptedLength)`, `Seal(sequenceNumber, Span packet, Span tag)` in place, `bool TryOpen(sequenceNumber, Span packet, tag)` in place, which touches the payload only after the tag matched |
| `AesCtr.cs` | `sealed class : IDisposable`: `AesCtr(key, counter)`, `Transform(Span data)` in place, carrying the position in the keystream across calls, allocating nothing |
| `Keccak.cs` | `Sha3_256`, `Sha3_512`, `Shake256` one-shot; an incremental `Shake128` reader |
| `MlKem768.cs`, `MlKemNtt.cs`, `MlKemPoly.cs`, `MlKem768KeyPair.cs` | `KeyGen`, `Encaps`, `Decaps` with the seeds given; `IsValidEncapsulationKey`; the key pair: `Generate()`, `EncapsulationKey`, `bool TryDecapsulate(ciphertext, sharedSecret)`, `static bool TryEncapsulate(encapsulationKey, ciphertext, sharedSecret)` |
| `Blowfish.cs`, `BcryptPbkdf.cs` | `Derive(password, salt, rounds, output, cancellationToken)` |
| `Blake2b.cs`, `Argon2.cs` | `Blake2b.Hash(input, output)` for 1 to 64 bytes, keyless; `Argon2.Derive(kind, password, salt, secret, associatedData, parallelism, memoryKiB, passes, output, cancellationToken)` |
| `ModularExponentiation.cs`, `DiffieHellmanGroup.cs` | `DiffieHellmanGroup.Group14`, `Group16`, `Group18`; `GeneratePrivateKey`, `PublicKey`, `bool TryAgree(privateKey, peerPublicKey, sharedSecret)`, false unless 1 < y < p - 1 |

## Phases

### Phase 1: Vectors (done)
Delivers: asked 3 · Changes: `tests/assets/verification/remote-vectors`, `tools/remote/vectors.py` with its tool test, the register, the notices
- `python tools/remote/vectors.py` downloads the pinned originals and writes the extracts; `--check` compares the
  committed files with their recorded hashes without a network.
- Check: the tool's test, and `--check` exits 0.

### Phase 2: Kernels, side by side (done)
Delivers: asked 3 · Changes: `src/Darkraise/Remote/Cryptography`, `tests/Darkraise.Core.Tests/Remote/Cryptography`
- Five groups that share no file: curves; ChaCha20, Poly1305 and AES-CTR; Keccak and ML-KEM; the key derivations; the
  finite-field groups. Each group writes its tests from the specification first.
- Check: the group's tests under the JIT and as a native binary, with the scalar, 128-bit and 256-bit paths each forced.

### Phase 3: The NativeAOT checks, the guards and the documents (done)
Delivers: asked 3 · Changes: `tests/Darkraise.AotTests`, `SimdGuard`'s list, the check counts, `README.md`, `CLAUDE.md`
- Check: `darkraise-aot` passes natively on this host at the default and the `x86-64-v3` instruction set, and the guard
  tests pass.

## Acceptance

- A1 (asked 3): every kernel passes its specification's vectors: RFC 7748 (the iterated ones at 1 and 1,000 too), RFC
  8032, RFC 8439, FIPS 202, the ACVP ML-KEM-768 sets, FIPS 197 with SP 800-38A for CTR, RFC 7693, RFC 9106, OpenBSD's
  bcrypt-pbkdf vectors, and for the finite-field groups agreement with `BigInteger.ModPow`.
- A2 (asked 3): the Wycheproof sets for X25519, Ed25519, ChaCha20-Poly1305 and ML-KEM-768 pass; an all-zero X25519
  result, an `S` not below the group order and an `ek` that is not reduced are refused.
- A3 (asked 3): the platform agrees where it has the function: `ChaCha20Poly1305` over the two kernels composed as the
  standard AEAD, `MLKem` in both directions, `SHA3_*` and `Shake*`, and AES-CTR against a counter mode built block by block.
- A4 (asked 3): signatures of the Ed25519 kernel verify with `ssh-keygen -Y verify`, those of `ssh-keygen -Y sign` verify
  with the kernel, and an altered signature is refused by both.
- A5 (asked 3): no secret reaches a branch, a table index or a division in the source of the constant-time kernels, and
  the code the JIT and NativeAOT emit for Ed25519's signing path, ChaCha20 and Poly1305 is read for the same: the
  spike read X25519 and ML-KEM only.
- A6 (asked 3): sealing and opening a packet with ChaCha20-Poly1305 or AES-CTR allocates nothing, and each kernel costs
  no more than the spike's figure for its build plus a tenth.
- A7 (asked 3): `darkraise-aot` holds a check for each kernel at each width it has, and `SimdGuardTests` and
  `ModuleGuardTests` pass.

## Gates

As part 1: 1, 2, 3, 12, 14 by script; 7, 8 and 19 by the reviewer; 5, 15 and 16 by the push run.

## Log

- 2026-12-22: the design's rule "no stacked parts" gave way to the owner's instruction to implement the whole programme:
  landing on `master` stays the owner's, so each part's branch is cut from the one before it.
- 2026-12-22, about 20:30: the dev host stopped under this session's parallel builds and restarted at 20:53. No file was damaged; the
  agents that were cut off had left their work on disk. The owner's order after it: few `dotnet` commands, one compiler at a time, wait
  in a queue. Since then every heavy command goes through one gate that lets one run at a time, waits for the compilers of other
  sessions, starts no `VBCSCompiler` and keeps to eight logical processors; one agent at a time builds, the others read and write.
- 2026-12-22, phase 2: the curve and cipher groups were built by agents that never reported; the reviewers checked these two without a
  builder's word. Review: 31 findings, 5 Medium and 26 Low, none refused. The Medium ones: arrays that keep a key longer than a call are now
  pinned, because a garbage collection that moves one leaves a copy no `Dispose` can clear (ChaCha20, AES-CTR, Argon2); the ML-KEM pair
  drops the platform's key on `Dispose`; no test noticed a private key that is only partly random; the bcrypt tests took 3.2 s.
- 2026-12-22, phase 2: 77 faults planted in copies of the sources, all caught by the tests as they are now; seven of them only by tests
  the review added.
- 2026-12-22, phase 3: the check app went from 228 to 242 checks, one more than the plan's list: a probe stuck at a narrow width gives
  the same answers, so a check of its own holds `KernelAcceleration`.
- 2026-12-23: the emitted code and the cost were read last, on the committed sources (A5, A6). No change came of it.
