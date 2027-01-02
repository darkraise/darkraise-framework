# Qwen3.5 dense language models: facts for an implementer

Researched 2027-01-01. Text use only. Marks: **[V]** read in a source or measured from published bytes, **[I]** my inference, **[U]** not confirmed.

## 0. Sources

| Short name | Address | Revision |
|---|---|---|
| HF-code | github.com/huggingface/transformers, `src/transformers/models/qwen3_5/{modeling,configuration,tokenization}_qwen3_5.py`, `cache_utils.py`, `tests/models/qwen3_5/` | `bca8e2bce57fcb10b418a54c37b8585d35449c16` (2026-12-31) |
| llama.cpp | github.com/ggml-org/llama.cpp, `src/models/qwen35.cpp`, `src/models/delta-net-base.cpp`, `src/llama-memory-{recurrent,hybrid}.cpp`, `conversion/{qwen,base}.py`, `ggml/src/ggml-cpu/ops.cpp`, `tools/server/` | `1eaa3059aaa0c7d61c950bf6a35657cec2582816` (2027-01-01) |
| Cards | huggingface.co/Qwen/Qwen3.5-{0.8B,2B,4B,9B,27B} | 0.8B `2fc06364`, 2B `15852e8c`, 4B `851bf6e8`, 9B `c2022362` (all 2026-03-02); 27B `81a287ca` (2026-11-20) |
| GGUF | huggingface.co/ggml-org/Qwen3.5-4B-GGUF `8d43d974`, ggml-org/Qwen3.5-0.8B-GGUF `1c0b5292`, unsloth/Qwen3.5-{0.8B,2B,4B,9B,27B}-GGUF (`6ab46149`, `f6d5376b`, `e87f1764`, `3885219b`, `3221f178`), bartowski/Qwen_Qwen3.5-4B-GGUF `4168f45a` | read 2027-01-01 |

Copies of the configurations, templates, reference code and tensor lists (`tensors.json` per model: name, type, shape) are in
`/root/.cache/darkraise-models/next/research/qwen35-src/`.

## 1. Sizes [V]

Dense: 0.8B, 2B, 4B, 9B, 27B; `-Base` repositories exist for 0.8B, 2B, 4B, 9B (none found for 27B). 35B-A3B, 122B-A10B and 397B-A17B are mixtures of experts.
Repositories created 2026-02-24 (27B) to 2026-02-28 (0.8B, 2B). Licence of all five: Apache-2.0, "Copyright 2026 Alibaba Cloud", not gated.
Every model is published as an image-and-text model (`Qwen3_5ForConditionalGeneration`); there is no separate text-only repository.

| | 0.8B | 2B | 4B | 9B | 27B |
|---|---|---|---|---|---|
| layers L | 24 | 24 | 32 | 32 | 64 |
| hidden H | 1024 | 2048 | 2560 | 4096 | 5120 |
| MLP inner | 3584 | 6144 | 9216 | 12288 | 17408 |
| attention heads / KV heads (head 256) | 8 / 2 | 8 / 2 | 16 / 4 | 16 / 4 | 24 / 4 |
| linear key heads Hk / value heads Hv (both 128 wide) | 16 / 16 | 16 / 16 | 16 / 32 | 16 / 32 | 16 / 48 |
| output tied to the embedding | yes | yes | yes | no | no |
| text parameters (counted from headers) | 752,393,024 | 1,881,825,088 | 4,205,751,296 | 8,953,803,264 | 26,895,998,464 |
| safetensors, whole | 1.75 GB | 4.55 GB | 9.32 GB | 19.31 GB | 55.6 GB |
| of it text / vision / extra head (bytes) | 1,504,791,232 / 201,185,792 / 40,905,728 | 3,763,655,360 / 662,833,152 / 121,656,320 | 8,411,510,272 / 667,028,480 / 241,199,104 | 17,907,614,208 / 912,020,960 / 486,581,248 | 53,792,013,824 / 921,460,192 / 849,398,784 |
| GGUF Q4_K_M (unsloth) | 532,517,120 | 1,280,835,840 | 2,740,937,888 | 5,680,522,464 | 16,740,812,704 |
| GGUF Q6_K (unsloth) | 639,029,504 | 1,574,961,408 | 3,525,956,768 | 7,458,301,152 | 22,453,933,984 |
| GGUF Q8_0 (unsloth) | 811,843,840 | 2,012,012,800 | 4,482,403,488 | 9,527,502,048 | 28,595,763,104 |
| recurrent state per sequence, float32 | 19.3 MiB | 19.3 MiB | 50.3 MiB | 50.3 MiB | 149.6 MiB |
| key/value cache per token, 16 bit | 12 KiB | 12 KiB | 32 KiB | 32 KiB | 64 KiB |
| that cache at 32,768 tokens | 384 MiB | 384 MiB | 1 GiB | 1 GiB | 2 GiB |

