# Models on this machine

`Darkraise.Inference` runs small models inside the program, on the processor or on a graphics card: a translator, language models,
models that turn texts into vectors, classifiers, a grammar corrector, and models that count words. It is written against .NET alone,
needs no Python and no native library, and publishes with NativeAOT.

```csharp
using MarianTranslator translator = MarianTranslator.Load(folder, SpaceRangerText.Configure);
TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
Console.WriteLine(line.IsSuccessful ? line.TargetText : line.Error);
```

No model is in the package. Each class loads the files of one kind, and refuses others by name:

| Class | Models | Files |
| --- | --- | --- |
| `MarianTranslator` | Marian: opus-mt and what was trained from it | a folder of CTranslate2 or transformers, with its `.spm` files |
| `LanguageModel` | Llama, Mistral, Qwen2, Qwen3, dense HunYuan; of Gemma 3 and dense Qwen3.5 the text part | a `.gguf` file, or a folder of transformers |
| `EmbeddingModel` | BERT, RoBERTa, XLM-RoBERTa, Qwen3 and Gemma 3 that make vectors | a folder of sentence-transformers; of the last two also a `.gguf` file |
| `TextClassifier`, `TokenTagger` | BERT, RoBERTa, XLM-RoBERTa with labels for texts or words | a folder of transformers |
| `GrammarTagger` | GECToR | the published folder, with its `gector-meta.json` |
| `NgramModel` | counts of words or characters | ARPA, or a probing binary of KenLM |

Keep a loaded model and use it from several threads: requests that run at the same time share the work. `Dispose` frees the memory.

**Publish a native program with AVX2, or it is several times slower:**

```xml
<IlcInstructionSet>x86-64-v3</IlcInstructionSet>
```

Without it NativeAOT compiles for the oldest x64 processors, and the library cannot change that; `Device.Details` says so.
`x86-64-v3` needs a processor with AVX2. `avx` is as fast where there is AVX2 and is meant to run where there is only AVX, which was
never tried. `x86-64-v4` uses AVX-512. A program that is not published natively needs nothing.

## What was tried

On Linux x64 with an AMD Ryzen 9 8945HX and an NVIDIA RTX 2060, until 2027-01-02:

- **One graphics card only.** No card of AMD or Intel, no Windows and no Mac was ever tried. Test a model on your card before you rely on it.
- These published models ran: `darkraise/srhd-translation` and `opus-mt-ru-en`; SmolLM2-135M, Qwen2.5-0.5B, Qwen3-0.6B, Qwen3-1.7B and
  Hy-MT3-1.8B; Gemma 3 270M, 1B (also the QAT file) and 4B; Qwen3.5 0.8B, 2B, 4B and 9B; `gector-bert-ru`; and for vectors
  `multilingual-e5-small`, `bge-m3`, Qwen3-Embedding-0.6B (GGUF), `embeddinggemma-300m` and `harrier-oss-v1-270m`.
- Mistral, Llama 3 and the classifiers on BERT, RoBERTa and XLM-RoBERTa were compared with transformers on tiny models alone. Gemma 3
  12B was not tried.
- No Arm processor was tried.

Measured with native programs, on a machine that others used too:

| | Processor | RTX 2060 |
| --- | --- | --- |
| `srhd-translation`, 500 texts of a game | 24 to 28 texts/s, 8 threads | 109 to 114 texts/s |
| Qwen3-1.7B Q4_K_M, writing | 34 to 41 tokens/s, 4 threads | 140 to 142 tokens/s |
| Qwen3-1.7B Q4_K_M, reading the prompt | 395 to 510 tokens/s, 8 threads | 1,597 to 1,623 tokens/s |
| Gemma 3 1B Q4_K_M, writing | 43 to 45 tokens/s, 4 threads | - |
| Gemma 3 4B Q4_K_M, writing; reading | - | 69; 637 to 702 tokens/s |
| Qwen3.5 2B Q4_K_M, writing | 33 to 37 tokens/s, 4 threads | - |
| Qwen3.5 4B Q4_K_M, writing; reading | - | 64; 594 to 631 tokens/s |
| `bge-m3` from its folder, texts of 127 tokens | 1,176 to 1,296 tokens/s, 8 threads | - |

## The device

