# The engine as it is: a map for the next epic

Read on 2027-01-01 at `/root/darkraise-framework-ai`, branch `feat/llm-client`, commit 33483ed4cb. Nothing was built, run or changed. The closing task of the running epic (INF-25) still works on this branch, so line numbers and counts move; names should not.

Marks: no mark = read in the code. **[i]** = inference or proposal of this note. **[r]** = measured by an earlier task and recorded in `/root/.cache/darkraise-models/handoff/RESULTS.md`, not repeated here.
Paths: `I/` = `src/Darkraise/Inference/`; `T/` = `tests/Darkraise.Core.Tests/Inference/`. Equations of the two models: `gemma3.md`, `qwen35.md` in this folder.

## 1. Answer in short

1. Gemma 3 fits the present graph. It needs two more norms a layer, a second constant of frequencies, a second input of ranges, a tanh GELU, and readers for its settings, names and texts. The cache, the scheduler and the nodes' meaning can stay.
2. Qwen3.5 does not fit. Three of four layers keep a state that is overwritten by each token. Five places assume that a text can be cut back, copied in part or read again (section 5). It also needs new nodes on both backends and a second kind of state.
3. Embeddings: `IEmbeddingClient` exists in `Darkraise.Llm`. Missing are the pooled graph, a runner, encoder names without a head, and files in subfolders (`1_Pooling/config.json`).
4. Tool calls: the request, answer and loop types exist in `Darkraise.Llm`. `LocalChatClient` refuses them, the templates get `tools = null`, control tokens vanish from the answer, and constraints hold for the whole answer only.
5. Four single files will make parallel tasks collide: `shaders.bin`, the decoders' golden index, `TransformerBuilder.Language.cs` and `GenerationScheduler.cs`.

## 2. Layers of the code

| Folder of `I/` | What | May name (`tests/Darkraise.Tests/Inference/InferenceLayeringTests.cs`, `PartsBelow`) |
|---|---|---|
| root, `Translation` | public classes | everything; outside also DependencyInjection, Llm, Text, Translation |
| `Running` | schedulers, caches, queues | Compute, Architectures, Tokenization, Constraints, Cpu |
| `Architectures` | families, graphs, settings | Compute, Files, Quantization |
| `Constraints` | schema to grammar | Tokenization |
| `Tokenization` | | Files; outside Text.Unicode |
| `Cpu`, `Vulkan` | backends | Compute, Quantization |
| `Quantization` | block types | Compute |
| `Compute`, `Files`, `Templates`, `NGrams`, `Evaluation` | | nothing (Templates: outside Text.Unicode) |

So **`Running` cannot name `Templates` or `Llm`**: a reader of tool calls there gets plain data, or lies in the root. A new folder needs a line in `PartsBelow`.

Flow of a language model: `LanguageModel.Load` -> `GenerationRunner.Load` -> `StoredModel.Open` (`ModelFolder`, `ModelConfig`, `DecoderFamily.Read` -> `TransformerSpec`) -> `GenerationModel.Load` (backend, weights, states) -> `GenerationScheduler` (`KeyValueCache`, `GeneratedText`, `AnswerWriter`, `TokenSampler`). `LocalChatClient` -> `ConversationWriter` -> `ChatTemplate` -> `TextTokenizer` with trusted ranges -> `GenerationQueue`.

## 3. The graph

### 3.1 Nodes (`I/Compute/GraphNode.cs`; methods of the same name in `GraphBuilder.cs`)

| Node | Meaning |
|---|---|
| `GetRows(Weight, Ids, Scale)` | rows of a weight or constant times a factor; id -1 = zeros |
| `Product(X, Weight, Bias, Activation)` | `activation(x W^T + b)`; None, Relu, Swish, Gelu (**exact**) |
| `AddNormalize(X, Y, Gamma, Beta, Epsilon)` | layer norm of x + y |
| `Normalize(X, Weight, Epsilon, Width)` | `x / sqrt(mean(x^2) + eps) * w`, over each `Width` columns |
| `Add`, `Multiply` | two values of equal shape |
| `Unary(X, Kind)` | Swish, Gelu (exact), Tanh |
| `Rotate(X, Positions, Frequencies, HeadWidth, Magnitude)` | pairs `i, i + HeadWidth/2`; `x_i cos - x_h sin`, `x_h cos + x_i sin`; a frequency 0 leaves its pair |
| `Slice(X, Start, Columns)`, `SelectRows(X, Indexes)` | columns; rows |
| `SelectLargest(X, Kept, Count)` | Vulkan only, used by the translator |
| `StoreRows(State, X, Targets)` | the **only** node that changes something; its `Result` is null |
| `Attention(Q, Keys, Values, Ranges, Table, Heads, KeyValueHeads, HeadWidth, Scale)` | row r sees key rows `first .. first + count - 1`; keys of a state or of the same run |

Missing: tanh GELU, sigmoid, softplus, exp, product with a number, L2 norm, a norm without a weight, convolution, anything that goes row after row, mean over rows. `GetRows` cannot read a state; only `Attention` reads one.