Common to all: vocabulary 248320, kernel 4, `rms_norm_eps` 1e-6, `rope_theta` 1e7, `partial_rotary_factor` 0.25, context 262144, SiLU, no biases.

Fit in 12 GB [I]: 0.8B to 4B in any form up to BF16 (4B BF16 = 8.42 GB); 9B up to Q8_0 (9.53 GB) with a short context, Q4_K_M to Q6_K comfortably.
27B only in about 2 to 3 bits (UD-IQ2_XXS 8.57 GB, UD-IQ2_M 10.19 GB, UD-Q2_K_XL 11.21 GB) with a few thousand tokens: not a sensible target.
A 6 GB process holds 0.8B, 2B, 4B up to Q8_0; 9B Q4_K_M only if its file is mapped and not counted.

Same network, other weights [V from config.json]: Qwen3.6-27B and Qwen3.8-27B have `model_type: qwen3_5` and the same dimensions as 27B. Their extra keys
(`output_gate_type: "swish"`, `language_model_only: false`) are not read by the HF-code. Their templates differ (section 8.5).

### config.json
Text settings are nested in `text_config` (`model_type: qwen3_5_text`); the outer `model_type` is `qwen3_5`, architecture `Qwen3_5ForConditionalGeneration`.
Keys used: `hidden_size, intermediate_size, num_hidden_layers, num_attention_heads, num_key_value_heads, head_dim (256), rms_norm_eps, layer_types[], linear_conv_kernel_dim, linear_key_head_dim, linear_value_head_dim, linear_num_key_heads, linear_num_value_heads, vocab_size, tie_word_embeddings, max_position_embeddings`,
`rope_parameters {rope_type: "default", rope_theta: 10000000, partial_rotary_factor: 0.25, mrope_section: [11,11,10], mrope_interleaved: true}`.
If `layer_types` is missing: layer i is `linear_attention` when (i+1) mod `full_attention_interval` (4) is not 0, else `full_attention`.
Traps: `text_config.eos_token_id` is 248044 (`<|endoftext|>`), not the end of a chat turn; 9B and 27B carry `tie_word_embeddings: false` only at the outer level;
only 27B has a `generation_config.json`; ignore `mamba_ssm_dtype`, `mlp_only_layers`, `attn_output_gate`.

## 2. The network [V, HF-code]

Notation: T tokens, D = 128 (linear head), d = 256 (attention head), `*` elementwise. All linear maps have no bias.

```
x = Embedding[token]                       # no scaling
for each layer i:
    x = x + Mixer_i(RMSNorm(x; input_layernorm))
    x = x + MLP(RMSNorm(x; post_attention_layernorm))
x = RMSNorm(x; norm)
logits = x @ lm_head^T                     # tied: the embedding matrix
```

`Mixer_i`: layers 0,1,2 linear, 3 attention, 4,5,6 linear, 7 attention, and so on; the last layer is always attention. 3/4 of the layers are recurrent.

**RMSNorm** (layer norms, q_norm, k_norm, final norm): `y = x * rsqrt(mean(x^2) + 1e-6) * (1 + w)`. In safetensors the weight is stored **minus one**; in GGUF the 1 is already added.

**MLP**: `down(silu(gate(x)) * up(x))`.

### 2.1 Attention layer with its gate

