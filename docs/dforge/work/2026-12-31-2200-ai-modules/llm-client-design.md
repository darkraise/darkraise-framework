# Design: `Darkraise.Llm`, a native client for LLM providers

Written 2026-12-31 against branch `feat/llm-client`, HEAD `8cda72957d`. Status: ready for review.

**Sources.** Wire facts come from `research/providers-anthropic-gemini.md` (below **[AG §n]**, fixtures `A01`-`A31`, `G01`-`G24`) and `research/providers-openai-ollama.md` (**[OO §n]**, fixtures `F-...`), repository facts from `research/repository.md` (**[R §n]**). These files hold the URLs and the read date, 2026-12-31. A fact marked **[X]** was read for this design itself on 2026-12-31: https://developers.openai.com/api/docs/guides/prompt-caching.md, https://platform.claude.com/docs/en/build-with-claude/prompt-caching, https://platform.claude.com/docs/en/agents-and-tools/tool-use/strict-tool-use and `/fine-grained-tool-streaming`, and in https://github.com/ollama/ollama (branch `main`) `api/types.go`, `server/routes.go`, `llm/llama_server.go`. No live provider call was made. **Inference** marks a conclusion that no source states; **Unknown** marks a gap.

**Checked for this design on this host, 2026-12-31:**

- The public API of section 4 was compiled against the branch's `Darkraise.dll` with warnings as errors, `latest-recommended`, `IsAotCompatible` and CS1591: no diagnostics. The calls of sections 2 and 4.6 compile against it too.
- A namespace `Darkraise.Chat` breaks the Telegram module: CS0118, "'Chat' is a namespace but is used like a type". No namespace may have that name.
- `JsonSchemaExporter` with a source-generated context works with reflection JSON off (under the JIT). Its raw output is not accepted by strict providers; a trial of the conversion of section 6.5 gave the closed form for objects, lists, nullable values and web defaults, and refused recursion, dictionaries and polymorphic types. Its rows for `JsonElement` members and for enums without a converter were added after the trial.
- The exporter also writes computed properties without a setter, which a model cannot fill, and sees `[Description]` on a record's parameter only through `JsonPropertyInfo.AssociatedParameter`. Section 6.5 handles both.
- **Deserialization is no check.** `{"Wrong":"x"}` read as the record of section 2 gives `Right = null` and the first enum value, without an exception. A check against the exported schema of about 25 lines found every such answer in a trial (6.6).
- **Hostile JSON throws more than `JsonException`.** A `JsonObject` with a member twice throws `ArgumentException` when it is first read; a lone surrogate (`"\ud83d"`), a wrong kind and `1.5` read as an integer throw `InvalidOperationException` or `FormatException`. Section 6.2 closes this.
- `JsonValue.Create(ReadOnlyMemory<byte>, typeInfo)` writes base64 without a string in between. The default encoder writes Cyrillic as `\uXXXX`, `UnsafeRelaxedJsonEscaping` does not.
- **Not checked:** a NativeAOT publish. This host has neither `clang` nor `gcc`. The NativeAOT job in CI has to prove it.

## 1. Goals and non-goals

**Goals**

1. A first answer in three lines, with nothing but a key and a model name.
2. One interface, `IChatClient`, for Anthropic, OpenAI (Responses, and Chat Completions for OpenAI and compatible servers), Gemini, Ollama **and** the local engine of `Darkraise.Inference`.
3. Nothing a provider needs is lost: its own content goes back unchanged, every option can be reached, the raw response can be read.
4. Failures are results. Nothing is dropped without being named.
5. Both uses of the owner work with a few lines each: translating game text with protected tokens, and proofreading into a typed list.

**Non-goals now** (each can be added without changing the API)

| Left out | Why |
|---|---|
| Batch APIs | Three different protocols (Anthropic JSON and JSONL, OpenAI file upload and polling, Gemini generateContent and long-running operations). Not cheap, and the owner's wish is a small local model. `Write` and `Read` of a codec (6.2) are the parts a batch needs. |
| Files APIs, hosted tools (web search, code execution), server-side conversation state, background mode, WebSocket, compaction, explicit Gemini caches | No use of the owner needs them. Their blocks survive as raw content and `ExtraBody` reaches their options. |
| System messages in the middle of a conversation | Only some models take them; `ChatOptions.System` covers the uses. |
| `ollama pull` from code | The `ollama` program does it. |
| Audio and video output, image generation | Not asked for. |
| Counting tokens with Gemini | Interactions has no counting call; the one of generateContent needs a second writer for the whole conversation in another format, and would leave out the reasoning steps. `Usage` gives the true number after a call. |
| A table of model abilities or prices | It would be wrong with every new model (decision D7). |
| Waiting ahead of rate limits | The provider's own answer is obeyed (6.3). A caller bounds parallelism with `Parallel.ForEachAsync`. |
| Saving conversations to a file | No consumer yet. |

## 2. First use

```csharp
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;

using var chat = new AnthropicClient(apiKey, "claude-sonnet-5-6");
ChatResponse answer = await chat.CompleteAsync("Translate to English: Привет, рейнджер!");
Console.WriteLine(answer.IsSuccessful ? answer.Text : answer.Error.Message);
```

The other clients differ in the first line alone:

```csharp
using var chat = new OpenAiClient(apiKey, model);
using var chat = new GeminiClient(apiKey, model);
using var chat = new OllamaClient("qwen3");
using var chat = new OpenAiCompatibleClient(CompatibleServer.DeepSeek, apiKey, "deepseek-flash");
```

Streaming, and proofreading into a type. Nothing throws when a provider fails, so every sample looks at the error: an unread one would look like an empty story, or like a paragraph without mistakes.

```csharp
await foreach (ChatUpdate update in chat.StreamAsync("Tell a story."))
{
    Console.Write(update.Text);
    if (update.Response is { IsSuccessful: false } failed)
        Console.WriteLine(failed.Error.Message);
}

ChatResponse<List<Finding>> found = await chat.CompleteAsync(
    $"List the language errors in this paragraph:\n{paragraph}", ProofJson.Default.ListFinding);
if (!found.IsSuccessful)
    Console.WriteLine(found.Error.Message);
else
    foreach (Finding finding in found.Value)
        Console.WriteLine($"{finding.Wrong} -> {finding.Right}");

record Finding([Description("The wrong words, exactly as in the text")] string Wrong, string Right, FindingKind Kind);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<Finding>))]
partial class ProofJson : JsonSerializerContext;
```

A tool, and a conversation that runs it:

```csharp
var findTerm = ChatTool.Create("find_term", "Finds the English name of a game term.", GameJson.Default.TermQuery,
    (query, ct) => glossary.FindAsync(query.Term, ct));
var session = new ChatSession(chat, new ChatSessionOptions { Chat = new ChatOptions { Tools = [findTerm] } });
ChatResponse reply = await session.SendAsync("What is a рейнджер called in English?");
```

Space Rangers text:

```csharp
using var local = new OllamaClient("qwen3");
var translator = new ChatTranslator(local, new ChatTranslatorOptions
{
    Instructions = "Quest text of a space game. Keep it short and lively.",
    Glossary = [new("космический рейнджер", "space ranger") { Stem = "рейнджер" }],
    ProtectedText = GameTokens(),   // [GeneratedRegex(@"<[^<>]*>|\[[pd]\d+(:[^\]]*)?\]|\{[^{}]*\}")]
    Chat = new ChatOptions { Reasoning = ReasoningEffort.None },   // local thinking models think unless told not to
});
TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
```

The pattern covers the tokens listed in [R §6]. It is a sample, not part of the module. Most current Anthropic models refuse `ReasoningEffort.None` [AG §2.2]; there the option is left out or set to `Low`.

## 3. Places

### 3.1 Namespaces and folders

| Folder of `src/Darkraise` | Namespace | Holds | May name |
|---|---|---|---|
| `Llm` | `Darkraise.Llm` | The neutral interface, messages, results, tools, sessions, typed output | BCL only |
| `Llm/Schemas` | `Darkraise.Llm.Schemas` (internal types) | C# type to JSON Schema | BCL, `Darkraise.Llm` |
| `Llm/Http` | `Darkraise.Llm.Http` | Shared options; internal transport, retry, errors, line reader | `Darkraise.Net`, `Darkraise.Logging`, `Darkraise.DependencyInjection`, `Darkraise.Llm` |
| `Llm/Anthropic`, `Llm/OpenAi`, `Llm/OpenAiCompatible`, `Llm/Gemini`, `Llm/Ollama` | the same names | One client, its options, its registration, its internal codec | what `Llm/Http` may name, and `Llm/Http`; **not each other** |
| `Translation` (exists) | `Darkraise.Translation` | `ChatTranslator` and its parts | `Darkraise.Llm`, `Darkraise.DependencyInjection` |

`Darkraise.Inference` references `Darkraise.Llm` alone. Nothing in `Llm` names `Inference` or `Translation`. A test pins all of this (section 9).

The build with `-p:WithoutNet=true` removes the six folders that need `Net` and keeps the neutral part, so `Inference` and `Translation` still build there.

### 3.2 Files

```
src/Darkraise/Llm/
  .editorconfig              CA2007 = error, CS1591 = error
  README.md  CLAUDE.md
  IChatClient.cs  ChatRequest.cs  ChatOptions.cs  ReasoningEffort.cs  PromptCache.cs  ChatToolChoice.cs  ChatOutputFormat.cs
  ChatRole.cs  ChatMessage.cs  ChatPart.cs (the part records)  ProviderContent.cs
  ChatUpdate.cs  ChatResponse.cs  ChatFinishReason.cs  TokenUsage.cs  LlmError.cs  LlmErrorKind.cs  LlmResult.cs
  IEmbeddingClient.cs  EmbeddingOptions.cs  EmbeddingBatch.cs  ITokenCounter.cs  IModelCatalog.cs  ModelInfo.cs
  ChatRequests.cs            internal: checks a request; used by every implementation, the local engine too
  ChatUpdates.cs             internal: makes the whole answer from a stream
  JsonText.cs                internal: parses untrusted JSON and reads its members; JsonException is all it throws
  ChatClientExtensions.cs  ChatTool.cs  ToolOutput.cs  ChatSession.cs  ChatSessionOptions.cs
  Schemas/JsonSchemas.cs     internal: a type's schema, and the check of an answer against it
  Http/   LlmClientOptions.cs  LlmRetryOptions.cs  and internal:
          LlmTransport.cs  ChatPipeline.cs  IChatCodec.cs  IStreamAssembler.cs  ErrorReader.cs  JsonLineReader.cs
          CappedStream.cs  JsonBody.cs  SchemaPrompt.cs  OpenAiEndpoints.cs  ClientRegistration.cs  LlmJsonContext.cs
  Anthropic/         AnthropicClient.cs  AnthropicOptions.cs  AnthropicRegistration.cs  AnthropicCodec.cs  AnthropicAssembler.cs
  OpenAi/            OpenAiClient.cs  OpenAiOptions.cs  OpenAiRegistration.cs  ResponsesCodec.cs  ResponsesAssembler.cs
  OpenAiCompatible/  OpenAiCompatibleClient.cs  OpenAiCompatibleOptions.cs  OpenAiCompatibleRegistration.cs
                     CompatibleServer.cs  StructuredOutputSupport.cs  ChatCompletionsCodec.cs  ChatCompletionsAssembler.cs
  Gemini/            GeminiClient.cs  GeminiOptions.cs  GeminiRegistration.cs  InteractionsCodec.cs  InteractionsAssembler.cs
  Ollama/            OllamaClient.cs  OllamaOptions.cs  OllamaRegistration.cs  OllamaCodec.cs  OllamaAssembler.cs
src/Darkraise/Translation/
  ChatTranslator.cs  ChatTranslatorOptions.cs  GlossaryTerm.cs  IsoLanguageCodeMapper.cs  TranslationRegistration.cs
src/Darkraise/Net/Http/Retry/RetryAfterHeader.cs   internal, moved out of RetryPolicy, which keeps its behaviour
```

## 4. Public API

Bodies are left out. `CancellationToken` comes last everywhere.

### 4.1 `Darkraise.Llm`: the interface and its data

