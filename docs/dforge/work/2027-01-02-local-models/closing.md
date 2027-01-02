# Closing record

What was checked on the final code of `feat/local-models` on 2027-01-02, with .NET 10 on the Linux host with the RTX 2060. The branch stands on dd34716e8b, the end of `feat/llm-client` before that took in .NET 11.

## Checks

| What | Result |
|---|---|
| `darkraise-aot`, native, `x86-64-v3` | 516 of 516 checks pass |
| `darkraise-aot`, native, without `IlcInstructionSet` | 516 of 516 checks pass |
| `darklm`, native: `info`, `run` with and without a schema, `bench`, `embed`, `translate`, `proofread` with a small published model of each kind or a tiny one; `run`, `embed` and `translate` also on the card | all as expected |
| Core tests under the JIT: Inference, Llm, Translation, Proofreading, Documentation | 3,717 tests: 3,580 pass, 137 are skipped, most for a model that is not on the host |
| Guards, layers, portability, AOT and workflow tests of `Darkraise.Tests` | 1,193 pass |
| Replay of all committed fuzz inputs, with the tests of the targets | 65,327 tests: 65,325 pass, 2 fail |
| Tool tests, with PyYAML, `make`, Node 24 and `dotnet` on the path | 2,116 tests in 131 files pass |

One sample of the README differed from its test in a line break; it was fixed, and the 104 documentation tests passed after that.

**The 2 that fail are not of this branch:** `TextTargetTests` misses two files of `Text/Unicode` in the lists of `text-shaping` and `text-paragraph`. `master` has the fix, f5424e02cb, and the branch gets it with the merge.

## Fuzzing

Each target ran for 61 minutes on its final code without a finding. The ledgers and the corpora are committed.

| Target | Time | Runs | Inputs kept |
|---|---|---|---|
| `inference-files` | 3,660 s | 20,012,461 | 1,649 |
| `inference-text` | 3,652 s | 16,269,288 | 4,900 |
| `llm-stream`, because `Llm` changed | 3,660 s | 11,137,587 | 1,385 |

A first run of `inference-text` stopped after 25 minutes: with the schema `{}` a call had the arguments `4`. That was a fault of the target. `ChatTool` takes only schemas of the type `object`, and the target gave the grammar any. It asks for the type now, the input is kept in `repros/`, and the whole time was run again.

`inference-files` and `inference-text` have new forms for embedders, for a conversation with tools and for the calls of the four forms. A new form has one selector, its own number. No stored input had one of them, so each is read as before.

## Size

`Darkraise.dll`, Release, .NET 10: 27,312,640 bytes on dd34716e8b and 27,530,240 on the branch, 218 KB or 0.8 % more. `shaders.bin` grew from 144,140 to 158,850 bytes.

## Private texts, templates and models

- A script compared the 6,127 files that the branch adds or changes, with the inputs of the fuzzers, with the glossary, the mods and the other game texts of this host: every run of seven words, and each of the 16,263 strings of the glossary with 25 characters or more as a whole. **None of them is in the repository.** One run matched, `for (int i = 0; i < 3; i...`, from a script of a mod. The binary files of the mods were not read.
- No file has a sentence of the published prompts for tools, the source of a template or the weights of a published model. The largest file of the branch is `expected.f32` of the tiny decoders, 1.7 MB.
- The copies of the research notes here leave out the templates and prompts that the originals quote.

## Gates

- Green here: 2, 3, 11, 12 and 16.
- **1 is red:** `master` went on and is on .NET 11 now. The merge is the next step. It needs the SDK 11, and most of the checks above have to be run again after it.
- **4 is red:** 14 `remote-*` targets have no campaign, which was so before. Campaigns of .NET 10 do not count after the merge.
- **14 is red, and not because of this branch:** the last nightly of `master` failed.
- They need the pushed branch: 5 and 15 (the push run), 13 (scenes), and the sweep with 6 and 10.
- The reviewer judges 7 and 8. 9, 17, 18, 19 and 20 do not apply.

## For the owner to decide

- `tie_word_embeddings`: where the outer and the inner settings of a model differ, the engine follows the inner one, and transformers the outer one.
- Float weights of language models on a card: the same bits in every step would cost about a fifth of the speed of reading, see [local-models.md](local-models.md).
- The fixed order of Qwen3.5's parameters can lose an argument that is not required; one in 19 calls of the 4B model did so.
- Whether the marks of a call are banned in a request without tools, and whether an answer may make any number of calls.
- `default_prompt_name` of an embedder is not used, and its added words that are not special are not found as tokens.
- `use_sliding_window: true` without a `sliding_window` runs without a window.

## Open

- No card but the RTX 2060, and no Windows, Mac or Arm machine has run this code. The CI job `inference-vulkan` did not run with it; its least number of tests is 225 now, by the count of new tests.
- Gemma 3 12B was not tried. Qwen3.5 9B was loaded and answered, and was not measured.
- Qwen3.5-0.8B in Q4_K_M calls the right tool in 7 of 10 questions, with 8 bits in 10. No test holds the 7.
- The grammar of the tools of a request is built on the thread of the caller, up to a second for the largest that is allowed.
- The corpus of tiny models has 19,767 bytes left of its 12,000,000.
- For a bisect: the code does not build from fc04465b5c to the commit before 5efc89f9cb, and the test project does not build at 5cf66e8618.
