# Models, file formats and tokenizers: implementation reference

Read date of every source and Hub page: 2026-12-31. Byte sizes are the Hub API's `size` values.

How each fact is known:

- **[V]** verified by running: an independent implementation written from the text below gave the same numbers as the
  reference (transformers 5.27.1 with torch 2.16.0 on CPU, tokenizers 0.23.3, `gguf-py`, or KenLM built from source).
- **[S]** read in the source or on the model page named next to it; not executed.
- **[I]** inference. **Unknown** means it was not settled.

Untagged statements in a section carry the tag of the section heading.

Sources, by commit:

| Name | URL | Commit |
|---|---|---|
| ggml | https://github.com/ggml-org/ggml (`docs/gguf.md`, `src/ggml-quants.c`, `src/ggml-cpu/quants.c`) | f60c9ab38a |
| llama.cpp | https://github.com/ggml-org/llama.cpp (`gguf-py/`, `conversion/`, `src/llama-vocab.cpp`, `src/llama-model.cpp`, `src/llama-grammar.cpp`, `grammars/README.md`) | e805ea6e42 |
| transformers | https://github.com/huggingface/transformers (`models/*/modeling_*.py`, `modeling_rope_utils.py`, `generation/`) | ecff27cf19 |
| tokenizers | https://github.com/huggingface/tokenizers (`tokenizers/tk-encode/src`) | cf454e3fe7 |
| sentencepiece | https://github.com/google/sentencepiece (`src/sentencepiece_model.proto`, `normalizer.cc`, `unigram_model.cc`) | 57fc3eb8a0 |
| safetensors | https://github.com/huggingface/safetensors (`README.md`, `safetensors/src/tensor.rs`) | 8265111381 |
| KenLM | https://github.com/kpu/kenlm (`lm/`, `lm/builder/`, `util/`) | 38cf695980 |
| Models | `https://huggingface.co/<repo>` and `https://huggingface.co/api/models/<repo>?blobs=true` | read 2026-12-31 |

## 1. Recommendations

### 1.1 What to run

| Use | First choice | Why | Next |
|---|---|---|---|
| Russian to English, game text | `tencent/Hy-MT3-1.8B` (Apache-2.0); GGUF repo `tencent/Hy-MT3-1.8B-GGUF`: Q4_K_M 1,348,432,160, Q8_0 1,908,528,448 | A chat-style decoder for translation; the card lists Russian, terminology lists, style and placeholder-preserving prompts. It also claims strength in game localisation, but gives that claim for the 30B-A3B model, not for this one | `tencent/Hy-MT3-7B-GGUF`: Q4_K_M 5,145,531,232, Q8_0 8,725,748,608 (both under 12 GB of weights) |
| The same, fast and deterministic | `Helsinki-NLP/opus-mt-tc-big-zle-en` (Apache-2.0 + CC-BY-4.0), 477,829,130 bytes, F16 safetensors | Marian with beam 4; card: rus-eng newstest2019 BLEU 41.6, flores101 35.2 | `google/madlad400-3b-mt` (Apache-2.0), 2.94 B parameters |
| General chat, judging, proofreading by prompt | `Qwen/Qwen3.5-4B` or `google/gemma-4-E2B-it` (both Apache-2.0, not gated) | Current small models | `Qwen/Qwen3-0.6B`, `Qwen/Qwen3-4B` (plain architecture) |
| English proofreading, tagging | `proofbird/gector-bert-en` (Apache-2.0), ONNX only, 433,118,060 | 635 edit labels, up to 5 passes | `visheratin/t5-efficient-mini-grammar-correction` (MIT) |
| Russian proofreading, tagging | `proofbird/gector-bert-ru` (Apache-2.0), ONNX only, 713,540,004 | 776 labels: commas, agreement, -тся/-ться | `ai-forever/sage-fredt5-distilled-95m` (MIT), 382,561,704, T5 |
| Punctuation and case | `oliverguhr/fullstop-punctuation-multilang-large` (MIT), 2,235,440,664, XLM-R token classification | Safetensors, plain architecture | `1-800-BAD-CODE/xlm-roberta_punctuation_fullstop_truecase` (Apache-2.0), ONNX 1,112,481,438 |
| Ranking and finding odd text | An own n-gram model (section 10) | No useful public English or Russian KenLM model was found [S] | |

No quality comparison was run here. The BLEU values are the model cards'. Which of these translates Space Rangers best is
**Unknown** and needs an evaluation on the owner's text.

Not usable without a decision: `facebook/nllb-200-*` is **CC-BY-NC-4.0**; `grammarly/coedit-large` and
`vennify/t5-base-grammar-correction` are non-commercial; Gemma 3 and `google/translategemma-*` carry the Gemma licence, and
Gemma 3 is gated; Llama 3.2 carries the Llama licence. NLLB shares its architecture with M2M100 (MIT), so supporting it costs
only a tokenizer variant.

### 1.2 Smallest models for parity tests

Use two layers of tests. **Random tiny checkpoints that we generate** (section 11) cover every branch of an architecture with a
file of a few hundred KB and no licence question. **One real small model per family** proves names, tokenizer and end-to-end text.

| Family | Real model | Licence | Bytes |
|---|---|---|---|
| Marian | `Helsinki-NLP/opus-mt_tiny_rus-eng` | Apache-2.0 | 50,743,442 safetensors F16; vocab.json 1,455,694; source.spm, target.spm 956,176 each |
| Llama | `HuggingFaceTB/SmolLM2-135M-Instruct` | Apache-2.0 | 269,060,552 |
| Qwen2 | `Qwen/Qwen2.5-0.5B-Instruct` | Apache-2.0 | 988,097,824 |
| Qwen3 | `Qwen/Qwen3-0.6B` | Apache-2.0 | 1,503,300,328; `Qwen/Qwen3-0.6B-GGUF` Q8_0 639,446,688 |
| Qwen3.5 | `Qwen/Qwen3.5-0.8B` | Apache-2.0 | 1,746,942,600; `unsloth/Qwen3.5-0.8B-GGUF` Q4_K_M 532,517,120 |
| Gemma 4 | `google/gemma-4-E2B-it` | Apache-2.0 | 10,246,621,918; `google/gemma-4-E2B-it-qat-q4_0-gguf` 3,349,516,256 |
| M2M100 | `alirezamsh/small100` | MIT | 1,330,973,772 |
| T5 | `google-t5/t5-small` | Apache-2.0 | 242,043,056 |
| T5, gated, untied head | `ai-forever/sage-fredt5-distilled-95m` | MIT | 382,561,704 |
| BERT | `google/bert_uncased_L-2_H-128_A-2` | Apache-2.0 | 17,739,144 |
| BERT, Russian | `cointegrated/rubert-tiny2` | MIT | 117,529,600 |
| XLM-R | `FacebookAI/xlm-roberta-base` | MIT | 1,115,567,652 |
| DeBERTa-v3 | `microsoft/deberta-v3-small` | MIT | 286,059,269, pickle only |
| ModernBERT | `deepvk/RuModernBERT-small` | Apache-2.0 | 138,366,344 |
| ModernBERT, Gemma tokenizer | `jhu-clsp/mmBERT-small` | MIT | 563,633,326, pickle only |

`Mistral` proper is cheap once Llama works. `mistralai/Ministral-3-3B-Instruct-2512` (Apache-2.0, 4,672,099,184) needs YaRN and one
extra attention scale; `microsoft/Phi-4-mini-instruct` (MIT, 4,903,637,712 + 2,768,428,504) needs LongRoPE, partial rotary and fused
projections. Both are cheap additions, neither is needed by the owner's uses [I].

`Qwen4` exists only as `Qwen/Qwen4-35B-A3B` (Apache-2.0, 256 experts, hyper-connections, an indexed attention, n-gram embeddings).
It is too large for the host and needs four mechanisms nothing else here uses: leave it out of the first epic [I].

### 1.3 Reading order for an implementer

Llama, Marian and BERT cover most kernels. Then: Q/K norm (Qwen3, HunYuan), sandwich norms and soft capping (Gemma), relative bias
(T5), disentangled attention (DeBERTa), and last the recurrent state of Qwen3.5, which is the only family whose cache is not a
plain key/value list.

## 2. Weight containers

### 2.1 GGUF v2 and v3 [S: ggml docs/gguf.md, src/gguf.cpp]

Little-endian. v3 only added big-endian files; the layout equals v2. llama.cpp rejects 0, 1 and anything above 3, and reports an
endian mismatch when the low 16 bits of the version are zero.

```
u8[4]  magic "GGUF" (47 47 55 46)
u32    version
u64    tensor_count
u64    metadata_kv_count
KV[]:      string key; u32 value_type; value
TENSOR[]:  string name; u32 n_dimensions (<= 4); u64 ne[n_dimensions]; u32 ggml_type; u64 offset
padding to general.alignment (u32, default 32)
tensor data; offset is relative to the start of this section and is a multiple of the alignment
```

`string` = u64 byte length + UTF-8, no terminator. Keys: ASCII `lower_snake.dotted`, at most 65,535 bytes. Tensor names at most
64 bytes. The loader caps strings at 1 GiB and arrays at 1 Gi elements; use much lower limits for untrusted files.
Alignment must be a non-zero power of two for llama.cpp.

Value types: UINT8 0, INT8 1, UINT16 2, INT16 3, UINT32 4, INT32 5, FLOAT32 6, BOOL 7 (one byte), STRING 8, ARRAY 9 (u32 element
type, u64 count, elements; nesting allowed), UINT64 10, INT64 11, FLOAT64 12.

`ne[0]` is the row length: dimensions are stored in the **reverse** of the PyTorch shape. A PyTorch `[out, in]` matrix is
`ne = [in, out]`, and the bytes are in the same row-major order.