```csharp
/// <summary>A language model that answers a conversation: a hosted provider, a server on this machine or the local engine.</summary>
/// <remarks>
/// Every failure is in the answer's <see cref="ChatResponse.Error"/>. Only the caller's own cancellation, a disposed client and a
/// request that is wrong in itself (<see cref="ArgumentException"/>) are thrown. A client can be used by several threads.
/// </remarks>
public interface IChatClient : IDisposable
{
    /// <summary>The short name of the provider, such as <c>anthropic</c>, for logs.</summary>
    string Provider { get; }

    /// <summary>The model of a request that names none.</summary>
    string Model { get; }

    /// <summary>Gets the whole answer.</summary>
    Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the answer piece by piece. The last update, and only that one, has a <see cref="ChatUpdate.Response"/>; it is there
    /// after a failure too, unless the caller cancelled. Leaving the loop early ends the request.
    /// </summary>
    IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default);
}

/// <summary>What is sent to a model: the conversation so far and how to answer it.</summary>
public sealed class ChatRequest
{
    /// <summary>The conversation, oldest message first; the last one is the user's or holds tool results.</summary>
    public required IReadOnlyList<ChatMessage> Messages { get; init; }

    /// <summary>How to answer; null for the defaults of the client and the model.</summary>
    public ChatOptions? Options { get; init; }
}

/// <summary>How a model is to answer. What is null is not sent, so the provider's default holds.</summary>
public sealed record ChatOptions
{
    /// <summary>The model, in place of the client's.</summary>
    public string? Model { get; init; }

    /// <summary>The instructions that stand before the conversation.</summary>
    public string? System { get; init; }

    /// <summary>The most tokens to generate, reasoning included.</summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary>The randomness of the choice of tokens. Many hosted models refuse or ignore it.</summary>
    public double? Temperature { get; init; }

    /// <summary>Keeps the likeliest tokens that together reach this probability.</summary>
    public double? TopP { get; init; }

    /// <summary>Keeps this many of the likeliest tokens.</summary>
    public int? TopK { get; init; }

    /// <summary>Drops tokens whose probability is below this share of the likeliest one's.</summary>
    public double? MinP { get; init; }

    /// <summary>Makes tokens that were already used less likely; 1 changes nothing.</summary>
    public double? RepetitionPenalty { get; init; }

    /// <summary>Makes sampling repeatable where the provider can.</summary>
    public long? Seed { get; init; }

    /// <summary>Texts that end the answer.</summary>
    public IReadOnlyList<string> StopSequences { get; init; } = [];

    /// <summary>How much the model thinks before it answers.</summary>
    public ReasoningEffort? Reasoning { get; init; }

    /// <summary>Asks for a readable summary of the reasoning where the provider gives one only on request.</summary>
    public bool ShowReasoning { get; init; }

    /// <summary>The tools the model may call. <see cref="ChatSession"/> runs them; a client only reports the calls.</summary>
    public IReadOnlyList<ChatTool> Tools { get; init; } = [];

    /// <summary>Whether the model has to call a tool; null leaves it to the model.</summary>
    public ChatToolChoice? ToolChoice { get; init; }

    /// <summary>Whether one answer may hold several tool calls.</summary>
    public bool? ParallelToolCalls { get; init; }

    /// <summary>The JSON the answer has to be. <c>CompleteAsync&lt;T&gt;</c> sets it from a type.</summary>
    public ChatOutputFormat? OutputFormat { get; init; }

    /// <summary>Keeps the unchanged start of the prompt at the provider, which makes repeated calls cheaper.</summary>
    public PromptCache PromptCache { get; init; }

    /// <summary>
    /// Members merged into the JSON body as the last step: objects are merged, anything else replaces, and null removes a member.
    /// The way to every option that has no property here. Its names are those of the provider that receives the request.
    /// </summary>
    public JsonObject? ExtraBody { get; init; }
}

/// <summary>How much a model thinks before it answers. A provider without a level gets the next lower one it has, with a warning.</summary>
public enum ReasoningEffort
{
    /// <summary>Not at all. Some models cannot, and answer with an error.</summary>
    None,

    /// <summary>As little as possible.</summary>
    Minimal,

    /// <summary>A little.</summary>
    Low,

    /// <summary>A moderate amount.</summary>
    Medium,

    /// <summary>A lot.</summary>
    High,

    /// <summary>More than <see cref="High"/>.</summary>
    ExtraHigh,

    /// <summary>As much as the model can.</summary>
    Maximum,
}

/// <summary>How long a provider keeps the start of a prompt.</summary>
public enum PromptCache
{
    /// <summary>What the provider does by itself. Anthropic keeps nothing then; the others cache on their own.</summary>
    ProviderDefault,

    /// <summary>The provider's short time, minutes.</summary>
    Brief,

    /// <summary>The provider's long time, an hour or more. Writing to the cache can cost more then.</summary>
    Extended,
}

/// <summary>Whether a model has to call a tool.</summary>
public sealed record ChatToolChoice
{
    private ChatToolChoice(string mode, string? toolName) => (Mode, ToolName) = (mode, toolName);

    internal string Mode { get; }

    /// <summary>The tool that has to be called; null when none is named.</summary>
    public string? ToolName { get; }

    /// <summary>The model decides.</summary>
    public static ChatToolChoice Auto { get; } = new("auto", null);

    /// <summary>The model calls none.</summary>
    public static ChatToolChoice None { get; } = new("none", null);

    /// <summary>The model calls at least one. Several current models refuse this.</summary>
    public static ChatToolChoice Required { get; } = new("required", null);

    /// <summary>The model calls the named tool. Several current models refuse this.</summary>
    public static ChatToolChoice ForTool(string name) => new("tool", name);
}

/// <summary>The JSON an answer has to be.</summary>
/// <param name="Name">A name for the provider: 1 to 64 ASCII letters, digits, underscores or hyphens.</param>
/// <param name="Schema">The JSON Schema, with an object at its root.</param>
public sealed record ChatOutputFormat(string Name, JsonObject Schema);

/// <summary>Who a message is from.</summary>
public enum ChatRole
{
    /// <summary>The user.</summary>
    User,

    /// <summary>The model.</summary>
    Assistant,

    /// <summary>The program, with the results of the tools the model called.</summary>
    Tool,
}

/// <summary>One message of a conversation.</summary>
public sealed record ChatMessage(ChatRole Role, IReadOnlyList<ChatPart> Parts)
{
    /// <summary>The parts. A copy with other parts (<c>with</c>) has no <see cref="Native"/>, so a changed message is sent as it was changed.</summary>
    public IReadOnlyList<ChatPart> Parts { get; init { field = value; Native = null; } } = Parts;

    /// <summary>
    /// The message as its provider sent it, or null. The same provider gets this back unchanged in place of
    /// <see cref="Parts"/>, because signatures and encrypted reasoning are valid only so; another provider gets the parts.
    /// </summary>
    public ProviderContent? Native { get; init; }

    /// <summary>The text parts, joined.</summary>
    public string Text => string.Concat(Parts.OfType<TextPart>().Select(part => part.Text));

    /// <summary>A message of the user with one text.</summary>
    public static ChatMessage User(string text) => new(ChatRole.User, [new TextPart(text)]);

    /// <summary>A message of the user with texts, pictures and documents.</summary>
    public static ChatMessage User(params IReadOnlyList<ChatPart> parts) => new(ChatRole.User, parts);

    /// <summary>A message of the model that the program wrote itself, such as an example.</summary>
    public static ChatMessage Assistant(string text) => new(ChatRole.Assistant, [new TextPart(text)]);

    /// <summary>The answer to a message with tool calls: one result for each call, in the order of the calls.</summary>
    public static ChatMessage ToolResults(params IReadOnlyList<ToolResultPart> results) => new(ChatRole.Tool, results);
}

/// <summary>Content in a provider's own JSON.</summary>
/// <param name="Format">Which provider and message form it belongs to, such as <c>anthropic</c> or <c>openai-chat:deepseek</c>.</param>
/// <param name="Json">The JSON, as it was received.</param>
public sealed record ProviderContent(string Format, JsonElement Json);

/// <summary>One part of a message. The kinds are fixed: every provider has to know each of them.</summary>
public abstract record ChatPart
{
    private protected ChatPart() { }
}

/// <summary>Text.</summary>
public sealed record TextPart(string Text) : ChatPart;

/// <summary>What the model showed of its reasoning. It is for people: a provider gets its own reasoning back through <see cref="ChatMessage.Native"/>.</summary>
public sealed record ReasoningPart(string Text) : ChatPart;

/// <summary>A picture, a document or another file: its bytes, or an address from which the provider fetches it.</summary>
public sealed record FilePart : ChatPart
{
    /// <summary>A file that is sent with the request.</summary>
    /// <param name="data">The whole file.</param>
    /// <param name="mediaType">Such as <c>image/png</c> or <c>application/pdf</c>.</param>
    public FilePart(ReadOnlyMemory<byte> data, string mediaType) => (Data, MediaType) = (data, mediaType);

    /// <summary>A file that the provider fetches. The client never does.</summary>
    public FilePart(Uri address, string mediaType) => (Address, MediaType) = (address, mediaType);

    /// <summary>The bytes; empty when <see cref="Address"/> is set.</summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>The address, or null.</summary>
    public Uri? Address { get; }

    /// <summary>The media type.</summary>
    public string MediaType { get; }

    /// <summary>The name shown to the model, or null.</summary>
    public string? FileName { get; init; }
}

/// <summary>A call the model wants made.</summary>
/// <param name="Id">Links the call to its <see cref="ToolResultPart"/>.</param>
/// <param name="Name">The tool.</param>
/// <param name="Arguments">The arguments as JSON text. It comes from a model, so it may be no JSON at all.</param>
public sealed record ToolCallPart(string Id, string Name, string Arguments) : ChatPart;

/// <summary>What a tool gave for one call.</summary>
public sealed record ToolResultPart(string CallId, string Name, ToolOutput Output) : ChatPart;

/// <summary>
/// A part that the program writes in a provider's own JSON, for content that has no type here. One that is sent to another provider
/// fails the request. A client never makes one: what it does not know in an answer is in <see cref="ChatMessage.Native"/>.
/// </summary>
public sealed record ProviderPart(ProviderContent Content) : ChatPart;

/// <summary>One step of an answer. Exactly one of the members is set.</summary>
public sealed record ChatUpdate
{
    /// <summary>The next piece of the answer's text, so <c>Console.Write(update.Text)</c> shows the answer alone.</summary>
    public string? Text { get; init; }

    /// <summary>The next piece of the reasoning.</summary>
    public string? Reasoning { get; init; }

    /// <summary>A complete tool call. <see cref="ChatSession"/> runs it only after the whole answer has arrived.</summary>
    public ToolCallPart? ToolCall { get; init; }

    /// <summary>The result of a tool that <see cref="ChatSession"/> ran.</summary>
    public ToolResultPart? ToolResult { get; init; }

    /// <summary>The whole answer or the failure; the last update.</summary>
    public ChatResponse? Response { get; init; }
}

/// <summary>Why an answer ended.</summary>
public enum ChatFinishReason
{
    /// <summary>The provider gave no reason, because the call failed: <see cref="ChatResponse.Error"/> says why.</summary>
    None,

    /// <summary>The model was done, or met a stop sequence.</summary>
    Stop,

    /// <summary>The token limit or the end of the context cut the answer off.</summary>
    Length,

    /// <summary>The model waits for the results of its tool calls.</summary>
    ToolCalls,

    /// <summary>The model or a filter refused.</summary>
    Refusal,

    /// <summary>Something else; see <see cref="ChatResponse.RawFinishReason"/>.</summary>
    Other,
}

/// <summary>An answer, or why there is none.</summary>
public class ChatResponse
{
    /// <summary>Whether there is an answer. One that was cut off is an answer too: see <see cref="FinishReason"/>.</summary>
    [MemberNotNullWhen(true, nameof(Message))]
    [MemberNotNullWhen(false, nameof(Error))]
    public virtual bool IsSuccessful => Error is null;

    /// <summary>The model's message, to be added to the conversation as it is. After a failure null, or the part that arrived.</summary>
    public ChatMessage? Message { get; init; }

    /// <summary>The answer's text; empty when there is none.</summary>
    public string Text => Message?.Text ?? "";

    /// <summary>The tool calls of <see cref="Message"/>.</summary>
    public IReadOnlyList<ToolCallPart> ToolCalls => Message is null ? [] : [.. Message.Parts.OfType<ToolCallPart>()];

    /// <summary>Why the answer ended.</summary>
    public ChatFinishReason FinishReason { get; init; }

    /// <summary>The provider's own word for it.</summary>
    public string? RawFinishReason { get; init; }

    /// <summary>What was used, or null when the provider did not say.</summary>
    public TokenUsage? Usage { get; init; }

    /// <summary>The model that answered, as the provider names it.</summary>
    public string? Model { get; init; }

    /// <summary>The provider's id of the request, for its support, or null.</summary>
    public string? RequestId { get; init; }

    /// <summary>What went wrong, or null.</summary>
    public LlmError? Error { get; init; }

    /// <summary>Options that were not sent because the provider's API has no place for them, each in one sentence.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>The headers of the HTTP response, rate limits among them; empty for the local engine.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>The provider's whole response object, also when it was put together from a stream; null when there is none.</summary>
    public JsonElement? Raw { get; init; }
}

/// <summary>An answer read as a <typeparamref name="T"/>.</summary>
public sealed class ChatResponse<T> : ChatResponse
{
    /// <inheritdoc/>
    [MemberNotNullWhen(true, nameof(Value))]
    public override bool IsSuccessful => base.IsSuccessful;

    /// <summary>The value; the default of the type when <see cref="IsSuccessful"/> is false.</summary>
    public T? Value { get; init; }
}

/// <summary>The tokens of one request or of several, counted alike for every provider.</summary>
public sealed record TokenUsage
{
    /// <summary>All tokens of the prompt, those from and for the cache included.</summary>
    public long InputTokens { get; init; }

    /// <summary>The part of <see cref="InputTokens"/> that was read from the cache.</summary>
    public long CacheReadTokens { get; init; }

    /// <summary>The part of <see cref="InputTokens"/> that was written to the cache.</summary>
    public long CacheWriteTokens { get; init; }

    /// <summary>All generated tokens, reasoning included.</summary>
    public long OutputTokens { get; init; }

    /// <summary>The part of <see cref="OutputTokens"/> that was reasoning; 0 when the provider does not say.</summary>
    public long ReasoningTokens { get; init; }

    /// <summary>Adds two usages.</summary>
    public static TokenUsage operator +(TokenUsage left, TokenUsage right);
}

/// <summary>What kind of failure an <see cref="LlmError"/> is.</summary>
public enum LlmErrorKind
{
    /// <summary>The provider refused the request as wrong; its message says what.</summary>
    InvalidRequest,

    /// <summary>The client can tell that the provider has no way to do what was asked; nothing was sent.</summary>
    Unsupported,

    /// <summary>The key is missing or wrong.</summary>
    Authentication,

    /// <summary>The key may not do this.</summary>
    PermissionDenied,

    /// <summary>There is no such model or address.</summary>
    NotFound,

    /// <summary>The credit, the quota or a spending limit is used up. Waiting does not help soon.</summary>
    Billing,

    /// <summary>The prompt does not fit into the model's context, or the request is too large.</summary>
    ContextTooLong,

    /// <summary>Too many requests or tokens for now.</summary>
    RateLimited,

    /// <summary>The provider has no capacity for now, or a model is still loading.</summary>
    Overloaded,

    /// <summary>The provider failed.</summary>
    ServerError,

    /// <summary>The provider was silent for longer than the client waits.</summary>
    Timeout,

    /// <summary>The provider could not be reached.</summary>
    Connection,

    /// <summary>The answer broke off before its end.</summary>
    Interrupted,

    /// <summary>What came back is not what the provider's API says, or passes a limit of the client.</summary>
    InvalidResponse,

    /// <summary>The model or a filter refused to answer.</summary>
    Refused,

    /// <summary>The answer was cut off, so its JSON or its tool calls are not complete.</summary>
    Truncated,

    /// <summary>The answer is not the JSON that was asked for.</summary>
    InvalidOutput,

    /// <summary>A <see cref="ChatSession"/> reached its limit of tool rounds or calls.</summary>
    ToolLimit,
}

/// <summary>Why there is no answer.</summary>
/// <param name="Kind">What kind of failure it is.</param>
/// <param name="Message">What happened, in the provider's words where there are any. It never holds the API key.</param>
public sealed record LlmError(LlmErrorKind Kind, string Message)
{
    /// <summary>The HTTP status, or null.</summary>
    public int? StatusCode { get; init; }

    /// <summary>The provider's own code, such as <c>overloaded_error</c>, or null.</summary>
    public string? Code { get; init; }

    /// <summary>The provider's id of the request, for its support, or null.</summary>
    public string? RequestId { get; init; }

    /// <summary>How long the provider asks to wait, or null.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>The start of the error body, at most 64 KiB, without the API key; or null.</summary>
    public string? Body { get; init; }

    /// <summary>Whether the same request may succeed later.</summary>
    public bool IsTransient => Kind is LlmErrorKind.RateLimited or LlmErrorKind.Overloaded or LlmErrorKind.ServerError
        or LlmErrorKind.Timeout or LlmErrorKind.Connection or LlmErrorKind.Interrupted;
}

/// <summary>A value, or why there is none.</summary>
public sealed record LlmResult<T>
{
    /// <summary>Whether there is a value.</summary>
    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccessful => Error is null;

    /// <summary>The value.</summary>
    public T? Value { get; init; }

    /// <summary>What went wrong, or null.</summary>
    public LlmError? Error { get; init; }
}
```