Values: kinds Input (I32 or F32), Constant, Weight, State, Result. Every result is F32. Rows lie on a `GraphAxis(name, capacity)`; the count is given for each run. Types: F32, F16, BF16, I32, I8Row, Q4_0, Q5_0, Q5_1, Q8_0, Q4_K, Q5_K, Q6_K. A state is F32 or F16.

### 3.2 A new node goes here

1. `GraphNode.cs`: a sealed record; `Operands` names everything that it reads.
2. `GraphBuilder.cs`: a method that checks shapes with the private `Building` (`RequireRows`, `RequireSameAxis`, `RequireNumbers`, `RequireOwn`, `RequireVector`, `Refuse`). Rows for the messages in `GraphBuilderTests`.
3. `ComputeGraph.Rules`: a rule for every I32 input that is an index. Without one a wrong number reads foreign memory.
4. CPU: a case in `CpuPlanBuilder.MakeStep`, a class from `CpuStep` in `I/Cpu`, pointers in `CpuKernels` for Scalar, Narrow, Middle and Wide, kernels `<Method>V128/V256/V512` in `I/Cpu/Kernels` beside the plain `ScalarKernels`. The 256 and 512 bit ones call `Avx`, `Fma`, `Avx512F` by name.
5. Vulkan: a case in `PlanCompiler.AddNode`, an `Add<Node>` method, a `.comp` in `I/Vulkan/Shaders`, its variants, `shaders.py build`.
6. Tests: a plain loop in `T/Cpu/PlainMachine.cs`, `CpuNodeTests`, `CpuKernelsTests`, `VulkanNodeTests` (1e-3 relative), a check `simd <Type>.<Method>` in `tests/Darkraise.AotTests/Modules/SimdChecks.Inference.cs`, which `SimdGuardTests` demands.

**A new function** (tanh GELU, sigmoid) is smaller. Gate functions sit in `Product`, so `Activation` and `UnaryKind` both get a member. Places: `GraphNode.cs`; `ScalarKernels.Apply` and `.Activate`; `KernelMath.ActivateV128/V256/V512`; `RowKernels.ApplyV128/V256/V512`; `PlanCompiler.FunctionOf` and the switch at line 473; `functions.glsl` (`RELU 1, SWISH 2, GELU 3, TANH 4` in `apply`); `PlainMachine` lines 268 and 297; `ModelConfig.Activation` (knows relu, swish, silu, gelu; refuses `gelu_pytorch_tanh`). `GraphBuilderTests` uses function 9 as the unknown one. Node tests go over `Enum.GetValues<UnaryKind>()`, so they take a new member by themselves.

### 3.3 Backends: what a new step must know

- `CpuStep.RunRows` gives chunks of rows to threads **in no order**. A step in which a row needs the one before it must cut by sequence and by head, as `AttentionStep` does [i].
- `CpuPlanBuilder` line 40 casts every node without a result to `StoreRows`. A second node that changes a state fails there unless it has a result.
- `CpuPlanBuilder` runs nodes in the order of the graph. Vulkan does not: `PlanCompiler.FindSteps` orders by what each node needs, and line 853 knows only `StoreRows` as a writer. A node that reads and writes a state has to set `made` and `read` of that state there, and its access has to be given as a write, else barriers are missing.
- Plans share scratch memory by the last reader of a result (`FindLastNodes`, `FindLastSteps`), from `Operands`.
- A number that is not finite in the input or output of a product, or in the logits, throws `NotFiniteNumberException` with the node's name. It ends one request.
- Vulkan: push constants at most 128 bytes, addresses first; a submission holds about 20e9 multiplications and is halved above 100 ms; `AddCalls` cuts a node by rows, which is wrong for a recurrent one [i]; needs subgroup add; `Rotate` takes its frequencies only from a constant, because the host makes the table of cosines.
- `IComputeBackend.WhyTooLarge(ModelMemory)` counts the weights, states and, on Vulkan, the scratch of each graph plus 128 MiB. New states count by themselves once `LanguageStates` names them.

## 4. Where each new thing goes

### 4.1 A family

- `I/Architectures/StoredModel.cs`, `Families`: `model_type` -> `Family(Read, Names)`. Add `gemma3_text`, `gemma3`, `qwen3_5`, `qwen3_5_text`.
- `DecoderFamily.GgufNames`: `general.architecture` -> family. Add `gemma3`, `qwen35`.
- `DecoderFamily.Read` makes `TransformerSpec` with `LanguageSpec(KeyValueHeads, HeadWidth, HeadNorm, HasBiases, Frequencies)`. **It is one for all layers.** Both families need a list of layers: kind (full, windowed, recurrent), frequencies, window. Gemma 4 would also need head width and heads in it (`gemma3.md` section 10).
- `DecoderFamily.Names`: pairs of file name and engine name, for folders and for GGUF.
- The rule of the repository: refuse by name every setting that changes the network and is not built.

What stops the new families today:

| Place | Today | Needed |
|---|---|---|
| `DecoderFamily.Read`, lines 35-41 | `architectures` must end in `ForCausalLM` | `Gemma3ForConditionalGeneration`, `Qwen3_5ForConditionalGeneration`; for embeddings also `Gemma3TextModel`, `Qwen3Model` |
| `ModelConfig.ReadJson` | keeps top-level values only; `text_config` is dropped | read the inner object; the outer `tie_word_embeddings` counts for Qwen3.5 9B and 27B |
| `ModelConfig.ReadRotary` | nested `rope_parameters`: "rotary positions that differ from layer to layer" | one entry for each kind of layer |
| `DecoderFamily.ReadFrequencies` | refuses `partial_rotary_factor` other than 1 and types other than default, llama3, dynamic with alpha | 0.25: 32 frequencies `1e7^(-2i/64)`. `Rotate` pairs `i` with `i + HeadWidth/2`, the model `i` with `i + 32`: see 4.4. `linear` |
| `Activation` | falls back to Swish without `hidden_act` | `hidden_activation`; wrong without a sign otherwise |
| `EmbeddingScale` | constant 1 in `DecoderFamily` | `sqrt(D)` |
| `DecoderFamily.Window` | caps the **text length** at the window | real windows; else Gemma has 512 tokens |
| `ModelConfig.Gguf.cs` | `hidden_act = silu` always; refuses scaling types, and `rope.dimension_count` other than the head width; reads no window | keys of `gemma3.md` section 4, `qwen35.md` section 5 |
| `WeightSet` | vectors as stored | `+ 1` in F32 for norms from safetensors; not for GGUF, and not for `linear_attn.norm` |
| `GenerationSettings.FromGguf` | end tokens from three keys | Gemma files of ggml-org name only 1; 106 must be added |
| `WeightSet.FindParts` | a matrix has exactly 2 dimensions, a vector 1 or [1, n] | `conv1d` is [C, 1, 4] in safetensors |
| `WeightSet.FindParts` | several stored weights can be **joined** by rows (one type); rows must then equal the need | `attn_q` and the merged GGUF weights (`attn_qkv_gate`, `ssm_beta_alpha`) must be **split** by rows |
| `NameMap` | one fixed list of stored names for each weight | GGUF files of Qwen3.5 come with merged or separate names; prefixes differ (`model.`, `language_model.model.`, `model.language_model.`) |
| Extra tensors | `WeightSet` reads only what the network needs, so further weights are no error | nothing for `vision_tower`, `multi_modal_projector`, `model.visual`, `mtp`; `block_count` of GGUF can count the `nextn` layer |
| `ModelFolder.Open` | several `.gguf` in one folder is an error | say so clearly when one is an `mmproj` |

Trap: `post_attention_layernorm` is mapped to `ffn_norm`. In Gemma 3 it is the norm **after** the attention.

Bounds (`I/InferenceLimits.cs`): width 65,536 (heads x head width too), layers 512, tensors 65,536, vocabulary 2,097,152, merges 4,194,304, config 16 MiB, header 256 MiB, file 64 GiB, template 1 MiB. Both models are inside them.

### 4.2 The graph of a language model

`I/Architectures/TransformerBuilder.Language.cs`, method `Language(weights, capacity, chosen, cacheRows, cacheType)`:

```
inputs: ids, positions, targets [tokens,1]; ranges [tokens,2]; choice [chosen,1]
constant: frequencies [HeadWidth/2]
x = GetRows(dec.token_embd, ids, EmbeddingScale)
each layer i, prefix dec.blk.{i}:
  y = Normalize(x; attn_norm)
  q = Turned(attn_q, y); k = Store(cache_k.{i}, Turned(attn_k, y), targets); v = Store(cache_v.{i}, attn_v y, targets)
  x = Add "attn_added"(x, attn_output(Attention(q, k, v, ranges, scale = 1/sqrt(HeadWidth))))
  y = Normalize(x; ffn_norm)
  x = Add "ffn_added"(x, ffn_down(Multiply "ffn_gated"(act(ffn_gate y), ffn_up y)))
logits = output(Normalize(SelectRows "chosen"(x, choice); dec.output_norm))
```

`LanguageNeeds` lists every weight with its shape; `LanguageStates` every state. All three change together. Result: `LanguageGraph(Graph, Rows, Chosen, Ids, Positions, Targets, Ranges, Choice, Logits)`.

- **Norms after the parts** (Gemma): `graph.Normalize` before `attn_added` and before `ffn_added`, and two needs.
- **Attention scale**: from the spec instead of `HeadWidth`.
- **The gate of attention** (Qwen3.5): `attn_q` has `heads * 2 * HeadWidth` rows, split **inside each head**. `Slice` takes neighbouring columns of the whole row, so it cannot. Load the weight's rows as two weights, query rows and gate rows [i]. `ChosenRows` in `WeightSet.Convert` already takes any rows of any type, blocks too (it reorders Llama GGUF and picks output tokens); only the check `rows == need.Rows` and `NameMap.OrderOf`, which knows one order, stand in the way.
- **Order of the value heads** (Qwen3.5 4B, 9B): grouped in safetensors, tiled in GGUF. Rows can be reordered, columns of `ssm_out` in block types cannot. So keep the file's order and give the node the head map (`h / r` or `h mod Hk`) [i].
- Tests read hidden rows by the names `dec.token_embd`, `dec.blk.{i}.ffn_added`, `dec.output_norm`. Keep them.

### 4.3 A second rotary base

