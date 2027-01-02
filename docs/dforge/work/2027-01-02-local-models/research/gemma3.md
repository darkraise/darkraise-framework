# Gemma 3, text part: research

Read on 2027-01-01. **[i]** marks an inference of this note; everything else was read in the source named. No weights were downloaded and no model was run.

Sources, by the short names used below:

| Name | Address | Revision |
|---|---|---|
| HF | `github.com/huggingface/transformers`, `src/transformers/models/gemma3/{configuration,modeling}_gemma3.py`, `modeling_rope_utils.py`, `masking_utils.py` | tag v5.27.1, commit 7c104998 |
| LC | `github.com/ggml-org/llama.cpp`, `src/models/gemma3.cpp`, `src/llama-{hparams,model,vocab,chat,kv-cache-iswa}.*`, `conversion/{gemma,base}.py`, `ggml/src/ggml-cpu/vec.h` | tag v1.3.0, commit f1abd29b |
| Report | Gemma 3 Technical Report, `arxiv.org/abs/2503.19786` | HTML version |
| Configs, templates, safetensors headers | `huggingface.co/unsloth/gemma-3-{270m,1b,4b,12b}-it` | 23cf460f, 5b11413a, bf46152c, 9478e665 |
| GGUF headers | `huggingface.co/ggml-org/gemma-3-{270m,1b,4b,12b}-it-GGUF` | e7647be1, f9c28bcd, d0976223, ec0cbabd |

Copies of these files lie in `/root/.cache/darkraise-models/next/dl/gemma3` (`hf/`, `lc/`, `cfg/`, `tok/`).

## 1. Sizes

| | 270M | 1B | 4B | 12B |
|---|---|---|---|---|
| `hidden_size` D | 640 | 1152 | 2560 | 3840 |
| `num_hidden_layers` | 18 | 26 | 34 | 48 |
| `num_attention_heads` | 4 | 4 | 8 | 16 |
| `num_key_value_heads` | 1 | 1 | 4 | 8 |
| `head_dim` | 256 | 256 | 256 | 256 |
| heads x width (differs from D) | 1024 | 1024 | 2048 | 4096 |
| `intermediate_size` | 2048 | 6912 | 10240 | 15360 |
| `sliding_window` W | 512 | 512 | 1024 | 1024 |
| full layers (index from 0) | 5, 11, 17 | 5, 11, 17, 23 | 5, 11, 17, 23, 29 | 5, 11, ..., 47 |
| `max_position_embeddings` | 32768 | 32768 | 131072 | 131072 |
| `rope_scaling` | none | none | linear, 8 | linear, 8 |
| rows of the token table, safetensors | 262144 | 262144 | 262208 | 262208 |
| configuration | flat | flat | wrapped | wrapped |

The same for all: `rms_norm_eps` 1e-6, `query_pre_attn_scalar` 256, `hidden_activation` `gelu_pytorch_tanh`, `rope_theta` 1,000,000, `rope_local_base_freq` 10,000, no biases, both softcaps null, tied output, ids pad 0, eos 1, bos 2, unk 3.

## 2. The network

For token ids `t`, places `p` from 0, layer `i`:

```
x = E[t] * sqrt(D)
for each layer i:
    y = N1(x)                                     input_layernorm
    q = Wq y; k = Wk y; v = Wv y
    q = Nq(q), k = Nk(k)                          each head's 256 columns alone, before rotation
    q = R_i(q, p), k = R_i(k, p)                  base and factor by the kind of the layer
    a = softmax(q k^T * s + mask_i) v             s = 1/sqrt(query_pre_attn_scalar) = 1/16
    x = x + N2(Wo a)                              post_attention_layernorm
    y = N3(x)                                     pre_feedforward_layernorm
    x = x + N4(Wd (gelu_tanh(Wg y) * Wu y))       post_feedforward_layernorm
logits = E N(x)                                   the unscaled token table; no softcap
N(x) = x / sqrt(mean(x^2) + eps) * g
gelu_tanh(x) = 0.5 x (1 + tanh(sqrt(2/pi) (x + 0.044715 x^3)))
```

Differences from the Llama form of the engine (`TransformerBuilder.Language`, `DecoderFamily`, read at 33483ed4):