### 4.2 `Darkraise.Llm`: helpers, tools, sessions, other calls

```csharp
/// <summary>The short forms of a chat call.</summary>
public static class ChatClientExtensions
{
    /// <summary>Gets the answer to one text.</summary>
    public static Task<ChatResponse> CompleteAsync(this IChatClient client, string prompt, ChatOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the answer to one text piece by piece.</summary>
    public static IAsyncEnumerable<ChatUpdate> StreamAsync(this IChatClient client, string prompt, ChatOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the answer to one text as a <typeparamref name="T"/>.</summary>
    public static Task<ChatResponse<T>> CompleteAsync<T>(this IChatClient client, string prompt, JsonTypeInfo<T> resultType, ChatOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the answer as a <typeparamref name="T"/>. The model is given the type's JSON Schema and the answer is checked against it. One
    /// that does not fit is asked for once more, and after that is an <see cref="LlmErrorKind.InvalidOutput"/>.
    /// </summary>
    /// <param name="client">The client.</param>
    /// <param name="request">The request, without tools and without an output format of its own.</param>
    /// <param name="resultType">The type's metadata from a source-generated <c>JsonSerializerContext</c>.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <exception cref="ArgumentException">The type has no schema that providers take: it is recursive or holds a dictionary.</exception>
    public static Task<ChatResponse<T>> CompleteAsync<T>(this IChatClient client, ChatRequest request, JsonTypeInfo<T> resultType, CancellationToken cancellationToken = default);
}

/// <summary>A function of the program that a model can call.</summary>
public sealed class ChatTool
{
    /// <summary>A tool with a schema of its own, for arguments that have no type.</summary>
    /// <param name="name">1 to 64 ASCII letters, digits, underscores or hyphens.</param>
    /// <param name="description">What it does and when to call it, written for the model.</param>
    /// <param name="inputSchema">The JSON Schema of the arguments, with an object at its root.</param>
    /// <param name="handler">Runs the tool with the arguments as the model wrote them.</param>
    public ChatTool(string name, string description, JsonObject inputSchema, Func<JsonElement, CancellationToken, Task<ToolOutput>> handler);

    /// <summary>The name.</summary>
    public string Name { get; }

    /// <summary>What it does.</summary>
    public string Description { get; }

    /// <summary>The JSON Schema of the arguments.</summary>
    public JsonObject InputSchema { get; }

    /// <summary>Whether the provider is asked to hold the arguments to the schema, where it can; true for a tool made from a type.</summary>
    public bool IsStrict { get; }

    /// <summary>A tool whose arguments are a <typeparamref name="TArguments"/> and whose result is text.</summary>
    public static ChatTool Create<TArguments>(string name, string description, JsonTypeInfo<TArguments> argumentsType, Func<TArguments, CancellationToken, Task<string>> handler);

    /// <summary>A tool whose arguments and result have types; the model reads the result as JSON.</summary>
    public static ChatTool Create<TArguments, TResult>(string name, string description, JsonTypeInfo<TArguments> argumentsType, JsonTypeInfo<TResult> resultType, Func<TArguments, CancellationToken, Task<TResult>> handler);
}

/// <summary>What a tool gives the model.</summary>
/// <param name="Parts">Texts, and files where the provider takes them in a tool result.</param>
/// <param name="IsError">Whether the tool failed. The model reads the parts and can react.</param>
public sealed record ToolOutput(IReadOnlyList<ChatPart> Parts, bool IsError = false)
{
    /// <summary>A result of one text.</summary>
    public static ToolOutput FromText(string text) => new([new TextPart(text)]);

    /// <summary>A failure the model can read.</summary>
    public static ToolOutput FromError(string message) => new([new TextPart(message)], IsError: true);
}

/// <summary>A conversation that remembers its messages and runs the tools the model calls. One turn at a time.</summary>
/// <remarks>
/// Messages are only added, never changed, because providers refuse reasoning whose earlier messages differ. A turn that fails or is
/// cancelled leaves the conversation as it was, so it can be sent again; tools that had run then run again.
/// </remarks>
public sealed class ChatSession
{
    /// <summary>Begins a conversation. The session does not dispose the client.</summary>
    public ChatSession(IChatClient client, ChatSessionOptions? options = null);

    /// <summary>The conversation so far.</summary>
    public IReadOnlyList<ChatMessage> Messages { get; }

    /// <summary>What all requests of the conversation used, failed turns included.</summary>
    public TokenUsage Usage { get; }

    /// <summary>Sends a text, runs the tools the model calls and gets the final answer.</summary>
    public Task<ChatResponse> SendAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Sends a message, runs the tools the model calls and gets the final answer.</summary>
    /// <exception cref="InvalidOperationException">Another turn is running.</exception>
    public Task<ChatResponse> SendAsync(ChatMessage message, CancellationToken cancellationToken = default);

    /// <summary>Sends a text and gets the answer piece by piece, with the tool calls and their results.</summary>
    /// <exception cref="InvalidOperationException">Another turn is running.</exception>
    public IAsyncEnumerable<ChatUpdate> StreamAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Sends a message and gets the answer piece by piece. The one response at the end is the final answer.</summary>
    /// <exception cref="InvalidOperationException">Another turn is running.</exception>
    public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatMessage message, CancellationToken cancellationToken = default);
}

/// <summary>Settings of a <see cref="ChatSession"/>.</summary>
public sealed class ChatSessionOptions
{
    /// <summary>How every request of the conversation is answered: the instructions, the tools and the rest.</summary>
    public ChatOptions Chat { get; set; } = new();

    /// <summary>Messages the conversation begins with, such as a saved one.</summary>
    public IReadOnlyList<ChatMessage> History { get; set; } = [];

    /// <summary>How often in one turn the model may be sent tool results; 10 by default.</summary>
    public int MaxToolRounds { get; set; } = 10;

    /// <summary>How many tools one turn may run; 50 by default.</summary>
    public int MaxToolCalls { get; set; } = 50;

    /// <summary>How long one tool may run before the model is told that it failed; one minute by default.</summary>
    public TimeSpan ToolTimeout { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Turns texts into vectors.</summary>
public interface IEmbeddingClient
{
    /// <summary>Gets one vector for each text, in the order of the texts, in one request. How many texts it may hold is the provider's rule.</summary>
    Task<LlmResult<EmbeddingBatch>> EmbedAsync(IReadOnlyList<string> texts, EmbeddingOptions? options = null, CancellationToken cancellationToken = default);
}

/// <summary>How texts are embedded.</summary>
public sealed record EmbeddingOptions
{
    /// <summary>The embedding model, in place of the client's.</summary>
    public string? Model { get; init; }

    /// <summary>The length of the vectors, for models that let it be chosen.</summary>
    public int? Dimensions { get; init; }
}

/// <summary>The vectors of a call.</summary>
/// <param name="Vectors">One for each text, in the order of the texts.</param>
/// <param name="Usage">What was used, or null when the provider did not say.</param>
public sealed record EmbeddingBatch(IReadOnlyList<ReadOnlyMemory<float>> Vectors, TokenUsage? Usage);

/// <summary>Counts the tokens of a request without answering it.</summary>
public interface ITokenCounter
{
    /// <summary>Gets the size of the prompt that the request would send.</summary>
    Task<LlmResult<long>> CountTokensAsync(ChatRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Lists the models a provider or a server offers.</summary>
public interface IModelCatalog
{
    /// <summary>Gets all models.</summary>
    Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default);
}

/// <summary>A model a provider offers.</summary>
/// <param name="Id">The id that <see cref="ChatOptions.Model"/> takes.</param>
/// <param name="Raw">The provider's own entry, with all it says about the model.</param>
public sealed record ModelInfo(string Id, JsonElement Raw)
{
    /// <summary>The name for people, or null.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The most tokens of a prompt, or null when the provider does not say.</summary>
    public long? ContextLength { get; init; }

    /// <summary>The most tokens of an answer, or null when the provider does not say.</summary>
    public long? MaxOutputTokens { get; init; }
}
```

