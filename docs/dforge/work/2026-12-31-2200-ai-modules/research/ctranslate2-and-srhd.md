# CTranslate2 models, the srhd translator, and native speed

Read and measured on 2026-12-31 and 2027-01-01. Marks: **measured** (run on this host), **read** (from the named source), **inference**, **Unknown**.
The host is a Ryzen 9 8945HX (Zen 4) with an RTX 2060, shared, with a load of 20 to 88 during the runs. Speeds are therefore given per second of
processor time (CPU s), and engines were run in turns.

Sources:

- CTranslate2 v4.9.5, commit `9682411cc1fe1251617838ea02e70fa91112159b`, MIT, <https://github.com/OpenNMT/CTranslate2>: `src/models/model.cc`,
  `src/layers/transformer.cc`, `src/decoding.cc`, `src/cpu/kernels.cc`, `src/cpu/cpu_isa.cc`, `python/ctranslate2/specs/model_spec.py`.
- `darkraise/srhd-translation` on Hugging Face: the model folder, and `packages/srhd-translator-1.2.0.zip` (SHA-256 `7a717fc8…`).
- .NET 10: `src/coreclr/tools/Common/InstructionSetHelpers.cs` and `src/coreclr/nativeaot/docs/optimizing.md` of `dotnet/runtime`, branch `release/10.0`.

The owner's glossary and the texts in the model repository are copyrighted. This file holds counts and scores only.

## 1. The model folder

`/root/.cache/darkraise-models/srhd-translation`: `model.bin` (78,412,715 bytes, SHA-256 `c7fe528a…`), `config.json`, `shared_vocabulary.json` (62,779
strings), `vocab.json` (62,518), `added_tokens.json` (261 tokens, ids 62518 to 62778), `source.spm`, `target.spm`, `tokenizer_config.json`.

Marian, 6 encoder and 6 decoder layers, width 512, 8 heads of 64, feed-forward 2048, swish, norm after the residual.
76.2 MB of int8 and 2.2 MB of f32.

## 2. The format of `model.bin`

Read from `model.cc` and `model_spec.py`; a reader written from this text left 0 bytes over (measured).

All numbers are little-endian. A string is a `u16` length that includes the final zero byte, then the bytes.

```
u32 binary version (6)     string specification ("TransformerSpec")     u32 revision (7)
u32 number of variables (278)
  each: string name, u8 rank, u32 dimensions[rank], u8 type, u32 byte count, raw data (no alignment)
u32 number of aliases (3)
  each: string alias, string target
```

- Types: 0 f32, 1 i8, 2 i16, 3 i32, 4 f16, 5 bf16.
- An alias also holds for `<name>_scale` and `<name>_zero`. Here `decoder/projection/weight` and `encoder/embeddings_0/weight` are
  `decoder/embeddings/weight`, and the encoder's position table is the decoder's.
- `<name>_scale` has one f32 for each row: real value = i8 / scale, where scale = 127 / largest absolute value of the row.
- Fused layers: self attention `linear_0` = Q, K, V (1536 rows), `linear_1` = output; cross attention `linear_0` = Q, `linear_1` = K, V (1024),
  `linear_2` = output; `ffn/linear_0`, `ffn/linear_1`; `layer_norm/gamma`, `layer_norm/beta`.
- Attributes are variables of rank 0: `activation` 2 = swish, `num_heads` 8, `pre_norm` 0, `scale_embeddings` 22.627417,
  `start_from_zero_embedding` 1. The position table is `[512, 512]`; the output has a bias `decoder/projection/bias`.
- The epsilon of the layer norm is 1e-5 when `config.json` says null and a `beta` exists.
- `<pad>` (62517) is in the output vocabulary and not suppressed: CTranslate2 drops it only where it is the last token, and here the added
  tokens follow it. An engine has to ban it.

## 3. Arithmetic

For each input row `x` of a product:

