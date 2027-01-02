# Repository reference for `Darkraise.Llm` and `Darkraise.Inference`

Read on 2026-12-31 in `/root/darkraise-framework-ai`, branch `feat/llm-client`, HEAD `8cda72957d`. Every path is relative to that
root. Statements are read from the files; what is concluded from them is marked **Inference**, what was not settled **Unknown**.
No outside source was used, so there are no URLs.

## 1. Facts that change a design

1. **`string.Normalize` returns its input unchanged for non-ASCII text under invariant globalization.** Measured here on .NET
   10.0.16 with `InvariantGlobalization=true`: FormC, FormD, FormKC and FormKD all left `e` + U+0301, U+0439, U+FB01 and U+FF21 as they were,
   without an exception. NativeAOT checks (`tests/Darkraise.AotTests`) and `dlender` run in that mode. Tokenizers that need NFC, NFD or
   NFKC must therefore bring their own tables. Core has canonical data only (section 7); **NFKC/NFKD data does not exist here**.
2. **.NET 10 has no managed API for AVX512-VNNI or AVX512-BF16.** The `IsSupported` classes of `System.Runtime.Intrinsics.X86` are, among others,
   `Avx512F/BW/CD/DQ/Vbmi/Vbmi2` (true on this host), `AvxVnni`, `AvxVnniInt8`, `AvxVnniInt16`, `Avx10v1`, `Avx10v2` (all **false** on this
   Zen 4 host, which has only the EVEX form of VNNI). Int8 kernels on this host therefore use `MultiplyAddAdjacent` of `Avx2` or
   `Avx512BW`, not `vpdpbusd`. Arm has `Dp`. Whether the JIT turns a widening pattern into VNNI by itself: Unknown.
3. **Core has no 512-bit code at all**, and `SimdGuard` rejects it as written (section 9).
4. **`System.Threading.RateLimiting` and `System.Numerics.Tensors` are not in the `Microsoft.NETCore.App` runtime** (load fails with
   `FileNotFoundException`), and core takes no package. Pacing and tensor primitives must be written.
5. **An LLM POST is not retried on 5xx or a timeout** unless it is marked safe (section 3).
6. **There is no NDJSON reader, no MCP client, no JSON Schema type or validator, no read-only memory-mapped `IByteSource`, no Vulkan or
   shader precedent, and no cross-platform native import** in the repository.
7. **The host has `libvulkan.so.1` (1.4.309) and an RTX 2060 (API 1.4.329, driver 595.99.02) but no shader compiler**: `glslc`,
   `glslangValidator`, `spirv-as`, `spirv-val`, `spirv-opt`, `slangc` and `dxc` are absent. `csharpier` and `fd` are not on the `PATH` of a plain shell either.
8. `docs/dforge/` is git-ignored (`.gitignore:378`): every file of the epic folder, this one too, needs `git add -f`.
9. Disk: 26 GB free of 197. RAM: 18 GB, 11 available; builds and tests run under a 6 GB cap, so a test cannot hold a multi-GB model in
   private memory. **Inference:** pages of a read-only file mapping count to the cgroup but can be reclaimed, so mapped models exceed it safely, at a cost in speed.

## 2. Rules of the code

| Rule | Where |
|---|---|
| BCL only in core; no P/Invoke method in `Darkraise.dll` | `CLAUDE.md` Key Design Principles; `tests/Darkraise.Tests/Portability/CorePortabilityTests.cs:9` |
| CA1416 error, warnings as errors, `AnalysisLevel latest-recommended`, `IsAotCompatible`, unsafe only for pointer kernels | `src/Darkraise/Darkraise.csproj:8-16` |
| Result types over exceptions; exceptions for disposal, invalid configuration, what cannot be recovered | `src/Darkraise/CLAUDE.md` |
| Options are plain classes set by `Action<TOptions>`; `Add*`, `Configure*`, `With*`, `Use*`, `TryAdd*`; builders return `this` | same |
| `CancellationToken` last, `Async` suffix, `Task` in public API, `ValueTask` only for hot-path interfaces, no `async void` | same |
| One `*Registration.cs` for each feature; registration by type; nothing scans assemblies; clients are singletons | same |
| No comments by default; only a non-obvious why | user rules |
| `csharpier format <files>`, width 130; never `dotnet csharpier` | `CLAUDE.md` Commands |
| YAGNI: nothing is built before a consumer needs it | `CLAUDE.md` |