### 4.3 Clients

**`Darkraise.Llm.Http`**

```csharp
/// <summary>What all clients of providers and servers share. They are read when the client is constructed.</summary>
public abstract class LlmClientOptions
{
    /// <summary>The API key. It is sent to the host of <see cref="BaseUrl"/> alone and is in no log, error or exception.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>The model of a chat request that names none.</summary>
    public string Model { get; set; } = "";

    /// <summary>The model of an embedding request that names none.</summary>
    public string EmbeddingModel { get; set; } = "";

    /// <summary>The address of the API with its version, such as <c>https://api.openai.com/v1</c>; null for the provider's own.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>How long the provider may be silent, before the first byte or between two; ten minutes by default. It does not bound the whole answer.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>When a request is sent again.</summary>
    public LlmRetryOptions Retry { get; set; } = new();

    /// <summary>Headers for every request, such as <c>anthropic-beta</c>.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The proxy; null for the system's.</summary>
    public IWebProxy? Proxy { get; set; }

    /// <summary>The most bytes of one response; 64 MiB by default.</summary>
    public long MaxResponseBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>Gets a line for each request, retry and failure, without keys, prompts or answers; null for none.</summary>
    public ISimpleLogger? Logger { get; set; }
}

/// <summary>When a request is sent again.</summary>
public sealed class LlmRetryOptions
{
    /// <summary>How often after the first attempt; 4 by default, 0 for never.</summary>
    public int MaxRetries { get; set; } = 4;

    /// <summary>The first wait, doubled for each further one; one second by default.</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait; one minute by default. When the provider asks for a longer one, the call fails at once and says how long.</summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Whether to send again when an answer was lost: a timeout, or a connection that broke. The provider may charge for both. False by default.</summary>
    public bool RetryLostAnswers { get; set; }
}
```

**`Darkraise.Llm.Anthropic`**

```csharp
/// <summary>Settings of an <see cref="AnthropicClient"/>.</summary>
public sealed class AnthropicOptions : LlmClientOptions
{
    /// <summary>The API version. An older one also takes sampling options for some models.</summary>
    public string Version { get; set; } = "2026-10-21";

    /// <summary>The token limit of a request that sets none, because this API needs one; 32,000 by default.</summary>
    public int DefaultMaxOutputTokens { get; set; } = 32_000;
}

/// <summary>The Anthropic Messages API.</summary>
public sealed class AnthropicClient : IChatClient, ITokenCounter, IModelCatalog
{
    /// <summary>A client with the default settings.</summary>
    public AnthropicClient(string apiKey, string model);

    /// <summary>A client with settings.</summary>
    public AnthropicClient(AnthropicOptions options);
}

/// <summary>Registers the Anthropic client.</summary>
public static class AnthropicRegistration
{
    /// <summary>Registers one <see cref="AnthropicClient"/>, also as each interface it has.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options.</param>
    /// <param name="key">The key of the services, for a program with several clients; null for none.</param>
    public static IServiceRegistry AddAnthropic(this IServiceRegistry registry, Action<AnthropicOptions> configure, string? key = null);
}
```

**`Darkraise.Llm.OpenAiCompatible`**

```csharp
/// <summary>How a server speaks the Chat Completions dialect. Change one with <c>with</c> for a server that differs.</summary>
public sealed record CompatibleServer
{
    /// <summary>The short name, for logs and to know the server's own messages again.</summary>
    public required string Name { get; init; }

    /// <summary>The address up to the version.</summary>
    public required Uri BaseUrl { get; init; }

    /// <summary>The member that limits the output.</summary>
    public string MaxTokensField { get; init; } = "max_tokens";

    /// <summary>How the server is held to a JSON Schema.</summary>
    public StructuredOutputSupport StructuredOutput { get; init; } = StructuredOutputSupport.JsonSchema;

    /// <summary>Whether a request with a schema may be streamed.</summary>
    public bool StreamsStructuredOutput { get; init; } = true;

    /// <summary>Whether usage in a stream has to be asked for with <c>stream_options</c>.</summary>
    public bool AsksForStreamUsage { get; init; } = true;

    /// <summary>Members of the model's message that have to be sent back, beside its content and tool calls.</summary>
    public IReadOnlyList<string> ReplayedFields { get; init; } = [];

    /// <summary>The reasoning levels the server knows; empty for all.</summary>
    public IReadOnlyList<ReasoningEffort> ReasoningEfforts { get; init; } = [];

    /// <summary>What turns reasoning off, in place of <c>"reasoning_effort":"none"</c>; or null.</summary>
    public JsonObject? ReasoningOffBody { get; init; }

    /// <summary>What a request with a schema also needs, or null.</summary>
    public JsonObject? StructuredOutputBody { get; init; }

    /// <summary>The name of <see cref="ChatOptions.Seed"/>; null where the server has none.</summary>
    public string? SeedField { get; init; } = "seed";

    /// <summary>The name of <see cref="ChatOptions.TopK"/>; null where the server has none.</summary>
    public string? TopKField { get; init; }

    /// <summary>The name of <see cref="ChatOptions.MinP"/>; null where the server has none.</summary>
    public string? MinPField { get; init; }

    /// <summary>The name of <see cref="ChatOptions.RepetitionPenalty"/>; null where the server has none.</summary>
    public string? RepetitionPenaltyField { get; init; }

    /// <summary>The name of <see cref="EmbeddingOptions.Dimensions"/>.</summary>
    public string DimensionsField { get; init; } = "dimensions";

    /// <summary>Whether a tool may ask with <c>strict</c> to be held to its schema.</summary>
    public bool StrictTools { get; init; } = true;

    /// <summary>OpenAI's own Chat Completions API, for older models; <c>OpenAiClient</c> is the full one.</summary>
    public static CompatibleServer OpenAi { get; }   // https://api.openai.com/v1

    /// <summary>OpenRouter.</summary>
    public static CompatibleServer OpenRouter { get; }   // https://openrouter.ai/api/v1

    /// <summary>DeepSeek.</summary>
    public static CompatibleServer DeepSeek { get; }   // https://api.deepseek.com

    /// <summary>Groq.</summary>
    public static CompatibleServer Groq { get; }   // https://api.groq.com/openai/v1

    /// <summary>Mistral.</summary>
    public static CompatibleServer Mistral { get; }   // https://api.mistral.ai/v1

    /// <summary>vLLM on this machine.</summary>
    public static CompatibleServer Vllm { get; }   // http://localhost:8000/v1

    /// <summary>LM Studio on this machine.</summary>
    public static CompatibleServer LmStudio { get; }   // http://localhost:1234/v1

    /// <summary>The server of llama.cpp on this machine.</summary>
    public static CompatibleServer LlamaCpp { get; }   // http://localhost:9931/v1

    /// <summary>Any other server, with the most common habits.</summary>
    public static CompatibleServer At(string baseUrl);
}

/// <summary>How a server is held to a JSON Schema.</summary>
public enum StructuredOutputSupport
{
    /// <summary>It takes the schema.</summary>
    JsonSchema,

    /// <summary>It promises JSON alone; the schema goes into the instructions.</summary>
    JsonObject,

    /// <summary>It promises nothing; the schema goes into the instructions.</summary>
    PromptOnly,
}

/// <summary>Settings of an <see cref="OpenAiCompatibleClient"/>.</summary>
public sealed class OpenAiCompatibleOptions : LlmClientOptions
{
    /// <summary>The server. <see cref="LlmClientOptions.BaseUrl"/> replaces its address when it is set.</summary>
    public CompatibleServer Server { get; set; } = CompatibleServer.OpenAi;
}

/// <summary>The Chat Completions API of OpenAI and of the many servers that copy it.</summary>
public sealed class OpenAiCompatibleClient : IChatClient, IEmbeddingClient, IModelCatalog
{
    /// <summary>A client with the default settings; the key may be empty for a server that needs none.</summary>
    public OpenAiCompatibleClient(CompatibleServer server, string apiKey, string model);

    /// <summary>A client with settings.</summary>
    public OpenAiCompatibleClient(OpenAiCompatibleOptions options);
}

/// <summary>Registers a client for a compatible server.</summary>
public static class OpenAiCompatibleRegistration
{
    /// <summary>Registers one <see cref="OpenAiCompatibleClient"/>, also as each interface it has; see <c>AddAnthropic</c>.</summary>
    public static IServiceRegistry AddOpenAiCompatible(this IServiceRegistry registry, Action<OpenAiCompatibleOptions> configure, string? key = null);
}
```

**`Darkraise.Llm.OpenAi`**

```csharp
/// <summary>Settings of an <see cref="OpenAiClient"/>.</summary>
public sealed class OpenAiOptions : LlmClientOptions
{
    /// <summary>The organization, for a key that reaches several; or null.</summary>
    public string? Organization { get; set; }

    /// <summary>The project, for a key that reaches several; or null.</summary>
    public string? Project { get; set; }
}

/// <summary>The OpenAI Responses API. OpenAI is asked not to store the conversations.</summary>
public sealed class OpenAiClient : IChatClient, IEmbeddingClient, ITokenCounter, IModelCatalog
{
    /// <summary>A client with the default settings.</summary>
    public OpenAiClient(string apiKey, string model);

    /// <summary>A client with settings.</summary>
    public OpenAiClient(OpenAiOptions options);
}

/// <summary>Registers the OpenAI client.</summary>
public static class OpenAiRegistration
{
    /// <summary>Registers one <see cref="OpenAiClient"/>, also as each interface it has; see <c>AddAnthropic</c>.</summary>
    public static IServiceRegistry AddOpenAi(this IServiceRegistry registry, Action<OpenAiOptions> configure, string? key = null);
}
```

**`Darkraise.Llm.Gemini`**

```csharp
/// <summary>Settings of a <see cref="GeminiClient"/>.</summary>
public sealed class GeminiOptions : LlmClientOptions;

/// <summary>The Gemini Interactions API. Google is asked not to store the conversations.</summary>
public sealed class GeminiClient : IChatClient, IEmbeddingClient, IModelCatalog
{
    /// <summary>A client with the default settings.</summary>
    public GeminiClient(string apiKey, string model);

    /// <summary>A client with settings.</summary>
    public GeminiClient(GeminiOptions options);
}

/// <summary>Registers the Gemini client.</summary>
public static class GeminiRegistration
{
    /// <summary>Registers one <see cref="GeminiClient"/>, also as each interface it has; see <c>AddAnthropic</c>.</summary>
    public static IServiceRegistry AddGemini(this IServiceRegistry registry, Action<GeminiOptions> configure, string? key = null);
}
```

**`Darkraise.Llm.Ollama`**

```csharp
/// <summary>Settings of an <see cref="OllamaClient"/>. Without an address it is the server on this machine.</summary>
public sealed class OllamaOptions : LlmClientOptions
{
    /// <summary>The tokens the model sees at once, prompt and answer together; null for the server's default, which is often small.</summary>
    public int? ContextLength { get; set; }

    /// <summary>How long the model stays loaded after a call; null for the server's default, <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> for ever.</summary>
    public TimeSpan? KeepAlive { get; set; }
}

/// <summary>The native API of Ollama. A prompt that is too long for the model is an error, never cut silently.</summary>
public sealed class OllamaClient : IChatClient, IEmbeddingClient, IModelCatalog
{
    /// <summary>A client for the server on this machine.</summary>
    public OllamaClient(string model);

    /// <summary>A client with settings.</summary>
    public OllamaClient(OllamaOptions options);
}

/// <summary>Registers the Ollama client.</summary>
public static class OllamaRegistration
{
    /// <summary>Registers one <see cref="OllamaClient"/>, also as each interface it has; see <c>AddAnthropic</c>.</summary>
    public static IServiceRegistry AddOllama(this IServiceRegistry registry, Action<OllamaOptions> configure, string? key = null);
}
```

The members that a client has from its interfaces are left out above.

### 4.4 `Darkraise.Translation`

`ITranslator`, `TranslationInput` and `TranslationResult` stay as they are, because their users outside this repository are Unknown.

