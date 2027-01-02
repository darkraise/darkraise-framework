# Design: Gemma 3, Qwen3.5, embeddings and tool calls in `Darkraise.Inference`

Written 2027-01-01 against `feat/llm-client` at 33483ed4cb. It continues [inference-design.md](../2026-12-31-2200-ai-modules/inference-design.md) (**[I]** with section numbers); what is not named here stays as it says.
Research, with addresses and revisions of every source: `research/{gemma3,qwen35,embeddings,tools,engine}.md` beside this file, cited as **[G]**, **[Q]**, **[E]**, **[T]**, **[N]**. Published templates and prompts with tools are left out of these copies. What was measured: `local-models.md`; the end: `closing.md`.
Marks: **measured** (on this host), **inference**, **Unknown**. Everything else was read in a source or in the code.

Contents: 1 Result. 2 Scope. 3 Decisions. 4 Public API. 5 Files, settings, tokenizers. 6 Networks. 7 Nodes and backends. 8 States and cache. 9 Embeddings. 10 Tool calls. 11 Errors and limits. 12 Tests. 13 Speed. 14 Documents. 15 Tasks. 16 Risks.

## 1. Result for the user

Two new kinds of language models, loaded as the others are:

```csharp
using LanguageModel model = LanguageModel.Load("Qwen3.5-4B-Q4_K_M.gguf", o => o.Device = DevicePreference.PreferGpu);
Console.WriteLine((await model.AskAsync("Why is the sky blue?", new() { Thinking = false })).Text);
```

A local model that calls functions of the program, with the same classes as a hosted one:

```csharp
ChatTool weather = ChatTool.Create(
    "get_weather", "The weather of a city today.", ToolJson.Default.City, (city, _) => Task.FromResult(Look(city.Name)));
var session = new ChatSession(model.AsChatClient(), new() { Chat = new() { Tools = [weather] } });
Console.WriteLine((await session.SendAsync("Do I need an umbrella in Huế?")).Text);
```

Search by meaning, across languages:

```csharp
using EmbeddingModel model = EmbeddingModel.Load("multilingual-e5-small", o =>
{
    o.QueryPrompt = "query: ";
    o.DocumentPrompt = "passage: ";
});
var documents = await model.EmbedAsync(texts, new() { Input = EmbeddingInput.Document });
var query = await model.EmbedAsync([question], new() { Input = EmbeddingInput.Query });
```

Vectors have the length 1, so the sum of products of two is their similarity.

## 2. Scope

**In:**

| Part | Named models |
|---|---|
| Gemma 3, text | 270M, 1B, 4B, 12B; folders and GGUF, the QAT files (Q4_0) included |
| Qwen3.5, dense, text | 0.8B, 2B, 4B, 9B; folders and GGUF |
| Embeddings on existing networks | multilingual-e5 (small, base, large, large-instruct), bge-m3, USER-bge-m3, arctic-embed-l-v2.0; Qwen3-Embedding-0.6B and harrier-0.6b |
| Embeddings on Gemma 3 | embeddinggemma-300m, harrier-270m |
| Tool calls | Qwen2.5, Qwen3, Qwen3.5, Llama 3.2, and by a written prompt Gemma 3 and every model whose template knows no tools; that form is not experimental, because the 4B reached the gate of LM-12 (section 16) |

**Left out** beside the owner's list (mixtures of experts, images and audio, training, T5 and NLLB, a downloader):

| Left out | Why |
|---|---|
| Gemma 2, Gemma 4, EmbeddingGemma 2 | not asked for; each needs mechanisms of its own ([G] 10, [E] 5.6). The list of layers in 6.1 is the only preparation, and both new families need it |
| Gemma 3 27B, Qwen3.5 27B | do not fit into 12 GB in a type that the engine reads, so they are not tried. They are the same networks and load where there is memory; the one number that differs is in section 5 |
| GTE, arctic-embed-m | a network of their own; bge-m3 has better Russian results ([E] 3) |
| Sparse and per-token vectors of bge-m3, reranking, a vector store, splitting of documents | no use named |
| GGUF files of BERT embedders | need the tokenizer `t5`; the folders load, so it would only save disk |
| A ring cache for Gemma's windows | 4B holds 32,768 tokens without it ([G] 2); only 12B with long texts would gain, and a ring limits the reuse of beginnings |
| Tool forms of Mistral and HunYuan, FunctionGemma, Python-like calls | no use named. Mistral's templates with tools do not load today, its marks are control tokens, which grammars cannot write, and it has three forms. Hy-MT3 knows no tools |
| Tools together with a typed answer in one request | no use named; `Unsupported` |
| The extra prediction head of Qwen3.5, speculative decoding | no use named |
| YaRN beyond 262,144 tokens | the cache would not fit |

## 3. Decisions

| # | Decision | Refused, and why |
|---|---|---|
| E1 | **Saved states are immutable.** A step reads the recurrent state of a text from one cell and writes it to another; a cell in use is never written | *Writing in place and copying for each save:* a failed step would destroy the state ([N] 5, place 6), clearing and copying would need calls of their own, and a save would cost 50 MiB of copying. With cells a save, a fork and a repeated step cost nothing but memory |
| E2 | **A recurrent text can be cut back only to saved positions.** The engine saves where prompts are known to part (8.2) | *Saving every N tokens:* 19 to 50 MiB each, and the next prompt parts at a known place anyway ([Q] 6.5). *Keeping the inputs of the last tokens for replay:* only speculative decoding needs it |
| E3 | The delta rule runs token by token within a text, and its columns in parallel | *The chunked form of transformers:* its result depends on where a prompt is cut, which breaks "sharing a step changes no bit". The loop is about 2 % of the arithmetic of a token of 4B (inference) |
| E4 | `Rotate` gets the number of columns it turns | *Reordering rows of Q and K at load:* no kernel would change, but gate rows, norms and two file forms would have to follow a hidden order |
| E5 | Value heads keep the order of their file, and the node is told how they share the key heads | *Bringing both into one order:* the columns of `ssm_out` in block types cannot be moved |
| E6 | `EmbeddingModel` **is** an `IEmbeddingClient`, as `MarianTranslator` is an `ITranslator` | *A second client class over it:* it would only pass calls on |
| E7 | Prompts for queries and documents come from the options or the model's own files, **never from a guess by name**; asking for one that is unknown is an error, and `""` says "none" | *Ignoring it:* vectors get worse without a sign |
| E8 | A text longer than the model is an error with both numbers. `Tokenizer` is public, so a caller can cut | *Cutting silently,* as reference programs do, or averaging windows, which nothing says is right |
| E9 | The form of tool calls is found in the template's source, not by the model's name | derived models keep the template and change the name; the rule gave the right form for all 22 template files tried (measured, [T] 7.1) |
| E10 | Calls are **held by a grammar from their mark on**; before it the model writes freely | *Only reading what comes:* small models write broken JSON. *Holding everything:* it would force a call |
| E11 | One call, one grammar. Behind it only a further call or the end may come | *One grammar for a list, cut at the end mark:* a JSON text may contain the characters of the mark |
| E12 | Sampling without settings in the files follows the publisher's card for the two new families | *The engine's greedy default:* Qwen3.5 tends to endless reasoning, and its card asks for a presence penalty. Old families stay as they are, and a caller who names a temperature gets no penalty unasked (section 5) |
| E13 | Existing tolerances hold (1e-4 processor, 1e-3 card). Greedy tokens are compared between backends **only with rows that are not rounded** | owner, 2027-01-01 |

## 4. Public API

XML summaries as in [I] 5. No public type is added for tool calls: `ChatTool`, `ChatToolChoice` and `ChatSession` of `Darkraise.Llm` are the API.