```csharp
using MarianTranslator translator = await MarianTranslator.LoadAsync(folder, options =>
{
    SpaceRangerText.Configure(options);
    options.Device = DevicePreference.PreferGpu;
});
Console.WriteLine(translator.Device.FallbackReason ?? $"Runs on {translator.Device.Name}.");

IReadOnlyList<MarianTranslation> lines = await translator.TranslateManyAsync(texts);
```

- The default is the processor. `PreferGpu` takes the card when the model fits into its free memory, and else the processor, with the
  reason in `FallbackReason`. `RequireGpu` throws a `ComputeDeviceException` instead.
- A card needs a driver with Vulkan 1.3. Nothing is installed beside the driver, and a machine without one is no error.
  `GpuDevices.List()` names the cards and what each lacks; `GpuName` chooses one of several.
- When a card is lost, what runs fails, and the next request loads the model again. A second loss within a minute ends the model.
- `Threads` is two thirds of the logical processors unless you set it.
- Answers can differ a little between the card and the processor, and between processors, because weights and sums are rounded.

## Translating

`TranslateManyAsync` is faster than one call after another, and keeps the order.

- **A success has exactly the tags and values of its text**, which `FormatTags`, `Placeholders` and `Formulas` find. A text for which
  the model does not manage that is an error, and the caller keeps the original. This holds for what the patterns find, and not for
  plain numbers: in 1,200 texts with digits 18 translations lost one. `TranslationChecks.Find` lists such signs. A character that the
  model's vocabulary lacks, such as a curly quotation mark, can be missing too.
- `Info.KnowsMarkers` says whether the model was trained to carry tags through a sentence. One that was not, as opus-mt, gets
  the text in pieces between the tags, which gives worse sentences.
- `Glossary` replaces a text that is a term as a whole. For a term inside a sentence give a `MarianText` with `Known` parts; the sentence
  around it tends to get worse.
- `Beams = 1` is nearly twice as fast as the default of 4. `Score` sorts the least certain translations to the front.
- The language pair is read from the `source_lang` and `target_lang` of `tokenizer_config.json`; another one is an error.
- `TranslationScores.Chrf` measures translations against references, as sacreBLEU does.

A text quest of Space Rangers, a `.qm` or `.qmm` file, is translated as a whole with any `ITranslator`:

```csharp
QuestTranslation quest = await new QuestTranslator(translator).TranslateAsync(File.ReadAllBytes(source));
File.WriteAllBytes(target, quest.Data);
foreach (QuestTextProblem problem in quest.Problems)
    Console.WriteLine($"{problem.Address}: {string.Join(" ", problem.Reasons)}");
```

The result is always a `.qmm` file in which only texts differ. A text that failed stays as it was; `Problems` lists it, and also
translations that look wrong. Give a `ChatTranslator` the pattern `SpaceRangerText.ProtectedText`, or it can break formulas.

## Language models

```csharp
using LanguageModel model = LanguageModel.Load(file);
GenerationResult answer = await model.AskAsync("Why is the sky blue?", new() { MaxTokens = 200 });
Console.WriteLine(answer.Error ?? answer.Text);
```

`AskAsync` sends one message, written as the model's chat template wants it. `StreamAsync` goes on from a plain text, piece by piece.
For conversations, system texts, streams of answers and typed answers, take the model as an
[`IChatClient`](../Llm/README.md), as the hosted ones are:

```csharp
IChatClient chat = model.AsChatClient();
ChatResponse<Verdict> verdict = await chat.CompleteAsync($"Is this kind? {review}", ReviewJson.Default.Verdict);
Console.WriteLine(verdict.IsSuccessful ? $"Kind: {verdict.Value.IsKind}" : verdict.Error.Message);
```

```csharp
sealed record Verdict(bool IsKind);

[JsonSerializable(typeof(Verdict))]
sealed partial class ReviewJson : JsonSerializerContext;
```

The model can only write JSON that fits the type. Keep one client, because it remembers the schemas. Files and `ExtraBody` are
`Unsupported`, and so is a typed answer together with tools.

- **Memory:** room for 4 texts of 4,096 tokens is reserved (`MaxSequences`, `ContextLength`), about 1.8 GiB for Qwen3-1.7B beside its
  weights. With less, fewer texts run at the same time, which `FallbackReason` says. On the processor a model may take 60 % of what the
  program can have. Qwen3.5 also keeps 4 states for each of `MaxSequences`, of 19 MiB each with 0.8B and 2B, and of 50 MiB with 4B and 9B.