Tensor types: F32 0, F16 1, Q4_0 2, Q4_1 3, Q5_0 6, Q5_1 7, Q8_0 8, Q8_1 9, Q2_K 10, Q3_K 11, Q4_K 12, Q5_K 13, Q6_K 14, Q8_K 15
(runtime only), IQ2_XXS 16, IQ2_XS 17, IQ3_XXS 18, IQ1_S 19, IQ4_NL 20, IQ3_S 21, IQ2_S 22, IQ4_XS 23, I8 24, I16 25, I32 26,
I64 27, F64 28, IQ1_M 29, BF16 30, TQ1_0 34, TQ2_0 35, MXFP4 39, NVFP4 40, Q1_0 41, Q2_0 42, F8_E4M3 43.

`general.file_type`: F32 0, F16 1, Q4_0 2, Q4_1 3, Q8_0 7, Q5_0 8, Q5_1 9, Q2_K 10, Q3_K_S/M/L 11/12/13, Q4_K_S 14, Q4_K_M 15,
Q5_K_S 16, Q5_K_M 17, Q6_K 18, BF16 32. It is only a label. **Read the type of each tensor**: the official Hy-MT3 "Q4_K_M" file stores
all attention matrices as Q8_0, `ffn_down` and the embedding as Q6_K, and only `ffn_gate`/`ffn_up` as Q4_K [S, file header].

`general.quantization_version` is 2 (`GGML_QNT_VERSION`). Split files: `split.no`, `split.count`, `split.tensors.count`, names ending
`-00001-of-00003.gguf`.

### 2.2 GGUF metadata keys [S: gguf-py/gguf/constants.py, conversion/]

`{a}` is the value of `general.architecture`.

- General: `general.type`, `.architecture`, `.name`, `.basename`, `.version`, `.size_label`, `.license`, `.alignment`, `.file_type`,
  `.quantization_version`; `general.sampling.{top_k,top_p,min_p,temp,penalty_last_n,penalty_repeat,sequence,xtc_probability,xtc_threshold,mirostat,mirostat_tau,mirostat_eta}`.
- Size: `{a}.vocab_size`, `.context_length`, `.embedding_length`, `.block_count`, `.feed_forward_length` (scalar or array per layer),
  `.decoder_block_count`, `.decoder_start_token_id`, `.embedding_length_per_layer_input`, `.nextn_predict_layers`, `.pooling_type`
  (NONE 0, MEAN 1, CLS 2, LAST 3, RANK 4), `.expert_count`, `.expert_used_count`, `.expert_feed_forward_length`, `.full_attention_interval`.
- Scales: `{a}.attn_logit_softcapping`, `.final_logit_softcapping`, `.embedding_scale`, `.residual_scale`, `.logit_scale`.
- Attention: `{a}.attention.{head_count, head_count_kv, key_length, value_length, key_length_swa, value_length_swa, layer_norm_epsilon,
  layer_norm_rms_epsilon, causal, relative_buckets_count, sliding_window, sliding_window_pattern, scale, shared_kv_layers, recurrent_layers}`.
  `head_count_kv` may be an array per layer; `sliding_window_pattern` is a number or a bool array.
- RoPE: `{a}.rope.{dimension_count, dimension_count_swa, dimension_sections, freq_base, freq_base_swa, scale_linear}`,
  `{a}.rope.scaling.{type (none|linear|yarn|longrope), factor, attn_factor, original_context_length, finetuned, yarn_log_multiplier,
  yarn_ext_factor, yarn_attn_factor, yarn_beta_fast, yarn_beta_slow}`.
- Recurrent (Qwen3.5): `{a}.ssm.{conv_kernel, inner_size, state_size, time_step_rank, group_count}`.
- Classifier: `{a}.classifier.{output_labels, pooling_type, activation}`.
- Tokenizer: `tokenizer.ggml.{model, pre, tokens, token_type, token_type_count, scores, merges, bos_token_id, eos_token_id, eot_token_id,
  eom_token_id, unknown_token_id, seperator_token_id, padding_token_id, cls_token_id, mask_token_id, add_bos_token, add_eos_token,
  add_sep_token, add_space_prefix, remove_extra_whitespaces, clean_spaces, precompiled_charsmap, normalizer.nfc, normalizer.lowercase,
  normalizer.strip_accents, metaspace.prepend_scheme, suppress_tokens}`, `tokenizer.huggingface.json`, `tokenizer.chat_template`.
  The misspelling `seperator_token_id` is the real key.
- `token_type`: NORMAL 1, UNKNOWN 2, CONTROL 3, USER_DEFINED 4, UNUSED 5, BYTE 6.
- `tokenizer.ggml.model`: `gpt2` (byte-level BPE), `llama` (SentencePiece BPE with scores), `t5` (unigram), `bert` (WordPiece),
  `gemma4` (BPE merges over raw text with U+2581).

`add_bos_token` false plus a chat template that writes the BOS text is normal (Hy-MT3). Tokenize a rendered template with special-token
parsing on and automatic BOS off, or the prompt gets two.

### 2.3 GGUF tensor names and conversion changes [S: gguf-py/gguf/constants.py, conversion/*.py]

Suffix `.weight`/`.bias` omitted; `N` is the layer.

- `llama`, `mistral3`, `qwen2`: `token_embd`, `output_norm`, `output` (absent when tied), `rope_freqs`, `blk.N.{attn_norm, attn_q, attn_k, attn_v,
  attn_output, ffn_norm, ffn_gate, ffn_down, ffn_up}`. `qwen3`, `hunyuan-dense`: also `blk.N.attn_q_norm`, `attn_k_norm`.
- `gemma2`, `gemma3`: also `blk.N.post_attention_norm`, `ffn_norm` (= pre-feedforward), `post_ffw_norm`; gemma3 also the Q/K norms.
- `gemma4`: also `blk.N.layer_output_scale`, `per_layer_token_embd`, `per_layer_model_proj`, `per_layer_proj_norm`, `blk.N.inp_gate`, `blk.N.proj`,
  `blk.N.post_norm`, `rope_freqs`.
- `phi3`: `blk.N.attn_qkv`, `ffn_up` (gate and up fused), `rope_factors_long`, `rope_factors_short`.
- `qwen35`: `blk.N.{attn_qkv, attn_gate, ssm_beta, ssm_alpha, ssm_a, ssm_dt.bias, ssm_conv1d, ssm_norm, ssm_out}` on linear layers, the Qwen3 names
  on full layers, `post_attention_norm` before the MLP, `blk.N.nextn.*` for the unused multi-token head.
- `t5`: `token_embd`, `output`, `enc.blk.N.{attn_norm, attn_q, attn_k, attn_v, attn_o, attn_rel_b, ffn_norm, ffn_gate, ffn_down, ffn_up}`, `enc.output_norm`,
  `dec.blk.N.` the same plus `cross_attn_{norm,q,k,v,o}`, `dec.output_norm`.
- `bert`: `token_embd`, `token_embd_norm`, `token_types`, `position_embd`, `blk.N.{attn_q, attn_k, attn_v, attn_output, attn_output_norm, ffn_up,
  ffn_down, layer_output_norm}`, `cls`, `cls.output`. `modern-bert`: `blk.N.{attn_norm, attn_qkv, attn_output, ffn_norm, ffn_up, ffn_down}`, `cls.norm`.
- llama.cpp has **no** architecture for Marian, M2M100/NLLB or DeBERTa. Those come only from safetensors or pickle.

Changes the converter makes, which a reader of both containers must undo or know:

1. **Llama Q and K rows are permuted** for the architectures `llama`, `mistral3`: `w.reshape(h, 2, d/h/2, in).swapaxes(1,2).reshape(w.shape)`,
   `h` = heads for Q and KV heads for K. GGUF Llama therefore rotates **adjacent pairs** (`x[2i], x[2i+1]`), while safetensors Llama and
   every other family here (`qwen2`, `qwen3`, `gemma*`, `phi3`, `hunyuan-dense`, `modern-bert`, `qwen35`) rotate `x[i], x[i+d/2]`. Undoing the permutation at load gives one kernel.
2. Zero-centred RMS norms get `+1`: Gemma 2 and 3, all norms; Qwen3.5, all norms **except** `linear_attn.norm`. Gemma 4 gets none.
3. Qwen3.5: `ssm_a` holds `-exp(A_log)`; `conv1d` is squeezed; value heads are reordered when there are more value than key heads.
4. HunYuan: `rope.freq_base` already contains the alpha scaling (11,158,840) and `rope.scaling.type` is `none`.
5. Llama 3 and Gemma 4 full layers: `rope_freqs.weight` holds a divisor per frequency (`1` rotated, `1e30` not rotated for Gemma 4).
6. T5: the shared embedding is written once as `token_embd`.

### 2.4 Quantized blocks [V against gguf-py for Q4_0, Q8_0, Q4_K, Q5_K, Q6_K]

`f16` is IEEE half; BF16 is the upper 16 bits of a float32. Bytes are in file order; bit 0 is the lowest.

| Type | Elements | Bytes | Fields in order |
|---|---|---|---|
| Q4_0 | 32 | 18 | f16 d; u8 q[16] |
| Q4_1 | 32 | 20 | f16 d; f16 m; u8 q[16] |
| Q5_0 | 32 | 22 | f16 d; u8 h[4]; u8 q[16] |
| Q5_1 | 32 | 24 | f16 d; f16 m; u8 h[4]; u8 q[16] |
| Q8_0 | 32 | 34 | f16 d; i8 q[32] |
| Q4_K | 256 | 144 | f16 d; f16 dmin; u8 s[12]; u8 q[128] |
| Q5_K | 256 | 176 | f16 d; f16 dmin; u8 s[12]; u8 h[32]; u8 q[128] |
| Q6_K | 256 | 210 | u8 ql[128]; u8 qh[64]; i8 s[16]; f16 d |
| Q3_K | 256 | 110 | u8 hmask[32]; u8 q[64]; u8 s[12]; f16 d |