```csharp
/// <summary>Translates with a chat model.</summary>
public sealed class ChatTranslator : ITranslator
{
    /// <summary>A translator over a client, which it does not dispose.</summary>
    public ChatTranslator(IChatClient client, ChatTranslatorOptions? options = null);
    /// <inheritdoc/>
    public ILanguageCodeMapper LanguageCodeMapper { get; }
    /// <inheritdoc/>
    public Task<TranslationResult> TranslateAsync(TranslationInput input, CancellationToken cancellationToken = default);
}

/// <summary>Settings of a <see cref="ChatTranslator"/>.</summary>
public sealed class ChatTranslatorOptions
{
    /// <summary>What the model should know of the text and its style, such as "Dialogue of a space game; informal".</summary>
    public string Instructions { get; set; } = "";

    /// <summary>Terms with a fixed translation. A request names only those that its text holds.</summary>
    public IReadOnlyList<GlossaryTerm> Glossary { get; set; } = [];

    /// <summary>Finds what has to stay as it is, such as tags and placeholders. A translation that lost, added or changed one is asked for once more and then fails.</summary>
    public Regex? ProtectedText { get; set; }

    /// <summary>Writes the whole prompt, for a model that was trained on a form of its own; null for the built-in one.</summary>
    public Func<TranslationInput, IReadOnlyList<GlossaryTerm>, string>? Prompt { get; set; }

    /// <summary>How the model answers: its reasoning, its sampling and the rest.</summary>
    public ChatOptions Chat { get; set; } = new();
}

/// <summary>A term with a fixed translation.</summary>
/// <param name="Source">The term in the source language.</param>
/// <param name="Target">Its translation.</param>
public sealed record GlossaryTerm(string Source, string Target)
{
    /// <summary>The part that all inflected forms share, by which the term is found in a text; null for <see cref="Source"/> itself.</summary>
    public string? Stem { get; init; }
}

/// <summary>Two-letter codes of ISO 639-1.</summary>
public sealed class IsoLanguageCodeMapper : ILanguageCodeMapper
{
    /// <inheritdoc/>
    public string GetLanguageCode(Languages language);
}

/// <summary>Registers translators.</summary>
public static class TranslationRegistration
{
    /// <summary>Registers one <see cref="ChatTranslator"/> as <see cref="ITranslator"/> over the registered <see cref="IChatClient"/>.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="clientKey">The key of the chat client; null for the one without a key.</param>
    public static IServiceRegistry AddChatTranslator(this IServiceRegistry registry, Action<ChatTranslatorOptions>? configure = null, string? clientKey = null);
}
```

### 4.5 Internal members that the local engine uses

```csharp
internal static class ChatRequests
{
    /// <summary>Throws for what rule 3 of section 5 names, and gives the model to use.</summary>
    internal static string Validate(ChatRequest request, string clientModel);
}

internal static class ChatUpdates
{
    /// <summary>Reads a stream to its end and gives its response, so that <c>CompleteAsync</c> is made from <c>StreamAsync</c>.</summary>
    internal static Task<ChatResponse> ReadResponseAsync(IAsyncEnumerable<ChatUpdate> updates, CancellationToken cancellationToken);
}
```

### 4.6 Registration

```csharp
container.AddAnthropic(o => { o.ApiKey = key; o.Model = "claude-sonnet-5-6"; });
container.AddOllama(o => { o.Model = "qwen3"; o.ContextLength = 16384; }, key: "local");
container.AddChatTranslator(o => o.Glossary = glossary, clientKey: "local");
```

`ClientRegistration.Add<TClient>` (internal) registers the client as a singleton and again as each of `IChatClient`, `IEmbeddingClient`, `ITokenCounter` and `IModelCatalog` that it implements, all giving the same instance; with a key all of them are keyed. The container disposes an instance once, however often it is registered (`DisposableTracker`). When `Logger` is null and an `ISimpleLoggerFactory` is registered, the client gets a logger named after its type. In the container the later registration of a service wins, so of two providers without a key the second one is the `IChatClient`; the README says so and gives each of several clients a key.

## 5. Behaviour every implementation keeps

These rules are the contract that the local engine implements too.

1. **A stream ends with exactly one `ChatUpdate.Response`**, after a success and after a failure. `CompleteAsync` returns that same response. A success always has a `Message`. The joined `Text` updates equal `Response.Text` on success.
2. **Thrown** are only: `OperationCanceledException` when the *caller's* token is cancelled, `ObjectDisposedException`, and `ArgumentException` for a request that is wrong whatever the provider (rule 3). All else is an `LlmError`. `StreamAsync` throws them when the loop starts or goes on, not when the method is called.
3. `ChatRequests.Validate` throws `ArgumentException` when: there is no message; no model is named by the request or the client; the last message is the model's (a prefill, which current models refuse); a tool message does not answer exactly the calls of the message before it, or a message with calls is not followed by one; two tools share a name; a tool choice names a tool that is not there; `MaxOutputTokens` is below 1. A `NaN` or infinite number throws too.
4. **What a provider cannot do** (one rule for all):

   | Case | What happens |
   |---|---|
   | The *API* has no place for an option that only tunes the answer: sampling, seed, a reasoning level between two others, `ParallelToolCalls`, the long time of `PromptCache` | It is not sent, and `ChatResponse.Warnings` names it in one sentence |
   | The *API* has no place for something that changes what the answer means: a file type, stop sequences, a required tool, a `ProviderPart` of another provider | `LlmErrorKind.Unsupported`; nothing is sent |
   | It depends on the *model* | It is sent. A refusal comes back as `InvalidRequest` with the provider's own message |

5. **Own content goes back unchanged.** `ChatMessage.Native` holds the provider's JSON of the message. A codec that finds its own `Format` there writes that JSON and ignores `Parts`. Any other codec writes the parts: text, tool calls and results; reasoning is left out, because it is valid only for the provider that made it.
6. **Tool call ids.** In a message that is written from its parts, an id that does not match `^[a-zA-Z0-9_-]{1,64}$`, or that an earlier call of the conversation already has, is written as `call_<n>` with the first number that is free, the same for the call and its result. The ids of a message that goes back as `Native`, and of its results, stay as they are.
7. **An unfinished answer is never a success.** A stream without its provider's end mark is `Interrupted`. A cut-off answer has `FinishReason.Length`; its tool calls are not run.
8. **A refusal is a failure** (`Refused`, `FinishReason.Refusal`), so that no refusal text lands in a translation. `Message` keeps what arrived.
9. **`Usage` counts alike everywhere**: input includes the cached part, output includes reasoning.
10. A client is safe for use by several threads. A `ChatSession` is not: a second turn while one runs throws `InvalidOperationException`.
11. Breaking out of `await foreach` disposes the response, which closes the connection.

What the local engine does with each member of a request is in section 4.3 of `inference-design.md`. It keeps the rules above; `Native`, `Raw` and `RequestId` are null there.

## 6. Internal structure

### 6.1 One path for a call

```
AnthropicClient ── ChatPipeline(codec, transport)
                      │ ChatRequests.Validate
                      │ codec.Write(request)  ── JsonObject body, warnings, or an Unsupported error
                      │ JsonBody: ExtraBody merged, UTF-8 bytes
                      │ LlmTransport.OpenAsync ── retries, error answers, key, redaction, log
                      │ SseReader or JsonLineReader over CappedStream
                      │ assembler.Add(event) ── ChatUpdates, and the provider's response object rebuilt
                      └ codec.Read(object) ── ChatResponse
```

**The assembler rebuilds the provider's own response object** (the JSON the API returns without streaming), and one function, `codec.Read`, turns that object into a `ChatResponse`. So the streamed and the whole answer cannot differ, the raw content for the next turn is complete, and a later batch feature gets its reader for nothing.

**`CompleteAsync` streams on the wire too.** Reasons: long answers do not run into the providers' limits for unstreamed requests [AG §1], one timeout ("silent for so long") fits all cases, and cancellation takes effect at once. The exception is `CompatibleServer.StreamsStructuredOutput = false` (Groq [OO §8.4]): then the body has no `stream`, the whole object goes to `codec.Read`, and `StreamAsync` gives its text as one update.

**The content type decides how an answer is read.** A success of type `application/json` is read whole, also when a stream was asked for: with an `error` member it goes to `ErrorReader`, else to `codec.Read`. A server that ignores `stream`, and OpenRouter's errors under HTTP 200, are therefore not taken for a broken stream. A success of type `text/html`, the page of a proxy, is `InvalidResponse` with the start of the body. Any other type, or none, is read as what was asked for.

### 6.2 Internal types

```csharp
internal interface IChatCodec
{
    string Format { get; }                                       // of ProviderContent
    WriteResult Write(ChatRequest request, string model, bool stream);
    ChatResponse Read(JsonElement response);                     // never throws for wrong JSON: gives InvalidResponse
    IStreamAssembler CreateAssembler();
}

internal readonly record struct WriteResult(string Path, JsonObject? Body, IReadOnlyList<string> Warnings, LlmError? Error);

internal interface IStreamAssembler
{
    void Add(string data, List<ChatUpdate> updates);             // the data of one SSE event, or one NDJSON line
    bool IsComplete { get; }                                     // the provider's end mark was seen
    LlmError? Error { get; }                                     // an error event inside the stream
    JsonElement Finish();                                        // the response object
}

internal sealed class LlmTransport : IDisposable                 // one RestClient
{
    LlmTransport(LlmClientOptions options, Uri defaultBaseUrl, IAuthenticator? authenticator, ErrorReader errors);
    LlmTransport(..., TimeProvider clock, HttpMessageHandler handler);   // the test seam
    Task<LlmResult<RestStreamResponse>> OpenAsync(HttpMethod method, string path, byte[]? body, RetryBudget budget, CancellationToken ct);
    Task<LlmResult<JsonElement>> SendAsync(HttpMethod method, string path, byte[]? body, CancellationToken ct);
}
```

Notes for implementers:

- C# forbids `yield return` inside a `try` that has a `catch`. The pipeline calls `MoveNextAsync` by hand inside the `try` and yields outside it.
- Text that arrives in pieces is collected in one `StringBuilder` for each open block and written into the object when the block closes. Appending to a JSON string for each delta is quadratic.
- Unknown event types, block types, fields and enum values are kept or skipped, never an error. Unknown content of an answer stays in `Native` and adds no part.
- **All JSON from outside goes through `JsonText`.** `Parse` reads with `AllowDuplicateProperties = false`, so that a member that stands twice is a `JsonException` and not a later `ArgumentException` of `JsonObject`. `String`, `Long` and `Member` give null for a member that is missing or of another kind, and a `JsonException` for text with a lone surrogate. No codec calls `GetString`, `GetInt64` or `GetValue` itself.
- Bodies are `JsonObject`s, written with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (Russian text takes a third of the bytes) and file bytes as `JsonValue.Create(data, LlmJsonContext.Default.ReadOnlyMemoryByte)`. No DTO classes, so `LlmJsonContext` lists `JsonObject`, `JsonElement` and `ReadOnlyMemory<byte>` alone.
- `ExtraBody` is merged last: object into object, anything else replaces, null removes. It is cloned first; a `JsonNode` has one parent.
- `Accept: text/event-stream` for SSE.

### 6.3 Transport

One `RestClient` for each client, with `Timeout = options.Timeout` (bounds the headers, then each read), `Retry = null`, `FollowRedirects = false` (a prompt is not carried to another host), `UseCookies = false`, `AutoDecompress = false` (no buffering of a stream, no decompression bomb), the key in the `Authenticator`, never in `DefaultHeaders`.

**Why not `RetryPolicy`:** it decides from status and headers alone, but a 429 of a spent budget differs from a 429 of a busy minute only in the body; it does not know `x-should-retry` and `retry-after-ms`; and it cuts a long `Retry-After` and asks too early. The transport has its own loop. The parsing of `Retry-After` is shared through `RetryAfterHeader`.

**Retry rule,** in this order. A `RetryBudget` holds the attempts of one call.

1. Attempts used up, or the caller cancelled: stop.
2. `x-should-retry: false`: stop.
3. Kind `RateLimited`, `Overloaded`, `ServerError`, `Connection` before anything was sent (`NameResolutionError`, `ConnectionError`), or `x-should-retry: true` on a kind other than `Billing`: go on.
4. `Timeout`, or a connection that broke after sending: go on only with `RetryLostAnswers`.
5. Everything else, `Billing` first of all: stop.
6. Wait `retry-after-ms`, else `Retry-After`, else `BaseDelay x 2^n` with a factor of 0.5 to 1.5, at most `MaxDelay`. When the *provider* asks for more than `MaxDelay`: stop now, with `RetryAfter` in the error.