- The next turn of a conversation reads only the last answer and the new message. Prompts with the same long beginning share it; Qwen3.5
  reads that beginning twice, and from the third prompt on no more.
- What `GenerationOptions` leaves null comes from the model's own settings; `Temperature = 0` always takes the likeliest token. Where
  neither you nor the files name a temperature, two families follow the advice of their publishers; other families take the likeliest
  token:

  | | `Temperature` | `TopK` | `TopP` | `PresencePenalty` |
  | --- | --- | --- | --- | --- |
  | Gemma 3 | 1 | 64 | 0.95 | 0 |
  | Qwen3.5 | 1 | 20 | 0.95 | 1.5 |

  Those of Qwen3.5 are for answers with reasoning. Without it, its publisher advises a temperature of 0.7 and a top-p of 0.8 for 4B and 9B,
  and a top-p of 1 and a penalty of 2 for 0.8B and 2B; for exact code with reasoning, a temperature of 0.6 without a penalty.
- Without a penalty Qwen3.5 tends to reason without end. Name one yourself when you set a temperature, and always set `MaxTokens`.
- `Thinking` switches the reasoning of a model that has it, and `Reasoning` holds it, apart from `Text`.
- An answer that ends with `TokenLimit` or `ContextFull` is cut off and no failure, so look at `End`.
- A message that holds a model's own marks, such as `<|im_start|>`, stays text and cannot change roles.
- The weights of Gemma 3 and EmbeddingGemma stand under Google's Gemma Terms of Use, which you accept when you take them. Nothing of them is
  in this package.
- Chat templates are a part of Jinja. What is missing is refused while loading, by name and line; `ChatTemplate` in the options
  replaces the template.
- **On a card, weights in F32, F16 or BF16 round by what shares a step,** so a language model or a translator can choose another token
  where two are close, when other texts run beside it. `QuantizeWeights = true` avoids that on a card with integer products.
- GGUF weights: F32, F16, BF16, Q4_0, Q5_0, Q5_1, Q8_0, and the K types of 4, 5 and 6 bits (Q4_K_M, Q5_K_M and the like). Fewer bits,
  Q4_1 and mixtures of experts are refused.

A translation model such as Hy-MT3 works through `ChatTranslator`, with the prompt it was trained with:

```csharp
var translator = new ChatTranslator(
    chat,
    new ChatTranslatorOptions { Prompt = TranslationPrompts.HunYuan, ProtectedText = SpaceRangerText.ProtectedText }
);
TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
```

Without a type, a JSON Schema does the same:

```csharp
OutputConstraint constraint = OutputConstraint.FromJsonSchema(schema);
GenerationResult json = await model.AskAsync(question, new() { Constraint = constraint });
```

Its documentation lists the keywords; any other is an `ArgumentException` that names its place. Only a complete answer is valid JSON.

## Tools

A local model calls functions of the program through the same classes as a hosted one:

```csharp
ChatTool weather = ChatTool.Create(
    "get_weather",
    "The weather of a city today.",
    WeatherJson.Default.City,
    (city, cancellationToken) => Task.FromResult(forecasts.GetValueOrDefault(city.Name, "unknown"))
);
var session = new ChatSession(
    model.AsChatClient(),
    new ChatSessionOptions { Chat = new ChatOptions { Tools = [weather] } }
);
ChatResponse reply = await session.SendAsync("Do I need an umbrella in Huế?");
Console.WriteLine(reply.IsSuccessful ? reply.Text : reply.Error.Message);
```

```csharp
sealed record City(string Name);

[JsonSerializable(typeof(City))]
sealed partial class WeatherJson : JsonSerializerContext;
```

The chat template says how a model calls:

| Form | Models |
| --- | --- |
| JSON between `<tool_call>` marks | Qwen2.5, Qwen3 |
| each argument between tags | Qwen3.5 |
| JSON alone | Llama 3.2 |
| a text of this library tells the model about the tools | models whose template knows none: Gemma 3, SmolLM2 and others |

With a template that has tools in another form a request with tools is `Unsupported`. Mistral's own templates for tools do not load,
because they use parts of Jinja that are missing here; `ChatTemplate` replaces them by one without tools.

- A strict tool gets only arguments that fit its schema. **They are still input from outside:** the model can be talked into any call, so a
  tool checks what it is asked to do.