```csharp
namespace Darkraise.Inference;

/// <summary>Turns texts into vectors whose closeness is closeness of meaning. Calls that run at the same time share steps.</summary>
public sealed class EmbeddingModel : IEmbeddingClient, IDisposable
{
    /// <summary>Loads a folder of sentence-transformers, or a <c>.gguf</c> file that says how it pools.</summary>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such file or folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing or too small.</exception>
    public static EmbeddingModel Load(string path, Action<EmbeddingModelOptions>? configure = null);
    public static Task<EmbeddingModel> LoadAsync(string path, Action<EmbeddingModelOptions>? configure = null, CancellationToken cancellationToken = default);

    public LocalModelInfo Info { get; }
    public ComputeDevice Device { get; }
    /// <summary>Counts tokens, for a caller that has to cut long texts.</summary>
    public TextTokenizer Tokenizer { get; }
    /// <summary>The length of a whole vector.</summary>
    public int Dimensions { get; }
    /// <summary>The most tokens of a text, with its prompt and the tokens around it.</summary>
    public int MostTokens { get; }
    /// <summary>Gives one vector of length 1 for each text, in their order. Any number of texts may come.</summary>
    public Task<LlmResult<EmbeddingBatch>> EmbedAsync(IReadOnlyList<string> texts, EmbeddingOptions? options = null, CancellationToken cancellationToken = default);
    public void Dispose();
}

public sealed class EmbeddingModelOptions : ModelLoadOptions
{
    /// <summary>What stands before a query; null for what the files say, and empty for nothing.</summary>
    public string? QueryPrompt { get; set; }
    /// <summary>What stands before a document; null for what the files say, and empty for nothing.</summary>
    public string? DocumentPrompt { get; set; }
}

public static class InferenceRegistration   // added
{
    /// <summary>Registers an <see cref="EmbeddingModel"/> and its <see cref="IEmbeddingClient"/>, both under the key when it is given.</summary>
    public static IServiceRegistry AddEmbeddingModel(this IServiceRegistry registry, string path, Action<EmbeddingModelOptions>? configure = null, string? key = null);
}

public sealed record GenerationOptions      // added
{
    /// <summary>
    /// Is taken from the logit of every token that the answer already has; 0 changes nothing. It does not act where a schema or a
    /// tool call holds the answer. Null is 0 when <see cref="Temperature"/> is given, else what the model's publisher advises.
    /// </summary>
    public float? PresencePenalty { get; init; }
}
```

```csharp
namespace Darkraise.Llm;

public sealed record EmbeddingOptions       // added
{
    /// <summary>What the texts are for, when the model tells queries from documents; null embeds them as they are.</summary>
    public EmbeddingInput? Input { get; init; }
}
public enum EmbeddingInput { Query, Document }
```

The four hosted clients answer a call with `Input` with `LlmErrorKind.Unsupported`: none of them sends such a thing today, and ignoring it would be silent. `EmbeddingJson.Validate` gives a name or throws, so a second method there, `LlmError? FindUnsupported(EmbeddingOptions?)`, makes the error, and the three callers of `Validate` (`OpenAiEndpoints`, `OllamaClient`, `GeminiClient`) return it as their result. `Validate` refuses a null text too. `EmbeddingModel` makes the same checks itself: `Llm/Http` is not in a build with `-p:WithoutNet=true`, and the inference module is.
`ChatOptions` gets no presence penalty: a chat that names a temperature is free of it, and no use for another value is named.
`LanguageModel.Load` of an embedding model names `EmbeddingModel`, and the reverse.

## 5. Files, settings, tokenizers

Read by the existing containers; no new one. Only `GgufMetadata` learns to read a list of flags, `Flags(key, most, cancellationToken)`, and to say whether an item is a list (`IsList(key)`): `recurrent_layers` is such a list, and `sliding_window_pattern` is one or a single number. Today both lists end as "damaged". LM-02 adds this, so that LM-04 and LM-09 only use it. All tables of names, keys and defaults: [G] 3 to 6, [Q] 4, 5 and 7, [E] 4 to 6.

**Settings.** `ModelConfig` learns: an inner `text_config` (the outer `tie_word_embeddings` counts when the inner has none); `rope_parameters` with one entry for each kind of layer; `layer_types`; `hidden_activation`; the GGUF keys of both families.
Defaults of transformers apply for Gemma 3, because Google's own 4B file names only six settings. Gemma 3 without `hidden_activation`, and every Gemma GGUF, has the tanh form of GELU; Qwen3.5 without `hidden_act` has SiLU, the default of its configuration class. The general fallback to Swish and the `silu` that the GGUF reader writes for every file do not count for Gemma. A named activation that is not known is refused.

**What would give wrong numbers without a sign,** each with a negative control in the golden data, the scale of the 27B with a test on the settings alone:

| Trap | Rule |
|---|---|
| Norm weights in safetensors | Gemma 3 and Qwen3.5 store them less 1: add 1 in F32. Not for `linear_attn.norm`, and never for GGUF |
| `post_attention_layernorm` | in Gemma 3 the norm **behind** the attention; elsewhere the one before the feed-forward part |
| Gemma's activation | the tanh form of GELU, for which GGUF has no key |
| Gemma's linear factor 8 | full layers only |
| Gemma's attention scale | a folder names it, `1/sqrt(query_pre_attn_scalar)`. GGUF has no key for it: `1/sqrt(head width)`, but for `gemma3` with 62 layers, the 27B, `1/sqrt(width / heads)`, which is `1/sqrt(168)` with heads of 128 (llama.cpp 1eaa3059, `src/models/gemma3.cpp`) |
| `q_proj` of Qwen3.5 | query and gate alternate **head by head** in its rows: loaded as two weights of chosen rows |
| `attn_qkv_gate`, `ssm_beta_alpha` in new GGUF files | split by rows; the separate form is read too |
| `block_count` of Qwen3.5 | less `nextn_predict_layers`; `recurrent_layers` still has an entry for each block, 25 for the 24 layers of the 0.8B |
| Value heads, where there are more than key heads | neighbours share a key head in safetensors, every 16th in GGUF (E5) |
| Ends of a chat | GGUF files of Gemma 3 may name only token 1: `<end_of_turn>` is added. Qwen3.5 always ends at both `<\|im_end\|>` and `<\|endoftext\|>`, found by their text, whichever the files name: the `text_config` of a folder names only the second, a GGUF only the first |
| Line breaks, runs of spaces, tabs and HTML tags of Gemma | are added tokens, and have to be found in a caller's text too (Tokenizers) |
| `gemma-embedding` in GGUF without `dense_2` and `dense_3`, or without a `pooling_type` | refused, because the vectors would be others. A converted Harrier-270m has this name too and no dense layers, so it is refused as well: that file would be two-sided, and Harrier is causal; its folder runs |
| `is_causal: false`, `use_bidirectional_attention: true` outside Gemma 3, settings in `config_args` or `config_kwargs` of `sentence_bert_config.json` | refused by name |

Image parts, `mtp.*` and pooler weights are ignored. An `mmproj` file is refused by its name.
`ModelFolder` reads a file in a subfolder that `modules.json` names: one plain name without separators or dots at its start, else a `MalformedFileException`.

**Tokenizers.** GGUF `pre` = `qwen35` and its pattern (marks `\p{M}` belong to words, each digit is a token, NFC) get a scanner of their own. Of `tokenizer.json` the one `Split` by a space with `MergedWithPrevious` is accepted as no splitter, and only behind a normalizer that replaces all spaces (Gemma).
Today the engine finds added tokens only in what a template wrote, control tokens or not ([N] 4.9 says otherwise and is wrong). Gemma needs one exception, its **content tokens**: runs of line breaks (107 to 137), of spaces (138 to 167) and of tabs (255968 to 255998), and the 70 HTML tags (168 to 237). Without it a line break becomes the byte token 248 instead of 107.

- They are found in any text, the longest first, also across the border between template and caller, and before the normalizer: runs of spaces as real spaces, which `tokenizer.json` writes as `▁`.
- They are known by their text, from a fixed list, and only in Gemma's vocabulary: the GGUF kind `llama` of its architectures, and `tokenizer.json` with the `Split` above. The flag `special` does not decide, because `<mask>`, `[multimodal]` and `<unusedN>` have `false` there too.
- All other added tokens stay text in a caller's text, in Gemma and in every other family: Qwen's `<think>` and `<tool_call>` are not `special` either.

The frame of a text comes from `TemplateProcessing`: for Qwen3-Embedding it ends with `<|endoftext|>`, whatever `eos_token` says.

**Templates.** Those of Gemma 3 and Qwen3.5 already render as Jinja does (measured for Qwen3.5, [T] 6). No template text is committed, neither its source nor a rendered prompt with tools, which consists mostly of it. `tools/inference/prompts.py` renders the fetched templates with Jinja and writes `T/Inference/Templates/prompts.json`: the input of each case, which is our own text, with the length and SHA-256 of Jinja's output in UTF-8. The tests render the same inputs and compare both; for a case that fails, the script prints Jinja's text. What is the caller's text in a prompt is not in the hash: the test of added tokens in 12.4 holds it. The short literals of `ChatTemplateTests`, without tools, stay.

**Sampling.** The family's row:

| Family | Temperature | Top-k | Top-p | Presence penalty |
|---|---|---|---|---|
| Gemma 3 | 1 | 64 | 0.95 | 0 |
| Qwen3.5 | 1 | 20 | 0.95 | 1.5 |