`StreamAsync` repeats nothing once an event has been read. `CompleteAsync` also repeats after an error event inside the stream (`Overloaded`, `RateLimited`, `ServerError`), since nobody has seen the pieces. Billing for repeated requests is Unknown [AG Part C]; a request that the provider *answered* with an error is repeated by the official SDKs as well.

**From exceptions to kinds:** a cancellation that is not the caller's is `Timeout`; `HttpRequestException` is `Connection`; `IOException` while reading is `Interrupted`; `InvalidDataException` (a limit) and `JsonException` are `InvalidResponse`. Nothing else is caught.

**From answers to kinds.** `ErrorReader` reads at most 64 KiB of the body. It accepts `error` as a string or an object, a flat object without `error` (the `error` event of Responses, Mistral), `code` as a string, a number or null, `detail` as an array (Mistral), and a body that is no JSON.

Codes are looked at from the finest to the coarsest: `error.details.error_code` (Anthropic), `error.details[].reason` (Google), `error.metadata.error_type` (OpenRouter), `code`, `type`. The first one that the table knows decides, so `enforced_spend_limit_reached` wins over the `rate_limit_error` beside it. Then the status decides; under a 2xx a numeric `code` from 400 to 599 stands for it. A message is read in one place only: Ollama's error is nothing but a text, and one that holds `longer than the context length` is `ContextTooLong` [X]; when that wording changes, it is an `InvalidRequest`.

| Kind | Codes | Status |
|---|---|---|
| `Billing` | Anthropic `billing_error`, `error_code` `enforced_spend_limit_reached`, `contract_spend_limit_reached`; OpenAI `insufficient_quota`, `billing_not_active`, `credit_balance_exhausted`, all `*_spend_limit_exceeded` and `*_usage_limit_exceeded`; Gemini `payment_required`, `quota_exceeded`; OpenRouter `payment_required` | 402 |
| `RateLimited` | `rate_limit_error`, `rate_limit_exceeded`, `slow_down`, `too_many_requests` | 429 |
| `Overloaded` | `overloaded_error`, `server_is_overloaded`, `flex_unavailable`, `service_unavailable`, `provider_overloaded`, `provider_unavailable`, `unavailable_error` | 503, 529, 498 |
| `ContextTooLong` | `context_length_exceeded`, `exceed_context_size_error`, `request_too_large` | 413 |
| `Refused` | Gemini `safety`, `recitation`, `language`, `prohibited_content`, `spii`, `blocklist`, `jailbreak`, `content_blocked`, `image_*`; OpenAI `misalignment_policy_violation`, `bio_policy` | |
| `Authentication` | `authentication_error`, `authentication`, `API_KEY_INVALID` (HTTP 400 at Google) | 401 |
| `PermissionDenied` | `permission_error`, `permission_denied`, `authorization_check_inconclusive` (a 503 that must not be repeated) | 403 |
| `NotFound` | `not_found_error`, `model_not_found`, `not_found` | 404 |
| `ServerError` | `api_error`, `timeout_error`, `conflict_error`, `server_error`, `server`, `deadline_exceeded`, `gateway_timeout` | 408, 409, other 5xx |
| `InvalidOutput` | an `error.failed_generation` (Groq); Gemini `malformed_function_call`, `malformed_tool_call`, `unexpected_tool_call`, `too_many_tool_calls` | |
| `InvalidRequest` | `already_exists`, `aborted` (409 at Google, not to be repeated), `unimplemented`, `not_supported_error`; everything else | 501, other 3xx and 4xx |

Request ids come from `request-id`, `x-request-id`, `X-Generation-Id`, or the body's `request_id`.

**Limits.** `CappedStream` counts all bytes of a response against `MaxResponseBytes` (1 to `int.MaxValue`; 64 MiB). One SSE or NDJSON line may have `min(MaxResponseBytes, 16 MiB)`: the default of `SseReader`, 1 MiB, is too short for the last event of the Responses API, which repeats the whole answer (inference).

**Log.** Debug: provider, model, status, request id, milliseconds, tokens. Warning: each retry with its reason and wait, and each final failure. Never: headers, keys, prompts, answers, error bodies.

### 6.4 Providers

What a codec writes. "warn" and "fail" are the two rows of rule 5.4. A dash means that the row does not apply.

| Option | Anthropic | OpenAI Responses | Chat Completions | Gemini Interactions | Ollama |
|---|---|---|---|---|---|
| Call | `messages` | `responses` | `chat/completions` | `interactions` | `chat` |
| Base | `https://api.anthropic.com/v1` | `https://api.openai.com/v1` | of the server | `https://generativelanguage.googleapis.com/v1` | `http://localhost:11434/api` |
| Key | `Authorization: Bearer` | Bearer | Bearer, none when empty | `x-goog-api-key` | Bearer when set |
| Always sent | `anthropic-version`, `max_tokens` | `store:false`, `include:["reasoning.encrypted_content"]` | `stream_options.include_usage` when the server asks for it, only beside `stream:true` | `store:false` | `truncate:false`, `shift:false`, `stream` |
| `System` | `system` | `instructions` | message `system` | `system_instruction` | message `system` |
| `MaxOutputTokens` | `max_tokens` | `max_output_tokens` | `MaxTokensField` | `generation_config.max_output_tokens` | `options.num_predict` |
| `Temperature`, `TopP` | warn from version `2026-10-21`; else sent | sent | sent | warn | `options` |
| `TopK` | as above | warn | server's field, else warn | warn | `options.top_k` |
| `MinP`, `RepetitionPenalty` | warn | warn | server's field, else warn | warn | `options.min_p`, `repeat_penalty` |
| `Seed` | warn | warn | server's field, else warn | `seed` | `options.seed` |
| `StopSequences` | `stop_sequences` | **fail** | `stop` | `stop_sequences` | `options.stop` |
| `Tools` | `input_schema`, `strict` | flat `function`; `strict` always, true or false, because the server tries strict mode when it is left out | nested `function`; `strict:true` when the tool is strict and `StrictTools` | `function` with `parameters`; no `strict` | nested `function`; no `strict` |
| `ToolChoice` | `auto`, `none`, `any`, `tool` | `auto`, `none`, `required`, `{type:function,name}` | the same, nested form | `auto`, `none`, `any`, `allowed_tools` | `None`: tools left out; `Required`, `ForTool`: fail |
| `ParallelToolCalls` false | `disable_parallel_tool_use` in `tool_choice`, which is `auto` when none was set | `parallel_tool_calls` | `parallel_tool_calls` | warn | warn |
| `OutputFormat` | `output_config.format` | `text.format`, strict | by `StructuredOutput` | `response_format` | `format`, and the schema in the instructions |
| `PromptCache` | below | `Brief`: nothing, it is the default; `Extended`: `prompt_cache_options.ttl` `"12h"` [X] | `Brief`: nothing; `Extended`: warn | `Brief`: nothing; `Extended`: warn | `Brief`: nothing; `Extended`: warn |
| `ShowReasoning` | `thinking.display:"summarized"`, with `type:"adaptive"` when no level was set; left out beside `None`, where it is a 400 | `reasoning.summary:"auto"` | nothing; read when it comes | `thinking_summaries:"auto"` | nothing; read when it comes |
| Images | png, jpeg, gif, webp | `input_image` | `image_url` | `image` | `images`, bytes only |
| PDF | `document` | `input_file` | `file` | `document` | fail |
| Other files | `text/plain` as a `text` source; else fail | `input_file` | `file` | `audio/*`, `video/*`, else `document` | fail |
| `FilePart.Address` | `url` source | `image_url`, `file_url` | `image_url` for images; else fail | `uri` | fail |
| End mark | `message_stop` | `response.completed`, `.incomplete` or `.failed` | a `finish_reason`, then `[DONE]` or the end | `interaction.completed` | `done:true` |
| `Native.Format` | `anthropic` | `openai` | `openai-chat:<server name>` | `gemini` | `ollama` |
| `Native.Json` | the `content` array | the `output` items | the message object, cut to `role`, `content`, `tool_calls` and `ReplayedFields` | the `steps` array | the `message` object |

`Reasoning`:

| Level | Anthropic | Responses, Chat | Gemini `thinking_level` | Ollama `think` |
|---|---|---|---|---|
| `None` | `thinking:{type:"disabled"}`, no effort | effort `none`; Chat: `ReasoningOffBody` when the server has one | `minimal` + warning: Gemini cannot turn it off | `false` |
| `Minimal` | `adaptive`, effort `low` + warning | `minimal` | `minimal` | `"low"` + warning |
| `Low`, `Medium`, `High` | `thinking:{type:"adaptive"}`, `output_config.effort` | the same word | the same word | the same word |
| `ExtraHigh`, `Maximum` | `xhigh`, `max` | `xhigh`, `max` | `xhigh`; `Maximum` + warning | `"high"` + warning; `"max"` [X] |

`adaptive` is a 400 on Opus 4.5 and Haiku 4.5 [AG §2.2]; that is a matter of the model and comes back as an error. That every later Anthropic model accepts it is inference. Chat servers with a list in `ReasoningEfforts` get the next lower level of the list, or its lowest, with a warning.

**Anthropic** [AG §3-§9]

- Neighbouring user and tool messages become one user message, results first. A result has `is_error`.
- `PromptCache` `Brief` is `5m`, `Extended` is `1h`. Two marks are set with the same time: on the system block (without a system text, on the last tool), and at the top level. The documentation shows this pair [X]: entries are written only at marks, so the automatic mark alone, which stands behind the changing message, is never read again by many short requests with the same instructions.
- Stop reasons: `end_turn`, `stop_sequence` are `Stop`; `max_tokens`, `model_context_window_exceeded` are `Length`; `tool_use` is `ToolCalls`; `refusal` is `Refused` with the category as `Code`; `schema_enforcement_failed` is `InvalidOutput`; the rest is `Other`.
- `input = input_tokens + cache_creation_input_tokens + cache_read_input_tokens`. Usage in a stream is cumulative: overwrite.
- An empty tool input is `{}`. A `tool_use` block that never got its `content_block_stop`, or whose input is no JSON, is left out of the rebuilt message: the API refuses it when it is sent back [AG §7, X]. It can only be there when the answer ended early, and the calls of such an answer are not run.
- Counting: `messages/count_tokens`, the body without `max_tokens`, `stream` and `cache_control`. Models: `models?limit=1000&after_id=`.

**OpenAI Responses** [OO §3]

- The items of `response.output_item.done`, in the order of `output_index`, are the output; the terminal event gives status, usage and error. Without any `done` item the terminal event's `output` is used. A late `[DONE]` is ignored.
- Calls and results are linked by `call_id`. There is no error flag: the text of a failed tool begins with `Error: `. Several output parts are sent as an array.
- Finish reason by the table in [OO §3.5]. A `refusal` part and `content_filter` are `Refused`.
- Files go as data URLs (`data:<type>;base64,...`) with `filename`, which gets a default name when the part has none (inference: the research names the fields, not the form of `file_data`).
- Counting: `responses/input_tokens` with `model`, `input`, `instructions`, `tools`, `text` and `reasoning` (it refuses `max_output_tokens`; which others it takes is Unknown). Embeddings and models through `OpenAiEndpoints`, shared with the compatible client.

**Chat Completions** [OO §5, §8]. The assembly rules of [OO §5.2] hold as written. In addition: `content` may be a string or an array of chunks; tool arguments may be a string or an object; reasoning is read from `reasoning_details`, else `reasoning`, else `reasoning_content`, else `thinking` chunks, never from two; `reasoning_details` pieces are joined when they follow each other and neither `index` nor another member tells them apart, because many answers have the index 0 in all of them; usage is read from `usage`, else `x_groq.usage`; an `error` member is looked for in every body and chunk, also under HTTP 200. Finish reasons: `stop` is `Stop`, but `ToolCalls` when there are calls, as are `tool_calls` and `function_call`; `length` and `model_length` are `Length`; `content_filter` and a `refusal` member are `Refused`; `error` and `insufficient_system_resource` are `ServerError`; the rest is `Other`.

