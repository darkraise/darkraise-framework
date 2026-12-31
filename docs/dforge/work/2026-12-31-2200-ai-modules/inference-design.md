# Design: `Darkraise.Inference` and `Darkraise.Inference.Vulkan`

Written 2026-12-31 for branch `feat/llm-client` of `/root/darkraise-framework-ai`. It builds on the three files in `research/`, which are
not repeated, and on the client design beside it, `llm-client-design.md` (**[L]**): **[R]** = `research/repository.md`, **[M]** = `research/models-and-tokenizers.md`, **[C]** = `research/compute-backends.md`, with
section numbers. Marks: **measured** (run on this host by the named file, or in section 21 here), **inference**, **Unknown**.

Contents: 1 Result for the user. 2 Goals and limits. 3 Decisions. 4 Layout and dependencies. 5 Public API. 6 Graph and backend interface.
7 CPU backend. 8 Vulkan backend. 9 Model files. 10 Tokenizers. 11 Chat templates. 12 Architectures. 13 Running: cache, batches, sampling, beams.
14 Constrained output. 15 Classification and tagging. 16 n-gram models. 17 Quantization and conversion. 18 Evaluation. 19 Translation and proofreading.
20 Errors, limits, threads, NativeAOT. 21 Performance. 22 Tests. 23 Documents and shared files. 24 Order and tasks. 25 Risks and unknowns.

## 1. Result for the user

One prompt on the CPU, no other file needed:

```csharp
using LanguageModel model = LanguageModel.Load("Qwen3-1.7B-Q4_K_M.gguf");
Console.WriteLine((await model.AskAsync("Why is the sky blue?")).Text);
```

The same on the GPU, with the package `Darkraise.Inference.Vulkan`:

```csharp
using LanguageModel model = LanguageModel.Load("Qwen3-1.7B-Q4_K_M.gguf", o => o.UseVulkan());
```

Game text, many lines at a time, with placeholders and a glossary kept:

```csharp
using LanguageModel model = LanguageModel.Load("Hy-MT3-1.8B-Q4_K_M.gguf", o =>
{
    o.UseVulkan();
    o.MaxSequences = 32;
    o.ContextLength = 2048;   // 32 x 2048 tokens of cache are 4 GiB; the default of 4096 would take 8
});
var translator = new ChatTranslator(model.AsChatClient(), new ChatTranslatorOptions
{
    Prompt = TranslationPrompts.HunYuan,
    ProtectedText = QuestTokens.Pattern,
    Glossary = [new("космический рейнджер", "space ranger") { Stem = "рейнджер" }],
});
QuestTranslation quest = await new QuestTranslator(translator).TranslateAsync(File.ReadAllBytes("quest.qmm"));
```

A hosted model takes the place of `model.AsChatClient()` without another change but the prompt, because both are the `IChatClient` of `Darkraise.Llm`.

## 2. Goals and limits

**In scope.** Everything the owner listed: decoder language models, translation encoder-decoders, encoder classifiers and taggers, n-gram models;
loading, quantizing, converting, running, batching and evaluating them; the managed CPU backend and the Vulkan backend in this epic.

**Out of scope, with the reason.**

| Left out | Why |
|---|---|
| Training, fine-tuning, LoRA | the owner's decision. Section 6.4 says what keeps it possible |
| Qwen4 and mixture-of-experts, Phi-4-mini, Ministral 3 | no use of the owner needs them; each needs mechanisms nothing else uses ([M] 1.2) |
| Images, audio, tool calls on local models | no use needs them; the local chat client answers with a clear error |
| Cooperative matrix shaders | they do not speed up generation ([C] 3); prefill reaches the target without them |
| Vulkan on macOS | no system driver and an open MoltenVK defect ([C] 8); the CPU backend serves macOS |
| Multi-GPU, splitting one model between CPU and GPU | the recommended models fit in 12 GB |
| Writing GGUF files for llama.cpp | GGUF files of every decoder named here are published, by the maker or by `ggml-org` and `unsloth` (`Qwen/Qwen3-1.7B-GGUF` itself has Q8_0 alone); `WeightType` changes the type while loading |
| A model downloader | `curl` and a browser do it; the README lists the exact files. It would also tie `Inference` to `Net` |
| KenLM trie binaries, an importance matrix, GPTQ, IQ and 1- to 3-bit types | no use needs them |
| NFKC tables | no supported tokenizer asks for NFKC: Qwen and ModernBERT want NFC, BERT NFD, SentencePiece brings its own map ([M] 3.1). A `tokenizer.json` that names NFKC is refused by name |
| Speculative decoding, paged or shared cache cells | later speedups; the cache interface does not block them |

## 3. Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | **A recorded graph at operator level**, compiled by the backend to a plan, not eager operations | Vulkan records commands once and submits them for every token; empty submits cost 11-20 us (measured, [C] 4.3), so hundreds of eager operators a token would cost more than the arithmetic. A plan lets each backend place scratch memory and fuse. The CPU backend walks the same list. A recorded graph is also what reverse-mode differentiation needs later |
| D2 | **Batches are ragged: a flat list of rows**, each with its own key range. There is no padding and no mask matrix | one attention operator then serves decoders, encoders, cross attention, sliding windows and batches of unequal lengths; prompt chunks and generation steps can share a batch |
| D3 | **One packed layout of 16 rows for every vector width** | measured (section 21): the same layout gives 109, 95 and 42 GMAC/s at 512, 256 and 128 bits on one thread, and **bit-equal results at every width**, because each output row is its own lane. One packer, one set of tests |
| D4 | Quantized products multiply, then add; they never use FMA. Float products may use FMA and are compared within a tolerance | the first are then equal bit for bit on every processor. FMA doubles the speed of float products and nothing depends on their last bit |
| D5 | Three packed layouts: 4-bit (Q4_K), 6-bit (Q6_K), and general 8-bit (Q8_0, Q5_K, Q4_0). Q4_1, Q5_0 and Q5_1 become Q8_0 in the loader, for both backends | exact for the types that decide memory traffic; one kernel for the rest at up to twice their size. The three converted types appear only as fallbacks for rows that are no multiple of 256; for weights spread around zero the added error is about 1/16 of their own step |
| D6 | The module has its own processor probe, `CpuTier` with 512 bits; `SimdWidth` of the library stays | the `Remote` module set the precedent (`KernelAcceleration`); widening the library's enum would touch every kernel and check in it |
| D7 | The backend interface is public and `[Experimental("DRINFER001")]`; core grants no internals to the Vulkan project | `Darkraise.csproj` grants internals to test programs only. Two packages tied by internals break on any version difference. The attribute keeps the shape free to change. `TensorType` and `ComputeDevice` stand in the root namespace **without** the attribute, because ordinary callers use them and the attribute is an error at each use (compiled) |
| D8 | Vulkan 1.3 is the minimum. Without a device the model runs on the CPU, unless the caller requires the GPU; `LanguageModel.Device` always says what runs. **The loader in core makes this choice**, since the Vulkan project cannot make the internal CPU backend | the features needed are guaranteed there ([C] 3), and a missing driver is an ordinary state |
| D9 | GLSL compiled by a script to committed SPIR-V, with a manifest of source hashes | [C] 5; llama.cpp's run-time compilation costs 23 s |
| D10 | lavapipe proves the Vulkan backend in CI; the real GPU is checked on this host | measured: it runs the prototype correctly ([C] 8) |
| D11 | Weights are packed at load. A model that would not fit is used from the mapped file (`WeightMode.Auto`) | packed 16-row products are 3 to 5 times faster than row products (measured, [C] 2.4). A packed cache file is not built: threaded packing should read faster than the disk delivers |
| D12 | One reader interface over GGUF, safetensors, PyTorch `.bin` and ONNX initializers; one canonical set of tensor names | the names differ by container, the models do not. `.bin` is needed for opus-mt-ru-en, M2M100 and DeBERTa-v3, ONNX for the GECToR models. Neither executes anything |
| D13 | Our converter writes GGUF with `general.architecture = "darkraise"` and the model's own small files inside | one file, read by the same code as a folder; no invented metadata for three architectures no other program can run |
| D14 | The chat interface is `Darkraise.Llm.IChatClient` and the chat translator is `Darkraise.Translation.ChatTranslator`, both of [L]; proofreading is `Darkraise.Proofreading` | one interface and one translator for hosted and local models; nothing is built twice |
| D15 | `ITranslator` stays as it is and gets no batch form. **Calls that run at the same time share batches inside the engine** | its users outside this repository are Unknown. A caller runs lines in parallel, which is right for hosted models too, and the engine joins them (13.2) |
| D16 | The command-line program is a sample, `samples/Darkraise.Inference.Cli` (`darklm`) | converting, quantizing, building an n-gram model and measuring are one-off steps that were Python scripts, so a program is needed. The owner approved one new project under `src`; gate 2 counts only `src` |
| D17 | Loading throws `FileFormatException` types, as `TextRecognizer.Open` does; running returns results | the framework's rule and its precedent for files |
| D18 | Only tiny generated models are committed. Tests with real models run when a folder of them is named | licence, size and CI time ([M] 1.2) |
| D19 | KenLM is implemented from the format description in [M] 10, without reading its source | its licence is believed to be LGPL. `.arpa` and the probing binary are read, and the probing binary is also what we write, so no format of our own is needed |
| D20 | Qwen3.5 is the last task, off the critical path | it is the small current Qwen generation, but its recurrent layers serve nothing else here; Qwen3 covers the family until then |
| D21 | Two fuzz targets with a selector byte: `inference-files`, `inference-text` | each target costs an hour of a nightly sweep |

## 4. Layout and dependencies

### 4.1 Folders

```
src/Darkraise/Inference/                 namespace Darkraise.Inference: the public classes a user meets
  .editorconfig  README.md  CLAUDE.md
  LanguageModel.cs SequenceModel.cs TextClassifier.cs TokenTagger.cs GrammarTagger.cs
  ModelLoadOptions.cs GenerationOptions.cs GenerationResult.cs LocalModelInfo.cs LocalChatClient.cs TensorType.cs ComputeDevice.cs
  InferenceLimits.cs InferenceExceptions.cs InferenceRegistration.cs
  Compute/          .Compute        graph, nodes, IComputeBackend, IComputePlan (experimental)
  Cpu/              .Cpu            CpuBackend, CpuPlan, WorkerTeam, CpuTier, Packing, Kernels/  (all internal but CpuBackendOptions)
  Files/            .Files          IWeightContainer, Gguf, Safetensors, PyTorch, Onnx, ProtobufReader, ModelFolder
  Quantization/     .Quantization   block codecs, WeightQuantizer
  Tokenization/     .Tokenization   TextTokenizer, normalizers, scanners, Bpe, Unigram, WordPiece, decoders, TokenTrie
  Templates/        .Templates      ChatTemplate: lexer, parser, evaluator
  Architectures/    .Architectures  TransformerSpec, families, TransformerBuilder, NameMap
  Running/          .Running        KeyValueCache, SequenceRunner, GenerationScheduler, BeamSearch, Samplers
  Constraints/      .Constraints    Grammar, GrammarParser, JsonSchemaGrammar, GrammarMatcher
  NGrams/           .NGrams         NgramModel, NgramModelBuilder, NgramOptions
  Evaluation/       .Evaluation     TranslationScores, TaggingScores, Perplexity
  Conversion/       .Conversion     ModelConverter
  Translation/      .Translation    SequenceTranslator (Marian, M2M100, T5 as ITranslator), TranslationPrompts
src/Darkraise/IO/                        + MappedFile (internal, read-only)
src/Darkraise/Llm/                       the chat interface; owned by [L] (4.3)
src/Darkraise/Translation/               + TranslationChecks; ChatTranslator and its options are owned by [L]
src/Darkraise/Games/SpaceRanger/Translation/   QuestTokens, QuestTranslator
src/Darkraise/Proofreading/              Proofreader, checks, EpubProofreader
src/Darkraise/Documents/Epub/            + EpubTextMap, EpubPackageEditor.ReplaceDocumentsAsync
src/Darkraise/Text/                      + WordDiff (internal), Unicode/Normalization.cs (internal)
src/Darkraise.Inference.Vulkan/          VulkanBackend, VulkanOptions, VulkanDevices, UseVulkan; Native/ Device/ Plans/ Shaders/
samples/Darkraise.Inference.Cli/         darklm
tests/Darkraise.Core.Tests/{Inference,Translation,Proofreading}/    module tests, on Darkraise.Testing
tests/Darkraise.Inference.Vulkan.Tests/  on Darkraise.Testing
tools/inference/                         golden.py, models.py, shaders.py, vulkan_api.py, compare.py (developer tools only)
```

### 4.2 Direction of dependencies

All folders may use the plain types of the root namespace (`TensorType`, limits, exceptions, options, results) and `Darkraise.IO`.
`Compute`, `Files`, `Quantization`, `Tokenization`, `Templates`, `Constraints`, `NGrams`, `Evaluation` do not name each other, except:
`Tokenization` uses `Files` (a tokenizer is opened from a GGUF file, a folder or a protobuf), and `Constraints` uses `Tokenization.TokenTrie`.
`Cpu` uses `Compute` and `Quantization`. `Architectures` uses `Compute`, `Files` and `Quantization`. `Conversion` uses `Files`, `Quantization` and `Architectures`; it spreads its work with
`CancellableParallel`, not with the CPU backend's team. `Running` uses all of them but `Cpu` and `Conversion`; only the loader in the root namespace names `Cpu`. `Darkraise.Proofreading` names `Darkraise.Llm`, `Inference` and `Documents.Epub`. **`Inference` names of `Darkraise.Llm` only the namespace itself, never a provider's, and never `Darkraise.Net`**, so `-p:WithoutNet=true` still builds; [L] 3.1 promises the same from its side.
`InferenceLayeringTests` (xUnit, `tests/Darkraise.Tests/Inference`, with `IlTypeReferences`) holds these lines.

### 4.3 The chat interface

`LocalChatClient` (internal, from `AsChatClient()`) implements `Darkraise.Llm.IChatClient` by the rules of [L] 5. It validates with `ChatRequests.Validate`, and `CompleteAsync` reads `StreamAsync` to its end with `ChatUpdates.ReadResponseAsync` ([L] 4.5), both internal to core.
`Provider` is `local`, `Model` is `LocalModelInfo.Name`; disposing the client does not dispose the model. `Headers` is empty and `Raw` is null.

