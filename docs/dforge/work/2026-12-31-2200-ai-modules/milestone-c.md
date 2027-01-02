# Milestone C: measured

Measured on 2027-01-01 with `darklm`, published with NativeAOT and `x86-64-v3` (256 bits), on the Ryzen 9 8945HX of the host with its 12 logical processors, which other programs share. The reference is llama.cpp b13865, the version of the research.

## Speed on the processor

Qwen3-1.7B Q4_K_M from `unsloth/Qwen3-1.7B-GGUF` at revision `d7f544ee`. In each round `llama-bench` ran directly before `darklm bench`, and both repeated each case five times; the table has the best of each five, in tokens per second. Generation writes 64 tokens with 4 threads. The prompt is read with 8 threads, 256 tokens by llama.cpp and 251 by `darklm`.

| Load | Prompt, llama.cpp | darklm | Ratio | Generation, llama.cpp | darklm | Ratio |
|---|---|---|---|---|---|---|
| 25 | 470.0 | 507.5 | 1.08 | 41.4 | 37.4 | 0.90 |
| 24 | 379.6 | 394.6 | 1.04 | 36.1 | 33.9 | 0.94 |
| 7 | 452.8 | 498.4 | 1.10 | 40.8 | 39.3 | 0.96 |
| 8 | 452.0 | 488.5 | 1.08 | 42.0 | 40.5 | 0.96 |
| 9 | 448.3 | 510.3 | 1.14 | 42.7 | 39.7 | 0.93 |

| Gate | Wanted | Worst round |
|---|---|---|
| Generation, 4 threads | 0.75 | 0.90 |
| Prompt of 256, 8 threads | 0.55 | 1.04 |

**Both gates hold in every round**, so nothing was tuned. Loading takes 0.46 to 0.61 s.

- The prompt of llama.cpp is random tokens, and that of `darklm` is text that goes through the tokenizer. Its time has the choice of the first token in it.
- The time of a generation in `darklm` has the last row of the prompt in it, whose other rows are in the cache.
- llama.cpp reads prompts faster here than in the research, 448 to 470 instead of 358 tokens per second. The ratio is to the run beside it.

## Speed on the graphics card

Measured on 2027-01-01 on the RTX 2060 with Vulkan 1.4.329, with the same model file, llama.cpp b13865 and `darklm` from NativeAOT. The load of the host was 66 to 77, because others built on it. In each round llama.cpp ran directly before `darklm`, and the table has the best of five, in tokens per second.
The prompt of llama.cpp is 512 tokens without cooperative matrices and integer dot products, as the gate says; that of `darklm` is a text of 513. Generation writes 64 tokens, behind a prompt of 12 tokens where llama.cpp starts with none, and behind 513 where it has 512.

| Round | Prompt, llama.cpp | darklm | Ratio | Generation, llama.cpp | darklm | Ratio | Behind 512, llama.cpp | darklm | Ratio |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 2,000 | 1,623 | 0.81 | 171.9 | 142.2 | 0.83 | 162.3 | 132.4 | 0.82 |
| 2 | 1,986 | 1,613 | 0.81 | 175.4 | 140.7 | 0.80 | 165.4 | 131.4 | 0.79 |
| 3 | 1,974 | 1,606 | 0.81 | 174.7 | 140.6 | 0.80 | 165.1 | 131.6 | 0.80 |
| 4 | 1,965 | 1,598 | 0.81 | 173.7 | 140.0 | 0.81 | 164.9 | 130.8 | 0.79 |
| 5 | 1,951 | 1,597 | 0.82 | 172.9 | 139.8 | 0.81 | 163.9 | 131.3 | 0.80 |

| Gate | Wanted | Worst round |
|---|---|---|
| Generation, one sequence | 0.70 | 0.79 |
| Prompt of 512 | 0.75 | 0.81 |

**Both gates hold in every round.** The first version missed both: 890 tokens per second of a prompt and 88 of an answer. What changed that, in milliseconds on the card for a step of 512 tokens and for one token behind 500:

| Change | 512 tokens | 1 token |
|---|---|---|
| The first version | 567 | 13.3 |
| Rows of a text share the keys that they read; four words of a key are read at once; products of the same rows round them once | 340 | 8.5 |
| Calls that need nothing of each other run side by side | 335 | 7.5 |
| Tiles of 32 rows and 128 outputs | 307 | the same |
| Attention in parts of 16 keys, and smaller groups for the products of one row | 306 | 7.2 |

- With each call measured by itself, which takes 314 ms altogether, the products take 279, attention 15 and all others 20.
- A step of 257 tokens takes 193 ms and one of 129 takes 112, so texts that are being written wait about 0.2 s for 256 tokens of another prompt.
- The translator gained too: 144 short texts that were made for this, 532 to 630 texts per second.

## Are the answers right?

**Hy-MT3-1.8B Q8_0** translated the first ten Russian lines of `neutral.json` through `ChatTranslator` with `TranslationPrompts.HunYuan`, always with the likeliest token, and four at the same time. The server of llama.cpp got the same prompts, written by its own template engine.

| | Equal, of 10 | Wanted |
|---|---|---|
| Texts | 10 | 9 |
| Token ids, with the end | 10 | 9 |

**Typed answers.** Qwen3-0.6B Q8_0 fills a record of two texts and a truth value rightly from one sentence, and with its reasoning on it gives the reasoning and the answer apart. Both are in `PublishedModelsTests`, which runs when the files of `models.py fetch decoders` are there.

**Templates.** The file of `unsloth` has another template than Qwen's own, with the filters `first` and `last`. They were missing, so the model could not be loaded; now they are there.

**The card against the processor.** Qwen3-0.6B Q8_0 and SmolLM2-135M in Q4_K_M and Q5_K_M continue five prompts by 64 tokens each, and the card reads what the processor wrote.

- With floats on both sides every one of the 320 tokens of each model is the same, or a tie within 0.001 of the largest logit.
- **With rows of 8 bits, which is how the models run, they are not all the same:** 8 of 320 differ for Qwen3-0.6B and 10 for SmolLM2 Q4_K_M, with gaps of up to 0.37 between the two logits. The processor differs from itself as much: its kernels with 128 bits give other tokens than those with 256 in 11 places for both models. Both backends agree within about 5e-7 up to the first number that is rounded the other way, and from there on the difference grows.

Both are tests of `PublishedDecodersTests`.

## Proofreading with a local model

`darklm proofread book.epub --chat Qwen3-1.7B-Q4_K_M.gguf`, without reasoning and always with the likeliest token, on the book with 50 planted errors of the tests of `Darkraise.Proofreading`:

| | Qwen3-1.7B, Q4_K_M | The published GECToR model |
|---|---|---|
| Errors found, of 50 | 27 | 23 |
| of these corrected exactly | 22 | 23 |
| Edits where no error is | 2 | 0 |
| Edits in the same book without errors | 1 | 0 |

One book takes about 25 s with 5 processors. One small book says little about other texts, and the two models were not tried together.

A larger model was tried and did not fit: Qwen3-4B Q4_K_M needs 2.9 GiB with one text at a time, and a program under the 6 GB cap of this host may use 2.7. `Load` says so.

## Not measured

- Cards of other makers, and several texts at the same time on the card. On a driver that computes on the processor (lavapipe) the tests pass.
- An idle host, and a processor without AVX2.