| Server | `MaxTokensField` | Structured output | `AsksForStreamUsage` | `ReplayedFields` | Sampling fields | Other |
|---|---|---|---|---|---|---|
| `OpenAi` | `max_completion_tokens` | schema | yes | | seed | |
| `OpenRouter` | `max_tokens` | schema; body `provider.require_parameters:true` | no | `reasoning_details` | seed, `top_k`, `min_p`, `repetition_penalty` | |
| `DeepSeek` | `max_tokens` | JSON object | no | `reasoning_content` | none | efforts none, low, high, max; `StrictTools` false, since only its `/beta` address has it |
| `Groq` | `max_completion_tokens` | schema, not streamed | no | | seed | place of usage Unknown |
| `Mistral` | `max_tokens` | schema | no | | `random_seed` | `DimensionsField` `output_dimension`; need of `stream_options` Unknown |
| `Vllm` | `max_completion_tokens` | schema | yes | `reasoning` | seed, `top_k`, `min_p`, `repetition_penalty` | off: `chat_template_kwargs.enable_thinking:false` |
| `LmStudio` | `max_tokens` | schema | yes | | seed, `top_k`, `repeat_penalty` (inference) | |
| `LlamaCpp` | `max_tokens` | schema | yes | `reasoning_content` | seed, `top_k`, `min_p`, `repeat_penalty` | |
| `At(url)` | `max_tokens` | schema | yes | | seed | |

The names of the sampling fields come from [OO §8.6] and general knowledge of these servers (inference); a wrong one gives a 400 that names it. Each profile has a unique `Name` in lower case.

**Gemini Interactions** [AG §13-§15]. `step.start` can already hold content, so the accumulator begins with it. A delta without `type` but with `text` is text. `failed` gives its `errors[0]`; `requires_action` is `ToolCalls`; `incomplete` and `requires_continuation` are `Length` (going on needs a stored conversation); `cancelled` and `in_progress` at the end are `Interrupted`. `output = total_output_tokens + total_thought_tokens`. Results are arrays of content. Embedding uses `:batchEmbedContents` with one request for each text, because several parts in one content give one vector.

**Ollama** [OO §7]. `truncate` and `shift` are both on when they are left out: the first drops old messages, the second drops the beginning while the answer is written. With `shift:false` the answer ends with `length` where the context ends [X]. `KeepAlive` is sent in seconds, infinite as `-1`. `ContextLength` is `options.num_ctx`. A missing call id becomes `call_<n>`; results carry `tool_name`, and `tool_call_id` when the server gave one. Tool arguments are objects both ways. `error` in any line ends the stream. `embed` is sent with `truncate:false`. When the host is `ollama.com`, `format` is left out, because the cloud does not support it. `prompt_eval_count` includes `prompt_eval_cached_count` (`promptEvalCount` adds the two, `llama_server.go` [X]). `think:false` is accepted by models without thinking; only a level or `true` is refused there [X].

### 6.5 Schemas

`JsonSchemas.For(JsonTypeInfo)` gives the form that OpenAI strict mode, Anthropic and Gemini all document as accepted ([AG §13.3], [OO §4]). It calls `JsonSchemaExporter` with `TreatNullObliviousAsNonNullable` and rewrites the result:

| Exported | Written |
|---|---|
| object | `additionalProperties:false`, every property in `required` |
| nullable scalar | `"type":[t,"null"]` |
| nullable object, array or enum | `anyOf` of the closed schema and `{"type":"null"}` |
| enum | `"type":"string"` beside `enum`, without `null` in the list |
| `["string","integer"]` with a pattern (web defaults) | the number type alone |
| `default`, `pattern`, a `format` other than `date-time`, `date`, `time` and `uuid` (OpenAI has no `uri`) | dropped |
| a property without a setter and without a constructor parameter, such as a computed one | left out: the model cannot fill it |
| `[Description]` on a property or on a record's parameter | `description` |
| a root that is no object, such as a list | wrapped as `{"result": ...}` and unwrapped when read |

`ArgumentException` with the type's name and the reason for: recursion (a `$ref` alone does not mean it: the exporter also writes the second place of a type as a reference to the first), dictionaries, members of any JSON (`object`, `JsonElement`), polymorphic types, and **an enum without a string converter** (its values would reach the model as bare numbers; the message names `UseStringEnumConverter`). The result is cached by `JsonTypeInfo` in a `ConditionalWeakTable` and cloned for each use.

`JsonSchemas.FindMismatch(JsonElement value, JsonObject schema)` gives the first place that does not fit, such as `$[1].Right is missing`, or null. It knows only what this section writes: types, `required`, `enum`, `items` and `anyOf`. A missing member that may be null counts as null, because small models leave such members out.

### 6.6 Typed answers