```
[qf] = q_proj(x)  reshaped to [T, heads, 2d];  q = qf[..., 0:d],  gate = qf[..., d:2d]     # split inside each head
k = k_proj(x) -> [T, kvheads, d];   v = v_proj(x) -> [T, kvheads, d]
q = RMSNorm(q; q_norm);  k = RMSNorm(k; k_norm)        # over the head width d, before the rotation
q, k = Rotate(q), Rotate(k)                             # section 3
a = softmax(q k^T / sqrt(d) + causal mask) v            # each KV head serves heads/kvheads consecutive heads
a = a * sigmoid(gate)                                   # gate is per head and element, taken from the raw projection
out = o_proj(a flattened)
```
`heads * d` is not H (4B: 16 * 256 = 4096 against 2560).

### 2.2 Gated DeltaNet layer (the linear, recurrent one)

Key width Kd = Hk*D (2048), value width Vd = Hv*D. Convolution channels C = 2*Kd + Vd (6144, 8192 for Hv=32, 10240 for 27B).

```
u = in_proj_qkv(x)                        # [T, C], order: all q, all k, all v
z = in_proj_z(x)                          # [T, Vd]   output gate
b = in_proj_b(x);  a = in_proj_a(x)       # [T, Hv] each

# causal depthwise convolution, kernel 4, no bias; w[c,0] multiplies the oldest input, w[c,3] the current one
c[t,ch] = silu( sum_{j=0..3} w[ch,j] * u[t-3+j, ch] )          # inputs before the text are 0
q,k = c split -> [T, Hk, D];  v -> [T, Hv, D]

q = q * rsqrt(sum(q^2) + 1e-6) / sqrt(D)                       # norm over the head, then the scale
k = k * rsqrt(sum(k^2) + 1e-6)
beta = sigmoid(b)                                              # [T, Hv]
g    = -exp(A_log) * softplus(a + dt_bias)                     # [T, Hv], always <= 0; compute in float32

# per value head h, with key head kh = h / (Hv/Hk)   (integer division; safetensors order)
# state S_h is [D, D] (key row, value column), starts at 0, float32
for t:
    S = S * exp(g[t])
    r = S^T k[t]                          # what the state already predicts, [D]
    S = S + k[t] (beta[t] * (v[t] - r))^T
    o[t] = S^T q[t]                       # read after the write

y = o * rsqrt(mean(o^2 over D) + 1e-6) * n_w * silu(z)         # n_w = linear_attn.norm.weight[D], NOT minus one, shared by all heads
out = out_proj(y flattened [T, Vd])
```
No rotary position enters this layer: positions only matter in the attention layers.
The epsilon is inside the root (not `max(norm, eps)`); llama.cpp was corrected to this form on 2026-09-06 (PR 28068), so older builds differ slightly.
The head map matters only when Hk != Hv: 4B, 9B (2 value heads per key head), 27B (3). 0.8B and 2B have 16/16.

**Chunked form** for long prompts (HF-code uses chunks of 64; same result). Per value head, rows = the chunk's tokens, K, V, Q = k, v, scaled q:
```
c_i = cumulative sum of g inside the chunk;  P[i,j] = exp(c_i - c_j) for j <= i, else 0
U = unit lower triangular: U[i,j] = beta_i (k_i . k_j) P[i,j] for j < i,  U[i,i] = 1
W = U^-1 ( diag(beta) V - diag(beta * exp(c)) K S_in )
O = diag(exp(c)) Q S_in + ((Q K^T) * P) W
S_out = exp(c_last) S_in + (diag(exp(c_last - c)) K)^T W
```
I checked in NumPy that this equals the token loop (difference below 1e-15) and that the GGUF head order of section 5 gives the same result.

Cost [I]: one token touches each D*D state about three times per value head; heads are independent, tokens are sequential. llama.cpp runs the token loop on all backends as one operator with the heads in parallel.

## 3. Rotary positions, text use [V]

Applied only in attention layers, to the first 64 of 256 elements of each head (`256 * 0.25`); elements 64..255 pass unchanged.
```
f_i = 1e7^(-2i/64), i = 0..31          # exponent uses 64, not 256
rotated[i]    = h[i] cos(p f_i) - h[i+32] sin(p f_i)
rotated[i+32] = h[i+32] cos(p f_i) + h[i] sin(p f_i)      # halves layout ("NeoX"), not adjacent pairs
```
The model has three position axes (time, height, width). Frequency i takes height if i mod 3 = 1, width if i mod 3 = 2, else time (sections 11, 11, 10). **For text all three positions are the same number: 0, 1, 2, ... so this is ordinary rotary encoding and the sections can be ignored.** HF-code builds exactly these positions when no image is given.
llama.cpp calls the kind `IMROPE` and requires `rope.dimension_sections` in the file; for text it repeats the one position.
Beyond 262144 tokens the card proposes YaRN (`factor` 4.0, `original_max_position_embeddings` 262144) only when needed; leave out.