| Of `ChatRequest` | Here |
|---|---|
| `System`, text parts | the chat template's messages; a family without a system role gets the text before the first user message, as its template does, or the template's own error |
| `MaxOutputTokens`, `Temperature`, `TopP`, `TopK`, `MinP`, `RepetitionPenalty`, `Seed`, `StopSequences` | the members of `GenerationOptions`; a seed is folded to 32 bits |
| `Reasoning` | `None` gives `Thinking = false`, any level `true`; a level on a model without the switch gives a warning |
| `OutputFormat` | `OutputConstraint.FromJsonSchema(Schema)`; the schema is not repeated in the prompt. An unsupported keyword is `Unsupported` |
| `PromptCache`, `ShowReasoning`, `ParallelToolCalls` | nothing to do: beginnings are always reused, reasoning is always shown |
| `Tools`, a `ToolChoice` that demands a call, `FilePart`, tool messages, `ProviderPart`, `ExtraBody` | `LlmErrorKind.Unsupported` |
| another `Model` than its own | `LlmErrorKind.NotFound` |

| End here | There |
|---|---|
| `Complete`, `StopText` | `ChatFinishReason.Stop` |
| `TokenLimit`, `ContextFull` | `Length` |
| prompt longer than the context | `LlmErrorKind.ContextTooLong` |
| the template refuses the messages | `InvalidRequest` with the template's words |
| device lost | `ServerError`, which is transient: the next request loads again (section 20) |
| `PromptTokens`, `CachedTokens`, `AnswerTokens` | `InputTokens`, `CacheReadTokens`, `OutputTokens`; reasoning is counted in the last |

`GenerationResult` therefore has an internal `Failure` kind beside its public `Error` text.

## 5. Public API

**Compiled** on 2026-12-31 with core's settings (warnings as errors, `latest-recommended`, `IsAotCompatible`): the interfaces of 6.4, `UseBackend` called from a second project and used from a third, and most types of 5.1 to 5.5 and 19 with some members left out. Not compiled: the nodes of 6.2, the internal types, and everything with its documentation; INF-01 does that first. The trial gave three rules for INF-01:
the enumerations with GGUF's names (`TensorType`, `WeightPreset`) need a `SuppressMessage` for CA1707; code of core that uses the experimental types needs `dotnet_diagnostic.DRINFER001.severity = none` in the folder's `.editorconfig`, and the Vulkan project and its tests a `NoWarn`;
a record cannot hold function pointers (CS8908). XML summaries are part of the signature here; `CS1591` is an error in the folder.

### 5.1 Language models

```csharp
namespace Darkraise.Inference;

/// <summary>A decoder language model, loaded and ready. Several threads may use one at the same time; their requests share batches.</summary>
public sealed class LanguageModel : IDisposable
{
    /// <summary>Loads a GGUF file, or a folder with <c>config.json</c>, weights and tokenizer files.</summary>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="ComputeDeviceException">The caller requires a device that is missing or too small.</exception>
    public static LanguageModel Load(string path, Action<ModelLoadOptions>? configure = null);

    /// <summary>The same without blocking the caller, with progress and an end.</summary>
    public static Task<LanguageModel> LoadAsync(string path, Action<ModelLoadOptions>? configure = null,
        IProgress<ModelLoadProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>What the files say about the model.</summary>
    public LocalModelInfo Info { get; }
    /// <summary>What the model runs on, and why it is not the device asked for.</summary>
    public ComputeDevice Device { get; }
    /// <summary>The model's tokenizer.</summary>
    public TextTokenizer Tokenizer { get; }

    /// <summary>Answers one user message, written through the model's chat template.</summary>
    public Task<GenerationResult> AskAsync(string message, GenerationOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Continues a text as it is, without a template. Special tokens in it stay text.</summary>
    public Task<GenerationResult> ContinueAsync(string text, GenerationOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>The same, piece by piece. The last update holds the whole result.</summary>
    public IAsyncEnumerable<GenerationUpdate> StreamAsync(string text, GenerationOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>How likely the model finds a text: for perplexity and for ranking.</summary>
    public Task<TextScore> ScoreAsync(string text, string? context = null, CancellationToken cancellationToken = default);
    /// <summary>The model behind the interface that the hosted providers have. Disposing the client leaves the model alone.</summary>
    public IChatClient AsChatClient();
    public void Dispose();
}

/// <summary>How a model is loaded.</summary>
public sealed class ModelLoadOptions
{
    /// <summary>The tokens one sequence may have, prompt and answer. The default is the model's own limit, at most 4096, or 512 for a <see cref="SequenceModel"/>.</summary>
    public int? ContextLength { get; set; }
    /// <summary>
    /// The texts that run at the same time. The cache is reserved for all of them, each with <see cref="ContextLength"/> tokens. The default is 4 for
    /// a <see cref="LanguageModel"/> and 32 for a <see cref="SequenceModel"/>; the beams of a text do not count.
    /// </summary>
    public int? MaxSequences { get; set; }
    /// <summary>The tokens of the largest batch. The default is 512 for a <see cref="LanguageModel"/> and 4096 for models that read whole texts at once.</summary>
    public int? MaxBatchRows { get; set; }
    /// <summary>Stores the weights of products in another type while loading, such as <see cref="TensorType.Q8_0"/>; null keeps the file's.</summary>
    public TensorType? WeightType { get; set; }
    /// <summary>Whether weights are copied into the fast layout or read from the mapped file.</summary>
    public WeightMode WeightMode { get; set; } = WeightMode.Auto;
    /// <summary>The threads and the tier of the CPU backend.</summary>
    public CpuBackendOptions Cpu { get; } = new();
    /// <summary>The sizes that a file may declare.</summary>
    public InferenceLimits Limits { get; set; } = InferenceLimits.Default;
    /// <summary>A template in place of the model's own.</summary>
    public string? ChatTemplate { get; set; }
    /// <summary>The clock that templates read.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;
    /// <summary>Runs the model on another backend, which the model then owns. When there is none, or the model does not fit it, the CPU is used, or loading fails if it is required.</summary>
    [Experimental("DRINFER001")] public ModelLoadOptions UseBackend(Func<BackendOffer> offer, bool isRequired = false);
}

public enum WeightMode { Auto, Packed, Mapped }
/// <summary>How numbers are stored, by the names of the GGUF format.</summary>
public enum TensorType { F32, F16, BF16, I32, Q4_0, Q8_0, Q4_K, Q5_K, Q6_K }
/// <summary>What a model runs on, and why it is not what was asked for.</summary>
public sealed record ComputeDevice(string Name, string Backend, string Details, string? FallbackReason);

public sealed class CpuBackendOptions
{
    /// <summary>The threads for prompts and batches; 0, the default, takes two thirds of the logical processors.</summary>
    public int PromptThreads { get; set; }
    /// <summary>The threads for steps of a few rows, which wait for memory; 0, the default, takes 4 at most.</summary>
    public int GenerationThreads { get; set; }
}

/// <summary>How an answer is made. What is null comes from the model's own settings, and without those is the plain choice.</summary>
public sealed record GenerationOptions
{
    /// <summary>The most tokens of the answer; null for as many as the context holds.</summary>
    public int? MaxTokens { get; init; }
    /// <summary>0 always takes the likeliest token.</summary>
    public float? Temperature { get; init; }
    public float? TopP { get; init; }
    public int? TopK { get; init; }
    public float? MinP { get; init; }
    public float? RepetitionPenalty { get; init; }
    /// <summary>The same seed gives the same answer on the CPU backend, whatever else runs.</summary>
    public int? Seed { get; init; }
    /// <summary>Texts that end the answer and are not part of it.</summary>
    public IReadOnlyList<string> StopTexts { get; init; } = [];
    /// <summary>Whether a model that can think first does so; null for what its template does.</summary>
    public bool? Thinking { get; init; }
    /// <summary>What the answer must look like; null for anything.</summary>
    public OutputConstraint? Constraint { get; init; }
}

/// <summary>An answer, or why there is none.</summary>
public sealed record GenerationResult
{
    public string Text { get; init; } = "";
    /// <summary>What a thinking model wrote before its answer.</summary>
    public string? Reasoning { get; init; }
    public GenerationEnd End { get; init; }
    public int PromptTokens { get; init; }
    /// <summary>The prompt tokens that were still in the cache.</summary>
    public int CachedTokens { get; init; }
    public int AnswerTokens { get; init; }
    /// <summary>What failed, for the user; null when nothing did. The text is then what was made before.</summary>
    public string? Error { get; init; }
    public bool IsSuccess => Error is null;
}

/// <summary>Why an answer ended.</summary>
public enum GenerationEnd { Complete, StopText, TokenLimit, ContextFull, Failed }

/// <summary>A piece of an answer; <see cref="Result"/> is set on the last one only.</summary>
public readonly record struct GenerationUpdate(string Text, bool IsReasoning, GenerationResult? Result);

/// <summary>The logarithm of the probability of a text, by the natural base.</summary>
public sealed record TextScore(double LogProbability, IReadOnlyList<TokenScore> Tokens, string? Error)
{
    public double Perplexity => Tokens.Count == 0 ? double.NaN : Math.Exp(-LogProbability / Tokens.Count);
}
public readonly record struct TokenScore(int Token, int Start, int Length, float LogProbability);

/// <summary>What the files of a model say. (<c>Darkraise.Llm.ModelInfo</c> is an entry of a provider's list.)</summary>
public sealed record LocalModelInfo(string Name, string Architecture, long Parameters, int LayerCount, int ContextLength, string WeightTypes, bool HasChatTemplate);
public readonly record struct ModelLoadProgress(long LoadedBytes, long TotalBytes);
```

### 5.2 Translation and correction models

```csharp
/// <summary>An encoder-decoder: Marian, M2M100, NLLB, T5. It writes one text for each text given.</summary>
public sealed class SequenceModel : IDisposable
{
    public static SequenceModel Load(string path, Action<ModelLoadOptions>? configure = null);   // and LoadAsync, Info, Device as above
    /// <summary>Texts of any number and length. The model orders and batches them itself, together with those of other calls that wait. The results keep the order.</summary>
    public Task<IReadOnlyList<GenerationResult>> GenerateAsync(IReadOnlyList<string> texts, SequenceOptions? options = null,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default);
}

public sealed record SequenceOptions
{
    /// <summary>The model's own language codes, such as <c>ru</c>, <c>rus_Cyrl</c> or MADLAD's <c>en</c>; null where the model needs none.</summary>
    public string? SourceLanguage { get; init; }
    public string? TargetLanguage { get; init; }
    /// <summary>The beams; null for the model's own number. More beams than that let fewer texts run at the same time.</summary>
    public int? Beams { get; init; }
    public float? LengthPenalty { get; init; }
    public int? MaxTokens { get; init; }
    /// <summary>Whether the model may write its token for unknown text, which disappears on decoding. The default is false.</summary>
    public bool AllowUnknown { get; init; }
}
```

### 5.3 Encoders

```csharp
/// <summary>Gives a text one of the labels a model was trained with: BERT, XLM-R, DeBERTa, ModernBERT.</summary>
public sealed class TextClassifier : IDisposable
{
    public static TextClassifier Load(string path, Action<ModelLoadOptions>? configure = null);
    public IReadOnlyList<string> Labels { get; }
    public Task<IReadOnlyList<Classification>> ClassifyAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
}
/// <summary>The likeliest label, and the probability of each in the order of the model's labels.</summary>
public sealed record Classification(string Label, float Probability, IReadOnlyList<float> Probabilities);

/// <summary>Gives each word of a text a label.</summary>
public sealed class TokenTagger : IDisposable
{
    public static TokenTagger Load(string path, Action<ModelLoadOptions>? configure = null);
    public Task<IReadOnlyList<IReadOnlyList<TaggedWord>>> TagAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
}
public readonly record struct TaggedWord(int Start, int Length, string Label, float Probability);

/// <summary>Corrects grammar with a GECToR model: edits it can name, never a rewritten sentence.</summary>
public sealed class GrammarTagger : IDisposable
{
    public static GrammarTagger Load(string path, Action<ModelLoadOptions>? configure = null);
    public Task<IReadOnlyList<IReadOnlyList<TextEdit>>> CorrectAsync(IReadOnlyList<string> texts, GrammarOptions? options = null, CancellationToken cancellationToken = default);
}
/// <summary>The place in the text given, and what stands there afterwards.</summary>
public readonly record struct TextEdit(int Start, int Length, string Replacement, float Probability);
/// <summary>What is null comes from the model's <c>gector-meta.json</c>.</summary>
public sealed record GrammarOptions { public float? KeepBonus { get; init; } public float? MinimumProbability { get; init; } public int MaxPasses { get; init; } = 5; }
```

`TextClassifier`, `TokenTagger` and `GrammarTagger` share one internal `EncoderRunner`.

### 5.4 Tokenizer, constraints, n-grams, conversion, evaluation