```
s = 127 / max|x|      (1 when the row is zero)
q = round_half_even(x * s + 128) - 128        the +128 is done in f32, before rounding
y = (q · w) * (1 / s) / scale + bias, then the activation
```

Then the residual is added and the layer norm applied. The first decoder input is a zero vector plus row 0 of the position table.

A numpy version of these lines gives CTranslate2's logits of the first step to 3e-6 on the three sentences tried, in int8 (measured).

**What "the same ids" can mean** (measured):

- The int8 rounding makes tiny float differences large. Relative noise of 1e-7 on the values before rounding moves logits by up to 0.6 to 0.9.
- CTranslate2 forced to its AVX-512 code gives the same ids as its AVX2 code in 53 of 120 texts; its AVX code in 55 of 120. The largest difference of a score is 0.051.
  (Its AVX-512 code runs only on request, by `CT2_FORCE_CPU_ISA`.)
- Its result does not depend on the batch (24 of 24 alone, in groups of 8, and of 32) or on a second run.
- The C# prototype gives the same ids as the AVX2 code in 30 of 64, 67 of 150 and 133 of 300 texts, so it is as near to CTranslate2 as CTranslate2 is to itself.

So equal ids for int8 are no usable test. Equal logits of the first step on short texts, an agreement at least that of CTranslate2 with itself, and equal
scores against a reference are. Exact ids can be asked of the float32 base model, which has no such rounding (inference).

## 4. Beam search of CTranslate2

It differs from the rules of transformers in `models-and-tokenizers.md` 8.2 (read in `decoding.cc`, confirmed by the prototype):

1. Each step takes the best `2B` candidates of a sentence; the first step starts from one beam.
2. Among the first `B` of them, one that ends in `</s>` is registered as finished and replaced by the next candidate that does not end.
3. A sentence stops when `B` hypotheses are finished, or at the length limit.
4. `</s>` is banned at step 0 (minimum length 1).
5. The score is the sum of log-probabilities divided by `length ^ penalty`, and **the length counts `</s>`** (confirmed: with it the scores agree to four digits).

## 5. The worker of version 1.2.0

The zip holds **no Python and no sources**. The worker is a compiled native C++ program for Windows that links CTranslate2 and SentencePiece. It was read
as data (strings and disassembly) and never run. So what follows was read from machine code.

| Question | Answer |
|---|---|
| Protocol | JSON lines on standard input and output, protocol 2. It says `hello` with `protocol`, `rules_version`, `threads`, `base_model`; takes `translate`, `tokenize`, `quit`; answers `progress`, `result` (`outputs`, `truncated`, `scores`, `lengths`, `ms`), `tokens`, `error`, `fatal` |
| Arguments | `--package <root>`, `--threads n`, `--chunk n`, and two hidden checks |
| Placeholders | It protects nothing. A span `⦃…⦄` that is in `added_tokens.json` becomes that one token; the text between goes to `source.spm` |
| Category tags | It chooses none; a tag is part of the text it is sent |
| Splitting | None. A text is cut at 511 pieces plus `</s>`, and `truncated` is set |
| Decoding | beam 4, at most 512 tokens in and 512 out, scores returned. Everything else is CTranslate2's default: length penalty 1, patience 1, no repetition penalty, unknown tokens allowed |
| Batches | 32 texts in the given order, one replica, int8, threads = physical cores, at most 16 |
| After decoding | `</s>`, `<pad>`, `<unk>` are dropped, `target.spm` decodes, the ends are trimmed |
| Checks and repair | None |

So protection, category choice, checks and repair live in the program that calls the worker, the modder, whose sources are not on this host.
Those rules (`rules_version` 1) are **Unknown**.

`model-manifest.json` reports chrF 53.0 and BLEU 32.7 on its test rows and placeholders kept in 87.1 % of 31, 97.0 % of 33 and 92.1 % of 38 rows of three sets.
The model card reports 500 held-out rows: chrF++ 51.8, placeholders intact 92.8 %, 6.6 strings/s on a CPU that it does not name here.

