# Language models

`Darkraise.Llm` talks to language models of Anthropic, OpenAI and Google, to Ollama, and to every server that copies OpenAI's Chat
Completions. It is written against .NET alone: no package of a provider and no other one.

```csharp
using var chat = new AnthropicClient(apiKey, "claude-haiku-5-5");
ChatResponse answer = await chat.CompleteAsync("Translate to English: Привет, рейнджер!");
Console.WriteLine(answer.IsSuccessful ? answer.Text : answer.Error.Message);
```

The shared types are in `Darkraise.Llm`, each client in a namespace of its own (`.Anthropic`, `.OpenAi`, `.Gemini`, `.Ollama`,
`.OpenAiCompatible`). All of them are an `IChatClient`, so only the first line differs:

```csharp
using var openAi = new OpenAiClient(apiKey, "gpt-5.4-nano");
using var gemini = new GeminiClient(apiKey, "gemini-3.8-flash");
using var ollama = new OllamaClient("qwen3");
using var deepSeek = new OpenAiCompatibleClient(CompatibleServer.DeepSeek, apiKey, "deepseek-flash");
```

A failure of the provider is never thrown: it is in `Error`, and `IsSuccessful` says whether there is one. Keep a client and use it
from several threads; it holds the connections.

A model that runs inside the program, without a server, is an `IChatClient` too: `LanguageModel.AsChatClient()` of
[`Darkraise.Inference`](../Inference/README.md). It calls tools, and takes no files. Vectors of a model in the
program come from `EmbeddingModel` there.

What the clients do beside chat:

| Client | Vectors (`IEmbeddingClient`) | Counting tokens (`ITokenCounter`) | List of models (`IModelCatalog`) |
| --- | --- | --- | --- |
| `AnthropicClient` | - | yes | yes |
| `OpenAiClient` | yes | yes | yes |
| `OpenAiCompatibleClient` | yes | - | yes |
| `GeminiClient` | yes | - | yes |
| `OllamaClient` | yes | - | the installed ones |
| `EmbeddingModel` of `Inference` | yes | - | - |

## What was tried

On 2027-01-01 a natively compiled program called OpenAI (`gpt-5.4-nano`, over `OpenAiClient` and over `CompatibleServer.OpenAi`) and
Anthropic (`claude-haiku-5-5`): answers, streams, typed answers, tools, reasoning with tools over two turns, a conversation taken over from
another provider, a picture, `ChatTranslator`, an answer that was cut off, lists of models, counting, vectors, a wrong key, an unknown
model and cancelling.

**Gemini, Ollama and all other compatible servers were never called.** Their clients follow the documentation and are tested against
its examples. Try one with your model before you rely on it.

## Streaming

```csharp
await foreach (ChatUpdate update in chat.StreamAsync("Tell a story."))
{
    Console.Write(update.Text);
    if (update.Response is { IsSuccessful: false } failed)
        Console.WriteLine(failed.Error.Message);
}
```

The last update, and no other, has the `Response`: the whole answer, or the failure. Leaving the loop ends the request.

## Typed answers

```csharp
ChatResponse<List<Finding>> found = await chat.CompleteAsync(
    $"List the language errors in this paragraph:\n{paragraph}",
    ProofJson.Default.ListFinding
);
if (!found.IsSuccessful)
    Console.WriteLine(found.Error.Message);
else
    foreach (Finding finding in found.Value)
        Console.WriteLine($"{finding.Wrong} -> {finding.Right}");
```

```csharp
enum FindingKind
{
    Spelling,
    Grammar,
}

sealed record Finding([Description("The wrong words, exactly as in the text")] string Wrong, string Right, FindingKind Kind);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<Finding>))]
sealed partial class ProofJson : JsonSerializerContext;
```

The model gets the JSON Schema of the type, and the answer is checked against it, whatever the provider promises. One that does not fit is
asked for once more; after that it is an `InvalidOutput`. Descriptions and exact names help the model, so give them. An enum needs a
converter to strings, and a recursive type, a dictionary or a member of any JSON is an `ArgumentException`.

## Tools and conversations

```csharp
ChatTool findTerm = ChatTool.Create(
    "find_term",
    "Finds the English name of a game term.",
    GameJson.Default.TermQuery,
    (query, cancellationToken) => Task.FromResult(glossary.GetValueOrDefault(query.Term, "unknown"))
);
var session = new ChatSession(chat, new ChatSessionOptions { Chat = new ChatOptions { Tools = [findTerm] } });
ChatResponse reply = await session.SendAsync("What is a рейнджер called in English?");
Console.WriteLine(reply.IsSuccessful ? reply.Text : reply.Error.Message);
```