```csharp
namespace Darkraise.Inference.Tokenization;
/// <summary>Turns text into a model's numbers and back. Thread-safe.</summary>
public sealed class TextTokenizer
{
    /// <summary>Reads <c>tokenizer.json</c>, a SentencePiece model, a GGUF file, or a folder that holds one of them.</summary>
    public static TextTokenizer Open(string path, InferenceLimits? limits = null);
    public int VocabularySize { get; }
    /// <summary>Text that looks like a special token stays text.</summary>
    public IReadOnlyList<int> Encode(string text);
    /// <summary>With the place of each token in the text.</summary>
    public IReadOnlyList<TextToken> EncodeWithPlaces(string text);
    public int Count(string text);
    public string Decode(IReadOnlyList<int> tokens, bool skipSpecial = true);
}
public readonly record struct TextToken(int Id, int Start, int Length);

namespace Darkraise.Inference.Constraints;
/// <summary>What an answer must look like, whatever the model would rather write.</summary>
public sealed class OutputConstraint
{
    /// <summary>Any JSON object or list.</summary>
    public static OutputConstraint Json { get; }
    /// <exception cref="ArgumentException">The schema uses a keyword that is not supported; the message names it.</exception>
    public static OutputConstraint FromJsonSchema(JsonObject schema);
    /// <summary>A grammar in the GBNF notation of llama.cpp.</summary>
    /// <exception cref="ArgumentException">The grammar is wrong; the message has the line.</exception>
    public static OutputConstraint FromGrammar(string gbnf);
}

namespace Darkraise.Inference.NGrams;
/// <summary>A classic language model that counts words or characters. Thread-safe.</summary>
public sealed class NgramModel : IDisposable
{
    /// <summary>Reads an ARPA file or a KenLM probing binary.</summary>
    public static NgramModel Load(string path, InferenceLimits? limits = null);
    public int Order { get; }
    public NgramUnit Unit { get; }
    /// <summary>The logarithm to the base 10, the sentence's end included.</summary>
    public NgramScore Score(string sentence);
    /// <summary>The indexes of the texts, the likeliest per unit first.</summary>
    public IReadOnlyList<int> Rank(IReadOnlyList<string> texts);
    /// <summary>The probability of each unit with its place, to find damaged text.</summary>
    public IReadOnlyList<NgramUnitScore> ScoreUnits(string sentence);
    /// <summary>Writes a KenLM probing binary, or an ARPA file for the ending <c>.arpa</c>.</summary>
    public void Save(string path);
}
public enum NgramUnit { Word, Character }
public readonly record struct NgramScore(double Log10Probability, int Units, int UnknownUnits) { public double Perplexity => Math.Pow(10, -Log10Probability / Units); }
public readonly record struct NgramUnitScore(int Start, int Length, float Log10Probability, int MatchedOrder);

/// <summary>Counts sentences and estimates a model with modified Kneser-Ney smoothing.</summary>
public sealed class NgramModelBuilder(NgramOptions options)
{
    public NgramModelBuilder Add(string sentence);
    /// <summary>Fails, with the reason, when the text is too small or over the memory limit.</summary>
    public OperationResult<NgramModel> Build(CancellationToken cancellationToken = default);
}
public sealed record NgramOptions
{
    public int Order { get; init; } = 3;
    public NgramUnit Unit { get; init; } = NgramUnit.Word;
    /// <summary>The smallest count kept for each order; the first is always 1.</summary>
    public IReadOnlyList<int> MinimumCounts { get; init; } = [];
    /// <summary>Uses fixed discounts where the text is too small to estimate them.</summary>
    public bool AllowFallbackDiscounts { get; init; }
    public long MaxNgrams { get; init; } = 50_000_000;
}

namespace Darkraise.Inference.Conversion;
public static class ModelConverter
{
    /// <summary>Writes a model as one file, with its weights in another type. The target is replaced only when the new file is whole.</summary>
    public static Task<OperationResult<ConversionReport>> ConvertAsync(string sourcePath, string targetPath, ConversionOptions? options = null,
        IProgress<ModelLoadProgress>? progress = null, CancellationToken cancellationToken = default);
}
public sealed record ConversionOptions { public WeightPreset Weights { get; init; } = WeightPreset.Q8_0; public InferenceLimits Limits { get; init; } = InferenceLimits.Default; }
public enum WeightPreset { F16, Q8_0, Q6_K, Q5_K_M, Q4_K_M }
public sealed record ConversionReport(long SourceBytes, long TargetBytes, int TensorCount, double WorstRelativeError, string WorstTensor);

namespace Darkraise.Inference.Evaluation;
public static class TranslationScores
{
    /// <summary>BLEU as sacreBLEU counts it by default (tokenizer 13a, exponential smoothing), from 0 to 100.</summary>
    public static double Bleu(IReadOnlyList<string> translations, IReadOnlyList<string> references);
    /// <summary>chrF2 (six characters), or chrF2++ with <paramref name="wordOrder"/> 2, from 0 to 100.</summary>
    public static double Chrf(IReadOnlyList<string> translations, IReadOnlyList<string> references, int wordOrder = 0);
}
public static class TaggingScores
{
    /// <summary>Joins words with <c>B-</c> and <c>I-</c> labels into spans; a label without such a beginning is a span of one word, and <c>O</c> is none.</summary>
    public static IReadOnlyList<LabelledSpan> FromTags(IReadOnlyList<TaggedWord> words);
    /// <summary>Precision, recall and F of spans that must agree in place and label.</summary>
    public static SpanScore Spans(IReadOnlyList<IReadOnlyList<LabelledSpan>> found, IReadOnlyList<IReadOnlyList<LabelledSpan>> expected, double beta = 1);
}
public readonly record struct LabelledSpan(int Start, int Length, string Label);
public readonly record struct SpanScore(double Precision, double Recall, double F, int Found, int Expected, int Correct);
```

A file of the wrong kind is refused by name: `LanguageModel.Load` of a Marian folder says that it is an encoder-decoder for `SequenceModel`, and the same for every other pair.
Perplexity over a corpus is `exp(-sum of log probabilities / tokens)` of `ScoreAsync` or `Score`; a class of its own is not needed.

### 5.5 Registration

```csharp
public static class InferenceRegistration
{
    /// <summary>
    /// Adds a <see cref="LanguageModel"/> and its <see cref="IChatClient"/>, both under <paramref name="key"/> when it is given. The model is
    /// loaded when it is first asked for and lives as long as the container.
    /// </summary>
    public static IServiceRegistry AddLanguageModel(this IServiceRegistry registry, string path, Action<ModelLoadOptions>? configure = null, string? key = null);
}
```

`container.AddLanguageModel("hy-mt3.gguf", key: "local"); container.AddChatTranslator(o => ..., clientKey: "local");` then works as with `AddOllama` in [L] 4.5.
`SequenceModel`, the taggers and `NgramModel` need no method of their own: `AddSingleton(_ => SequenceModel.Load(path))` is as short.

### 5.6 The Vulkan project

```csharp
namespace Darkraise.Inference.Vulkan;
public static class VulkanDevices
{
    /// <summary>The devices of this machine; empty without a driver, which is not an error.</summary>
    public static IReadOnlyList<VulkanDeviceInfo> List();
}
public sealed record VulkanDeviceInfo(int Index, string Name, VulkanDeviceKind Kind, Version ApiVersion, long MemoryBytes, long FreeMemoryBytes, string? WhyUnusable);
public sealed class VulkanOptions
{
    /// <summary>A part of the device's name, or its index; null takes the best one that is no processor.</summary>
    public string? Device { get; set; }
    /// <summary>Whether loading fails without a usable device. The default, false, runs on the CPU and says so in <c>LanguageModel.Device</c>.</summary>
    public bool Required { get; set; }
}
public static class VulkanLoadOptionsExtensions
{
    public static ModelLoadOptions UseVulkan(this ModelLoadOptions options, Action<VulkanOptions>? configure = null);
}
[Experimental("DRINFER001")] public sealed class VulkanBackend : IComputeBackend { public static VulkanBackend? TryCreate(VulkanOptions options, out string? reason); /* interface */ }
```

`UseVulkan` calls `UseBackend(() => new BackendOffer(backend, reason), required)`. The loader in core then decides, in this order: no backend offered; `WhyUnsupported` for one of the model's graphs; `WhyTooLarge` for its weights and states.
Each of these gives the CPU backend with the reason in `ComputeDevice.FallbackReason`, or a `ComputeDeviceException` with the same text when the backend is required. Nothing has been uploaded by then. The CPU backend is asked `WhyTooLarge` too; when it refuses as well, loading fails with both reasons.

## 6. Graph and backend interface

Namespace `Darkraise.Inference.Compute`, public and experimental.

### 6.1 Values

Every value is a matrix of rows and columns. Heads are an attribute of operators, not a dimension. The row count of a value belongs to a
`GraphAxis`, which has a capacity when the plan is compiled and a count when it runs.

```csharp
public sealed record GraphAxis(string Name, int Capacity);
public enum GraphValueKind { Input, Weight, Constant, State, Result }
public sealed class GraphValue { public int Id; public string? Name; public GraphValueKind Kind; public TensorType Type; public GraphAxis Rows; public int Columns; /* get only */ }
public sealed class ComputeGraph { IReadOnlyList<GraphValue> Values; IReadOnlyList<GraphNode> Nodes; IReadOnlyList<GraphValue> Outputs; }
public sealed class GraphBuilder { /* one method for each node of 6.2, returning its GraphValue; checks columns and axes at once */ ComputeGraph Build(params ReadOnlySpan<GraphValue> outputs); }
```

`Result` values are F32. `Input` is F32 or I32 and is written by the host before each run. `State` lives between runs: F16 or F32, `[capacity rows, columns]`.
`Constant` is an F32 table given with the graph (rotary frequencies, sinusoids).
A weight or a state is in the graph by name, type and size alone, so a graph can be made and refused before anything is loaded; `Compile` binds the names.

### 6.2 Nodes

Each node is a sealed record derived from `GraphNode`; a backend matches on the type and refuses one it does not know.

| Node | Meaning |
|---|---|
| `GetRows(weight, ids, scale)` | rows of a weight of any type, as F32 |
| `Product(x, weight, bias?)` | `x * weightᵀ + bias`: `[rows, in]` by `[out, in]` gives `[rows, out]` |
| `Normalize(x, kind, weight?, bias?, epsilon, width)` | RMS or layer norm over each `width` columns, so one head or a whole row |
| `Unary(x, kind, parameter)` | relu, gelu (erf), gelu (tanh), silu, tanh, sigmoid, scale, cap = `p * tanh(x / p)` |
| `Binary(a, b, kind)` | add or multiply; `b` has the same rows, or is a weight of one row |
| `Rotate(x, positions, frequencies, headWidth, magnitude)` | rotary positions on halves `x[i], x[i + d/2]`; columns past the frequencies pass unchanged |
| `Slice(x, start, columns)`, `SelectRows(x, indexes)` | columns of a fused projection; the rows whose logits are wanted |
| `StoreRows(state, x, targets)` | writes rows to a state; the only node that changes anything |
| `Attention(q, keys, values, ranges, heads, keyValueHeads, headWidth, scale, cap, bias?)` | 6.3 |
| `DisentangledAttention(q, k, v, relativeQ, relativeK, ranges, …)` | DeBERTa ([M] 7.5) |
| `GatedDelta(…)` | the recurrent layer of Qwen3.5 ([M] 6.2), with task INF-26 |

There is no top-k or softmax node: the host reads whole rows of logits. For 32 sequences and 151,936 tokens that is 19 MB a step, about 1.5 ms if reading back is as fast as the measured upload (13 GB/s; the way back was not measured), against a step of about 60 ms (inference). If a measurement says otherwise, a top-k node is added then.

### 6.3 Attention over ranges

`keys` and `values` are rows of a key store: a state (decoder cache, or stored encoder output) or a result of the same run (encoder).
`ranges` is an I32 input `[rows, 3]` that the host fills for each query row: `first` key row, `count`, and `query`, the place of the query itself counted from `first`.

```
score[j] = scale * q · key[first + j],  j < count;  score = cap * tanh(score / cap) if cap > 0
score[j] += bias[head][bucket(j - query)] if a relative bias is given ([M] 5.3)
out = Σ softmax(score)[j] * value[first + j]
```

| Case | first, count, query |
|---|---|
| decoder, slot `s`, position `p`, cache of `C` rows a slot | `s*C`, `p+1`, `p` |
| the same with a sliding window `w` | `s*C + max(0, p-w+1)`, `min(p+1, w)`, `count-1` |
| encoder, sentence that starts at row `a` with `n` rows, row `a+i` | `a`, `n`, `i` |
| ModernBERT's local layers | `a + max(0, i-64)`, up to `i+64`, place of `i` |
| cross attention | the rows of the sentence's encoder output, 0 |

Rows of a batch are stored before attention reads them, and a query never sees later positions, so a prompt chunk and single steps mix freely.
A layer that shares another's keys (Gemma 4) names that layer's state and stores nothing.

### 6.4 Interfaces

```csharp
public interface IComputeBackend : IDisposable
{
    ComputeDevice Device { get; }
    /// <summary>Null when the backend can run the graph, else the reason.</summary>
    string? WhyUnsupported(ComputeGraph graph);
    /// <summary>Null when the weights and states fit into the memory, else the reason with both numbers.</summary>
    string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states);
    /// <summary>Takes over a weight in the layout the backend likes. The source stays valid until the backend is disposed, so a backend may also read it in place.</summary>
    IComputeWeight LoadWeight(WeightRequest request, IWeightSource source);
    IComputeState CreateState(StateRequest request);
    /// <summary>Copies rows inside a state: a fork, or the new order of beams. Sources are read before targets are written.</summary>
    void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies);
    IComputePlan Compile(ComputeGraph graph, IReadOnlyDictionary<string, IComputeWeight> weights, IReadOnlyDictionary<string, IComputeState> states);
}
public interface IComputePlan : IDisposable
{
    Span<int> Integers(GraphValue input);
    Span<float> Floats(GraphValue input);
    /// <exception cref="ComputeDeviceException">The device was lost or ran out of memory; the backend cannot be used again.</exception>
    void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken);
    /// <summary>The rows of an output of the last run; valid until the next one.</summary>
    ReadOnlySpan<float> Read(GraphValue output);
}
/// <summary>A backend, or why there is none.</summary>
public readonly record struct BackendOffer(IComputeBackend? Backend, string? Reason);
public interface IComputeWeight : IDisposable;
public interface IComputeState : IDisposable;
/// <summary>The bytes of a tensor, which may be over 2 GB. Several threads may read it.</summary>
public interface IWeightSource { long Length { get; } ReadOnlySpan<byte> Slice(long offset, int length); }
public readonly record struct WeightRequest(string Name, TensorType Type, int Rows, int Columns, WeightUse Use);
public readonly record struct StateRequest(string Name, TensorType Type, int Rows, int Columns);
public readonly record struct AxisCount(GraphAxis Axis, int Count);
[Flags] public enum WeightUse { Product = 1, Rows = 2, Vector = 4 }
public readonly record struct RowCopy(int Source, int Target, int Count);
```

The model disposes the plans, states and weights, then the backend, then the mapped files. `LoadWeight` returns when it no longer needs the source, unless it keeps reading it in place; cancellation is checked between weights.
A backend runs one plan at a time and locks for it. A model that a backend cannot run (DeBERTa on Vulkan) runs wholly on the CPU, never split.

**Room for training:** the graph has no hidden state changes but `StoreRows`; every node is differentiable or an index; float kernels exist for all of them; weights are
values of the graph with a name, not baked into plans; `IComputeWeight` promises nothing about being read-only. Missing on purpose: gradients, optimizers, weight writes.

### 6.5 Plans and their number