## 6. What the markers mean

Measured as the likelihood that the model gives to the glossary's own translations, with the tokens written in different ways:

- `V` is for values such as `<Player>`; `T` for format tags such as `<br>`, `<clr>`, `<color=…>`. Each class is numbered from 0.
- Each occurrence gets a new number, also a repeated token (mean log-probability of a marker -0.302, against -0.338 with a shared number). One counter for both classes, or a start at 1, is worse.
- `F` works moderately; its meaning is Unknown. `N` was never trained (about -17).
- A category tag at the start changes less than 0.01 a token.

**Order.** In the glossary's translations the format tags keep their order in 702 of 702 rows with several tags; values change places in 100 of 1,436 (measured).

**Spaces.** Spaces beside a marker do not reach the model: both spellings give the same tokens (measured). They have to be put back by rule. A rule that takes the
space from the source side of the marker, corrected by the punctuation that now stands beside it, rebuilds 3,999 of 4,187 reference rows exactly (95.5 %), and 98.8 % of the sides (measured, `tmp/sp.py`).

**Vocabulary.** The pieces of `target.spm`, the markers and `</s>` are 32,258 of 62,779 rows. The reference engine wrote none of 24,527 tokens outside them.
With only these rows the projection takes a third to a half of its time, and the agreement with CTranslate2 is unchanged (30 of 64 texts, 29 before; measured).

## 7. The glossary as a test set

`/root/base_gloss.json` (UTF-16 LE): 13,102 pairs, 1.62 million source characters, median 56, 90th percentile 318, longest 2,212.
4,313 rows have tokens, 337 distinct ones in 9,283 places, at most 26 of one class in a row. In 4,187 of them (97.1 %) the reference has all tokens of the source; the others cannot be scored for tokens.
3,442 rows are one word. No source is there twice. 5,922 rows have more than one sentence. In tokens: 538 rows over 128, 114 over 256, 6 over 512, longest 659.

The model was trained on the text of the base game, so every score on it flatters this model.

## 8. Speed and quality

### 8.1 Engines

All with beam 4, one thread, batches of 32 in the given order. "Native" is the C# prototype (`tmp/mar`) published with NativeAOT.

Processor seconds for the same 64 strings, two rounds, each engine once in a round (measured):

| Engine | Round 1 | Round 2 | Against CTranslate2 |
|---|---|---|---|
| CTranslate2 4.9.5, int8, AVX2 | 27.9 | 23.9 | 1 |
| Native, `x86-64-v3`, whole vocabulary | 30.7 | 23.2 | 0.9 to 1.0 |
| Native, `x86-64-v3`, target vocabulary | 18.7 | 19.6 | 1.2 to 1.5 |
| Native, `x86-64-v4`, target vocabulary | 17.2 | 15.7 | 1.5 to 1.6 |
| Native, `avx`, target vocabulary | 40.1 | 32.6 | 0.7 |
| Native, baseline, target vocabulary | 37.6 | 40.1 | 0.6 to 0.7 |

- Order matters: CTranslate2 took 99.6 CPU s for 565 rows sorted by length and 128.9 in the given order, which is how the worker sends them. Sorting is worth 1.3.
- One beam is 1.8 times as fast as four in CTranslate2 and keeps as many markers (286 of 300).
- Loading and packing the model takes the prototype 70 to 140 ms.
- For `x86-64-v3` the time goes to: dense products 7.0 s, projection 4.4, attention 3.7, encoder 1.9, best tokens 0.3, layer norms 0.1.

The reference with 4 threads on the loaded host did 7.6 strings/s on 565 rows.

### 8.2 Markers

300 rows with markers, 4 threads, the same prototype:

| | Markers intact | Format tags in order | chrF++ | At the limit of 512 |
|---|---|---|---|---|
| CTranslate2 | 286 | 294 | 52.8 | 4 |
| Prototype, free | 286 | 293 | 52.7 | 4 |
| Prototype, constrained | **296** | 298 | 52.7 | 4 |

