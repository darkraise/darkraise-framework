# ACVP vectors for ML-KEM (FIPS 203)

Both files are unaltered copies from `https://github.com/usnistgov/ACVP-Server` at commit
`c719d09ba78c58c8a2083f0967c23fafb2e088bc`, downloaded 2026-12-08:

| File here | Path in the repository | SHA-256 |
|---|---|---|
| `keyGen.json` | `gen-val/json-files/ML-KEM-keyGen-FIPS203/internalProjection.json` | `1708c2d54d17a53577cd56694c002ef7a6687baaf05d567a077fee770a56d713` |
| `encapDecap.json` | `gen-val/json-files/ML-KEM-encapDecap-FIPS203/internalProjection.json` | `42d4cf0816c9998fd43259ffd28773944be096a94dff2140346fa3f6de75f055` |

## What the files hold

Each file is one object with `vsId`, `algorithm`, `mode`, `revision`, `isSample` and `testGroups`. A group has `tgId`,
`testType`, `parameterSet` (`ML-KEM-512`, `ML-KEM-768` or `ML-KEM-1024`), `tests`, and in `encapDecap.json` a
`function`. Every test has `tcId` and `deferred` (false in every test). Byte strings are upper-case hexadecimal.

| File | `function` | `testType` | ML-KEM-768 tests | Test fields |
|---|---|---|---|---|
| `keyGen.json` | none | `AFT` | 25 | `d`, `z`, `ek`, `dk` |
| `encapDecap.json` | `encapsulation` | `AFT` | 25 | `ek`, `dk`, `m`, `c`, `k` |
| `encapDecap.json` | `decapsulation` | `VAL` | 10 | `ek`, `dk`, `c`, `k`, `testPassed`, `reason` |
| `encapDecap.json` | `encapsulationKeyCheck` | `VAL` | 10 | `ek`, `dk`, `testPassed`, `reason` |
| `encapDecap.json` | `decapsulationKeyCheck` | `VAL` | 10 | `ek`, `dk`, `testPassed`, `reason` |

The `reason` values are `valid decapsulation` and `modified ciphertext`; `valid encapsulation key` and
`noisy linear system values too large`; `valid decapsulation key` and `modified H`. Five tests of each `VAL` group have
each reason. In a `decapsulation` test `k` is what decapsulation returns, the implicit-rejection value included, and
`testPassed` only says whether the ciphertext was left valid.

## What runs

`MlKemVectors` runs every ML-KEM-768 test of the five kinds: key generation in `mlkem768-keygen` (25), encapsulation
then the encapsulation-key check in `mlkem768-encap` (35), decapsulation then the decapsulation-key check in
`mlkem768-decap` (20). There is no other kind at this commit; a kind added later would be counted and printed as
`mlkem768-other: <n> not run`, because nothing here knows what it asserts. The groups of the other two parameter
sets are not read.