Each value comes from the caller, else from the files, else from the row, else it is neutral. The row counts **only when neither the caller nor the files name a temperature**. So a file with top-k and top-p alone, as Gemma's converter writes it, gets temperature 1 and keeps its two values, and a caller's `Temperature = 0` gives the plain likeliest tokens without a penalty. `do_sample: false` in a file names the temperature 0; a file without `do_sample` names none. `do_sample: true` without a temperature, as Google's files have it, names none either: the row counts, and a family without a row gets 1, as today. For this `SamplingSettings` of the files becomes nullable, and `GenerationRunner.Combine` merges.
The Qwen row is the card's for thinking; the README names the rows for other uses. The 0.8B has no `generation_config.json` (404, 2027-01-01), so its row is needed.
The presence penalty looks at the answer with its reasoning, each token once, as vLLM does (`sampling_params.py` at 492aa8a8), not at the prompt, so `GeneratedText` passes the two apart. It rests while a grammar holds the answer, within a call of a tool and while what is written can still become one, or it would push JSON away from its own quotes and names. Reasoning before such an answer keeps it.

## 6. Networks

Equations: [G] 2 and [Q] 2, 3. There is still one graph builder and no graph code in a family.

### 6.1 The list of layers

`LanguageSpec` keeps what all layers share and gets:

```csharp
internal enum LayerKind { Attention, Recurrent }
/// <param name="Frequencies">Of the rotation; empty for a recurrent layer.</param>
/// <param name="Window">The most tokens that one sees, its own included; 0 for the whole text.</param>
internal sealed record LayerSpec(IReadOnlyList<float> Frequencies, int Window) { internal LayerKind Kind { get; init; } }
```

beside `Layers`, `AttentionScale`, `NormsAfterParts`, `HasGate`, `SeesBothSides`, and `Recurrent` (key heads, value heads, head width, kernel, how value heads share). Llama, Qwen2, Qwen3 and HunYuan fill it with equal layers and give the same graphs as before.
Layers with the same frequencies share one constant, and layers with the same window one input of ranges. All windowed layers share the input of origins (7.1); `LanguageGraph.FillWindows` makes both from the plain ranges, so the scheduler fills in only those.
LM-04 makes `LayerSpec(Frequencies, Window)`, `Layers`, `AttentionScale`, `NormsAfterParts` and `SeesBothSides`. LM-08 makes `LayerKind`, `Recurrent` (`RecurrentSpec`) and the whole recurrent layer of 6.3 in the graph, because states without a layer that writes them cannot be tested; its weights are `attn_qkv`, `attn_gate`, `ssm_conv` (F32, a row for each channel), `ssm_beta`, `ssm_alpha` with a bias (`ssm_dt`), `ssm_rates` (the finished negative factors), `ssm_norm` and `ssm_out`. LM-09 makes `HasGate` (the weight is `attn_q_gate`, whose rows `NameMap` cuts out of the stored product), the names and the golden models. The turned part of a head is twice the `Frequencies.Count` of its layer and has no property of its own, so the two cannot disagree.

### 6.2 Gemma 3

In the graph of [I] 12: a scaled embedding, two more `Normalize` a layer, the second constant and the second ranges, `GeluTanh`. A row at place `p` of a windowed layer sees `min(p + 1, W)` rows up to its own. All rows stay in the cache, so slots, copies and cuts work as they do.
`Positions` is no longer limited to the window for this family. Mistral and Qwen2 keep their rule.

### 6.3 Qwen3.5

Attention layers are Qwen3's with 64 of 256 columns of a head turned (32 frequencies) and a gate: `attention * sigmoid(gate)` by `Product(…, Sigmoid)` and `Multiply`. A recurrent layer:

```
u = attn_qkv(y)                                   z = attn_gate(y), swish
c = swish(Convolve(u, conv1d; cells))
q, k, v = slices of c
q = Normalize(q, 1/D, 1e-6/D, width D)            k = Normalize(k, 1/sqrt(D), 1e-6/D, width D)
b = ssm_beta(y), sigmoid                          a = ssm_alpha(y) + ssm_dt
o = DeltaRule(q, k, v, b, a, rates; cells)
out = ssm_out(Normalize(o, ssm_norm, 1e-6, D) * z)
```

The two norms with constant weights are exactly the L2 norms of the reference, because `sum(x²) + e = D * (mean(x²) + e/D)`. `Normalize` therefore takes a `Constant` as its weight. `rates` is `-exp(A_log)`, computed when safetensors are loaded and stored as such in GGUF.

### 6.4 Graphs without a cache

`TransformerBuilder.Pooled` runs the same layers with the keys and values of the same run and ends behind the last norm, on chosen rows. It serves the embedding models; recurrent layers are refused there. The layer code is one method for both graphs.

## 7. Nodes and backends

| Change | Meaning | Task |
|---|---|---|
| `Activation.GeluTanh`, `UnaryKind.GeluTanh` | `0.5 x (1 + tanh(sqrt(2/pi)(x + 0.044715 x³)))` | LM-01 |
| `Attention` on the card with a moving start | 7.1 | LM-01 |
| `Activation.Sigmoid`, `UnaryKind.Sigmoid` | `1 / (1 + e^-x)` | LM-05 |
| `Rotate(…, turnedWidth)` | turns columns `i` and `i + turnedWidth/2` of each head and copies the rest | LM-05 |
| `Normalize` with a constant weight | as 6.3 | LM-05 |
| `Convolve(x, weight, state, runs)` | `y[t, c] = Σ w[c, j] x[t - K + 1 + j, c]`; what lies before the run comes from the cell; writes the last `K - 1` rows of inputs to the new cell | LM-05 |
| `DeltaRule(q, k, v, write, decay, rates, state, runs, keyHeads, valueHeads, width, sharing)` | the loop of [Q] 2.2, softplus and the exponent included | LM-05 |

`runs` is an I32 input `[texts, 4]`: first row, rows, cell to read (-1 for zeros), cell to write. `ComputeGraph` checks that the runs follow each other without a gap and cover all rows, that every cell exists, and that a written cell is written once and read by nobody in the run.
Both new nodes have a result **and** change a state. So `CpuPlanBuilder` and `PlanCompiler.FindSteps` must take a writer by what it is, not by `StoreRows`.

**Arithmetic of `DeltaRule`.** One column of a value head needs nothing of another column: for each token `S *= e^g`, `r = Σ S_i k_i`, `S_i += k_i b (v - r)`, `o = Σ S_i q_i`, in F32.

- Processor: work is cut by text, head and blocks of 16 columns; rows of `S` are vectors over the columns, so there is no sum across a vector. Kernels at all four widths.
- Card: a group takes one head and a block of columns of one text and loops over its tokens. It is never cut by rows. Each invocation holds 16 rows by 4 columns of `S` in its own variables for the whole run; only the partial sums go through shared memory (8 KB), with one barrier a token. Two groups make a head of 128, eight one of 256. Work beyond one submission is cut by heads.
- Limits of the card, refused when a graph is compiled: head widths a multiple of 4 up to 256, and for `Convolve` a multiple of 4 columns.
- The order of the numbers in a cell of `DeltaRule` belongs to the backend: the processor keeps each block of 16 columns together (`[head][block][row][16]`), the card `[head][row][column]`. A cell is only ever read by the backend that wrote it.
- `softplus` near zero needs `log1p`: the processor works the factor out in F64, the card with a series, since GLSL promises only an absolute error for `log` near 1.
- `sharing` is `HeadSharing.Neighbours` (`h / (valueHeads / keyHeads)`, folders) or `HeadSharing.Alternating` (`h % keyHeads`, GGUF).
- A node's state may be written by no other node (the builder refuses it), so each recurrent layer has two states of its own.
- So a text has the same bits whatever shares its step and however its prompt is cut.

### 7.1 Windows on the card

Behind the window every row has another first key, and today's choice then takes `attention`, which was several times slower for prompts before `attention_shared` existed (measured, [N] 4.5). `attention_shared` already groups rows by their start, so neighbours that start one key apart would read everything once for each row.
**Heads of 256 columns,** which all models of Gemma 3 and the attention layers of Qwen3.5 have, never get `attention_shared` today: `FitsShared` holds a group to 16 KiB, and 8 rows need 17,056 bytes with F16 keys and 25,248 with F32 keys (the graphs of 6.4). So the compiler compares with the card's own `maxComputeSharedMemorySize` (49,152 on the RTX 2060, read on this host). Where 8 rows do not fit, a group takes 4 (`ROWS` is a specialization constant already): 12,624 bytes with F16 keys. F32 keys of 256 need 20,816 even then and keep `attention` on a card with 16 KiB. Parts stay 16 keys, so no bit changes.

The sums of both shaders depend on where the parts of 16 keys begin, today at the first key of the row. So:

- A windowed `Attention` gets one more input, `Origins` `[rows]`: the key row at which the row's **text** begins. Its parts begin at the origin plus multiples of 16; keys of a part outside the row's range weigh nothing. Parts at absolute key numbers would give a text other bits in another slot or batch.
- `attention_shared` puts the rows of a group with the same origin into one set, and for each set reads the parts from its smallest start to its largest end. Rows of one text lie together, so a set spans the window and at most 7 keys more; other texts are sets of their own, as starts are today, and nothing between two slots is read.
- `KeySharing.IsFaster` chooses the shader for each run, by the origins where there are some, else by the starts. A group reads the keys of its sets one after the other, so a step lasts as long as the group with the most sets. Sharing is taken when rows of the same text lie together in fours on average and there are at least 56 groups (rows / 8 x heads) for each set of the fullest group. Measured by LM-10 on the RTX 2060 over 320 sizes of steps with heads of 64, 128 and 256: at most a sixth slower than the better shader, 0.1 % over all. The rule of LM-01, fours alone, was up to 7 times slower for short prompts beside texts that are being written.
- Nodes without a window, and those with a `table`, have no origin (the builder refuses one beside a `table`, and the graph one behind the first key of its row): the start takes its place, so the translator and the present models keep their bits and their speed.

The processor adds the keys of a row from its own first one, wherever they lie, and ignores the origin. `GenerationScheduler` and `EncoderModel` fill it.

`shaders.bin` may have 200,000 bytes and had 146,687 after LM-01 and has 158,850 after LM-05. Only LM-01, LM-05 and LM-10 change it, one after the other.

## 8. States and cache

### 8.1 Cells

`LanguageStates` keeps its form and gives the states whose rows belong to **tokens** (keys and values). Those whose rows belong to **texts** come from a second method, `TextStates(cells)`, which is empty without recurrent layers; `Language` gets the number of cells as a last parameter with the default 0. So callers for other models stay as they are. A recurrent layer has two states of texts: the rule's (`valueHeads * D²` F32) and the convolution's (`(K - 1) * channels` F32).
`TextCells` counts who uses a cell. `CacheSlot` gets the cell at its end and its saves, each a position with a cell.

- Before a step each text gets a free cell to write. After a step that worked, `MarkRead` makes it the slot's cell and gives the old one back, unless it is saved. After one that failed the new cell is given back and nothing has happened, so `SharedStep` can run the halves again.
- A new text reads cell -1. Nothing is cleared.
- Cells: `4 x MaxSequences`, two for each sequence to run (one read, one written) and two for saves. The saves of all slots are one pool. When it is full, a save behind a tool result goes first, then the one unused for longest.

| Model | One cell | Cells at 4 sequences | Keys and values of 4 x 4096 tokens |
|---|---|---|---|
| 0.8B, 2B | 19.3 MiB | 309 MiB | 192 MiB |
| 4B, 9B | 50.3 MiB | 805 MiB | 512 MiB |

`WhyTooLarge` and `Fit` count them as they count every state.

### 8.2 Common beginnings

`KeyValueCache.Take` asks each slot how much of a prompt it can use: for models without recurrent layers the whole common part, as today; else the largest of its saved positions and its end that is not longer than the common part. Everything else of [I] 13.5 stays: the last token is always read, a busy slot can be forked (keys and values are copied, cells are shared), a failed text forgets everything. Saves behind a cut are given back.

A position can only be saved where a step ends, so the scheduler ends a piece of a prompt there. It does so at two places:

1. **Before the generation prompt.** `LanguageModel` renders a conversation a second time without it; the tokens of the prompt that end within the common part of both texts are the place, so nothing is cut into tokens twice. Only a model with recurrent layers pays for this. A place before token 16 is not saved, because no shorter beginning is used. The template of Qwen3.5 drops the reasoning of earlier answers, so the next turn parts there ([Q] 6.5). After a turn with tool calls it parts at the **first** round, behind the user's message; that is why saves of later rounds go first. `LanguageModel` tells which of the two a prompt ends with, and that counts for both places of this list: the second one of a later round would else push out the save of the first.
2. **Where a prompt parts from what a slot holds.** Two questions behind one system text may begin with the same words, and a save behind these would not serve a third question. So the place is the last beginning of a caller's text that lies at most 64 tokens before the parting token. `LanguageModel` passes these beginnings along, from `TemplatePrompt.Trusted` and the places that `Encode` gives with the tokens. Where there is none, as behind a long instruction within a message or in a raw prompt, the place is the parting token itself. It is saved when it is at least 64 tokens behind what can be used. So the second conversation with the same system text or the same tools pays once, and the third one begins behind it. A translator with a fixed prompt needs this.

A turn of a chat then reads again the generation prompt of the last turn, whose text before the reasoning is the same in the history but lies behind the saved place, the last answer and the new message, and nothing before them. `CachedTokens` tells it.

## 9. Embeddings

`EmbeddingRunner` and `EncoderRunner` share `LoadedEncoder` (loading, loading again, queue), which uses `EncoderQueue` and `EncoderModel`; these get a graph without labels: an encoder that ends behind its last layer, or `Pooled`.
`TransformerSpec.Head` is null for a translator only, so embedding models get `HeadKind.Vectors` with the pooling and the dense layers in the spec. Its needs: the position table as a plain table (never computed), token types and the norm behind the embedding as the family has them, no output weights. `Require` and `MadeForOther` look at `Vectors` first, because embedders on Qwen3 and Gemma 3 have a `Language` too.

1. **Files** ([E] 6): `modules.json` gives the order of `Transformer`, `Pooling`, `Dense`, `Normalize`; another module, a pooling other than mean, first or last token, several poolings together, or a `Dense` with other than the identity are refused by name. So are settings that change vectors and are not followed: `include_prompt: false` of the pooling, and in `sentence_bert_config.json` (or `sentence_roberta_config.json`, `sentence_xlm-roberta_config.json`, the first that is there) `do_lower_case: true` and a `query_length`, `document_length` or `query_expansion` that is not null. `config_sentence_transformers.json` gives the prompts: for a query `query`, else `web_search_query`; for a document `document`, `passage`, `corpus`. A folder without `modules.json` is refused. GGUF: `pooling_type` 1 to 3, architectures `qwen3` and `gemma-embedding`; prompts never stand in a GGUF.
2. **Text:** prompt and text are one string, tokenized as text, so no token that steers the model arises from either, only Gemma's content tokens (section 5); then the frame of the tokenizer. An empty text is allowed and gives the vector of its frame.
3. **Run:** texts of all calls share steps without padding. On the card an embedder multiplies with 32 bits, because the 16-bit tiles move the golden vectors by 1.3e-3 to 2.4e-3 of the largest number, over the 1e-3 of the tests, and it has one plan for the most rows (`IComputeBackend.RoundsByCapacity`), because the shader of a product and so the last bits depend on the rows that a plan was compiled for. Causal models see `i + 1` rows, two-sided ones the whole text, EmbeddingGemma's windowed layers 256 rows on each side (the files write 512 for both together).
4. **Vector:** the row of the first or last token, or the mean of all rows, special ones included, summed on the host; dense layers as a second small graph, as the head of `TextClassifier` is one. In a folder each lies in a file of its own: `StoredModel` opens them with the model and adds each to the one `WeightSet` (`WeightSet.Add`), so they count in the memory check and are loaded again after a lost device; the sizes of the layers have to follow each other. Then cut to `Dimensions`; divided by its length. A vector of zeros stays.

| Of the call | Here |
|---|---|
| no text, a null text, `Dimensions` below 1 | `ArgumentException`, as hosted clients |
| `Dimensions` above the model's | `InvalidRequest` |
| `Input` without a known prompt | `InvalidRequest`, naming the option (E7) |
| another `Model` | `NotFound` |
| a text over `MostTokens` | `ContextTooLong` for the call, with its index and both numbers |
| a lost device, numbers that are not finite | `ServerError` |
| `Usage.InputTokens` | all tokens that were read |

`MostTokens` is `max_seq_length`, else the positions of the model, at most 8,192. Plans, batches and the memory check of an embedder are made for `max(2048, MostTokens)` rows, not for the 32,768 positions of Qwen3-Embedding and Harrier. A text gives the same bits alone and among others.

## 10. Tool calls

### 10.1 Forms

| Form | Models | Found by, in this order |
|---|---|---|
| `TaggedParameters` | Qwen3.5 | `<tool_call>`, `<function=` and `<parameter=` |
| `TaggedJson` | Qwen2.5, Qwen3 | `<tool_call>` and `arguments`, without `<tool_calls>` |
| `BareJson` | Llama 3.2 | `ipython` and `"parameters": ` |
| `Prompted` | Gemma 3, SmolLM2, others | the template does not read `tools` |

A template that reads `tools` in no known form still loads; a request with tools is then `Unsupported` and says why. The mark of a tagged form has to be one token of the vocabulary, else the same.
Exact texts: [T] 3.2, 3.3, 3.5, 7.2 and 10. `Prompted` puts the tools and the text of `ConversationWriter.ToolPrompt` in front of the first user message and results, as JSON strings, into a user message; the engine writes both, so they need no template. The text is not that of [T] 7.2 any more: LM-12 tried 32 texts with Gemma 3 4B. With the old one it greeted back with a call and refused ordinary questions ("I can only call functions"). The tools stand there as `{"name", "description", "parameters"}` without the `{"type": "function", "function": ...}` of other templates, which the model copied into its calls.