1. **Four norms a layer.** N2 and N4 act on the output of the attention and of the feed-forward part, before the addition. New nodes are not needed: `Normalize` exists.
2. **Norm weights are stored as `g - 1` in safetensors**: HF computes `x * (1 + weight)`. This holds for all seven kinds, Q/K norms included. **GGUF holds `g`**: the converter adds 1 to every name that ends in `norm.weight`. Adding 1 to BF16 has to be done in F32.
3. **Scaled embedding**, for the input only. `EmbeddingScale` exists. LC uses the exact `sqrtf(D)`. HF rounds the factor to the type of the weights: in BF16 it is 25.25, 34, 50.5 and 62 instead of 25.298, 33.941, 50.596 and 61.968; in F32 it is exact. Use the exact one, as LC, and make reference data with HF in F32 [i].
4. **Head width 256** is not D / heads. `LanguageSpec.HeadWidth` covers that.
5. **Query scaling** by `query_pre_attn_scalar`, not by the head width. Both are 256 in these four models, so the engine's `1/sqrt(HeadWidth)` gives the same. Only the 27B differs (168, with heads of 128). GGUF has no key for it: LC uses the head width, and for 62 layers D / heads. Read the setting from `config.json`; the small test models of section 9 differ there.
6. **Q/K norm before rotation**, as Qwen3: `HeadNorm.BeforeRotation`.
7. **Two kinds of layers.** Layer `i` is full when `(i + 1) % 6 == 0`, else local (Report: 5 local for each full one, a local one first). If `layer_types` is present, it decides.
   - Full: base 1,000,000, and for 4B and 12B every frequency divided by 8 (`linear`).
   - Local: base 10,000 and **never** the factor.
   - Frequencies `base^(-2j/256)` for j = 0..127, `/ 8` where linear. Halves are paired (`rotate_half`), and the GGUF converter does not reorder Q and K rows.
8. **Window.** In a local layer a token at place `p` sees the places `p - W + 1 .. p`: W tokens with itself. HF: `kv_idx > q_idx - sliding_window`; LC: masked when `p1 - p0 >= n_swa`. Both are equal.
9. **Activation**: the tanh form of GELU for the gate. The engine has only the exact form. They differ by up to about 5e-4, so the exact one would give wrong numbers without any sign of it. LC computes it on the processor through a table over F16 inputs, so its logits differ slightly from a direct computation.
10. **Tied output.** No `lm_head.weight` in the files; `config.json` of these models does not say `tie_word_embeddings`, and its default in HF is **true** here (for Llama it is false). A file that has `lm_head.weight` and says false is possible.
11. The gate, the two products and the residual sums are as in Llama. Nothing else differs; there is no dropout at inference and no softcap.

### Cache

- **Correct without any change of the cache [i]:** the engine gives each row a range (first cache row, count). Local layers need a second input of ranges: `count = min(p + 1, W)`, `first = start of the slot + p + 1 - count`. Keys and values of all tokens stay.
- **Saving memory** needs a ring of `W + largest run` rows for each slot in local layers (LC: `min(n_ctx, W * sequences + n_ubatch)`, rounded up to 256). Then a beginning of a prompt can only be used again while its last W rows are still there, so `KeyValueCache` has to know it. LC has the switch `swa_full` for the same reason.
- Bytes for one sequence in F16, computed (`2 * kv heads * 256 * 2` a row and layer; ring = W + 512 rows):

| Context | 270M all / ring | 1B | 4B | 12B |
|---|---|---|---|---|
| 8,192 | 144 / 39 MiB | 208 / 54 | 1,088 / 334 | 3,072 / 992 |
| 32,768 | 576 / 111 | 832 / 150 | 4,352 / 814 | 12,288 / 2,528 |
| 131,072 | beyond the model | beyond | 17,408 / 2,734 | 49,152 / 8,672 |

  So on the 12 GB card a 12B Q4_K_M (7.3 GB) with all rows holds 8,192 tokens with little room, and with the ring 32,768 [i]. 4B holds 32,768 either way.
- Limiting a text to W tokens, as the engine does for other windows, would leave 512 or 1,024 tokens: not useful.
- Values between layers get large. Unsloth says that plain float16 fails for Gemma 3 (`docs.unsloth.ai/models/gemma-3-how-to-run-and-fine-tune`). Keep rows between layers in F32, as the engine does. LC keeps the cache in F16.