```csharp
sealed record TermQuery([Description("The term in its basic form")] string Term);

[JsonSerializable(typeof(TermQuery))]
sealed partial class GameJson : JsonSerializerContext;
```

A `ChatSession` keeps the conversation and runs the tools; a client alone only reports the calls. The arguments are checked like a typed
answer. Tools run one after another, on a thread of the pool. The message of an exception goes to the model, and so to the
provider: put no secrets into it. A turn may send results 10 times, run 50 tools, and wait a minute for each
(`ChatSessionOptions`). A turn that fails leaves the conversation as it was. A session runs one turn at a time.

**Do not change a conversation behind the model's back.** The answers hold reasoning that a provider signed or encrypted
(`ChatMessage.Native`) and that goes back unchanged. Newer Anthropic models refuse it with a 400 when the instructions, the tools or an
earlier message are no longer the same. To go on from a changed conversation, send the messages without it:
`message with { Parts = message.Parts }` drops it. Another provider gets the conversation without the reasoning.

## Pictures and documents

```csharp
ChatMessage question = ChatMessage.User(new TextPart("What does the sign say?"), new FilePart(picture, "image/png"));
ChatResponse seen = await chat.CompleteAsync(new ChatRequest { Messages = [question] });
Console.WriteLine(seen.IsSuccessful ? seen.Text : seen.Error.Message);
```

| | Anthropic | OpenAI | Compatible servers | Gemini | Ollama |
| --- | --- | --- | --- | --- | --- |
| Pictures | PNG, JPEG, GIF, WebP | yes | yes | yes | bytes only |
| PDF | yes | yes | bytes only | yes | no |
| Other files | UTF-8 text, bytes only | yes | bytes only | yes | no |

A `FilePart` holds the bytes or an address that the provider fetches. "No" is an `Unsupported` error before anything is sent; whether the
model can read the file is the provider's to say.

- The `FileName` of a picture is not sent, and Gemini gets that of no file.
- Ollama has one text and a list of pictures for each message: the texts are joined, and where a picture stood among them is lost.

## Translating

```csharp
var translator = new ChatTranslator(
    chat,
    new ChatTranslatorOptions
    {
        Instructions = "Quest text of a space game. Keep it short and lively.",
        Glossary = [new("космический рейнджер", "space ranger") { Stem = "рейнджер" }],
        ProtectedText = SpaceRangerText.ProtectedText,
    }
);
TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
Console.WriteLine(line.IsSuccessful ? line.TargetText : line.Error);
```

A request names only the terms its text holds; `Stem` finds the inflected forms. What `ProtectedText` finds has to come back
exactly: a translation that lost, added or changed a tag is asked for once more and then fails. `SpaceRangerText` has the patterns of
Space Rangers; any other `Regex` does as well. `ChatTranslatorOptions.Chat` sets the rest: most current models think before they
answer, and `Reasoning = ReasoningEffort.None` or `Low` makes them faster. For many texts, call `TranslateAsync` in parallel.
`TranslationChecks.Find` lists further signs of a bad translation.

## Options

`ChatOptions` holds for one request, or for a session. What is null is not sent.

| Option | Anthropic | OpenAI | Compatible servers | Gemini | Ollama |
| --- | --- | --- | --- | --- | --- |
| `Temperature`, `TopP` | warning (1) | yes | yes | warning | yes |
| `TopK` | warning (1) | warning | by profile | warning | yes |
| `MinP`, `RepetitionPenalty` | warning | warning | by profile | warning | yes |
| `Seed` | warning | warning | by profile | yes | yes |
| `StopSequences` | yes | error | yes | yes | yes |
| `ToolChoice` that forces a call | yes | yes | yes | yes | error |
| `ParallelToolCalls = false` | yes | yes | yes | warning | warning |
| `Reasoning = None` | yes (2) | yes | yes | least instead, warning | yes |
| `ShowReasoning` | yes | yes | shown when it comes | yes | shown when it comes |
| `PromptCache.Brief` | 5 minutes | as always | as always | as always | as always |
| `PromptCache.Extended` | 1 hour | 12 hours | warning | warning | warning |

- *Warning*: the option is not sent, and `ChatResponse.Warnings` says so. *Error*: `Unsupported`, and nothing is sent. What only the
  model refuses comes back as `InvalidRequest` with the provider's own words.
- (1) Sent with an `AnthropicOptions.Version` before `2026-10-21`.
- (2) Many current Anthropic models refuse it, `claude-opus-5-6` and `claude-sonnet-5-6` among them; use `Low` there.
- A level of reasoning that the provider does not have becomes the nearest one, with a warning.
- **OpenAI: tools together with reasoning need `OpenAiClient`.** In Chat Completions `gpt-5.4-nano` refuses function tools beside a level
  of reasoning, and so do other newer models.