- Q4_0: element `i` < 16 is the low nibble of `q[i]`, `i+16` the high nibble; value `(n - 8) * d`. Q4_1: `n * d + m`.
- Q5_0: nibble as above plus `16 * bit`; the bit is bit `i` of the little-endian u32 `h` (element index 0..31); value `(n - 16) * d`. Q5_1: `n * d + m`.
- Q8_0: `q[i] * d`.
- Q4_K, Q5_K: 8 sub-blocks `j` of 32 values; value `d * sc(j) * n - dmin * m(j)`.

```
j < 4:   sc = s[j] & 63;                                  m = s[j+4] & 63
j >= 4:  sc = (s[j+4] & 15) | ((s[j-4] >> 6) << 4);       m = (s[j+4] >> 4) | ((s[j] >> 6) << 4)
bytes of sub-block j: q[32*(j/2) .. +32], low nibble when j is even, high nibble when odd
Q5_K: n += 16 * ((h[i] >> j) & 1), i = 0..31 inside the sub-block
```

- Q6_K, for half `n` = 0,1, part `p` = 0..3, `l` = 0..31, output in that nesting order:
  `lo = ql[64n + 32(p&1) + l]`, low nibble when p < 2 else high; `hi = (qh[32n + l] >> 2p) & 3`; value `d * s[8n + 2p + l/16] * ((lo | hi<<4) - 32)`.
- Runtime partner of the K types, never in a file, Q8_K: `f32 d; i8 q[256]; i16 bsums[16]`; `iscale = -127 / x` for the `x` of largest magnitude,
  `q = min(127, round(iscale*x))`, `d = 1/iscale`, `bsums` = sums of 16. The dot product of Q4_K is then
  `sum_j sc(j) * dot(n_j, q_j) * d*D - dmin*D * sum_j m(j) * (bsums[2j] + bsums[2j+1])`: integer work per block, which suits VNNI.

A row must be a multiple of the block size. With 256: `Q4_K -> Q5_0`, `Q5_K -> Q5_1`, `Q6_K -> Q8_0`, `Q2_K/Q3_K -> Q4_0`, else F16.

### 2.5 Producing quantized files [S: ggml-quants.c, llama-quant.cpp]

- Q8_0: `d = amax/127`, `q = round(x/d)` (half away from zero). Q4_0: `max` = the signed value of largest magnitude, `d = max / -8`,
  `q = min(15, (int)(x/d + 8.5))`.
- Q4_K without an importance matrix: per sub-block weights `w = sqrt(mean(x^2)) + |x|`; search scale and min with `make_qkx2_quants(n=32, nmax=15,
  rmin=-1, rdelta=0.1, nstep=20)` (squared error); Q5_K uses `nmax=31, rmin=-0.5, rdelta=0.1, nstep=15`. Then quantize the 8 scales and 8 mins to
  6 bits by `63/max`, `d = max_scale/63`, `dmin = max_min/63`, and recompute `n = clamp(nearest((x + dmin*m) / (d*sc)))`.
- Q6_K: per 16 values `make_qx_quants(nmax=32, weights x^2)`, trying `iscale = -(32 + 0.1*k)/max` for k in -9..9; `iscale = -128/max_scale`,
  `s = min(127, nearest(iscale*scale))`, `d = 1/iscale`, `q = clamp(nearest(x/(d*s)), -32, 31) + 32`; an all-tiny block is written as zeros.
- `nearest` is round half to **even** (the float + 12582912 trick). Byte equality with llama.cpp needs that and float32 arithmetic in the same order;
  do not promise it, compare reconstruction error instead [I].
- With an importance matrix `qw`: `w = qw * sqrt(sigma2 + x^2)`, `sigma2 = 2*sum(x^2)/256`.
- Which tensors: at least 2 dimensions, name ends in `weight`, not a norm, not position or token-type embeddings, not `attn_rel_b`.
  The output matrix, or the embedding when tied, is Q6_K (Q8_0 for the Q8_0 preset).
- `Q4_K_M` and `Q5_K_M`: `attn_v` and `ffn_down` use Q6_K in layers where `i < n/8 || i >= 7n/8 || (i - n/8) % 3 == 2`, else the base type.
  `Q4_K_S`: `attn_v` of the first 4 layers and `ffn_down` of the first `n/8` use Q5_K.

For Marian, M2M100 and DeBERTa nothing is published in GGUF, so our converter would be the only writer. Use own architecture names there and say
so in the file (`general.architecture`); no other program will read them [I].

### 2.6 safetensors [S: README.md, tensor.rs]

```
u64 LE  N, header length, at most 100,000,000
N bytes JSON object starting with '{', may be padded with spaces
rest    byte buffer
"name": {"dtype": "F16", "shape": [..], "data_offsets": [begin, end]}    offsets relative to the byte buffer
"__metadata__": {string: string}
```

Row-major, little-endian. The buffer has no holes: sorted by offset, each tensor starts where the last ended, and the file ends with the last
one. Check that, `end - begin = product(shape) * size`, overflow, and duplicate keys. Empty shapes (scalars) and zero dimensions are valid.
Dtypes: BOOL, U8, I8, I16, U16, F16, BF16, I32, U32, F32, F64, I64, U64, C64, F8_E5M2, F8_E4M3 and variants, F4, F6_*. Tensor data may be unaligned
for its type: mapped access must not assume alignment.

Sharded: `model.safetensors.index.json` = `{"metadata": {"total_size": n}, "weight_map": {"tensor": "model-00001-of-00002.safetensors"}}`. The file names are
input: reject separators and `..`. Do not assume shard naming; Qwen3.5-0.8B has a single `model.safetensors-00001-of-00001.safetensors`.

### 2.7 PyTorch `.bin` [S, containers inspected with pickletools]

These repositories have no safetensors, no conversion in a pull request, and matter here: `opus-mt-ru-en`, `m2m100_418M`, `nllb-200-distilled-600M`, `deberta-v3-*`,
`mmBERT-small`, `RUPunct`. Two containers:

- **ZIP** (most): stored entries `<root>/data.pkl`, `<root>/data/<key>`, `<root>/version`; the root folder name varies (`archive`, `pytorch_model`). Use the entry offset.
- **Legacy** (`opus-mt-ru-en`): five consecutive pickles (magic `0x1950a86a20f9469cfc6c`, protocol 1001, system info, the state dict, the list of storage keys),
  then for each key in list order a u64 element count and the raw data.

Never run a pickle. A closed interpreter is enough. Opcodes seen: PROTO, EMPTY_DICT, EMPTY_LIST, EMPTY_TUPLE, MARK, BINPUT, LONG_BINPUT, BINGET, LONG_BINGET, BINUNICODE, GLOBAL,
BININT, BININT1, BININT2, LONG1, NONE, NEWTRUE, NEWFALSE, TUPLE, TUPLE1, TUPLE2, BINPERSID, REDUCE, BUILD, SETITEM, SETITEMS, APPENDS, STOP. Globals seen: `collections OrderedDict`,
`torch._utils _rebuild_tensor_v2` (arguments storage, offset, size, stride, ...), `torch FloatStorage`, `torch HalfStorage`. The persistent id is
`('storage', type, key, device, count[, view])`. Refuse everything else.

### 2.8 ONNX as a weight source [S]

Both GECToR models ship only `model.onnx`. Reading them needs a protobuf reader for `ModelProto.graph.initializer` (name, dims, data_type, raw_data), not an ONNX runtime,
**if** the initializers keep their PyTorch names. Whether they do was not checked: **Unknown**.

## 3. Tokenizers

### 3.1 The `tokenizer.json` pipeline [S: tokenizers, real files]

Order: split out added tokens, then for each remaining piece `normalizer`, `pre_tokenizer`, `model`; then `post_processor`; decoding runs `decoder`.

- `added_tokens[]`: `id, content, single_word, lstrip, rstrip, normalized, special`. Match the leftmost longest. Tokens with `normalized: false` are matched on the raw text,
  the others on normalized text. `lstrip`/`rstrip` swallow neighbouring whitespace (`<mask>` in RoBERTa, `<|end|>` in Phi-4). Added ids may exceed or overlap the model vocabulary.
- An untrusted user string must be encoded with special-token recognition **off**, otherwise text can inject `<|im_start|>`. Render the template in segments and tokenize template text and
  user text separately [I].

What the supported models use:

| Models | Normalizer | Pre-tokenizer | Model | Decoder |
|---|---|---|---|---|
| Qwen2/3/3.5 | NFC | Split(regex) + ByteLevel | BPE | ByteLevel |
| Llama 3, Hy-MT3, Ministral 3, Phi-4-mini | none | Split(regex) + ByteLevel | BPE; Llama 3 and Ministral have `ignore_merges: true` | ByteLevel |
| SmolLM2 | none | Digits(individual) + ByteLevel(use_regex) | BPE | ByteLevel |
| RoBERTa, ModernBERT, RuModernBERT | none / NFC | ByteLevel(use_regex) | BPE | ByteLevel |
| Gemma 3, Gemma 4 | Replace " " by U+2581 | Split on " " (never matches after the normalizer) | BPE, byte_fallback, fuse_unk | Replace, ByteFallback, Fuse |
| mmBERT | the same | Metaspace, prefix added | BPE, byte_fallback | the same |
| Llama 1/2 style | Prepend U+2581, Replace | none | BPE, byte_fallback, fuse_unk | Replace, ByteFallback, Fuse, Strip one leading space |
| NLLB | Precompiled + Replace | Metaspace | BPE, fuse_unk | Metaspace |
| T5, XLM-R | Precompiled | WhitespaceSplit + Metaspace | Unigram | Metaspace |
| MADLAD | Replace ` {2,}` by one space | Metaspace | Unigram | Metaspace |
| BERT, ruBERT | BertNormalizer | BertPreTokenizer | WordPiece | WordPiece |

Marian, M2M100, small100 and DeBERTa-v3 have no `tokenizer.json`; they need the `.spm`/`.model` file (3.4). `merges` entries are either `"a b"` or `["a","b"]`: accept both.

### 3.2 Byte-level BPE

Byte alphabet: bytes 0x21-0x7E, 0xA1-0xAC, 0xAE-0xFF map to the same code point; the other 68 bytes, in rising order, map to U+0100 + n. So a space is `Ġ` (U+0120) and `\n` is `Ċ`.