## 3. Weights

Safetensors, one shard or several with `model.safetensors.index.json`, all BF16. Prefix `P` is `model.` in 270M and 1B, and **`language_model.model.`** in 4B and 12B. HF since 4.52 may save wrapped models as `model.language_model.` **[i, not seen in these files]**; accept it too.

| Engine | Safetensors | GGUF | Shape (rows, columns) |
|---|---|---|---|
| `dec.token_embd` | `P embed_tokens.weight` | `token_embd.weight` | vocabulary, D |
| `attn_norm` | `P layers.N.input_layernorm.weight` | `blk.N.attn_norm.weight` | D |
| `attn_q` | `.self_attn.q_proj.weight` | `.attn_q.weight` | heads x 256, D |
| `attn_k` | `.self_attn.k_proj.weight` | `.attn_k.weight` | kv heads x 256, D |
| `attn_v` | `.self_attn.v_proj.weight` | `.attn_v.weight` | kv heads x 256, D |
| `attn_output` | `.self_attn.o_proj.weight` | `.attn_output.weight` | D, heads x 256 |
| `attn_q_norm` | `.self_attn.q_norm.weight` | `.attn_q_norm.weight` | 256 |
| `attn_k_norm` | `.self_attn.k_norm.weight` | `.attn_k_norm.weight` | 256 |
| new: N2 | **`.post_attention_layernorm.weight`** | `.post_attention_norm.weight` | D |
| `ffn_norm` (N3) | **`.pre_feedforward_layernorm.weight`** | `.ffn_norm.weight` | D |
| `ffn_gate`, `ffn_up` | `.mlp.gate_proj.weight`, `.mlp.up_proj.weight` | `.ffn_gate.weight`, `.ffn_up.weight` | F, D |
| `ffn_down` | `.mlp.down_proj.weight` | `.ffn_down.weight` | D, F |
| new: N4 | `.post_feedforward_layernorm.weight` | `.post_ffw_norm.weight` | D |
| `dec.output_norm` | `P norm.weight` | `output_norm.weight` | D |

**Trap:** `post_attention_layernorm` is the norm before the feed-forward part in Llama and the norm after the attention here.

To be ignored in 4B and 12B: `vision_tower.*`, `multi_modal_projector.*`. In GGUF the image part is a separate `mmproj` file. Tensors: 236 (270M), 340 (1B), 444 (4B), 626 (12B) in GGUF: 13 a layer and 2.

Types seen in GGUF: norms F32. Widths 640 and 1152 are not multiples of 256, so `Q4_K_M` of 270M and 1B is a mixture of **Q5_0**, Q8_0, Q4_K and Q6_K, with a Q8_0 token table. 4B and 12B have Q4_K and Q6_K, with a Q6_K token table. QAT files have Q4_0 and a Q8_0 token table. The engine reads all of these. It does not read Q4_1, Q2_K, Q3_K and the IQ types.

## 4. Settings

### `config.json`

- 270M, 1B: `"model_type": "gemma3_text"`, `"architectures": ["Gemma3ForCausalLM"]`, settings at the top.
- 4B, 12B: `"model_type": "gemma3"`, `"architectures": ["Gemma3ForConditionalGeneration"]`, settings in **`text_config`** (with `"model_type": "gemma3_text"`), beside `vision_config`, `boi_token_index` 255999, `eoi_token_index` 256000, `image_token_index` 262144, `mm_tokens_per_image` 256. The engine today refuses architectures that do not end in `ForCausalLM`.
- **Google's own 4B file leaves most out.** In the copies `mlx-community/gemma-3-4b-it-bf16` and `gaunernst/gemma-3-4b-it-qat-autoawq` the whole `text_config` is:
  `{"hidden_size": 2560, "intermediate_size": 10240, "model_type": "gemma3_text", "num_hidden_layers": 34, "rope_scaling": {"factor": 8.0, "rope_type": "linear"}, "sliding_window": 1024}`.
  So the defaults of HF are needed: `vocab_size` 262208, `hidden_size` 2304, `intermediate_size` 9216, `num_hidden_layers` 26, `num_attention_heads` 8, `num_key_value_heads` 4, `head_dim` 256, `hidden_activation` `gelu_pytorch_tanh`, `max_position_embeddings` 131072, `rms_norm_eps` 1e-6, `tie_word_embeddings` true, `query_pre_attn_scalar` 256, `sliding_window` 4096, pattern 6, bases 1e6 and 1e4.
