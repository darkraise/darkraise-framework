# Local models: measured

Measured on 2027-01-02 with `darklm`, published with NativeAOT and `x86-64-v3` (256 bits), on the Ryzen 9 8945HX of the host with its 12 logical processors and the RTX 2060 (driver 595.99.02, Vulkan 1.4.329). Other programs share the host; the load stands beside each round. The reference is llama.cpp b13865.

In each round `llama-bench` ran directly before `darklm bench`, both repeated each case five times, and a table has the best of each five, in tokens per second. `tools/inference/compare.py read`, `write` and `embed` do that.

- `llama-bench` reads random tokens, `darklm` English prose that goes through its tokenizer. The length of its prompt stands in the table.
- Writing is 64 tokens, the likeliest each time, behind a prompt of 7 or 8 tokens. Its time runs from the first token to the last.
- The numbers of Gemma 3 1B, Qwen3.5 2B, bge-m3 and the prompt of 2,064 are from 5efc89f9cb, before the change of attention below, which touches only the card. All others are from the code with it.
- On the card llama.cpp reads prompts without cooperative matrices and integer products, as in [milestone C](../2026-12-31-2200-ai-modules/milestone-c.md), and writes with all that the card can do.

## Gates

**Every gate holds in every round.**

| Case | Wanted | Worst round | Best round |
|---|---|---|---|
| Gemma 3 1B Q4_K_M, processor, writing, 4 threads | 0.70 | 0.78 | 0.84 |
| the same, prompt of 256, 8 threads | 0.50 | 0.84 | 1.19 |
| Gemma 3 4B Q4_K_M, card, writing | 0.70 | 0.82 | 0.83 |
| the same, prompt of 512 | 0.70 | 0.79 | 0.79 |
| the same, prompt of 2,048 | 0.60 | 0.75 | 0.75 |
| Qwen3.5 2B Q4_K_M, processor, writing, 4 threads | 0.70 | 0.95 | 1.04 |
| the same, prompt of 256, 8 threads | 0.50 | 0.80 | 0.87 |
| Qwen3.5 4B Q4_K_M, card, writing | 0.60 | 0.86 | 0.87 |
| the same, prompt of 512 | 0.60 | 0.84 | 0.85 |
| bge-m3, 64 texts of 127 tokens on average, processor, 8 threads | 0.60 | 0.84 | 1.23 |

## Language models on the processor

| Model | Load | Prompt, llama.cpp | darklm | Ratio | Writing, llama.cpp | darklm | Ratio |
|---|---|---|---|---|---|---|---|
| Gemma 3 1B, 253 tokens | 6 | 501 | 595 | 1.19 | 53.9 | 44.7 | 0.83 |
| | 7 | 628 | 529 | 0.84 | 58.1 | 45.1 | 0.78 |
| | 7 | 560 | 534 | 0.95 | 52.5 | 43.9 | 0.84 |
| | 9 | 611 | 559 | 0.91 | 52.9 | 42.9 | 0.81 |
| | 9 | 500 | 551 | 1.10 | 52.5 | 42.9 | 0.82 |
| Qwen3.5 2B, 255 tokens | 9 | 506 | 433 | 0.86 | 35.5 | 37.0 | 1.04 |
| | 8 | 477 | 382 | 0.80 | 35.4 | 34.8 | 0.98 |
| | 8 | 493 | 424 | 0.86 | 33.8 | 32.7 | 0.97 |
| | 7 | 506 | 428 | 0.85 | 35.3 | 35.6 | 1.01 |
| | 8 | 483 | 418 | 0.87 | 35.9 | 34.2 | 0.95 |

## Language models on the card

| Model | Case | llama.cpp, five rounds | darklm | Ratio |
|---|---|---|---|---|
| Gemma 3 4B | writing | 82.7 to 83.9 | 68.5 to 69.3 | 0.82 to 0.83 |
| | prompt of 510 | 880 to 886 | 697 to 702 | 0.79 |
| | prompt of 2,075 | 850 to 854 | 637 to 638 | 0.75 |
| Qwen3.5 4B | writing | 73.3 to 73.8 | 63.8 to 64.0 | 0.86 to 0.87 |
| | prompt of 512 | 746 to 748 | 630 to 631 | 0.84 to 0.85 |
| | prompt of 2,064, two rounds | 731 to 733 | 594 to 595 | 0.81 |

The load was 10 to 14. Loading takes 1.1 to 1.3 s.

## Embeddings

bge-m3 from its folder, with 8-bit blocks, against its Q8_0 file, which llama.cpp reads one text at a time. Tokens per second, 8 threads, 8,127 tokens:

| Load | llama.cpp | darklm | Ratio |
|---|---|---|---|
| 15 | 1,386 | 1,221 | 0.88 |
| 17 | 1,293 | 1,261 | 0.98 |
| 16 | 1,429 | 1,194 | 0.84 |
| 18 | 1,050 | 1,296 | 1.23 |
| 19 | 1,167 | 1,176 | 1.01 |

## What was there before

The old `darklm` is dd34716e8b, the end of the epic before, with today's `bench`. Both programs ran in turns, and the order changed every round.

New divided by old, for the best and for the median of the runs; at most 3 % slower was wanted:

| Case | Runs of each | Best | Median |
|---|---|---|---|
| Qwen3-1.7B Q4_K_M, processor, writing, 4 threads | 7 | 1.01 | 1.00 |
| the same, prompt of 253, 8 threads | 7 | 1.00 | 1.00 |
| the same, card, writing | 4 | 1.00 | 1.00 |
| the same, card, prompt of 507 | 4 | 1.00 | 1.00 |
| the same, card, prompt of about 2,000 | 4 | 0.99 | 0.99 |
| translator, 500 texts, 4 threads | 5 | 0.98 | 0.99 |
| translator, 500 texts, 1 thread | 10 | 0.99 | 1.01 |
| translator, 500 texts, card | 6 | 1.08 | 1.08 |

Writing on the processor was measured before with 4 runs at a load of 14: 0.93 and 0.97. The 7 runs at a load of 8 and 5 runs before the last change, which is for the card alone, (1.01 and 1.04) do not show that, so it was the host. Single rounds of the translator lie between 0.93 and 1.03.

### The older gates

| Case | Wanted | Measured, worst to best of the rounds |
|---|---|---|
| Qwen3-1.7B Q4_K_M, card, writing | 0.70 | 0.85 to 0.87 |
| the same, prompt of 507 | 0.75 | 0.81 |
| the same, processor, writing, 4 threads | 0.75 | 1.00 to 1.08 |
| the same, prompt of 253, 8 threads | 0.55 | 0.97 to 1.13 |
| the translator, 500 texts, 4 beams, 4 threads, against CTranslate2 in the given order | 1.5 times | 2.31 to 2.64 |
| the same, both sorted by length | 1.2 times | 1.96 to 2.12 |
| the same with 1 thread, given order | 1.5 times | 1.98 to 2.10 |
| the same with 1 thread, sorted | 1.2 times | 1.62 to 1.70 |
| the translator with 8 threads | 15 texts/s | 31.7 to 36.3 |
| loading the translator on the processor | under 0.5 s | 0.07 to 0.12 s |
| the translator on the card against 8 threads of the processor | 3 times | 3.9 to 4.5; 139.8 to 143.2 texts/s against 31.7 to 36.3 |

## What was tuned

**Attention on the card with shared keys.** Rows that are read together can share the keys of their text, which is two to three times as fast for a long prompt. A group of eight rows then reads the keys of its texts one after the other, so a step lasts as long as the group with the most texts. The old rule, four rows a text on average, took this way also for short prompts, and for prompts beside texts that are being written. One attention with 2,048 keys, in milliseconds:

| Heads | Rows of a prompt and single rows | Old choice | New choice |
|---|---|---|---|
| 8 of 256 columns | 8 and 0 | 1.25 | 0.31 |
| | 32 and 7 | 8.2 | 1.2 |
| | 64 and 3 | 3.7 | 1.9 |
| | 256 and 7 | 11.4 | 8.3 |
| | 448 and 3 | 9.5 | 9.5 |
| 16 of 128 columns | 32 and 7 | 3.6 | 1.1 |
| | 128 and 7 | 4.3 | 3.4 |
| | 256 and 3 | 3.4 | 3.4 |

Now a step shares its keys only when the card has 56 groups for each text of its fullest group. Over 320 sizes of steps, with 4 to 32 heads of 64, 128 and 256 columns, that is at most a sixth slower than the better way and 0.1 % over all. Both ways give the same bits. A prompt alone in steps of 512 is as fast as before.

## What was tried and not kept

- **Less estimated work for attention.** A plan counts all rows of the cache for each row, and so has more submissions than it needs. With the true number Qwen3-1.7B reads a prompt 1 % faster. The plan does not know that number, and the estimate guards against submissions that are too long.
- **The same bits for float weights in every step.** With F32, F16 or BF16 weights the card adds the products of few rows in another order than those of many, and only the latter with 16 bits. So a language model with such weights can write another token where two are close, depending on what shares its steps. Qwen3.5-0.8B in BF16:

| Tokens per second | As it is | One order, 32 bits |
|---|---|---|
| Prompt of 512 | 2,430 to 2,440 | 1,980 (measured with 32 bits alone) |
| Prompt of 7 | 640 | 261 |
| Writing | 150 to 156 | 139 to 145 |

  The large tiles for single rows too gave 14 tokens per second. `QuantizeWeights = true` avoids the difference on a card with integer products.

## Checks

- `Inference.Vulkan` with the validation layer 1.4.309 and its checks of synchronization: 246 tests pass. The layer reported itself for 284 instances and had no error and no warning.
- With the published files of Qwen3 0.6B, SmolLM2 135M and Gemma 3 270M the card writes what the processor writes: 9 of 9 tests.
- All tests of `Inference`: 2,183 pass, 136 need model files or something else the host lacks and are skipped.
- `darkraise-aot`, native, `x86-64-v3`: 516 of 516 checks pass.
- `shaders.bin` has 158,850 bytes.

## Not measured

- An idle host, cards of other makers, Windows, and a card with 16 KiB of shared memory.
- Several chats at once with a whole model: the table of attention is that of the node alone.
- Gemma 3 12B and Qwen3.5 9B against llama.cpp.