The runner compiles one plan for each **capacity** of rows out of the powers of two up to `MaxBatchRows` when it is first needed, and sets the true count for each run.
Outputs have an axis of their own with the capacity `min(row capacity, max(64, MaxSequences))`. `ScoreAsync` therefore cuts its text into runs of at most 64 scored rows: all 512 rows of a batch would be 297 MiB of logits, 64 are 37.
Plans of one backend share their scratch and readback memory, which has the size of the largest, because only one runs at a time. A graph is a function of the specification and the capacity only.

## 7. CPU backend

### 7.1 Tiers

`internal enum CpuTier { Scalar, V128, V256, V512 }`; `CpuFeatures.Best` is the module's only reader of the acceleration flags:
V512 when `Avx512BW.IsSupported`, V256 when `Avx2` and `Fma`, else V128 when `Vector128.IsHardwareAccelerated`. `CpuKernels` is a sealed class of `delegate* managed` pointers chosen once.
Every kernel has `[MethodImpl(MethodImplOptions.AggressiveOptimization)]` (without it the prototype ran at an eighth of the speed, measured, [C] 1).
x86 calls stand beside Arm ones in `VectorOps` (`MultiplyAddPairs(u8, i8)`, `Shuffle`, `Convert`): `AdvSimd` widening products on Arm, a portable form otherwise. Arm's `Dp` is used only after a measurement on an Arm machine.

### 7.2 Packed layouts

16 rows are interleaved and a block covers 256 columns. Rows are filled up to a multiple of 16 with zeros. "Line" = 64 bytes = 4 columns of each of the 16 rows.

| Layout | Bytes of a block | Content | From |
|---|---|---|---|
| `K4` | 2368 | `f16 D[16]`, `f16 DMin[16]`, `u8 Scales[8][16]`, `u8 Mins[8][16]`, 32 lines: low nibbles group `g`, high nibbles `g+1` | Q4_K, exact |
| `K6` | 3392 | `f16 D[16]`, 32 bytes of padding, `i8 Scales[16][16]`, then for each 16 columns two lines of nibbles and one line of the upper bits, 2 bits for each of 4 groups | Q6_K, exact |
| `G8` | 5120 | 8 groups of 32 columns: `f32 Scale[16]`, `f32 Offset[16]`, 8 lines of i8 | Q8_0, Q4_0, Q5_K: values exact up to one float rounding |
| `F` | 16384 | `f32[16]` for each column | F32, F16, BF16, exact |

A row of `n` columns has `ceil(n / 256)` blocks; the last one is cut to a multiple of 32 columns. Types with a block of 32 allow such widths (SmolLM2: 576).

The activation block is `f32 D; i8 q[256]; i16 sums[16]`, `D = max|x| / 127`, `q = round(x / D)`, made once for each row and product input. A block of zeros has `D = 0`; a value that is not finite ends the run with an error, because it would hide in the integers.

Product steps (scalar form is the definition):

```
K4: s16 = Σ over 4 lines of madd(lo, x) + madd(hi, x)   at most 30,480, fits     i32 += madd(s16, scale)
    out += (D * i32 - DMin * Σ mins * sums) * Dx                                     multiply, then add; no FMA
K6: w = lo | hi2 << 4, 0..63; two steps fit in 16 bits (32,004)                      out += D * (i32 - 32 * Σ scale * sum) * Dx
G8: sign trick, widened at each step                                                 out += (Scale * i32 + Offset * sum) * Dx
F:  register-blocked 16 rows by up to 6 columns, FMA where present
```

Each layout has a kernel for one activation row and one for four, at every tier. Both give the same bits, so **a sequence's result does not depend on what shares its batch**.
Prompt products pass all rows of the batch over one panel before the next (blocks of 128 weight rows a chunk, [C] 2.4).

Packing is vectorized and spread over the team; target at least 4 GB/s with 8 threads. `WeightMode.Auto` packs when the packed size is at most 60 % of
`GC.GetGCMemoryInfo().TotalAvailableMemoryBytes`, else maps. Mapped weights use row products (the AVX2 shape of `cpu2`, V128 and scalar), for Q4_K, Q6_K, Q8_0, F16 and BF16.
A weight whose canonical form or type differs from the file (Llama's Q and K from GGUF, a transposed matrix, `WeightType`) is made in memory first and is never mapped.
A weight used only for `Rows` always stays mapped; one used for both is packed, and `GetRows` reads single rows out of the panels.

### 7.3 Other kernels

- f16 and BF16 to f32 by the bit trick ([C] 2.5). `exp` by a polynomial of degree 6 with exponent scaling; silu, sigmoid, gelu, tanh and softmax use it; erf by Abramowitz-Stegun 7.1.26.
- Attention: **one kernel for every case**, a dot product in a fixed lane order for each pair of query and key, up to four keys at a time, then a softmax over the row's own `count` and scaled sums of the values. Work is cut by (row, head).
  A packed product for long runs would be about twice as fast ([C] 2.5), but its last bits would depend on how the scheduler cut the prompt, and with them a sampled answer. The cost is small where it matters (inference):
  a prompt of 512 has 15 GMAC of attention beside 722 of products for Qwen3-1.7B. At 4,096 it is a sixth of the products; a faster kernel with the same lane order is the way then.
- So every operator of this backend gives a row the same bits whatever shares its batch and however its prompt was cut. This is what the promise of `GenerationOptions.Seed` rests on.
- States are `NativeMemory.AlignedAlloc(size, 64)`, reported to `AllocationHook`, owned by a `SafeHandle`. Scratch memory is one block for each plan, placed by the life of each value.

### 7.4 Worker team

`WorkerTeam` is the chunk-claiming pool of prototype `cpu2`: one 64-bit ticket (job, chunks left), the caller works too, workers spin 50 us and then sleep. Added here:

- the first exception of a chunk is kept, the remaining chunks are claimed without running, and the caller rethrows it;
- one job at a time, under the backend's lock; cancellation is checked between nodes, so within about a millisecond for a step and 100 ms for a prompt chunk;
- `Run(int chunks, int threads, …)` wakes at most `threads - 1` workers; the body is a static `delegate*` with a pointer to its arguments, so a job allocates nothing.

`PromptThreads` 0 means `max(1, ProcessorCount * 2 / 3)`, 8 here; `GenerationThreads` 0 means `min(PromptThreads, 4)`, the best number in both measurements ([C] 2.4). Plans of up to 4 rows use the second.

## 8. Vulkan backend

### 8.1 Native layer

- `VulkanLoader`: `NativeLibrary.TryLoad` over the names of [C] 4 and `vkGetInstanceProcAddr`, with a constructor that takes a finder for tests, as `TesseractLibrary` has. Every other function is a `delegate* unmanaged` from it.
- `VulkanApi.g.cs`: structures, enums and function tables for the 60 or so functions in use, written by `tools/inference/vulkan_api.py` from a `vk.xml` pinned by hash. A test compares the size and offset of each structure with a table the script writes from its own layout computation, on 64-bit only; 32-bit processes get "no device".
- Results below zero become `ComputeDeviceException` with the function's name. `VK_ERROR_DEVICE_LOST` marks the backend dead; its objects are still destroyed.

### 8.2 Device

- Required: API 1.3 and the features of [C] 3. `shaderFloat16` with 16-bit storage is used where present, else F32 arithmetic. Extensions are looked up by name before any function of theirs is called.
- Choice: discrete, then integrated; a processor device only by name. One compute queue, one timeline semaphore, one lock.
- Memory: weights in blocks of at most 1 GiB; states and scratch in blocks of their own; staging ring of three buffers of 32 MiB; readback in cached host memory. `WhyTooLarge` compares the sum, scratch included, with the budget (or heap size) less 5 % before loading; too much is the reason that the loader acts on (5.6). A tensor over 1 GiB gets a block of its own if `maxMemoryAllocationSize` and `maxBufferSize` allow it.
- Buffers are freed only when the queue is idle ([C] 4.2).

### 8.3 Plans

`PlanCompiler` turns a graph into dispatches with fixed addresses in push constants. What changes per run lives in one host-visible buffer: the inputs, the row counts, and one
`VkDispatchIndirectCommand` for each dispatch, written from the row counts before the submit. So **a command buffer is recorded once for each capacity** and only submitted afterwards.

- One global memory barrier between dependent dispatches; Q, K and V products run without one between them. The compiler derives this from the graph.
- A plan is cut into submissions of at most 20 GMAC, estimated from the graph: about 10 ms on the RTX 2060 at the target of section 21 (2,100 GMAC/s), 36 submissions for a prompt of 512, under 1 ms of overhead in all, and still under Windows' 2 seconds on a device 200 times slower (inference). When timestamps show more than 100 ms, the limit is halved for later plans. That also bounds cancellation.
- Waits have a limit of 10 seconds a submission; after it the device counts as lost.
- Pipelines are created in parallel at load for the weight types and nodes of the model.

### 8.4 Shaders

`Shaders/*.comp` with shared `*.glsl`; `Shaders/compiled/*.spv` and `manifest.json` are committed and embedded as `Darkraise.Inference.Vulkan.Shaders.<name>.spv`.

| Shader | Variants |
|---|---|
| `product_row` (up to 2 rows, after `matvec_q4k.comp`) | F32, F16, BF16, Q8_0, Q4_0, Q4_K, Q5_K, Q6_K |
| `product_tile` (more rows; both operands to shared memory, tiles by shared-memory size) | the same, each with 16- and 32-bit float arithmetic |
| `get_rows` | the same types |
| `normalize`, `unary`, `binary`, `rotate`, `slice`, `select_rows`, `store_rows`, `copy_rows` | specialization constants |
| `attention_scores`, `attention_values` | the first writes softmax weights to scratch, the second sums values; query rows go in groups of 64 so that scratch stays under 64 MiB |

A weight format is one include with `void load_block(uint row, uint block, out ...)`. Shaders use the file's own block layout, so loading is a copy, and every `TensorType` of a weight has a shader.
Every kernel is written for any subgroup size: the prototype's assumption of at least 4 invocations is checked by lavapipe, which has 8.

`product_tile` starts with float arithmetic, because llama.cpp's float path reaches 1,999 tokens/s and our target is 1,500. An integer-dot variant is written only if the target is missed.

**`tools/inference/shaders.py`** `fetch` downloads `glslang-tools` 15.1.0+1.4.309.0-1 and `spirv-tools` 2025.1~rc1-1 with their libraries from `snapshot.debian.org`, checks SHA-256 values kept in the script and unpacks them to
`~/.cache/darkraise-shaders`, without installing anything; `build` compiles, validates with `spirv-val` and writes the manifest; `check` compares hashes only. A test does what `check` does, so a forgotten build fails everywhere.

## 9. Model files

### 9.1 Reading

`Darkraise.IO.MappedFile`, used by the readers here and by the n-gram models, maps read-only and gives bounds-checked `ReadOnlySpan<byte> Slice(long offset, int length)`; `MappedFile.FromMemory` serves tests and the fuzzer. It holds the file open with `FileShare.Read`; the README says that a model file must not be shortened while it is loaded, because that ends the process on Linux (inference, [C] 2.7).

```csharp
internal interface IWeightContainer : IDisposable
{
    IReadOnlyDictionary<string, WeightEntry> Weights { get; }     // file's names; ordinal
    ReadOnlySpan<byte> Slice(WeightEntry entry, long offset, int length);
}
internal readonly record struct WeightEntry(StoredType Type, long[] Shape, int File, long Offset, long Length, bool IsTransposed);
```

| Reader | Rules beyond [M] 2 |
|---|---|
| `GgufContainer` | v2 and v3 little-endian; `StoredType` covers all numbers of [M] 2.1 so that the error can name the type; split files by the name pattern, all in one folder. Metadata is a dictionary of typed values; arrays of strings stay offsets until asked for |
| `SafetensorsContainer` | all checks of [M] 2.6; index files name only plain file names of the same folder |
| `PyTorchContainer` | the closed pickle interpreter of [M] 2.7, both containers; at most 1,000,000 operations and 65,536 stacked values; an entry must be stored, not compressed; strides must be those of a plain or a transposed matrix |
| `OnnxContainer` | initializers only (`graph.initializer`: name, dims, `data_type` FLOAT or FLOAT16, `raw_data`), external data refused. **Settled here** (both GECToR files, first 6 MB read on 2026-12-31 from `https://huggingface.co/proofbird/gector-bert-en` and `-ru`, `resolve/main/model.onnx`): biases, norms and embeddings keep their names under `m.encoder.`; each dense weight is called `onnx::MatMul_<n>`, is transposed, and its module is the path of the `MatMul` node that uses it, such as `/m/encoder/encoder/layer.0/attention/self/query/MatMul`; the heads are `/m/labels_head/MatMul` and `/m/detect_head/MatMul`. The reader therefore also reads `graph.node` (`input` 1, `name` 3, `op_type` 4) and renames such a weight to `<path>.weight` with dots |

`ModelFolder.Open(path)` accepts a `.gguf` file or a folder. In a folder it takes, in this order, `*.gguf` (exactly one model), `model.safetensors.index.json`, `*.safetensors`, `pytorch_model.bin`, `model.onnx`,
and reads the small files by name: `config.json`, `generation_config.json`, `tokenizer.json`, `tokenizer_config.json`, `chat_template.jinja`, `vocab.json`, `merges.txt`, `source.spm`, `target.spm`, `sentencepiece.bpe.model`, `spiece.model`, `spm.model`, `vocab.txt`, and the GECToR files.
A GGUF file of our converter answers the same names from its metadata (17.2).

### 9.2 Canonical names

The engine knows only the names of [M] 2.3 in llama.cpp's style, completed for what llama.cpp lacks: `enc.` and `dec.` prefixes for encoder-decoders, `dec.blk.N.cross_attn_*`, `output_bias` (Marian's `final_logits_bias`), `rel_embd` and `rel_embd_norm` (DeBERTa), `cls`, `cls_norm`, `cls_dense`, `cls_detect`.
`NameMap` holds one table for each family from the Hugging Face names of [M] 6, 7; a prefix such as `bert.`, `roberta.`, `model.`, `model.language_model.` or `m.encoder.` is found from the first known name. Old `gamma`/`beta` norms are accepted.

A family gets its weights through `WeightSet`, which turns Q4_1, Q5_0 and Q5_1 into Q8_0, stores in `WeightType` what the caller asked for, and applies the differences of [M] 2.3 once, at load: rows of Llama's Q and K are put back in order for GGUF, `+1` is added to Gemma and Qwen3.5 norms from safetensors, HunYuan's base is scaled by alpha for safetensors only.
**The canonical form is: rotation on halves, plain norm weights, final rotary frequencies.** An unused tensor is ignored; a missing one is a `MalformedFileException` with its name. Shapes are checked against the specification before anything is allocated.

