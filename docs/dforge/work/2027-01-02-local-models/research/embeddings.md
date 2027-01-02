# Text embeddings with local models

Read 2027-01-01. Every fact has its source; "inference" marks my own conclusion, "Unknown" what I could not confirm.
No weights were downloaded and nothing was run: no check value below has been reproduced here.
Copies of the small files: `embeddings-files/<owner>_<model>/`, of the reference code: `embeddings-src/` (both beside this file).

## 1. Result

| Order | Models | Why | New in the engine |
|---|---|---|---|
| 1a | `BAAI/bge-m3`, `Snowflake/snowflake-arctic-embed-l-v2.0`, `intfloat/multilingual-e5-{small,base,large}`, `-large-instruct`, `deepvk/USER-bge-m3` | bge-m3 has the best Russian retrieval of all that were compared (section 3); e5-small is the cheap one; MIT or Apache-2.0 | no new network: names without prefix, no head, mean or first-token pooling |
| 1b | `microsoft/harrier-oss-v1-0.6b`, `Qwen/Qwen3-Embedding-0.6B` | Harrier is the best balanced over the three languages; same Qwen3 network; MIT, Apache-2.0 | names without `model.`, no output matrix, last-token pooling, a pass without a cache |
| 2 | `google/embeddinggemma-300m`, `microsoft/harrier-oss-v1-270m` | best across languages for its size; needs Gemma 3, which is in the same epic | two-sided windows, two dense layers, the Gemma tokenizer |
| 3 | `Alibaba-NLP/gte-multilingual-base`, `Snowflake/snowflake-arctic-embed-m-v2.0` | 305M, 8192 tokens, Matryoshka | a new encoder: rotary, gated feed-forward, joined QKV |
| later | `google/embeddinggemma-2` | newest, Apache-2.0, not gated | per-layer inputs, two head sizes, a value norm, one file with picture and sound towers |
| no | `jinaai/jina-embeddings-v5-text-*` | CC-BY-NC-4.0 | - |

The order is a recommendation (inference), from the scores of section 3 and the engine as it is.

## 2. Sources

- M = `https://huggingface.co/<id>` at the revision in section 4: `config.json`, `modules.json`, `1_Pooling/config.json`, card, file header by range.
- T = `huggingface/transformers` main `bca8e2bce57fcb10b418a54c37b8585d35449c16` (2026-12-31): `src/transformers/models/{gemma3,gte,embedding_gemma2}/`, `masking_utils.py`.
- L = `ggml-org/llama.cpp` master `1eaa3059aaa0c7d61c950bf6a35657cec2582816` (2027-01-01): `conversion/{base,bert,gemma}.py`, `src/models/{bert,gemma-embedding}.cpp`, `src/llama-graph.cpp`, `include/llama.h`.
- S = `huggingface/sentence-transformers` main `a664e91a001764b7ec2e9cc5fe90d0f3d7a4c0ea` (2026-12-29): `sentence_transformers/sentence_transformer/modules/pooling.py`, `.../base/modules/dense.py`, `.../sentence_transformer/model.py`.
- B = `embeddings-benchmark/results` main `dbce14638f13459a3abc989a94343ad6f41d2c56`: `results/<owner>__<model>/<revision>/<task>.json`.
- Papers: e5 arXiv 2402.05672, bge-m3 2402.03216, gte 2407.19669, EmbeddingGemma 2: 2610.37364.

## 3. Quality in the three languages