A second `Constant` (for example `frequencies_local`) and a choice in `Turned`. `CpuStep.RotateStep` takes what it is given. On Vulkan `TurnsFor` shares a table among nodes with the same positions, frequencies and magnitude, so there are two tables and no change. Gemma's linear factor: divide the full layers' frequencies by 8.

### 4.4 Partial rotation

`Rotate` pairs `i` with `i + HeadWidth/2`. Qwen3.5 turns columns 0..63 of 256 with pairs `i, i + 32`. **Zero frequencies therefore do not express it**: the partner of column 0 would be 128. Options [i]:
a) add `Turned columns` to the node (`HeadWidth` 256, `RotatedWidth` 64): `RowKernels.Rotate`, `ScalarKernels`, `rotate.comp`, the table;
b) permute the rows of `attn_q`, `attn_k` and the columns of their norms at load, so that 0..31 -> 0..31 and 32..63 -> 128..159, and set 96 frequencies to 0. The dot product does not change when both sides are permuted alike, and values are untouched. No kernel changes, but `attn_q`'s gate rows must not be permuted, and both norms must be. `WeightSet` can already reorder rows of every type and numbers of a vector (`chosen`); `NameMap.OrderOf` must learn the second order.

### 4.5 A sliding window

- Without saving memory: one more input `ranges_local` [tokens, 2], set in `GenerationScheduler.FillInputs`:
  `first = slot * Context + max(0, p + 1 - W)`, `count = min(p + 1, W)`. `GenerationInputs`, `LanguageGraph` and `GenerationModel.InputsFor` get the field. Cache, copying and cutting back stay right, because all rows are kept. `AttentionStep` groups rows of equal count, so the CPU is fine.
- **Speed on the card:** `KeyChoice.IsShared` takes `attention_shared` only when at least four rows on average have the same `first`. Behind the window every row has its own, so the prompt goes through the slower shader `attention`. That one made a prompt step spend 245 of 567 ms in attention before the shared one existed [r]. Both must give the same bits. Measure; a cure is a shared start with a mask in the shader [i].
- With a ring of `W + largest run` rows a beginning is usable only while its last W rows are there, and `cacheRows` differs by layer. Both `KeyValueCache.Take` and `GenerationModel.CopyRows` would have to know. Sizes in `gemma3.md` section 2: it matters for 12B, hardly for 4B.
- The ring also makes `first + count` wrap. `Attention` can take a `Table` for that, which the translator already uses.

### 4.6 A state beside keys and values

Today `GenerationModel` makes each state with `CacheRows = Sequences * ContextLength` rows, one row for each token. A recurrent state is one row for each text:

| State of a linear layer | Columns, 4B | Type |
|---|---|---|
| `S`, `Hv * 128 * 128` | 524,288 (2 MiB) | F32 |
| last 3 inputs of the convolution, `3 * C` | 24,576 | F32 |