Configuration comes from `config.json` or from GGUF metadata into the same `ModelConfig` (numbers and strings by canonical key); tying is decided by the file, not the flag ([M] 7.3).

## 10. Tokenizers

`TextTokenizer` is a pipeline of small parts chosen when it is opened: added-token splitter, `Normalizer[]`, `PreTokenizer[]`, one model, post-processor, decoder.

- **Sources:** `tokenizer.json`; GGUF `tokenizer.ggml.*`; SentencePiece `.model`/`.spm` (own protobuf reader, also used by ONNX); `vocab.txt`; `vocab.json` with `merges.txt`. Marian combines two `.spm` files with `vocab.json`; M2M100 and DeBERTa-v3 have code for their id offsets ([M] 3.6).
  The big lists of a `tokenizer.json` are read with `Utf8JsonReader`; no document tree is made of a 30 MB file.
- **Places:** normalizers work on a buffer of code points, each with the place of its source in the text. So every token knows its place, which the taggers and the proofreader need, for all kinds of tokenizers.
- **Normalizers:** NFC, NFD, lowercase, strip accents, replace, prepend, BERT, precompiled map. The canonical forms come from `Text/Unicode/Normalization.cs`: the algorithm of `Scripting/Runtime/TextFunctions.Normalize` moves there with a delegate for the script engine's accounting, and that class calls it. `string.Normalize` is not used, because it does nothing in invariant mode ([R] 1).
  The precompiled map has both lookups of [M] 3.4: by grapheme for `tokenizer.json`, by longest prefix for `.model` files.
- **Pre-tokenizers:** hand-written scanners over code points with `UnicodeProperties.GetGeneralCategory` for `gpt-2`, `llama-bpe`, `qwen2`, `qwen35`, `hunyuan-dense`, `smollm`, and the BERT and Metaspace splits. A `tokenizer.json` pattern is matched **as text** against the known patterns of [M] 3.2; an unknown one is an `UnsupportedFormatException` that quotes it. So no pattern from a file is ever compiled.
- **Models:** BPE by a heap of candidate merges over a linked list, O(n log n), with a cache of whole words (at most 65,536); merges are a hash from a pair of ids to rank and result. Unigram with a trie and double sums. WordPiece.
- **Special tokens in untrusted text:** the public `Encode` never recognizes them. The internal `Encode(text, trusted ranges)` accepts an added token marked `special` only when it lies wholly in a range the template wrote. The text is still tokenized in one piece, so an honest prompt gets the same ids as in the reference.
- **Decoding:** `TokenDecoder` keeps back incomplete UTF-8 and runs of byte tokens, and emits text for a stream; `Decode` is the same code run to the end.

## 11. Chat templates

`ChatTemplate` is a lexer, a parser and a tree evaluator for the subset of [M] 4.2, with `trim_blocks` and `lstrip_blocks`, `break`, `continue`, the `generation` tag, and the globals and filters named there. An unknown filter, test, function or statement is an `UnsupportedFormatException` at load, with its line.