*Constrained* means: a marker may be written only while it is still open, format tags only in the order of the source, and `</s>` only when no marker is open. 178 steps were changed by it. It costs no time and no chrF++.

The four rows that are still not intact are exactly the four that never end: they repeat themselves until the limit. Sources of 49, 155, 263 and 315 tokens do this.

- No other row of 565 is longer than `2 * source + 32` tokens, so that limit finds an endless one early.
- Translated sentence by sentence, two of the four rows are repaired, and 26 of 29 sentences are good. Cut at the markers instead, only 25 of 33 pieces are good, so short fragments loop more often.
- A ban on repetition repairs all four: a group of 1 to 16 tokens may not follow itself a third time. Measured on 2027-01-01 with the engine: 8-bit rows, 4 beams, the constraint, the limit of `2 * source + 32`. The vector widths round differently, so each gives slightly other translations:

| | 512 bits | 256 bits | 128 bits |
|---|---|---|---|
| The 300 rows, whole: good without the ban | 295 | 295 | 296 |
| The same with it | 299 | **300** | **300** |
| Translations that the ban changed | 9 | 11 | 8 |
| The 29 sentences of the four rows: good without it | 25 | 25 | 26 |
| The same with it | **29** | **29** | **29** |

*Good* means: ended before the limit, every marker once, format tags in order. What the ban does to the wording of translations that were good before was not judged.
- No output of any engine had Cyrillic letters.

chrF++ was computed with sacreBLEU 2.6.0 against the glossary's translation with the same markers.

## 9. SIMD under NativeAOT

SDK 10.0.405, ILCompiler 10.0.16, linux-x64, published here; a product of the packed 16-row layout, one thread (measured; the clock of the test is coarse):

| `IlcInstructionSet` | `Avx2`, `Fma` | `Avx512BW` | Best kernel | GMAC/s |
|---|---|---|---|---|
| none (baseline) | false | false | 128 bits | 23 |
| `avx` | true, asked at run time | false | 256 | 109 |
| `x86-64-v3` | true | false | 256 | 164 |
| `x86-64-v4` | true | true | 512 | 164 |
| JIT, for comparison | true | true | 256 / 512 | 164 / 109 |

- A baseline program cannot reach AVX2 from managed code by any check at run time: the class says false, and the compiler has removed the code (read and measured).
- The property belongs to the **program**. A library cannot set it for the programs that use it.
- With `avx`, `Vector256.IsHardwareAccelerated` is false although `Avx2.IsSupported` is true, so kernels must test the instruction classes. In the whole translator this setting is much slower than `x86-64-v3` (8.1).
  The likely reason is that the operators of `Vector256<T>` are then not compiled to AVX2 (inference; not taken apart).
- `X86Base.CpuId` works in a baseline program, so the engine can say that the processor has AVX2 and the program was compiled without it.
- What a program does at start on a processor without the listed instructions was not tested.
- The size of the program does not change.

## 10. Vulkan without a P/Invoke method

A prototype that uses `NativeLibrary.TryLoad`, `vkGetInstanceProcAddr` and `delegate* unmanaged` only was published natively and ran on the RTX 2060 (measured): 1.28 MB, 388 GMAC/s in a
float matrix product, 13.3 GB/s upload, 18 us for an empty submission. Without a driver `vkCreateInstance` returns -9 and nothing else happens.

**Size of shaders** (measured): one product shader is 9.1 KB, 5.5 KB after `spirv-opt -O --strip-debug`, 1.9 KB with gzip. About 44 modules would be 240 to 400 KB raw and about 100 KB
compressed in one resource (inference). `Darkraise.dll` is about 25.6 MB with about 1 MB of resources today, so this adds less than 1 %.

Installed here: glslang 15.2.0, SPIRV-Tools 2025.1.