## 4. Tensor names in safetensors [V]

All BF16 except `A_log` and `linear_attn.norm.weight` (F32). Shapes are [rows = outputs, columns = inputs]. 4B as the example.

| Name (prefix `model.language_model.`) | Shape in 4B |
|---|---|
| `embed_tokens.weight` | [248320, 2560] |
| `norm.weight` | [2560] |
| `layers.N.input_layernorm.weight`, `layers.N.post_attention_layernorm.weight` | [2560] |
| `layers.N.mlp.{gate_proj,up_proj}.weight` / `mlp.down_proj.weight` | [9216, 2560] / [2560, 9216] |
| attention layers: `self_attn.q_proj.weight` | [8192, 2560] = heads * 2d |
| `self_attn.{k_proj,v_proj}.weight` | [1024, 2560] |
| `self_attn.o_proj.weight` | [2560, 4096] |
| `self_attn.{q_norm,k_norm}.weight` | [256] |
| linear layers: `linear_attn.in_proj_qkv.weight` | [8192, 2560] |
| `linear_attn.in_proj_z.weight` | [4096, 2560] |
| `linear_attn.{in_proj_a,in_proj_b}.weight` | [32, 2560] |
| `linear_attn.conv1d.weight` | [8192, 1, 4] |
| `linear_attn.{A_log,dt_bias}` (no `.weight`) | [32] |
| `linear_attn.norm.weight` | [128] |
| `linear_attn.out_proj.weight` | [2560, 4096] |

`lm_head.weight` (no prefix) exists only in 9B and 27B. File names are `model.safetensors-0000i-of-0000n.safetensors` with `model.safetensors.index.json`.
HF-code `Qwen3_5ForCausalLM` itself uses `model.` without `language_model.`; a checkpoint saved from it will lack that part [I].

**Skip for text:** `model.visual.*` (vision) and `mtp.*` (extra prediction head). HF-code ignores `mtp.*` by itself.

The extra head, only if speculative decoding is ever wanted: `mtp.fc [H, 2H]`, `mtp.pre_fc_norm_embedding`, `mtp.pre_fc_norm_hidden`, `mtp.norm`, and one full attention layer `mtp.layers.0.*`.
It computes `fc(concat(RMSNorm(embed(next token)), RMSNorm(h)))`, h being the trunk output **after** the final norm, then the layer, `mtp.norm`, and the shared output matrix; it has its own key/value cache.

## 5. GGUF [V, file headers and converter]

`general.architecture = "qwen35"`, GGUF version 3. Values for 4B:

| Key | Type | Value |
|---|---|---|
| `qwen35.block_count` | u32 | 32, **or 33 when the extra head is included** |
| `qwen35.nextn_predict_layers` | u32 | absent, or 1. **Layers to run = block_count - this** |
| `qwen35.context_length`, `.embedding_length`, `.feed_forward_length` | u32 | 262144, 2560, 9216 |
| `qwen35.attention.head_count`, `.head_count_kv`, `.key_length`, `.value_length` | u32 | 16, 4, 256, 256 |
| `qwen35.attention.layer_norm_rms_epsilon` | f32 | 1e-6 |
| `qwen35.rope.freq_base`, `.rope.dimension_count`, `.rope.dimension_sections` | f32, u32, i32[4] | 1e7, 64, [11,11,10,0] |
| `qwen35.ssm.conv_kernel` | u32 | 4 |
| `qwen35.ssm.state_size` | u32 | 128 = D |
| `qwen35.ssm.group_count` | u32 | 16 = Hk |
| `qwen35.ssm.time_step_rank` | u32 | 32 = Hv |
| `qwen35.ssm.inner_size` | u32 | 4096 = Hv * D |
| `qwen35.full_attention_interval` | u32 | 4 |
| `qwen35.attention.recurrent_layers` | bool[block_count] | new files only; true = linear. Without it use the interval; the extra layer is never recurrent |
| `tokenizer.ggml.model`, `.pre` | str | `gpt2`, `qwen35` |
| `tokenizer.ggml.eos_token_id` | u32 | 248046 |
| `tokenizer.ggml.padding_token_id` | u32 | 248044 (unsloth: 248055) |
| `tokenizer.ggml.add_bos_token` | bool | false; absent in unsloth's files |
| `tokenizer.ggml.normalizer.nfc` | bool | true; new files only |
| `tokenizer.chat_template` | str | Jinja, may be an edited version |

