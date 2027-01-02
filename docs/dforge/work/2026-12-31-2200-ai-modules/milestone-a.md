# Milestone A: measured

Measured on 2027-01-01 with `tools/inference/compare.py` and `darklm evaluate`. `darklm` was published with NativeAOT and `x86-64-v3` (256 bits); the reference is CTranslate2 4.9.5, int8, called as the owner's worker does.
Host: a Ryzen 9 8945HX with 12 logical processors, shared with other programs. Its load is given with each round, because the machine was never idle.

The texts are 500 rows of the owner's glossary, drawn with seed 7: 300 with tags or values and 200 without, 24,133 tokens. The model was trained on these rows, so the scores compare the engines and say nothing about the model.

## Speed

Every round runs CTranslate2 and then `darklm`, 4 beams. Texts per second; no text failed in any round. All gates hold, also in the worst round.

| Threads | Load | CTranslate2, 32 in the given order | The same, sorted by length | darklm | Ratio, given | Ratio, sorted |
|---|---|---|---|---|---|---|
| 4 | 23 | 8.37 | 9.47 | 19.01 | 2.27 | 2.01 |
| 4 | 51 | 9.19 | 10.24 | 20.79 | 2.26 | 2.03 |
| 4 | 94 | 9.19 | 11.16 | 21.00 | 2.29 | 1.88 |
| 4 | 108 | 7.80 | 10.03 | 19.12 | 2.45 | 1.91 |
| 4 | 54 | 8.84 | 11.26 | 20.27 | 2.29 | 1.80 |
| 8 | 25 | 5.33 | 8.24 | 27.31 | 5.12 | 3.31 |
| 8 | 27 | 5.54 | 6.86 | 25.69 | 4.64 | 3.74 |
| 8 | 87 | 3.52 | 5.30 | 23.60 | 6.70 | 4.45 |
| 8 | 93 | 3.76 | 5.55 | 27.54 | 7.32 | 4.96 |
| 8 | 15 | 4.83 | 7.10 | 25.16 | 5.21 | 3.54 |

With 1 thread the two orders ran in calls of their own, each with its own run of `darklm`:

| Load, given / sorted | CTranslate2, given | darklm | Ratio | CTranslate2, sorted | darklm | Ratio |
|---|---|---|---|---|---|---|
| 27 / 12 | 3.90 | 8.32 | 2.13 | 4.90 | 8.37 | 1.71 |
| 58 / 25 | 3.87 | 8.00 | 2.07 | 5.01 | 8.16 | 1.63 |
| 79 / 153 | 4.26 | 8.17 | 1.92 | 5.05 | 6.94 | 1.37 |
| 159 / 49 | 3.92 | 6.92 | 1.77 | 5.48 | 8.25 | 1.51 |
| 37 / 53 | 3.76 | 8.01 | 2.13 | 4.90 | 8.12 | 1.66 |

| Gate | Wanted | Best of five | Worst of five |
|---|---|---|---|
| 1 thread, given order | 1.5 times | 2.13 | 1.77 |
| 4 threads, given order | 1.5 times | 2.45 | 2.26 |
| 1 thread, sorted | 1.2 times | 1.71 | 1.37 |
| 4 threads, sorted | 1.2 times | 2.03 | 1.80 |
| 8 threads | 15 texts/s | 27.5 | 23.6 |
| Loading the model | under 0.5 s | 0.09 s | 0.24 s |

The five rounds ran before the translator learned to repair numbers and to give each text its category. One more round of each case with that code, at loads of 88 to 172:

| Threads | darklm | Ratio, given | Ratio, sorted |
|---|---|---|---|
| 1 | 7.39 and 8.36 | 1.89 | 1.64 |
| 4 | 19.69 | 2.06 | 1.69 |
| 8 | 23.32 | 6.41 | 4.34 |

- CTranslate2 gets slower from 4 to 8 threads here, which the load of the host may explain. So the ratios with 8 threads say little about an idle machine; the gate there is a number of texts.
- The time of `darklm` has the tokenizer, the checks and the second tries in it. That of CTranslate2 is its calls alone.

## Is the engine as good as CTranslate2?

Yes. 500 texts, both with 4 beams and the same source tokens:

| | darklm, 256 bits | CTranslate2, AVX2 | CTranslate2, AVX-512 | CTranslate2, AVX |
|---|---|---|---|---|
| Same translation as CTranslate2 with AVX2 | 292 | - | 302 | 298 |
| Same ids as CTranslate2 with AVX2 | - | - | 302 | 297 |
| chrF++ | 54.59 | 53.83 | 53.91 | 53.63 |
| chrF++ of the 486 texts whose tokens both kept | 55.24 | 55.15 | - | - |
| Tokens kept, of 300 | 300 | 286 | 286 | 285 |

- CTranslate2 agrees with itself in 60 % of the texts when only its instruction set changes, and we agree with it in 58 %. So differences are the rounding of int8, not an error.
- `darklm` gives texts and no ids, so its row compares the text. For CTranslate2 both counts are there and differ by one at most.
- chrF++ is 0.1 apart where both translations are usable. The 0.8 over all texts come from those that lost a tag or value, or never ended, in CTranslate2.