- `ToolChoice` without tools: `Auto` and `None` are left out, `Required` is sent, which is a 400 at OpenAI, and the name of a tool is an
  `ArgumentException`.
- Anthropic's models up to 5.5 take at most 20 strict tools in a request; `ChatTool.Create(..., isStrict: false)` is for more.
- Anthropic needs a limit of tokens: 32,000 (`DefaultMaxOutputTokens`) without `MaxOutputTokens`, reasoning included.
- `ExtraBody` is merged into the JSON of the request and reaches every option that is missing here. `ChatResponse.Raw` is the
  provider's whole answer.

## Vectors and counting

- `EmbedAsync` gives one vector for each text, as the provider made it. Those of `gemini-embedding-001` have the length 1 only
  at its full size: with another `Dimensions`, normalise them before you compare.
- `EmbeddingOptions.Input` tells a query from a document, for models that read the two differently. The clients of hosted services cannot
  pass it on and refuse it as `Unsupported`; put the prompt of the model before the texts yourself.
- `CountTokensAsync` is an estimate. Anthropic counts no file that is given by its address. `ChatResponse.Usage` has the true
  numbers, counted alike for all: the input includes what came from the cache, the output the reasoning.

## Errors and retries

`Error.Kind` is what a program decides by: `RateLimited`, `Billing`, `ContextTooLong`, `Refused`, `Truncated` and more.
`Message`, `Code` and `RequestId` are the provider's. Thrown are only the caller's own cancellation, the use of a disposed client,
and `ArgumentException` for a request that is wrong whatever the provider.

An answer cut off at the token limit is a success with `FinishReason.Length`, so look at it. For a typed answer or with open tool
calls it is `Truncated`. An answer that broke off is `Interrupted`, and `Message` has the part that arrived.

```csharp
using var chat = new OpenAiClient(
    new OpenAiOptions
    {
        ApiKey = apiKey,
        Model = "gpt-5.4-nano",
        Timeout = TimeSpan.FromMinutes(2),
        Retry = new LlmRetryOptions { MaxRetries = 2, RetryLostAnswers = true },
    }
);
```

- A request is sent again up to four times when the provider was busy or failed, or could not be reached. The wait is the provider's own
  or doubles from one second. When the provider asks for more than `MaxDelay` (a minute), the call fails at once with `RetryAfter`.
- After a timeout or a broken connection it is sent again only with `RetryLostAnswers`, because both answers may be charged. A stream is
  not repeated once something arrived.
- `Timeout` is how long the provider may be silent, ten minutes by default; it does not bound the whole answer.
- `Logger` gets a line for each request, retry and failure, without keys, prompts or answers.

## Local and other servers

`OllamaClient` uses Ollama's own API on this machine. Set `OllamaOptions.ContextLength`: the server's default is often small, and a prompt
that does not fit is an error here, never cut silently. `KeepAlive` keeps the model loaded.

`CompatibleServer` has profiles of `OpenAi`, `OpenRouter`, `DeepSeek`, `Groq`, `Mistral`, `Vllm`, `LmStudio` and `LlamaCpp`; read the
remarks of the one you use, because only some of Groq's models are held to a schema. For any other server, start from `At` and change
what differs:

```csharp
CompatibleServer server = CompatibleServer.At("http://localhost:8080/v1") with
{
    Name = "my-server",
    StructuredOutput = StructuredOutputSupport.JsonObject,
    TopKField = "top_k",
};
using var own = new OpenAiCompatibleClient(server, apiKey: "", "my-model");
```

## Registration

```csharp
container.AddAnthropic(options =>
{
    options.ApiKey = apiKey;
    options.Model = "claude-haiku-5-5";
});
container.AddOllama(options => options.Model = "qwen3", key: "local");
container.AddChatTranslator(options => options.ProtectedText = SpaceRangerText.ProtectedText, clientKey: "local");

var hosted = container.GetRequiredService<IChatClient>();
var local = container.GetRequiredKeyedService<IChatClient>("local");
```

One instance is registered as the client and as each interface it has. Without `Logger`, it takes one from the registered
`ISimpleLoggerFactory`.

## NativeAOT

The module publishes natively. The types of answers and arguments come from a `JsonSerializerContext`, as in the samples.

## Limits

- Not there: batches, uploading files to a provider, tools that run at the provider, conversations stored there (OpenAI and Google are
  asked not to store), pictures or sound as an answer, and saving a conversation to a file.
- A response may have 64 MiB (`MaxResponseBytes`).
- No table of models, prices or abilities: what a model refuses, its provider says.