- **Text of messages is marked.** A string value is a list of pieces, each either template text or message text; concatenation, slicing, `trim`, `replace` and `split` keep the marks, and `tojson` marks its whole result when any part was message text. The rendered prompt gives the trusted ranges of section 10.
- Limits: 1 MiB of template, nesting 64, 1,000,000 steps, 16 Mi characters of output; loops check the caller's token.
- `strftime_now` reads `ModelLoadOptions.TimeProvider` and supports `%d %b %B %m %Y %H %M` in the invariant culture.
- `raise_exception` becomes the result's `Error`: a conversation the model does not support is a failure of the request, not of the program.
- `GenerationOptions.Thinking` sets `enable_thinking`; null leaves it undefined. The family names the marks around reasoning (`<think>`, `</think>`; Gemma's `<|channel>thought`, `<channel|>`), and the text between them goes to `Reasoning`. A prompt that already opens the mark starts in reasoning. Stop texts and an `OutputConstraint` hold for the answer only (section 14).
- A model without a template (GGUF or folder) needs `ModelLoadOptions.ChatTemplate`; `AskAsync` otherwise returns an error that says so.

## 12. Architectures

One `TransformerBuilder` makes the graphs of every family from a `TransformerSpec`. A family is a static class with `TransformerSpec Read(ModelConfig)` and a name map; it has no graph code.

```csharp
internal sealed record TransformerSpec(int Vocabulary, int Width, EmbeddingSpec Embedding, StackSpec? Encoder, StackSpec? Decoder, OutputSpec Output, int MaxPositions);
internal sealed record EmbeddingSpec(float Scale, NormSpec? Norm, PositionKind Positions, int FirstPosition, bool HasTokenTypes);
internal sealed record StackSpec(IReadOnlyList<LayerSpec> Layers, NormSpec? FinalNorm);
internal sealed record LayerSpec(NormPlacement Placement, NormSpec Norm, bool SkipsFirstNorm, AttentionSpec Attention, AttentionSpec? Cross, FeedForwardSpec FeedForward, PerLayerInputSpec? PerLayer);
internal sealed record AttentionSpec(int Heads, int KeyValueHeads, int HeadWidth, float Scale, bool HasBias, bool HasOutputBias, bool IsFused, float Cap, NormSpec? QueryKeyNorm,
    bool NormBeforeRotary, bool NormalizesValues, RotarySpec? Rotary, int Behind, int Ahead, RelativeBiasSpec? Bias, bool IsDisentangled, int KeyValueLayer);
internal sealed record RotarySpec(float[] Frequencies, float Magnitude);
internal sealed record FeedForwardSpec(int Width, UnaryKind Activation, bool IsGated, bool HasBias, bool IsFused);
internal sealed record NormSpec(NormKind Kind, float Epsilon, bool HasBias);
internal sealed record OutputSpec(HeadKind Head, bool IsTied, float Scale, float Cap, bool HasBias, int Labels);
```

| Family (`model_type` / GGUF name) | What its reader sets, from [M] 6 and 7 |
|---|---|
| Llama, SmolLM2, Mistral (`llama`, `mistral`) | pre-norm RMS, silu gated; Llama 3 frequencies |
| Qwen2, Qwen3 (`qwen2`, `qwen3`) | Q, K, V biases; or Q/K norm before rotation |
| HunYuan dense (`hunyuan_v1_dense` as `config.json` names it / `hunyuan-dense`) | Q/K norm after rotation, scaled base |
| Gemma 2, 3 (`gemma2`, `gemma3_text`) | sandwich norms, scaled embedding, caps, two windows |
| Gemma 4 (`gemma4`) | the above without `+1`; values normalized, shared keys, per-layer inputs |
| Marian (`marian`) | post-norm, sinusoids, output bias, pad banned |
| M2M100, NLLB (`m2m_100`) | pre-norm, shifted sinusoids |
| T5, MADLAD (`t5`) | relative bias, no attention scale, tied or own head |
| BERT, RoBERTa, XLM-R (`bert`, `roberta`, `xlm-roberta`) | post-norm, learned positions, heads for tokens and texts |
| DeBERTa-v2, v3 (`deberta-v2`) | disentangled attention; the convolution of v2-xlarge is refused |
| ModernBERT (`modernbert`) | pre-norm, first norm skipped, fused Q/K/V, windows of 64 on both sides |

`hunyuan_v1_dense` was read from the `config.json` of Hy-MT3-1.8B and 7B on 2026-12-31; the exact string of Gemma 4 is read from its file in task INF-10. An unknown one is an `UnsupportedFormatException` that lists the known ones.

- **Encoder-decoders** have three graphs: encoder (its cross-attention keys and values are stored in states), decoder step, and none for prefill, since the decoder starts with one or two tokens.
- **Gemma 4's per-layer embeddings** (4.7 GB) are a host input: `PerLayerRows` reads and scales the needed rows from the mapped file and writes them to the plan's input. They never go to the GPU.
- Vulkan refuses `DisentangledAttention` and `GatedDelta` in this epic.

## 13. Running

### 13.1 Cache

`KeyValueCache` holds two states a layer, `[slots * ContextLength, keyValueHeads * headWidth]` in F16, and for each slot its tokens. A language model has `MaxSequences` slots; a sequence model has `MaxSequences` times the model's own number of beams, 1 where its files name none.
The memory is what `ContextLength` and `MaxSequences` ask for, and when `WhyTooLarge` refuses, the loader halves `MaxSequences` until it does not and names that number in the reason:

| Model | Bytes a token | Slots x tokens | Cache |
|---|---|---|---|
| Hy-MT3-1.8B | 64 KiB | 4 x 4096 (default); 32 x 2048; 32 x 4096 | 1; 4; 8 GiB |
| Hy-MT3-7B (32 layers, 8 heads of 128) | 128 KiB | 4 x 2048; 32 x 512 | 1; 2 GiB. Q8_0 has 8.1 GiB of weights, so not more |
| Qwen3-1.7B | 112 KiB | 4 x 4096 | 1.75 GiB |
| Qwen3-4B | 144 KiB | 32 x 512; 32 x 4096 | 2.25; **18 GiB, refused** |
| opus-mt-tc-big-zle-en, 4 beams | 24 KiB | 128 x 512 | 1.5 GiB |
| MADLAD 3B, no beams named | 256 KiB | 32 x 512 | 4 GiB |

The card here has 12 GiB, of which 10.3 were free ([C] 4.1). The cross-attention keys and values of a sequence model need no slots: they take one row for each source token of the batch, so `MaxBatchRows` rows (4,096: 96 MiB for big-zle-en, 1 GiB for MADLAD).

The interface follows the recurrent case ([M] 12.4):

```csharp
internal interface ISequenceCache
{
    bool CanTruncate { get; }                         // false for recurrent layers
    int Length(int slot);
    void Truncate(int slot, int length);
    void Fork(int source, int target);                // copies the used rows
    void Reorder(ReadOnlySpan<int> parents, int firstSlot);   // beams; copies only slots whose parent changed
}
```

Reordering copies. For big-zle-en that is at most 3 MB a beam and step, under 0.3 ms (inference), so an index table is not worth its complexity.

**Prefix reuse:** a free slot keeps its tokens. A new request takes the free slot with the longest common beginning of at least 16 tokens and truncates it, or forks a busy slot that has it; otherwise the slot unused for longest. Translation prompts, which share their instructions, gain most.
Where `CanTruncate` is false only a slot whose whole content is a beginning of the prompt is reused; a snapshot is a fork into a free slot.

### 13.2 Scheduler

`GenerationScheduler` owns the runner and one background thread, named `Darkraise inference`. Callers put requests in a queue; the thread repeats:

1. drop cancelled requests; admit waiting ones to free slots, in order;
2. fill the batch: one row for each generating sequence first, then prompt rows, oldest request first, up to `MaxBatchRows`. While something generates, prompt rows are held to 128 a step on the CPU, so that a long prompt does not stop the others;
3. compile or take the plan for the capacity, fill ids, positions, ranges and targets, run;
4. sample the finished rows one after another, push text to each request's channel, end sequences. For 32 rows this is about 3 ms of a 60 ms step (inference); INF-18 measures it, and a top-k node is the way if it is more than a tenth.

The thread sleeps while there is nothing to do. A slow reader of a stream does not hold the batch: its channel is unbounded, but holds at most `MaxTokens` pieces. `Dispose` cancels what runs, joins the thread and frees the backend.
Encoder and sequence models use a simpler `BatchQueue` on the same kind of thread: it takes the texts of **all calls that wait**, sorts them by length, cuts batches by rows and by free slots, and gives each call its results. So 32 callers with one line each get batches of up to 32, without a batch interface in `ITranslator`. The first call runs alone at once; nothing waits for company.

### 13.3 Sampling

Order: repetition penalty (over prompt and answer, the last 256 tokens), banned tokens, constraint, then temperature, top-k, top-p, min-p with the definitions of [M] 8.1. It is transformers' order, because the model cards give their settings for it.
Defaults come from `generation_config.json` or `general.sampling.*`; without them temperature is 0. Temperature 0 takes the largest logit, the lowest id on a tie.
Randomness is `new Random(seed)` for each request; without a seed one is drawn. Top-k uses a partial selection, never a full sort of the vocabulary.
Ends: the union of all EOS ids of the configuration, `eot`/`eom` of GGUF, stop texts (held back while a suffix could still become one), the token limit, a full context.

### 13.4 Beam search

As [M] 8.2, on log-probabilities in F32, for `SequenceModel` only. A sentence with `B` beams takes `B` slots, so a caller who asks for more beams than the model's own number gets fewer sentences at a time, and more beams than there are slots is an `ArgumentException`; the encoder output is stored once and all its beams share the range.
Settings come from `generation_config.json`, then `config.json`. Pad is always banned, `<unk>` unless `AllowUnknown`. When a sentence is finished its slots stay idle until the batch ends; batches hold sentences of similar length, so little is lost.
The output is cut at `min(MaxTokens, max positions, 2 * source tokens + 32)` when the caller gives no limit; reaching it gives `TokenLimit`.

## 14. Constrained output

`Grammar` is the compiled form of GBNF ([M] 9): rules of alternatives of character classes and references; left recursion and more than 10,000 elements are refused. Token terminals (`<[id]>`) are refused: no use needs them.

`GrammarMatcher` keeps the set of stacks. The mask for a set is computed by walking `TokenTrie`, a trie over the UTF-8 bytes of the vocabulary built once for each tokenizer, together with the stacks; masks are cached by the hash of the set (256 entries).
A step first samples **without** the mask and takes the token if the grammar allows it; only otherwise is the mask applied and the token drawn again. Without top-k, top-p and min-p this gives exactly the masked distribution, `p + (1-Z) * p/Z = p/Z`, and most steps then cost one check.
While a model reasons nothing is masked but the end of generation, and the grammar begins after the mark that ends the reasoning. The mark that opens it is allowed as the first token unless `Thinking` is false. Without this a schema and a thinking model would exclude each other.

`JsonSchemaGrammar` supports: `type` (one or a list), `properties`, `required`, `additionalProperties` (false when absent), `items`, `minItems`, `maxItems`, `enum`, `const`, `anyOf`, `oneOf` (as `anyOf`), `$ref` within the document, `$defs`, `minLength`, `maxLength`, `minimum` and `maximum` of integers, `format` with `date-time`, `date`, `time` and `uuid`, `description`, `title`. That covers all that [L] 6.5 writes for a typed answer; a test runs its schemas through this class.
Any other keyword is an `ArgumentException` with its path, because an ignored rule would look obeyed. White space is at most one space, or a line break with up to 20 spaces.
An answer cut by the token limit is not valid JSON; `End` says so.

## 15. Classification and tagging

- `EncoderRunner`: tokenizes with the family's `[CLS]`/`</s>` layout, cuts texts over the model's limit or over `MaxBatchRows` into windows at word ends with 32 words of overlap, batches up to `MaxBatchRows` rows, runs, gives hidden rows of the head.
- `TextClassifier`: softmax over the head's logits. A text of several windows gets the mean of their probabilities.
- `TokenTagger`: words are the pre-tokenizer's words; a word has the label of its first piece. In overlaps the window counts in which the word is farther from the edge. `B-`/`I-` prefixes stay in the label; `TaggingScores.FromTags` joins them into spans.
- `GrammarTagger` follows the published inference script of the models (`quickstart.py`, Apache-2.0, read 2026-12-31): words by the pattern `\w+(?:'\w+)?|[^\w\s]` as a scanner, `[CLS]` standing for `$START`, one label for each word's first piece, `keep_confidence` added to `$KEEP`,
  `min_error_prob` for an edit and for the whole sentence, at most five passes until nothing changes. Labels: `$KEEP`, `$DELETE`, `$APPEND_x`, `$REPLACE_x`, `$MERGE_SPACE`, `$MERGE_HYPHEN`, `$TRANSFORM_CASE_{CAPITAL,LOWER,UPPER}`, `$TRANSFORM_VERB_x`, `$TRANSFORM_SUF_old_new`, `$TRANSFORM_SWAP_n_from_to`, `$TRANSFORM_SPLIT_HYPHEN`, `$TRANSFORM_AGREEMENT_{PLURAL,SINGULAR}`; an unknown one leaves the word.
  `language-rules.json` decides about the final stop (`stripTrailingTerminator`, `virtualTerminator`). Invisible characters are taken out before and places mapped back. Sentences are split by the caller-independent `SentenceSplitter` (15.1). The result is the difference of words between text and corrected words (`WordDiff`), as edits of the original text.
  The rules of `gector-guards.json` are not applied: they are the publisher's product rules. How many false edits that costs is Unknown; INF-27 measures it.

**15.1 `SentenceSplitter`** (internal, `Tokenization`): ends at `.`, `!`, `?`, `…` with closing quotes, before a space and an upper-case letter, digit, dash or opening quote; not after a list of Russian and English abbreviations, one letter, or a number. Marian and GECToR both work on sentences; longer texts reach them through it.

## 16. n-gram models

- Text to units: `Word` splits at white space, lower case only if the caller did it; `Character` takes code points with a space as U+2581. The KenLM binary has no field for the unit, so `Load` calls a model a character model when every ordinary word of it is one code point; the README says so.
- In memory a model is what the probing file holds: a vocabulary hash (`MurmurHash64A`, public domain), unigrams, and one open-addressed table an order. `Load` maps a probing binary and uses it in place; an ARPA file is read into the same tables. So `Save` writes what is there.
- Score, state and flags as [M] 10.1 and 10.2. Trie and quantized binaries are refused by name.
- Estimation as [M] 10.3, counted in memory: one hash table for each order, at most `MaxNgrams` in all (about 40 bytes each; inference). Over it `Build` fails and names `MinimumCounts` as the way out. An external sort is not built until a text needs it.
- Uses here: damaged words in books (character model, order 6), ranking of translation candidates (word model).

## 17. Quantization and conversion

### 17.1 Quantizer

`BlockCodec` decodes every type of [M] 2.4 and encodes F16, Q8_0, Q4_K, Q5_K, Q6_K by [M] 2.5. The search functions are ported from ggml (MIT; `// Origin:` header and notice). Equality with llama.cpp's bytes is not promised; **the squared error may exceed llama.cpp's by at most 1 %** on the reference tensors.
Presets follow [M] 2.5: the output matrix, or a tied embedding, gets Q6_K (Q8_0 in the Q8_0 preset); the `_M` presets give `attn_v` and `ffn_down` of the named layers Q6_K. A row that is no multiple of 256 falls back to Q8_0, and one that is no multiple of 32 to F16. Norms, biases, positions and relative tables stay F32.
The same code serves `ModelLoadOptions.WeightType`.

### 17.2 Converter

Reads any `ModelFolder`, applies the canonical names and form, quantizes tensor by tensor with `CancellableParallel` over rows, writes GGUF v3 with alignment 32 through `FileReplacement`. Peak memory: the largest tensor in F32 plus its result.
Metadata: `general.architecture` = `darkraise`, `general.name`, `general.license`, `darkraise.version` = 1, `darkraise.source_type` (the `model_type`), and each small file of 9.1 as a byte array under `darkraise.file.<name>`. A reader with a lower version refuses the file by name. llama.cpp cannot read it; the README says so.
`WorstRelativeError` in the report is the largest of `|x - x'|² / |x|²` over the tensors, so that a broken conversion is seen at once.

## 18. Evaluation

- BLEU: corpus level, 4-grams, sacreBLEU's `13a` tokenizer written as a scanner, `exp` smoothing, one reference. chrF: character order 6, word order 0 or 2, beta 2. Both must equal sacreBLEU to 0.01 on the reference set; the exact sacreBLEU version is written into the reference file.
- Tagging: spans, F with a caller's beta (0.5 is usual for corrections).
- `darklm evaluate` prints one JSON object: model, weight type, device, sentences, BLEU, chrF, chrF++, share of lines with all placeholders, share with untranslated Cyrillic letters, seconds. It is the tool that decides which translation model and which weight type the owner uses.

## 19. Translation and proofreading

### 19.1 Translators

`ChatTranslator`, `ChatTranslatorOptions`, `GlossaryTerm`, `IsoLanguageCodeMapper` and `AddChatTranslator` come from [L] 4.4 and 6.8 and are used unchanged: tokens stay in the text, all matches of `ProtectedText` are compared after the answer, one repeat, then an error. This design adds:

```csharp
namespace Darkraise.Inference.Translation;
/// <summary>Prompts that translation models were trained with, for <see cref="ChatTranslatorOptions.Prompt"/>.</summary>
public static class TranslationPrompts { public static string HunYuan(TranslationInput input, IReadOnlyList<GlossaryTerm> terms); }

/// <summary>Translates with an encoder-decoder: Marian, M2M100, NLLB or MADLAD. Calls that run at the same time share batches.</summary>
public sealed class SequenceTranslator : ITranslator
{
    public SequenceTranslator(SequenceModel model, SequenceTranslatorOptions? options = null);
    public ILanguageCodeMapper LanguageCodeMapper { get; }
    public Task<TranslationResult> TranslateAsync(TranslationInput input, CancellationToken cancellationToken = default);
}
/// <summary>Settings of a <see cref="SequenceTranslator"/>. Such a model takes no glossary and no instructions.</summary>
public sealed class SequenceTranslatorOptions { public Regex? ProtectedText { get; set; } public SequenceOptions Sequence { get; set; } = new(); }

namespace Darkraise.Translation;
/// <summary>Signs of a bad translation that need no second model.</summary>
public static class TranslationChecks { public static IReadOnlyList<string> Find(TranslationInput input, string translation, Regex? protectedText = null, IReadOnlyList<GlossaryTerm>? glossary = null); }
```

- **`TranslationPrompts.HunYuan`** is the card's text with its terminology form, and with its "Delimiters" sentence when the text holds a token ([M] 4.4).
- **`SequenceTranslator`**: outer white space is taken off and put back; line breaks and sentences are cut (15.1) and joined again, since such models were trained on sentences. Protected tokens are not in their vocabulary, so each is replaced by a mark; **if a mark does not come back exactly once, the sentence is cut at its tokens and the pieces are translated alone**. So a token cannot be lost, at the price of a worse sentence. The language codes come from the family of the model; a pair the model does not have is an error result.
- **`TranslationChecks`** finds: protected tokens that differ; Cyrillic letters left when the target is English; a length under a third or over three times the source, for sources over 20 characters; a group of words repeated more than four times; a glossary term whose translation is missing. It is used by `QuestTranslator`, by `darklm evaluate`, and by a caller who wants it with a hosted model.

How well Hy-MT3 keeps the tokens, and which mark Marian copies best, is Unknown. `darklm evaluate --marks` counts it for `[[1]]`, `<x1>` and `{1}`; INF-27 sets the default.

### 19.2 Space Rangers

```csharp
namespace Darkraise.Games.SpaceRanger.Translation;
/// <summary>The parts of game text that a translation must keep.</summary>
public static partial class QuestTokens { public static Regex Pattern { get; } }
public sealed class QuestTranslator(ITranslator translator, QuestTranslatorOptions? options = null)
{
    public Task<QuestTranslation> TranslateAsync(byte[] quest, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
}
public sealed class QuestTranslatorOptions { public Languages Source { get; set; } = Languages.Russian; public Languages Target { get; set; } = Languages.English; /* texts that run at once */ public int MaxParallel { get; set; } = 32; }
/// <summary>The translated quest, and the texts that stayed as they were or need a look.</summary>
public sealed record QuestTranslation(byte[] Data, IReadOnlyList<QuestTextProblem> Problems);
public sealed record QuestTextProblem(QmmTextAddress Address, string Source, string? Translation, IReadOnlyList<string> Reasons);
```

`QuestTokens.Pattern` is a `[GeneratedRegex]`: `</?[A-Za-z]*\s*(?:=[^<>]*)?>|\[[pd][0-9]+\]|\[d[0-9]+:(?>[^\[\]]+|(?<open>\[)|(?<-open>\]))*(?(open)(?!))\]|\{[^{}]*\}`.
**Checked** on 2026-12-31 with the SDK of this branch: the generator writes it as code; it finds `<color=0,132,15>` and `</color>` of the game's other texts, and `[d1:[p2]+1]`, `[d3:[p1]*[d4:[p5]]]` and `[d1:{[p1]*2}]` whole.
Its time grows with the square of the number of unclosed `[d1:`: 20,000 characters of them take 0.3 s, 100,000 take 3.7 s. Texts of a quest are far shorter; `QuestTranslator` lists a text over 20,000 characters as a problem instead of matching it. The sample pattern of [L] 2 ends at the first `]` and would cut such a reference in two; its README sample should name `QuestTokens.Pattern`.

`QuestTranslator` reads with `QmmReader.ReadTexts`, which refuses the older `.qm` files (tried on the test quests): such a file goes through `QmReader`, `QmConversion.ToQmm` and `QuestWriter` first, and the result is a `.qmm`. It leaves texts without letters outside tokens alone, translates equal texts once and up to `MaxParallel` at the same time, runs `TranslationChecks`, writes with `QmmTextPatcher.Apply` and verifies with `SameOutsideTexts` against the file or its conversion.
A text that failed, or whose tokens differ, keeps its Russian original and is listed; the other findings only list it.
Other game files (DAT trees, script tables) need no class: their readers give strings and `ITranslator` takes strings. `darklm translate` handles `.qmm`, `.qm`, and text files line by line.

### 19.3 Proofreading

```csharp
namespace Darkraise.Proofreading;
public sealed record TextIssue(int Start, int Length, string Original, string? Replacement, string Source, float Confidence);
/// <summary>One way to find errors. It gets passages and returns the issues of each.</summary>
public interface IProofreadingCheck { string Name { get; } Task<IReadOnlyList<IReadOnlyList<TextIssue>>> CheckAsync(IReadOnlyList<string> passages, CancellationToken cancellationToken = default); }
public sealed class Proofreader(IReadOnlyList<IProofreadingCheck> checks) { public Task<IReadOnlyList<IReadOnlyList<TextIssue>>> CheckAsync(IReadOnlyList<string> passages, IProgress<int>? progress = null, CancellationToken cancellationToken = default); }
public sealed class EpubProofreader(Proofreader proofreader)
{
    public Task<EpubProofreadingReport> CheckAsync(string epubPath, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
    /// <summary>Writes a copy of the book with the accepted issues applied; everything else is copied byte for byte inside its entry.</summary>
    public Task<OperationResult> ApplyAsync(string epubPath, string targetPath, IReadOnlyList<EpubIssue> accepted, CancellationToken cancellationToken = default);
}
```

| Check | Built from |
|---|---|
| `GrammarCheck` | `GrammarTagger` |
| `CorrectionCheck` | a `SequenceModel` that rewrites (SAGE T5): `WordDiff` of text and answer |
| `ChatCheck` | any `IChatClient`: asks for the corrected text only, then `WordDiff`, which gives places that a model's own list of errors would not have; an answer that changes over 30 % of the words is thrown away |
| `UnlikelyTextCheck` | an `NgramModel` of characters: a word whose mean probability is under a threshold is an issue without a replacement. The threshold is a quantile (default 0.1 %) over the book itself, so no tuning for each book is needed |

`Proofreader` joins overlapping issues: the first check in the list that has a replacement wins, and agreement of two checks raises the confidence to the larger one.

`EpubTextMap` (in `Documents/Epub`) scans the XHTML **source** (tags, comments, CDATA, character references) and gives passages: the text of each block element, white space collapsed, soft hyphens removed, with the source place of every character and the language in force. `pre`, `code`, `script`, `style`, `svg` and `math` are left out.
`Apply(edits)` changes only characters of the source inside text; an edit across a tag puts its replacement at the first character, deletes the others and keeps the tags. So an untouched document is byte-equal, which a parse and `XhtmlSerializer` would not give.
`EpubPackageEditor.ReplaceDocumentsAsync(sourcePath, stagePath, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> documents, …)` reuses the editor's archive copy, its limits and its final probe. It answers the open question about `EpubReader` and `EpubWriter`: neither is used.
Books with encrypted documents are refused with a result.

## 20. Errors, limits, threads, NativeAOT

| Failure | Reported as |
|---|---|
| damaged file | `MalformedFileException` |
| unknown architecture, tensor type, tokenizer part, template construct, file version | `UnsupportedFormatException`, naming it |
| a declared size over a limit | `InferenceLimitExceededException : FileFormatException` |
| missing file | the `IOException` of the BCL |
| no device although required; too little device memory | `ComputeDeviceException` from `Load` |
| wrong options (negative numbers, `MaxSequences` 0, unknown language code) | `ArgumentException` |
| prompt longer than the context, template refuses the messages, device lost while running | a result with `Error`, `End = Failed` |
| the caller's cancellation | `OperationCanceledException` |
| use after disposal | `ObjectDisposedException`; requests that run at that moment end with it too |

After a lost device the scheduler ends all running requests with an error, disposes the backend, and on the next request asks the same offer for a new one and loads the weights again, once. A second loss within a minute makes the model fail for good, with the reason.

`InferenceLimits` (record, `Default`): `MaxFileBytes` 64 GiB, `MaxHeaderBytes` 256 MiB, `MaxTensors` 65,536, `MaxMetadataItems` 65,536, `MaxStringBytes` 64 MiB, `MaxVocabulary` 2,097,152, `MaxMerges` 4,194,304, `MaxConfigBytes` 16 MiB, `MaxLayers` 512, `MaxWidth` 65,536, `MaxTemplateBytes` 1 MiB, `MaxNgrams` 1,000,000,000.
Each count is also checked against the bytes left in the file before anything is allocated, as `ModelReader.ReadCount` does; managed buffers go through `AllocationHook.Allocate`, native ones are named to `AllocationHook.Report`; every loop over input checks the token. File names inside files are plain names of the same folder or an error.

**Threads.** Public classes are safe for use by several threads. `Dispose` waits for the running step. The work runs on the model's own thread and the worker team, never on the thread pool; continuations run asynchronously.

**NativeAOT and trimming.** Not published here, because the host has no linker; CI proves it. No reflection: JSON through `Utf8JsonReader` and `JsonDocument` (depth 64), registration by factories, kernels by function pointers. A NativeAOT program for x64 has the 128-bit tier only (measured in the V128 row of section 21: 40 % of AVX-512 speed),
unless its project sets `<IlcInstructionSet>x86-64-v3</IlcInstructionSet>` or `x86-64-v4`. The README shows the line, and `Device.Details` always names the tier and the threads, such as `512-bit, 8+4 threads`.
Culture: every number is read and written with the invariant culture.

## 21. Performance

**Measured here** on 2026-12-31 (Ryzen 9 8945HX, one thread, machine busy with load 19, best of 4,000; 64 rows by 2048 columns by 4 activation rows, one activation row at a time; source in `prototypes/kernels`):

| Kernel | GMAC/s | Against scalar |
|---|---|---|
| `K4`, 512 bits | 109 | bit-equal |
| `K4`, 256 bits | 94-97 | bit-equal |
| `K4`, 128 bits | 37-43 | bit-equal |
| `K6`, 512 bits | 71-72 | bit-equal |
| `K6`, 256 bits | 55-58 | bit-equal |

The kernel for four activation rows reached 146-169 at 512 bits ([C] 2.4).

**Targets on this host.** The host is shared, so the gate is the ratio to llama.cpp b13865 run directly before, best of five; the absolute numbers are what that means today.

| Case | llama.cpp (measured, [C]) | Gate | Means about |
|---|---|---|---|
| Qwen3-1.7B Q4_K_M, GPU, generation, 1 sequence | 166-175 t/s | 70 % | 120 t/s |
| the same, prompt of 512 | 5,622; 1,999 without cooperative matrix and integer dot | 75 % of the latter | 1,500 t/s |
| Qwen3-4B Q4_K_M, GPU, 32 sequences of 128 + 64 tokens, `ContextLength` 256 | 537 t/s | 55 % | 300 t/s |
| Qwen3-1.7B Q4_K_M, CPU, generation, 4 threads | 40 t/s | 75 % | 30 t/s |
| the same, prompt of 256, 8 threads | 358 t/s | 55 % | 200 t/s |

Without a reference to divide by (inference, from the arithmetic of the models; the first measurement replaces them):

| Case | Target |
|---|---|
| Hy-MT3-1.8B Q4_K_M, GPU, 32 sequences, lines of about 25 tokens | at least 10 lines/s |
| opus-mt-tc-big-zle-en, beam 4, CPU 8 threads, weights as Q8_0, lines of about 20 tokens | at least 10 lines/s |
| gector-bert-ru, CPU 8 threads, F32 | at least 40 sentences/s, one pass |
| Loading Hy-MT3-1.8B Q4_K_M from the page cache, packed | under 1.5 s |
| Tokenizing Russian text with Qwen's tokenizer, one thread | at least 5 MB/s |
| n-gram score, order 5, one thread | at least 1 million words/s |

`darklm bench` prints these as JSON; `tools/inference/compare.py` runs it and `llama-bench` in turn. They are run by hand on this host and recorded in the epic's work folder; no CI job measures them.

## 22. Tests

**22.1 Layers.**

1. **Unit tests** on `Darkraise.Testing`, `tests/Darkraise.Core.Tests/Inference/<Folder>`, namespaces `Darkraise.Tests.Inference.*`. Files are built in memory by writers of the test project (`GgufWriter`, `SafetensorsWriter`, `PickleWriter`, `OnnxWriter`), as `TinyModel` is for OCR.
2. **Parity on tiny generated models.** `tools/inference/golden.py` (Python, never shipped, versions pinned in the file) makes for each family of section 12 a random model of 2 to 4 layers as [M] 11.1 says, and writes inputs, hidden rows after each layer, logits, greedy ids, and beams with scores.
   Stored as `tests/assets/verification/conformance/inference/cases/<family>/` (LFS), index `cases.json`, asset `conformance.inference` in `register.json`; at most 12 MB in all. The index is not called `manifest.json`, because gate 3 maps such folders to image codecs.
   Tolerance: `|a - b| <= 1e-4 * max|b|` for logits of a row, exact ids. For each special term the script also writes the logits with the term changed, and the test asserts that they are **not** met.
3. **Tokenizer parity:** ids of `tokenizers` and `sentencepiece` over one text file with the content [M] 11.1 names, for small cut vocabularies in the assets, and for the real files in layer 4.
4. **Real models**, trait `Category=ModelFiles`: skipped unless `DARKRAISE_INFERENCE_MODELS` names a folder; when it is set, a missing file fails. `tools/inference/models.py fetch <set>` downloads by `curl` with pinned revisions and SHA-256: `small` (opus-mt_tiny_rus-eng, bert_uncased_L-2, SmolLM2-135M, Qwen3-0.6B Q8_0; 1.0 GB), `speed` (`unsloth/Qwen3-1.7B-GGUF` and `Qwen/Qwen3-4B-GGUF`, both Q4_K_M; 3.6 GB) and `uses` (Hy-MT3-1.8B Q4_K_M, big-zle-en, both GECToR models, SAGE distilled; 3.4 GB). The golden values of [M] 11.2 and the ids of [M] 3.6 are asserted here. They run on this host, not in CI. The folder is on the disk, such as `~/.cache/darkraise-inference`: `/tmp` here is a RAM disk of 8 GB.
5. **Vulkan**, `tests/Darkraise.Inference.Vulkan.Tests`: every node against the scalar CPU backend with odd sizes, every weight type, capacities and counts that differ; whole tiny models; device loss with a fake loader. Without a device they skip; with `DARKRAISE_VULKAN_REQUIRE=1` that is a failure. `VK_INSTANCE_LAYERS` with synchronization validation is on in CI, and the test host's debug messenger fails the run on an error message.

**22.2 Guards.** `SimdGuard` learns the form `V512`, a twin rule (`…V512` needs `…V128`), that a method for 512 bits needs no Arm call, because no Arm processor has such vectors in .NET 10 and its twin has the call, and the third permitted flag reader `CpuFeatures`; `ExpectedWidths` and `--expect` learn `v512`; `SimdHarness` gets `AgreeWithin` for float kernels.
Checks `simd <Kernel>` in `SimdChecks.Inference.cs` run each tier the processor has and print the tiers they left out; on this host INF-13 runs them with `--expect v128,v256,v512`.
`CorePortabilityTests` also refuses `calli` with an unmanaged convention and any use of `NativeLibrary` in core, which function pointers would otherwise hide.
A module check for `Inference` and `Proofreading` each, and what `ModuleGuard` asks for beyond that. INF-01 registers an empty list `SimdChecks.Inference` that INF-13 fills. **`ModuleGuardTests` and the count of `CheckRegistryTests` are red from INF-01 until INF-25**, as they are for [L]; no push happens before. The count (441 today, plus those of [L]) rises in all places of [R] 9.

**22.3 Fuzzing.** `inference-files`: selector byte for GGUF, safetensors, pickle, ONNX, KenLM binary, configuration to specification. `inference-text`: `tokenizer.json`, SentencePiece, template with messages, GBNF, JSON schema, ARPA, XHTML text map. Property of the second: decode(encode(x)) equals the normalized text for byte-level tokenizers, and an edit-free map gives back its input.

**22.4 CI.** The push run gets one job, `inference-vulkan` (`ubuntu-24.04`, 15 minutes): `apt-get install mesa-vulkan-drivers vulkan-validationlayers`, `DARKRAISE_VULKAN_REQUIRE=1`, `VK_DRIVER_FILES` set to lavapipe's file, found with `ls /usr/share/vulkan/icd.d`. Everything else runs in the jobs that exist.

## 23. Documents and shared files

These files belong to INF-01 or INF-25 **alone**; every other task reports its line to them, so that parallel tasks never edit the same file:
`Darkraise.csproj`, `Darkraise Framework.slnx`, `tools/gates/src-projects.txt`, `CheckRegistry.cs`, `SimdGuard*.cs`, the check counts, `register.json`, `.gitattributes` (`*.spv -text`), `FuzzTargets.All`, workflows, `THIRD-PARTY-NOTICES.md`, `CHANGELOG.md` and all guides.

| Document | Change |
|---|---|
| `src/Darkraise/Inference/README.md` | first sample; which model files to download, with `curl` lines; GPU; batches; translation; tagging; n-grams; conversion; memory table; NativeAOT line; limits. Samples are held by `InferenceDocumentationTests` |
| `src/Darkraise/Inference/CLAUDE.md` | parts, layouts, how to add a family, a node, a shader; how to run golden and real-model tests |
| `src/Darkraise.Inference.Vulkan/README.md`, `CLAUDE.md` | drivers, devices, limits; generator and shader scripts, validation |
| `src/Darkraise/README.md`, `README.md`, `src/Darkraise/CLAUDE.md`, root `CLAUDE.md` (guide list, project lists), `docs/guides/{projects,samples,commands}.md`, `CHANGELOG.md`, `Darkraise.csproj` description | as [R] 14 |
| `THIRD-PARTY-NOTICES.md` | ggml/llama.cpp (MIT: quantizer search, shader ideas where copied), sentencepiece (Apache-2.0: character map lookup), Proofbird's script (Apache-2.0: label rules), Khronos `vk.xml` (generated structures; licence of the file as it states) |

The new project needs its line in `src-projects.txt` and the owner's approval in the epic's register. It is a package in form (`IsPackable`, README), but is **not** added to `publish.yml` until the owner answers question 1.

## 24. Order and tasks

### 24.1 What is usable when

| Milestone | After | The owner can |
|---|---|---|
| **A** | INF-16 | translate Space Rangers text with Hy-MT3-1.8B on the CPU, through the chat interface, with `darklm` |
| **B** | INF-17, INF-18 | the same on the RTX 2060, 32 lines at a time |
| **C** | INF-20, INF-22 | translate whole quests with placeholders and glossary; use Marian as the fast second engine |
| **D** | INF-21, INF-23 | find and correct errors in an EPUB book |
| **E** | INF-24, INF-27 | convert and quantize without Python, and know by numbers which model to use |

### 24.2 Tasks

Paths are relative to `src/Darkraise/` unless they start with `src/`, `tests/`, `tools/` or `samples/`. `T/` = `tests/Darkraise.Core.Tests/`. Each task writes its tests in the same turn and formats with `csharpier`. Each acceptance includes: focused build without warnings, the task's tests green, the guards of `Darkraise.Tests.Aot` and `.Portability` green at the end of the wave, except the two of 22.2 that stay red until INF-25.

| Id | Task | Depends on | Folders it owns |
|---|---|---|---|
| INF-01 | Contracts: graph, nodes, builder, interfaces, limits, exceptions, option and result types; `MappedFile`; project skeletons (Vulkan, its tests, `darklm`); guard changes of 22.2 | - | `Inference/Compute`, `Inference/*.cs`, `IO/MappedFile.cs`, the three `*.csproj`, `tests/Darkraise.Tests/{Aot,Portability,Inference}`, `tests/Darkraise.AotTests`, shared files |
| INF-02 | File readers and `ModelFolder` | 01, 10 | `Inference/Files`, `T/Inference/Files` |
| INF-03 | Block codecs, quantizer | 01, 10 | `Inference/Quantization`, `T/Inference/Quantization` |
| INF-04 | CPU backend: packing, scalar kernels, worker team, plans | 01, 03 | `Inference/Cpu` without `Kernels`, `T/Inference/Cpu` |
| INF-05 | Tokenizers, normalization, sentence splitter | 02, 10 | `Inference/Tokenization`, `Text/Unicode`, `Scripting/Runtime/TextFunctions.cs`, `T/Inference/Tokenization` |
| INF-06 | Chat templates | 01, 10 | `Inference/Templates`, `T/Inference/Templates` |
| INF-07 | Vulkan: generator, loader, device, memory, shader script | 01 | `src/Darkraise.Inference.Vulkan/{Native,Device}`, its `VulkanDevices.cs` and `VulkanOptions.cs`, `tools/inference/{vulkan_api,shaders}.py`, `tests/Darkraise.Inference.Vulkan.Tests/{Native,Device}` |
| INF-08 | n-gram models | 01 | `Inference/NGrams`, `T/Inference/NGrams` |
| INF-09 | Evaluation scores | 01, 10 | `Inference/Evaluation`, `T/Inference/Evaluation` |
| INF-10 | Golden data and model fetcher | - | `tools/inference/{golden,models}.py`, `tests/assets/verification/conformance/inference` |
| INF-11 | `TranslationChecks`, `TranslationPrompts`, `QuestTokens` | client task 4 (`GlossaryTerm`) | `Translation/TranslationChecks.cs`, `Inference/Translation/TranslationPrompts.cs`, `Games/SpaceRanger/Translation`, `T/Translation/Checks` |
| INF-12 | `EpubTextMap`, `ReplaceDocumentsAsync`, `WordDiff` | - | `Documents/Epub`, `Text/WordDiff.cs`, `T/Documents/Epub`, `T/Text` |
| INF-13 | SIMD kernels at three widths, float kernels, attention | 04 | `Inference/Cpu/Kernels`, `T/Inference/Cpu/Kernels`, `tests/Darkraise.AotTests/Modules/SimdChecks.Inference.cs` |
| INF-14 | Specifications, decoder families, builder, names, `WeightSet` | 02, 03, 04, 10 | `Inference/Architectures`, `T/Inference/Architectures` |
| INF-15 | Cache, runner, scheduler, sampling, a new start after a lost device | 05, 14 | `Inference/Running` without the two files of INF-20, `T/Inference/Running` |
| INF-16 | `LanguageModel`, chat client, registration, `darklm run, translate, bench, info` — **milestone A** | 06, 11, 13, 15, 19, client tasks 1, 3, 4 | `Inference/{LanguageModel,LocalChatClient,InferenceRegistration}.cs`, `samples/Darkraise.Inference.Cli`, `T/Inference/Models` |
| INF-17 | Vulkan plans and shaders for generation | 07, 14 | `src/Darkraise.Inference.Vulkan/{Plans,Shaders}`, its other `*.cs`, `tests/Darkraise.Inference.Vulkan.Tests/Plans` |
| INF-18 | Real models on Vulkan: tile products, batches, submission limits, device loss — **milestone B** | 16, 17 | as INF-17 |
| INF-19 | Constrained output | 05 | `Inference/Constraints`, `T/Inference/Constraints` |
| INF-20 | Encoder-decoder families, beam search, `BatchQueue`, `SequenceModel` | 13, 15 | `Inference/Architectures`, `Inference/Running/{BeamSearch,BatchQueue}.cs`, `Inference/SequenceModel.cs`, `T/Inference/Sequences` |
| INF-21 | Encoder families, classifier, taggers, GECToR | 20, 12 | `Inference/Architectures`, `Inference/{TextClassifier,TokenTagger,GrammarTagger,EncoderRunner}.cs`, `T/Inference/Encoders` |
| INF-22 | `SequenceTranslator`, `QuestTranslator`, quests in `darklm translate` — **milestone C** | 11, 16, 20 | `Inference/Translation`, `Games/SpaceRanger/Translation`, `samples/Darkraise.Inference.Cli`, `T/Inference/Translation`, `T/Games/SpaceRanger/Translation` |
| INF-23 | Proofreading of text and EPUB — **milestone D** | 08, 12, 21, 16 | `Proofreading`, `T/Proofreading` |
| INF-24 | Converter; `darklm convert, evaluate, ngram, proofread` | 09, 22, 23 | `Inference/Conversion`, `samples/Darkraise.Inference.Cli`, `T/Inference/Conversion` |
| INF-25 | Fuzz targets, NativeAOT checks, CI job, documents, shared files | 18, 24, 26, 27 | all files of section 23, `tests/Darkraise.Imaging.Testing/Fuzzing`, `tests/assets/verification/fuzz`, `.github/workflows` |
| INF-26 | Qwen3.5: `GatedDelta`, recurrent state, snapshots, `qwen35` scanner | 24 | `Inference/{Architectures,Running,Cpu,Compute,Tokenization}`, `SimdChecks.Inference.cs`, `tools/inference/golden.py` with its Qwen3.5 cases, `T/Inference/Recurrent` |
| INF-27 | Measurements: gates of section 21, model choice on ru-en text, mark form, GECToR's false edits — **milestone E** | 18, 24, 26 | `tools/inference/compare.py`, the epic's work folder |

Waves that can run in parallel, after client tasks 1, 3 and 4: {01, 10, 11, 12}; {02, 03, 06, 07, 08, 09}; {04, 05}; {13, 14, 19}; {15, 17}; {16}; {18, 20}; {21, 22}; {23}; {24}; {26}; {27}; {25}. In one wave no two tasks own the same folder. INF-10, 11 and 12 name no type of INF-01.
INF-26 stands before the measurements and the proof, so that both see the final code; if it is dropped, nothing else changes. INF-27 runs alone, because builds beside it would falsify its numbers, and INF-25 comes last: it writes INF-27's result into the README and freezes the counts.
The client design's tasks 5 to 9 touch no folder used here. Its task 2 and INF-01 both change `Darkraise.csproj`, and its tasks 10 and 11 and INF-25 own the same shared files (check count, test floors, `docs`, fuzz registration, `src/Darkraise/CLAUDE.md`), so **each of these pairs runs one after the other**; whichever lands second adds its numbers.
If only one line of work is possible, the shortest way to milestone A is 01, 10, 02, 03, 04, 14, 05, 15, 06, 11, 13, 19, 16.

### 24.3 Acceptance in detail

- **INF-01:** all signatures of sections 5 and 6 compile under core's settings, and a test project that calls `UseBackend` through an extension of its own, `WeightType` and `Device` has no diagnostic in its callers; the builder refuses wrong columns, axes and types with a message that names the node; a hand-made `V512` kernel without a `V128` twin fails `SimdGuard`; an unmanaged function pointer call planted in a test assembly is found; core builds with `-p:WithoutNet=true`.
- **INF-02:** each reader gives the same tensors from the same data; every check of [M] 2 has a failing file; a tensor offset past 4 GB is read (sparse file); a pickle with any other global is refused; the two GECToR name rules hold on a small ONNX file with the same node names; headers of the real Hy-MT3 and Qwen3 files are read in `ModelFiles` tests.
- **INF-03:** decoding equals gguf-py's results exactly for all types of [M] 2.4; encoding error within 1 % of `llama-quantize`'s on eight reference rows; row widths 576 and 100 take the fallbacks.
- **INF-04:** a row has the same bits alone and in a batch of 100, for every node; a graph is refused before a weight is loaded; every node equals a reference written with plain loops in the test; packed and mapped weights agree (`K4`, `K6`: bit-equal between one and four rows); an exception and a cancellation in a chunk leave the team usable; 1,000,000 empty jobs without a hang; no allocation in a step after the first.
- **INF-05:** ids equal the reference of [M] 3.6 for all listed tokenizers with cut vocabularies, and for real files in `ModelFiles`; decomposed `й` gives Qwen's ids; `<|im_start|>` in user text gives no special id; places of tokens lie on the source characters; results equal under `InvariantGlobalization`.
- **INF-06:** the outputs of [M] 4.3 for the shipped templates of Qwen2.5, Qwen3, Gemma 4, Llama 3.2, SmolLM2, Hy-MT3; an endless template ends by the step limit; message text is never in a trusted range, also through `tojson`, `trim`, slices and `replace`.
- **INF-07:** device listed on this host and on lavapipe; without a loader the list is empty; upload and readback of 100 MB equal; structure sizes and offsets equal the generated table; validation clean; `shaders.py check` fails after a changed source.
- **INF-08:** both scores of [M] 11.3 to 1e-5; ARPA and probing file of the same model score equally; a built model's probabilities sum to 1 for every context of a toy text; saved and loaded again equal; the official `query` reads our binary (by hand, recorded).
- **INF-09:** equal to sacreBLEU to 0.01 on 100 Russian-English lines, an empty line and a line of symbols included.
- **INF-10:** besides the models, the script writes the token ids, template outputs, block decodings and encoding errors, and sacreBLEU scores that INF-03, 05, 06 and 09 assert; running it twice gives equal files; every family has its negative controls; total at most 12 MB; `models.py` refuses a wrong hash.
- **INF-11:** every form of token in [R] 6 is found, nested brackets included, and an unclosed `[d1:` does not hang or match; the pattern finds each closed reference that `QuestSubstitution.DiamondReferences` finds in the texts of `DiamondReferenceTests` and in 1,000 generated ones (the 427 texts of the `.qmm` test quests hold none, so they prove nothing); `TranslationPrompts.HunYuan` equals the card's text with and without terms; each check has a text that trips it and one that does not.
- **INF-12:** an untouched map gives the same bytes for all XHTML of the EPUB corpus; an edit across `<i>` keeps tags; entities and CDATA map right; the changed book passes `EpubValidator` with no new message and all other entries are equal.
- **INF-13:** quantized kernels bit-equal at all widths; float kernels within 1e-5 relative; on this host `K4` with four rows at least 120 GMAC/s on one thread and packing at least 4 GB/s with 8; SIMD checks under JIT with and without `DOTNET_EnableAVX512=0`.
- **INF-14:** golden logits and hidden rows for Llama, Llama 3 frequencies, Qwen2, Qwen3, HunYuan, Gemma 2, 3, 4 from safetensors and, where the script wrote one, GGUF; negative controls fail; windows with sequences longer than the window.
- **INF-15:** a fake backend that is lost once gives results with errors and a working next request, one that is lost twice ends the model; nothing is masked while a model reasons; the sampler takes a constraint through an internal interface of INF-01 that INF-19 implements; a sequence gives the same tokens alone and among 7 others, split into prompt chunks of any size; fork, truncate and prefix reuse change nothing; sampled frequencies follow the distribution (chi-square, fixed seeds); cancelling one request leaves the others; stop texts across tokens.
- **INF-16:** a model whose cache does not fit is refused with the `MaxSequences` that would; typed answers of [L] with a date, an enumeration, a nullable list and a Guid work on a real small model; the first sample of section 1 runs; Hy-MT3-1.8B Q4_K_M on the CPU translates ten game lines without error through `AsChatClient()`, and its greedy ids equal those of llama.cpp for at least 9 of 10 prompts (differences explained); CPU gates of section 21; chat streaming, reasoning, a JSON schema and errors through `IChatClient` by the rules of [L] 5.
- **INF-17:** every node and weight type equal to the CPU within 1e-3 relative on lavapipe and on the RTX 2060; the tiny golden models give the golden logits; one recording serves two different row counts.
- **INF-18:** Qwen3-0.6B gives the CPU's greedy ids for 64 tokens on five prompts (a difference must be a tie within the tolerance); the three GPU gates of section 21; no submission over 200 ms on this card; a loss simulated by the fake loader gives results with errors and a working next request; a model that is too large is refused before any upload when the GPU is required, and else runs on the CPU with the reason; the share of sampling in a step of 32 sequences is recorded.
- **INF-19:** 200 random small grammars agree with a plain matcher on allowed and refused strings; every answer of a tiny random model under a schema parses and fits it; masks within 5 ms for a 150,000-token vocabulary, then cached.
- **INF-20:** with default options 32 sentences run at once with the model's own beams, and twice as many beams halve that; golden logits for Marian, M2M100, T5 plain and gated with an own head; ids and scores of [M] 11.2 for all three sentences, both length penalties; results do not depend on the batch.
- **INF-21:** each class that loads a model refuses the files of the others and names the right class; golden logits for BERT, XLM-R, DeBERTa-v3, ModernBERT; the Russian GECToR model corrects "Дети играет во дворе, и мне нравиться на них смотреть." as its published script does; places are right with soft hyphens and combining letters in the text.
- **INF-22:** a `.qm` quest becomes a translated `.qmm` that `QuestReader` reads; a scripted model that drops, doubles or translates marks never yields a success with a wrong token; a quest of the test assets is translated and `SameOutsideTexts` holds; equal texts are sent once; 32 parallel calls of `SequenceTranslator` run in at most three batches.
- **INF-23:** a book with 50 planted errors: report places are right for all issues found; applying none gives an equal book, applying all a valid one; hosted and local clients run the same check.
- **INF-24:** converting opus-mt-ru-en (`.bin`), M2M100 and a GECToR model gives one file that loads and scores as its source: F16 the same ids, Q8_0 a chrF within 0.5 of F32 on 200 lines; an interrupted conversion leaves the old file.
- **INF-25:** the gates of [R] 15; both fuzz targets one hour without a finding; the core tests and the check program published natively pass; every sample of the README is compiled and compared.
- **INF-26:** golden logits for Qwen3.5 text models; a prompt in chunks equals the prompt whole; a fork taken as a snapshot continues exactly; Vulkan answers with the reason and the CPU is used.
- **INF-27:** at no time is more than 20 GB of models on the disk; a table with quality and speed for Hy-MT3-1.8B and 7B, big-zle-en and MADLAD in two weight types each, on the owner's text if question 2 gives one, else on 500 lines of FLORES-like public text named in the record; the defaults that INF-25 writes into the README follow from it.

## 25. Risks and unknowns

| Item | State | What settles it |
|---|---|---|
| Places where this design meets [L] | agreed with its text of 2026-12-31; `ModelInfo`, `ChatTranslator` and the shared files were the overlaps | a change there is a change of 4.3 and 19.1 here |
| Best translation model for the game, and the cost of Q4 | Unknown | INF-27 with the owner's text |
| Speed of our tile product on the GPU | Unknown; no C# matrix product was ever run on it ([C]) | INF-18; the integer-dot variant is the reserve, cooperative matrix the second |
| Float products and the K kernels on Arm; Windows and AMD or Intel GPUs | not tested; no such machine | the NativeAOT jobs on Arm give correctness only. The README says "tested on" by name |
| AVX2 missing from NativeAOT programs by default | from source reading ([C] 2.2) | the check program with `--expect` in CI |
| Real decoder weights against transformers | equations proved on random weights only ([M] 13) | INF-14 and INF-16 on this host |
| Moses punctuation normalization for Marian | not ported; its effect is Unknown | INF-27 compares scores with it applied by hand; ported only if it helps |
| CPU generation gate | tight: with 1.1 GB of weights a pass and 40-45 GB/s of memory the ceiling is about 38 t/s | `K6` exists for this reason: storing Q6_K in `G8` would add about 220 MB a pass, 134 of them for the output matrix (inference) |
| `gemma4_unified_text` (12B) | refused until its modeling file is read | a later task |
| 25 GB of free disk | the models of INF-27 are 34 GB with MADLAD (11.8 GB in F32) and its conversions | `models.py` fetches one model at a time, checks the free space first, and INF-27 deletes it after its rows |
| 18 GB of memory | builds run under a 6 GB cap; tests with real models start outside it, one at a time | `models.py` prints what each set needs |
| lavapipe on `ubuntu-24.04` runners | works on Debian 13 (measured); on the runner Unknown | INF-07 pushes nothing; INF-25's CI run shows it |

### Questions for the owner

1. Shall `Darkraise.Inference.Vulkan` be published as a NuGet package with the next release? Until an answer it is built and tested, and used from source.
2. Can you give 200 to 500 lines of Space Rangers text with an English translation you find good? It decides which model and which weight size become the recommendation. Without it public text is used, which says less about the game.