- The activation is under `hidden_activation`, not `hidden_act`. The engine's fallback today is Swish, which would be wrong without a sign of it.
- Kinds of layers: `layer_types` (`sliding_attention`, `full_attention`); else `sliding_window_pattern` (older files); else 6. The 270M file has `layer_types` and an unused `_sliding_window_pattern`.
- Rotation, old form: `rope_theta`, `rope_local_base_freq`, `rope_scaling` (full layers only). New form (transformers 5): `"rope_parameters": {"full_attention": {"rope_type", "rope_theta", "factor"}, "sliding_attention": {"rope_type", "rope_theta"}}`.
- `use_bidirectional_attention: true` is EmbeddingGemma: refuse it for chat.
- Refuse non-null `attn_logit_softcapping` or `final_logit_softcapping` unless implemented.

### GGUF, `general.architecture` = `gemma3`

`gemma3.context_length`, `.embedding_length`, `.block_count`, `.feed_forward_length`, `.attention.head_count`, `.attention.head_count_kv`, `.attention.key_length`, `.attention.value_length`, `.attention.layer_norm_rms_epsilon`, `.attention.sliding_window`, `.rope.freq_base` (full layers), and for 4B and 12B `.rope.scaling.type` = `linear`, `.rope.scaling.factor` = 8.

Not in the files that were read, so a reader needs the defaults of LC:

- `gemma3.rope.freq_base_swa`: default 10,000. New converters write it when the configuration has the new form.
- `gemma3.attention.sliding_window_pattern`: a number or an array of flags (true = local); default 6.
- The scaling factor is for full layers only.
- No `output.weight`: tied. No key for the activation (always the tanh GELU) or for the query scaling.
- No `attention.sliding_window`, or 0: every layer is full.
- Optional `gemma3.final_logit_softcapping`: `c * tanh(logits / c)`. Absent in Google's models.

The engine today refuses `linear` scaling, and its GGUF reader sets `hidden_act` to `silu`.

## 5. Tokenizer

One SentencePiece BPE vocabulary for all sizes: 262,144 pieces, and `<image_soft_token>` 262144, which only the configuration of transformers adds. `tokenizer.model`: model type BPE, normalizer `identity`, no added space in front, white space kept, byte fallback.

| Ids | What |
|---|---|
| 0-5 | `<pad>`, `<eos>`, `<bos>`, `<unk>`, `<mask>`, `[multimodal]` |
| 6-104 | `<unused0>` .. `<unused98>` |
| 105, 106 | `<start_of_turn>`, `<end_of_turn>` |
| 107-137 | runs of 1 to 31 `\n` |
| 138-167 | runs of 2 to 31 spaces |
| 168-237 | HTML tags such as `<table>`, `<b>`, `</code>` |
| 238-493 | bytes `<0x00>` .. `<0xFF>` |
| 494-255967 | ordinary pieces; 236743 is a single space |
| 255968-255998 | runs of 1 to 31 tabs |
| 255999, 256000 | `<start_of_image>`, `<end_of_image>` |
| 256001-262143 | `<unused99>` .. |

- **GGUF:** `tokenizer.ggml.model` = `llama`, `.pre` = `default`, `add_space_prefix` = false, `add_bos_token` = true, `add_eos_token` = false, scores `-(id - 494)`, no merges. Types: 1 normal, 3 control (also all `<unusedN>` and `<mask>`), 4 user-defined (`[multimodal]`, runs of line ends, spaces and tabs, HTML tags), 6 bytes. In user-defined tokens the converter writes real spaces in place of `▁`. Some files (Unsloth 4B, QAT of ggml-org) have 262,208 tokens, the last of type 5 (`[PAD262205]`); the count then equals the rows of the table.
- **`tokenizer.json`** (33 MB): BPE with 514,906 merges as pairs, `byte_fallback`, `fuse_unk`, `ignore_merges` false; normalizer `Replace " " -> "▁"`; post-processor puts `<bos>` in front; decoder `Replace "▁" -> " "`, `ByteFallback`, `Fuse`; 6,415 added tokens, all with `normalized: false`, nine of them `special`.
  Pre-tokenizer: `{"type": "Split", "pattern": {"String": " "}, "behavior": "MergedWithPrevious", "invert": false}`. **It does nothing**, because the normalizer has already replaced every space. The engine refuses this `Split` today (it takes only `Isolated` with a known expression): accept exactly this one when a normalizer replaces spaces, as no splitter.