Tensors (GGUF order of dimensions: inputs first):

| GGUF | From | Change |
|---|---|---|
| `token_embd.weight`, `output_norm.weight`, `output.weight` | embedding, norm, lm_head | norm + 1; `output` absent when tied |
| `blk.N.attn_norm.weight`, `blk.N.post_attention_norm.weight` | the two layer norms | + 1 |
| `blk.N.ffn_{gate,up,down}.weight` | mlp | |
| `blk.N.attn_{q,k,v,output}.weight`, `attn_{q,k}_norm.weight` | self_attn | norms + 1; `attn_q` holds query and gate |
| `blk.N.attn_qkv.weight`, `blk.N.attn_gate.weight` | in_proj_qkv, in_proj_z | value rows reordered |
| `blk.N.ssm_beta.weight`, `blk.N.ssm_alpha.weight` | in_proj_b, in_proj_a | rows reordered |
| `blk.N.ssm_conv1d.weight` [4, C] | conv1d | squeezed, value channels reordered |
| `blk.N.ssm_a` (no `.weight`) | A_log | **-exp(A_log)**, reordered; so `g = ssm_a * softplus(alpha + ssm_dt)` |
| `blk.N.ssm_dt.bias` | dt_bias | reordered |
| `blk.N.ssm_norm.weight` | linear_attn.norm | unchanged, no + 1 |
| `blk.N.ssm_out.weight` | out_proj | columns reordered |
| `blk.N.nextn.{eh_proj,enorm,hnorm,shared_head_norm}.weight` and a full layer, N = last | mtp | skip |

**Three facts that break a naive reader:**
1. **Value heads are reordered from grouped to tiled.** safetensors: value head h belongs to key head `h / (Hv/Hk)`. GGUF: value head h belongs to key head `h mod Hk`. New head `i*Hk + j` = old head `j*(Hv/Hk) + i`. I compared `ssm_a` and `ssm_dt` of layer 0 in the 4B files of ggml-org, unsloth and bartowski with the original values: all three are tiled. Only 4B, 9B, 27B are affected.
2. **New files merge tensors.** `blk.N.attn_qkv_gate.weight` = rows [qkv | gate] and `blk.N.ssm_beta_alpha.weight` = rows [beta | alpha] replace the four separate ones. ggml-org's 0.8B (2026-11-26) has the merged form; the 4B files of ggml-org (2026-11-12), unsloth and bartowski have the separate form. Read both. (`ssm_ba` is another, older model's tensor.)
3. **block_count may count the extra head** (bartowski 4B: 33; ggml-org 0.8B: 25).

Quantized types seen: `ssm_conv1d`, `ssm_a`, `ssm_dt`, norms always F32; `ssm_alpha`/`ssm_beta` Q8_0 or F32; the others Q4_K, Q5_K, Q6_K, Q8_0 mixed within one file, per layer.
Vision is in a separate `mmproj-*.gguf`, never needed for text.

## 6. State, cutting back, and llama.cpp

### 6.1 What one text needs [V]
- each attention layer: keys and values of every token, 2 * kvheads * 256 numbers per token (rotated keys);
- each linear layer: the last 3 inputs of the convolution (`u`, before the convolution and SiLU), [C, 3], and the state S, [Hv, 128, 128] in float32. Fixed size, whatever the length. 4B: 2 MiB + 96 KiB per layer, 24 layers.
- the number of tokens read.
Fresh text: all zero. Copying a text (branching) = copying S and the convolution inputs, sharing the keys and values.