nDCG@10 x 100 from B. "-" = no such result for the revision read. The revisions measured there are often older than today's; of the models here
only bge-m3 and both Harriers were measured at the revision of section 4, EmbeddingGemma 1 is from revision `64614b0b8b64f0c6c1e52b07e4e9a4e8fe4d2da2` (today's revision has a folder there, but none of these tasks).

| Model | MIRACL-HN ru | MIRACL-HN en | RuBQ | RiaNews-HN v2 ru | Belebele ru / vi / en | Belebele ru to en / vi to en | XQuAD ru / vi | NQ-VN | MSMARCO-VN |
|---|---|---|---|---|---|---|---|---|---|
| e5-small | 60.0 | 49.3 | 68.5 | 70.1 | 92.2 / 90.9 / 94.8 | 86.6 / 82.2 | 95.7 / 95.3 | 38.5 | 33.1 |
| e5-base | 62.7 | 52.2 | 69.6 | 69.9 | 93.9 / 93.5 / 95.8 | 89.0 / 88.6 | 95.8 / 96.0 | 45.1 | 36.2 |
| e5-large | - | - | - | - | 95.3 / 95.5 / 96.5 | 93.9 / 92.9 | - | 52.3 | 39.1 |
| e5-large-instruct | 55.5 | 41.2 | 69.2 | 21.9 (1) | 94.4 / 94.2 / 95.9 | 94.1 / 94.1 | 96.8 / 96.8 | 56.9 | 37.9 |
| bge-m3 | **70.3** | 57.7 | 71.2 | **84.1** | 94.7 / 93.2 / 95.6 | 91.7 / 90.5 | 96.0 / - | 55.0 | 36.2 |
| arctic-embed-l-v2.0 | 67.5 | 54.3 | 71.5 | 82.4 | 93.7 / 93.3 / 94.5 | 91.1 / 89.3 | 95.5 / 95.3 | - | - |
| Qwen3-Embedding-0.6B | 61.0 | 51.8 | 66.9 | 73.4 | 93.0 / 93.0 / 95.9 | 92.6 / 92.5 | 93.6 / 93.9 | - | - |
| harrier-0.6b | 66.0 | 56.5 | **73.5** | 84.0 | 92.3 / 93.5 / 96.3 | 94.0 / 94.1 | 97.0 / 96.5 | - | - |
| harrier-270m | 60.9 | 52.4 | 70.5 | 81.6 | 89.5 / 90.4 / 94.2 | 88.5 / 89.1 | 94.4 / 94.5 | - | - |
| EmbeddingGemma 1 | 66.5 | **59.2** | 69.7 | 80.3 | 95.1 / 93.9 / 96.4 | **95.4 / 94.7** | - | - | - |
| EmbeddingGemma 2 | 68.9 | 55.9 | - | - | 93.4 / 94.3 / 94.6 | 92.8 / 92.8 | - | - | - |
| F2LLM-v2-0.6B | 58.2 | 52.0 | 67.6 | 78.2 | 92.8 / 92.4 / 95.2 | 93.5 / 92.4 | - | 51.4 | **40.3** |

(1) Its older RiaNews result is 82.4, so this looks like a wrong instruction in that run (inference).
gte-multilingual-base: NQ-VN 50.7, MSMARCO-VN 35.2; WebFAQ ru 57.7, vi 76.3 (e5-large 67.4, 85.3; F2LLM-0.6B 75.3, 88.7).
These are public test sets; training on them cannot be excluded.

## 4. The models

Size = the weights file as published. "Dims" = lengths the publisher says the vectors may be cut to.

| Model, revision | Licence | Network | Width, layers, heads | Parameters, size | Pooling | Dims | Most tokens |
|---|---|---|---|---|---|---|---|
| multilingual-e5-small `614241f622f53c4eeff9890bdc4f31cfecc418b3` | MIT | **`bert`** | 384, 12, 12; FF 1536 | 118M, F32 471 MB | mean | 384 only | 512 |
| multilingual-e5-base `d128750597153bb5987e10b1c3493a34e5a4502a` | MIT | `xlm-roberta` | 768, 12, 12; FF 3072 | 278M, F32 1.11 GB | mean | 768 only | 512 |
| multilingual-e5-large `3d7cfbdacd47fdda877c5cd8a79fbcc4f2a574f3` | MIT | `xlm-roberta` | 1024, 24, 16; FF 4096 | 560M, F32 2.24 GB | mean | 1024 only | 512 |
| multilingual-e5-large-instruct `274baa43b0e13e37fafa6428dbc7938e62e5c439` | MIT | same | same | F16 1.12 GB | mean | 1024 only | 512 |
| bge-m3 `5617a9f61b028005a4858fdac845db406aefb181` | MIT | `xlm-roberta` | 1024, 24, 16; FF 4096 | `pytorch_model.bin` F32 2.27 GB | first token | 1024 only | 8192 |
| USER-bge-m3 `0cc6cfe48e260fb0474c753087a69369e88709ae` | Apache-2.0 | same, vocabulary 46166, **Russian and English only** | same | 359M, F32 1.44 GB | first token | 1024 only | 8192 |
| arctic-embed-l-v2.0 `ac6544c8a46e00af67e330e85a9028c66b8cfd9a` | Apache-2.0 | same as bge-m3 | same | F32 2.27 GB | first token | 1024, 256 | 8192 |
| Qwen3-Embedding-0.6B `97b0c614be4d77ee51c0cef4e5f07c00f9eb65b3` | Apache-2.0 | `qwen3` | 1024, 28, 16 (8 KV, head 128); FF 3072 | BF16 1.19 GB | last token | 32 to 1024 | 32768 |
| harrier-oss-v1-0.6b `f9b9dc8d367d443f2479d27aa5d8d2850c0774ee` | MIT | `qwen3` | same | BF16 1.19 GB | last token | 1024 only | 32768 |
| harrier-oss-v1-270m `31de22b673913c7d658c0f03f792d77c2dcf8ebd` | MIT | `gemma3_text`, causal | 640, 18, 4 (1 KV, head 256); FF 2048 | BF16 536 MB | last token | 640 only | 32768 |
| embeddinggemma-300m `57c266a740f537b4dc058e1b0cda161fd15afa75` | Gemma terms, gated | `gemma3_text`, two-sided | 768, 24, 3 (1 KV, head 256); FF 1152 | 303M, F32 1.21 GB | mean, 2 dense | 768, 512, 256, 128 | 2048 |
| embeddinggemma-2 `f9972ac22e696a105c482202646979e33e4b5a1e` | Apache-2.0 | `embedding_gemma2` | 512, 24, 4; FF 2048 | text 270M of 740M, BF16 1.49 GB | mean | 768, 512, 256, 128 | 8192 |
| gte-multilingual-base `6dde5e2ebcac02a5459a3cf310346901fa1dc8ff` | Apache-2.0 | `gte` (older files `new`) | 768, 12, 12; FF 3072 | 305M, F16 611 MB | first token | 128 to 768 | 8192 |
| arctic-embed-m-v2.0 `95c2741480856aa9666782eb4afe11959938017f` | Apache-2.0 | `gte` | same | F32 | first token | 768, 256 | 8192 |

- Every one of them ends with L2 normalization; the card compares by cosine or dot product.
- Qwen3-Embedding also has 4B (2560 dims, 36 layers) and 8B (4096 dims). Same reading rules.
- "Only" means: no shortened length is claimed by the publisher. Cutting would work and lose an unknown amount.
- Also read, not recommended now: `ibm-granite/granite-embedding-278m-multilingual` (Apache-2.0, e5-base network, first token, 512; Vietnamese unconfirmed), `codefuse-ai/F2LLM-v2-0.6B` (Apache-2.0, Qwen3 network, last token; its end token is Unknown), `deepvk/USER2-base` (ModernBERT, Russian).

### 4.1 Texts before the text (exact; `\n` is a line feed, trailing spaces matter)

| Model | Query | Document | Where it is written |
|---|---|---|---|
| e5 small, base, large | `query: ` | `passage: ` | **card only, in no file**. `query: ` on both sides for symmetric tasks. Also for texts that are not English |
| e5-large-instruct | `Instruct: {task}\nQuery: ` | none | card only |
| bge-m3, USER-bge-m3, gte-multilingual-base | none | none | card |
| arctic-embed l and m v2.0 | `query: ` | none | `config_sentence_transformers.json` |
| Qwen3-Embedding | `Instruct: Given a web search query, retrieve relevant passages that answer the query\nQuery:` (**no space at the end**) | empty | config; own task: `Instruct: {task}\nQuery:{query}`, task in English; the card says 1 to 5 % better with one |
| Harrier | `Instruct: Given a web search query, retrieve relevant passages that answer the query\nQuery: ` (**space**) | none | config, as `web_search_query`; also `sts_query` = `Instruct: Retrieve semantically similar text\nQuery: `, `bitext_query` = `Instruct: Retrieve parallel sentences\nQuery: `. **No prompt is called `query`** |
| EmbeddingGemma 1 and 2 | `task: search result \| query: ` | `title: none \| text: ` or `title: {title} \| text: ` | config, `query` and `document` |

(The backslash before `|` is only for this table.) EmbeddingGemma's other tasks, all `task: {name} | query: `: `question answering`, `fact checking`,
`classification`, `clustering`, `sentence similarity`, `code retrieval`, `summarization` (version 2's config maps `Summarization` to `sentence similarity`).

The prompt is put in front of the text as a string and both are tokenized together [S]. With `include_prompt: false` the prompt's tokens are left out of the mean; all models here have true or no key (default true).

### 4.2 Tokens around the text

| Models | Before | After | Tokenizer |
|---|---|---|---|
| e5, bge-m3, arctic, gte | `<s>` 0 | `</s>` 2 | Unigram with precompiled map, pad 1 (e5-small: config says pad 0) |
| Qwen3-Embedding, harrier-0.6b | nothing | `<\|endoftext\|>` **151643** | Qwen byte BPE. The end token stands in `tokenizer.json`'s `TemplateProcessing`; `eos_token` in the other files is `<\|im_end\|>` and **wrong** for this |
| harrier-270m, EmbeddingGemma | `<bos>` 2 | `<eos>` 1 | Gemma BPE with byte fallback |

- For last-token pooling the vector is the row of that end token. Cutting a text must keep it.
- arctic-l's `tokenizer.json` has a `truncation` block of 512: ignore it, the model takes 8192.
- Gemma's `tokenizer.json` (33 MB, 6415 added tokens): normalizer `Replace " " -> "▁"`; pre-tokenizer `Split`, pattern `{"String": " "}`, behavior `MergedWithPrevious`, which does nothing after that normalizer. `TokenizerJson.ReadSplitter` refuses it today.

## 5. Equations

### 5.1 After the network [S]

`h[i]` = the last hidden rows, after the final norm where there is one; `n` = all tokens of the text, **special ones included**; padding never counts.

    mean:  v = sum(h[0..n-1]) / n        first token (cls): v = h[0]        last token: v = h[n-1]
    dense: v = activation(W v + b)       in the order of modules.json
    cut:   v = v[0..d-1]
    norm:  v = v / max(|v|, 1e-12)

Cut before the norm, or norm again after it. In S, `truncate_dim` cuts last and does not normalize again unless `normalize_embeddings` is set; the cards of EmbeddingGemma and Qwen ask for it.
llama.cpp leaves a zero vector zero. Other poolings (`max`, `mean_sqrt_len_tokens`, `weightedmean`, several joined) exist; no model here uses them: refuse by name.

### 5.2 XLM-R and BERT (e5, bge-m3, arctic-l)

The engine's encoder: `h = LN(word[id] + position[p] + type[0])`, then per layer `h = LN(h + attention(h))`, `h = LN(h + W2 gelu(W1 h))`, biases everywhere, exact gelu, full two-sided attention. No pooler: `pooler.dense.*` is stored and unused.

- First position row: `pad_token_id + 1` = 2 for `xlm-roberta`; **0 for e5-small** (`bert`). e5-small has 2 token types, the others 1.
- LayerNorm epsilon: 1e-12 for e5-small, 1e-5 for the others.
- Tensor names have **no `bert.` or `roberta.` prefix**: `embeddings.{word_embeddings,position_embeddings,token_type_embeddings}.weight`, `embeddings.LayerNorm.{weight,bias}`, `encoder.layer.N.attention.self.{query,key,value}.{weight,bias}`, `encoder.layer.N.attention.output.{dense,LayerNorm}.*`, `encoder.layer.N.intermediate.dense.*`, `encoder.layer.N.output.{dense,LayerNorm}.*`. Ignore `embeddings.position_ids` (I64) and `pooler.*`.
- `architectures`: `BertModel`, `XLMRobertaModel`.
- bge-m3 also has `sparse_linear.pt` and `colbert_linear.pt` for word weights and one vector per token: out of scope.

### 5.3 Qwen3 (Qwen3-Embedding, harrier-0.6b)

The engine's `qwen3` decoder up to the final norm, causal, no logits. RMS epsilon 1e-6, theta 1e6, silu, Q/K norm.

- Names **without `model.`**: `embed_tokens.weight`, `layers.N.*`, `norm.weight`; no `lm_head`.
- `architectures`: Qwen says `Qwen3ForCausalLM`, Harrier `Qwen3Model`. So the architecture does not tell that a file is an embedding model: `modules.json` or GGUF's `qwen3.pooling_type` does.
- Vocabulary rows: 151669 (Qwen), 151936 (Harrier).

### 5.4 Gemma 3 (EmbeddingGemma 1, harrier-270m) [T `modeling_gemma3.py`]

    x = embed[id] * sqrt(width)
    a = input_norm(x);  q = q_norm(Wq a);  k = k_norm(Wk a);  v = Wv a;  rotate q, k
    x = x + post_attention_norm(Wo softmax(q k^T * query_pre_attn_scalar^-0.5 + mask) v)
    m = pre_feedforward_norm(x)
    x = x + post_feedforward_norm(Wdown(gelu_tanh(Wgate m) * Wup m))
    h = final_norm(x)
    rms(x) = x / sqrt(mean(x^2) + 1e-6) * (1 + w)          safetensors hold w; GGUF holds 1 + w

- EmbeddingGemma 1: `use_bidirectional_attention: true`. Layers with `(i+1) % 6 == 0` see the whole text, theta 1e6; the others see `|i - j| <= 256`, theta 1e4. The stored `sliding_window: 512` is the full width and is halved [T `configuration_gemma3.py` line 102; L halves it too].
- Then the mean, `2_Dense` (768 to 3072), `3_Dense` (3072 to 768), both without bias and with Identity, then the norm. Tensor `linear.weight`, F32, `[3072,768]` and `[768,3072]`.
- harrier-270m: every layer full, causal, theta 1e6, no dense layer. Its config still has `rope_local_base_freq` and `sliding_window`: not used.
- The card says activations do not fit F16: compute in F32 (BF16 weights are fine).
- Names without `model.`: `embed_tokens.weight`, `layers.N.self_attn.{q_proj,k_proj,v_proj,o_proj,q_norm,k_norm}.weight`, `layers.N.mlp.{gate,up,down}_proj.weight`, the four norms `input_layernorm`, `post_attention_layernorm`, `pre_feedforward_layernorm`, `post_feedforward_layernorm`, `norm.weight`.

### 5.5 GTE multilingual (gte-multilingual-base, arctic-m) [T `modeling_gte.py`]

    h = LN(word[id] + type[0])                    eps 1e-12; no position table
    q, k, v = split(qkv_proj(h), 3);  rotate q, k;  h = attn_ln(h + o_proj(attention(q, k, v)))
    up, gate = split(up_gate_proj(h), 2);         h = mlp_ln(h + down_proj(gelu(gate) * up))

- **The first half of `up_gate_proj` is up, the second is the gate.** It has no bias; `down_proj`, `qkv_proj` and `o_proj` have one.
- Rotary: `inv[i] = 160000^(-2i/64) / 1.0671404006768237` (`rope_type: linear`). The older revision (`model_type: new`) says theta 20000 with NTK factor 8: another spelling of the same. arctic-m: `rope_theta` 160000, no scaling.
- Names: gte `new.embeddings.*`, `new.encoder.layer.N.{attention.qkv_proj,attention.o_proj,attn_ln,mlp.up_gate_proj,mlp.down_proj,mlp_ln}`; arctic-m the same **without `new.`**. gte also has `classifier.*` (word weights): ignore.

### 5.6 EmbeddingGemma 2, text part [T `modeling_embedding_gemma2.py`]

As 5.4, with these differences:

- Norm weight is `w`, not `1 + w`. `v` has an RMS norm too, without a weight. Attention scale is **1**.
- Windows: `sliding_window: 512` is already the radius (GGUF writes twice that).
- Heads: 4 heads of 256 with 2 KV; layers 5, 11, 17, 23 have 4 heads of 512 with 1 KV (`per_layer_config`).
- Per-layer input, made once from the scaled embeddings `e`: `p = rms((P e * 512^-0.5) reshaped to [24, 512])`, `P` = `ple.per_layer_model_projection`, norm `ple.per_layer_projection_norm`.
- After the feed-forward of layer `i`: `x = (x + post_per_layer_input_norm(W_proj(gelu_tanh(W_gate x) * p[i]))) * layer_scalar[i]`.
- After the final norm: `embedding_projection` (512 to 768, no bias), then the mean. No dense modules.
- Tensors start with `language_model.`; skip `vision_tower.*` and `audio_tower.*`. No F16.

## 6. Files

### 6.1 The sentence-transformers folder

- `modules.json`: list of `{idx, name, path, type}`. Judge `type` by its last part: `Transformer`, `Pooling`, `Dense`, `Normalize`. Old form `sentence_transformers.models.Pooling`, new form `sentence_transformers.sentence_transformer.modules.pooling.Pooling`. Another type: refuse by name.
- `path` is `""`, or one folder such as `1_Pooling`. The `Normalize` folder usually does not exist. Files are untrusted: one plain name or an error.
- `1_Pooling/config.json`, old form: `word_embedding_dimension`, `pooling_mode_{cls_token,mean_tokens,max_tokens,mean_sqrt_len_tokens,weightedmean_tokens,lasttoken}` as booleans (the later keys may be missing), `include_prompt`. New form (EmbeddingGemma 2): `embedding_dimension`, `pooling_mode` = `cls`, `mean`, `lasttoken`, ... or a list. None set means mean.
- `N_Dense/config.json`: `in_features`, `out_features`, `bias` (default true), `activation_function` (default **Tanh**; here `torch.nn.modules.linear.Identity`). Newer files may have `use_residual`, `module_input_name`: refuse when set. Weights `N_Dense/model.safetensors`: `linear.weight`, `linear.bias`.
- `config_sentence_transformers.json`: `prompts` (name to text), `default_prompt_name`, `similarity_fn_name`. Missing for e5 small, base, large and gte; without prompts for bge-m3.
- `sentence_bert_config.json`: `max_seq_length`. Missing for Qwen, Harrier, arctic and e5-large-instruct; then `max_position_embeddings` (less 2 for XLM-R).
- S chooses for a query the prompt `query`, for a document the first of `document`, `passage`, `corpus`.

### 6.2 GGUF

| Key or tensor | Meaning |
|---|---|
| `<arch>.pooling_type` | 0 none, 1 mean, 2 first token, 3 last token, 4 ranking. Present = an embedding model |
| `<arch>.attention.causal` | false for `bert` |
| `bert.attention.layer_norm_epsilon`, `bert.context_length` | as in the config |
| `gemma-embedding.attention.sliding_window` 512 | full width, radius 256 |
| `gemma-embedding.rope.freq_base`, `rope.freq_base_swa` | 1e6 full layers, 1e4 windows |
| `dense_2.weight`, `dense_3.weight`, `dense_{2,3}_feat_{in,out}` | EmbeddingGemma's dense layers |
| `bert` tensors | `token_embd`, `position_embd`, `token_types`, `token_embd_norm`, `blk.N.{attn_q,attn_k,attn_v,attn_output,attn_output_norm,ffn_up,ffn_down,layer_output_norm}`, weight and bias |

Files read by header: `Qwen/Qwen3-Embedding-0.6B-GGUF` `370f27d7550e0def9b39c1f16d3fbaa13aa67728` (Q8_0 639 MB, pooling 3, `add_eos_token` true, end 151643, no `output.weight`);
`ggml-org/embeddinggemma-300M-GGUF` `0f741b5a6585bd53aeb15cd1372c56f2a0f65e12` (Q8_0 334 MB, `gemma-embedding`, pooling 1); `ggml-org/bge-m3-Q8_0-GGUF` and `gpustack/bge-m3-GGUF` (Q8_0 635 MB, `bert`, pooling 2, tokenizer `t5`).

Traps:

1. **A GGUF never holds the prompts.** The caller must give them, or the loader must know the model.
2. `bert` from XLM-R: the converter cut off the two unused rows, so `position_embd` starts at row **0**.
3. `gemma-embedding` without `dense_2` and `dense_3` was converted without them and gives other vectors, silently. Refuse, or say so.
4. Community files of multilingual-e5-small (seen: keisuke-miyako) have tokenizer `bert` with broken tokens: wrong ids. Accept `bert` with tokenizer `t5` only.
5. Tokenizer `t5` is Unigram: `scores`, `precompiled_charsmap` (bytes), `add_space_prefix`, `remove_extra_whitespaces`. `token_types.weight` may have rank 1.

Official GGUF files of e5, Harrier and gte: none found.

### 6.3 Licence of EmbeddingGemma 1

Gemma Terms of Use, last modified 2026-04-01, `https://gemma.ai/resources/terms/`. Passing the model on needs the use restrictions as a binding term, a copy of the terms, and a `Notice` file. "Google claims no rights in Outputs".
The framework ships no weights, so this is the matter of who downloads it. The original repository is gated by hand; I read the ungated copy `unsloth/embeddinggemma-300m` `bfa3c846ac738e62aa61806ef9112d34acb1dc5a`, which lists the same file sizes (contents not compared). Version 2 is Apache-2.0.

## 7. Check values from the cards

| Model | Input | Similarities |
|---|---|---|
| bge-m3 | "What is BGE M3?", "Defination of BM25" against the card's two documents | `[[0.6265, 0.3477], [0.3499, 0.678]]` |
| USER-bge-m3 | card | `[[0.5567, 0.3014], [0.1701, 0.7122]]` |
| e5-large-instruct | card, x 100 | `[[91.93, 67.58], [70.38, 92.13]]` |
| Qwen3-Embedding-0.6B | "What is the capital of China?", "Explain gravity" with the web search task | `[[0.7646, 0.1414], [0.1355, 0.6000]]` |
| EmbeddingGemma 1 | "Which planet is known as the Red Planet?" against the card's four documents | `[0.3011, 0.6359, 0.4930, 0.4889]` |
| gte-multilingual-base | "what is the capital of China?" against three texts | `[0.3016996, 0.7503870, 0.3203084]` |

The full texts are in `embeddings-files/<model>/README.md`. e5's scores of 0.7 to 1.0 are normal [card]: only the order means something, so no fixed threshold fits all models.

## 8. Fit to the engine (branch of `/root/darkraise-framework-ai`, HEAD `33483ed4cb`)

What is there: `IEmbeddingClient.EmbedAsync(texts, EmbeddingOptions?, token)` gives `LlmResult<EmbeddingBatch>`; `EmbeddingOptions` has `Model` and `Dimensions`; four hosted clients implement it; `LocalChatClient` and `InferenceRegistration.AddLanguageModel(path, configure, key)` are the pattern for a local one.

**What blocks an embedding model today**

| Place | Today |
|---|---|
| `EmbeddingOptions` | cannot say query or document, which changes the vectors of every model here but bge-m3, USER-bge-m3 and gte |
| `EncoderFamily` | wants `...ForSequenceClassification` or `...ForTokenClassification` and the prefix `bert.` or `roberta.` |
| `EncoderModel`, `EncoderRunner` | want a head and labels; refuse a tokenizer that puts nothing before the text (Qwen); cut a long text into windows and average, which is wrong for a vector |
| `DecoderFamily` | wants `...ForCausalLM`, the prefix `model.` and an output matrix; its graph needs a cache and ends in logits |
| `ModelFolder` | reads plain files of one folder, not `1_Pooling/config.json` or `2_Dense/model.safetensors` |
| `ModelConfig.FromGguf`, `GgufTokenizer` | no `bert`, no `gemma-embedding`; no tokenizer `t5` |
| `TokenizerJson.ReadSplitter` | refuses Gemma's `Split` |

**What already fits:** `ranges` of the `Attention` node give each row its first visible row and a count, over keys of the same run. Two-sided: the whole text. Causal: `count = i + 1`. Window: from `max(start, i - 256)` to `min(end, i + 256)`. So packed batches without padding work for all of them, without a cache. `SelectRows` gives the first or the last row of each text; for the mean, select all rows and add them on the host (exact and the same on both backends), or add a node later if reading rows back from the card costs too much. Dense layers and the norm act on one row per text: on the host. `PyTorchContainer` reads bge-m3's only file.

**Proposal (inference)**

1. Public `EmbeddingModel` beside `LanguageModel`: `Load(path, configure)`, `Info`, `Dimensions`, `MostTokens`, `EmbedAsync`, `AsEmbeddingClient()`, `Dispose`; `AddEmbeddingModel(path, configure, key)` registers it and its `IEmbeddingClient`.
2. `EmbeddingOptions` gets an optional `Input` (`Query` or `Document`; null = the text as it is) and an optional `Instruction` (the task). Additive for the hosted clients; each says what it does with them (Gemini has task types for `gemini-embedding-001` and prefixes for version 2; for the others ignoring is a silent loss, so a warning or `Unsupported`).
3. Prompts come from, in this order: load options; `config_sentence_transformers.json` (`query`, else `web_search_query`; `document`, `passage`, `corpus`); nothing. When a caller says `Query` and the model has no known prompt, it cannot be told apart from bge-m3, which needs none. So e5 and all GGUF files need the prompts in the load options, and the README gives them as in 4.1. Do not guess from the folder's name.
4. A text longer than the model: error `ContextTooLong` with the numbers. Cutting only as an explicit load option, keeping the end token. Splitting documents is the caller's work.
5. `Dimensions`: above the width an `InvalidRequest`; below, cut and normalize. The files do not say which lengths were trained (except arctic's `matryoshka_dimensions`), so the README does.
6. `Usage.InputTokens` = all tokens, with prompt and special ones. Another model name: `NotFound`, as in `LocalChatClient`.
7. Text of the caller never becomes a special token, as in the rest of the engine. The prompt is added as text before tokenizing.
8. `LanguageModel.Load` refuses a folder whose `modules.json` has `Pooling`, or a GGUF with `pooling_type` above 0, and names `EmbeddingModel`; the reverse too.
9. An empty text is allowed by the models (it still has its special tokens); whether to allow it is a choice.

**Memory (from file sizes, inference):** at 8 bits per weight bge-m3, e5-large and arctic-l need about 0.6 GB, the 0.6B models 0.64 GB, EmbeddingGemma 0.33 GB; unrounded F32 bge-m3 2.3 GB. All fit both the 6 GB host and the 12 GB card. A store of a million vectors of 1024 F32 is 4 GB; of 256, 1 GB.

**Tests:** a tiny golden model for each new form in `golden.py` (prefix-free XLM-R with mean and first token, prefix-free Qwen3 with last token, two-sided Gemma 3 with windows shorter than the text and two dense layers); the same vector alone and in a batch; the card values of section 7 on the real models.

**Smallest first step:** XLM-R and BERT from folders (bge-m3, arctic-l, e5), then Qwen3 and Harrier from folders and GGUF, then EmbeddingGemma 1 with Gemma 3. GGUF of `bert` with tokenizer `t5` can wait: it only saves disk.

## 9. Unknown

- Vietnamese retrieval on a common search test for Harrier, Qwen3-Embedding, EmbeddingGemma and arctic-l: B has only Belebele and XQuAD, which are easy. Settled by running ZacLegal or NQ-VN.
- Loss of each model when its weights are rounded to 8 bits. Settled by comparing vectors with the reference.
- Loss when vectors of e5, bge-m3 or Harrier are cut.
- The end token of F2LLM-v2.
- Whether the copy of EmbeddingGemma 1 equals Google's gated files beyond their sizes.
- Speed here: nothing was measured.