Folder settings: `src/Darkraise/Net/.editorconfig` makes **CA2007** an error (`ConfigureAwait` on every await, pinned by
`tests/Darkraise.Core.Tests/Net/LibraryAwaitTests.cs`). New modules set **CS1591** to error (`IO`, `Data`, `Remote`, `Audio`, `Models`,
`Text/Unicode`, ... do). `Llm` should set both, `Inference` CS1591. CS1591 = error is also what puts a folder under `ModuleGuard` (section 9).
Core code that does not follow this and is no model: `RateLimitation/Notion/NotionApiClient.cs` (raw `HttpClient`, `EnsureSuccessStatusCode`).

Failures of file readers are subclasses of `Darkraise.Imaging.FileFormatException` (`src/Darkraise/Imaging/FileFormatException.cs`:
`FileFormatException` :4, `MalformedFileException` :16, `ImageLimitExceededException` :24, `UnsupportedFormatException` :79), although the namespace is `Darkraise.Imaging`; `Ocr`, `Fonts`,
`Archives` and `SpaceRanger` use them so. A module may have its own limit type: `AudioLimitExceededException` (`Audio/AudioLimits.cs:42`),
`ModelLimitExceededException` (`Models/ModelExceptions.cs:7`; that name is taken, and means 3D models).
**Naming hazard:** `Darkraise.Models` is 3D models; `Darkraise.Layout`, `Darkraise.Transcoding` and `Darkraise.Scripting` exist too.

## 3. HTTP (`src/Darkraise/Net/Http`)

| Need | Member |
|---|---|
| Client | `RestClient` ctor `RestClient.cs:38`; `(Action<RestClientOptions>)` :125; internal `(options, TimeProvider, HttpMessageHandler)` :45 is the test seam |
| Transport | `CreateTransport` :93, `SocketsHttpHandler` :103-123, own `RedirectHandler` |
| Whole answer | `ExecuteAsync` :145, `ExecuteAsync<T>` :194; failures come back as `StatusCode == 0` + `ErrorException`; only the caller's cancellation throws |
| Streamed answer | `OpenResponseAsync(RestRequest, ct)` :241: any status, no throw, body unread, goes through the retry. **The builder has no such method**: `client.OpenResponseAsync(builder.Build(), ct)` |
| Download | `DownloadStreamAsync` :323: no retry, throws on non-2xx; not for LLM streams |
| Address | `BuildUri` :602: an absolute resource wins over `BaseUrl`; a colon in the resource works (`models/x:generateContent`, :606-608); query values are escaped :622 |
| Authentication | `AuthenticateAsync` :462: the client's `Authenticator` is applied only for the origin of `BaseUrl` |

**Timeouts.** Without a per-request timeout the client's `Timeout` (default **30 s**, `RestClientOptions.cs:34`) bounds the headers and then *each read* of the body
(`DeadlineReadStream`, `RestClient.cs:247-321`), which fits token streams. `WithTimeout` (`RestRequestBuilder.cs:132`) bounds headers and
body *together*, which cuts a long stream. A non-streamed completion sends its headers only when it is finished, so 30 s is too short; Telegram uses 100 s.

**Options** (`RestClientOptions.cs`): `BaseUrl` :22, `DefaultHeaders` :47 (**travel to other hosts on a redirect: never put a key there**), `UserAgent` :50,
`Authenticator` :59, `Retry` :62, `JsonSerializerOptions` :63, `TypeInfoResolver` :69, `Proxy` :70, `FollowRedirects` :79, `UseCookies` default true :89,
`AutoDecompress` :90, `MaxResponseBytes` 64 MiB :98 (`ExecuteAsync` only; an opened response has no cap), `PooledConnectionLifetime` 2 min :105.

**Authenticators** (`Auth/`): `ApiKeyAuthenticator(parameterName, apiKey, ApiKeyLocation)` covers `x-api-key`, `x-goog-api-key` and `api-key`; `BearerTokenAuthenticator`, `BasicAuthenticator`;
the interface is `IAuthenticator.AuthenticateAsync(HttpRequestMessage)`. A request can carry its own (`RestRequest.cs:31`).
`LoggingMiddleware` redacts sensitive query names.

**Retry** (`Retry/RetryPolicy.cs`, `RetryOptions.cs`): `MaxRetries` 3, `BaseDelay` 1 s, `MaxDelay` 30 s, exponential, jitter 0.5 to 1.5, `ShouldRetry`.

| Outcome of a POST | default | `WithSafeToRetry()` (`RestRequestBuilder.cs:142`) |
|---|---|---|
| 429 | retried | retried |
| name resolution or connection failure (never sent) | retried | retried |
| 408, any status >= 500 (500, 502, 503, 529) | **not retried** | retried |
| timeout, broken connection after sending | **not retried** | retried |
| stream that breaks after it was opened | never | never |