- There are no words to split at, so a whole paragraph between two added tokens is one BPE input. The heap of merges matters; the cache of words does not help.
- Digits are single tokens. There is no Unicode normalization: decomposed letters stay decomposed.
- **Measured here:** merging by the scores of the GGUF file and merging by `tokenizer.json` each gave the ids of `sentencepiece` 0.2.3 for 3,000 random texts and for 20 of 23 chosen ones. The three others contain a literal `▁▁`, `<start_of_turn>` or `<unused5>`, where the files treat special text differently. Both of the engine's ways are therefore right in principle.
- User text must not become control tokens: 0-4, 6-106, 255999, 256000 and 256001 up. User-defined tokens (line ends, spaces, tabs, tags) **must** be found in user text, else the ids are wrong.

Ids for tests, without `<bos>`:

| Text | Ids |
|---|---|
| `Hello, world!` | 9259 236764 1902 236888 |
| ` Hello` | 26352 |
| `Hello  world` | 9259 138 12392 |
| `a`, 33 spaces, `b` | 236746 167 138 236763 |
| `line one\nline two\n\n  indented\r\n\tTab` | 1257 886 107 1257 1156 108 138 724 16764 251 107 255968 7874 |
| `1234567 3.14` | 236770 236778 236800 236812 236810 236825 236832 236743 236800 236761 236770 236812 |
| `Привет, мир! Как дела?` | 116130 236764 58562 236888 30478 22633 236881 |
| `Xin chào thế giới` | 72610 36355 21121 32025 |
| `今日はいい天気ですね。` | 90082 18137 228212 31875 236924 |
| U+13000, space, U+0007 | 478 385 366 366 236743 245 |
| `<b>bold</b> <table>` | 200 15640 209 236743 168 |
| `def f(x):\n    return x  # ok\n` | 2063 517 236769 236781 1473 107 140 2060 1123 138 236865 7546 107 |

## 6. Chat template

The same text for 1B, 4B and 12B (`chat_template.jinja`, and `tokenizer.chat_template` in GGUF):

(Left out here: the template. It is in the files of the model.)

Unsloth's 270M adds two comments and `elif message['content'] is defined` before the last exception.

- Result for a system text `Be brief.` and a user text `Hello`:
  `<bos><start_of_turn>user\nBe brief.\n\nHello<end_of_turn>\n<start_of_turn>model\n`
  = 2 105 2364 107 3912 8652 236761 108 9259 106 107 105 4368 107.
- There is no system turn: the text goes in front of the first user text. Roles must alternate, else the template raises. Two user messages in a row, or a role `tool`, have to be merged by the caller.
- The template writes `<bos>` itself: do not add a second one. The Report says that text must begin with exactly this token.
- `tools` is not read by the template (section 8).

**End tokens:** `generation_config.json` has `"eos_token_id": [1, 106]`. **The GGUF files of ggml-org have only `eos_token_id` = 1 and no `eot_token_id`**, but a chat answer ends with 106 `<end_of_turn>`. LC finds it by its text. The engine's `GenerationSettings.FromGguf` reads only the three keys, so a chat would run past its end: add 106 for `gemma3`, or `<end_of_turn>` when it is a control token. Unsloth's files have 106 there, and not 1.

**Sampling:** `generation_config.json`: `do_sample` true, `top_k` 64, `top_p` 0.95, no temperature (1.0 is the default of HF). Unsloth gives as settings of the Gemma team: temperature 1.0, top-k 64, top-p 0.95, min-p 0, no repetition penalty. Most GGUF files have no `general.sampling.*`, so the engine would choose greedily; a default for the family would be needed.

## 7. Files without a login, and licence

Google's own repositories `google/gemma-3-*` need a login and consent. These are open (checked through the API, `gated: false`); sizes in bytes:

| File | 270M | 1B | 4B | 12B |
|---|---|---|---|---|
| `ggml-org/gemma-3-*-it-GGUF` Q4_K_M | - | 806,058,240 | 2,489,757,856 | 7,300,574,976 |
| the same, Q8_0 | 291,545,600 | 1,069,306,368 | 4,130,226,336 | 12,509,949,696 |
| the same, f16 | - | 2,006,573,568 | 7,767,474,336 | 23,539,658,496 |
| `unsloth/gemma-3-*-it-GGUF` Q4_K_M | 253,115,424 | 806,058,272 | 2,489,894,016 | 7,300,778,336 |
| the same, Q5_K_M | 260,027,424 | 851,345,696 | 2,829,698,176 | 8,445,036,896 |
| the same, Q6_K | 282,975,264 | 1,011,738,656 | 3,190,740,096 | 9,660,811,616 |
| `ggml-org/gemma-3-*-it-qat-GGUF` Q4_0 | 241,410,624 | 720,425,600 | 2,526,080,992 | 7,131,017,792 |
| `unsloth/gemma-3-*-it` safetensors BF16 | 536,223,056 | 1,999,811,208 | 8,600,277,880 | 24,374,793,024 |

- File names: `gemma-3-1b-it-Q4_K_M.gguf`, `gemma-3-1b-it-qat-Q4_0.gguf`, and so on. The folders also hold `mmproj-*.gguf` (images, about 0.85 GB), which is not a language model: give it a clear refusal.
- QAT means that Google trained on for about 5,000 steps with quantization in place (Report 2.3), so Q4_0 loses less.
- For the 6 GB host: 270M and 1B in every form, 4B up to Q5_K_M. 12B only on the card [i].
- **Licence:** Gemma Terms of Use, `ai.google.dev/gemma/terms` (now at `gemma.ai/resources/terms/`, last modified 2026-04-01). Not an open-source licence. Who passes on the model or a derivative must pass on the use restrictions (3.2) and the agreement, mark changed files and add a notice text. Google claims no rights in outputs. The engine ships no weights, so this is the user's matter; say it in the documents.

## 8. Tools

**Gemma 3 has no tokens for tools**; calling is done by the prompt. Google's page for it now describes Gemma 4, so the wording is taken from a quotation of 2025-03-26 (`simonwillison.net/2025/Mar/26/function-calling-with-gemma`). In the first user turn, before the tools as JSON schema and the question:

(Left out here; the page has it.)

or, in the other form, `[func_name1(params_name1=params_value1, params_name2=params_value2...), func_name2(params)]`. The JSON form fits the engine's JSON constraint. An official form for results is **Unknown**; an example of Philipp Schmid (`philschmid.de/gemma-function-calling`, 2025-03-14) puts them into a user turn between ` ```tool_output ` and ` ``` `.

**FunctionGemma 270M** (`google/functiongemma-270m-it`, December 2025) is the same network as 270M, trained only for calls. Open: `unsloth/functiongemma-270m-it` (79eaaa84), `ggml-org/functiongemma-270m-it-GGUF` (2566ce14; `functiongemma-270m-it-q8_0.gguf`, 291,557,792 bytes). Once Gemma 3 runs, it needs only its format, and it is a small real test of tool calls. Its card says that it is meant to be trained further and is not for dialogue.

- Tokens: 46/47 `<start_function_declaration>`/`<end_function_declaration>`, 48/49 `<start_function_call>`/`<end_function_call>`, 50/51 `<start_function_response>`/`<end_function_response>`, 52 `<escape>` (around every text value).
- **In GGUF they have type 4, user-defined, and not control**, so they would be found in user text: a way to inject calls. The engine should treat them as control tokens.
- End tokens 1, 50 and 106: the model writes its call and then `<start_function_response>`, where it stops and waits.
- Prompt: a turn of the role `developer` with a sentence and one declaration between those tokens for each tool; the text is left out here, it is in the template.
- Answer: `<start_function_call>call:get_current_temperature{location:<escape>London<escape>}<end_function_call>`; numbers and flags stand bare, lists in `[]`, objects in `{}`.
- Result: `<start_function_response>response:NAME{key:value,...}<end_function_response>` directly behind the call, after which the model goes on in the same turn.
- The template (`dl/gemma3/cfg/fn.chat_template.jinja`) uses macros that call each other, `namespace`, `dictsort`, `map('upper')`, `is mapping`. It takes the role `developer` or `system`, and wants a name in each tool message.

