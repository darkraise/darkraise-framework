# Language models

The rules of `Darkraise.Llm` and how to change it. How to use it, what each provider does with an option, and which providers were
ever called: `src/Darkraise/Llm/README.md`. While you build, `tools/net-check.sh Llm` is the check.

## Folders

| Folder | Holds | May name, beside .NET |
| --- | --- | --- |
| `Llm` | the neutral types, `ChatSession`, typed answers, `ChatRequests`, `ToolCallIds`, `JsonText` | `Schemas` |
| `Schemas` | a C# type to JSON Schema, and the check of an answer against it | `Llm` |
| `Http` | the path of a call, retries, errors, limits, what the clients share | `Llm`, `Net`, `Logging`, `DependencyInjection` |
| `Anthropic`, `OpenAi`, `OpenAiCompatible`, `Gemini`, `Ollama` | one client each | the same and `Http`, never each other |

`ChatTranslator` is in `src/Darkraise/Translation`, which names `Llm` and no provider. `LlmLayeringTests` holds all this. Neither `Llm` nor
`Schemas` may need `Net`, because `Inference/LocalChatClient` is a client without a network: the build with `-p:WithoutNet=true` leaves the six
other folders out. No await comes back to the caller's thread: `.editorconfig` makes CA2007 an error (`LlmAwaitTests`).

## What every `IChatClient` keeps

1. A stream ends with exactly one `ChatUpdate.Response`, after a failure too. `CompleteAsync` gives that same response. On success the
   `Text` updates joined are `Response.Text`.
2. Thrown are only the caller's cancellation, `ObjectDisposedException`, and `ArgumentException` of `ChatRequests.Validate` for a request
   that is wrong whatever the provider. All else is an `LlmError`.
3. An option that only tunes the answer and has no place in the API is left out with a sentence in `Warnings`. One that changes
   what the answer means is `Unsupported`, and nothing is sent. What depends on the model is sent, and the provider refuses it.
   There is no table of models.
4. `ChatMessage.Native` in the client's own `Format` goes back as it came, and `Parts` are not looked at. In any other form the parts are
   written, without the reasoning.
5. The ids of tool calls go through `ToolCallIds`; those of a native message and of its results stay.
6. An answer that is not finished is never a success, and neither is a refusal: no text of a refusal may land in a translation.
7. `TokenUsage` counts alike everywhere: input with the cached part, output with the reasoning.
8. The key is in one header, and in no log, error, body or exception (`SecretsTests`, for each client). Prompts and answers are never logged.

## The path of a call

`ChatPipeline` checks the request, lets the `IChatCodec` write the body, merges `ExtraBody` last, and sends it with
`LlmTransport`. The `IStreamAssembler` gives the updates and **rebuilds the object that the provider gives without
streaming**; `codec.Read` turns that object into the response. So a streamed and a whole answer cannot differ. `CompleteAsync` streams
on the wire too, but where the codec's `CanStream` says no.

- JSON from outside is read through `JsonText` alone: a member that stands twice, a lone surrogate and a number of the wrong
  kind are then a `JsonException` and nothing else. An unknown event, block, field or value is kept in `Native` or skipped, never an error.
- Pieces of a stream are collected in a `StringBuilder`, not appended to a JSON string.
- `ErrorReader` knows the error codes of all providers; the finest code that it knows decides, then the status.
- `RetryBudget` decides on retries, not the `RetryPolicy` of `Net`: a spent budget and a busy minute are both a 429 and differ in the body.
- `JsonSchemas` refuses with an `ArgumentException` what some provider would refuse, so that a type fails when the tool is made. The check
  of an answer is needed even with a strict schema: the deserializer fills a missing member with null.

## Adding

**A compatible server** is a profile in `CompatibleServer`: data alone. A server that needs code gets a new property there that says
what differs, not a comparison of its name. The `Name` is in the `Format` of its messages, so it does not change afterwards.

**A provider** is a folder with the client, its options, its registration (through `ClientRegistration`), codec and assembler. It also needs:
the folder in `Darkraise.csproj` (`WithoutNet`), `tests/Darkraise.Net.Dev`, `tools/module-check.sh`, `tools/net-check.sh` and
`tools/tests/test_remote_check.py`; a line in `LlmLayeringTests`; its codes in `ErrorReader`; a check in
`tests/Darkraise.AotTests/Modules/LlmChecks.cs`, which raises the number of checks; a place in the fuzz target `llm-stream`; and its columns
in the README.

**An option** needs a line in every codec: sent, warned of or refused.

## Tests

- They are in `tests/Darkraise.Core.Tests/Llm`, a folder for each provider, and call no provider and read no key.
- `<Provider>Fixtures.cs` holds what the provider sends, as raw strings. The name of the class says where they are from: the
  documentation (`Doc`, `Official`), or put together from the documented schema (`Composed`, `Constructed`).
- `ScriptedChatClient` stands in for a client, `ScriptedProvider` for a provider's HTTP, and `HttpSite` is a real connection.
  `ScriptedProvider` runs on `ManualClock`: no test waits for a retry.
- A stream is read whole and in pieces of a few bytes, and cut before its end mark.
- The README's C# samples are the marked pieces of `LlmDocumentationTests.cs`, in their order: change both.
- The README says which providers were called for real. Whoever calls another one changes that section.
