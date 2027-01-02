# Design: `Darkraise.Inference`

Written 2026-12-31 for branch `feat/llm-client` of `/root/darkraise-framework-ai`. It builds on the files in `research/`, which are not repeated, and on the client design beside it, `llm-client-design.md` (**[L]**).
**[R]** = `research/repository.md`, **[M]** = `research/models-and-tokenizers.md`, **[C]** = `research/compute-backends.md`, **[S]** = `research/ctranslate2-and-srhd.md`, with section numbers.
Marks: **measured** (run on this host, by the file named or in the research), **inference**, **Unknown**.

Contents: 1 Result for the user. 2 Goals and limits. 3 Decisions. 4 Layout and dependencies. 5 Public API. 6 Graph and backend contract. 7 CPU backend. 8 Vulkan backend. 9 Model files.
10 Tokenizers. 11 Chat templates. 12 Architectures. 13 Running. 14 JSON answers. 15 Classification and tagging. 16 n-gram models. 17 Weight types. 18 Evaluation. 19 Translation and proofreading.
20 Errors, limits, threads. 21 NativeAOT and speed. 22 Tests. 23 Documents and shared files. 24 Order and tasks. 25 Risks and unknowns.

## 1. Result for the user

The owner's translator for Space Rangers, on the processor, in a natively published program, with no Python:

```csharp
using MarianTranslator translator = MarianTranslator.Load("srhd-translation", SpaceRangerText.Configure);
TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
```

Many texts at once, on the graphics card when there is one:

```csharp
using MarianTranslator translator = MarianTranslator.Load("srhd-translation", o =>
{
    SpaceRangerText.Configure(o);
    o.Device = DevicePreference.PreferGpu;
});
IReadOnlyList<MarianTranslation> lines = await translator.TranslateManyAsync(texts);
```

A decoder language model, by itself or in place of a hosted one:

```csharp
using LanguageModel model = LanguageModel.Load("Qwen3-1.7B-Q4_K_M.gguf");
Console.WriteLine((await model.AskAsync("Why is the sky blue?")).Text);
IChatClient client = model.AsChatClient();
```

## 2. Goals and limits

**In scope,** in this order: the Marian translator on the CPU (milestone A), the same on the GPU (B), decoder language models through `IChatClient` (C), classifiers and taggers (D), n-gram models and the proofreading of EPUB books (E).

Three rules of the owner shape everything:

1. The engine, its Vulkan backend included, is part of the core library `src/Darkraise`. There is no project and no package of its own.
2. Everything works in a NativeAOT program and is fast there: no reflection, no dynamic code, nothing that only the JIT can do.
3. Nothing is shipped or published by this epic.

**Left out, with the reason.**

| Left out | Why |
|---|---|
| Training, fine-tuning, LoRA | the owner's decision; 6.4 says what keeps it possible |
| M2M100, NLLB, small100, T5, MADLAD, SAGE, opus-mt-tc-big-zle-en | the owner's own Marian model translates; correction is done by GECToR and by chat models |
| Gemma 2, 3 and 4, Qwen3.5, Phi, Ministral, mixtures of experts | each needs mechanisms that nothing else here uses, and no use names them. Llama, Qwen2, Qwen3 and HunYuan share one form |
| DeBERTa, ModernBERT | no use names a model of theirs; BERT and XLM-R cover classifiers and both GECToR models |
| A converter and a writer for a file format of our own | it existed for the large F32 models that are gone; every remaining model is published in a form the engine reads |
| Making K-quants (Q4_K and others), an importance matrix, 1- to 3-bit types | GGUF files are downloaded ready-made; only int8 is made, while loading |
| Weights read in place from the mapped file | the models fit into memory; one path less in every kernel. Too large a model is refused with numbers |
| The GBNF notation as input | only JSON schemas are asked for; the grammar stays an internal form |
| BLEU | chrF++ is what the owner's model card reports; BLEU needs a tokenizer of its own |
| Beam rules of transformers | one rule for all sequence models, CTranslate2's (13.4) |
| Images, audio and tool calls on local models | no use; the chat client answers with a clear error |
| Vulkan on macOS, several GPUs, one model split over CPU and GPU | no system driver on macOS; the models fit into 12 GB |
| Cooperative matrix shaders, speculative decoding | later speedups; nothing blocks them |
| A model downloader | the README lists the files; it would tie `Inference` to `Net` |
| NFKC tables | no supported tokenizer asks for them; one that does is refused by name |

The command-line program `darklm` is only a sample, `samples/Darkraise.Inference.Cli`, a thin front of library types.