### 10.2 Into the prompt

`TemplateMessage` gets the calls, the name of a result and the reasoning; `TemplateInput` the tools. `arguments` is a map, never text; numbers keep their spelling, for which the template's values get a raw number; `content` is `""` for a call alone. `reasoning_content` is given as a text, also an empty one, where a template reads it.
Names, descriptions, schemas, arguments and results are all marked as text of the caller, so no mark and no other token that steers the model arises from them, only Gemma's content tokens (section 5). Names in the history are checked as `ChatTool.Name` is, blank arguments are `{}`, as in the hosted clients, any others that are no JSON object are an `InvalidRequest`, and a failed result begins with `Error: `.

### 10.3 Out of the model

`GeneratedText` gets a state beside the constraint it has:

1. **Free:** no mask; the answer streams. White space that may stand before a call is held back.
2. **Start:** the model draws the mark **by its id**; the same characters from other tokens stay text. The mark also ends an open reasoning. Without a mark the answer has to **begin** with the call: for `Prompted` with `{ "name" :`, for `BareJson` with that or `{ "type" : "function" , "name" :`, which Llama 3 also writes (Meta's `llama3_1/prompt_format.md`; llama.cpp b13865, `chat-peg-parser.cpp` 866). White space may stand between all parts, and the control token `<|python_tag|>` before them. `Prompted` also takes one fence line before the object (```` ```json ````, ```` ```tool_code ```` or ```` ``` ````), because the prompts in use for Gemma 3 ask for fences or have to forbid them ([T] 3.7); Gemma 3 4B and 1B do fence some of their calls to our prompt, always as ```` ```json ```` (measured). `Prompted` also takes the object in the wrapper `{ "type" : "function" , "function" : ... }`, which Gemma 3 4B wrote once. A fence with anything but the object in it stays text. Text is held back while it may still become either, the bytes are replayed into the grammar, and `type` and the fence are dropped.
3. **Held:** the grammar of one call, one branch for each tool, so the name chooses the schema. Ends of the answer are banned, and stop texts do not count.
4. **Behind a call:** a line break with the next mark, or the end. With `ParallelToolCalls = false`, `BareJson` and `Prompted` the answer ends with the call itself, and nothing behind it is drawn, a closing fence included.

`ToolGrammar` (in `Constraints`) wraps the rules of `JsonSchemaGrammar` in the fixed texts of a form. In `TaggedParameters` parameters come in the declared order, one that is not required may be missing, and one line break is taken off each side of a value:

| Schema of the value | Held to | Read as |
|---|---|---|
| what the grammar cannot express; text with `minLength` or `maxLength`; texts of an `enum` or `const`, or a `format`, beside a free text or a type other than null; such a text that holds the end of a value | strict tool: `Unsupported`; others: as text | what the row says that fits without this rule, and the raw text when the value is no such JSON; `None`, `True` and `False` count as in the row of a text or another type, because nothing holds their spelling; a listed text stays that text |
| `enum` or `const` of texts; a known `format` | the texts, or the rules of the format, without quotes | the raw text |
| the same or null, as `ChatTool.Create` writes `Kind?` and `DateOnly?` | the same, or `null` or `None` | null for these two, unless the `enum` lists them as texts; else the raw text |
| text | any valid UTF-8 up to `\n</parameter>\n`, one rule for each prefix of that end; `</parameter>\n` directly behind the opening line ends it too | the raw text |
| text or null, as it writes `string?` | as text | `null` and `None` are null; all else is text |
| text or another type, or no type named | as text | the other types are tried first, each by its schema, without a type any JSON but a quoted text, which keeps its quotes as the history is written without them; where null or a flag is allowed, `None`, `True` and `False` are these too; all else is text |
| everything else, `int?` and `bool` included | JSON by the schema, so a flag is `true` or `false` | JSON |

`$ref`, `anyOf`, `oneOf` and a list of types are resolved first; then the first row from the top that fits counts. Null is allowed only where every keyword allows it: `type` with `null` beside an `enum` without null does not. `None`, `True` and `False` are there because the template writes the history so, and transformers reads them (bca8e2bc, `response_parser.py`, `_coerce`).

The second end is there because Qwen writes an empty text also with a single line break, `<parameter=K>\n</parameter>\n` (llama.cpp b13865, `common/parsers/qwen3-coder.cpp`, line 120). So the rules of every value held as text, in all rows, begin at the prefix `\n` of the end, not at the empty one. Without this the value would swallow the rest of the call up to the token limit. The price: no text can begin with `</parameter>\n`.

| Choice | Effect |
|---|---|
| null, `Auto` | as above |
| `Required`, `ForTool` | held from the first token behind the reasoning, in which ends are banned; `ForTool` has the branch of its tool alone. All tools stay in the prompt, so its beginning is used again. `Required` without tools is an `InvalidRequest` |
| `None` | tagged forms: tools stay in the prompt and the mark is banned, in the reasoning too; others: the tools are left out, and JSON like that of a call stays text |

- **A strict tool is always held.** One whose schema the grammar cannot express is `Unsupported`, with the place. A tool that is not strict still gets its call, with a warning that names the place, and its arguments go out as the model wrote them, because handlers check them:
  - In the JSON forms it is held to any JSON object.
  - In `TaggedParameters` only the value in question falls back, by the first row of the table. Names stay those of `properties` in their order, and the `required` ones among them have to come; keywords beside them at the root are ignored. Without usable `properties` the call has no parameters and its arguments are `{}`. A parameter's name with `>` or a line break cannot be written in this form and is `Unsupported` for every tool.
- A call goes out as one `ChatUpdate.ToolCall` when it is complete; ids are `call_<n>`, unused in the conversation (`ToolCallIds`, which moves from `Llm/Http` to `Llm`, because builds without the net part leave `Http` out). The reason is `ToolCalls`. A limit within a call gives `Length` and `HasOpenToolCall` and no text of it; a limit behind one gives the call and `Length`.
- The vocabulary's trie is built before the request is queued, as for `Constraint` today, also when a grammar may only begin later; else the thread of the model would build it while all other texts wait.
- Grammars are kept beside the 32 schemas of typed answers, by the tools that can be called; the form is that of the model, and the other choices do not change the grammar.
- `ParallelToolCalls = true` with `BareJson` or `Prompted` gives a warning, because the model makes one call at most.

**What stays open:** a model may have read hostile text, so arguments are input from outside, and handlers check them. Without a mark an answer that begins by quoting such JSON, for `Prompted` also in a fence, is a call. The README says both.

## 11. Errors and limits

[I] 20 holds. Files and texts of this epic are untrusted in the same way. New limits, each with a failing file or text:

| What | Limit |
|---|---|
| entries of `layer_types` | exactly `num_hidden_layers` |
| entries of `recurrent_layers`, and of `sliding_window_pattern` as a list | exactly `block_count`; those of the last `nextn_predict_layers` blocks are ignored |
| window, kernel, heads and widths of recurrent layers | from 1, and one over the positions is the whole text; 2 to 16; within `MaxWidth`; value heads a multiple of key heads; head width a multiple of 4, at most 256 |
| numbers in one row of a state | 16,777,216 |
| modules in `modules.json`; prompts | 16; 64, each 4,096 characters |
| dense layers | 4, within `MaxWidth` |
| grammar of all tools of a request | 10,000 elements, as today; over it `Unsupported` |
| bytes of one call | what the token limit allows; its JSON at most 64 levels deep |

No text of a prompt, a tool or an answer stands in a log or an exception. A call that cannot be read is an `InvalidResponse` without its text.

## 12. Tests

Layers and rules of [I] 22. New:

1. **Golden models** (`golden.py`, transformers 5.27.1, float64 comparison, one negative control for each trap of section 5 and each term of section 6). Appended, never inserted. Each as folder and GGUF where both are read:
   - Gemma 3: 7 layers by the pattern of 6, window 6, texts of 40 tokens, head width unlike `width / heads`, factor 8, another attention scale; one with flat and one with wrapped settings. A GGUF cannot name the scale, so the flat one, whose scale has nothing to do with the heads, is a folder alone. The control of the activation is SiLU, the engine's general fallback: behind the second norm the exact form of GELU moves the logits by 0.0005 only, so the tanh form is held by the tests of the settings and by those of LM-01.
   - Qwen3.5: three recurrent layers and one attention layer; one with as many value as key heads, one with twice as many. The GGUF with merged tensors has an extra block with its weights, `nextn_predict_layers` 1 and an entry for it in `recurrent_layers`.
   - Embedders, in a set of their own: BERT (mean, with prompts) and XLM-R (mean; first token; last token) without a prefix, held against sentence-transformers 6.3.0, Qwen3 without a prefix (last token), two-sided Gemma 3 with a window below the text and two dense layers, causal Gemma 3 with full layers only whose settings still name a window and a local base (last token).
   - The corpus holds 8.04 of at most 12 MB; the new models get at most 3.5 MB.
2. **Nodes:** plain loops against every width of the processor and the card, within 1e-3; `DeltaRule` and `Convolve` also with a prompt cut at every place, several texts, and a text that starts anew, bit for bit on one backend.
3. **The four tests of sharing** ([N] 5) for every new family, and for saves: the same bits with a beginning used again, forked, cut back to a save, and after a step that failed.
4. **Calls:** scripted models that write each form right, cut off, with several calls, with and without Llama's `type` member, with text before, with marks spelled by other tokens, with values that end in a line break, with an empty text in both spellings (one and two line breaks), and `Prompted` with each fence and without; random schemas against a plain reader; every added token of a vocabulary in every place of a request gives no more added tokens than harmless text, Gemma's content tokens not counted.
   **Choices,** for each form with scripted models that want the opposite, and with a tiny random one: `Required` gives a call before any text, also behind reasoning that the template or the model opened; `ForTool` gives the named tool, with the prompt tokens of `Auto`; `None` gives no call, with the tools in or out of the prompt as 10.3 says; `ParallelToolCalls = false` ends after one call. Every `Unsupported` and `InvalidRequest` of sections 2 and 10 has a test.
5. **Published models** (`Category=ModelFiles`), pinned once by LM-02 in `models.py` with revision, size and hash:

| Set | Files |
|---|---|
| embedders | `multilingual-e5-small`; `bge-m3` (`pytorch_model.bin`); `Qwen3-Embedding-0.6B-GGUF` Q8_0; `unsloth/embeddinggemma-300m`; `ggml-org/embeddinggemma-300M-GGUF` Q8_0; `microsoft/harrier-oss-v1-270m` (31de22b6, 536 MB, MIT) |
| decoders | `ggml-org/gemma-3-270m-it-GGUF` Q8_0, `gemma-3-1b-it-GGUF` Q4_K_M, `gemma-3-1b-it-qat-GGUF` Q4_0 (c2531de7, 720 MB); `unsloth/gemma-3-270m-it` (BF16); `Qwen/Qwen3.5-0.8B` (2fc06364, BF16 safetensors, 1.75 GB); `unsloth/Qwen3.5-0.8B-GGUF` Q4_K_M; `ggml-org/Qwen3.5-0.8B-GGUF` Q8_0 (merged tensors) |
| measuring | Q4_K_M of `ggml-org/gemma-3-4b-it-GGUF` (d0976223, 2.49 GB) and of `unsloth/Qwen3.5-{2B,4B,9B}-GGUF` (f6d5376b, e87f1764, 3885219b; 1.28, 2.74 and 5.68 GB); `ggml-org/bge-m3-Q8_0-GGUF` (9eba04c5, 635 MB), for llama.cpp alone |
| templates, tokenizers | Qwen3.5 0.8B and 4B, Gemma 3 1B (`unsloth`) |

   The host has about 10 GB of free disk: one set at a time, and of `measuring` one file at a time, deleted afterwards. `models.py fetch SET --only MODEL` brings one model of a set. The folder of `ggml-org/Qwen3.5-0.8B-GGUF` is `Qwen3.5-0.8B-merged-GGUF`, because unsloth's repository has the same name. The other models of section 2 are the same networks in other sizes or with other prompts and are not fetched.
6. **Native:** checks for each part in files of their own (`InferenceChecks.{Embeddings,Tools}.cs`, kernels in `SimdChecks.Inference.cs`), published with `x86-64-v3` without a warning.
7. **Fuzzing:** the folder forms get seeds with the new settings; new forms: an embedder's folder (`inference-files`, 12); a request with tools, and an answer with calls for each form (`inference-text`, 9 to 13). The selector is taken modulo the number of forms, so appending alone would give stored inputs another form: a new form has one selector, its own number, and every other byte counts modulo the 12 and 9 forms that were there before. No stored input began with one of the new numbers.

## 13. Speed

Measured as in [I] 21.3: native `darklm bench` directly after `llama-bench` b13865, best of five, five rounds, one machine, greedy, the same file. That build runs Qwen3.5 and has its recurrent operator in Vulkan (source read at the tag). Recorded in `local-models.md` in the work folder, with the load of the machine. `compare.py read`, `write` and `embed` run both programs in turns. **All gates hold in every round** (LM-10).
`darklm bench` takes both speeds from **one** run: the prompt up to the first update with text, and writing from there to the last one, for the tokens of the answer less one. Today it runs the prompt twice and counts on the cache, but a recurrent text has no saved position before its last token (8.2), so the second run would read the whole prompt within the time for writing. The text is English prose, whose tokens all write text; the number of updates is printed too and shows when something was held back. LM-02 changes it and measures Qwen3-1.7B in both ways, so that old figures stay comparable.

| Case | Gate | Ground (inference) |
|---|---|---|
| Gemma 3 1B Q4_K_M, processor, writing, 4 threads | 70 % | Qwen3-1.7B has 90 to 96 %; most weights here are Q5_0, whose layout is 2.5 times slower |
| the same, prompt of 256, 8 threads | 50 % | the same |
| Gemma 3 4B Q4_K_M, card, writing | 70 % | Qwen3-1.7B has 80 to 83 % |
| the same, prompt of 512 / of 2,048 | 70 % / 60 % | Qwen3-1.7B has 81 to 82 % with heads of 128; 7.1 lets heads of 256 use the same shader; the second prompt lies behind the window |
| Qwen3.5 2B Q4_K_M, processor, writing, 4 threads | 70 % | the state is read and written for each token |
| the same, prompt of 256, 8 threads | 50 % | tokens of a text go one after the other |
| Qwen3.5 4B Q4_K_M, card, writing | 60 % | more and smaller dispatches a layer |
| the same, prompt of 512 | 60 % | |
| bge-m3, 64 texts of 128 tokens, processor, 8 threads, in tokens per second; reference: its Q8_0 GGUF with `llama-bench -embd 1 -p 128 -n 0 -b 128 -ub 128 -t 8`, which reads one text at a time | 60 % | never compared before; both round by blocks of 32 columns. Never `-p 8192`: that is one long text |
| Qwen3-1.7B and the translator | not over 3 % slower than before the epic | |

On the card llama.cpp runs without cooperative matrices and integer products for prompts, as before. LM-02, LM-04 and LM-09 only record their numbers: the kernels and shaders are not theirs. The gates are the acceptance of LM-10, which runs alone and owns both backends; if a measured reason stands in the way, it reports the number and the reason and does not change the gate.

## 14. Documents

LM-11 alone writes them, from a line that each task reports: `Inference/README.md` (classes, files, memory of cells, embeddings with the table of prompts [E] 4.1 and lengths, tools, sampling rows of Qwen3.5), `Inference/CLAUDE.md` (layer list, cells, runs, forms, and the content tokens in its rule on a caller's text), `Llm/README.md` (`Input`, tools on local models), the other files of [I] 23, `THIRD-PARTY-NOTICES.md` where code was followed (transformers, llama.cpp), `CHANGELOG.md`.
The README says that Gemma's weights stand under the Gemma Terms of Use, which the user accepts with Google; nothing of them is in the repository.

## 15. Tasks

Paths as in [I] 24.2; `T/` = `tests/Darkraise.Core.Tests/`. Every task: tests in the same turn, focused build without a warning, `csharpier`, the guards of `Darkraise.Tests` but for the check counts, which are LM-11's. Files of [I] 23 belong to LM-11 alone. **Native** = publish and run on this host with `x86-64-v3`, no warning.

| Id | Task | After | Owns |
|---|---|---|---|
| LM-01 | `GeluTanh`; windows on the card | - | `Inference/{Compute,Cpu,Vulkan}`, `T/Inference/{Compute,Cpu,Vulkan}`, `SimdChecks.Inference.cs` |
| LM-02 | `EmbeddingModel` on BERT and XLM-R; `EmbeddingOptions.Input`; `darklm embed` and `bench`; all pins of 12.5 | - | `Inference/{EmbeddingModel,EmbeddingModelOptions,EmbeddingRunner,InferenceRegistration}.cs`, `Inference/Running/EncoderModel.cs`, `Inference/Architectures/{EncoderFamily,StoredModel,TransformerBuilder,TransformerSpec}.cs`, `Inference/Files`, `Llm/Embedding*.cs`, `Llm/Http` without `ToolCallIds.cs`, `Llm/Ollama/OllamaClient.cs`, `Llm/Gemini/GeminiClient.cs`, `tools/inference` without `prompts.py`, `tools/tests/test_inference_tools.py`, golden corpus, `samples/Darkraise.Inference.Cli`, `T/Inference/{Embeddings,Encoders,Files}`, `T/Llm` without `Http/ToolCallIdsTests.cs`, `InferenceChecks.Embeddings.cs` |
| LM-03 | Tool calls: `TaggedJson`, `BareJson`, `Prompted` | - | `Inference/{Templates,Constraints}`, `Inference/{LocalChatClient,ConversationWriter,LanguageModel,GenerationOptions,GenerationResult}.cs`, `Inference/Running/{GeneratedText,AnswerWriter,GenerationVocabulary,GenerationRequest,GenerationRunner,TokenSampler}.cs`, `ToolCallIds.cs` with its tests, `tools/inference/prompts.py`, `T/Inference/{Templates,Constraints,Models,Running}`, `InferenceChecks.Tools.cs` |
| LM-04 | Gemma 3: list of layers, settings, names, tokenizer, second ranges and origins, sampling defaults | 01, 02, 03 | `Inference/Architectures`, `Inference/Tokenization`, `Inference/Running/{GenerationModel,GenerationScheduler,GenerationRunner}.cs`, `tools/inference` without `prompts.py`, `tools/tests/test_inference_tools.py`, golden corpus, `T/Inference/{Architectures,Tokenization,Running}`, `InferenceChecks.Running.cs` |
| LM-05 | `Sigmoid`, `Rotate` in part, `Convolve`, `DeltaRule` on both backends | 01 | as LM-01 |
| LM-06 | Tool calls: `TaggedParameters` | 02, 03 | as LM-03, without `GenerationRunner.cs`, `ToolCallIds.cs` and `T/Inference/Running` |
| LM-07 | Embeddings on decoders: Qwen3-Embedding, Harrier, EmbeddingGemma | 04 | `Inference/EmbeddingRunner.cs`, `Inference/Running/EncoderModel.cs`, `Inference/Architectures/{DecoderFamily,ModelConfig*,StoredModel,WeightSet,TransformerBuilder}.cs`, `TransformerBuilder.Pooled.cs`, `Inference/Files`, `tools/inference`, `tools/tests/test_inference_tools.py`, golden corpus, `T/Inference/{Embeddings,Architectures,Files}` |
| LM-08 | States of texts: cells, saves, beginnings, with a scripted recurrent model | 04, 05, 06 | `Inference/Running`, without `EncoderModel.cs`, `TransformerBuilder.Language.cs`, `TransformerSpec.cs`, `Inference/{LanguageModel,ConversationWriter}.cs`, `Inference/Templates/ChatTemplate.cs`, `T/Inference/Running` |
| LM-09 | Qwen3.5: network, names, tokenizer, presence penalty, sampling defaults | 07, 08 | `Inference/{Architectures,Tokenization}`, `Inference/GenerationOptions.cs`, `Inference/Running/{GenerationRunner,GeneratedText,TokenSampler}.cs`, `tools/inference`, `tools/tests/test_inference_tools.py`, golden corpus, `T/Inference`, `InferenceChecks.Running.cs` |
| LM-12 | Tool calls on real models: the text and rules of `Prompted` with Gemma 3; the order of Qwen3.5's parameters | 09 | `Inference/Constraints`, `Inference/ConversationWriter.cs`, `Inference/Running/GeneratedText.cs`, `T/Inference/{Constraints,Models,Running}` |
| LM-10 | Measure and tune: all gates of section 13 | 12 | `Inference/{Compute,Cpu,Vulkan,Running}`, `T/Inference/{Compute,Cpu,Vulkan,Running}`, `SimdChecks.Inference.cs`, `tools/inference/compare.py`, `samples/Darkraise.Inference.Cli/BenchCommand.cs`, `local-models.md` in the work folder |
| LM-11 | Close: fuzz forms, counts, documents, gates | all | shared files of [I] 23, `tests/Darkraise.Imaging.Testing/Fuzzing`, `tests/assets/verification/fuzz`, work folder |

**Waves:** 01, 02, 03 · 04, 05, 06 · 07, 08 · 09 · 12 · 10 · 11. In a wave no file has two owners; `models.py` is finished by LM-02, LM-02 puts `HeadKind.Vectors` with pooling and dense layers into the spec (and refuses dense layers until LM-07), and LM-04 the parts of 6.1 that are named there, `SeesBothSides` included. Embeddings on encoders and tool calls on today's models are usable after the first wave, Gemma 3 after the second, its tool calls after LM-12.
LM-03 leaves `GenerationOptions.PresencePenalty` to LM-09. LM-03 moves `ToolCallIds` first. LM-04 makes the layers one method that LM-07 and LM-08 use, and adapts `DecoderCorpus.cs` and `InferenceChecks.Running.cs` to the new ranges; LM-08 leaves both as they are (8.1), and LM-09 gives them the cells.
`InferenceChecks.cs` belongs to LM-02, which adds its line; LM-03 registers its native checks from `InferenceChecks.Models.cs`.
Speed runs alone (`handoff/quiet`); nothing else builds then.

**Acceptance**

- **LM-01:** `GeluTanh` within 1e-5 of the exact value at every width and 1e-3 on the card, and apart from `Gelu` by more than 1e-4 at some input; windowed ranges give the same bits in both attention shaders and plain loops within 1e-3, with starts that move by one key; this, the shared shader being taken and the times below hold for heads of 256 columns with F16 and with F32 keys, and the bits also for 64 and 128; with a limit of 16 KiB set by the test, F16 keys of 256 go in groups of 4 rows with the same bits, and F32 keys take `attention`; the same text at origins with different remainders by 16, alone and beside others, gives the same bits in both shaders and on the processor; a step with prompt pieces and single rows of four texts in far slots is right, takes the shared shader where most rows are of prompts, and costs no more than 1.2 times the same rows in near slots; 512 rows behind a window of 1,024 keys take at most 1.5 times as long as 512 rows with one start and as many keys; translator and Qwen3-1.7B on the card not over 3 % slower; `shaders.bin` under 165,000 bytes; validation layer silent; native.
- **LM-02:** golden vectors within 1e-4, on the card 1e-3; negative controls fail; the sample of section 1 runs; the similarities that bge-m3's card prints within 0.005 with float weights, and within 0.02 with 8-bit rows; an e5-small query ranks the right one of ten neutral texts first in Russian, Vietnamese and English; the same bits alone and among 63 others; every row of the table of section 9 and every refusal of its point 1 has a test; the translator refuses an embedding model and the embedder a translator, each naming the right class; an XLM-R without its position table is refused; hosted clients refuse `Input`; the speed of bge-m3 is recorded; `bench` measures writing within one run, and Qwen3-1.7B is recorded in both ways; a GGUF list of flags is read, a single number is told from it, and a list over the limit or of another type is refused; `models.py` lists every file of 12.5 with its hash; native.
- **LM-03:** the templates of Qwen2.5, Qwen3 and Llama 3.2 with tools, calls and results equal Jinja's output byte for byte, by length and hash (section 5); section 12.4 green for the three forms, its choices and refusals included; a history with an empty argument text is written as `{}`, one with arguments that are no object is refused; a request with tools builds the trie outside the thread of the model; Qwen3-0.6B Q8_0 calls the right tool of two with arguments that fit in at least 9 of 10 neutral questions, and through `ChatSession` ends with an answer that holds the tool's result; a strict tool never gives arguments outside its schema in 200 answers of a tiny random model; an answer without tools is bit-equal to before; the sample of section 1 runs; builds with `-p:WithoutNet=true`; native.
- **LM-04:** golden logits from folder and GGUF on processor and card; controls for window, second base, factor, both new norms, `+ 1`, scale and activation fail; the `text_config` with Google's six settings, and a GGUF, give the tanh form; GGUF settings with the 27B's numbers (62 layers, width 5376, 32 heads of 128) give the scale `1/sqrt(168)`, and with 48 layers `1/sqrt(128)`; `sliding_window_pattern` as a number and as a list of flags gives the same layers; a GGUF with top-k and top-p alone samples at temperature 1 with both, and `Temperature = 0` alone is greedy; `do_sample: true` without a temperature gives the family's row, and 1 in a family without one; the ids of [G] 5 for both kinds of tokenizer files, through the public `Encode`; a chat whose system and user texts have several lines, tabs and `<table>` has the reference's ids; `<unused5>`, `<mask>`, `[multimodal]` and `<start_of_turn>` in a caller's text of Gemma, and `<think>` and `<tool_call>` in one of Qwen, stay text in both file forms; the published template gives the ids of [G] 6; 270M in BF16 gives the first 64 greedy tokens of transformers in F32 on three prompts, or a tie within the tolerance; with rows that are not rounded the card gives the processor's tokens; 1B Q4_K_M and the QAT file in Q4_0 end a sensible answer at `<end_of_turn>`; the tests of sharing with texts of three windows; old decoders' graphs unchanged; the speed of Gemma 3 is recorded; native.
- **LM-05:** both nodes equal float64 loops within 1e-4, on the card 1e-3; the same bits for a run of 64 cut at every place and among three other texts; a read cell is unchanged after a run; wrong `runs` are refused before anything is written; the `Rotate` of old models is bit-equal; no allocation in a second run; `shaders.bin` under 200,000 bytes; validation layer silent; native at 128, 256 and 512 bits.
- **LM-06:** the templates of Qwen3.5 0.8B and 4B equal Jinja's output in the same way; section 12.4 green for the form, its choices and refusals included, with values that hold line breaks and `</parameter>` within a line; `True` is a flag in a member that may be text or a flag and in one without a type, and a text in a `string`; an empty `string` and `string?`, each spelled with one line break and with two, as the last parameter and before another, is read as `""` and the call ends; 1,000 random argument objects, written by a plain writer of the test by the table of 10.3, with null and flags in each spelling that their row reads, and read again are equal, but for texts in which `</parameter>`, at their beginning or behind a line break, comes before a line break or the end, and texts that the table reads as null or as another type, such as `None`, `True` and `12`; a strict tool of `ChatTool.Create` with `string?`, `int?`, `bool`, an enum, a `DateTime`, `Kind?` and `DateOnly?` is held and read right, the nullable ones each with a value and with null, and an enum member named `None` stays that member; a hand-written tool with `pattern` on a text, `multipleOf` on a number and a member without a type is called with its names in order, its required members there, each value read by the table, also one that breaks its `pattern`, and a warning for the first two; `12` in a `string?` with `maxLength` stays a text; one without `properties` gets `{}`; no answer of a tiny random model breaks the grammar; native.
- **LM-07:** golden vectors as in LM-02; Qwen3-Embedding gives the card's four similarities within 0.02, EmbeddingGemma its four within 0.01 from the folder with float weights; harrier-270m with its own `web_search_query` prompt, whose line break is token 107, ranks the right one of its card's two documents first for both queries; plans of a model with 32,768 positions have 8,192 rows; dense layers are there again after a lost device; a GGUF without its dense layers and a folder with an unknown module are refused by name; the right class is named in both directions; shortened vectors have length 1; native.
- **LM-08:** with a scripted recurrent backend: the second turn of a chat reads only what lies behind the generation prompt of the first; of three questions behind one system text the first two begin with the same words and the third with another, and the third begins behind the system text; the third of three messages with one instruction of 200 tokens before different texts begins behind the instruction; fork, cut, failure of one text of four and a lost device change no answer; cells in use return to zero after 1,000 random requests, and there are never more than `4 x MaxSequences`; at `MaxSequences = 1`, after a turn with 4 tool rounds, the next user message reads again only what lies behind the first generation prompt of that turn; a pool that is too small only costs reading again; models without recurrent layers pass all old tests unchanged.
- **LM-09:** golden logits for both head counts from folder, separate and merged GGUF, the last with its extra block, on processor and card; every control of section 5 fails; the test vectors of [Q] 7 for the tokenizer; folder and GGUF give the same two ends, 248046 and 248044, and an answer stops at each; the 0.8B folder gives the first 64 greedy tokens of transformers in F32 on three prompts, or a tie within the tolerance, and is compared with the argmax row and text of [Q] 7, which a BF16 run made, every difference explained by the logits; with rows that are not rounded the card gives the processor's tokens; the tests of sharing and of LM-08 on the real network, and a native check of a recurrent layer; in a real chat of three turns `CachedTokens` grows with each turn; 0.8B calls the right tool in at least 8 of 10 questions; the presence penalty follows its definition, looks only at the answer, rests under a grammar, and is absent when the caller gives `Temperature = 0` alone; 9B Q4_K_M loads on the RTX 2060 with at least one text of 4,096 tokens and answers a neutral question; the speed of Qwen3.5 is recorded; native.
- **LM-12:** with Gemma 3 4B Q4_K_M on the card, the right tool of two with arguments that fit in at least 6 of the 10 questions of LM-03, and no answer that begins with the JSON of a call, fenced or not, goes out as text; the prompt is worked on with ten other questions, never with those that count; 1B is counted and recorded without a gate; each form that a model really wrote and the rules missed becomes a scripted answer; if no text reaches the gate, the number and the answers are reported, the gate stays, and README and summary call the form experimental; over the 10 questions of LM-09 and ten with tools of three to five parameters, the mask's changes to the order of Qwen3.5's parameters are counted, and if more than one call in ten is touched, any order is allowed for up to five parameters; section 12.4 green for all forms; native.
- **LM-10:** every gate of section 13, or the number with its measured reason; those of [I] 21.3 for A, B and C still hold; all tests of both backends and of sharing green; `shaders.bin` under 200,000 bytes; validation layer silent; native.
- **LM-11:** both fuzz targets one hour each without a finding, old stored inputs unchanged in meaning; check counts equal the registry in all places; README samples compile; the whole native check program and `darklm` pass here; gates of `docs/dforge/gates.md` up to the push; size of `Darkraise.dll` before and after recorded; no model file, template source, rendered prompt with tools or copyrighted text in the repository, the short literals of section 5 excepted.

## 16. Risks

| Item | State | What settles it |
|---|---|---|
| Speed of the recurrent layers, on both backends | nodes measured alone by LM-05 (microseconds a node, 16 key heads of 128; 16 / 32 value heads; busy machine). `DeltaRule`, 1 row: 8 threads 13 / 29, RTX 2060 15 / 23; 512 rows: 1,496 / 2,792 and 704 / 1,176. `Convolve`, 1 row: 3 / 4 and 8 / 9; 512 rows: 559 / 817 and 327 / 434 | settled by LM-10: every gate of section 13 holds without tuning these nodes |
| Float weights of language models on the card | products with F32, F16, BF16 and, on cards without integer products, 8-bit weights add in another order for few rows than for many, and with 16 bits for many only. So what shares a step can change the last bits, and a token where two are close | LM-10 tried one order with 32 bits for both: Qwen3.5-0.8B in BF16 read prompts of 512 19 % slower, wrote 7 to 10 % slower and took more than twice as long for a prompt of 7 tokens. Not kept. `QuantizeWeights = true` avoids it on cards with integer products; the owner may prefer the same bits at that price |
| Shared keys with moving starts and equal bits | the way is inference | LM-01, first step, with parts counted from the origin and heads of 256; the fallback is a third shader for windows |
| Small models and tools | Unknown; 0.6B may not reach 9 of 10 | LM-03 reports the number; the grammar guards the form, not the sense |
| `Prompted` text | small models follow it, but are sensitive to each phrase | LM-12: Gemma 3 4B Q4_K_M on the card calls the right tool in 10 of the 10 questions of LM-03 (gate 6), so the form is not experimental; 1B Q4_K_M 10 of 10 too. Messages that need no tool: of 12, the 4B calls one for 2 and the 1B for 11. Several tools at once: only the first call goes out |
| Parameters of Qwen3.5 in another order than declared | llama.cpp allows any order | counted by LM-12 without the mask, greedy, over 20 questions in three settings of the reasoning: 0.8B Q8_0 0 of 17, 0 of 17 and 0 of 19 calls; 4B Q4_K_M 1 of 19, 1 of 19 and 0 of 20. Under one in ten, so the declared order stays. What it costs: with the mask that one call lost an argument that is not required, because the model wrote a later one first, and nothing tells the caller |
| 8-bit weights and vectors | with one scale a row, bge-m3 was 0.0234 from a similarity of its card (gate 0.02), so an embedder's float weights become Q8_0 blocks of 32 columns (`BlockQuantizer`), or rows where a row is no whole number of blocks: 0.0087, and a cosine of 0.993 or more to the float vectors of 22 short texts | cosine to the float vectors of 33 short texts on the processor: 0.9972 or more for embeddinggemma-300m, 0.9989 for harrier-270m; the similarities of EmbeddingGemma's card within 0.0035 with 8-bit weights. Not measured against float weights for Qwen3-Embedding, whose pinned file is Q8_0: its card within 0.016 |
| Cards' values come from other library versions | small differences possible | the golden models decide, the cards are a second look |
| Gated originals of Google | open copies with the same sizes are used | the owner, with an account |
| 12B on the card | Q4_K_M has 7.3 GB and every text of 4,096 tokens needs 1.5 GiB more, so `Fit` will leave one or two texts; not tried | LM-04, if the disk allows 7.3 GB |
| AMD, Intel, Arm, Windows | not tested, as before | the README says so |
| `feat/llm-client` still moves (INF-25) | names here are of 33483ed4cb | the epic begins on the finished branch |