- `StateRequest(Name, Type, Rows, Columns)` has no upper bound on columns in `GraphBuilder.State` or the backends, so such rows are possible.
- `LanguageStates` has to say of each state whether its rows belong to tokens or to texts, and `GenerationModel.CopyRows`, which copies `count` rows at `slot * ContextLength` of **every** state, has to treat them differently.
- **There is no call to clear a state.** `CreateState` gives zeros, once. Ways [i]: one more row that is never written, copied onto the slot with `CopyRows`; or a flag of each text in the graph's inputs that says "begin with zeros". The first needs no backend change.
- **Saved copies** can be further rows of the same state, copied with `CopyRows` (works on both backends, on Vulkan in the card's memory). 4B: 50 MiB each. There is no call to read a state into main memory; llama.cpp keeps its copies there.
- New inputs: for each row of the step the number of its text, and for each text its first row and its count, as `ranges` already has the form for. Rows of one text lie side by side and in order in a step (`FillInputs`).
- New nodes [i]: a convolution with its state (or `SelectRows` over stored inputs) and the recurrence (section 2.2 of `qwen35.md`). Softplus, sigmoid, L2 norm and the final norm with one weight of 128 columns (`Normalize` with `Width` 128 does this already, `eps` inside the root) are either functions of their own or parts of that one node. Put `exp(g)`, `beta`, q, k, v in as operands and keep the node small.

### 4.7 A pooled output

- **From a language model** (Qwen3-Embedding, EmbeddingGemma): the same graph, ended after `dec.output_norm`, without the product `output`. Last-token pooling = `choice` names the last row of each text, and `Logits` becomes those rows. Then no cache is needed either: the keys can be results of the same run, which `Attention` allows. Mean pooling: all rows to the host, or a node for the mean.
- `LanguageNeeds` always asks for `output.weight`; a file without `lm_head` and without the tie would fail. EmbeddingGemma sees both directions (`use_bidirectional_attention`): `ranges` = the whole text.
- **From an encoder**: `EncoderFamily` takes only `ForSequenceClassification`, `ForTokenClassification` and GECToR with a prefix `bert.` or `roberta.`, and asks for two labels. `BertModel`, `RobertaModel`, `XLMRobertaModel` have neither head nor, often, prefix. Needs a new `HeadKind` and names. `TransformerBuilder.Reader` ends with `SelectRows("chosen")` before the head, which is right for the first token.
- `EncoderRunner.ReadTextsAsync` cuts a long text into windows (`TextWindows.Cut`, 32 shared words) and averages **probabilities**. Nothing says that averaging vectors is right; a policy is needed (cut off, or refuse).
- `ModelFolder.ReadFile(name)` takes plain names only. `1_Pooling/config.json`, `2_Dense/model.safetensors` cannot be read today. `modules.json` and `config_sentence_transformers.json` can. Keep the check against paths that leave the folder.
- GGUF `<family>.pooling_type` is not read. GGUF tokenizers `bert` and `t5` are refused, so GGUF files of BERT embedders do not load.
- Public form to follow: `TextClassifier.Load(path, Action<ModelLoadOptions>?)`, an async call over a list, `Info`, `Device`, `Dispose`; internally `EncoderModel` (at most 64 texts a step), `EncoderQueue`, `EncoderRunner`.
- The interface exists: `IEmbeddingClient.EmbedAsync(IReadOnlyList<string>, EmbeddingOptions?, CancellationToken) -> LlmResult<EmbeddingBatch>`; `EmbeddingOptions` has `Model` and `Dimensions`; `EmbeddingBatch(Vectors, Usage)`. It has no field for "query or document", which many models need as a prefix.
- `StoredModel.MadeForOther()` names the right class when a model is loaded with the wrong one. Add the new class there and in `RequireLanguage`.

### 4.8 Tool calls

| Place | Today | Needed |
|---|---|---|
| `LocalChatClient.FindUnsupported` | refuses tools, tool choice `required` and `tool`, tool call and result parts: "A model of this process does not take ..." | pass them on |
| `LocalChatClient.ToMessages` | role and text only; drops reasoning | calls, results, reasoning of the same turn (Qwen3.5 keeps it within a tool loop) |
| `ChatTemplate.Render` | `tools = null`; messages have `role`, `content` | `tools`, `tool_calls`, `name`, `tool_call_id`, `reasoning_content` |
| `TemplateMessage(Role, Content)`, `TemplateInput` | | new fields |
| Template values | null, bool, long, text, list, map | **no fractions**: a schema with `0.5` cannot be a value |
| Template language | no `loop.index`, `loop.length`; no for-else, no `raw`, no set blocks | compare with `qwen35.md` 8.5 and the files of the other notes |
| `tojson` | whole result untrusted when one text in it is a message's | tool texts from callers are `MarkedText.FromMessage`, so this is right; the words must still give the same tokens |
| `AnswerWriter` | `skipsControl: true`; knows `<think>` and `</think>` and stop texts; `push(text, isReasoning)` | a third kind of output |
| `GenerationUpdate`, `GenerationResult`, `GenerationEnd` | no calls | calls, or text that the chat client reads |
| `LocalChatClient.ToResponse` | never `ChatFinishReason.ToolCalls` | `ChatSession` runs tools **only** for that reason; a call with another reason is `InvalidResponse` |
| Constraint | `OutputConstraint` holds from the end of the reasoning to the end of the answer | free text first, then the grammar from a mark on; Qwen3.5 also needs its own form (XML-like, not JSON) |
| `TokenTrie` | leaves control tokens out | a grammar cannot write a mark that is a control token |

- In Qwen3.5 `<tool_call>` (248058) is user-defined, not control, so it stays in the text and a grammar sees its bytes. FunctionGemma's marks are user-defined in GGUF, hence **found in callers' text**: make them control when loading.
- Ids of calls: the local client must make them. `ChatRequests.Validate` wants one result for each call, in order. Names fit `^[a-zA-Z0-9_-]{1,64}$`. `ToolCallPart.Arguments` is JSON text; invalid JSON gives an error result to the model, not an exception.
- `JsonRules` (`Object`, `List`, `Literal`, `Pattern`, `Add`, `Build`) can wrap a schema in fixed texts. Limits: 10,000 elements, 64 levels; `LocalChatClient` keeps 32 constraints.

### 4.9 Tokenizers

- GGUF `pre` names known in `GgufTokenizer`: gpt-2, qwen2, smollm, hunyuan-dense, llama-bpe, llama3, llama-v3. **Add `qwen35`.** NFC only for qwen2 today; `tokenizer.ggml.normalizer.nfc` is not read.
- `WordPatterns` has one hand-written matcher for each known expression. Qwen3.5's (`[\p{L}\p{M}]+`, marks left out of punctuation) needs its own, a row in `WordPatterns.Find`, and a comparison with the real tokenizer.
- Gemma GGUF: model `llama` with scores exists; `ReadSentencePieces` does not read `pre`, so `default` is no obstacle. `tokenizer.json`: `Split` with a **String** pattern and `MergedWithPrevious` is refused; accept exactly the one that does nothing (`gemma3.md` section 5).
- User-defined tokens (type 4) are found in any text and stay visible; control tokens (type 3) are found only in trusted ranges.

## 5. What assumes that a text can be cut back, copied or read again

| # | Place | Assumption | Breaks for a recurrent state because |
|---|---|---|---|
| 1 | `KeyValueCache.Take`, `best == taken` | `CollectionsMarshal.SetCount(taken.Tokens, shared)`: shorten the list and go on | the state holds the later tokens |
| 2 | same, other slot | `copy(best, taken, shared)`: the first `shared` tokens of a slot, **also of a busy one** | only the state at its end can be copied |
| 3 | same | `prompt[..^1]`: an equal prompt is cut by one token | needs a state one token earlier |
| 4 | same | an empty slot is ready to use | the old state must be cleared |
| 5 | `GenerationModel.CopyRows` | each state has rows of tokens at `slot * ContextLength` | one row for each text |
| 6 | `GenerationScheduler.Step` with `SharedStep.Run` | after `NotFiniteNumberException` the halves run again; "they have to be as before", which holds because rows of the cache are written again | the failed run has already moved the state on |
| 7 | `GenerationScheduler.End` | after a failure `Slot.Tokens.Clear()` is enough | see 4 |
| 8 | `Vulkan` and `Cpu` plans | rows of a step need nothing of each other, except through `StoreRows` before `Attention` | rows of one text must go in order |
| 9 | `GeneratedText.Unread` | the last written token is not read when an answer ends | harmless; the next turn reads it |
| 10 | `GenerationModel.Load`, `Fit`, `ReloadingModel` | a lost device: states are made anew and every text is failed or read again from its tokens | stays right as long as nothing but tokens is kept |

Notes for the design [i]:
- For 1 to 3: a slot keeps "positions at which the state is saved". A beginning may be used up to the largest saved position that is not longer than the common part. `qwen35.md` 6.5 says where to save: just before the generation prompt, because the template rewrites the last answer.
- `LeastShared = 16` (a shorter beginning is not used) may be too small when a copy costs 50 MiB.
- For 6: give each text two rows in the state, read one and write the other, and change over in `MarkRead`. Then a failed run leaves the old one. It doubles the memory, and saved copies can use the same rows.
- A prompt is cut into pieces of at most 512 rows, 128 beside texts that are being written (`GenerationSizes.StepRows`, `PromptRows`). Pieces must not change the bits of the answer; the tests below hold that.
- Window models without a ring need none of this.

Tests that hold the present behaviour: `T/Running/KeyValueCacheTests` (4 tests); `T/Running/GenerationRunnerTests`: `A_text_has_the_same_answer_alone_and_among_seven_others`, `Beginnings_are_used_again_and_change_nothing`, `A_beginning_of_a_text_that_runs_is_copied`, `A_text_that_fails_a_step_leaves_the_others_of_it_alone`, and the lost device. New families should run through the same four.
`T/Running/ScriptedLanguage.cs` (`ScriptedBackend`, `WatchedBackend`, `TinyLanguage`) knows the inputs by the names ids, targets, choice, ranges, positions, asserts `count - 1 == position`, and follows only the first state. New inputs need an edit there.

Rule of the module (`I/CLAUDE.md`): sharing a step must not change an answer, bit for bit.

## 6. How things are made and checked

### 6.1 Golden data

- `tools/inference/golden.py [--out DIR] [--check] [decoders|encoders|marian]`, which needs a venv with the pinned packages. `/root/.cache/darkraise-models/venv` **has neither torch nor transformers** (only ctranslate2, sentencepiece, numpy, sacrebleu), so the first golden task installs them, torch from `https://download.pytorch.org/whl/cpu`. Pinned: torch 2.16.0+cpu, **transformers 5.27.1**, numpy 2.6.0, safetensors 0.8.0, gguf 0.19.0, tokenizers 0.23.3, sentencepiece 0.2.3, onnx 1.24.0, onnxruntime 1.32.0, ctranslate2 4.9.5. Tag v5.27.1 has Gemma 3 (`gemma3.md` read that tag) and `models/qwen3_5` (fetched from github.com/huggingface/transformers on 2027-01-01): its configuration file is equal to the one of the commit that `qwen35.md` read; in the part of the differences that was looked at, the network file differs only in names and in what is kept for rolling back.
- Decoders: `DECODER_SHAPE` = vocabulary 96, width 48, feed-forward 64, 3 layers, 6 heads, 2 key-value heads, head width 12, 128 positions; `DECODER_LENGTHS` (40, 17, 1). `DECODER_MODELS` has one row for each model; weights from `scatter_decoder` with seeds from 60 on in the order of the rows, so **append, never insert**.
- `decoder_rows` takes rows of each layer with hooks and compares with float64 (`STABLE` 2e-5). `decoder_controls` leaves out one term of the network at a time and demands that logits move by more than `VISIBLE` 2e-3. That is the guard against a term that no test sees: for Gemma add the second base, the window, each new norm, the scale, the tanh form; for Qwen3.5 the gate, the decay, the convolution, the head order.
- `write_decoder_gguf` writes the GGUF twin by hand and must learn each new key and change of a tensor (`+ 1`; for Qwen3.5 value heads grouped -> tiled, which shows only when Hk != Hv).
- New models need their own shape: a window well below 40, at least two kinds of layers (Gemma's pattern of 6 has to be set by `layer_types`), and for Qwen3.5 one full-attention layer among linear ones.
- Output: `tests/assets/verification/conformance/inference/decoders`: for each model `config.json`, `model.safetensors`, a `.gguf`, and for **all models together** `cases.json`, `expected.f32`, `expected.json`. Never edited by hand.
- Size: decoders 3,025,638 bytes, encoders 753,836, marian 4,256,541; together 8,036,015 of `LARGEST_CORPUS` 12,000,000 (`tools/tests/test_inference_tools.py`). Left: 3,963,985. One decoder costs about 250 to 520 KB with both files and 135 KB of expected rows.
- The same test file fixes the list of model ids, the number of controls of each (`{"qwen2": 4, "qwen3": 5, "hunyuan": 5}`, else 3), lengths, shapes and the families.
- Git LFS; `tests/assets/verification/register.json` asset `conformance.inference` (its provenance names models and versions); `tests/assets/verification/conformance/README.md`, "Inference corpus".
- Tolerances: 1e-4 on the CPU, 1e-3 on the card. Never widened for a new model.

### 6.2 Tests of a family

`T/Architectures/DecoderFamilyTests`: theory data `Models` (id x folder or GGUF); `A_setting_that_does_not_fit_is_named`; `StrangeGgufs`, which today asserts that **`gemma3` is refused** ("is a 'gemma3'. Supported in this form are 'hunyuan-dense', 'llama', 'qwen2' and 'qwen3'."); `A_text_is_no_longer_than_the_window_of_a_token`; both forms of a model give the same spec. `DecoderCorpus.DecoderRunner` (3 slots of 96 rows, 64 tokens a run) fills the inputs itself. `VulkanDecoderTests` uses the same list.

### 6.3 Published models

- `tools/inference/models.py list | fetch <set> [--to DIR]`. Sets: marian, encoders, decoders, templates, ngrams, tokenizers. `Model(folder, repository, revision of 40 hex digits, prefix, licence, files {name: (size, sha256)}, host)`. Keeps 1 GiB of disk free. The set decoders is about 3.4 GB [r].
- Tests with `Category=ModelFiles` read `DARKRAISE_INFERENCE_MODELS` and are skipped without it: `Architectures/PublishedDecodersTests` (greedy ids of transformers; card against CPU for 64 tokens on 5 prompts), `Models/PublishedModelsTests` (ids of llama.cpp b13865, typed answers), `Tokenization/PublishedTokenizersTests`, templates.
- Repositories behind a login are replaced by an open copy; Gemma: `ggml-org` or `unsloth`.
- Host: 11 GB of disk free on 2027-01-01. A program under the 6 GB cap may use about 2.7 GB for a model: Qwen3-4B Q4_K_M (2.9 GiB) was refused [r]. So on the CPU Gemma 3 270M and 1B, Qwen3.5 0.8B and 2B; 4B and 9B only on the card.
- On the card with 8-bit rounded rows, greedy ids differ from the CPU in about 8 of 320 tokens; with floats they are equal [r]. Word the acceptance so (owner decision 2027-01-01).

### 6.4 Shaders

- `tools/inference/shaders.py build | check`, with glslangValidator 15.2.0 and SPIRV-Tools v2025.1 (both in `/usr/bin` here), target vulkan1.3. Variants are lines `// module name: MACRO ...` in the source. `check` compares SHA-256 of the sources.
- `I/Vulkan/Shaders/shaders.bin`: 144,075 bytes of at most **200,000** (`T/Vulkan/ShaderModulesTests.cs`); 23 sources, 32 modules, 452,498 bytes unpacked. About 55 KB left. Unpacked sizes: elementwise 3.9 KB, normalize 7.9, rotate 9.5, attention 20.6, products 16 to 39.
- A function in `functions.glsl` rebuilds every module that includes it.
- It is one binary file: two branches that change shaders cannot be merged. Build again after the rebase.
- Run `Inference/Vulkan` tests with `VK_INSTANCE_LAYERS=VK_LAYER_KHRONOS_validation` after a change of a plan or shader; `DARKRAISE_VULKAN_REQUIRE=1` makes a missing card an error. CI job `inference-vulkan` uses lavapipe with synchronization validation, 6 minutes for the step, `--minimum-expected-tests 190`. Lavapipe has no fast 8-bit products, so those shaders run on a real card only.

### 6.5 Native checks

- `tests/Darkraise.AotTests/Modules/InferenceChecks.<Part>.cs`, registered in `InferenceChecks.cs` as `checks.Add(new("Inference/<Part>", "a sentence", Method))`; kernels in `SimdChecks.Inference.cs`. `InferenceChecks.Models` builds a GGUF with a tokenizer from a tiny corpus model.
- The count stands in `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs:227`, `.github/workflows/portable-tests.yml:565,586`, `ci.yml:1082,1098` and `tests/Darkraise.AotTests/README.md:83`. All say 455; the registry holds more than 500 [r], and INF-25 is to set them right. Modules are listed in `tests/Darkraise.Acceptance.Tests/Aot/aot-matrix.acceptance.cs`.
- Publish under 6 GB: `-c Release -r linux-x64 -m:2 -p:IlcSingleThreaded=true -p:IlcInstructionSet=x86-64-v3`, with `DOTNET_GCConserveMemory=8 DOTNET_GCHeapHardLimitPercent=5C DOTNET_gcConcurrent=0`.

### 6.6 Fuzz targets

`tests/Darkraise.Imaging.Testing/Fuzzing/InferenceFilesTarget.cs` (12 forms: containers, then folders with `config.json`, `generation_config.json`, `tokenizer_config.json` and three more) and `InferenceTextTarget.cs` (9 forms: tokenizers, Template, Schema, Arpa, Xhtml, Markers), limits in `InferenceInput.cs`. The first byte modulo the number of forms chooses the form, so **a new form changes the meaning of every stored input**; append it and write the seeds again. Seeds come from `Seeds()` into `tests/assets/verification/fuzz/inference-{files,text}`; `InferenceFuzzTargetTests` compares them and tries 40 damaged copies of each.
New surface: the nested settings and layer lists (reached by the folder forms with new seeds), tool values in `Template` (today messages only), and the reader of tool calls, which reads what a model wrote.

### 6.7 Speed

- `darklm bench MODEL FILE --rounds N --max-tokens N` (`samples/Darkraise.Inference.Cli/BenchCommand.cs`) gives JSON with `promptTokensPerSecond`, `answerTokensPerSecond`; each round has a prefix, so the prompt is read again. Published natively for x86-64-v3, on a quiet machine (`handoff/quiet`), best of five, llama-bench directly before.
- There is **no script** that compares with llama.cpp; `compare.py speed|quality|terms` is for the Marian translator and CTranslate2. CI measures nothing.
- Numbers for Qwen3-1.7B Q4_K_M [r]:

| | darklm t/s | llama.cpp b13865 t/s | Gate |
|---|---|---|---|
| CPU writing, 4 threads | 33.9 to 40.5 | 36.1 to 42.7 | 75 % |
| CPU prompt of 256, 8 threads | 395 to 510 | 380 to 470 | 55 % |
| RTX 2060 writing | 139.8 to 142.2 | 171.9 to 175.4 | 70 % |
| RTX 2060 prompt of 512 | 1,597 to 1,623 | 1,951 to 2,000 | 75 % |

- `milestone-c.md`, which the design links, was never committed; the numbers are in `handoff/RESULTS.md` and design section 21. b13865 may be too old for `qwen35`; llama.cpp corrected its epsilon on 2026-09-06 (`qwen35.md`).

### 6.8 Other duties

Each README block marked csharp is a test in `InferenceDocumentationTests`: change both. Format with the standalone `csharpier`. Warnings are errors. No model text in logs or exceptions. Files are untrusted: only `FileFormatException` kinds and `IOException`.

## 7. Files that many tasks touch

**Give to the first or last task alone:** `src/Darkraise/Darkraise.csproj`, `Darkraise Framework.slnx`, `CheckRegistry.cs`, `SimdGuard*.cs`, the check counts, `register.json`, `.gitattributes`, the workflows, `THIRD-PARTY-NOTICES.md` (texts of templates or test data from Gemma: see its terms), `CHANGELOG.md`, `I/README.md` (tables of classes, models, files; "Not there" names tools), `I/CLAUDE.md`, `src/Darkraise/CLAUDE.md`, `src/Darkraise/README.md`, `README.md`, `tests/CLAUDE.md`, `docs/guides/{commands,projects,samples,ci}.md`.

**Collisions between tasks of this epic:**

| File | Who wants it | Way out [i] |
|---|---|---|
| `shaders.bin` | tanh GELU, recurrent nodes, window attention | one task at a time changes shaders |
| decoders' `cases.json`, `expected.*`, `golden.py`, `test_inference_tools.py` | Gemma, Qwen3.5, embedders | embedders get a set of their own; Gemma before Qwen3.5 |
| `TransformerBuilder.Language.cs`, `TransformerSpec.cs`, `DecoderFamily.cs`, `ModelConfig*.cs`, `StoredModel.cs` | all families, pooled output | a first task makes the list of layers, `text_config`, nested rotation and the two ranges; families follow |
| `GenerationScheduler`, `GenerationModel`, `KeyValueCache`, `ScriptedLanguage.cs` | window, recurrent state | one after the other |
| `GraphNode`, `GraphBuilder`, `CpuPlanBuilder`, `CpuKernels`, `PlanCompiler`, `PlainMachine` | every node | one task for the shared function and node work |
| `ChatTemplate`, `AnswerWriter`, `LocalChatClient`, `Constraints` | tool calls | one lane; touches none of the above |
| `models.py`, `Published*Tests` | every family | small; rebase |

The last epic had waves of at most three tasks and never two in one folder (design section 23).

Order that follows [i]: (1) shared ground of specs, settings and functions; (2) Gemma 3, beside it tool calls in templates and chat, and tokenizers; (3) embeddings; (4) states of texts in the scheduler, with a scripted backend; (5) the recurrent nodes on the CPU, then Vulkan; (6) Qwen3.5 and its tool form; (7) closing.

## 8. Unknown

- Speed of `attention` (one range for each row) for prompts longer than a window, on the card.
- Whether a container refuses a file for the type of a weight that nobody asks for.
- Whether llama.cpp b13865 runs `qwen35`, and which build serves as the reference.
- Behaviour on AMD, Intel, Arm and Windows: nothing of this engine ran there [r].
- The check count after INF-25.