`Retry-After` is read as seconds or an HTTP date (:158), not `retry-after-ms`; the delay is max(backoff, Retry-After) **cut to `MaxDelay`** (:75-88), so a
longer wait asked for by a provider is shortened. A call can last `MaxRetries + 1` timeouts.

**Bodies:** `WithJsonBody<T>` :72 (serializer of the client), `WithStringBody` :122, `RestRequest.BodyBytes` :22; `WithMultipartBody` :105 buffers everything.
`AddRestClient` (`HttpRegistration.cs`) registers one `IRestClient`; several providers need clients of their own, as Telegram does.

## 4. Streams and protocols

- **SSE** (`Net/Sse`): `SseReader.ReadAsync(Stream[, maxLineBytes], ct)` `SseReader.cs:27/:39`; a line is capped at 1 MiB (:16) and an event's data at 8 times that (:19);
  over it `InvalidDataException`; an unfinished last event is dropped (:67). `ServerSentEvent(Event, Data, Id, Retry)`; `[DONE]` is ordinary data.
  `RestStreamResponse.ReadServerSentEventsAsync` (`RestStreamResponseSseExtensions.cs:69/:87`) **throws `HttpRequestException` on a non-2xx status without reading the
  body** (:97-107), so a client reads the provider's error JSON itself first, bounded, and only then starts the reader.
- **NDJSON** (Ollama native): not in the repository; needs a bounded line reader with the limits of `SseReader`.
- **JSON-RPC and MCP:** `JsonRpcConnection.cs:52` works on `JsonNode` (64 MiB a message :55). `McpServer` is a server only. `McpTool(Name, Description, JsonObject InputSchema, Handler)`
  `McpTypes.cs:167`, `McpToolResult` :76 (`Content`, `IsError`, `StructuredContent`), `McpContent` :23 (text, or image bytes with media type), tool names up to 64 characters.
  The schema is a raw `JsonObject`. **Inference:** an LLM tool with the same `JsonObject InputSchema` lets one definition serve both, with a small adapter; the handler's
  `McpToolContext` (:120) has an internal constructor.
- **Typed client to imitate:** `Telegram/TelegramBotClient.cs` with `TelegramBotOptions.cs:17-49`, an internal `TelegramJsonContext` (`SnakeCaseLower`, `WhenWritingNull`), body serialized with the
  context and sent by `WithStringBody(body, ContentType.Json)`, `TelegramRegistration.AddTelegramBot`. What not to copy: no `ConfigureAwait`, no handler seam for tests, and errors as `TelegramException`.
- **JSON:** `Serialization/JsonResolution.cs:9` (`Create(template, resolver, enumsAsStrings)`) is the only place that may hold IL2026/IL3050 suppressions. Every DTO type needs a source-generated context;
  user types (structured output, tool arguments) need an `IJsonTypeInfoResolver` option as `RestClientOptions.TypeInfoResolver` and `JobsOptions.TypeInfoResolver` have. Unknown fields: use `JsonNode`/`JsonElement` or `[JsonExtensionData]` with
  a type listed in the context. **Inference:** `JsonSchemaExporter` of the BCL can derive a schema from a `JsonTypeInfo` without reflection; nobody uses it here, so prove it under NativeAOT.

## 5. Modules that consume or run the work

- **Translation** (`src/Darkraise/Translation`): `ITranslator` (`LanguageCodeMapper`, `TranslateAsync(TranslationInput, ct)`), `TranslationInput(sourceLang, targetLang, sourceText)`, `TranslationResult` (`TargetText`, `Error`, `IsSuccessful`),
  `Languages` with 8 languages. **No implementation and no consumer in this repository.** No batch, context, glossary or protected-token field. Consumers outside it: Unknown (other projects use the framework by source).
- **RateLimitation:** `RateLimiter.cs:10` counts a quota and throws; it does not wait, so it is no pacer for requests or tokens a minute.
- **Jobs:** `IJob<TArgs>`, `AddJobs(o => { o.TypeInfoResolver })`, claims renewed at a quarter of `AbandonedJobTimeout`; a body that never returns keeps its worker, so long inference must honour the token. Fits long batches; neither module needs a reference to it.
- **Layering precedents:** `FontLayeringTests`, `MetadataLayeringTests`, `ServingLayeringTests` pin what a module may name, through `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs`. A shared chat interface needs a direction: **Inference:** the neutral chat types
  in a namespace that names neither providers nor `Net`, with `Llm` and `Inference` above it.

## 6. The two real uses

**Space Rangers** (`src/Darkraise/Games/SpaceRanger`)

