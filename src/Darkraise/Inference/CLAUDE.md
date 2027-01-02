# Inference

What a caller can do, and what was measured: `README.md`. This guide is for changing the code.

## Parts

`InferenceLayeringTests` holds which part may name which; add a dependency there only with a reason. Nothing names `Net` or a provider, so
the module stays in a build with `-p:WithoutNet=true`.

- The root - the public classes: `MarianTranslator` (in `Translation`), `LanguageModel`, `EmbeddingModel`, the encoders' `TextClassifier`,
  `TokenTagger` and `GrammarTagger`, and `LocalChatClient`, which makes a `LanguageModel` an `IChatClient`.
- `Files` - containers of weights (`IWeightContainer`) and `ModelFolder`, which finds them. Files are mapped, and their rows are read
  while a backend loads.
- `Tokenization` - unigram, BPE and WordPiece, from `.spm`, `tokenizer.json`, the older vocabulary files or GGUF.
- `Architectures` - `StoredModel` joins the configuration with the names of the weights in a `TransformerSpec`; `TransformerBuilder`
  makes the graphs of its steps. `VectorSettings` reads how an embedder pools.
- `Compute` - the graph (`GraphNode`, `GraphBuilder`) and the backend's interface. Only `BackendSelector` names both backends.
- `Cpu` - a plan is a list of `CpuStep`s over panels of weights (`BytePanels`, `FloatWeight`, `BlockPanels`) with the kernels of one width.
- `Vulkan` - `Native` (the loader and the generated API), `Device` (card, memory, submissions, pipelines), `Plans`, `Shaders`.
- `Quantization` - rows to bytes, and the blocks of GGUF.
- `Running` - queues, beam search, the cache and the scheduler of language models, sampling, and `ReloadingModel` for a lost card.
  `LoadedEncoder` serves the classifiers and the embedders; float weights become 8-bit blocks for the embedders and 8-bit rows for the rest.
- `Translation` - cutting, markers, retries. `Templates` - Jinja. `Constraints` - JSON Schema and calls of tools to masks of tokens.
  `NGrams`, `Evaluation`.

`Darkraise.Proofreading` and `Games/SpaceRanger/Translation` are built on the public classes.

## Rules

- **Files are untrusted.** Check a size from a file against `InferenceLimits` and the bytes that are left before anything is reserved, and
  throw a `FileFormatException`. What is valid but not supported is an `UnsupportedFormatException` that names it; never guess.
- **Text of a caller is never a special token.** Language models split around special tokens only in what a template itself wrote
  (`MarkedText`). In a Gemma vocabulary the runs of line breaks, spaces and tabs and the HTML tags are tokens in a caller's text too
  (`ContentTokens`). Every other added token stays text there, in every family.
- **What shares a step must not change an answer.** A row gets the same bits whatever stands beside it; tests compare texts alone and
  together. There is one exception: on a graphics card, products with F32, F16 or BF16 weights round by the rows of their plan, so a
  language model with such weights can choose another token where two are close. Embedders keep to one plan capacity (`RoundsByCapacity`).
- **No text of a model's input or output in a log or an exception**, and no text of a game in the repository, a fixture or a test message.
- **No declared P/Invoke.** Vulkan is loaded with `NativeLibrary` and called through function pointers, only when a card is asked for.
- A new reader of files or texts gets a place in the fuzz target `inference-files` or `inference-text`, and a seed in its `Seeds()`.
  A new form goes to the end and is picked by its own number alone, so that the stored inputs of the others keep their meaning.
- A number that is not finite ends the request with an error and never becomes text.

## Kernels

- `ScalarKernels` is the definition. Integer kernels give its bits at every width, float kernels the same up to rounding. Whole models
  differ between widths, so never pin the text of a real int8 model.
- The 256- and 512-bit kernels call `Avx`, `Avx2`, `Fma` and `Avx512*` by name, never operators of `Vector256` or `Vector512`: NativeAOT
  that asks for AVX2 at run time splits each of them into two of 128 bits. Make vectors after a call of a helper, not before it, because
  a call keeps none of them in its register.
- A kernel needs all widths, a test against the scalar one, and a check `simd <Type>.<Method>` in
  `tests/Darkraise.AotTests/Modules/SimdChecks.Inference.cs` (`SimdGuardTests`).
- Measure a change natively with `x86-64-v3`, with `darklm bench` or `tools/inference/compare.py speed`, on an idle machine.

## Vulkan

- Shaders are GLSL, compiled into committed `Shaders/*.bin` by `tools/inference/shaders.py build`; a program only reads those. The tool
  names the versions of glslangValidator and spirv-tools that it needs; `check` compares.