### 6.2 Can it be cut back? [V]
- The attention layers can, by forgetting keys and values.
- **The linear layers cannot.** S has been decayed and overwritten; the old state is not recoverable from it. Nor can tokens be removed from the middle, or positions shifted. Only a saved copy or reading again from a saved copy (or from the start) gives an earlier position. The whole model therefore can be cut only to positions where S was saved.

### 6.3 How transformers deals with it [V]
`crop` raises an error unless `activate_past_recording(n)` was called before; then it keeps the last n states (one full state per token) and the convolution inputs.

### 6.4 How llama.cpp deals with it [V]
- `llama_memory_hybrid::seq_rm` asks the recurrent part first; if that refuses, nothing is changed and it returns false. Removing everything always works. `common_context_can_seq_rm` tests this by running 2 tokens.
- **Short rollback for speculative decoding** (`n_rs_seq` > 0, off by default). Since 2026-11-23 (PR 31669) it does not save states: it keeps one committed S plus, for the last batch of 2..n+1 tokens, the inputs k, v, g, beta and the convolution inputs. A cut only lowers the number of pending tokens; the next batch first replays the kept ones into S. Reported for the 27B with n = 7: 176.8 MiB instead of 1197 MiB. One rollback per batch, only inside the last batch.
- **Checkpoints for prompts** (server): a copy of only the recurrent part in main memory. Defaults: at most 32 per slot (`--ctx-checkpoints`), 8192 tokens minimum spacing (`--checkpoint-min-step`). Taken at the start of the last user message, at the start of other user messages that are far enough apart, and 4 + ubatch (512) and 4 tokens before the end of the prompt (PR 20288). On a new request: longest common prefix, then the newest checkpoint not after it, then the rest is read again; without one the whole prompt is read again. Checkpoints after the common prefix are erased. Prefix reuse by shifting does not work for this model.
- If the new prompt simply continues the current state, nothing is restored (PR 24110).
- If the new prompt equals the cached one, one token must still be read to get logits, and that needs a checkpoint at or before n-1.

### 6.5 What that means for a chat [I, from the template in section 8]
The next turn's prompt is **never** a continuation of the state after an answer: the template drops `<think>...</think>` from answers before the last user message, **also with thinking off**, where the prompt itself contained the empty think block. The two texts part right after `<|im_start|>assistant\n`.
So save the state just there: 2 tokens before the end of a thinking prompt (`<think>`, `\n`), 4 before the end of a non-thinking one (`<think>`, `\n\n`, `</think>`, `\n\n`). Then only the last answer and the new message are read again. Cost of one copy: 19 MiB (0.8B, 2B) or 50 MiB (4B, 9B).
Inside a tool loop the thinking is kept, so the state after the call can be continued, if the text rendered from the history is identical to what the model wrote. It may not be: the template trims the reasoning and the content and writes arguments in its own form. Continue from the written tokens and append only the tool answer, or fall back to the checkpoint.

## 7. Tokenizer [V]

Byte-level BPE in the GPT-2 form. `tokenizer.json` is byte-identical in all five sizes. 248044 normal entries (ids 0..248043), 247587 merges, no prefix space, no BOS, no EOS added.
Order: find the added tokens in the raw text; normalize the rest to **NFC**; split with the expression; bytes to GPT-2 characters; merge.