Merge: start from single bytes; repeatedly merge the adjacent pair with the lowest rank, leftmost on a tie, until none is in the table. With `ignore_merges: true` a whole pre-token that is in
the vocabulary is emitted directly first. The current crate source no longer reads that flag and instead proves for each entry that direct emission equals merging; follow the flag for
0.23.3 behaviour [S].

Pre-tokenizer regexes, exactly as shipped (`tokenizer.ggml.pre` name first):

```
gpt-2, ByteLevel(use_regex):
  's|'t|'re|'ve|'m|'ll|'d| ?\p{L}+| ?\p{N}+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+
llama-bpe (Llama 3):
  (?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}{1,3}| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+
qwen2 (Qwen2, 2.5, 3):
  the same with \p{N} instead of \p{N}{1,3}
qwen35 (Qwen3.5, 3.8):
  (?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?[\p{L}\p{M}]+|\p{N}| ?[^\s\p{L}\p{M}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+
tekken (Ministral 3):
  [^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]*[\p{Ll}\p{Lm}\p{Lo}\p{M}]+|[^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]+[\p{Ll}\p{Lm}\p{Lo}\p{M}]*|\p{N}| ?[^\s\p{L}\p{N}]+[\r\n/]*|\s*[\r\n]+|\s+(?!\S)|\s+
gpt-4o (Phi-4-mini):
  tekken with (?i:'s|'t|'re|'ve|'m|'ll|'d)? after each of the two word branches, and \p{N}{1,3}
hunyuan-dense (Hy-MT3), three splits one after the other:
  1. \p{N}{1,3}
  2. [一-龥぀-ゟ゠-ヿ]+
  3. [!"#$%&'()*+,\-./:;<=>?@\[\\\]^_`{|}~][A-Za-z]+|[^\r\n\p{L}\p{P}\p{S}]?[\p{L}\p{M}]+| ?[\p{P}\p{S}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+
smollm: \p{N} split, then gpt-2
```

A sequence of splits applies each regex only to the pieces the previous one left, and pieces it matched are split again by the next.

- Use a hand-written scanner over code points, not `System.Text.RegularExpressions`: .NET matches UTF-16 units, so `\p{L}` misses letters above U+FFFF, and these patterns sit on the hot path [I].
- **NFC matters for Russian.** Qwen's `tokenizer.json` applies NFC; llama.cpp's BPE path does so only for some other models [S: llama-vocab.cpp near line 1005], so a decomposed `й` or `ё` gives other ids there.
  Follow `tokenizer.json`, and expect a difference from llama.cpp on such text.
- An unknown `tokenizer.ggml.pre` must be an error, not a fallback: the wrong regex silently degrades output.

### 3.3 Unigram [S: unigram_model.cc, tokenizers unigram/model.rs]

Viterbi over the normalized string: `best[0] = 0`; at each code point start, for every vocabulary piece that begins there, `best[end] = max(best[start] + score)`, replaced only when **strictly** greater. When no piece covers
exactly one code point, add an unknown edge of one code point with score `min_score - 10`. Backtrack; consecutive unknowns fuse into one. Use double sums to match transformers. USER_DEFINED pieces score 0 in llama.cpp.

### 3.4 SentencePiece `.model` files [S: sentencepiece_model.proto]

Protobuf, proto2: `ModelProto { repeated SentencePiece pieces = 1 {string piece = 1; float score = 2; Type type = 3 [NORMAL]}; TrainerSpec trainer_spec = 2; NormalizerSpec normalizer_spec = 3; NormalizerSpec denormalizer_spec = 5 }`.
Type: NORMAL 1, UNKNOWN 2, CONTROL 3, USER_DEFINED 4, UNUSED 5, BYTE 6. TrainerSpec fields needed: `model_type = 3` (UNIGRAM 1, BPE 2, WORD 3, CHAR 4), `unk_id = 40`, `bos_id = 41`, `eos_id = 42`, `pad_id = 43`,
`unk_surface = 44`, `byte_fallback = 35`, `treat_whitespace_as_suffix = 24`. NormalizerSpec: `precompiled_charsmap = 2`, `add_dummy_prefix = 3 [true]`, `remove_extra_whitespaces = 4 [true]`, `escape_whitespaces = 5 [true]`.

Normalization: map by the charsmap, trim and collapse spaces if asked, prepend a space if asked, then replace spaces by U+2581.

Precompiled charsmap: `u32 LE trie_size` (at least 1024, multiple of 1024), a Darts double array of u32 units, then NUL-terminated UTF-8 replacement strings. Lookup of the longest prefix:

```
pos = base(0)
for each byte c (stop at 0):
    pos ^= c;  u = unit[pos]
    if (u & 0x800000FF) != c: stop
    leaf = (u >> 8) & 1
    pos ^= base(u)            base(u) = (u >> 10) << ((u & 0x200) >> 6)
    if leaf: match length so far, replacement offset = unit[pos] & 0x7FFFFFFF
```

No match: copy one code point; an invalid byte becomes U+FFFD. **The Hugging Face `Precompiled` normalizer differs**: it walks grapheme clusters, looks up a whole cluster shorter than 6 bytes, otherwise each code point. To equal transformers follow
the second; to equal the `sentencepiece` library (Marian, M2M100) follow the first.

SentencePiece BPE (scores, no merges): merge the adjacent pair whose concatenation is a piece with the **highest score**, leftmost on a tie; a symbol that ends up outside the vocabulary becomes byte pieces `<0xNN>`, or unknown.

### 3.5 WordPiece and the BERT normalizer [S]

Clean: drop U+0000, U+FFFD and all of category C except tab, LF, CR; map whitespace to a space. Put spaces around CJK ideographs. `strip_accents` null means "same as lowercase": NFD, drop Mn, then lowercase. For cased Russian models stripping must be off, or `й` becomes `и`
(`proofbird/gector-bert-ru` sets it to false explicitly). Split on whitespace and isolate each punctuation character (ASCII 33-47, 58-64, 91-96, 123-126, and category P). Per word: greedy longest prefix, continuations with `##`; if any position has no match, the **whole word** is `[UNK]`; words longer than 100 characters are `[UNK]`.

For tagging models keep character offsets from the start: GECToR and punctuation models label words, and the label of a word is the label of its first piece (for GECToR check `language-rules.json`) [I].

### 3.6 Special ids and language tokens [V by running the tokenizers unless marked]

| Model | Input layout | Ids |
|---|---|---|
| Marian | `pieces </s>`; multi-target models need `>>xxx<<` first | pieces of `source.spm` looked up in `vocab.json`, unknown to `<unk>`; decode with `target.spm`. tiny rus-eng: eos 0, pad = decoder start 32000 |
| M2M100 | `__ru__ pieces </s>` | bos 0, pad 1, eos 2, unk 3; `__en__` 128022, `__ru__` 128077; decoder start 2, forced BOS `__en__` |
| small100 | the **target** language code before the source text, `__en__ pieces </s>` [S, `tokenization_small100.py`, not run] | ids as M2M100; decoder start 2, no forced BOS in `config.json`; the layout is code, not data |
| NLLB | `rus_Cyrl pieces </s>` | bos 0, pad 1, eos 2, unk 3; `ace_Arab` 256001, `eng_Latn` 256047, `rus_Cyrl` 256147, mask 256203; decoder start 2, forced BOS `eng_Latn`. The post-processor in its `tokenizer.json` appends `</s> <unk>` and no language code; build the layout in code |
| T5 | `pieces </s>` | pad = decoder start 0, eos 1, unk 2 |
| MADLAD | `<2en> pieces </s>` | unk = decoder start 0, pad 1, eos 2; `<2en>` 38 |
| BERT | `[CLS] a [SEP] b [SEP]`, type ids 0 and 1 | 101, 102, pad 0, unk 100, mask 103 |
| XLM-R | `<s> a </s> </s> b </s>` | bos 0, pad 1, eos 2, unk 3, mask 250001; SentencePiece id + 1 |
| DeBERTa-v3 | `[CLS] a [SEP]` | pad 0, cls 1, sep 2, unk 3, mask 128000 |
| ModernBERT | `[CLS] a [SEP]` | 50281, 50282, pad 50283, mask 50284 |
| ByT5 | UTF-8 bytes + 3, then eos 1 | pad 0, eos 1, unk 2 |

Reference ids, no special tokens, for the 32 code point string `Привет, мир! It's 2026 — №5  ok\n`:

```
Qwen3      53645 26991 8178 11 137144 0 1084 594 220 17 15 17 21 1959 96890 20 220 5394 198
Qwen3.5    51844 26125 7921 11 160202 0 1049 579 220 17 15 17 21 1892 93546 20 220 5226 198
Hy-MT3     18281 7563 46176 11 6498 41202 0 1135 665 206 1717 21 3926 81550 20 206 13031 185
Gemma 3/4  116130 236764 58562 236888 1030 236789 236751 236743 236778 236771 236778 236825 2192 25533 236810 138 680 107
Llama 3    54745 28089 8341 11 115388 0 1102 596 220 2366 21 2001 97990 20 220 5509 198
Ministral3 45497 13745 1044 50430 1033 2157 1681 1032 1050 1048 1050 1054 2251 19765 1053 1032 5913 1010
SmolLM2    155 249 46879 16464 32547 28 41337 7872 9175 17 657 506 216 34 32 34 38 1841 4636 222 240 37 216 10907 198
RuModernBERT 33373 18 5486 7 1356 741 1736 5560 683 3506 27 4 3067 205
MADLAD     10241 15234 806 31091 918 3352 814 820 805 810 813 810 835 1030 19534 829 3144 3
XLM-R      1813 18454 4 11373 38 1650 25 7 387 4046 292 438 758 3664
mBERT      14337 41102 117 29345 106 10377 112 187 22171 11211 100 1779 11166 14302
```

`google-t5/t5-small` turns `П` into `<unk>`: it is a parity model, not one for Russian.

### 3.7 Decoding and streaming [S]

ByteLevel: concatenate the bytes of all tokens, decode UTF-8 once. ByteFallback: a run of `<0xNN>` tokens decodes as UTF-8 together, or becomes one U+FFFD per byte. Metaspace: U+2581 to space, dropped at the very start. WordPiece: join with spaces, strip `##`; `cleanup` also joins punctuation and is lossy.

Streaming in the reference (`DecodeStream`): keep `ids`, `prefix`, `prefix_index`; after each token decode all kept ids; emit nothing while the text is not longer than `prefix` or ends in U+FFFD; else emit the part after `prefix`, drop the ids before `prefix_index`, and set `prefix = decode(ids)`.
For byte-based tokenizers a UTF-8 decoder that holds back an incomplete sequence is simpler and gives the same text [I]. Flush at the end. Stop strings need a second hold-back: keep the longest suffix that is a proper prefix of a stop string.

## 4. Chat templates

### 4.1 Environment [S: transformers utils/chat_template_utils.py]

Jinja2 with `trim_blocks=True`, `lstrip_blocks=True`, `loopcontrols` (`break`, `continue`), a sandbox, and the block tag `{% generation %}...{% endgeneration %}`, which renders its body unchanged. The published templates of `Qwen3.8-27B` and `Ministral-3` **use that tag**, so plain Jinja cannot parse them.
Globals: `raise_exception(msg)`, `strftime_now(fmt)`, `namespace`, `dict`, `range`. `tojson(ensure_ascii=False, indent, separators, sort_keys)` replaces Jinja's and does not escape HTML; its separators are Python's (`", "` and `": "`). `bos_token`, `eos_token` and the other special tokens are variables.

### 4.2 The subset real templates use [V: parsed 18 templates and collected their syntax nodes]

- Statements: `if/elif/else`, `for` (with tuple targets, `loop.index0`, `.first`, `.last`, `.previtem`, `.nextitem`), `set`, block `set`, `set ns.attr`, `macro` with default and keyword arguments, comments, `-` whitespace control, `generation`.
- Expressions: `+ - %`, unary minus, `~`, comparisons, `in`, `not in`, `and/or/not`, inline `if`, attribute and item access, slices including `[::-1]` and `[1:]`, literals for lists, dicts, tuples, strings, numbers, `true/false/none`.
- Filters: `tojson`, `trim`, `length`, `string`, `safe`, `items`, `default`, `dictsort`, `list`, `map`, `upper`, `int`, `join`.
- Tests: `defined`, `undefined`, `none`, `string`, `mapping`, `iterable`, `sequence`, `boolean`, `true`, `false`.
- Methods: `startswith`, `endswith`, `split`, `strip`, `lstrip`, `rstrip` (with a character argument), `get`.
- Not seen: `extends`, `include`, `import`, `call`, `filter` blocks, `is divisibleby`, regex.

Undefined values are falsy and print empty; attribute access on an undefined value is an error. Jinja strips one trailing newline of the template. Unknown filters and tests must be errors. Bound the output size and the step count: a template is data from a download.

### 4.3 Rendered output [V: Jinja 3.1.6; system `S.`, user `U1`, assistant `A1`, user `U2`, generation prompt]

```
Qwen2.5, Qwen3, SmolLM2:
<|im_start|>system\nS.<|im_end|>\n<|im_start|>user\nU1<|im_end|>\n<|im_start|>assistant\nA1<|im_end|>\n<|im_start|>user\nU2<|im_end|>\n<|im_start|>assistant\n
  Qwen3 enable_thinking=false appends  <think>\n\n</think>\n\n
  Qwen3.5-0.8B (and -2B) without the variable appends  <think>\n\n</think>\n\n      thinking is OFF by default
  Qwen3.5-4B (and -9B) without the variable appends  <think>\n                      thinking is ON by default
Gemma 4:
<bos><|turn>system\nS.<turn|>\n<|turn>user\nU1<turn|>\n<|turn>model\nA1<turn|>\n<|turn>user\nU2<turn|>\n<|turn>model\n
  enable_thinking=true puts <|think|>\n at the start of the system turn
  gemma-4-12B-it with thinking off also appends  <|channel>thought\n<channel|>
Llama 3.2:
<|begin_of_text|><|start_header_id|>system<|end_header_id|>\n\nCutting Knowledge Date: December 2023\nToday Date: 31 Dec 2026\n\nS.<|eot_id|><|start_header_id|>user<|end_header_id|>\n\nU1<|eot_id|>...
Phi-4-mini:
<|system|>S.<|end|><|user|>U1<|end|><|assistant|>A1<|end|><|user|>U2<|end|><|assistant|>
Hy-MT3:
<｜hy_begin▁of▁sentence｜>S.<｜hy_place▁holder▁no▁3｜><｜hy_User｜>U1<｜hy_Assistant｜>A1<｜hy_place▁holder▁no▁2｜><｜hy_User｜>U2<｜hy_Assistant｜>
```

The templates of SmolLM2 and Llama 3.2 read the clock or add a default system prompt when none is given: pass the date in, so that tests and prefix caches are stable.

### 4.4 Hy-MT3 prompts [S: https://huggingface.co/tencent/Hy-MT3-1.8B README]

No system prompt. The user message is one of the forms below. They are the card's English prompts with `target_lang` = `English` (always the full language name) and without the Markdown emphasis of its table; the card's code sample, a Chinese prompt, has no asterisks either, so plain text is the likely form [I]:

```
Translate the following text into English. Note that you should only output the translated result without any additional explanation:

{source_text}
```

```
Reference the following translations:
{term} translates to {translation}
...

Translate the following text into English. Note that you must ONLY output the translated result without any additional explanation:

{source_text}
```

There are also prompts for style, background context, delimiters that must survive, and structured data with placeholders. The card gives temperature 0.7, **top_p 0.6**, top_k 20, repetition penalty 1.05; `generation_config.json` and the GGUF say **top_p 0.8**. Card: max context 8192. Stop token 120020.

## 5. Position encodings

### 5.1 RoPE [V for default, linear, llama3 and Gemma 4 proportional through section 6; the others S: modeling_rope_utils.py]

`dim = int(head_dim * partial_rotary_factor)`, `inv[i] = base^(-2i/dim)`, angle `pos * inv[i]`. Rotation on halves: `x' = x*cos + rotate_half(x)*sin`, `rotate_half(a|b) = (-b|a)`, cos and sin repeated for both halves. Dimensions beyond `dim` pass unchanged.

- `linear`: `inv /= factor`.
- `llama3` (`factor, low_freq_factor, high_freq_factor, original_max_position_embeddings`): `wl = 2*pi/inv`; `wl > orig/low`: `inv/factor`; `wl < orig/high`: unchanged; between: `s = (orig/wl - low)/(high - low)`, `(1-s)*inv/factor + s*inv`.
- `dynamic`: when `seq > max_pos`, `base *= (factor*seq/max_pos - (factor-1))^(dim/(dim-2))`. HunYuan writes `dynamic` with `alpha`: a constant `base * alpha^(dim/(dim-2))`.
- `yarn`: `c(r) = dim*ln(orig/(2*pi*r)) / (2*ln(base))`; `low = max(floor(c(beta_fast=32)), 0)`, `high = min(ceil(c(beta_slow=1)), dim-1)`; `ramp[i] = clamp((i-low)/(high-low), 0, 1)` for `i < dim/2` (`high += 0.001` when equal); `inv = inv/factor*ramp + inv*(1-ramp)`.
  cos and sin are multiplied by `m(factor, mscale)/m(factor, mscale_all_dim)` when both are given, else `m(factor, 1)`; `m(s,k) = 1` for `s <= 1`, else `0.1*k*ln(s) + 1`.
- `longrope`: `inv[i] /= ext[i]`, `ext` = `long_factor` once the sequence exceeds `original_max_position_embeddings`, else `short_factor`; cos and sin times `sqrt(1 + ln(f)/ln(orig))`, `f = max_pos/orig`.
- `proportional` (Gemma 4 full layers): the first `int(p*head_dim/2)` frequencies are `base^(-2i/head_dim)` (exponent over the **full** head size), the rest are 0.

### 5.2 Sinusoids for encoder-decoders [V]

- Marian: positions from 0; `angle(pos, j) = pos / 10000^(2j/D)`, `j < D/2`; the vector is `[sin(0..D/2-1) | cos(0..D/2-1)]`, not interleaved.
- M2M100/NLLB: `freq[j] = exp(-j*ln(10000)/(D/2 - 1))`, `[sin | cos]`; the first real token has position `padding_idx + 1 = 2`, pads have 1 and a zero vector.

### 5.3 T5 relative bias [V]

`rel = key - query`. Bidirectional (encoder): `n = buckets/2`, offset `n` when `rel > 0`, `r = |rel|`. Decoder: `n = buckets`, `r = max(-rel, 0)`. `e = n/2`; bucket = `r` when `r < e`, else `min(n-1, e + int(ln(r/e)/ln(max_distance/e) * (n-e)))`; add the offset. One table `[buckets, heads]` in block 0 is used by **all** blocks; cross-attention has none.

## 6. Decoder models

All below [V] against transformers with random tiny checkpoints (float32, eager attention): Llama, Llama with llama3 RoPE, Qwen2, Qwen3, HunYuan dense, Gemma 2, 3, 4 gave identical logits; Qwen3.5 differed by 1.8e-5 at logit scale 11.8. A deliberate change of each special term was always detected. Exceptions are tagged.

Common parts: `rms(x, w) = x / sqrt(mean(x^2) + eps) * w`. Attention `softmax(Q K^T * scale + mask) V` with `scale = head_dim^-0.5` unless stated; KV heads repeat `heads/kv_heads` times. Gated MLP `down(act(gate(x)) * up(x))`. `lm_head` = embedding when `tie_word_embeddings`.
Read `head_dim` from the config when present: it is often not `hidden/heads` (Qwen3-0.6B: 1024/16 but 128).

safetensors names (`model.` prefix; `model.language_model.` for Qwen3.5 and Gemma 4): `embed_tokens`, `layers.N.input_layernorm`, `layers.N.self_attn.{q,k,v,o}_proj`, `layers.N.mlp.{gate,up,down}_proj`, `layers.N.post_attention_layernorm`, `norm`, and `lm_head` without the prefix.

| Family | Block | Difference |
|---|---|---|
| Llama, SmolLM2, Mistral | `h += o(attn(rms(h)))`; `h += mlp(rms(h))` | silu; no biases. Mistral may set a sliding window |
| Qwen2, 2.5 | the same | biases on q, k, v, not on o |
| Qwen3 | the same | `q_norm`, `k_norm`: rms over `head_dim`, **before** RoPE; no biases |
| HunYuan dense (Hy-MT3) | the same | `query_layernorm`, `key_layernorm`: rms over `head_dim`, **after** RoPE (the Qwen3 order gives an error of 0.53); eps 1e-5; alpha-scaled base |
| Ministral 3 [S] | the same | yarn; after RoPE `q *= 1 + llama_4_scaling_beta * ln(1 + floor(pos/original_max))` |
| Phi-4-mini [S] | the same | one `qkv_proj` split into q, k, v; one `gate_up_proj` split into gate, up; longrope; 0.75 partial rotary |
| Gemma 2 | `h += post_attn_norm(attn(input_norm(h)))`; `h += post_ff_norm(mlp(pre_ff_norm(h)))` | embedding times `sqrt(hidden)`; all norm weights are `1 + w`; act gelu tanh; `scale = query_pre_attn_scalar^-0.5`; scores `50*tanh(s/50)` before the mask; logits `30*tanh(l/30)`; layers with even index use a 4096 window |
| Gemma 3 | as Gemma 2 | Q/K norm before RoPE; no attention or logit cap; every 6th layer (`(i+1)%6 == 0`) is full with base 1e6 (linear factor in the larger models), the others sliding with base 10000 |
| Gemma 4 | as Gemma 3 | see 6.1 |
| Qwen3.5 | `h += mix(rms(h))`; `h += mlp(rms(h))` | see 6.2; norm weights are `1 + w` |

Gemma's `sqrt(hidden)` is rounded to the weight dtype in transformers. Sliding mask: query `q` sees key `k` when `q - window < k <= q`.

### 6.1 Gemma 4

Names add `self_attn.{q,k}_norm`, `layers.N.{per_layer_input_gate, per_layer_projection, post_per_layer_input_norm, layer_scalar}` and `embed_tokens_per_layer`, `per_layer_model_projection`, `per_layer_projection_norm`.

- Norm weights are plain, not `1 + w`. `scale = 1`. Q/K norm, then RoPE; V is divided by its own rms, with no weight.
- Sliding layers: head size 256, base 10000. Full layers: head size 512 (`global_head_dim`), proportional RoPE with p = 0.25 and base 1e6.
- The last `num_kv_shared_layers` layers compute no K and V: they use those of the last earlier layer **of the same type**. The checkpoint still has their K/V weights. Those layers have a double-width MLP.
- Per-layer embeddings, `L` layers, size `P`:

```
a = embed_tokens_per_layer[ids].view(L, P) * sqrt(P)
b = rms((per_layer_model_projection(e) * hidden^-0.5).view(L, P), per_layer_projection_norm)     e = scaled token embedding
p = (a + b) * 2^-0.5
after the MLP of layer i:  h += rms(per_layer_projection(gelu_tanh(per_layer_input_gate(h)) * p[i]), post_per_layer_input_norm)
then                       h *= layer_scalar[i]
```

- Logits `30*tanh(l/30)`. EOS ids 1, 106, 50.
- E2B: 35 layers, hidden 1536, MLP 6144 (12288 in the 20 shared layers), 8 heads, 1 KV head, window 512, full every 5th layer. `embed_tokens_per_layer` is `[262144, 8960]`, 4.7 GB in BF16: keep it mapped on disk and read rows; never upload it to the GPU.
- 12B [S]: 48 layers, hidden 3840, MLP 15360, 16 heads, 8 KV heads, 1 on full layers, window 1024, no per-layer embeddings, `attention_k_eq_v: true` (V uses the K projection on full layers), `suppress_tokens [258883, 258882]`. Its text type is `gemma4_unified_text`; whether it differs further is **Unknown**. The MoE variant was not checked.

### 6.2 Qwen3.5

Every 4th layer is full attention, the others are gated delta networks, a recurrent layer.

Full attention: `q_proj` gives `2*heads*head_dim`, viewed as `(heads, 2*head_dim)` and cut into `q | g`; Q/K norm; RoPE on the first 25 % of the dimensions, base 1e7; `o_proj(attn * sigmoid(g))`. Text positions make the three-axis RoPE an ordinary one.

Recurrent layer, `Hk` key heads of `dk`, `Hv` value heads of `dv`, input `y` after the norm:

```
x = silu(causal depthwise conv(in_proj_qkv(y), kernel 4))     -> q [Hk,dk], k [Hk,dk], v [Hv,dv]
z = in_proj_z(y);  beta = sigmoid(in_proj_b(y)) [Hv];  alpha = exp(-exp(A_log) * softplus(in_proj_a(y) + dt_bias)) [Hv]
q = q * rsqrt(sum(q^2) + 1e-6) / sqrt(dk);  k = k * rsqrt(sum(k^2) + 1e-6);  repeat Hk to Hv
per token and value head, S [dk,dv]:  S = alpha*S;  S = S + k (beta*(v - S^T k))^T;  o = S^T q
out = out_proj(rms(o) * w_norm * silu(z))                     rms over dv; w_norm = linear_attn.norm, plain
```

State: the last 3 inputs of the convolution and `S`. It cannot be truncated, so prefix reuse and beam search need snapshots, not a shortened cache. Prefill is sequential per token. This matters for the cache interface: define it as "fork, reorder, rewind to a snapshot", not as "crop".

0.8B: 24 layers, hidden 1024, MLP 3584, 8 heads, 2 KV, head size 256, Hk = Hv = 16, dk = dv = 128, vocabulary 248320. 4B: 32 layers, hidden 2560, Hv 32. Ignore `mtp.*` and the vision tower.

### 6.3 Sizes

| Model | Layers | Hidden | MLP | Heads/KV | Head size | Base | EOS |
|---|---|---|---|---|---|---|---|
| SmolLM2-135M | 30 | 576 | 1536 | 9/3 | 64 | 100000 | 2 |
| Qwen3-0.6B | 28 | 1024 | 3072 | 16/8 | 128 | 1e6 | 151645, 151643 |
| Hy-MT3-1.8B | 32 | 2048 | 6144 | 16/4 | 128 | 10000, alpha 1000 | 120020 |
| Ministral-3-3B | 26 | 3072 | 9216 | 32/8 | 128 | 1e6, yarn 16, orig 16384 | Unknown (not in `config.json`) |

KV cache in F16: `2 * layers * kv_heads * head_dim * 2` bytes a token; Hy-MT3-1.8B: 64 KiB a token, 512 MiB at 8192 tokens.

## 7. Encoder-decoders and encoders

### 7.1 Marian [V: real opus-mt_tiny_rus-eng, encoder within 3.3e-6]

Embedding times `sqrt(d_model)` plus sinusoids, no embedding norm. **Post-norm**: `h = LN(h + attn(h))`, `h = LN(h + cross(h, enc))` in the decoder, `h = LN(h + fc2(act(fc1(h))))`; eps 1e-5; no final norm; biases everywhere; `act` from the config (`relu` in tiny and big-zle-en, `swish` in opus-mt-ru-en).
`logits = h * shared^T + final_logits_bias`. Decoder start = pad id. **Pad must be banned**: its row is zero, so its logit is 0, not low (`bad_words_ids`).

Names: `model.shared.weight`, `final_logits_bias` `[1,V]`, `model.{encoder,decoder}.layers.N.{self_attn,encoder_attn}.{q,k,v,out}_proj`, `.self_attn_layer_norm`, `.encoder_attn_layer_norm`, `.fc1`, `.fc2`, `.final_layer_norm`. Sinusoids may be stored; compute them. Weights are F16 on disk, and positions stop at `max_position_embeddings`: 256 in tiny, 512 in opus-mt-ru-en, 1024 in big-zle-en.
Encoder and decoder may have different vocabularies (`share_encoder_decoder_embeddings: false`): then `model.encoder.embed_tokens` and `model.decoder.embed_tokens` are used [S].

transformers normalizes punctuation of the source with `sacremoses` when that package is installed (quotes, dashes, spaces). The golden data here was made **without** it. Training used the Moses normalizer, so a port may improve real text; its effect is **Unknown**.

### 7.2 M2M100, NLLB [V: random tiny, 1.9e-6]

Embedding times `sqrt(d_model)` when `scale_embedding`; **pre-norm** (`h += attn(LN(h))`) and a final `layer_norm` in the encoder and in the decoder; relu; biases; eps 1e-5; no logits bias; head tied to `model.shared.weight`. Decoder start 2 (`</s>`), then the forced target language id. m2m100_418M: 12+12 layers, d 1024, FFN 4096, 16 heads, vocabulary 128112. small100 has 12 encoder and 3 decoder layers.

### 7.3 T5, MADLAD [V: random tiny, 3.3e-6 and 0]

Pre-norm with rms (no mean, no bias, eps 1e-6); no biases anywhere; attention is `softmax(Q K^T + bias)`, **not** divided by `sqrt(d_kv)`. FFN `wo(relu(wi(x)))`, or for `gated-gelu` `wo(gelu_tanh(wi_0(x)) * wi_1(x))`. `final_layer_norm` in both stacks. No absolute positions. F16 overflows in large T5 FFNs: keep activations in F32.

Output scaling by `d_model^-0.5` applies unless the config says `tie_word_embeddings: false`. Decide tying by the **file**, not by the flag: if `lm_head.weight` is stored and differs from the embedding, use it. In MADLAD it is a different matrix (cosine about 0 with the embedding).

Names: `shared.weight`, `{encoder,decoder}.block.N.layer.0.SelfAttention.{q,k,v,o}`, `.layer.0.layer_norm`, `.layer.0.SelfAttention.relative_attention_bias` (block 0), decoder `.layer.1.EncDecAttention`, FFN `.layer.{1|2}.DenseReluDense.{wi,wi_0,wi_1,wo}`, `final_layer_norm`, `lm_head`. MADLAD stores the embedding as `decoder.embed_tokens.weight` and names the aliases only in `__metadata__`.

MADLAD 3B: 32+32 layers, d 1024, FFN 8192, 16 heads, d_kv 128, vocabulary 256000. SAGE distilled: 8+8, d 512, 6 heads of 64, gated-gelu, EOS 2, vocabulary 50364, GPT-2 style `vocab.json` and `merges.txt`, stored `lm_head`.

### 7.4 BERT, RoBERTa, XLM-R [S, long-stable architectures; not run here]

`h = LN(word + token_type + position)`; post-norm: `h = LN(h + dense(attn(h)))`, `h = LN(h + dense(gelu(dense(h))))`; exact (erf) gelu; biases; eps 1e-12 (BERT), 1e-5 (RoBERTa, XLM-R).

- RoBERTa and XLM-R positions start at `padding_idx + 1 = 2`, so 514 rows give 512 tokens.
- Heads: token classification `classifier(h)`; BERT sequence classification `classifier(tanh(pooler.dense(h[0])))`; RoBERTa `out_proj(tanh(dense(h[0])))`; masked LM `decoder(LN(gelu(dense(h))))` with the tied embedding and a separate bias.
- Names: `bert.` or `roberta.` + `embeddings.{word_embeddings, position_embeddings, token_type_embeddings, LayerNorm}`, `encoder.layer.N.attention.self.{query,key,value}`, `.attention.output.{dense,LayerNorm}`, `.intermediate.dense`, `.output.{dense,LayerNorm}`, `pooler.dense`. Old files call the norm weights `gamma` and `beta`.

### 7.5 DeBERTa-v2, v3 [V: random tiny, 1.3e-6]

`h = LN(word)` (eps 1e-7), no positions, no token types in v3; BERT's post-norm block with other attention. `R = encoder.LayerNorm(encoder.rel_embeddings)`, `[2B, D]`, `B = position_buckets = 256`, one table for all layers.

```
idx[q,k] = clamp(bucket(q - k) + B, 0, 2B-1)
bucket(r) = r when |r| <= m, else sign(r) * (ceil(ln(|r|/m) / ln((M-1)/m) * (m-1)) + m)          m = B/2, M = max_position_embeddings (512)
score[q,k] = (Q_q . K_k  +  Q_q . Kp(R)[idx[q,k]]  +  K_k . Qp(R)[idx[q,k]]) / sqrt(3 * head_dim)
```

Both terms use the **same** index (a transposed second index gave an error of 0.89). With `share_att_key` (v3) `Kp = key_proj` and `Qp = query_proj`. v2-xlarge also has a convolution after layer 0 (`encoder.conv`) [S]. The relative terms are a gather over at most 512 columns per query: compute `Q_q . Kp(R)` once for all 512, then gather. DeBERTa overflows in F16 in some sizes; prefer F32 or BF16 activations [I].

Names: `deberta.embeddings.{word_embeddings,LayerNorm}`, `deberta.encoder.layer.N.attention.self.{query_proj,key_proj,value_proj}`, the other parts as BERT.

### 7.6 ModernBERT, mmBERT [V: random tiny, 4.6e-6]

Pre-norm, layer norm without bias (eps 1e-5), no biases. `h = norm(tok_embeddings)`; layer 0 has no `attn_norm`; `Wqkv` gives q, k, v in that order; RoPE on halves; `a|b = Wi(h)`, `Wo(gelu(a) * b)`; `final_norm`. Layers with `i % 3 == 0` are global with base 160000, the others local with base 10000 and `|q - k| <= 64`. Head: `norm(gelu(dense(h)))`, then `classifier`; sequence pooling by `classifier_pooling` (`mean` in the base model). Maximum 8192 tokens, so a whole EPUB chapter section fits.

Names: `model.embeddings.{tok_embeddings,norm}`, `model.layers.N.{attn_norm, attn.Wqkv, attn.Wo, mlp_norm, mlp.Wi, mlp.Wo}`, `model.final_norm`, `head.{dense,norm}`, `classifier`.

### 7.7 GECToR tagging [S: proofbird model cards and files]

Outputs `logits_labels` and `logits_d` (correct or not) for each word's first piece. Labels: `$KEEP`, `$DELETE`, `$APPEND_x`, `$REPLACE_x`, `$TRANSFORM_*` (case, merge, split, number, verb form by `verb-form-vocab.txt`). Apply all edits of a pass, run again, stop when nothing changes, at most 5 passes. `min_error_prob` 0.75 is the published default; a bias on `$KEEP` trades recall for precision. A tagger only makes small edits it can name, which suits proofreading: it cannot rewrite a sentence.

## 8. Generation

### 8.1 Processor order [S: generation/utils.py `_get_logits_processor`]

1. sequence_bias, 2. encoder repetition, 3. **repetition_penalty**, 4. no_repeat_ngram, 5. encoder no_repeat_ngram, 6. **bad_words**, 7. min_length, 8. min_new_tokens, 9. prefix_allowed_tokens, 10. **forced_bos**, 11. **forced_eos**, 12. remove invalid values, 13. exponential decay, 14. **suppress_tokens**, 15. begin_suppress, 16. custom; then only when sampling: 17. **temperature**, 18. top_h, 19. **top_k**, 20. **top_p**, 21. **min_p**, 22. typical, 23. epsilon, 24. eta; 25. watermark; 26. renormalize.

- Repetition: for each distinct id of prompt and output, `s < 0 ? s*p : s/p`. llama.cpp limits it to the last `penalty_last_n` tokens.
- top_k: remove `s < kth largest`, so ties survive. top_p: sort **ascending**, remove while the cumulative probability `<= 1 - p`. min_p: remove `p < min_p * p_max`. All keep at least one token (with beams, at least `count(eos) + 1`).
- forced_bos: when the decoder has 1 token. forced_eos: at `max_length - 1`.

llama.cpp's default order is penalties, dry, top_n_sigma, top_k, typical, top_p, min_p, xtc, **temperature last** [S: common/common.h], so equal settings give other distributions. Sampled output is not comparable across engines: test the distributions, not the text.

### 8.2 Beam search [S for the algorithm; golden results in 11.2]

`B` beams, `V` vocabulary, `K = max(2, 1 + count(eos)) * B`. Running scores start `[0, -1e9, ...]`, finished scores `-1e9`.

```
repeat:
  lp = log_softmax(logits)                       float32, whole vocabulary
  lp = processors(lp)                            they act on log-probabilities; renormalize_logits applies log_softmax again
  s  = running[:,None] + lp;  take the K best of the flattened B*V;  beam = i / V, token = i % V
  hit = token is EOS, or the length limit is reached
  running = the B best of the K after adding -1e9 to those that hit
  among the FIRST B of the K only: those that hit become candidates with score s / (generated_length ^ length_penalty)
  finished = the B best of old finished + candidates
  reorder the cache by beam
stop when no running beam can still win, or (early_stopping = true and B are finished), or all candidates hit
```

- `generated_length` excludes the prompt and the decoder start, and includes EOS. `length_penalty > 0` favours longer output, because scores are negative.
- "Can still win": `best_running / L^length_penalty > worst finished`, `L` = current generated length; with `early_stopping = "never"` and a positive penalty, `L` = the maximum length. Once false it stays false.
- Published settings: big-zle-en beams 4 and opus-mt-ru-en beams 6, both with `renormalize_logits` and a forced EOS at `max_length` 512; opus-mt tiny gives no beam count, so greedy; m2m100 beams 5 with `early_stopping: true`. Read `generation_config.json`, then `config.json`.
- The encoder runs once; its cross-attention K and V are shared by all beams.

## 9. Constrained decoding [S: llama.cpp grammars/README.md, src/llama-grammar.cpp]

GBNF: rules `name ::= ...`, start rule `root`; literals, classes `[a-z]`, `[^...]`, `.`, escapes `\n \t \" \\ \xHH \uHHHH \UHHHHHHHH`, `|`, groups, `* + ? {m} {m,} {m,n}`, `#` comments, and token terminals `<[id]>`, `<text>`, `!<...>`.

Engine: the state is a set of stacks of grammar positions. Expand rule references until each stack top is a character class; a token is allowed when the code points of its text can be consumed from some stack. Tokens may end in a partial UTF-8 sequence: carry it, and check that some allowed code point can complete it. End-of-generation is allowed only when some stack is empty. Left recursion is rejected.

- Mask before the other samplers. A cheap variant samples first and masks only when the chosen token is rejected; it gives the same greedy result.
- For speed [I]: a trie over the vocabulary's bytes, walked with the stack set, and cached masks for each distinct state.
- JSON schema to grammar in llama.cpp: objects keep the declared property order, `additionalProperties` false unless allowed; supports `enum`, `const`, `anyOf`, `oneOf` (as anyOf), `$ref`, `minItems/maxItems`, `minLength/maxLength`, integer `minimum/maximum`, `pattern` anchored with `^...$`, some `format`s. `allOf` is merged. Not `uniqueItems`, `contains`, `not`, `if/then`. The list of supported keywords is from the README and a partial reading of the converter: check it against `tests/test-json-schema-to-grammar.cpp` before promising parity.
- Unbounded whitespace makes small models loop; llama.cpp limits it to `| " " | "\n"{1,2} [ \t]{0,20}` (code; its README shows an older form).
- Truncation at the token limit gives invalid JSON whatever the grammar: report the finish reason.

## 10. n-gram language models

### 10.1 ARPA [V: the reader matches KenLM on its test model]

```
\data\
ngram 1=37
ngram 2=52

\1-grams:
-1.3835<TAB>looking<TAB>-0.301
...
\end\
```

Log base 10; words separated by one space; the last column is the backoff, absent on the highest order and optional (0) elsewhere; `<s>` has probability -99; `<unk>` should exist. Positive probabilities are errors.

Score of `w` after a context: the longest n-gram in the model that ends in `w`, plus the backoffs of all longer contexts that exist. A sentence starts with the state of `<s>` and adds `</s>`. State: the last `order - 1` words, shortened to what can still be extended; equal states can be merged in beam search.

### 10.2 KenLM binary, version 5 [V for probing by an independent reader; trie: vocabulary and unigrams checked on a real file, the packed levels S]

```
0    char[56]  "mmap lm http://kheafield.com/code format version 5\n\0", zero padded
56   f32 0, f32 1, f32 -0.5;  u32 1, u32 0xFFFFFFFF, u32 0;  u64 1        end 88
88   u8 order;  92 f32 probing_multiplier;  96 u32 model_type;  100 u8 has_vocabulary;  104 u32 search_version
108  u64 counts[order];  round up to 8
```

`model_type`: PROBING 0, REST_PROBING 1, TRIE 2, QUANT_TRIE 3, ARRAY_TRIE 4, QUANT_ARRAY_TRIE 5.

Probing: `u32 version (0), u32 bound`; vocabulary table with `max(n+1, (u64)(multiplier*n))` buckets of 12 bytes `{u64 MurmurHash64A(word, seed 0), u32 id}`; unigrams `{f32 prob, f32 backoff}` times `count + 1`; for orders 2 to n-1 a table of 16-byte `{u64 key, f32 prob, f32 backoff}`; for order n a table of 12-byte `{u64 key, f32 prob}`; then the words, NUL separated, in id order, beginning with `<unk>`.
Tables use linear probing from `key % buckets`, key 0 = empty. n-gram key: `h = id(w_n)`; then for each preceding word from the **nearest** to the farthest `h = (h * 8978948897894561157) ^ ((1 + id) * 17894857484156487943)` in u64. The sign bit of a stored probability is a flag: use `-|prob|`. Backoff `-0.0` means "no longer n-gram extends this".

Trie: `u64 count`, then that many sorted u64 word hashes (a word's id is its index + 1, `<unk>` is 0); for quantized types a block of `u8 version, u8 prob_bits, u8 backoff_bits`, padding to 8, then float tables per order; unigrams `{f32 prob, f32 backoff, u64 next}` times `count + 2`; then per order bit-packed records `word | prob (31 bits, sign implied) | backoff (32) | next`, each range sorted by word; the highest order `word | prob`. ARRAY types compress `next`.

Recommendation: read ARPA and probing, write our own format, and leave the trie for later: no public model of that kind matters to the owner's uses [I].

### 10.3 Modified Kneser-Ney estimation, as `lmplz` [V only that probabilities sum to 1 for a toy corpus; not compared with lmplz]

1. Count n-grams of order N over `<s> w1 ... </s>`.
2. Adjusted counts: highest order raw; a lower-order n-gram has the number of **distinct words that precede it**, except n-grams that begin with `<s>`, which keep the raw count.
3. For each order `t_k` = number of n-grams with adjusted count k (1..4): `Y = t1/(t1 + 2 t2)`, `D_k = k - (k+1) Y t_(k+1)/t_k` for k = 1, 2, 3 (3 is used for all larger counts). When some `t_k` is 0 or a discount is out of range, stop with an error or use the fallback 0.5, 1, 1.5. Small corpora hit this.
4. For a context `c` with sum `S` of adjusted counts and `N_k` successors in class k: `u(w|c) = (a(cw) - D(a(cw)))/S`, `gamma(c) = (D1 N1 + D2 N2 + D3 N3)/S` (plus pruned mass).
5. `p(w|c) = u(w|c) + gamma(c) p(w|c')`, `c'` = `c` without its first word; unigrams interpolate with the uniform `1/|V|`, `V` including `<unk>` and `</s>` but not `<s>`. `<unk>` gets only the uniform share.
6. The stored backoff of `c` is `gamma(c)`, 1 when `c` is no context.

Pruning removes n-grams by raw count for each order and adds their mass to `gamma`. The estimator sorts, so do it as an external sort when the corpus exceeds memory.

Uses: perplexity of a sentence to flag damaged text; ranking of translations or corrections; a character n-gram model of order 5 to 7 for finding OCR errors in books needs no word list and little memory [I].

## 11. Golden data

### 11.1 Recipe

A scratch venv (`torch` CPU, `transformers`, `tokenizers`, `sentencepiece`, `safetensors`, `gguf`), never shipped. Record package versions in the golden file.

- `torch.set_num_threads(1)`, `attn_implementation="eager"`, `dtype=float32`, `eval()`. Store input ids, a slice of the hidden states after the embedding, each layer and the last norm, the first-step top logits, greedy ids, and beam ids with scores.
- **Random tiny checkpoints**: build a config (2 to 4 layers, hidden 32 to 64, vocabulary 256), seed, create the model, `save_pretrained`. Fill buffers too: Gemma 4's `layer_scalar` stays 1 and then proves nothing. Choose sizes that trigger every branch: `head_dim != hidden/heads`, KV heads below heads, a sequence longer than the sliding window, both layer types, shared-KV layers, padding in a batch, T5 distances beyond the last bucket.
- For every special term add a negative control: change the term and see the comparison fail.
- Tolerance: 1e-5 relative on logits in F32; exact ids for greedy and beam.
- Tokenizers: ids from `tokenizers` and `sentencepiece` over a corpus with Russian text, decomposed `й` and `ё`, emoji sequences, runs of spaces and newlines, digits, invalid bytes, and special-token text inside user text. llama.cpp's own check string is `chktxt` in `conversion/base.py`.
- Quantization: `gguf-py` can **dequantize** everything but **quantize** only the non-K types here; K-type files come from `llama-quantize`. Compare decoding exactly and encoding by squared error.
- KenLM builds without Boost for `query` and `build_binary` (`-std=c++14 -DKENLM_MAX_ORDER=6`; C++17 fails); `lmplz` needs Boost.

### 11.2 Marian [V: `Helsinki-NLP/opus-mt_tiny_rus-eng`, float32, eager, no sacremoses]

`max_length` 512; scores are the final beam scores for length penalty 1.0 and 0.6, beams 4. `enc` = first four values of the first encoder output vector; `top5` = first decoder step, id:logit.

```
"Космический рейнджер прибыл на планету."
  in     6 26312 204 6 4763 234 20324 16623 15 23540 3 0
  enc    0.37885 -0.25105 0.27118 0.78659
  top5   5822:19.3994 25:17.8544 112:14.8749 115:12.0196 161:11.7845
  greedy 32000 5822 28075 298 8159 27 4 3135 3 0      beam: the same; -0.122436 / -0.294854
  text   Space Ranger arrived on the planet.
"Привет, как дела?"
  in     456 4493 2 54 2284 43 0
  enc    -0.77002 0.63733 1.01096 0.4207
  top5   18179:19.732 7570:16.9541 15642:16.296 810:14.6859 71:14.6392
  greedy 32000 18179 2 312 50 10 41 802 43 0          beam: the same; -0.209251 / -0.503922
  text   Hey, how's it going?
"Ошибка №5: файл не найден!"
  in     385 22580 226 587 1085 32 12041 21 9206 137 0
  enc    -0.14013 0.6927 -0.00709 0.82486
  top5   359:19.5351 4520:15.8814 810:14.5422 848:14.2431 480:13.6574
  greedy 32000 359 7120 313 416 32 25 5842 16 56 635 137 0
  beam   lp 1.0: 32000 359 7120 313 6 1 1085 32 25 5842 16 56 635 137 0    -0.182163
         lp 0.6: the greedy sequence                                        -0.496805
```

The third case separates a correct length penalty from a wrong one. It also shows a real defect of the model: with 4 beams and length penalty 1.0 the winner contains `<unk>` (id 1) for `№`, which disappears on decoding. For game text, ban `<unk>` in the output and protect symbols and placeholders outside the model.

### 11.3 KenLM [V: `lm/test.arpa`, order 5, `query` totals including `</s>`]

`looking on a little more loin` -1.56798; `also would consider beyond .` -17.59207.

## 12. Hazards for the design

1. Follow the file, not the preset name: tensor types, tying, shard names, head size, tokenizer flags.
2. Llama Q/K permutation in GGUF only; norm `+1` in GGUF only; HunYuan base already scaled in GGUF only. A loader needs one canonical form and one adapter for each container.
3. Q/K norm before RoPE (Qwen3, Gemma) or after (HunYuan).
4. The cache interface must cover recurrent state (Qwen3.5), shared K/V (Gemma 4), two window sizes, and beam reordering.
5. Pickle, templates, JSON indexes, GGUF headers and tokenizers come from downloads: bounded readers, no code execution, no path from a file name inside a file.
6. Special tokens in user text must stay text.
7. The host has 18 GB of RAM: Gemma 4 E2B in BF16 (10.2 GB) and MADLAD in F32 (11.8 GB) need mapped files and lazy conversion.
8. A local model behind the chat interface needs the template's thinking switch as an explicit option: the default differs between sizes of the same family.

## 13. Not verified, unknown

- Which translation model is best on Space Rangers text; the quality cost of Q4 against Q8 for translation.
- Real-weight runs of any decoder model here: the decoder equations were proved on random weights only, and names on real file headers. BERT and RoBERTa equations were not run.
- Byte equality of a K-type quantizer with llama.cpp; probabilities equal to `lmplz`; the bit-packed levels of KenLM tries.
- `gemma4_unified_text` differences, Gemma 4 MoE, Phi-4-mini and Ministral 3 details beyond the table.
- small100 run; Moses punctuation normalizer effect; initializer names inside the GECToR ONNX files.