## 9. Small models for tests

- `hf-tiny-v2/tiny-random-Gemma3ForCausalLM` (5875acc9, 67 MB, F32): 2 layers, `layer_types` full then sliding, heads of 16 columns with `query_pre_attn_scalar` 256 (so the scale is 1/16, not 1/4), **untied** output, `rope_parameters` in the new form, window 4096 with 512 positions, so the window never acts.
- `trl-internal-testing/tiny-Gemma3ForConditionalGeneration` (82a229b5, 8.6 MB, BF16): the wrapped form, 2 layers, linear factor 8, window 1024, images to be ignored.
- Neither tests the window or the pattern. Make one with `golden.py`: 7 or more layers, a window of 4 to 8, head width different from D / heads, linear factor, norm weights not zero, a text several windows long; compare reading at once with token by token [i].

## 10. Gemma 2 and Gemma 4

**Gemma 2** (`gemma2`; 2B, 9B; LC `gemma2.cpp`, config of `unsloth/gemma-2-2b-it`) **comes almost free.** The same four norms, scaling, activation, tied output and `norm + 1`. Beyond Gemma 3: no Q/K norm; softcap 50 on attention scores (`50 * tanh(q k s / 50)` before the softmax: a parameter of the attention kernels on both backends) and 30 on logits; window 4096 with every second layer full; one base 10,000. Its vocabulary has 256,000 tokens and `<end_of_turn>` is 107. The attention softcap is the only costly part, and the model is older and weaker than Gemma 3.

**Gemma 4** (`google/gemma-4-E2B-it`, E4B, 12B, 26B-A4B, 31B; open without login, **Apache-2.0**; LC `gemma4.cpp`) **does not come free**, but the 12B is closer than the small ones:

- All: heads of 512 columns in full layers and 256 in local ones; other numbers of key-value heads for each kind (12B: 8 local, 1 full); `proportional` rotation of a quarter of the columns in full layers (GGUF gives divisors in `rope_freqs.weight`); attention scale 1; an RMS norm without weights on the values; a scale for each layer's output (`layer_output_scale`); logit softcap 30; norm weights stored as they are, without the `+ 1`, in both kinds of files; new texts for the same ids: `<|turn>` 105, `<turn|>` 106, and trained tool tokens 46-52 such as `<|tool_call>`. GGUF tokenizer `gemma4` with merges, the same pieces.
- 12B (48 layers, D 3840, no per-layer embedding, no shared layers): values can be the keys (`attention_k_eq_v`). Needs just the list above.
- E2B, E4B also need a second embedding for each layer and 20 (E2B) or 18 (E4B) layers that use the cache of earlier ones; 26B is a mixture of experts.
- **Judgement [i]:** build the layer description of Gemma 3 as a list with the kind, head width, key-value heads, frequencies and window **of each layer**. Then Gemma 4 12B is a later small step. It is stronger, has trained tool calls and a free licence, and its Q4 size is near that of Gemma 3 12B.

## 11. What changes in the engine [i]

1. `DecoderFamily`: `gemma3_text`, `gemma3`; GGUF `gemma3`; defaults of section 4; `text_config`; the two name prefixes; `hidden_activation`.
2. `LanguageSpec`: frequencies, window by kind of layer; attention scale; norms after the two parts.
3. Graph: a second constant of frequencies, a second input of ranges, two more `Normalize`.
4. Activation `GeluTanh` in the CPU kernels (each tier) and `functions.glsl`.
5. `WeightSet`: add 1 to norms from safetensors.
6. `TokenizerJson`: the `Split` of section 5. `GenerationSettings`: end token and sampling for GGUF.
7. Linear rotary scaling, for full layers.
8. Later, for memory: the ring cache in local layers.

## 12. Unknown

- Google's own wording today for Gemma 3 tool prompts, and the form of the results: the page was replaced by one for Gemma 4, and the archive refused (HTTP 429).
- Google's own gated files were not opened; open copies stood in for them.
- Speed and quality of any of these on this engine or card; logits of real weights. No model was run.
- Whether F16 is enough for cached values in all sizes: LC does it, no published measurement was found.