- **Small models call badly.** Gemma 3 4B called the right tool in 10 of 10 questions, and one in 2 of 12 messages that needed none.
  Gemma 3 1B did so in 10 of 10 and in 11 of 12: give it tools only where a call is expected. Qwen3.5-0.8B managed 10 of 10 with 8 bits
  and 7 of 10 with Q4_K_M.
- In the two forms without marks an answer makes one call, and a text that begins like one, `{"name":`, counts as a call.
- Qwen3.5 writes arguments without quotes and in the order of the schema:
  - One that is not required and that it thinks of too late is missing.
  - One that may be a text or something else is read as the other first: `12` becomes a number.
  - A text cannot hold a line with `</parameter>` alone.
  - A strict tool with `minLength` or `maxLength` on a text, and some other mixtures with texts, are `Unsupported`; with
    `isStrict: false` a warning names what the model is not held to. Names of parameters have no `>` and no line break.
- A call that has a member twice goes back to the model as an error of the tool.

## Vectors

`EmbeddingModel` turns texts into vectors that are close when the meanings are, also between languages:

```csharp
using EmbeddingModel model = EmbeddingModel.Load(folder, options =>
{
    options.QueryPrompt = "query: ";
    options.DocumentPrompt = "passage: ";
});
LlmResult<EmbeddingBatch> documents = await model.EmbedAsync(texts, new() { Input = EmbeddingInput.Document });
LlmResult<EmbeddingBatch> asked = await model.EmbedAsync([question], new() { Input = EmbeddingInput.Query });
if (documents.IsSuccessful && asked.IsSuccessful)
{
    ReadOnlyMemory<float> query = asked.Value.Vectors[0];
    float Similarity(int i) => query.ToArray().Zip(documents.Value.Vectors[i].ToArray(), (a, b) => a * b).Sum();
    Console.WriteLine(texts[Enumerable.Range(0, texts.Length).MaxBy(Similarity)]);
}
```

Each vector has the length 1, so the sum of products of two is their similarity. It is an [`IEmbeddingClient`](../Llm/README.md), as the
hosted ones are.

**Many models need a text before each text, and get worse without a sign when it is missing.** `Input` says what the texts are for. A
folder may hold these prompts; a `.gguf` file never does, and the card of e5 alone names its own. Where the engine knows none, `Input` is an
error until you set `QueryPrompt` or `DocumentPrompt`, to `""` for nothing. Without `Input` nothing is put before a text.

| Model | `QueryPrompt` | `DocumentPrompt` | To set | `Dimensions` |
| --- | --- | --- | --- | --- |
| multilingual-e5 small, base, large | `query: ` | `passage: ` | both | whole |
| multilingual-e5-large-instruct | `Instruct: {task}\nQuery: ` | `""` | both | whole |
| bge-m3, USER-bge-m3 | `""` | `""` | both | whole |
| arctic-embed-l-v2.0 | `query: ` | `""` | the second | 256 |
| Qwen3-Embedding-0.6B | `Instruct: {task}\nQuery:`, no space behind it | `""` | both for a `.gguf` | 32 and more |
| Harrier 270m, 0.6b | `Instruct: {task}\nQuery: ` | `""` | the second | whole |
| EmbeddingGemma 300m | `task: search result \| query: ` | `title: none \| text: ` | both for a `.gguf` | 512, 256, 128 |

`\n` is a line feed, and the last space counts. The task is an English sentence; that of search in the files of Qwen and Harrier is "Given a
web search query, retrieve relevant passages that answer the query". The last column has the shorter lengths that the publishers name.

- A text with more than `MostTokens` tokens, at most 8,192, is an error. `Tokenizer` counts them, so that you can cut long documents.
- On the processor float weights become 8-bit blocks; `QuantizeWeights = false` keeps them.
- `default_prompt_name` of a folder is not used. Other poolings than the mean, the first or the last token are refused, and so is a
  `.gguf` file of EmbeddingGemma without its dense layers.
- The vectors of two models cannot be compared. After a change of the model, or of a prompt, embed everything again.

## Labels

```csharp
using TextClassifier classifier = TextClassifier.Load(topics);
Classification topic = (await classifier.ClassifyAsync([text]))[0];
Console.WriteLine($"{topic.Label}: {topic.Probability:P0}");

using TokenTagger tagger = TokenTagger.Load(names);
IReadOnlyList<TaggedWord> words = (await tagger.TagAsync([text]))[0];
foreach (LabelledSpan name in TaggingScores.FromTags(words))
    Console.WriteLine($"{name.Label}: {text.Substring(name.Start, name.Length)}");
```