## 3. Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | **A recorded graph at operator level**, compiled by the backend to a plan | Vulkan records commands once and submits them for every token; an empty submission costs 11-20 us (measured), so hundreds of eager operators a token would cost more than the arithmetic. The CPU backend walks the same list |
| D2 | **Batches are ragged: a flat list of rows**, each with its own key range. No padding and no mask matrix | one attention operator serves encoders, decoders, cross attention and unequal lengths |
| D3 | **One packed layout of 16 rows for every vector width** | measured: the same layout is fastest or near it at 512, 256 and 128 bits, and integer results are bit-equal at each width |
| D4 | Int8 weights with one scale a row (`R8`), activations quantized a row at a time, as CTranslate2 does | exactly the file's numbers and the reference's arithmetic ([S] 3), so there is something to compare with |
| D5 | **"The same ids" is not a test for int8.** Parity is exact in F32 and on tiny models; for the real int8 model the agreement must be at least that of CTranslate2 with itself | measured: CTranslate2 gives the same ids in only 53 of 120 texts when it changes from AVX2 to AVX-512, because rounding makes differences of 1e-7 large ([S] 3) |
| D6 | **Output vocabulary of the target language only**, by default | 32,258 of 62,779 rows; the reference never wrote another one in 24,527 tokens. Half of the projection work is saved and leftover Cyrillic is nearly excluded (measured) |
| D7 | **Placeholders are kept by constrained beam search**, then checked; a text that fails is translated by sentences, and then what stands between its tags; one that still fails is an error, never a success with a wrong token | measured: 286 of 300 intact without the constraint, 296 with it, at the same chrF++. The other 4 are endless repetitions, which the length limit finds ([S] 8.2) |
| D8 | Beams share cache rows through a table of row numbers | copying the cache of a beam costs up to about 5 MB a sentence and step at 50 tokens, more than the arithmetic (inference from the sizes); the prototype has no copies |
| D9 | The backend contract is internal, and the loader chooses the backend by the plain option `Device` | both backends are in core and nobody outside writes one |
| D10 | Vulkan 1.3 is the minimum. A missing loader, driver or feature is an ordinary state with a reason, never an exception, unless the caller requires the GPU | core must stay silent on a machine without Vulkan |
| D11 | Shaders are GLSL, compiled by a script, committed as **one compressed resource** | about 100 KB in an assembly of 25.6 MB, under 1 % (inference from one measured shader, [S] 10); run-time compilation costs llama.cpp 23 s |
| D12 | The module has its own processor probe, `CpuTier` with 512 bits | the `Remote` module set the precedent; widening the library's `SimdWidth` would touch every kernel |
| D13 | Kernels test `Avx2.IsSupported`, `Fma.IsSupported` and `Avx512BW.IsSupported` and call these classes, never `Vector256` operators under `Vector256.IsHardwareAccelerated` | in a NativeAOT program these answers differ ([S] 9) |
| D14 | Weights are packed at load, always | packing is fast (the owner's model loads in 0.1 s, measured) and leaves one form for each type |
| D15 | One reader interface over CTranslate2, PyTorch `.bin`, GGUF, safetensors and ONNX initializers, and one canonical set of tensor names | the names differ by container, the models do not |
| D16 | `ITranslator` stays as it is. **Calls that run at the same time share batches inside the engine**; `MarianTranslator` also takes a list | users of the interface outside this repository are Unknown |
| D17 | Loading throws `FileFormatException` types; running returns results | the framework's rule and its precedent for files |
| D18 | Only tiny generated models are committed. Tests with real models run when a folder of them is named. **Text of the game is never in the repository, a fixture, a log or a test message, and never sent anywhere** | licence and size |
| D19 | KenLM is implemented from the description in [M] 10, without reading its source | its licence is believed to be LGPL |

## 4. Layout and dependencies

### 4.1 Folders

```
src/Darkraise/Inference/                 namespace Darkraise.Inference: the public classes a user meets
  .editorconfig  README.md  CLAUDE.md
  ModelLoadOptions.cs ComputeDevice.cs GpuDevices.cs LocalModelInfo.cs InferenceLimits.cs InferenceExceptions.cs InferenceRegistration.cs
  LanguageModel.cs LanguageModelOptions.cs GenerationOptions.cs GenerationResult.cs LocalChatClient.cs
  TextClassifier.cs TokenTagger.cs GrammarTagger.cs
  Compute/          graph, nodes, builder, backend and plan contracts, BackendSelector      internal
  Cpu/              backend, plans, worker team, CpuTier, packing; Kernels/                 internal
  Vulkan/           Native/ Device/ Plans/ Shaders/                                         internal
  Files/            containers, ProtobufReader, ModelFolder, name maps' input               internal
  Quantization/     decoding of GGUF block types, int8 rows                                 internal
  Tokenization/     TextTokenizer (public), normalizers, scanners, Unigram, Bpe, WordPiece, SentenceSplitter
  Templates/        chat templates                                                          internal
  Architectures/    specifications, families, builder, names                                internal
  Running/          BeamSearch, MarkerConstraint, BatchQueue, KeyValueCache, GenerationScheduler, samplers   internal
  Constraints/      OutputConstraint (public), grammar, JSON schema, matcher
  NGrams/           NgramModel, NgramModelBuilder, NgramOptions
  Evaluation/       TranslationScores, TaggingScores
  Translation/      MarianTranslator, MarianTranslatorOptions, MarianTranslation, MarkerProtection, TranslationPrompts
src/Darkraise/IO/                        + MappedFile (internal, read-only)
src/Darkraise/Llm/, src/Darkraise/Translation/   owned by [L]; + Translation/TranslationChecks.cs
src/Darkraise/Games/SpaceRanger/Translation/     SpaceRangerText, QuestTranslator
src/Darkraise/Proofreading/              Proofreader, checks, EpubProofreader
src/Darkraise/Documents/Epub/            + EpubTextMap, EpubPackageEditor.ReplaceDocumentsAsync
src/Darkraise/Text/                      + WordDiff (internal), Unicode/Normalization.cs (internal)
samples/Darkraise.Inference.Cli/         darklm
tests/Darkraise.Core.Tests/{Inference,Translation,Proofreading}/   on Darkraise.Testing; Vulkan in Inference/Vulkan
tools/inference/                         golden.py, models.py, shaders.py, vulkan_api.py, compare.py (developer tools only)
```

### 4.2 Direction of dependencies

All folders may use the types of the root namespace and `Darkraise.IO`. Beyond that:

- `Cpu` and `Vulkan` use `Compute` and `Quantization`, never each other. Only `Compute/BackendSelector.cs` names both.
- `Tokenization` uses `Files`. `Constraints` uses `Tokenization`. `Architectures` uses `Compute`, `Files` and `Quantization`.
- `Running` uses `Compute`, `Architectures`, `Tokenization` and `Constraints`. `Translation` and the public classes use all.
- `Templates`, `NGrams` and `Evaluation` use none of the others.
- `Inference` names of `Darkraise.Llm` only the namespace itself, never a provider's, and never `Darkraise.Net`, so a build with `-p:WithoutNet=true` keeps it. [L] 3.1 promises the same from its side.

`InferenceLayeringTests` (xUnit, `tests/Darkraise.Tests/Inference`, with `IlTypeReferences`) holds these lines.

### 4.3 The chat interface

`LocalChatClient` (internal, from `AsChatClient()`) implements `Darkraise.Llm.IChatClient` by the rules of [L] 5. It validates with `ChatRequests.Validate`, and `CompleteAsync` reads `StreamAsync` to its end with `ChatUpdates.ReadResponseAsync` ([L] 4.5), both internal to core.
`Provider` is `local`, `Model` is `LocalModelInfo.Name`; disposing the client does not dispose the model. `Headers` is empty and `Raw` is null.

| Of `ChatRequest` | Here |
|---|---|
| `System`, text parts | the chat template's messages; a family without a system role gets the text before the first user message, as its template does, or the template's own error |
| `MaxOutputTokens`, `Temperature`, `TopP`, `TopK`, `MinP`, `RepetitionPenalty`, `Seed`, `StopSequences` | the members of `GenerationOptions`; a seed is folded to 32 bits. `TopP`, `TopK`, `MinP` and `Seed` give a warning when neither the request nor the model has a temperature, because nothing is drawn then |
| `Reasoning` | `None` gives `Thinking = false`, any level `true`; a template without the switch gives a warning, for `None` only when the model knows `</think>`. With the switch, `Minimal`, `Low` and `Medium` give one too, because the model reasons in full or not at all |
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
| the model has no template | `Unsupported`, naming `LanguageModelOptions.ChatTemplate` |
| options that cannot be, such as a temperature below 0 | `InvalidRequest` |
| device lost | `ServerError`, which is transient: the next request loads again (section 20) |
| `PromptTokens`, `CachedTokens`, `AnswerTokens` | `InputTokens`, `CacheReadTokens`, `OutputTokens`; reasoning is counted in the last |

`GenerationResult` therefore has an internal `Failure` kind beside its public `Error` text.

## 5. Public API

XML summaries are part of the signature; `CS1591` is an error in the folder. A record cannot hold function pointers (CS8908). INF-01 compiles all signatures of 5.1 and 5.2 first; those of later milestones are compiled by the task that owns them.

### 5.1 What every model has

```csharp
namespace Darkraise.Inference;

/// <summary>How a model is loaded.</summary>
public class ModelLoadOptions
{
    /// <summary>What the model runs on. The default is the processor.</summary>
    public DevicePreference Device { get; set; }
    /// <summary>A part of the graphics card's name; null takes the best one that is no processor.</summary>
    public string? GpuName { get; set; }
    /// <summary>The threads on the processor; 0, the default, takes two thirds of the logical processors.</summary>
    public int Threads { get; set; }
    /// <summary>Stores weights as 8-bit rows while loading, where the file has 16 or 32 bits. The default is true on the processor and false on a graphics card.</summary>
    public bool? QuantizeWeights { get; set; }
    /// <summary>The sizes that a file may declare.</summary>
    public InferenceLimits Limits { get; set; } = InferenceLimits.Default;
}

public enum DevicePreference
{
    Cpu,
    /// <summary>The graphics card, or the processor when there is none that fits; <see cref="ComputeDevice.FallbackReason"/> says why.</summary>
    PreferGpu,
    /// <summary>The graphics card, or loading fails.</summary>
    RequireGpu,
}

/// <summary>What a model runs on, and why it is not what was asked for.</summary>
/// <param name="Details">The instruction set and the threads, such as <c>256-bit, 8 threads</c>, and what the program lacks to be faster.</param>
public sealed record ComputeDevice(string Name, string Backend, string Details, string? FallbackReason);

/// <summary>The graphics cards that a model could run on.</summary>
public static class GpuDevices
{
    /// <summary>Empty on a machine without a Vulkan driver, which is not an error.</summary>
    public static IReadOnlyList<GpuDevice> List();
}
public sealed record GpuDevice(string Name, Version ApiVersion, long MemoryBytes, long FreeMemoryBytes, string? WhyUnusable);

/// <summary>What the files of a model say. (<c>Darkraise.Llm.ModelInfo</c> is an entry of a provider's list.)</summary>
public sealed record LocalModelInfo(string Name, string Architecture, long Parameters, int LayerCount, int ContextLength, string WeightTypes, bool HasChatTemplate);
public readonly record struct ModelLoadProgress(long LoadedBytes, long TotalBytes);
```

### 5.2 The translator

```csharp
namespace Darkraise.Inference.Translation;

/// <summary>Translates with a Marian model, such as the opus-mt models and what was trained from them. Calls that run at the same time share batches.</summary>
public sealed class MarianTranslator : ITranslator, IDisposable
{
    /// <summary>Loads a folder with the model of CTranslate2 or of transformers (<c>pytorch_model.bin</c>).</summary>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="ComputeDeviceException">The caller requires a graphics card that is missing or too small.</exception>
    public static MarianTranslator Load(string path, Action<MarianTranslatorOptions>? configure = null);
    public static Task<MarianTranslator> LoadAsync(string path, Action<MarianTranslatorOptions>? configure = null, CancellationToken cancellationToken = default);

    public LocalModelInfo Info { get; }
    public ComputeDevice Device { get; }
    public ILanguageCodeMapper LanguageCodeMapper { get; }
    /// <summary>Translates one text. A pair of languages that the model does not have is an error of the result.</summary>
    public Task<TranslationResult> TranslateAsync(TranslationInput input, CancellationToken cancellationToken = default);
    /// <summary>Translates texts of any number and length; the results keep the order.</summary>
    public Task<IReadOnlyList<MarianTranslation>> TranslateManyAsync(IReadOnlyList<string> texts, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
    public void Dispose();
}

public sealed class MarianTranslatorOptions : ModelLoadOptions
{
    /// <summary>Finds values that stay as they are and may change their place in the sentence, such as names in brackets.</summary>
    public Regex? Placeholders { get; set; }
    /// <summary>Finds tags of the text's form, which stay as they are and keep their order, such as colours and line breaks.</summary>
    public Regex? FormatTags { get; set; }
    public Regex? Formulas { get; set; }       // values with the marker ⦃F0⦄, where the model knows it
    /// <summary>A word for the kind of text that the model was trained with, such as <c>ui</c> or <c>dialog</c>; null for none.</summary>
    public string? Category { get; set; }
    /// <summary>A text that is a term as a whole gets its translation without the model.</summary>
    public IReadOnlyList<GlossaryTerm> Glossary { get; set; } = [];
    /// <summary>The translations that are followed at the same time. One is nearly twice as fast as the default of 4.</summary>
    public int Beams { get; set; } = 4;
    /// <summary>Lets the model write all its tokens, also those that only the source language has.</summary>
    public bool UseWholeVocabulary { get; set; }
}

/// <summary>A translation, or why there is none.</summary>
/// <param name="Score">The mean log-probability of a token; useful to list the least certain translations first.</param>
/// <param name="WasSplit">Whether the text was translated in parts, because it was too long or failed as a whole.</param>
public sealed record MarianTranslation(string? Text, string? Error, double Score, bool WasSplit);
```

```csharp
namespace Darkraise.Games.SpaceRanger.Translation;
/// <summary>The parts of game text that a translation must keep.</summary>
public static partial class SpaceRangerText
{
    public static Regex Placeholders { get; }
    public static Regex FormatTags { get; }
    public static Regex Formulas { get; }
    /// <summary>Both, for a <see cref="ChatTranslatorOptions.ProtectedText"/>.</summary>
    public static Regex ProtectedText { get; }
    public static void Configure(MarianTranslatorOptions options);
}
```

### 5.3 Language models

```csharp
/// <summary>A decoder language model, loaded and ready. Several threads may use one at the same time; their requests share batches.</summary>
public sealed class LanguageModel : IDisposable
{
    public static LanguageModel Load(string path, Action<LanguageModelOptions>? configure = null);
    public static Task<LanguageModel> LoadAsync(string path, Action<LanguageModelOptions>? configure = null,
        IProgress<ModelLoadProgress>? progress = null, CancellationToken cancellationToken = default);
    public LocalModelInfo Info { get; }
    public ComputeDevice Device { get; }
    public TextTokenizer Tokenizer { get; }
    /// <summary>The most tokens of a prompt and its answer together.</summary>
    public int ContextLength { get; }
    /// <summary>Answers one user message, written through the model's chat template.</summary>
    public Task<GenerationResult> AskAsync(string message, GenerationOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Continues a text as it is, without a template. Special tokens in it stay text. The last update holds the whole result.</summary>
    public IAsyncEnumerable<GenerationUpdate> StreamAsync(string text, GenerationOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>The model behind the interface that the hosted providers have. Disposing the client leaves the model alone.</summary>
    public IChatClient AsChatClient();
    public void Dispose();
}

public sealed class LanguageModelOptions : ModelLoadOptions
{
    /// <summary>The tokens one sequence may have, prompt and answer. The default is the model's own limit, at most 4096.</summary>
    public int? ContextLength { get; set; }
    /// <summary>The texts that run at the same time; the cache is reserved for all of them.</summary>
    public int MaxSequences { get; set; } = 4;
    /// <summary>The threads for steps of a few rows, which wait for memory; 0, the default, takes 4 at most.</summary>
    public int GenerationThreads { get; set; }
    /// <summary>A template in place of the model's own.</summary>
    public string? ChatTemplate { get; set; }
    /// <summary>The clock that templates read.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;
}

/// <summary>How an answer is made. What is null comes from the model's own settings, and without those is the plain choice.</summary>
public sealed record GenerationOptions
{
    public int? MaxTokens { get; init; }
    /// <summary>0 always takes the likeliest token.</summary>
    public float? Temperature { get; init; }
    public float? TopP { get; init; }
    public int? TopK { get; init; }
    public float? MinP { get; init; }
    public float? RepetitionPenalty { get; init; }
    /// <summary>The same seed gives the same answer on the same processor, whatever else runs.</summary>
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
    public string? Reasoning { get; init; }
    public GenerationEnd End { get; init; }
    public int PromptTokens { get; init; }
    public int CachedTokens { get; init; }
    public int AnswerTokens { get; init; }
    /// <summary>What failed, for the user; null when nothing did. The text is then what was made before.</summary>
    public string? Error { get; init; }
    public bool IsSuccess => Error is null;
}
public enum GenerationEnd { Complete, StopText, TokenLimit, ContextFull, Failed }
public readonly record struct GenerationUpdate(string Text, bool IsReasoning, GenerationResult? Result);

namespace Darkraise.Inference.Tokenization;
/// <summary>Turns text into a model's numbers and back. Thread-safe.</summary>
public sealed class TextTokenizer
{
    public int VocabularySize { get; }
    /// <summary>Text that looks like a special token stays text.</summary>
    public IReadOnlyList<int> Encode(string text);
    public int Count(string text);
    public string Decode(IReadOnlyList<int> tokens, bool skipSpecial = true);
}

namespace Darkraise.Inference.Constraints;
/// <summary>What an answer must look like, whatever the model would rather write.</summary>
public sealed class OutputConstraint
{
    /// <summary>Any JSON object or list.</summary>
    public static OutputConstraint Json { get; }
    /// <exception cref="ArgumentException">The schema uses a keyword that is not supported; the message names it.</exception>
    public static OutputConstraint FromJsonSchema(JsonObject schema);
}
```

### 5.4 Encoders, n-grams, scores

```csharp
namespace Darkraise.Inference;
/// <summary>Gives a text one of the labels a model was trained with: BERT, RoBERTa, XLM-R.</summary>
public sealed class TextClassifier : IDisposable
{
    public static TextClassifier Load(string path, Action<ModelLoadOptions>? configure = null);
    public IReadOnlyList<string> Labels { get; }
    public Task<IReadOnlyList<Classification>> ClassifyAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
}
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
public readonly record struct TextEdit(int Start, int Length, string Replacement, float Probability);
/// <summary>What is null comes from the model's <c>gector-meta.json</c>.</summary>
public sealed record GrammarOptions { public float? KeepBonus { get; init; } public float? MinimumProbability { get; init; } public int MaxPasses { get; init; } = 5; }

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
    /// <summary>The probability of each unit with its place, to find damaged text.</summary>
    public IReadOnlyList<NgramUnitScore> ScoreUnits(string sentence);
    /// <summary>Writes a KenLM probing binary.</summary>
    public void Save(string path);
}
public enum NgramUnit { Word, Character }
public readonly record struct NgramScore(double Log10Probability, int Units, int UnknownUnits);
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
    public IReadOnlyList<int> MinimumCounts { get; init; } = [];
    public bool AllowFallbackDiscounts { get; init; }
    public long MaxNgrams { get; init; } = 50_000_000;
}

namespace Darkraise.Inference.Evaluation;
public static class TranslationScores
{
    /// <summary>chrF as sacreBLEU counts it, from 0 to 100; a word order of 2 is chrF++.</summary>
    public static double Chrf(IReadOnlyList<string> translations, IReadOnlyList<string> references, int wordOrder = 2);
}
public static class TaggingScores
{
    /// <summary>Precision, recall and F of spans that must agree in place and label.</summary>
    public static SpanScore Spans(IReadOnlyList<IReadOnlyList<LabelledSpan>> found, IReadOnlyList<IReadOnlyList<LabelledSpan>> expected, double beta = 1);
    /// <summary>Joins words with <c>B-</c> and <c>I-</c> labels into spans.</summary>
    public static IReadOnlyList<LabelledSpan> FromTags(IReadOnlyList<TaggedWord> words);
}
public readonly record struct LabelledSpan(int Start, int Length, string Label);
public readonly record struct SpanScore(double Precision, double Recall, double F, int Found, int Expected, int Correct);
```

A file of the wrong kind is refused by name: `LanguageModel.Load` of a Marian folder names `MarianTranslator`, and the same for every other pair. The three encoder classes share one internal `EncoderRunner`.

### 5.5 Registration

```csharp
public static class InferenceRegistration
{
    /// <summary>Adds a <see cref="MarianTranslator"/>, also as <see cref="ITranslator"/>. It is loaded when it is first asked for and lives as long as the container.</summary>
    public static IServiceRegistry AddMarianTranslator(this IServiceRegistry registry, string path, Action<MarianTranslatorOptions>? configure = null);
    /// <summary>Adds a <see cref="LanguageModel"/> and its <see cref="IChatClient"/>, both under <paramref name="key"/> when it is given.</summary>
    public static IServiceRegistry AddLanguageModel(this IServiceRegistry registry, string path, Action<LanguageModelOptions>? configure = null, string? key = null);
}
```

`container.AddLanguageModel("hy-mt3.gguf", key: "local"); container.AddChatTranslator(o => ..., clientKey: "local");` works with the committed `AddChatTranslator`. The other classes need no method: `AddSingleton(_ => TextClassifier.Load(path))` is as short.

## 6. Graph and backend contract

Namespace `Darkraise.Inference.Compute`, internal.

### 6.1 Values

Every value is a matrix of rows and columns. Heads are an attribute of operators, not a dimension. The row count of a value belongs to a `GraphAxis`, which has a capacity when the plan is compiled and a count when it runs.

- `Input` is F32 or I32 and is written by the host before each run. `State` lives between runs: F16 or F32, `[capacity rows, columns]`. `Constant` is an F32 table given with the graph (positions, rotary frequencies). `Result` is F32. `Weight` is any `TensorType`.
- A weight or a state is in the graph by name, type and size alone, so a graph can be made and refused before anything is loaded; `Compile` binds the names.
- `TensorType { F32, F16, BF16, I32, I8Row, Q4_0, Q5_0, Q5_1, Q8_0, Q4_K, Q5_K, Q6_K }`. `I8Row` is int8 with one F32 scale a row.

### 6.2 Nodes

Each node is a sealed record derived from `GraphNode`; a backend refuses one it does not know. The first group is all that milestone A needs.

| Node | Meaning | From |
|---|---|---|
| `GetRows(weight, ids, scale)` | rows of a weight, as F32; id -1 gives zeros | INF-01 |
| `Product(x, weight, bias?, activation)` | `activation(x * weightᵀ + bias)`: `[rows, in]` by `[out, in]` gives `[rows, out]`; none, relu, swish, gelu | INF-01 |
| `AddNormalize(x, y, gamma, beta, epsilon)` | layer norm of `x + y` | INF-01 |
| `Add(a, b)`, `Slice(x, start, columns)`, `SelectRows(x, indexes)` | columns of a fused projection; the rows whose logits are wanted | INF-01 |
| `StoreRows(state, x, targets)` | writes rows to a state; the only node that changes anything | INF-01 |
| `Attention(q, keys, values, ranges, table?, heads, keyValueHeads, headWidth, scale)` | 6.3 | INF-01 |
| `SelectLargest(x, kept, count)` | what a search needs of the logits, below; only on a graphics card | INF-13 |
| `Normalize(x, weight, epsilon, width)` | RMS norm over each `width` columns | INF-16 |
| `Multiply(a, b)`, `Unary(x, kind)` | silu, gelu, tanh | INF-16 |
| `Rotate(x, positions, frequencies, headWidth, magnitude)` | rotary positions on halves `x[i], x[i + d/2]` | INF-16 |

A search on a graphics card does not read whole rows of logits, because that took a third of a step ([milestone-b.md](milestone-b.md)). `SelectLargest` gives the host, for each row, the first `kept` columns, the `count` largest others with their columns, and the logarithm of the sum of `e^x` of all that are left. So log-probabilities stay exact.
The columns that a search has rules for, the end and the markers, are the first ones and always there; `count` is twice the beams and the 16 tokens that the ban on repetition can forbid. Only a backend with `SelectsLargest` gets the node; the processor's reads the rows where they are.

### 6.3 Attention over ranges

`keys` and `values` are rows of a key store: a state (decoder cache, stored encoder output) or a result of the same run (encoder). `ranges` is an I32 input `[rows, 2]` that the host fills for each query row: `first` and `count`.
Without a table, key `j` of the query is row `first + j`. With one, it is row `table[first + j]`, where `table` is an I32 input the host fills too.

| Case | Keys |
|---|---|
| encoder, sentence that starts at row `a` with `n` rows | `a`, `n` |
| cross attention | the rows of the sentence's encoder output; all beams share them |
| beam search | table: the cache rows of the beam's own ancestors |
| language model, slot `s`, position `p`, `C` rows a slot | `s*C`, `p+1` |

Rows of a batch are stored before attention reads them, and a query never sees later positions, so prompt chunks and single steps mix freely.

### 6.4 Contracts

```csharp
internal interface IComputeBackend : IDisposable
{
    ComputeDevice Device { get; }
    /// <summary>Null when the weights and states fit into the memory, else the reason with both numbers.</summary>
    string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states);
    /// <summary>The same with the largest graphs of the model, for a backend that counts their results and may not know a node.</summary>
    string? WhyTooLarge(ModelMemory memory) => WhyTooLarge(memory.Weights, memory.States);
    IComputeWeight LoadWeight(WeightRequest request, IWeightSource source);
    IComputeState CreateState(StateRequest request);
    void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies);
    IComputePlan Compile(ComputeGraph graph, IReadOnlyDictionary<string, IComputeWeight> weights, IReadOnlyDictionary<string, IComputeState> states);
}
internal interface IComputePlan : IDisposable
{
    Span<int> Integers(GraphValue input);
    Span<float> Floats(GraphValue input);
    /// <exception cref="ComputeDeviceException">The device was lost or ran out of memory; the backend cannot be used again.</exception>
    void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken);
    /// <summary>The rows of an output of the last run; valid until the next one.</summary>
    ReadOnlySpan<float> Read(GraphValue output);
}
```

`BackendSelector` makes the choice, in this order: the option asks for the CPU; no loader, driver or device with the features; `WhyTooLarge`. Each of the last two gives the CPU backend with the reason in `ComputeDevice.FallbackReason`, or a `ComputeDeviceException` with the same text for `RequireGpu`. Nothing has been uploaded by then.
The CPU backend is asked `WhyTooLarge` too (at most 60 % of `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes`); when it refuses, loading fails with the reason.

A backend runs one plan at a time and locks for it. A model never runs on two backends.
The runner compiles one plan for each capacity of rows out of the powers of two up to its largest batch, when it is first needed, and sets the true count for each run. Plans of one backend share scratch memory.

**Room for training:** the graph has no hidden change of state but `StoreRows`; every node is differentiable or an index; float kernels exist for all of them; weights are named values, not baked into plans. Missing on purpose: gradients, optimizers, weight writes.

## 7. CPU backend

### 7.1 Tiers

`internal enum CpuTier { Scalar, V128, V256, V512 }`. `CpuFeatures.Best` is the module's only reader of the acceleration flags: V512 when `Avx512BW.IsSupported`, V256 when `Avx2` and `Fma`, else V128 when `Vector128.IsHardwareAccelerated`.
`CpuKernels` is a sealed class of `delegate* managed` pointers chosen once. Kernels have `[MethodImpl(MethodImplOptions.AggressiveOptimization)]` (without it the JIT ran them at an eighth of the speed, measured).
Arm gets `AdvSimd` widening products; its `Dp` is used only after a measurement on an Arm machine.

### 7.2 Packed layouts

16 rows are interleaved. A line is 64 bytes: 4 columns of each of the 16 rows. Rows are filled up to a multiple of 16 with zeros.

| Layout | Content | From | Task |
|---|---|---|---|
| `R8` | lines of i8 over the whole width; `f32 Scale[16]` a panel | `I8Row`, exact | INF-06 |
| `F` | `f32[16]` for each column | F32, F16, BF16, exact | INF-06 |
| `K4` | blocks of 256 columns, 2368 bytes: `f16 D[16]`, `f16 DMin[16]`, `u8 Scales[8][16]`, `u8 Mins[8][16]`, 32 lines of two nibbles | Q4_K, exact | INF-16 |
| `K6` | 3392 bytes: `f16 D[16]`, padding, `i8 Scales[16][16]`, for each 16 columns two lines of nibbles and one of the upper bits | Q6_K, exact | INF-16 |
| `G8` | 5120 bytes: 8 groups of 32 columns with `f32 Scale[16]`, `f32 Offset[16]`, 8 lines of i8 | Q8_0, Q4_0, Q5_0, Q5_1, Q5_K, up to one rounding | INF-16 |

**The product with `R8`** is CTranslate2's ([S] 3), and its scalar form is the definition:

```
s = 127 / max|x| (1 for zeros)      q = round_half_even(x * s + 128) - 128
i32 = Σ q * w                       y = i32 * (1 / s) / scale + bias, then the activation
```

The vector form is the sign trick: `|q|` as unsigned bytes times `w` with the sign of `q`; two products fit into 16 bits (at most 32,258). There is one kernel for four activation rows and one for one row. The K layouts quantize 256 columns at a time with sums of 16, as [C] 2 describes.

Integer products are bit-equal at all widths and for any number of rows; they never use FMA. Float products may use FMA and are compared within a tolerance.
A value that is not finite ends the run with an error, because it would hide in the integers.

### 7.3 Other kernels

- `exp` by a polynomial of degree 6 at each width; swish, gelu, softmax and the sum for log-probabilities use it. Best tokens are found by a vector comparison with the current bound.
- Attention: one kernel for every case, four keys at a time in a fixed lane order, a softmax over the row's own `count`, scaled sums of the values. Up to four neighbouring rows with the same number of keys are one block, such as the beams of a text. A block reads its keys once for all its rows and heads, because the keys do not stay in the near caches (measured: a key read from memory costs 205 ns for one row and 84 ns for each of four). Work is cut by block, and below that by the heads that share no keys.
- So **a row gets the same bits whatever shares its batch**, on one processor tier. Between tiers the floats differ in the last bit, and with int8 the ids may (D5).
- States are `NativeMemory.AlignedAlloc(size, 64)`, reported to `AllocationHook`, owned by a `SafeHandle`. Scratch is one block a plan.

### 7.4 Worker team

`WorkerTeam` is the chunk-claiming pool of prototype `cpu2`: one 64-bit ticket (job, chunks left), the caller works too, workers spin 50 us and then sleep. Added here:

- the first exception of a chunk is kept, the remaining chunks are claimed without running, and the caller rethrows it;
- one job at a time, under the backend's lock; cancellation is checked between nodes;
- the body is a static `delegate*` with a pointer to its arguments, so a job allocates nothing.

`Threads` 0 means `max(1, ProcessorCount * 2 / 3)`; `GenerationThreads` 0 means `min(Threads, 4)`, the best number in both measurements ([C] 2.4), used for plans of up to 4 rows.

## 8. Vulkan backend

`src/Darkraise/Inference/Vulkan`, internal.

### 8.1 Native layer

- `VulkanLoader`: `NativeLibrary.TryLoad` over the names of [C] 4 and `vkGetInstanceProcAddr`, with a constructor that takes a finder for tests, as `TesseractLibrary` has. Every other function is a `delegate* unmanaged` from it. There is no P/Invoke method, so `CorePortabilityTests` stays as it is, and no platform-specific API, so CA1416 has nothing to report.
- Nothing is loaded before a caller asks for a GPU or for the list. A missing library, `vkCreateInstance` below zero, no device, or a 32-bit process are "no device" with a reason, and nothing is written anywhere.
- `VulkanApi.g.cs`: structures, enums and function tables for the 60 or so functions in use, written by `tools/inference/vulkan_api.py` from a `vk.xml` pinned by hash. A test compares size and offsets of each structure with a table the script computes itself.
- Results below zero become `ComputeDeviceException` with the function's name. `VK_ERROR_DEVICE_LOST` marks the backend dead; its objects are still destroyed.

### 8.2 Device

- Required: API 1.3 and the features of [C] 3. `shaderFloat16` with 16-bit storage is used where present, else F32 arithmetic. Extensions are looked up by name before a function of theirs is called.
- Choice: discrete, then integrated; a processor device (lavapipe) only by name. One compute queue, one timeline semaphore, one lock.
- Memory: weights in blocks of at most 1 GiB; a staging ring of three buffers of 32 MiB; readback in cached host memory. `WhyTooLarge` compares the sum, scratch included, with the budget (or heap size) less 5 %.
- Buffers are addressed by device address and freed only when the queue is idle ([C] 4.2).

### 8.3 Plans

`PlanCompiler` turns a graph into dispatches with fixed addresses in push constants. What changes per run lives in one host-visible buffer: the inputs, the row counts, and one `VkDispatchIndirectCommand` for each dispatch. So **a command buffer is recorded once for each capacity** and only submitted afterwards.

- One global memory barrier between dependent dispatches, none between independent ones. The compiler derives this from the graph.
- A plan is cut into submissions of at most 20 GMAC. When timestamps show more than 100 ms, the limit is halved for later plans. That bounds cancellation and stays under Windows' limit of 2 seconds.
- Waits have a limit of 10 seconds a submission; after it the device counts as lost.
- Pipelines are created in parallel at load for the weight types and nodes of the model.

### 8.4 Shaders

`Shaders/*.comp` with shared `*.glsl`. `tools/inference/shaders.py build` compiles them with the installed `glslangValidator`, validates with `spirv-val`, runs `spirv-opt -O --strip-debug`, and writes **one file, `shaders.bin`**: a gzip stream with the modules, their names, and the hash of each source. It is committed and embedded.
`shaders.py check` compares hashes only, and a test does the same, so a forgotten build fails without the tools. The script refuses other versions of the tools than the ones written in it (15.2.0 and v2025.1), because others may give other bytes.

| Shader | Variants | Task |
|---|---|---|
| `product_tile` (operands to shared memory), `product_row` (up to 8 rows) | `I8Row`, F32, F16, BF16, each with 16- and 32-bit float arithmetic; the block types with 32 bits only | INF-12, INF-23 |
| `rows` (`get_rows`, `slice`, `select_rows`, `store_rows`), `add_normalize`, `elementwise` (`add`, `multiply`, `unary`), `normalize`, `rotate` | specialization constants; `rows` for each weight type | INF-12, INF-23 |
| `quantize`, `product_dot`, `product_row_dot`; `select_largest` | `I8Row`; kept columns and count | INF-13 |
| `attention`, `attention_shared` (8 rows of a text read each key once) | F32 and F16 keys; the first one with and without a table | INF-12, INF-23 |
| `quantize_blocks`, `product_blocks_dot`, `product_row_blocks_dot` | one specialization constant names the block type: Q8_0, Q4_0, Q5_0, Q5_1, Q4_K, Q5_K, Q6_K | INF-23 |

- Products with `I8Row` round the rows to 8 bits as 7.2 says (`quantize`) and multiply integers (`product_dot`, `product_row_dot`) where the card has an accelerated instruction for four 8-bit products. Gate B was missed without it. Sums are then the same whatever shares a batch. Other cards use float activations with the int8 weights.
- A weight format is one include. Q4_K and Q5_K lie on the card as in the file. Of the other block types a row has first all numbers and then the scales, so that a shader reads four words at once; loading moves them.
- Weights in blocks are multiplied as on the processor (7.2): each 256 columns are rounded, whole numbers are summed, and the floats are added in the order of the columns. Both shaders of a product give a row the same bits. Both of attention do so on the cards that were tried, the RTX 2060 and lavapipe; Vulkan does not guarantee it, because their `fma` may round once or twice, and a guarantee would make the one for shared keys 8 to 12 % slower (measured).
- The host makes the cosines and sines of `rotate`, because the precision of a card's own functions is not enough for large angles. It also decides in each run which of the two attention shaders works: the one for shared keys where on average four neighbouring rows begin at the same key.
- The plan orders the nodes by what they need, so calls that need nothing of each other have no barrier between them.
- Every kernel is written for any subgroup size.

## 9. Model files

### 9.1 Reading

`Darkraise.IO.MappedFile` maps read-only and gives bounds-checked `ReadOnlySpan<byte> Slice(long offset, int length)`; `MappedFile.FromMemory` serves tests and the fuzzer. The README says that a model file must not be shortened while it is loaded, because that ends the process on Linux (inference, [C] 2.7).

```csharp
internal interface IWeightContainer : IDisposable
{
    IReadOnlyDictionary<string, WeightEntry> Weights { get; }     // the file's names; ordinal
    ReadOnlySpan<byte> Slice(WeightEntry entry, long offset, int length);
}
```

| Reader | Rules | Task |
|---|---|---|
| `Ct2Container` | the format of [S] 2: binary version 6, `TransformerSpec` revision 7; another version or specification is refused by number and name. Aliases also resolve `_scale`. `<name>_scale` joins its weight as `I8Row`; f32 and f16 weights are read too, `i16` and a `_zero` are refused. Attributes come from the variables of rank 0. Every length is checked against the bytes left, and no byte may be left over | INF-04 |
| `PyTorchContainer` | the closed pickle interpreter of [M] 2.7, both containers; at most 1,000,000 operations and 65,536 stacked values; an entry must be stored, not compressed; nothing is executed | INF-04 |
| `GgufContainer` | v2 and v3 little-endian; all type numbers of [M] 2.1 are known so that an error can name the type; split files by the name pattern in one folder | INF-15 |
| `SafetensorsContainer` | all checks of [M] 2.6; an index names only plain files of the same folder | INF-15 |
| `OnnxContainer` | initializers only (FLOAT, FLOAT16, `raw_data`); external data is refused. In both GECToR files the dense weights are called `onnx::MatMul_<n>` and are transposed; their module is the path of the `MatMul` node that uses them, such as `/m/encoder/encoder/layer.0/attention/self/query/MatMul`, so `graph.node` is read too and the weight renamed (read from both files on 2026-12-31) | INF-24 |

`ModelFolder.Open(path)` accepts a `.gguf` file or a folder. In a folder it takes, in this order, `*.gguf` (exactly one model), `model.bin`, `model.safetensors.index.json`, `*.safetensors`, `pytorch_model.bin`, `model.onnx`, and reads the small files by name.

### 9.2 Canonical names

The engine knows only the names of [M] 2.3 in llama.cpp's style, completed by `enc.` and `dec.` prefixes, `dec.blk.N.cross_attn_*` and `output_bias` for Marian, and `cls`, `cls_norm`, `cls_dense`, `cls_detect` for encoders. `NameMap` holds one table for each family and container.
A fused `Q, K, V` weight stays fused, because its product is one pass; `pytorch_model.bin` has three weights, which the loader joins by rows.

`WeightSet` gives a family its weights in the canonical form, with the differences of [M] 2.3 applied once: rows of Llama's Q and K are put back in order for GGUF, HunYuan's base is scaled for safetensors only. An unused tensor is ignored; a missing one is a `MalformedFileException` with its name. Shapes are checked before anything is allocated.
Configuration comes from the attributes of CTranslate2, from `config.json`, or from GGUF metadata into the same `ModelConfig`.

## 10. Tokenizers

### 10.1 Marian (milestone A)

- `source.spm` and `target.spm` through a protobuf reader of our own; the character map by the longest prefix ([M] 3.4); Unigram with a trie and double sums; pieces become ids through `vocab.json` (or `shared_vocabulary.json`), an unknown piece is `<unk>`.
- **Added tokens** from `added_tokens.json`. Text of the caller never makes one: `⦃` in a source text is treated as protected text. Only `MarkerProtection` (19.1) places them.
- Decoding with `target.spm`; `</s>` and `<pad>` give nothing. `▁` after a marker is a space only by the rule of 19.1.
- `SentenceSplitter` ends at `.`, `!`, `?`, `…` with closing quotes, before a space and an upper-case letter, digit, dash, opening quote or marker; not after a list of Russian and English abbreviations, one letter, or a number.

### 10.2 The others

`TextTokenizer` is a pipeline of small parts chosen when it is opened: added-token splitter, normalizers, pre-tokenizers, one model, post-processor, decoder.

- **Sources:** `tokenizer.json`, GGUF `tokenizer.ggml.*`, `vocab.txt`, `vocab.json` with `merges.txt`. Large lists are read with `Utf8JsonReader`.
- **Places:** normalizers work on code points, each with the place of its source, so every token knows its place in the text. The taggers and the proofreader need that.
- **Normalizers:** NFC, NFD, lowercase, strip accents, replace, prepend, BERT, precompiled map. The canonical forms come from `Text/Unicode/Normalization.cs`, moved there from `Scripting/Runtime/TextFunctions.Normalize`. `string.Normalize` is not used, because it does nothing under invariant globalization ([R] 1).
- **Pre-tokenizers:** hand-written scanners for `gpt-2`, `llama-bpe`, `qwen2`, `hunyuan-dense`, `smollm`, BERT and Metaspace. The pattern of a `tokenizer.json` is matched **as text** against the known ones; an unknown one is refused and quoted. No pattern from a file is ever compiled.
- **Models:** BPE by a heap of merges with a cache of whole words (at most 65,536), Unigram, WordPiece.
- **Special tokens in untrusted text:** the public `Encode` never recognizes them. The internal form accepts one only where the template wrote it.
- **Decoding** keeps back incomplete UTF-8 and emits text for a stream; `Decode` is the same code run to the end.

## 11. Chat templates

`ChatTemplate` is a lexer, a parser and a tree evaluator for the subset of [M] 4.2, with `trim_blocks` and `lstrip_blocks`, `break`, `continue`, the `generation` tag, and the globals and filters named there, and the filters `first` and `last`, which a published file of Qwen3 uses. An unknown filter, test, function or statement is an `UnsupportedFormatException` at load, with its line.

- **Text of messages is marked.** A string value is a list of pieces, each either template text or message text; concatenation, slicing, `trim`, `replace` and `split` keep the marks, and `tojson` marks its whole result when any part was message text. The rendered prompt gives the trusted ranges of 10.2.
- Limits: 1 MiB of template, nesting 64, 1,000,000 steps, 16 Mi characters of output; loops check the caller's token.
- `strftime_now` reads `LanguageModelOptions.TimeProvider` in the invariant culture. `raise_exception` becomes the result's `Error`.
- `GenerationOptions.Thinking` sets `enable_thinking`; null leaves it undefined. The text between the family's marks (`<think>`, `</think>`) goes to `Reasoning`; a prompt that already opens the mark starts in reasoning. Stop texts and an `OutputConstraint` hold for the answer only.
- A model without a template needs `LanguageModelOptions.ChatTemplate`; `AskAsync` otherwise returns an error that says so.

## 12. Architectures

One `TransformerBuilder` makes the graphs of every family from a `TransformerSpec` (embedding, encoder and decoder stacks, output). A family is a static class with `TransformerSpec Read(ModelConfig)` and a name map; it has no graph code.

| Family | What its reader sets, from [M] 6 and 7 and [S] 2 | Task |
|---|---|---|
| Marian (`TransformerSpec`, `marian`) | norm after the residual, fused Q, K, V, swish or relu, position table, scaled embedding, zero embedding first, output bias, pad banned | INF-08 |
| Llama, SmolLM2, Mistral (`llama`, `mistral`) | RMS norm before, silu with gate; Llama 3 frequencies | INF-19 |
| Qwen2, Qwen3 (`qwen2`, `qwen3`) | Q, K, V biases; or Q/K norm before rotation | INF-19 |
| HunYuan dense (`hunyuan_v1_dense`, GGUF `hunyuan-dense`) | Q/K norm after rotation, scaled base | INF-19 |
| BERT, RoBERTa, XLM-R (`bert`, `roberta`, `xlm-roberta`) | norm after, learned positions, heads for words and texts | INF-24 |

The three rows of language models are one family, `DecoderFamily`, and one graph: `TransformerBuilder.Language` takes the tokens, their positions, their cache rows, the range of each in the cache and the rows whose logits are wanted. `TransformerSpec.Language` holds what differs: the heads of keys and values, their width, the place of the Q/K norm, the biases and the rotary frequencies. So `Encoder` is null for them.

- Mistral models are called `llama` in GGUF. GGUF has Llama 3's frequencies as the divisors `rope_freqs.weight`, and its token table is the output when it has no `output.weight`; a `config.json` says that with `tie_word_embeddings`.
- A sliding window that is in force limits `Positions`, because a text no longer than the window is the same with and without it.
- Refused by name: linear, dynamic (but for HunYuan's `alpha`), yarn and longrope positions, heads turned in part, biases elsewhere, experts, and layers that differ in a setting.

An unknown one is an `UnsupportedFormatException` that lists the known ones. A swish or relu that the attribute of CTranslate2 names differently from `config.json` is taken from the attribute.

## 13. Running

### 13.1 Batches of a translator

`BatchQueue` owns one background thread, named `Darkraise inference`. The texts of **all calls** wait in one line, in the order of the calls and the longest of a call first. The search works on at most 32 texts, 64 on a graphics card, and at most the rows that the cache has. When a quarter of its places is free, it **takes the next ones that wait while the others go on**. So 32 callers with one line each share the steps, without a batch form in `ITranslator`. The first call runs at once; nothing waits for company, and no text overtakes one that does not fit yet.
On the processor this was worth a factor of 1.25. On the card 500 texts took 1,856 steps instead of 2,788, and 1,088 with the larger numbers.

The encoder runs once for the texts that join together. Its cross-attention keys and values take one row for each source token, and all beams of a sentence share them.

### 13.2 Cache of a beam search

The self-attention cache is a pool of rows, 24 KiB each for the owner's model (6 layers, keys and values, 512 columns, F32). Each step gives every living beam one new row, and a beam is the list of its rows. The host writes these lists into the attention's `table`, so choosing other beams copies nothing.
The pool has 16,384 rows, 384 MiB, and twice as many on a graphics card. Each text gets `beams * limit` rows that lie together and gives them back when it is done; the rows of the source do the same.

### 13.3 Constraint on markers

`MarkerConstraint` changes the logits of a beam before its log-probabilities are used:

1. A marker is allowed only while it is still open, that is, in the source and not yet written.
2. Markers of format tags (`T`) are allowed only in the order of the source. In the owner's reference translations that order holds in 702 of 702 rows (measured). Markers of values (`V`) may come in any order, since 7 % of the rows change it.
3. `</s>` is forbidden while a marker is open. Where it would have been the best token, only the open markers are allowed.
4. `<pad>` and `<unk>` are always banned.

It works on the host, on the rows of logits, so it is the same for both backends. It costs no measurable time and no chrF++ ([S] 8.2).

### 13.4 Beam search

The rules of CTranslate2 ([S] 4): `2B` candidates a step; those of the first `B` that end are registered and replaced; a sentence stops at `B` finished hypotheses; `</s>` is banned at step 0; the score is the sum of log-probabilities divided by the length with `</s>`.

The output is limited to `min(2 * source tokens + 32, 512)`. No complete translation of 565 was longer, and all endless repetitions were (measured). A text at the limit counts as failed (19.1).
When a sentence is finished, its beams leave the batch at the next step.

### 13.5 Cache and scheduler of a language model

`GenerationModel` holds two states a layer in F16, `[slots * ContextLength, keyValueHeads * headWidth]`, and `KeyValueCache` the tokens of each slot. When `WhyTooLarge` refuses, the loader halves `MaxSequences` until it does not and names that number in `ComputeDevice.FallbackReason`.

| Model | Bytes a token | Slots x tokens | Cache |
|---|---|---|---|
| Hy-MT3-1.8B | 64 KiB | 4 x 4096 (default); 32 x 2048 | 1; 4 GiB |
| Qwen3-1.7B | 112 KiB | 4 x 4096 | 1.75 GiB |
| Qwen3-4B | 144 KiB | 32 x 512; 32 x 4096 | 2.25; 18 GiB, refused |

**Prefix reuse:** a free slot keeps its tokens. A new request takes the free slot with the longest common beginning of at least 16 tokens, or forks a busy slot that has it; otherwise the slot unused for longest. The last token of a prompt is always read, because its logits are wanted. A slot whose text failed forgets its tokens.

`GenerationScheduler` owns one background thread, which repeats: drop cancelled requests and admit waiting ones; fill the batch with one row for each generating sequence and then prompt rows, oldest first (a step has at most 512 rows, and at most 128 rows of prompts on the CPU and 256 on a graphics card while something generates); run; sample, push text to each request's channel, end sequences.
`Dispose` cancels what runs, joins the thread and frees the backend.

### 13.6 Sampling

Order: repetition penalty (prompt and answer, the last 256 tokens), banned tokens, constraint, then temperature, top-k, top-p, min-p with the definitions of [M] 8.1.
Defaults come from `generation_config.json` or `general.sampling.*`; without them the temperature is 0, which takes the largest logit, the lowest id on a tie. A `generation_config.json` without `do_sample: true` asks for that too. Randomness is `new Random(seed)` for each request.
Ends: the union of all EOS ids (`generation_config.json`, `config.json`, the `eos_token` of `tokenizer_config.json`), `eot`/`eom` of GGUF, stop texts (held back while a suffix could still become one), the token limit, a full context.

## 14. JSON answers

`Grammar` holds rules of alternatives of character classes and references, made only by `JsonSchemaGrammar`; more than 10,000 elements are refused. `GrammarMatcher` keeps the set of stacks. The mask for a set is computed by walking `TokenTrie`, a trie over the bytes of the vocabulary, together with the stacks; 256 masks are cached.
A step first samples **without** the mask and takes the token if the grammar allows it; only otherwise is the mask applied and the token drawn again.
While a model reasons only the end of generation is masked, and the grammar begins after the mark that ends the reasoning.

`JsonSchemaGrammar` supports: `type` (one or a list), `properties`, `required`, `additionalProperties` (false when absent), `items`, `minItems`, `maxItems`, `enum`, `const`, `anyOf`, `oneOf` (as `anyOf`), `$ref` within the document, `$defs`, `minLength`, `maxLength`, `minimum` and `maximum` of integers, `format` with `date-time`, `date`, `time` and `uuid`, `description`, `title`. That covers what [L] 6.5 writes for a typed answer.
Any other keyword is an `ArgumentException` with its path, because an ignored rule would look obeyed. An answer cut by the token limit is not valid JSON; `End` says so.

## 15. Classification and tagging

- `EncoderRunner` tokenizes with the family's layout, cuts texts over the model's limit into windows at word ends with 32 words of overlap, batches, runs, gives hidden rows to the head.
- `TextClassifier`: softmax over the head's logits; several windows give the mean of their probabilities.
- `TokenTagger`: a word has the label of its first piece; in overlaps the window counts in which the word is farther from the edge.
- `GrammarTagger` follows the published inference script of the models (`quickstart.py`, Apache-2.0, read 2026-12-31): words by the pattern `\w+(?:'\w+)?|[^\w\s]` as a scanner, `[CLS]` for `$START`, one label a word, `keep_confidence` added to `$KEEP`, `min_error_prob` for an edit and for the sentence, at most five passes.
  Labels: `$KEEP`, `$DELETE`, `$APPEND_x`, `$REPLACE_x`, `$MERGE_SPACE`, `$MERGE_HYPHEN`, `$TRANSFORM_CASE_{CAPITAL,LOWER,UPPER}`, `$TRANSFORM_VERB_x`, `$TRANSFORM_SUF_old_new`, `$TRANSFORM_SWAP_n_from_to`, `$TRANSFORM_SPLIT_HYPHEN`, `$TRANSFORM_AGREEMENT_{PLURAL,SINGULAR}`; an unknown one leaves the word.
  `language-rules.json` decides about the final stop. The result is the difference of words between text and corrected words (`WordDiff`), as edits of the original text. The publisher's `gector-guards.json` is not applied; INF-28 counts the false edits.

## 16. n-gram models

- `Word` splits at white space; `Character` takes code points with a space as U+2581. The KenLM binary has no field for the unit, so `Load` calls a model a character model when every ordinary word of it is one code point; the README says so.
- In memory a model is what the probing file holds: a vocabulary hash (`MurmurHash64A`), unigrams, and one open-addressed table an order. `Load` maps a probing binary in place; an ARPA file is read into the same tables. Trie and quantized binaries are refused by name.
- Score, state and flags as [M] 10.1 and 10.2. Estimation as [M] 10.3, counted in memory, at most `MaxNgrams` in all; over it `Build` fails and names `MinimumCounts` as the way out.
- Use here: damaged words in books (character model, order 6).

## 17. Weight types

- `BlockCodec` decodes every GGUF type of [M] 2.4 for tests and for single rows. The engine makes no K-quants.
- `QuantizeWeights` turns F32 and F16 weights of products into `I8Row` while loading: scale = 127 / largest absolute value of the row, `w = round_half_even(x * scale)`. This is what CTranslate2's converter does, so the base model `pytorch_model.bin` runs as fast as the owner's file. Norms, biases and positions stay F32.

## 18. Evaluation

**What each set can say.** The owner's glossary (13,102 pairs) is text of the base game, and the owner's model was trained on that text. So a score on it flatters this model, and it is never used to say how good a translation is or which model is better.

| Question | Set | Measure |
|---|---|---|
| Is our engine as good as CTranslate2 with the same model? | 500 rows of the glossary: 300 with tokens and 200 others, drawn with a fixed seed | the same input to both engines: agreement of ids beside CTranslate2's agreement with itself, chrF++ of both, tokens intact, speed. The flattery is the same for both |
| Are tokens safe? | all 4,313 rows with tokens | the share of successes, splits and errors; no success may have a wrong token |
| Is the translation good? Is a language model better? | text that this model has not seen: the 500 held-out rows of the model card if the owner can name them, else texts of mods or quests with a translation the owner finds good | chrF++, tokens intact, terms found |

- Whether a set is really unseen cannot be proved here, because the training rows are not on this host. The record names where the set came from. Sources that also stand in the glossary are taken out first.
- `Glossary` is empty in every measurement, because its whole-text hits would otherwise count as translations.
- `darklm evaluate <pairs.json>` reads the pairs (UTF-8 or UTF-16) and prints one JSON object with numbers only. It takes local models only, so the text cannot leave the machine. A failing row is named by its number, never by its text.
- `TranslationScores.Chrf`: character order 6, word order 0 or 2, beta 2; equal to sacreBLEU 2.6.0 to 0.01 on our own neutral sentences.

## 19. Translation and proofreading

### 19.1 From a text to a translation

`MarianTranslator` does this with each text:

1. Outer white space is taken off and put back. A text without letters outside its tokens comes back as it is. A text that equals a term of `Glossary` gets its translation. Line breaks cut the text; the lines are translated alone and joined again.
2. **Protection.** Every match of `FormatTags` becomes a marker `⦃T0⦄`, `⦃T1⦄` …, every match of `Formulas` a marker `⦃F0⦄` … (a value for a model without them), every match of `Placeholders` a marker `⦃V0⦄` …. A part whose translation the caller knows (`MarianText.Known`) is a value too, and its translation stands in its place. Each class is numbered from 0, and **every occurrence gets a new number**, also a repeated token. The model knows this form best ([S] 6). `N` is never used, because the model was not trained with it.
3. `Category`, when set, puts its tag, such as `⦃#dialog⦄`, before the text. The default is none, because the tag changes next to nothing (measured).
4. A text over 480 tokens, or with more markers of a class than the model has, is cut at sentence ends into parts that fit. Shorter texts stay whole, also with several sentences.
5. Constrained beam search (13.3, 13.4).
6. **Check:** every marker once, format tags in order, the end reached before the limit. A failed text is cut at its sentences, and each is translated alone with a ban on repetition: a group of 1 to 16 tokens may not follow itself a third time. If every sentence that failed again has format tags, such as a table whose lines end with `<br>`, what stands between the tags is translated alone in a third try, and the tags stay where they are.
   **Numbers:** a piece whose translation lacks a number of its text is translated once more with its numbers as values; the first translation stays when that fails. On 1,200 unseen texts with digits this leaves 18 that lost a number instead of 60, at chrF++ 63.84 instead of 63.53 (measured). A symbol that the vocabulary lacks, such as an emoji, which `<unk>` being banned would drop, becomes a value in the same second try.
7. If a part still fails, the result is an **error** and the caller keeps the original. A success therefore always has exactly the tokens of its source.
8. Markers become their tokens again. The model does not see the spaces beside a marker, so they are put back by rule: a space where the source has one on that side, and the same one (tabs and several spaces stay), corrected by what now stands there (none before a comma, one between a value and a word). A word beside a value that has a quote in the source gets one too, because the model may leave the quote out. The rule rebuilds 98.8 % of the sides of the reference translations (measured).

Of the four texts in 300 that failed the check, step 6 without its ban repaired two (measured). With the ban it repairs all four at every vector width; used from the start on whole texts, the ban leaves at most one of the 300 broken ([S] 8.2).

A model without marker tokens, such as the base model, cannot do steps 2 and 5: its text is cut at the tokens and the pieces are translated alone, which gives worse sentences. `Info.KnowsMarkers` says whether a model knows markers.

**Terms inside a text.** A Marian model takes no glossary. `TranslationChecks` finds terms whose translation is missing, so a caller can list such lines. Putting a term's translation behind a `V` marker forces it, but hides its gender and number from the model. **The translator does not do it by itself**: measured on 500 texts it finds 100 % of the terms instead of 93 %, but chrF++ falls from 55.5 to 54.3 ([milestone-a.md](milestone-a.md)). A caller that wants it, such as the modder, gives such parts in `MarianText.Known`.

**The language pair** is `source_lang` and `target_lang` of `tokenizer_config.json`. Another pair is an error result.

### 19.2 With a language model

`ChatTranslator`, `GlossaryTerm`, `IsoLanguageCodeMapper` and `AddChatTranslator` of [L] are used unchanged, with `SpaceRangerText.ProtectedText`. This design adds:

```csharp
namespace Darkraise.Inference.Translation;
/// <summary>Prompts that translation models were trained with, for <see cref="ChatTranslatorOptions.Prompt"/>.</summary>
public static class TranslationPrompts { public static string HunYuan(TranslationInput input, IReadOnlyList<GlossaryTerm> terms); }

namespace Darkraise.Translation;
/// <summary>Signs of a bad translation that need no second model.</summary>
public static class TranslationChecks { public static IReadOnlyList<string> Find(TranslationInput input, string translation, Regex? protectedText = null, IReadOnlyList<GlossaryTerm>? glossary = null); }
```

`TranslationChecks` finds: protected tokens, numbers and the number of line breaks that differ; format tags in another order, when the caller gives their pattern, as `QuestTranslator` does; Cyrillic letters left when the target is English; a length under a third or over three times the source, for sources over 20 characters; a group of words repeated more than four times; a missing term.

### 19.3 Space Rangers

`FormatTags` matches `<br>`, `<clr>`, `<clrEnd>`, `<fix>`, every `</…>` and every `<…=…>`, whatever their case; the training data had them as `T`. `Formulas` matches `{…}`. `Placeholders` matches every other `<…>` and the forms of quests:

`</?[A-Za-z]*\s*(?:=[^<>]*)?>|\[[pd][0-9]+\]|\[d[0-9]+:(?>[^\[\]]+|(?<open>\[)|(?<-open>\]))*(?(open)(?!))\]|\{[^{}]*\}`, less the format tags. This pattern, written for quests, misses 49 of the glossary's 337 distinct tokens (1,108 of 9,283 occurrences, measured), because their names hold digits, underscores or spaces; INF-03 widens the first part to match them all.

Both are `[GeneratedRegex]`. The time of the bracket part grows with the square of the number of unclosed `[d1:` (measured: 20,000 characters take 0.3 s), so a caller's own pattern should have a timeout, which becomes an error result. The pattern here bounds that part, so a text can have any length.

```csharp
public sealed class QuestTranslator(ITranslator translator, QuestTranslatorOptions? options = null)
{
    public Task<QuestTranslation> TranslateAsync(byte[] quest, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
}
public sealed class QuestTranslatorOptions { public Languages Source { get; set; } = Languages.Russian; public Languages Target { get; set; } = Languages.English; public int MaxParallel { get; set; } = 32; }
/// <summary>The translated quest, and the texts that stayed as they were or need a look.</summary>
public sealed record QuestTranslation(byte[] Data, IReadOnlyList<QuestTextProblem> Problems);
public sealed record QuestTextProblem(QmmTextAddress Address, string Source, string? Translation, IReadOnlyList<string> Reasons);
```

`QuestTranslator` reads with `QmmReader.ReadTexts`; an older `.qm` file goes through `QmReader`, `QmConversion.ToQmm` and `QuestWriter` first. It translates equal texts once, runs `TranslationChecks`, writes with `QmmTextPatcher.Apply` and verifies with `SameOutsideTexts`. A text that failed keeps its original and is listed; the other findings only list it.
Other game files need no class: their readers give strings and `ITranslator` takes strings.

### 19.4 Proofreading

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
| `ChatCheck` | any `IChatClient`: asks for the corrected text only, then `WordDiff`; an answer that changes over 30 % of the words, but always more than one, or adds or drops a sentence is thrown away |
| `UnlikelyTextCheck` | an `NgramModel` of characters: a word whose mean probability is under a quantile (default 0.1 %) of the book itself is an issue without a replacement |

`Proofreader` joins overlapping issues: the first check in the list that has a replacement wins, and agreement of two checks raises the confidence to the larger one.

`EpubTextMap` (in `Documents/Epub`) scans the XHTML **source** and gives passages: the text of each block element, white space collapsed, soft hyphens removed, with the source place of every character and the language in force. `pre`, `code`, `script`, `style`, `svg` and `math` are left out.
`Apply(edits)` changes only characters inside text; an edit across a tag puts its replacement at the first character, deletes the others and keeps the tags. An untouched document is byte-equal.
`EpubPackageEditor.ReplaceDocumentsAsync` reuses the editor's archive copy, its limits and its final probe. Books with encrypted documents are refused with a result.

## 20. Errors, limits, threads

| Failure | Reported as |
|---|---|
| damaged file | `MalformedFileException` |
| unknown architecture, version, tensor type, tokenizer part, template construct | `UnsupportedFormatException`, naming it |
| a declared size over a limit | `InferenceLimitExceededException : FileFormatException` |
| missing file | the `IOException` of the BCL |
| no graphics card although required; too little memory | `ComputeDeviceException` from `Load` |
| wrong options | `ArgumentException` |
| prompt longer than the context, template refuses the messages, device lost, tokens not kept | a result with `Error` |
| the caller's cancellation | `OperationCanceledException` |
| use after disposal | `ObjectDisposedException`; requests that run at that moment end with it too |

After a lost device the running requests end with an error, the backend is disposed, and the next request loads the weights again, once. A second loss within a minute makes the model fail for good, with the reason.

`InferenceLimits` (record, `Default`): `MaxFileBytes` 64 GiB, `MaxHeaderBytes` 256 MiB, `MaxTensors` 65,536, `MaxMetadataItems` 65,536, `MaxStringBytes` 64 MiB, `MaxVocabulary` 2,097,152, `MaxMerges` 4,194,304, `MaxConfigBytes` 16 MiB, `MaxLayers` 512, `MaxWidth` 65,536, `MaxTemplateBytes` 1 MiB, `MaxNgrams` 1,000,000,000.
Each count is also checked against the bytes left in the file before anything is allocated. Managed buffers go through `AllocationHook.Allocate`, native ones are named to `AllocationHook.Report`; every loop over input checks the token. File names inside files are plain names of the same folder or an error.

**Threads.** Public classes are safe for several threads. `Dispose` waits for the running step. The work runs on the model's own thread and the worker team, never on the thread pool; continuations run asynchronously. Numbers are read and written with the invariant culture.

## 21. NativeAOT and speed

### 21.1 How a native program gets AVX2 and AVX-512

A program published with NativeAOT is compiled for the baseline of x64, where only 128-bit code exists. No check at run time changes that: `Avx2.IsSupported` is then a constant false and the code behind it is gone (read in the compiler's sources, and measured with real publishes here, [S] 9). The setting belongs to the **program**; the library cannot make it.

| In the program's project | Kernels | One product kernel | The whole translator against CTranslate2 |
|---|---|---|---|
| nothing | 128 bits | 23 GMAC/s | 0.6 to 0.7 |
| `<IlcInstructionSet>x86-64-v3</IlcInstructionSet>` | 256 bits | 164 | 1.2 to 1.5 |
| `<IlcInstructionSet>x86-64-v4</IlcInstructionSet>` | 512 bits | 164 | 1.5 to 1.6 |

- **`x86-64-v3` is what the README, `darklm` and the check program use.** It needs a processor with AVX2 (Intel from 2013, AMD from 2015). What such a program does on an older one was not tested.
- The setting `avx` lets AVX2 be asked at run time. **D13 cures its slowness**, and the README names it as the choice for programs that must also run on processors with AVX and without AVX2. There `Avx2.IsSupported` is true and `Vector256.IsHardwareAccelerated` false, and the compiler splits each `Vector256` operator into two halves of 128 bits with moves between them (read in the machine code). The prototype used such operators; code that calls `Avx`, `Avx2` and `Fma` stays whole. AVX-512 is never used with `avx`.

| Setting (one thread, shared host at a load of 37, best and worst of three runs) | Width | `R8`, four rows | A decoder layer as a graph, 128 rows |
|---|---|---|---|
| nothing | 128 bits | 56 to 57 GMAC/s | 16.6 to 17.2 ms |
| `avx` | 256 bits | 124 to 133 | 7.75 to 7.78 ms |
| `x86-64-v3` | 256 bits | 126 to 131 | 7.63 to 7.77 ms |
| `x86-64-v4` | 512 bits | 145 to 146 | 6.9 to 7.2 ms |

- The layer has random weights of the owner's widths (512, 2048, 8 heads), two attentions over 30 keys and a sixth of the vocabulary. The whole translator is as fast with `avx` as with `x86-64-v3`, and the gates of A hold with it ([milestone-a.md](milestone-a.md)).
- `Device.Details` names the width and the threads. When the processor has AVX2 (`X86Base.CpuId` works in every build) and the program was compiled without it, it says so and names the property. So a slow program explains itself.
- .NET 10 has no class for the int8 dot product of AVX-512 (VNNI), and `AvxVnni.IsSupported` is false on this Zen 4 processor. The kernels use `MultiplyAddAdjacent`.

No reflection and no dynamic code: JSON through `Utf8JsonReader` and `JsonDocument`, registration by factories, kernels and the Vulkan driver by function pointers.

### 21.2 What was measured

All in [S] 8, on this shared host under load, in processor seconds of one thread for the same 64 texts, engines in turns: the prototype with AVX2 needs 0.67 to 0.82 of CTranslate2's time, with AVX-512 0.62 to 0.66. With 4 threads on the loaded host the native prototype did 9.0 texts a second (300 texts with tokens, 4 beams).

### 21.3 Gates

The host is shared, so a gate is a ratio to the reference run directly before, best of five.

| Case | Reference | Gate |
|---|---|---|
| **A**: owner's model, 500 texts, 4 beams, 1 and 4 threads, native `x86-64-v3` | CTranslate2 4.9.5 as the worker calls it: 32 texts in the given order | 1.5 times as fast |
| the same, both sorted by length | CTranslate2 | 1.2 times |
| the same with 8 threads | the model card's 6.6 strings/s on a processor it does not name | at least 15 strings/s (inference) |
| loading the owner's model | - | under 0.5 s |
| **B**: the same texts on the RTX 2060 | our CPU backend with 8 threads | 3 times |
| **C**: Qwen3-1.7B Q4_K_M, GPU, one sequence | llama.cpp, 166-175 t/s | 70 % |
| the same, prompt of 512 | llama.cpp without cooperative matrix and integer dot, 1,999 t/s | 75 % |
| Qwen3-1.7B Q4_K_M, CPU, generation, 4 threads | llama.cpp, 40 t/s | 75 % |
| the same, prompt of 256, 8 threads | llama.cpp, 358 t/s | 55 % |

Gate A is above what one run of the prototype proves for the slower of its two rounds (1.2 times 1.3 for the sorting). One beam is the reserve that a caller can choose: 1.8 times as fast with as many tokens intact (measured with CTranslate2).

`darklm bench` prints numbers as JSON; `tools/inference/compare.py` runs it and the reference in turn. They are run by hand and recorded in the epic's work folder; no CI job measures them. **The gates of A hold** ([milestone-a.md](milestone-a.md)): 2.1 times as fast with 1 thread and 2.5 with 4, sorted 1.7 and 2.0, 27.5 texts/s with 8 threads, loading in 0.09 to 0.24 s. **Gate B holds** ([milestone-b.md](milestone-b.md)): 109 to 114 texts/s, 4.3 to 5.2 times as fast. **The gates of C on the processor hold** ([milestone-c.md](milestone-c.md)): 90 to 96 % of llama.cpp for generation and 104 to 114 % for prompts.

## 22. Tests

### 22.1 Layers

1. **Unit tests** on `Darkraise.Testing`, `tests/Darkraise.Core.Tests/Inference/<Folder>`. Files are built in memory by writers of the test project.
2. **Parity on tiny generated models.** `tools/inference/golden.py` (Python, never shipped, versions pinned) makes random models of 2 to 4 layers ([M] 11.1) and writes inputs, hidden rows, logits, greedy ids, and beams with scores. For Marian it writes each model as `pytorch_model.bin` and, by CTranslate2's converter, as `model.bin` in float32 and int8; logits, ids and scores come from CTranslate2 itself.
   Stored as `tests/assets/verification/conformance/inference/cases/<family>/` (LFS), index `cases.json`, asset `conformance.inference` in `register.json`, at most 12 MB in all. Tolerance: `|a - b| <= 1e-4 * max|b|` for logits of a row, exact ids. For each special term the script also writes the logits with the term changed, and the test asserts that they are **not** met.
3. **Tokenizer parity** with `sentencepiece` and `tokenizers` over one neutral text file.
4. **Real models**, trait `Category=ModelFiles`: skipped unless `DARKRAISE_INFERENCE_MODELS` names a folder; when it is set, a missing file fails. Texts of these tests are neutral sentences written for them. They run on this host, not in CI. `tools/inference/models.py fetch <set>` downloads by `curl` with pinned revisions and SHA-256.
5. **Vulkan**, `tests/Darkraise.Core.Tests/Inference/Vulkan`: every node against plain loops with odd sizes, every weight type; whole tiny models; no loader, no device and a lost device through a fake finder. Without a device the others skip; with `DARKRAISE_VULKAN_REQUIRE=1` that is a failure. This host runs them on the RTX 2060, CI on lavapipe with synchronization validation.
6. **Native.** `tests/Darkraise.AotTests` gets checks for each folder. A task whose line in 24.3 says **native** publishes that program and `darklm` on this host with `x86-64-v3`, without a trimming or AOT warning, and runs them.

### 22.2 Guards

`SimdGuard` learns the form `V512`, a twin rule (`…V512` needs `…V128`), that a 512-bit method needs no Arm call because its twin has it, and the third permitted flag reader `CpuFeatures`; `ExpectedWidths` and `--expect` learn `v512`. `SimdHarness` gets `AgreeWithin` for float kernels.
`CorePortabilityTests` is not changed.
INF-01 registers one empty list of checks for each part, each in a file of its own, `tests/Darkraise.AotTests/Modules/InferenceChecks.<Part>.cs` and `SimdChecks.Inference.cs`; the task that builds the part fills its file. **`ModuleGuardTests` and the count of `CheckRegistryTests` are red from INF-01 until INF-25**, as they are for [L]; no push happens before.

### 22.3 Fuzzing and CI

Two targets with a selector byte. `inference-files`: CTranslate2, pickle, GGUF, safetensors, ONNX, KenLM binary, configuration to specification. `inference-text`: SentencePiece, `tokenizer.json`, template with messages, JSON schema, ARPA, XHTML text map, protection and restoration of markers.

The push run gets one job, `inference-vulkan` (`ubuntu-24.04`, 15 minutes): lavapipe and the validation layers from the distribution, `DARKRAISE_VULKAN_REQUIRE=1`. Everything else runs in the jobs that exist.

## 23. Documents and shared files

These files belong to INF-01 or INF-25 **alone**; every other task reports its line to them:
`Darkraise.csproj`, `Darkraise Framework.slnx`, `CheckRegistry.cs`, `SimdGuard*.cs`, the check counts, `register.json`, `.gitattributes` (`shaders.bin -text`), the fuzz register, workflows, `THIRD-PARTY-NOTICES.md`, `CHANGELOG.md` and all guides.

| Document | Change |
|---|---|
| `src/Darkraise/Inference/README.md` | the samples of section 1; the owner's model and other files to download; the line for the program's project (21.1); tokens and errors; GPU, drivers and limits; classification; n-grams; memory. Samples are held by `InferenceDocumentationTests` |
| `src/Darkraise/Inference/CLAUDE.md` | parts, layouts, how to add a family, a node, a shader; golden and real-model tests; the rule about game text |
| `src/Darkraise/README.md`, `README.md`, `src/Darkraise/CLAUDE.md`, root `CLAUDE.md` (guide list), `docs/guides/{projects,samples,commands}.md`, `CHANGELOG.md`, `Darkraise.csproj` description | as [R] 14 |
| `THIRD-PARTY-NOTICES.md` | CTranslate2 (MIT: format and beam rules), sentencepiece (Apache-2.0: character map lookup), ggml/llama.cpp (MIT: block formats, shader ideas where copied), the GECToR script (Apache-2.0: label rules), Khronos `vk.xml` |

## 24. Order and tasks

### 24.1 What is usable when

| Milestone | After | The owner can |
|---|---|---|
| **A** | INF-10, proved by INF-11 | translate with the owner's own model on the processor through `ITranslator`, in a native program without Python |
| **B** | INF-13 | the same on the graphics card |
| (between) | INF-14 | translate whole quest files |
| **C** | INF-22 on the CPU, INF-23 on the GPU | use Qwen3, HunYuan and Llama models through `IChatClient` |
| **D** | INF-24 | classify and tag texts, correct grammar |
| **E** | INF-28 | find and correct errors in an EPUB book |

### 24.2 Tasks

Paths are relative to `src/Darkraise/` unless they start with `tests/`, `tools/` or `samples/`. `T/` = `tests/Darkraise.Core.Tests/`. Each task writes its tests in the same turn and formats with `csharpier`.
Each acceptance includes: focused build without warnings, the task's tests green, the guards of `Darkraise.Tests` green at the end of the wave except the two of 22.2.
`Checks.X` = `tests/Darkraise.AotTests/Modules/InferenceChecks.X.cs`.

| Id | Task | Depends on | Folders it owns |
|---|---|---|---|
| INF-01 | Contracts: graph, first group of nodes, builder, backend contract; options, limits, exceptions, device types; `MappedFile`, `ProtobufReader`; guard changes; `darklm` skeleton | client task 2 | `Inference/Compute`, `Inference/*.cs`, `Inference/Files/ProtobufReader.cs`, `IO/MappedFile.cs`, `tests/Darkraise.Tests/{Aot,Inference}`, `tests/Darkraise.AotTests`, `samples/Darkraise.Inference.Cli`, shared files |
| INF-02 | Golden data for Marian, model fetcher | - | `tools/inference/{golden,models}.py`, `tests/assets/verification/conformance/inference` |
| INF-03 | `SpaceRangerText` patterns, `TranslationChecks`, chrF | client task 4 | `Games/SpaceRanger/Translation`, `Translation/TranslationChecks.cs`, `Inference/Evaluation`, `T/Translation/Checks`, `T/Inference/Evaluation` |
| INF-04 | Readers of CTranslate2 and PyTorch files, `ModelFolder` | 01, 02 | `Inference/Files`, `T/Inference/Files`, `Checks.Files` |
| INF-05 | Marian tokenizer, sentence splitter | 01, 02 | `Inference/Tokenization`, `T/Inference/Tokenization`, `Checks.Tokenization` |
| INF-06 | CPU backend: layouts `R8` and `F`, scalar kernels, worker team, plans, int8 rows | 01 | `Inference/Cpu` without `Kernels`, `Inference/Quantization`, `T/Inference/Cpu` |
| INF-07 | SIMD kernels at three widths | 06 | `Inference/Cpu/Kernels`, `T/Inference/Cpu/Kernels`, `SimdChecks.Inference.cs` |
| INF-08 | Marian graphs, beam search, marker constraint, batch queue | 02, 04, 06 | `Inference/{Architectures,Running}`, `T/Inference/{Architectures,Running}`, `Checks.Running` |
| INF-09 | Vulkan: generator, loader, device, memory, shader script | 01 | `Inference/Vulkan`, `tools/inference/{vulkan_api,shaders}.py`, `T/Inference/Vulkan`, `Checks.Vulkan` |
| INF-10 | `MarianTranslator`: protection, splitting, check, repair, registration; `darklm translate, evaluate, bench, info` | 03, 05, 07, 08 | `Inference/Translation`, `Inference/InferenceRegistration.cs`, `samples/Darkraise.Inference.Cli`, `T/Inference/Translation`, `Checks.Translation` |
| INF-11 | Measure and tune — **milestone A** | 10 | `Inference/{Cpu,Running}`, `tools/inference/compare.py`, the epic's work folder |
| INF-12 | Vulkan plans and shaders for Marian | 08, 09 | `Inference/Vulkan`, `T/Inference/Vulkan` |
| INF-13 | The translator on the GPU: selection, fallback, lost device, speed — **milestone B** | 11, 12 | `Inference/{Vulkan,Compute,Running}`, `T/Inference/Vulkan` |
| INF-14 | `QuestTranslator`, quests in `darklm translate` | 10 | `Games/SpaceRanger/Translation`, `samples/Darkraise.Inference.Cli`, `T/Games/SpaceRanger/Translation` |
| INF-15 | Readers of GGUF and safetensors | 04 | `Inference/Files`, `T/Inference/Files`, `Checks.Files` |
| INF-16 | CPU: `K4`, `K6`, `G8`, second group of nodes, block decoding | 13 | `Inference/{Compute,Cpu,Quantization}`, `T/Inference/{Cpu,Quantization}`, `SimdChecks.Inference.cs` |
| INF-17 | Chat templates | 01 | `Inference/Templates`, `T/Inference/Templates`, `Checks.Templates` |
| INF-18 | Tokenizers of 10.2, Unicode normalization | 05, 15 | `Inference/Tokenization`, `Text/Unicode`, `Scripting/Runtime/TextFunctions.cs`, `T/Inference/Tokenization`, `Checks.Tokenization` |
| INF-19 | Llama, Qwen, HunYuan families, with their golden data | 15, 16 | `Inference/Architectures`, `T/Inference/Architectures`, `tools/inference/{golden,models}.py`, `tests/assets/verification/conformance/inference` |
| INF-20 | JSON answers | 18 | `Inference/Constraints`, `T/Inference/Constraints`, `Checks.Constraints` |
| INF-21 | Cache, scheduler, sampling | 13, 18, 19, 20 | `Inference/Running`, `T/Inference/Running`, `Checks.Running` |
| INF-22 | `LanguageModel`, chat client, registration, `TranslationPrompts`, `darklm run` — **milestone C on the CPU** | 14, 17, 21, client tasks 1 and 3 | `Inference/*.cs`, `Inference/Translation/TranslationPrompts.cs`, `samples/Darkraise.Inference.Cli`, `T/Inference/Models`, `Checks.Models` |
| INF-23 | Vulkan for language models — **milestone C on the GPU** | 22 | `Inference/Vulkan`, `T/Inference/Vulkan`, `Checks.Vulkan` |
| INF-24 | ONNX reader, WordPiece, BERT families, classifier, taggers, GECToR — **milestone D** | 22, 27 | `Inference/{Files,Tokenization,Architectures}`, `Inference/{TextClassifier,TokenTagger,GrammarTagger,EncoderRunner}.cs`, `T/Inference/Encoders`, `tools/inference/{golden,models}.py`, `tests/assets/verification/conformance/inference`, `Checks.Encoders` |
| INF-26 | n-gram models | 01 | `Inference/NGrams`, `T/Inference/NGrams`, `Checks.NGrams` |
| INF-27 | `EpubTextMap`, `ReplaceDocumentsAsync`, `WordDiff` | - | `Documents/Epub`, `Text/WordDiff.cs`, `T/Documents/Epub`, `T/Text` |
| INF-28 | Proofreading of text and EPUB, `darklm proofread` — **milestone E** | 24, 26, 27 | `Proofreading`, `samples/Darkraise.Inference.Cli`, `T/Proofreading`, `Checks.Proofreading` |
| INF-25 | Fuzz targets, check counts, CI job, documents, shared files | all others, client tasks 10 and 11 | all files of section 23, `tests/Darkraise.Imaging.Testing/Fuzzing`, `tests/assets/verification/fuzz`, `.github/workflows` |

**Waves,** at most three tasks at once:

| Wave | Tasks | Wave | Tasks |
|---|---|---|---|
| 1 | 01, 02, 03 | 8 | 19, 20, 26 |
| 2 | 04, 05, 06 | 9 | 21, 27 |
| 3 | 07, 08, 09 | 10 | 22 |
| 4 | 10, 12 | 11 | 23, 24 |
| 5 | 11 alone | 12 | 28 |
| 6 | 13, 14, 15 | 13 | 25 |
| 7 | 16, 17, 18 | | |

- In one wave no two tasks own the same folder. INF-02 and INF-03 name no type of INF-01. In wave 2, INF-04 leaves `ProtobufReader.cs` alone, which INF-05 uses.
- INF-11 runs alone, because builds beside it would falsify its numbers. INF-13 measures after 14 and 15 have ended.
- The shortest way to milestone A is 01 to 08 without 09, then 10 and 11: nine tasks before the proof, in five waves.
- If the owner wants milestone A or B merged alone, INF-25 is done once for that state and once more at the end.
- INF-25 shares files with the client design's tasks 10 and 11, and INF-01 shares `Darkraise.csproj` with its task 2: **one after the other**; whichever lands second adds its numbers.

### 24.3 Acceptance in detail

**Native** means the publish and run of 22.1, layer 6, on this host.

- **INF-01:** all signatures of 5.1, 5.2 and section 6 compile under core's settings; the builder refuses wrong columns, axes and types with a message that names the node; a hand-made `V512` kernel without a `V128` twin fails `SimdGuard`; `CorePortabilityTests` is unchanged and green; core builds with `-p:WithoutNet=true`; the empty `darklm` publishes **native**.
- **INF-02:** running the script twice gives equal files; tiny Marian models as `.bin`, float32 and int8 `model.bin` with logits, ids and scores of CTranslate2; negative controls; ids of `sentencepiece` for a neutral text; `models.py` refuses a wrong hash; no text of the game in any file.
- **INF-03:** all 337 distinct tokens of the glossary match as one of the two classes (counted on this host, only the count is printed); every quest form of [R] 6 is found, nested brackets included, and an unclosed `[d1:` neither hangs nor matches; each check has a text that trips it and one that does not; chrF equals sacreBLEU to 0.01 on 100 neutral lines.
- **INF-04:** the owner's `model.bin` is read with 278 variables, 3 aliases and no byte left over; the `.bin` and both `model.bin` of a tiny model give the same tensors; every length, count, type, version and alias has a failing file; a pickle with any other global is refused; **native**.
- **INF-05:** ids equal `sentencepiece` and `vocab.json` for the neutral text, for tiny vocabularies and for the owner's model; `⦃V0⦄` in a caller's text gives no added token; results are equal under `InvariantGlobalization`; **native**.
- **INF-06:** every node equals plain loops in the test; a row has the same bits alone and in a batch of 100; a file's int8 rows are used unchanged; an exception and a cancellation in a chunk leave the team usable; 1,000,000 empty jobs without a hang; no allocation in a step after the first.
- **INF-07:** integer products are bit-equal at all widths; float kernels within 1e-5 relative; **native** three times, as baseline, `x86-64-v3` and `x86-64-v4`, each with the widths that `--expect` names; `R8` with four rows at least 120 GMAC/s on one thread in the `x86-64-v3` program; the `avx` setting is measured and the result written into 21.1.
- **INF-08:** tiny models give CTranslate2's logits, and in float32 its ids and scores exactly; on 200 neutral sentences the owner's model agrees with CTranslate2 in at least 95 % when both run it in float32 (a test seam expands its int8 rows), and in at least 40 % in int8 (CTranslate2 with itself: 44 to 46 %), both checked when INF-07 is in; a sentence gives the same ids alone and among 31 others; with the constraint every finished text has each marker once and the format tags in order; the gain of the ban on repetition is recorded; **native**.
- **INF-09:** the RTX 2060 is listed; with a finder that finds nothing, the list is empty, nothing is thrown and nothing is written; upload and readback of 100 MB are equal; structure sizes equal the generated table; `shaders.py check` fails after a changed source; `CorePortabilityTests` green; **native**.
- **INF-10:** the first two samples of section 1 run; for all 4,313 glossary rows with tokens **no success has a missing, added or changed token**, and at least 99 % are successes; a scripted model that drops, doubles or reorders markers never yields a success; 32 parallel calls run in at most three batches; the base model in `pytorch_model.bin` translates a neutral text; **native**, on a machine state without Python on the `PATH`.
- **INF-11:** the gates of A in 21.3 hold in the **native** program; a record with the first two questions of section 18 answered in numbers, the ids' agreement beside CTranslate2's own, chrF++ within 0.5 of CTranslate2's on the same input, and the result of terms behind markers.
- **INF-12:** every node and weight type of Marian equals plain loops within 1e-3 relative on the RTX 2060; tiny models give the golden logits; one recording serves two different row counts; validation is clean; `shaders.bin` stays under 150 KB; **native**.
- **INF-13:** gate B; the tokens rule of INF-10 holds on the GPU; `PreferGpu` without a device translates on the CPU and names the reason, `RequireGpu` throws; a loss simulated by the fake loader gives error results and a working next request; no submission over 200 ms; the share of reading logits back is recorded; **native**.
- **INF-14:** a `.qm` quest becomes a translated `.qmm` that `QuestReader` reads; `SameOutsideTexts` holds; equal texts are sent once; a text that failed keeps its original and is listed.
- **INF-15:** each reader gives the same tensors from the same data; every check of [M] 2 has a failing file; a tensor offset past 4 GB is read (sparse file); headers of real Qwen3 and Hy-MT3 files are read; **native**.
- **INF-16:** decoding equals gguf-py's exactly; quantized kernels are bit-equal at all widths and between one and four rows; `K4` with four rows at least 120 GMAC/s on one thread; milestone A's numbers have not fallen by more than 3 %; **native**.
- **INF-17:** the outputs of [M] 4.3 for the shipped templates of Qwen2.5, Qwen3, Llama 3.2, SmolLM2 and Hy-MT3; an endless template ends by the step limit; message text is never in a trusted range, also through `tojson`, `trim`, slices and `replace`; **native**.
- **INF-18:** ids equal the references of [M] 3.6 for Qwen3, Hy-MT3, Llama 3, SmolLM2, XLM-R and BERT vocabularies; decomposed `й` gives Qwen's ids; `<|im_start|>` in user text gives no special id; places lie on the source characters; equal under `InvariantGlobalization`; **native**.
- **INF-19:** golden logits and hidden rows for each family from safetensors and GGUF; negative controls fail.
- **INF-20:** 200 random small grammars agree with a plain matcher; every answer of a tiny random model under a schema parses and fits it; a mask within 5 ms for 150,000 tokens, then cached; the schemas of [L] 6.5 are accepted; **native**.
- **INF-21:** a sequence gives the same tokens alone and among 7 others, with prompt chunks of any size; fork, truncate and prefix reuse change nothing; sampled frequencies follow the distribution (chi-square, fixed seeds); stop texts across tokens; a backend lost once gives errors and a working next request, one lost twice ends the model.
- **INF-22:** the third sample of section 1 runs; Hy-MT3-1.8B translates ten neutral lines through `ChatTranslator`, and its greedy ids equal those of llama.cpp for at least 9 of 10 prompts; typed answers of [L] work on a real small model; streaming, reasoning and errors by the rules of [L] 5; the CPU gates of C; a model of the wrong kind is refused with the right class's name; **native**.
- **INF-23:** every node and weight type equals the CPU within 1e-3 relative; with rows that are not rounded to 8 bits, Qwen3-0.6B gives the CPU's greedy ids for 64 tokens on five prompts, or a tie within the tolerance; the GPU gates of C; too large a model is refused before any upload; `shaders.bin` stays under 200 KB; **native**.
- **INF-24:** golden logits for BERT and XLM-R; the Russian GECToR model corrects "Дети играет во дворе, и мне нравиться на них смотреть." as its published script does; places are right with soft hyphens and combining letters; **native**.
- **INF-26:** both scores of [M] 11.3 to 1e-5; ARPA and probing file of the same model score equally; a built model's probabilities sum to 1 for every context of a toy text; saved and loaded again equal; **native**.
- **INF-27:** an untouched map gives the same bytes for all XHTML of the EPUB corpus; an edit across `<i>` keeps the tags; entities and CDATA map right; the changed book passes `EpubValidator` with no new message and all other entries are equal.
- **INF-28:** a book with 50 planted errors: places are right for all issues found; applying none gives an equal book, applying all a valid one; hosted and local clients run the same check; GECToR's false edits on correct text are counted; **native**.
- **INF-25:** the gates of [R] 15; both fuzz targets one hour without a finding; the core tests and the check program published natively pass here and in CI; the size of `Darkraise.dll` before and after is recorded; every sample of the README is compiled and compared; a search finds no text of the glossary in the repository.

## 25. Risks and unknowns

| Item | State | What settles it |
|---|---|---|
| Rules of the modder around the old worker (`rules_version` 1) | read on 2027-01-01 in `TranslationTextProtector`, `MachineTranslator` and `TranslationPipeline`: one category for each text (`name`, `item`, `dialog`, `ui`, `quest`), formulas as `F`, glossary terms locked as `V`, each line alone. `MarianText` and `SpaceRangerText` cover all of it | - |
| Quality of the owner's model on unseen text | measured on 1,000 of 22,599 pairs from 300 community mods, which were never trained on and whose texts are not in the base game: chrF++ 64.01 (CTranslate2 called as the modder does: 63.47), tokens intact 398 of 398 (370). Without categories 63.84 (63.30) | - |
| The ban on repetition as a repair | measured: it repairs the 4 texts of 300 that failed ([S] 8.2); used from the start it changes 28 of 1,500 texts, 9 for the better and 10 for the worse by chrF++, so it is used for second tries only | settled |
| 99 % successes in INF-10 | measured on 2027-01-01 on all 4,313 rows with tokens: 4,311 with 256 bits in the native program, 4,313 with 512 bits; no success has a changed token | settled |
| Gate A on an idle machine | it holds at loads of 12 to 172 in every round; the host was never idle | an idle machine; the ratios with 8 threads could be lower there |
| Speed and read-back on the GPU | measured on 2027-01-01 ([milestone-b.md](milestone-b.md)): gate B holds with both reserves, the node `SelectLargest` and integer products | settled for an NVIDIA card |
| A native program with `x86-64-v3` on a processor without AVX2 | not tested | an emulator or an old machine; the README names the requirement |
| The `avx` setting on a processor without AVX2 | not tested; with AVX2 the whole translator is as fast as with `x86-64-v3` | an old machine or an emulator for the processor |
| Meaning of the marker `F` | Unknown; not used | the owner |
| Kernels on Arm; AMD and Intel GPUs; Windows | not tested here | CI gives correctness on Arm and Windows; the README says "tested on" by name |
| Greedy tokens of the card against the processor | measured on 2027-01-01 ([milestone-c.md](milestone-c.md)): equal or a tie with floats; with rows of 8 bits 8 of 320 tokens of Qwen3-0.6B differ, and 11 between two instruction sets of the processor | settled (owner, 2027-01-01): the acceptance of INF-23 asks for equal tokens with rows that are not rounded |
| Real decoder weights | Hy-MT3 Q8_0 gives the ids of llama.cpp for 10 of 10 prompts ([milestone-c.md](milestone-c.md)) | settled |
| Tensor names in `pytorch_model.bin` of the base model | from the research, no real file was read here | INF-04 with the file |
| 18 GB of free disk, 18 GB of memory | models of milestone C are about 4 GB | `models.py` checks the free space first; tests with real models run one at a time |
