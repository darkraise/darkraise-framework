# Models on this machine

`Darkraise.Inference` runs small models inside the program, on the processor or on a graphics card: a translator, language models,
classifiers, a grammar corrector, and models that count words. It is written against .NET alone, needs no Python and no native library,
and publishes with NativeAOT.

```csharp
using MarianTranslator translator = MarianTranslator.Load(folder, SpaceRangerText.Configure);
TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
Console.WriteLine(line.IsSuccessful ? line.TargetText : line.Error);
```

No model is in the package. Each class loads the files of one kind, and refuses others by name:

| Class | Models | Files |
| --- | --- | --- |
| `MarianTranslator` | Marian: opus-mt and what was trained from it | a folder of CTranslate2 or transformers, with its `.spm` files |
| `LanguageModel` | Llama, Mistral, Qwen2, Qwen3, dense HunYuan | a `.gguf` file, or a folder of transformers |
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

On Linux x64 with an AMD Ryzen 9 8945HX and an NVIDIA RTX 2060, until 2027-01-01:

- **One graphics card only.** No card of AMD or Intel, no Windows and no Mac was ever tried. Test a model on your card before you rely on it.
- These published models ran: `darkraise/srhd-translation` and `opus-mt-ru-en`; SmolLM2-135M, Qwen2.5-0.5B, Qwen3-0.6B, Qwen3-1.7B and
  Hy-MT3-1.8B; `gector-bert-ru`. Mistral, Llama 3, BERT, RoBERTa and XLM-RoBERTa were compared with transformers on tiny models alone.
- No Arm processor was tried.

Measured with native programs, on a machine that others used too:

| | Processor | RTX 2060 |
| --- | --- | --- |
| `srhd-translation`, 500 texts of a game | 24 to 28 texts/s, 8 threads | 109 to 114 texts/s |
| Qwen3-1.7B Q4_K_M, writing | 34 to 41 tokens/s, 4 threads | 140 to 142 tokens/s |
| Qwen3-1.7B Q4_K_M, reading the prompt | 395 to 510 tokens/s, 8 threads | 1,597 to 1,623 tokens/s |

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

The model can only write JSON that fits the type. Keep one client, because it remembers the schemas. Tools, files and `ExtraBody` are
`Unsupported`.

- **Memory:** room for 4 texts of 4,096 tokens is reserved (`MaxSequences`, `ContextLength`), about 1.8 GiB for Qwen3-1.7B beside its
  weights. With less, fewer texts run at the same time, which `FallbackReason` says. On the processor a model may take 60 % of what the
  program can have.
- What `GenerationOptions` leaves null comes from the model's own settings; `Temperature = 0` always takes the likeliest token.
  `Thinking` switches the reasoning of a model that has it, and `Reasoning` holds it, apart from `Text`.
- An answer that ends with `TokenLimit` or `ContextFull` is cut off and no failure, so look at `End`.
- A message that holds a model's own marks, such as `<|im_start|>`, stays text and cannot change roles.
- Chat templates are a part of Jinja. What is missing is refused while loading, by name and line; `ChatTemplate` in the options
  replaces the template.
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

var translator = container.GetRequiredService<ITranslator>();
var chat = container.GetRequiredKeyedService<IChatClient>("local");
```

A model is loaded when it is first asked for, and lives as long as the container.

## Errors and limits

- `Load` throws: a `FileFormatException` for a file that is damaged, too large or not supported, an `IOException` for one that is missing,
  a `ComputeDeviceException` for a missing card or too little memory.
- A translation and an answer say in `Error` what failed. `TextClassifier`, `TokenTagger` and `GrammarTagger` throw instead.
- Files are untrusted: every size in them is checked against `InferenceLimits` and the length of the file, and nothing in a PyTorch file is
  run. **Do not shorten or overwrite the file of a model that is loaded.**
- Not there: training, a downloader, pictures, sound or tools for local models, and several cards for one model.

## The program `darklm`

`samples/Darkraise.Inference.Cli` does all this from the command line: `info`, `translate`, `evaluate`, `run`, `bench` and `proofread`.
`darklm --help` lists the options. A command ends with 1 when an answer was cut off, as `run --raw` always is at `--max-tokens`, or when
lines or texts failed. Redirected input has to be UTF-8, or to begin with a byte order mark.
