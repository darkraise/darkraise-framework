# Remote vectors

The published cases that the kernels of `Darkraise.Remote.Cryptography` are tested with (register entry
`verification.remote-vectors`, storage git, gate commit); their tests are in
`tests/Darkraise.Core.Tests/Remote/Cryptography`. `tools/remote/vectors.py` extracts them from files of
[Project Wycheproof](https://github.com/C2SP/wycheproof) and of NIST's
[ACVP server](https://github.com/usnistgov/ACVP-Server), and holds the commit and the SHA-256 of every original.

| Extract | Array | Cases | Fields of a case | Original |
|---|---|---|---|---|
| `x25519.json` | `cases` | 518 | `private`, `public`, `shared` | Wycheproof `x25519_test.json` |
| `ed25519.json` | `cases` | 210 | `publicKey`, `message`, `signature` | Wycheproof `ed25519_test.json` |
| `chacha20-poly1305.json` | `cases` | 325 | `key`, `iv`, `aad`, `message`, `ciphertext`, `tag` | Wycheproof `chacha20_poly1305_test.json` |
| `mlkem768-wycheproof.json` | `decapsulation` | 201 | `seed`, `ek`, `c`, `k` | Wycheproof `mlkem_768_test.json` |
| `mlkem768-wycheproof.json` | `encapsulation` | 265 | `ek`, `m`, `c`, `k` | Wycheproof `mlkem_768_encaps_test.json` |
| `mlkem768-wycheproof.json` | `keyGeneration` | 100 | `seed`, `ek`, `dk` | Wycheproof `mlkem_768_keygen_seed_test.json` |
| `mlkem768-wycheproof.json` | `expandedDecapsulation` | 9 | `dk`, `c`, `k` | Wycheproof `mlkem_768_semi_expanded_decaps_test.json` |
| `mlkem768-acvp.json` | `keyGeneration` | 25 | `d`, `z`, `ek`, `dk` | ACVP `ML-KEM-keyGen-FIPS203` |
| `mlkem768-acvp.json` | `encapsulation` | 25 | `ek`, `m`, `c`, `k` | ACVP `ML-KEM-encapDecap-FIPS203` |
| `mlkem768-acvp.json` | `decapsulation` | 10 | `dk`, `c`, `k` | ACVP `ML-KEM-encapDecap-FIPS203` |
| `mlkem768-acvp.json` | `encapsulationKeyCheck` | 10 | `ek`, `passed` | ACVP `ML-KEM-encapDecap-FIPS203` |
| `mlkem768-acvp.json` | `decapsulationKeyCheck` | 10 | `dk`, `passed` | ACVP `ML-KEM-encapDecap-FIPS203` |

Every Wycheproof case is here. Of the ACVP files the 160 cases of ML-KEM-512 and ML-KEM-1024 are left out, because the
module implements neither. The fields of a case that no test reads stay behind: comments, further encodings of a key,
ACVP's `reason`, and the other half of the key pair where a case uses one.

## Reading a case

- A byte string is hex in lower case. `id` is the original's `tcId`, a number that is unique in its array.
- A Wycheproof case also has `result` and `flags`, unchanged. `valid`: the values given are the answer. `invalid`: the
  input is refused. `acceptable`: an implementation may accept the input or refuse it, so the kernel's test says which
  it expects; an accepted one still gives the values of the case. The original's `notes` explain each flag.
- An ACVP case has neither. `passed` says whether the key passes the input check of FIPS 203: section 7.2 for an
  encapsulation key, 7.3 for a decapsulation key. `k` is what decapsulation returns, so for a modified ciphertext it is
  the implicit rejection value.
- `seed` is `d` followed by `z`.
- A field that the original's case lacks is absent: `flags` in `keyGeneration`, `ek` in the 20 cases of `decapsulation`
  whose seed is not 64 bytes long, and `k` in the six invalid cases of `expandedDecapsulation`. In the invalid cases of
  `decapsulation` and `encapsulation` `k` is present and empty, and in those of `encapsulation` `c` is too.

## Making them again

```bash
python3 tools/remote/vectors.py           # downloads the originals, checks their SHA-256 and writes the extracts
python3 tools/remote/vectors.py --check   # compares the extracts with their recorded SHA-256, without a network
```

`tools/tests/test_remote_vectors.py` runs the check. An extract is never edited by hand.

## Licences

Each extract's `origin` names its repository and commit, its licence as an SPDX id, the changes made, and the originals
with their SHA-256. The Wycheproof cases are under the Apache License 2.0 (`licences/apache-2.0.txt`, the project's own
`LICENSE`), and NIST's notice is in `THIRD-PARTY-NOTICES.md`, which has a section for each source.