| Text | Read | Write back |
|---|---|---|
| Quests (`.qmm`, `.qm`) | `QmmReader.ReadTexts(span)` (`Res/Formats/Qmm/QmmReader.cs:27`) gives `QmmTextSpan(Address, Offset, Length, Text)`; address = `(QmmTextKind, Owner, Index)` | `QmmTextPatcher.Apply(data, replacements)` (:16), UTF-16; `SameOutsideTexts` (:44) proves that nothing else changed |
| `CacheData`/`Lang` DAT trees | `DatFileLoader.FromDatFile` (:33), `FromText` (:58), `DatFileExtensions.Flatten` (:15); `DatItem.Name/Value/Path/Type` | set `Value`, `SaveToDatFile` (:28), `ToDatBytes` (:34) |
| Scripts | `ScriptTextExtractor`, `ScriptTextTableReader.ReadTextFile` (:23) and `ReadDat` (:60), `ScriptTextEntry(Id, Text)`; ids must never be renumbered | `ScriptTextTableWriter.Write` (:13), `ScriptTextInliner` |
| Plain files | `EncodingHelpers.DetectEncoding` (:10): UTF-8 or UTF-16 by BOM, else windows-1251 | same encoding |

What a translation must keep: `<clr>`, `<clrEnd>` and `<>`, `[pN]`, `[dN]`, `[dN:formula]`, `{formula}`, `<Ranger>`, `<Player>`, `<FromPlanet>`, `<ToStar>`, `<Money>`, `<Date>`, `<Day>`, `<CurDate>` ... (`Quests/Player/QuestSubstitution.cs:33-55`).
The player keys stand in the text as `<Key>` (:145-146). Nothing here extracts or checks such tokens as a set.

**EPUB** (`src/Darkraise/Documents/Epub`)

- Read: `EpubPackage.Open` (:127), `ReadingOrder` (:95), `Languages` (:78), `ReadText(path)` (:277), under `EpubPackageOptions` (10,000 entries, 64 MiB each, 512 MiB in all, ratio 200). Any book: `IBook.Sections` + `ReadResource` (`Documents/IBook.cs`).
- Text with places: parse with `HtmlParser.Parse` (`Text/Html/Parsing/HtmlParser.cs:61`), walk `HtmlTextNode.Text` (settable), write with `XhtmlSerializer` (`Text/Html/Serialization/XhtmlSerializer.cs:13`). `SourcePosition` (line, column) is internal.
- **Do not use `EpubBook.ToPlainText`** (`EpubBook.cs:41`) for proofreading: it drops line breaks without a space and strips tags by regular expression (`Misc/Html.cs`), so places are lost and words join.
- Write: `EpubPackageEditor` changes **metadata only**. Changed documents go through `EpubReader.Read` → `EpubTextFile.TextContent` (settable, `EpubBook.cs:120`) → `EpubWriter.Write(EpubBook, ...)`; how much of an unusual package survives that: Unknown. `EpubValidator` can check the result.
- Neighbours: `Hyphenator` (syllables, soft hyphens to strip), `FuzzyMatcher` (UI search scoring, no edit distance).

## 7. Unicode (`src/Darkraise/Text/Unicode`, Unicode 16.0 tables written by `tools/unicode/generate.py`)