## Are tokens safe?

All 4,313 rows with tags or values, 4 threads, `darklm evaluate --with-tokens`:

| | Rows |
|---|---|
| Translated | 4,311 (99.95 %) |
| of these in parts, because the first try failed the check | 35 |
| Errors, the caller keeps the original | 2 |
| Successes with a changed, missing or moved token | **0** |

The two errors are long texts with many `<br>` directly after a full stop, where `SentenceSplitter` does not cut.

**The ban on repetition** is used for second tries only. As a test it was switched on for the first try of 1,500 rows with tokens: 28 translations changed. By chrF++ 9 of them were better, 10 worse and 9 the same within 0.5; together they fell from 50.3 to 48.4. So it stays a repair.

## Terms behind markers

3,913 names of one to three words were taken from the glossary, and their inflected forms were searched in the longer texts. 500 texts were drawn whose reference has the translation of every term, which favours forcing. Each was translated as it is, and with its terms as values that are replaced by their translation.

| | Terms | Found as it is | Found when forced | chrF++ as it is | chrF++ when forced |
|---|---|---|---|---|---|
| All 500 texts | 584 | 93.3 % | 100 % | **55.5** | 54.3 |
| Terms in the form of the glossary, 290 texts | 317 | 93.4 % | 100 % | **56.2** | 55.2 |
| Inflected terms, 210 texts | 267 | 93.3 % | 100 % | **54.8** | 53.2 |

**It does not win, so the translator does not do it by itself.** A caller can still lock a term with `MarianText.Known`. The model knows nine of ten terms by itself, and the sentence around a marker gets worse. In all texts only 1,863 of 3,018 uses have the glossary's translation in the reference, so forcing would also be wrong often.
A model that was not trained on these terms could give another result; none was at hand.

The test found an error: a value that stands in quotes was glued to the word before it when the model left the quotes out. The rule in `MarkerProtection` now puts a space there. It rebuilds 4,006 of 4,187 reference rows exactly, 4,001 before, and 98.82 % of the sides, 98.79 % before.

## What was tuned

The 1-thread profile of the decoder before the change, of 64 s in all: attention 18.7 s, the output product 15.5, the two products of the feed-forward layer 12.4. A few products and the encoder take the rest.

**Attention** read each key row once for every row and head. Keys do not stay in the near caches, and reading them costs more than the arithmetic:

| 8 heads of 64 columns, 256 bits | ns for each key and query row |
|---|---|
| Keys in the cache | 33 |
| Keys from memory, 1 query row | 205 |
| 4 query rows together | 84 |
| 8 query rows together | 57 |

The kernel now reads four key rows at a time for all heads and up to four query rows. The results have the same bits. Attention fell to about 13 s in the profiles of two builds on the way, with blocks of 8 rows. Builds in turns, 167 texts, least processor time of three rounds:

| Threads | Before | After | |
|---|---|---|---|
| 1 | 24.1 s | 21.8 s | 10 % less |
| 4 | 36.4 s | 34.8 s | 4 % less |

An earlier series of three rounds gave 7 % and 4 %. Blocks of 8 rows are faster in the kernel alone, but not in the translator: with 8 threads blocks of 4 gave 29.8 texts/s and blocks of 8 gave 25.4.

These changes gave nothing beyond the noise of about 10 %, so the values stay as they were (4 threads, 4 rounds each, best texts/s):

| Value | Kept | Others |
|---|---|---|
| Time that a worker spins | 50 us: 22.2 | 10 us: 21.3; 200 us: 20.4 |
| Tiles of a product for each thread | 8: 22.2 | 4: 21.2; 16: 22.3 |
| Most work of a tile | 2 Mi: 23.1 | 512 Ki: 22.3; 8 Mi: 22.8 |
| Least work of a tile | 256 Ki: 23.1 | 64 Ki: 22.9 |
| Rows of a tile | 32: 23.1 | 8: 23.0 |
| Numbers of a chunk | 16 Ki: 23.1 | 4 Ki: 22.7; 64 Ki: 22.2 |

Also without a gain: cache rows that lie together for each text, and fetching key rows ahead.

## The setting `avx`

The whole translator is as fast with `avx` as with `x86-64-v3`, here on 167 texts in turns, three rounds each, median and best texts/s at a load of 15 to 75:

| Threads | `x86-64-v3` | `avx` |
|---|---|---|
| 1 | 7.57, best 7.64 | 7.38, best 7.82 |
| 4 | 18.29, best 18.93 | 18.51, best 19.71 |

Beside CTranslate2 on the 500 texts, one round each at a high load: 1 thread 7.03 against 3.86 in the given order (1.8 times), 4 threads 17.72 against 8.58 (2.1 times) and 9.35 sorted (1.9 times). So the gates hold with `avx` too. A processor without AVX2 was not at hand.