- A line `// module name: MACRO` at the top of a shader makes one module. Where there are modules with and without integer products, both
  give the same bits. The two attention shaders did so on the cards that were tried, which Vulkan does not guarantee.
- `VulkanApi.g.cs` is generated by `tools/inference/vulkan_api.py`. A missing command or structure goes into the lists of that script.
- After a change of a plan, a barrier or a shader, run the tests of `Inference/Vulkan` with the validation layer of Khronos on
  (`VK_INSTANCE_LAYERS=VK_LAYER_KHRONOS_validation`) and read its messages; only the CI job `inference-vulkan` switches it on. Its checks of barriers
  are switched on in a `vk_layer_settings.txt`, as in that job. Its GPU-assisted mode was seen to hang.
- A lost device is a `ComputeDeviceException` from everything that used it; `ReloadingModel` opens a new one.

## Layers, states and the cache

- A language model has a list of layers, each with its frequencies and its window. All rows stay in the cache, and windowed layers get
  ranges and origins from `LanguageGraph.FillWindows`. A windowed `Attention` needs its origins on the card: both shaders count their
  parts of 16 keys from there.
- `KeySharing.IsFaster` decides whether rows share the keys of their text on the card. Tests of small graphs pass `fullGroups: 1` to
  `VulkanBackend`, or they never reach the shader for it.
- `Convolve` and `DeltaRule` keep something of each text in a cell, a row of an F32 state. Their input `runs` is I32 [texts, 4]: first row,
  rows, cell to read (-1 for zeros), cell to write. Runs follow each other without a gap and cover all rows; no cell is written twice, or
  read and written in one run. The order inside a `DeltaRule` cell belongs to the backend.
- A node that writes a state overrides `GraphNode.Written`. A new state with a row for each text goes into `TextStates`, one with a row for
  each token into `LanguageStates`.
- **A cell in use is never written:** a step reads one and writes another. So a recurrent text goes on only from the end of a slot or from a
  saved place. `GenerationPrompt.FindSaves` says where those are, and `KeyValueCache.Save` which one goes when half of the
  4 x `MaxSequences` cells are saves.

## Calls of tools

- `ConversationWriter.FindToolForm` knows the form by the source of the template, never by the name of the model. A new form goes into
  `ToolCallForm`, `FindToolForm`, and `HasMarksIn`, `Create` and `Read` of `ToolGrammar`.
- `TaggedParameter` decides how an argument between tags is held and read.
- `ConversationWriter.ToolPrompt` was chosen by trial with Gemma 3 4B. Change it only after trying it with a model, on other questions than
  those of `PublishedModelsTests`.

## Adding

- **A family of language models:** a row in `StoredModel.Families`, its GGUF name in `DecoderFamily.GgufNames`, and its settings in the
  `LanguageSpec` that `DecoderFamily.Read` makes. Refuse every setting of `config.json` that changes the network and is not built. Rows
  that a file stores merged or in another order are a `RowChoice` in `NameMap`. Then a tiny model in `golden.py`.
- **An embedder:** its network as an encoder or a language model, and its files in `VectorSettings`. A setting that would change the
  vectors is followed or refused by name.
- **A node:** a sealed record in `GraphNode.cs`, a method of `GraphBuilder`, a step in `CpuPlanBuilder`, a shader and its case in
  `PlanCompiler`, and a row in the tests that compare the backends.
- **A type of blocks:** `TensorType`, `BlockCodec`, a form in `BlockPanels`, `VulkanRows` and `blocks.glsl`.
- **A container:** an `IWeightContainer`, its place in `ModelFolder`, and tests with cut and damaged files.

## Tests

- `tests/Darkraise.Core.Tests/Inference/<Part>`. `InferenceDocumentationTests` holds the samples of `README.md`: change both.
- The corpus `tests/assets/verification/conformance/inference` holds tiny models with the numbers of transformers, CTranslate2 and other
  reference programs; `tools/inference/golden.py` writes it and `--check` compares. Never edit it by hand, and never widen a tolerance to
  make a model fit.
- Tests of published models have the trait `Category=ModelFiles`. They are skipped without `DARKRAISE_INFERENCE_MODELS`. When it is
  set, those of language models and embedders are skipped for a model that is missing, and the others fail. `tools/inference/models.py fetch` gets them.
- Tests of a card are skipped without one, and fail instead with `DARKRAISE_VULKAN_REQUIRE=1`. `FakeDriver` plays errors that no real
  driver gives on demand.
- Native checks: `tests/Darkraise.AotTests/Modules/InferenceChecks.*.cs`. A new path through generics or function pointers needs one.