Long texts are read in parts that overlap. `TaggingScores.Spans` gives precision, recall and F against labels that people made.
Of an ONNX file the weights alone are read, in 16 or 32 bits.

## Proofreading

`Darkraise.Proofreading` finds errors in texts and EPUB books and corrects a copy:

```csharp
using GrammarTagger tagger = GrammarTagger.Load(folder);
var proofreader = new EpubProofreader(new Proofreader([new GrammarCheck(tagger), new ChatCheck(chat)]));
EpubProofreadingReport report = await proofreader.CheckAsync(book);
foreach (EpubIssue found in report.Issues)
    Console.WriteLine($"{found.Document}: {found.Issue.Original} -> {found.Issue.Replacement}");

EpubIssue[] accepted = [.. report.Issues.Where(found => found.Issue.Source == "chat")];
OperationResult written = await EpubProofreader.ApplyAsync(book, corrected, accepted);
```

**No check finds everything, so a person has to read the list.** In a small Russian book with 50 planted errors:

| | Found | Corrected as intended | False corrections |
| --- | --- | --- | --- |
| `GrammarCheck` with `gector-bert-ru` | 23 | 23 | 0 |
| `ChatCheck` with Qwen3-1.7B on this machine | 27 | 22 | 2 |

The two were not tried together, and no hosted model was tried. In 15,000 words of good text GECToR made 8 false corrections, all with
a high confidence, so a threshold does not remove them. It is weak on spelling.

- `GrammarCheck` and `ChatCheck` propose corrections. `UnlikelyTextCheck` only points at words that are probably damaged, and needs a
  model of the characters of the language. Where two checks differ, the first one in the list decides.
- `ChatCheck` throws away an answer that changes over 30 % of the words (`MaxChangedShare`). With a hosted client the text of the book
  goes to that provider.
- What was not checked, such as passages in another language, is in `Problems`.
- `ApplyAsync` changes characters of text alone; markup and all other files stay as they are. A protected book is refused.
- `Proofreader.CheckAsync` does the same for any list of passages.

## Counting words and characters

```csharp
var builder = new NgramModelBuilder(
    new NgramOptions
    {
        Unit = NgramUnit.Character,
        Order = 6,
        AllowFallbackDiscounts = true,
    }
);
foreach (string sentence in sentences)
    builder.Add(sentence);
OperationResult<NgramModel> built = builder.Build();
if (built.Success)
    built.Data!.Save(file);
else
    Console.WriteLine(built.Message);
```

`Score` tells how likely a sentence is, and `ScoreUnits` how likely each word or character in it is. Everything is counted in memory, up to
100 bytes for each different sequence. Binaries of KenLM with tries or quantized numbers are not read.

## Registration

```csharp
container.AddMarianTranslator(folder, SpaceRangerText.Configure);
container.AddLanguageModel(file, options => options.MaxSequences = 1, key: "local");
container.AddEmbeddingModel(embedder);

var translator = container.GetRequiredService<ITranslator>();
var chat = container.GetRequiredKeyedService<IChatClient>("local");
var vectors = container.GetRequiredService<IEmbeddingClient>();
```

A model is loaded when it is first asked for, and lives as long as the container.

## Errors and limits

- `Load` throws: a `FileFormatException` for a file that is damaged, too large or not supported, an `IOException` for one that is missing,
  a `ComputeDeviceException` for a missing card or too little memory.
- A translation, an answer and vectors say in `Error` what failed. `TextClassifier`, `TokenTagger` and `GrammarTagger` throw instead.
- Files are untrusted: every size in them is checked against `InferenceLimits` and the length of the file, and nothing in a PyTorch file is
  run. **Do not shorten or overwrite the file of a model that is loaded.**
- Not there: training, a downloader, pictures or sound for local models, mixtures of experts, sparse vectors and ranking, a store for
  vectors, and several cards for one model.

## The program `darklm`

`samples/Darkraise.Inference.Cli` does all this from the command line: `info`, `translate`, `evaluate`, `run`, `embed`, `bench`
and `proofread`.
`darklm --help` lists the options. A command ends with 1 when an answer was cut off, as `run --raw` always is at `--max-tokens`, or when
lines or texts failed. Redirected input has to be UTF-8, or to begin with a byte order mark.