- Public: `Graphemes`, `LineBreaks`, `ScriptRuns` (span enumerators), `UnicodeScript`. No word or sentence segmentation (UAX #29 words are missing).
- Internal (`UnicodeProperties.cs`): `GetGeneralCategory` :41, `GetCombiningClass` :43, `GetScript` :80, `TryDecompose` :96 (canonical, one step), `TryCompose` :130.
- `Scripting/Runtime/TextFunctions.cs:151` `Normalize(text, compose)` is a working NFC/NFD on those tables for invariant mode, with full case mapping beside it, but it counts memory on the script engine's `Heap`: move the core of it to `Text/Unicode`, do not call it.
- NFKC and NFKD need a new generated table (the pinned input `tools/unicode/ucd/UnicodeData.txt` holds the compatibility mappings, so `generate.py` can write it without a new download). SentencePiece models carry their own `precompiled_charsmap`, which replaces NFKC for them (general knowledge, not checked here).
- `Regex` works in core and NativeAOT, but a pattern taken from a `tokenizer.json` is untrusted input: hand-written pre-tokenizers for the known patterns, or `RegexOptions.NonBacktracking` with a timeout.

## 8. Memory, files, threads

- `IO/IByteSource.cs:6` (`Length`, `ReadAt(long, Span<byte>)`, thread-safe), `ByteSource.FromMemory` :11, `FromFile` :15 (`RandomAccess`), `FromStream` :29. **No mapped source.** `MemoryMappedFile` is used once, read-write, in `Imaging/Memory/ScratchFile.cs`; it is BCL, so a read-only one is allowed in core.
- `IO/AllocationHook.cs` `Allocate<T>(long)` / `Report`: every buffer whose size comes from input goes through it; the fuzz oracle measures it.
- `IO/FileReplacement.cs`: atomic writes, for converted and quantized files.
- Threads: `Parallel.For` with `ParallelOptions` and a public `MaxDegreeOfParallelism` (0 = all) is the convention (`Ocr/TextRecognizerOptions.cs`). `CancellableParallel.For` (`Imaging/Scheduling/CancellableParallel.cs`) wraps it so that cancellation is one `OperationCanceledException`. `TileJobs`/`WorkerPool` need the imaging engine: not for this.
  **Inference:** one token of a small model runs dozens of short parallel regions, where `Parallel.For` starts cost; a persistent team of threads is worth a measurement (`Develop/Pipeline/Spatial/CoarseTeam.cs` is the one precedent of a team).
- Core has no `NativeMemory` or aligned allocation; pinned arrays (`GC.AllocateUninitializedArray(pinned: true)`) or a mapping are the options.

**OCR is the nearest precedent of a model reader and a network** (`src/Darkraise/Ocr`): `Models/ModelReader.cs` (bounded little-endian `ref struct`; `ReadCount(itemBytes)` refuses a list longer than the file), `Network/LayerReader.cs` (depth and size caps),
`Network/DotProduct.cs` (int8 and float products at three widths; float always sums 8 lanes in the same order so that every width gives the same bits), `Recognition/BeamSearch.cs`, `TextRecognizer.Open/Create`, thread-safe after loading, model files never in the package, tests that write a small model by hand (`tests/Darkraise.Core.Tests/Ocr/TinyModel.cs`).
Its commits show the full set of files: `cd418764d5` (fuzz, NativeAOT), `7973c96b90` (documents).

## 9. Guards that new code trips

**SIMD** (`tests/Darkraise.Tests/Aot/SimdGuard.cs`, `SimdGuardTests.cs`), for all of `Darkraise.dll`:

- Every method with a vector needs a check `simd <Type>.<Method>` in `tests/Darkraise.AotTests/Modules/SimdChecks.<Family>.cs`, or must be reached from one as a listed helper. The name forms are `""`, `Scalar`, `V128`, `V256` (:22); there is no `V512`.
- A type with vectors above 128 bits needs `Vector128<T>` too (:100); a method calling x86 intrinsics must call Arm ones (:105); a method above 128 bits without 128 needs a twin `...V128`, and only a name that ends in `V256` counts (:113-129). `Vector512<>` counts as above 128 (:244).
- Only `KernelAcceleration` and `SimdSupport` may read `Vector128/256.IsHardwareAccelerated` (`SimdGuardTests.cs:309`). `SimdWidth` is `Scalar, V128, V256` (`Imaging/Pixels/SimdSupport.cs:5`), `--expect` of `darkraise-aot` knows `v128` and `v256` (`CheckArguments.cs:5,69`).
- So 512-bit kernels need either: `V512` in `SimdWidth`, the forms, the twin rule, the harness and `--expect`; or allowlist entries with reasons (`SimdGuardTests.cs:157,:233`). Hosted runners with AVX-512: Unknown, so a test must skip and not pass silently.
- Helpers to reuse: `Imaging/Pixels/SimdOps.cs` (`MultiplyAddAdjacent` :57-59, `Shuffle` :102-104, with Arm and portable forms).
- Checks compare widths **bit for bit**. Kernels that sum 16 lanes or use FMA in one width only give other bits: fix the lane order for all widths, or compare within a stated tolerance and say so.
- A NativeAOT build for x64 has only the 128-bit paths unless the application sets `IlcInstructionSet` (`x86-64-v3` for 256 bits); the README must say so.

**NativeAOT**

- `ModuleGuard`/`ModuleGuardTests`: each folder with CS1591 = error needs a check in `tests/Darkraise.AotTests` whose `Module` is that folder. Register in `CheckRegistry.cs`; raise **441** at `portable-tests.yml:565,586`, `ci.yml:1082,1098`, in `tests/Darkraise.AotTests/README.md` and as `CheckRegistryTests.cs` asks. A check opens no socket and reads no repository file.
- `CoreAotGuardTests.cs:37,53`: no `RequiresUnreferencedCode`/`RequiresDynamicCode` in core, no IL2/IL3 suppression outside `JsonResolution`. `AotProjectGuard`: no project may silence those codes.
- `Darkraise.Core.Tests` publishes with NativeAOT, so reflection JSON is off there under the JIT as well.

**Placement and naming of tests**

- Module tests: `tests/Darkraise.Core.Tests/Llm` and `/Inference`, namespaces `Darkraise.Tests.Llm`, `.Inference`, on `Darkraise.Testing`; the word `Xunit` may not occur in that project (`SliceGuardTests`). Fuzz target and architecture tests: `tests/Darkraise.Tests/<Module>`, on xUnit. Acceptance files: name with `acceptance`, class name with `Acceptance`.
- One `TimeProvider` subclass, `ManualClock` (`ManualClockGuardTests`). Wall-clock tests carry `Category=Timing`, LFS corpora `Category=Corpus`.
- New folders fall into the part `others` of the native core tests (`Remote/CoreTestsPartsTests.cs`), which stays under 15 minutes. Test floors in `portable-tests.yml` rise with the new tests.
- `test_no_pipelines_in_tests.py`: a test does not start a build, publish or pipeline.
- Ported code: an `// Origin:` header and the licence in `THIRD-PARTY-NOTICES.md` (`Imaging/Architecture/PortedFileHeaderTests.cs`; it scans every such header and pins the version for the sources it names). llama.cpp, KenLM (LGPL) or SentencePiece code brings its licence: LGPL code cannot be ported into this package without the owner's ruling (**Inference**; check KenLM's licence).
- Guards for environment variables, static state and resources exist only for `Data` (`Data/Guards/GuardRules.cs`) and `Remote` (RG1 to RG6 are the shared scanner's). No general one was found. API keys: no code in core reads a key from an environment variable today for a client; take it from options.
- Culture: a CI job runs under `fa_IR`; use the invariant culture for every number.

**Untrusted input** (gate 7, `docs/dforge/gates.md`): each declared size is checked against a cap the caller can set before the allocation; a cancellation check in each loop; failures only as `FileFormatException` types; a registered fuzz target. This covers GGUF, safetensors (header JSON), `tokenizer.json`, SentencePiece protobuf, ARPA and KenLM binaries, and `config.json`. The LLM stream parsers read network data: `net-sse` covers the framing only.

## 10. A fuzz target (`tests/assets/verification/fuzz/README.md` :51-73)

1. `tests/Darkraise.Imaging.Testing/Fuzzing/<X>Target.cs`: `FuzzTarget(Id, InstrumentPrefixes, SourcePaths, FuzzBudgets(MaxRequest, IdentifyBudget, BufferBudget, HeapCeiling), Dictionary, SelfTest, Run, Expected)`; model `OcrReadTarget.cs`; add to `FuzzTargets.All`.
2. `tests/assets/verification/fuzz/<id>/`: `corpus/.gitkeep`, `repros/.gitkeep`, `seeds/`, `<id>.dict`, empty `campaigns.jsonl`; asset `fuzz.<id>` in `register.json`; a section in the README.
3. The id lists in `tests/Darkraise.Acceptance.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs` (~:97, ~:355) and `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs` (~:100).
4. A test for the seeds and for a peak input, as `tests/Darkraise.Tests/Ocr/OcrReadTargetTests.cs`; shared builders are linked in `Darkraise.Imaging.Testing.csproj`.
5. Each target costs an hour of every nightly sweep (gate 4). **Inference:** candidates `inference-gguf`, `inference-safetensors`, `inference-tokenizer`, `inference-ngram`, `llm-stream`; group formats behind a selector byte to save sweep time.

## 11. Native imports (for `src/Darkraise.Inference.Vulkan`)

- Two styles exist, both Windows only: `[LibraryImport]` partial methods in one place for each library (`src/Darkraise.Win32UI/Core/NativeMethods.*.cs`), and **function pointers from a library loaded by path**: `src/Darkraise.Win32UI/Automation/Ocr/TesseractLibrary.cs` (`delegate* unmanaged[Cdecl]` fields, constructor takes `Func<string, nint> find` so that tests pass a fake, `NativeLibrary.Load` :85, `TryGetExport` :99, a clear error for a missing function or wrong architecture, `[UnmanagedCallersOnly]` callback :192).
- The second fits Vulkan: load `vulkan-1.dll` / `libvulkan.so.1` / `libvulkan.1.dylib`, get `vkGetInstanceProcAddr`, then load all others by instance and device. A missing loader or device must be an ordinary answer, not an exception at start.
- `InteropDeclarationTests` (one declaring type for each entry point) and `Win32UINativeReferenceTests` scan Win32UI only.
- Shaders: no precedent. SPIR-V cannot be compiled on this host or by the .NET build; choices are committed `.spv` files made by a pinned tool (as `tools/unicode` and `tools/pdf` commit generated data, with a check that they match their sources), or a SPIR-V writer in C#. Resources use `LogicalName="Darkraise.<Module>.%(Filename)%(Extension)"` (`Darkraise.csproj:53-59`); binary files get a `-text` line in `.gitattributes`.
- Hosted runners (`ubuntu-24.04`, `windows`) have no GPU. A software Vulkan driver (Mesa lavapipe, package `mesa-vulkan-drivers`) in CI: Unknown until tried. Otherwise GPU tests skip in CI and run only on this host.

## 12. Adding the project

1. `src/Darkraise.Inference.Vulkan/Darkraise.Inference.Vulkan.csproj`, modelled on `src/Darkraise.Dlender/Darkraise.Dlender.csproj` as a library: `net10.0`, warnings as errors, `latest-recommended`, `IsAotCompatible`, `AllowUnsafeBlocks`, documentation file, `ProjectReference` to core; no package.
2. `Darkraise Framework.slnx`, folder `/src/`; the test project too.
3. `tools/gates/src-projects.txt`: the line `src/Darkraise.Inference.Vulkan/Darkraise.Inference.Vulkan.csproj` between `Darkraise.Imaging.Editor` and `Darkraise.Jobs.EFCore` (compared with `LC_ALL=C sort`, gate 2; also `tools/tests/test_gates_manifest.py:273`). The owner's approval is recorded in the epic's register.
4. `InternalsVisibleTo` in `Darkraise.csproj:39-48` for the project, if it uses internals of the engine, and for a new test host. A tensor backend interface that is public avoids it but freezes the shape.
5. Tests: `Darkraise.Core.Tests` is portable and published natively; a separate `tests/Darkraise.Inference.Vulkan.Tests` keeps drivers out of it. CI's portable jobs build only what the test projects reference, so a project nobody references is first built by `publish.yml` or the Windows solution build.
6. Packing, if it ships: `IsPackable`, `Title`, `Description`, `README.md`, and the `$projects` list in `.github/workflows/publish.yml:123-129`. `EnablePackageValidation` runs against a baseline on patch tags.
7. The path filters in `docs/dforge/gates.md` that name `src` folders get the new one.
8. **`-p:WithoutNet=true`** (`Darkraise.csproj:30-36`, used by `tools/net-check.sh`) removes `Net`, `Telegram` and `Crawling` from core. `Llm` uses `Darkraise.Net`, so that build breaks unless `Llm/**` is removed there too, and `Llm` joins `FOLDERS` in `tools/module-check.sh` and `tests/Darkraise.Net.Dev/Darkraise.Net.Dev.csproj`. That makes `tools/net-check.sh Llm` the quick check of the module. **Consequence:** the neutral chat interface and `Inference` may not name `Darkraise.Net` or `Darkraise.Llm`, or they must be removed there as well.

## 13. Test support for HTTP (`tests/Darkraise.Core.Tests/Net`)

- `Http/ScriptedHandler.cs`: `Respond(status, content)`, `Fail(HttpRequestError)`, `Stall()`, and `ScriptedHandler.Client(handler, configure)`, a client without a socket. It fits error, retry and stream decoding tests.
- `HttpSite.cs`: a real server on 127.0.0.1 that keeps the rules; `call.AnswerAsync(200, text, headers)`, `site.Requests` with body and headers, answers in pieces through `call.Response`.
- `LoopbackServer.cs`: raw bytes, broken connections, TLS with `CreateTrustingClient`, `ClosedPort` = 1, `Response(...)`.
- `ManualClock.cs`, `LateFailure.cs`, `InlinePostContext.cs`, `RepositoryFiles.cs` (paths of the repository; `CallerFilePath` does not work in CI).
- No test calls a real provider. Recorded answers are the way; keys never enter the repository. The conformance corpora (`tests/assets/verification/conformance/<name>`, `cases/**` and `references/**` in LFS, written by `tools/conformance/<name>_generate.py`, entry in `register.json`) are the place for reference outputs of llama.cpp or `transformers`: Python makes the references, the framework never runs it. All assets are 775 MB today.
- Benchmarks: `tests/Darkraise.Benchmarks/rows.json` + `tools/benchmarks/run.py`, managed against a native reference (candidate: llama.cpp, KenLM), one pinned CPU, only from a `bench=true` dispatch.

## 14. Documents that change

| File | What |
|---|---|
| `CHANGELOG.md` `[Unreleased]` / `### Added` | one bullet for each module: what it does, README path, fuzz targets |
| `src/Darkraise/Llm/README.md`, `src/Darkraise/Inference/README.md`, the Vulkan project's `README.md` | samples between `// README:<name>` and `// README:end` in a test, compared by a `*DocumentationTests` (models: `tests/Darkraise.Core.Tests/Audio/AudioDocumentationTests.cs`) |
| `src/Darkraise/README.md`, `README.md` | table row |
| `src/Darkraise/{Llm,Inference}/CLAUDE.md` | guide, at most 20,000 bytes, tracked, **and** a line in the list of the root `CLAUDE.md` (`tools/tests/test_guides.py`; the root holds 16,861 of 25,000 bytes) |
| `src/Darkraise/CLAUDE.md` | module and namespace lines; it has 16,747 of 20,000 bytes |
| root `CLAUDE.md` Project Architecture, `docs/guides/projects.md` | the new project and its tests |
| `docs/guides/samples.md`, `docs/guides/commands.md` | registration sample; new scripts |
| `THIRD-PARTY-NOTICES.md` | sources of ported code and tables |
| `Darkraise.csproj` `Description`, `PackageTags` :11-12 | mention both modules |

## 15. Gates and CI

- Gates that apply: 1, **2 (new project)**, 4 (fuzz floor, sweep), 5, **7 (untrusted input)**, **8 (documents)**, 10 (NativeAOT matrix), 12, 13 (scene budgets for any change under `src/Darkraise` outside `Data`), 14, 15, 16. Not: 11, 17 to 20.
- Integration check of a plan: `tools/test.sh --project core --exclude-trait Category=Corpus`, with a `**CI:**` line that names `ci.yml`.
- One push for each epic, at its end, on the `feat/**` branch with `ALLOW_PUSH=1`; nobody waits more than 30 minutes; no branch name starts with `feat/remote`. Push jobs are held to 15 minutes.
- Merging to `master` and tags are the owner's.

## 16. Commands

```bash
export DOTNET_ROOT=/root/.dotnet10 PATH=/root/.dotnet10:$PATH
cd /root/darkraise-framework-ai
CAP="systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% --"

# focused build of core
$CAP timeout 900 dotnet build src/Darkraise/Darkraise.csproj -c Release -m:2 -nodeReuse:false -p:UseSharedCompilation=false -v q -nologo
$CAP timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj                      # each diagnostic once

# focused tests (Darkraise.Testing host)
$CAP timeout 1200 dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2 -nodeReuse:false -p:UseSharedCompilation=false -v q -nologo
$CAP timeout 300 dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll --filter <TEXT> --not-trait Category=Timing
tools/test.sh --project core <TEXT>                                               # sets the cap itself; three programs

# guards (xUnit host), after building tests/Darkraise.Tests/Darkraise.Tests.csproj the same way
$CAP timeout 600 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter-namespace "Darkraise.Tests.Aot*" --filter-namespace "Darkraise.Tests.Portability*"

# the Net module without the whole library; analysis warnings; tool tests
tools/net-check.sh [TEXT]
tools/warnings.sh core src/Darkraise/Llm
timeout 600 python3 tools/tool-tests.py test_guides.py test_gates_manifest.py

# NativeAOT checks of one module
$CAP bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'   # export AOT_OUT first
"$AOT_OUT/darkraise-aot" --expect v128 --module Llm

dotnet build-server shutdown                                                      # at the end
```

**Run here on 2026-12-31**, all under the cap, on the unchanged branch: the build of core (87 s, first build, 0 errors), the build of `Darkraise.Core.Tests` (82 s) and `--filter SseReader` (11 tests passed, 0.5 s);
the build of `Darkraise.Tests` (89 s) and the two guard namespaces (538 tests passed, 82 s); the two tool tests (27 passed). Not run: `tools/net-check.sh`, `tools/warnings.sh`, the NativeAOT publish, `tools/test.sh`, a fuzz replay.

## 17. Open decisions

1. Vulkan in CI: a software driver, or skip and prove on this host only; and by whom a red GPU test is then noticed.
2. Where SPIR-V comes from: committed binaries from a pinned tool (none is installed), or written by C#.
3. AVX-512: extend `SimdWidth`, `SimdGuard`, the harness and `--expect` for everybody, or allowlist an own probe of `Inference`. There is no VNNI for Zen 4 in managed .NET 10 either way.
4. Errors of the LLM client: result types (the rule) or exceptions (`TelegramException`, `RestResponse.ErrorException`); streams need one answer for a failure in the middle.
5. Retry of 5xx, 529 and timeouts for a POST: marking them safe can bill a request twice.
6. Where the neutral chat types live, so that `Inference` needs neither `Net` nor `Llm` and `WithoutNet` still builds.
7. Whether `Darkraise.Inference.Vulkan` is packed and released, and whether its public surface starts `[Experimental]` as `DRDATA001` did.
8. `ITranslator` as it is (no batch, context, glossary or protected tokens), or extended; its consumers outside this repository are Unknown.
9. Licence and size of model files for tests: hand-written tiny models first (as `TinyModel`), LFS only for reference outputs.
10. How many fuzz targets, at an hour of each nightly sweep.
