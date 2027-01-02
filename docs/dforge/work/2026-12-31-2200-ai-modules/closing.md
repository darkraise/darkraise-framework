# Closing record

What was checked on the final code of `feat/llm-client` on 2027-01-02, on the Linux host with the RTX 2060. `master` was at `8cda72957d`, which the branch contains.

## Checks

| What | Result |
|---|---|
| `darkraise-aot`, native, `x86-64-v3` | 506 of 506 checks pass |
| `darkraise-aot`, native, without `IlcInstructionSet` | 506 of 506 checks pass |
| Core tests, native, the part `others` of CI | 11,320 tests: 11,256 pass, 64 are skipped; 11,124 pass without a graphics card |
| of these `Inference` and `Llm` | 2,689 tests: 2,647 pass, 42 are skipped |
| Core tests under the JIT: Inference, Llm, Translation, Proofreading, Text, EPUB, Space Rangers, Net | 6,655 tests: 6,595 pass, 60 are skipped |
| Guards, layers, portability, AOT and workflow tests of `Darkraise.Tests` | 1,926 tests: 1,925 pass, 1 is skipped |
| Tests of `Inference.Vulkan` with the validation layer and its checks of barriers | 199 pass, no message |
| Replay of all committed fuzz inputs, with the tests of the targets | 63,381 pass |
| Tool tests | 2,107 tests in 130 files; they need PyYAML, `make` and Node 24. In the last whole run one timing test of `test_data_servers.py` failed at a load of 45; alone it passes |

The native core tests, the program without `IlcInstructionSet` and the run with the validation layer came before the last fix, the one of `GrammarRules` below. The `x86-64-v3` program, the tests under the JIT and the guards ran after it.

The first native publish of the core tests was red, because a helper of the tokenizer tests called a method of `JsonArray` that needs reflection. It is fixed.
A defect left from the review is fixed too: the card took a row with a number above about 8.5e37 as zeros and said nothing.

## Fuzzing

Each target ran for 61 minutes on its final code without a finding. The ledgers and the corpora are committed.

| Target | Time | Runs | Inputs kept |
|---|---|---|---|
| `inference-files` | 3,660 s | 21,698,883 | 1,438 |
| `inference-text` | 3,661 s | 24,087,549 | 4,463 |
| `llm-stream` | 3,661 s | 15,183,348 | 1,298 |

A first run of `inference-files` found a fault after 14 minutes: a text with half of a surrogate pair in `language-rules.json` ended loading with an `InvalidOperationException` instead of a `FileFormatException`. It is fixed, the input is kept in `repros/`, and the hour was run again.
The branch also changed code that `book-read`, `js-parse` and `serving` measure, so each of them ran for 61 minutes again, without a finding. The corpora of `js-parse` and `serving` stay as they were, because the new ones are over the cap of 8 MiB.

Debian's clang 19, unpacked into a folder, was enough to run the campaigns on this host.

## Size

`Darkraise.dll`, Release: 25,579,008 bytes on `master` and 27,313,152 on the branch, 1.7 MB or 6.8 % more. `shaders.bin` has 144,140 bytes.

## Private texts

A script compared all files that the branch adds or changes with the glossary, the mods and the other game texts of this host: every run of seven words, and each of the 15,312 long strings of the glossary as a whole. **None of them is in the repository.** The binary `.dat` files of the mods were not read. What matched was no text of a game: single words in the vocabularies of the tiny Marian models, and the standard `config.json` that CTranslate2 writes.

## Gates

- Green here: 1, 2, 3, 11, 12 and 16.
- **4 is red, and not because of this branch:** 14 `remote-*` targets have no campaign in their ledgers, on `master` too. All other targets are above the floor.
- They need the pushed branch: 5 and 15 (the push run), 13 (scenes), and the sweep with 6 and 10.
- **14 is red, and not because of this branch:** the nightly of `master` of 2026-12-31 failed in `aot-tests (osx-arm64, others)`, `corpus` and `fuzz (figure-read)`.
- The reviewer judges 7 and 8. 9, 17, 18, 19 and 20 do not apply.

## Open

- No card but the RTX 2060 and lavapipe, and no Windows, Mac or Arm machine has run this code.
- The CI job `inference-vulkan` has never run on GitHub.