`CompleteAsync<T>` sets `OutputFormat` from the type (name: the type's name, cut to letters and digits). `Length` gives `Truncated`, a refusal stays `Refused`. Then the text is trimmed, a surrounding Markdown fence is removed, it is parsed by `JsonText`, **checked with `FindMismatch`**, and deserialized with `resultType`. The check is not optional: the deserializer fills a missing member with null or 0 and says nothing. For a wrapped root the bare value is accepted too, since small models forget the wrapper.

An answer that does not fit leads to **one** more request, which holds the same conversation, the model's answer and a user message that names the problem: `That is not the JSON that was asked for: <place>. Answer again with the whole JSON value alone.` The same request again would give a local model without randomness the same answer. After an `InvalidOutput` of the provider or an empty answer there is nothing to correct, and the same request is sent. A second failure is `InvalidOutput`. `Usage` is the sum of both. Tools together with a type throw `ArgumentException`: that is a job for a session.

Without schema support in the server, `SchemaPrompt` adds to the instructions: `Answer with one JSON value that fits this JSON Schema, and with nothing else:` and the schema.

### 6.7 Tools and sessions

- `ChatTool.Create` makes the schema when the tool is made, so a type that does not fit fails at start. Arguments are parsed and checked like a typed answer, because Gemini, Ollama and many compatible servers hold no model to a schema; what does not fit becomes an error result for the model ("The arguments do not fit the schema: $.Term is missing"). The arguments of a tool with a schema of its own are parsed and not checked.
- An exception of a handler becomes an error result with its message, as in `McpServer`. The message therefore reaches the provider; the README says so. The caller's cancellation is passed on instead.
- A turn: send; when the finish reason is `ToolCalls`, run the calls **one after another in their order**, append the model's message and one tool message with all results, send again. An unknown tool name gives an error result.
- Limits: over `MaxToolRounds` or `MaxToolCalls` the turn ends with `ToolLimit`; over `ToolTimeout` the model gets an error result. The handler's token is cancelled, but a handler that ignores it is not waited for.
- `Length` while tool calls are open gives `Truncated`.
- The options are copied when the session is made: a changed system text or tool list in the middle of a conversation is a 400 on current Anthropic models [AG §5].
- A turn that fails, is cancelled, or whose `await foreach` the caller leaves, leaves `Messages` as before and frees the session for the next turn. `Usage` still counts it.
- The last response's `Usage` is the sum of the turn.

### 6.8 `ChatTranslator`

1. An empty or white-space text is returned as it is, without a call.
2. The request: `System` = "Translate the user's text from {source} to {target}. Answer with the translation alone.", then `Instructions`, then, when `ProtectedText` is set, "Keep every tag and placeholder exactly as it is.". The user message is the text. When a term's `Stem ?? Source` occurs in it without regard to case, the message begins with `Use these translations and do not repeat them:`, one line `term = translation` for each such term, an empty line and `Text:`; without that heading "translate the user's text" would cover the list too. Terms stand in the message and not in the instructions, so that the instructions stay the same for every line and can be cached. `Languages` names are full English words. With `Prompt` set, its text is the only message and there is no system text: models like Hy-MT3 are trained so (`research/models-and-tokenizers.md` §4.4).
3. The answer is trimmed to the leading and trailing white space of the source.
4. All matches of `ProtectedText` in the source and in the answer are compared as multisets. On a difference one more request adds a line with the missing or additional tokens; then the result is an error that lists them.
5. `Length`, any `LlmError` and an empty answer become `TranslationResult.Error`. Only the caller's cancellation is thrown.

The regular expression is the caller's. The class does not set its timeout; the summary recommends `[GeneratedRegex]`. Every await of these files has `ConfigureAwait(false)`; the folder gets an `.editorconfig` with CA2007 alone, since its older files are not documented to the standard of CS1591.

One call translates one text. Lines are run in parallel by the caller; for a hosted provider `PromptCache.Brief` in `Chat` makes the shared instructions cheap when they pass the provider's minimum.

## 7. Errors, limits, safety

**Exceptions for configuration** (constructor, `ArgumentException`): no key for Anthropic, OpenAI or Gemini; a key with white space or a control character (the message does not show it); a `BaseUrl` that is not absolute `http` or `https`; a timeout that is neither positive nor infinite; negative retry values; `MaxResponseBytes` out of range. An empty `Model` is allowed, because `ListModelsAsync` needs none.

**Untrusted input.** Everything a provider sends is untrusted.

| Declared or implied size | Cap |
|---|---|
| Bytes of a response | `MaxResponseBytes` |
| One line | `min(MaxResponseBytes, 16 MiB)` |
| Error body | 64 KiB |
| JSON depth | 64, the default of `JsonDocument`; deeper is `InvalidResponse`, as are a member that stands twice and a lone surrogate |
| Block, item and choice indexes | keys of a dictionary, never the size of an array |
| Pages of a model list | 100; a repeated page mark ends it with `InvalidResponse` |
| Vectors of an embedding answer | must equal the number of texts, else `InvalidResponse` |
| Tool rounds and calls | the two limits of the session |
| `Retry-After` | over `MaxDelay` ends the call |

**Secrets.** The key is only in the `Authenticator`, which works for the origin of `BaseUrl` alone. Redirects are off. When a provider's error text or body holds the key, it is replaced by `[REDACTED]` before it enters an `LlmError`. `LlmClientOptions` is a class without a `ToString`, not a record. `ChatResponse.Headers` leaves out `Set-Cookie`.

**Privacy.** OpenAI and Gemini store conversations unless told not to (Gemini 55 days on paid projects [AG §13]); `store:false` is always sent, and `ExtraBody` can change it.

**Model output is data.** Tool handlers get arguments chosen by a model that may have read hostile text; the README says to treat them like user input.

## 8. NativeAOT and trimming

- No reflection: user types come as `JsonTypeInfo<T>`, all other JSON is `JsonNode`. There is no overload without `JsonTypeInfo`, because core allows neither `RequiresDynamicCode` nor a suppression (`CoreAotGuardTests`).
- `[Description]` is read from `JsonPropertyInfo.AttributeProvider`, else from that of `AssociatedParameter`. Both work with reflection JSON off under the JIT; under NativeAOT they are unproven here, and one of the checks below tests exactly that. If the attribute is trimmed away, schemas lose descriptions and nothing else breaks.
- `tests/Darkraise.AotTests/Modules/LlmChecks.cs`, without a socket, over a stub handler as in `NetChecks`: `Llm/Schemas` (a schema with a description, an enum and a nullable list), `Llm` (a session runs a typed tool), and one for each of `Llm/Http`, `Llm/Anthropic`, `Llm/OpenAi`, `Llm/OpenAiCompatible`, `Llm/Gemini`, `Llm/Ollama` (a fixture stream read into a typed value). Eight checks. `ModuleGuard` demands a check for each of these folders. The count, 441 today, rises by eight in the five places of [R §9]; when the inference module lands too, the numbers add up.

## 9. Tests

All in `tests/Darkraise.Core.Tests/Llm`, namespace `Darkraise.Tests.Llm`, on `Darkraise.Testing`, except where stated. No test calls a provider. No wall clock: waits run on `ManualClock`.

**Fixtures.** Each provider's test folder has a `*Fixtures.cs` with the fixtures of the research as raw strings, named by their id (`A21`, `F_CHAT_S2`) with their origin (`doc`, `composed`) in the name of the containing class. The research folder is git-ignored, so the tests never read it.

| Test class | Proves |
|---|---|
| `ChatRequestsTests`, `ChatMessageTests`, `TokenUsageTests` | rule 5.3 case by case; `Text`; a copy with other parts loses `Native`; sums |
| `JsonTextTests` | a member twice, a lone surrogate, wrong kinds, 1.5 as an integer, depth 65 |
| `Schemas/JsonSchemasTests` | each row of 6.5, each `ArgumentException`, the wrapped root, the cache; `FindMismatch` for each kind of mismatch |
| `ChatClientExtensionsTests` | typed answers: fence, bare root, missing member, the correcting request and the plain repeat, `Truncated`, `Refused`, summed usage; over a `ScriptedChatClient` (a test class that implements `IChatClient`) |
| `ChatToolTests`, `ChatSessionTests` | parallel calls in order, unknown tool, bad arguments, handler exception, timeout, both limits, unchanged after failure and cancellation, second turn throws, `Native` handed on |
| `Http/LlmTransportTests` | every line of the retry rule, `retry-after-ms`, too long a wait, lost answers, no repeat after the first event, repeat of `CompleteAsync` after an error event, timeout kinds, redirects refused |
| `Http/ErrorReaderTests` | every error fixture (`A25`, `A26`, `G18`, `G19`, `F-ERR-1`, `F-OLL-E1`, `F-OR-1`, `F-GROQ-1`, `F-MIS-2`, `F-VLLM-1`, `F-LCPP-1`, `F-LCPP-2`), the finer code wins, a numeric code under HTTP 200, a flat error, HTML, an empty body |
| `Http/SecretsTests` | the key is in the right header, and in no error, body, log line or exception, for each client |
| `Http/JsonLineReaderTests` | CRLF, a split UTF-8 character, the line limit, a last line without an end |
| `<Provider>/<Provider>WriteTests` | the body for each option of 6.4 as JSON, each warning, each `Unsupported`; `Native` written back equal to what was read (`JsonElement.DeepEquals`); a history from another provider |
| `<Provider>/<Provider>ReadTests` | each response and stream fixture; every stream read whole, in pieces of 1 and of 7 bytes, with the same updates; the stream cut before its end mark is `Interrupted`; a JSON answer to a request for a stream; the rebuilt object equals the unstreamed one where both fixtures exist |
| `<Provider>/<Provider>EndToEndTests` | over `HttpSite`: chat, typed answer and a tool round; leaving the loop closes the connection; cancellation |
| `LlmAwaitTests` | the `.editorconfig` lines, as `LibraryAwaitTests` |
| `LlmDocumentationTests` | the README samples are the code between `// README:` marks |
| `tests/Darkraise.Core.Tests/Translation/ChatTranslatorTests` | each step of 6.8, with real token forms of Space Rangers |
| `tests/Darkraise.Tests/Llm/LlmLayeringTests` (xUnit) | the last column of 3.1, through `IlTypeReferences` |
| `tests/Darkraise.Tests/Llm/LlmStreamTargetTests` (xUnit) | the fuzz target's registration, seeds and damaged seeds, as `OcrReadTargetTests` |

**Fuzz target `llm-stream`** (one for all, since each costs an hour of the nightly sweep): byte 1 picks the provider and whether the rest is a stream, a whole response or an error body; byte 2 the size of a read. It runs reader, assembler and `Read`, once whole and once in pieces. Findings: different results, an exception other than `InvalidDataException`, a success without the end mark, memory over the budget. Seeds: one stream, one response and one error for each provider.

**Against real servers.** The fixtures marked `composed` and `constructed` are not proven. When keys or a local Ollama are at hand, one recorded call of each shape replaces them; this is not a condition of the epic (owner question 1).

**Unknown, and what the design does until it is known:**

| Unknown | Handling |
|---|---|
| Whether Gemini sends `Retry-After` | Obeyed when present, else the backoff |
| Whether a Responses stream ends with `[DONE]` | Accepted, not needed |
| Order of interleaved items in real streams | Assembly by index, never by order of arrival |
| DeepSeek's error body, vLLM's error inside a stream | `ErrorReader` takes every known form; else the status and the start of the body |
| Where Groq reports usage, and whether Mistral must be asked for it | Both places are read; `Usage` is null when nothing came |
| What DeepSeek does with `strict` outside its `/beta` address | Not sent there |
| Whether a small model repeats the glossary lines in its answer | The heading of 6.8; step 4 and the caller's eyes find it; to be measured with a real model |

## 10. Documents

| File | Change |
|---|---|
| `src/Darkraise/Llm/README.md` | first use, streaming, typed answers, tools and sessions, files, translation, options and what each provider does with them (table 6.4 in short), errors and retries, local servers, adding a server, NativeAOT, limits |
| `src/Darkraise/Llm/CLAUDE.md` | the rules of section 5, codec and assembler, how to add a provider or a server profile, where fixtures live; under 20,000 bytes |
| root `CLAUDE.md` | one line in the list of guides (`test_guides.py` needs it); the `net-check` line names `Llm` |
| `src/Darkraise/CLAUDE.md` | one bullet, and the namespaces; the file has about 3,200 bytes left, shared with the inference module |
| `src/Darkraise/README.md`, `README.md` | a table row |
| `docs/guides/samples.md` | registration and the first sample |
| `docs/guides/projects.md` | what `Darkraise.Net.Dev` now also builds |
| `docs/guides/commands.md` | `tools/net-check.sh` covers the providers |
| `tests/assets/verification/fuzz/README.md` | the target |
| `CHANGELOG.md` | under `[Unreleased]`, `### Added` |
| `Darkraise.csproj` | `Description` and `PackageTags` name the client (task 2) |

## 11. Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | Neutral types in `Darkraise.Llm` itself, providers in sub-namespaces | One `using` for the interface. `Darkraise.Chat` does not compile beside Telegram's `Chat`. The inference module needs neither `Net` nor a provider |
| D2 | Failures are results; a stream reports its failure in its last update | The framework's rule. A caller of a stream has one place to look, not a `try` as well |
| D3 | Raw provider JSON beside neutral parts, for whole messages | Signatures, encrypted reasoning, `phase` and unknown items must return unchanged and in order [AG §0, OO §1] |
| D4 | OpenAI: Responses is `OpenAiClient`; Chat Completions is `OpenAiCompatibleClient` with a profile for OpenAI too | Newer OpenAI models have no tools on Chat Completions while they reason [OO §1] |
| D5 | Gemini: Interactions with `store:false`, version `v1` | Google's default, where new models come first; explicit end, error events and error flag. generateContent's advantage, batches, is out of scope. `BaseUrl` can point to `v1beta` |
| D6 | `anthropic-version: 2026-10-21`, changeable | The latest. It refuses sampling on every model, so one rule replaces a table of models |
| D7 | No table of model abilities | No endpoint reports sampling or forced tools [AG §0]; a table would be wrong at the next model. The provider's 400 names the field |
| D8 | Options that only tune are dropped **with a warning**; what changes the meaning fails | The same code runs on every provider, and nothing disappears silently |
| D9 | No repeat after a lost answer by default; repeats after an answered error | The first can be charged twice, the second is what the official SDKs do |
| D10 | A wait longer than `MaxDelay` fails at once | Asking too early only earns the next refusal [OO §2.3] |
| D11 | Compatible servers: built-in profiles as data, changeable with `with` | No server says reliably what it is [OO §8.1] |
| D12 | Every typed answer and typed argument is checked against its schema; one correcting repeat, then an error | The deserializer accepts missing members silently, and many servers hold no model to a schema. So a value is a whole value on every server |
| D13 | `ChatSession` is the only thing that runs tools | It must append messages anyway. An automatic loop inside `CompleteAsync` would hide requests and costs |
| D14 | Tools run one after another | Handlers are often not thread-safe; speed was not asked for |
| D15 | Defaults: silence 10 minutes, 4 retries, 32,000 output tokens on Anthropic | Schema compilation takes up to 3 minutes [AG §3.4] and a local model loads inside the request [OO §7.5]; thinking counts as output |
| D16 | `ITranslator` unchanged; glossary, style and protection in the options | Its users outside are Unknown |
| D17 | Embeddings, counting and listing are interfaces of their own | Not every client has them; a caller sees it at compile time. Counting is there where the provider counts the body that the client writes anyway: Anthropic and OpenAI |
| D18 | Not `[Experimental]` | The interface is small and used by two modules; the owner asked for a built-in standard client |
| D19 | No environment variables are read | Nothing in core does [R §9]; a sample shows it in one line |
| D20 | `with { Parts = ... }` drops `Native` | Otherwise a program that shortens or corrects a message would send the old one without a word |

## 12. Tasks

Every task ends with `csharpier format` on its files, `tools/warnings.sh core src/Darkraise/Llm` at zero, and its own tests green under the memory cap ([R §16]). Tasks 3 and 4 can run beside task 2, and 5 to 9 beside each other: their folders do not overlap. Paths under `T/` are in `tests/Darkraise.Core.Tests/`.

| Task | Needs | Owns |
|---|---|---|
| **1 Contracts**: the types of 4.1, `IEmbeddingClient` and the other interfaces of 4.2, `ChatRequests`, `ChatUpdates`, `JsonText`, `ToolOutput`, `ChatTool` without `Create`, `.editorconfig`, `ScriptedChatClient` in the tests. **The inference module can start on the interface after this.** | - | `src/Darkraise/Llm` (the root files named here), `T/Llm` (root) |
| **2 Transport**: `Llm/Http` with all its files, `OpenAiEndpoints`, `SchemaPrompt` and `ClientRegistration` included; `RetryAfterHeader`; `WithoutNet`; `StreamFixture` for the tests (a response cut into pieces) | 1 | `src/Darkraise/Llm/Http`, `src/Darkraise/Net/Http/Retry`, `src/Darkraise/Darkraise.csproj`, `T/Llm/Http`, `tools/module-check.sh`, `tools/net-check.sh`, `tools/tests/test_remote_check.py`, `tests/Darkraise.Net.Dev` |
| **3 Schemas, tools, sessions, typed answers** (4.2, 6.5 to 6.7) | 1 | `src/Darkraise/Llm/Schemas`, the files `ChatClientExtensions`, `ChatTool`, `ToolOutput`, `ChatSession*` of `src/Darkraise/Llm`; `T/Llm/Schemas`, `T/Llm/Sessions` |
| **4 Translator** (6.8) | 1 | `src/Darkraise/Translation`, `T/Translation` |
| **5 Anthropic** | 2, 3 | `src/Darkraise/Llm/Anthropic`, `T/Llm/Anthropic` |
| **6 OpenAI Responses** | 2, 3 | `src/Darkraise/Llm/OpenAi`, `T/Llm/OpenAi` |
| **7 Compatible servers** | 2, 3 | `src/Darkraise/Llm/OpenAiCompatible`, `T/Llm/OpenAiCompatible` |
| **8 Gemini** | 2, 3 | `src/Darkraise/Llm/Gemini`, `T/Llm/Gemini` |
| **9 Ollama** | 2, 3 | `src/Darkraise/Llm/Ollama`, `T/Llm/Ollama` |
| **10 Proof**: NativeAOT checks and their count, layering, `LlmAwaitTests`, fuzz target, the test floors of `portable-tests.yml` | 4 to 9 | `tests/Darkraise.AotTests`, `tests/Darkraise.Tests/{Llm,Aot}`, `T/Llm/LlmAwaitTests.cs`, `tests/Darkraise.Imaging.Testing/Fuzzing`, `tests/assets/verification`, the id lists of [R §10], `.github/workflows` |
| **11 Documents**: README with its tested samples, guide, changelog, all of section 10 but the fuzz README | 4 to 9 | `src/Darkraise/Llm/{README,CLAUDE}.md`, `T/Llm/LlmDocumentationTests.cs`, `docs/guides`, the other files of section 10 |

What the tasks have to know of each other:

- **5 to 9 need 3** because their end-to-end tests run a typed answer and a tool round.
- **`ModuleGuardTests` is red from task 1 until task 10**, because `.editorconfig` demands a check for each folder and all checks sit in one registry. Tasks 1 to 9 do not run it; no push happens before task 10.
- **Task 2 changes a tool test.** `test_remote_check.py` takes the first folder below `src/Darkraise` of each path and expects exactly those in `Compile Remove`; with `Llm/Http` and the providers it has to compare whole folders, since `Llm` itself stays in the library. The five provider folders are named there and in `Darkraise.csproj` from the start; a pattern without files is no error.
- Task 2 also changes `Description` and `PackageTags`, so that `Darkraise.csproj` has one owner here. The inference module changes the same file (`[R §12]`): one after the other.
- Tasks 10 and 11 share files with INF-25 of `inference-design.md` (check count, floors, fuzz register, `docs/guides`, `src/Darkraise/CLAUDE.md`): one after the other, and the second adds its numbers.

`ToolOutput` and `ChatTool` appear in the types of 4.1. Task 1 therefore adds `ToolOutput` complete and `ChatTool` with its constructor and properties; task 3 adds `ChatTool.Create`. Tasks 1 and 3 therefore both write these two files, in that order.

`IsoLanguageCodeMapper` (task 4) is useful to the translators of the inference module as well; it is written once, here.

## 13. Question for the owner

1. Can you give API keys (Anthropic, OpenAI, Gemini, and those of OpenRouter, DeepSeek, Groq or Mistral that you use) for one recorded call of each shape? Without them the adapters are proven only against documented examples, several of them put together from schemas. The work does not wait for this.