```
(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?[\p{L}\p{M}]+|\p{N}| ?[^\s\p{L}\p{M}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+
```
Different from Qwen2/Qwen3: combining marks `\p{M}` belong to words and are excluded from punctuation. Each digit is one token. The vocabulary is a new one (not Qwen3's 151k).

| Id | Token | Special | Id | Token | Special |
|---|---|---|---|---|---|
| 248044 | `<\|endoftext\|>` (pad, second end) | yes | 248058 / 248059 | `<tool_call>` / `</tool_call>` | no |
| 248045 | `<\|im_start\|>` | yes | 248060..248063 | `<\|fim_prefix\|>`, `fim_middle`, `fim_suffix`, `fim_pad` | no |
| 248046 | `<\|im_end\|>` (end of a turn) | yes | 248064 / 248065 | `<\|repo_name\|>` / `<\|file_sep\|>` | no |
| 248047..248052 | object_ref, box, quad start/end | yes | 248066 / 248067 | `<tool_response>` / `</tool_response>` | no |
| 248053..248057 | vision_start, vision_end, vision_pad, image_pad, video_pad | yes | 248068 / 248069 | `<think>` / `</think>` | no |
| | | | 248070..248076 | audio and tts marks, only in `tokenizer_config.json` and GGUF | yes |

248077..248319 are padding of the matrix (GGUF: `[PAD248077]`..., type 5): never sample them. "Special: no" means they stay in decoded text, but they are still one token each. `<function=`, `<parameter=` are ordinary text.
GGUF token types: 1 normal, 3 control (special yes), 4 user-defined (special no), 5 unused.
Stop on 248046 and 248044.

Test vectors (computed with tokenizers 0.22.1 and the published tokenizer.json):
```
"Hello world"                              9419 1814
"I'LL don't 12345 "                        40 6 3950 1459 914 220 16 17 18 19 20 220
"  a\n\n b\t"                              220 264 271 292 197
"ภาษาไทย đường"                            229936 170038
"e" + U+0301                               933            (same as U+00E9: NFC)
"<think>\n</think>"                        248068 198 248069
"def f(x):\n    return x+1\r\n"            727 281 2007 1590 198 262 460 830 10 16 317
"My favourite condiment is"                4888 18133 9464 3691 369
```

Model test vectors from HF-code's own slow tests, Qwen3.5-0.8B, greedy:
- input ids `1 306 4658 278 6593 310 2834 338` -> argmax per position `198 74 9230 198 1 264 1 198`
- `"My favourite condiment is"`, 20 new tokens -> `"My favourite condiment is a little bit of what?\nA. Salt\nB. Sugar\nC. Vinegar\n"`
(Not run here: no weights were loaded.)

## 8. Chat template

### 8.1 Form
ChatML. A text part is `<|im_start|>ROLE\nCONTENT<|im_end|>\n`, content trimmed. No default system message. A system message only first. At least one real user message is required (else the template raises an error). Base models carry a template too, in `tokenizer_config.json`.

### 8.2 Reasoning switch [V]
Parameter `enable_thinking`. It changes only the generation prompt:

| | on | off |
|---|---|---|
| appended after `<\|im_start\|>assistant\n` | `<think>\n` | `<think>\n\n</think>\n\n` |
| default of 4B, 9B, 27B | **this one** | |
| default of 0.8B, 2B | | **this one** |

That default is the **only** difference between the two templates. Set the parameter explicitly and both behave alike. The output with thinking on therefore starts inside the reasoning: everything before `</think>` is reasoning, the answer follows `\n\n`. The card: `/think` and `/nothink` of Qwen3 are not officially supported.
The cards of 0.8B and 2B warn that these models tend to fall into endless thinking: limit the thinking length.

Exact prompts for one message "Hello" (ids verified):
```
on:  <|im_start|>user\nHello<|im_end|>\n<|im_start|>assistant\n<think>\n
     248045 846 198 9419 248046 198 248045 74455 198 248068 198
off: ...assistant\n<think>\n\n</think>\n\n
     248045 846 198 9419 248046 198 248045 74455 198 248068 271 248069 271
```

### 8.3 History [V]
Let Q = the last user message that is not a wrapped tool answer. Assistant messages after Q are written as `<|im_start|>assistant\n<think>\nREASONING\n</think>\n\nCONTENT` (also with empty reasoning); before Q as `<|im_start|>assistant\nCONTENT`. Reasoning comes from `reasoning_content`, or is cut out of the content at `</think>`.

### 8.4 Tool calls [V]
Definitions go into the system part, **before** the caller's system text: one line of JSON per tool (`{"type": "function", "function": {...}}`), in Python's `json.dumps` form (`", "` and `": "` separators, non-ASCII kept, key order kept). The full text, followed by `\n\n` + system text if there is one, then `<|im_end|>\n`:

(Left out here: the prompt with a tool. It is in the files of the model.)
A call and its answers (rendered with the published template):
(Left out here: the prompt with two calls and their results. It is in the files of the model.)
- **Not JSON inside the call**, unlike Qwen3. The card names the parser `qwen3_coder` for vLLM and SGLang.
- If there is content before the first call, `\n\n` separates them; further calls are separated by `\n`.
- Argument values are written raw; objects and lists as JSON; other values by Python's `str`, so a true boolean becomes `True` in Qwen3.5's template (3.6 writes `true`).
- Answers of several calls are in order, in one user part, without names or ids.
- Reading a call [I]: value = text between `<parameter=NAME>\n` and `\n</parameter>`; there is no escaping and no type, so convert by the tool's schema (string: as is; integer, number, boolean, object, array: parse as JSON, accept `True`/`False`). A string value may itself contain line breaks.
- `<tool_call>` is one token (248058): a cheap trigger for a grammar. Whether constrained decoding lowers quality: [U].

### 8.5 The template of 4B, 9B, 27B
For 0.8B and 2B the last condition is reversed: only `enable_thinking=true` gives `<think>\n`, else the empty block comes. (Copies: `qwen35-src/Qwen3.5-4B/chat_template.jinja`, `qwen35-src/Qwen3.5-0.8B/chat_template.jinja`.)
Rendering needs `trim_blocks` and `lstrip_blocks`. Used Jinja features: macro, namespace, reversed slice, `loop.previtem/nextitem`, filters `trim`, `tojson`, `items`, `safe`, `string`, `length`, methods `split`, `strip`, `startswith`. Writing it in code is simpler than an interpreter [I].
Qwen3.6-27B adds `preserve_thinking` (keep all reasoning) and writes non-string values as JSON.

(Left out here: the template. It is in the files of the model.)

## 9. Sampling [V, model cards]

`min_p` 0 and `repetition_penalty` 1.0 everywhere.

| Models | Mode | temperature | top_p | top_k | presence_penalty |
|---|---|---|---|---|---|
| 4B, 9B, 27B | thinking, general | 1.0 | 0.95 | 20 | 1.5 |
| 4B, 9B, 27B | thinking, precise coding | 0.6 | 0.95 | 20 | 0 |
| 4B, 9B, 27B | no thinking, general | 0.7 | 0.8 | 20 | 1.5 |
| 4B, 9B, 27B | no thinking, reasoning | 1.0 | 0.95 (tip) or 1.0 (Best Practices) | 20 or 40 | 1.5 or 2.0 |
| 0.8B, 2B | no thinking, text | 1.0 | 1.0 | 20 | 2.0 |
| 0.8B, 2B | thinking, text | 1.0 | 0.95 | 20 | 1.5 |
| 0.8B, 2B | thinking, precise coding | 0.6 | 0.95 | 20 | 0 |

The card contradicts itself in the fourth row. `generation_config.json` of 27B: temperature 0.6, top_p 0.95, top_k 20, ends 248046 and 248044.
The presence penalty is essential to these settings: the sampler must support it. The card warns that high values can mix languages. Output length advised: 32,768 tokens; the card of the larger models advises a context of at least 128K for thinking, which costs 4 GiB of 16-bit cache in 4B and 9B.

## 10. Checklist for the engine [I]

1. New kinds: architecture `qwen35` (GGUF), `qwen3_5` / `qwen3_5_text` (config.json).
2. New layer operators: depthwise causal convolution with carry-over; the delta rule with carried state; gated norm; sigmoid gate on attention; partial rotation (64 of 256).
3. Load-time: + 1 on norms from safetensors but not on `linear_attn.norm`; head map by division (safetensors) or modulo (GGUF), or reorder one into the other; merged and separate GGUF tensors; skip vision and the extra head; subtract `nextn_predict_layers`.
4. Keep S in float32 and compute g in float32. The reference code always does.
5. The session interface needs save/restore of the recurrent state and must say that it cannot cut back freely.
6. Batch tests: reading a prompt in any split must give the same logits. HF-code has the same test (`test_linear_attention_multi_token_cached_forward_matches_single_token`, tolerance 1e-4).

## 11. Unknown
- Speed of the delta layer on an RTX 2060 with Vulkan, and the quality loss of each quantized type for the linear layers: not measured.
- No logits of a real run were produced here; the vectors of section 7 come from HF-code's tests.
- Whether third-party fine-tunes in GGUF all use the tiled head order: only three publishers' 4B files were checked; 9B and 27B follow from the converter.
- Which of the card's two settings for "no thinking, reasoning" is meant.
