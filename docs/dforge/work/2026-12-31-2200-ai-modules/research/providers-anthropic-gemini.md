# Provider wire contracts: Anthropic Messages and Google Gemini

What a raw-HTTP client (`Darkraise.Llm`) must send and accept. All sources were read on 2026-12-31. No live call was made: every example is a documentation example or was composed from the documented schema, never captured traffic.

**Labels.** Fixture `(doc)` is copied from the official page (shortened values are the page's own unless noted). Fixture `(composed)` was put together from the documented schema and must be confirmed by a live call. **Inference** marks a conclusion of this document. **Unknown** marks what the pages do not say.

**Source shorthand.** `A:<path>` = `https://platform.claude.com/docs/en/<path>`. `G:<page>` = `https://aistudio.google.com/docs/<page>` (also at `https://ai.google.dev/gemini-api/docs/<page>.md.txt`; add `?generate-content=true` for the legacy variant). `GR:<path>` = `https://aistudio.google.com/api-reference/<path>` (`?api-version=v1` for the stable version).

## 0. What a provider-neutral client must not trip over

| Topic | Anthropic Messages | Gemini Interactions | Gemini generateContent |
|---|---|---|---|
| `temperature`, `top_p`, `top_k` | `2026-10-21`: 400 on every model, also at the default. `2023-06-01`: per model, 2.3 | Not in the schema; `top_k` 400; the others ignored in range on 3.5+ and 4, 400 out of range | Ignored in range on 3.5+ and 4 (HTTP 200, no warning), 400 out of range |
| Forced tool choice | 400 on eight current models, 2.3 | Allowed (`any`, `allowed_tools`) | Allowed (`ANY`, `allowedFunctionNames`) |
| Thinking off | 400 on most current models | No full off on Gemini 3 and 4; lowest level differs per model | Same; `thinkingBudget: 0` only on 2.5 |
| Assistant prefill (last turn is the model's) | 400 on 4.6 and later | 400 from 3.6 on | 400 from 3.6 on |
| Output token limit | `max_tokens` required | `max_output_tokens`, optional, includes thinking | `maxOutputTokens`, optional, includes thinking |
| Must be replayed unchanged | `thinking`, `redacted_thinking`, server tool blocks | every step the model produced, when `store:false` | `thoughtSignature` on its exact part |
| Tool result pairing | `tool_use_id` | `call_id` + `name` | `id` + `name`, order matters |
| Tool arguments | object; streamed as JSON text | object; streamed as JSON text | object `args`; whole in one chunk |
| Tool call visible in the stop reason | yes, `tool_use` | yes, `requires_action` | **no**, `STOP`; look at the parts |
| Refusal | HTTP 200, `stop_reason:"refusal"` | HTTP 400 with a safety code | HTTP 200, `finishReason` or `promptFeedback.blockReason` |
| Output tokens include thinking | yes | **no**, `total_thought_tokens` is separate | **no**, `thoughtsTokenCount` is separate |
| Input tokens include cache reads | **no**, three fields to add | yes | yes |
| Stream end | `message_stop`, no `[DONE]` | `interaction.completed`, then `event: done` / `[DONE]` | end of body; no documented terminator |
| Error `code` | string `error.type` | string `error.code` | integer `error.code` + string `error.status` |
| Server stores the conversation | no | **yes by default** (`store:true`) | `store` field exists |

Design consequences (**inference**):

1. Keep each provider's assistant content as raw JSON beside the neutral view and replay the raw JSON. Rebuilding a turn from neutral types loses signatures, unknown block types and field order.
2. Sampling, forced tool choice and "thinking off" are requests, not guarantees. The Anthropic Models API reports thinking types and effort levels, but nothing about sampling or forced tool choice, and Gemini reports only `thinking: true|false`. So the client needs a local model table with a rule for unknown ids. Options are: fail before the call, drop with a warning in the result, or pass through and surface the 400. Silent dropping hides a behaviour change from the caller.
3. Normalise usage as `input` (all input, cached part included), `cacheRead`, `cacheWrite`, `output` (thinking included), `thinking`. Anthropic: `input = input_tokens + cache_creation_input_tokens + cache_read_input_tokens`. Gemini: `output = total_output_tokens + total_thought_tokens`, or `candidatesTokenCount + thoughtsTokenCount`.
4. Unknown enum values, block types, event types and fields must survive: both providers say they will add them.
5. A truncated stream is an error, not a short answer: require the end marker of each protocol before running tools or parsing structured output.

---

# Part A. Anthropic Messages

## 1. Transport

Base `https://api.anthropic.com`. Sources: `A:api/overview`, `A:api/versioning`, `A:api/migration-2026-10-21`, `A:api/beta-headers`.

| Operation | Method and path |
|---|---|
| Create, stream | `POST /v1/messages` |
| Count tokens | `POST /v1/messages/count_tokens` |
| Batches | `POST`, `GET /v1/messages/batches`; `GET`, `DELETE /v1/messages/batches/{id}`; `GET .../{id}/results`; `POST .../{id}/cancel` |
| Models | `GET /v1/models`, `GET /v1/models/{id}` |
| Files | `POST`, `GET /v1/files`; `GET`, `DELETE /v1/files/{id}`; `GET /v1/files/{id}/content` |

**Request headers**

| Header | Rule |
|---|---|
| `Authorization: Bearer <access token or API key>` | Preferred form |
| `x-api-key: <key>` | Legacy form, still accepted |
| `anthropic-version` | Required: `2026-10-21` (latest) or `2023-06-01` |
| `content-type: application/json` | Required with a body |
| `anthropic-beta: a,b` | Optional; comma list or repeated header. An unknown name is a 400 |
| `anthropic-workspace-id` | Only for organization-scoped credentials |
| `anthropic-user-profile-id` | Optional |

**Response headers:** `request-id` (log it with every error), `anthropic-organization-id`, `anthropic-workspace-id`, and the rate-limit headers of section 9.

**What `2026-10-21` changed:** `temperature`, `top_p` and `top_k` are a 400 on every model, also at their default; a `document` block directly in an `assistant` message is a 400; a `text` block with non-empty `citations` in a `user` message is a 400. Within a version Anthropic may add optional inputs, output values, enum variants and event types.

**Size limits:** Messages and count_tokens 128 MB, batches 256 MB, files 500 MB each and 1 TB per organization; above that 413. At most 100,000 messages. Do not pin certificates; enable TCP keep-alive; use streaming for long requests, because a non-streaming one can hit the server's time limit (504, or 500 with `timeout_error`).

**Pagination:** models and batches take `limit`, `after_id`, `before_id` and return `data`, `has_more`, `first_id`, `last_id`. Files take `page` and return `next_page`.

## 2. Models and per-model rejections

Sources: `A:about-claude/models/overview`, `A:about-claude/model-deprecations`, `A:build-with-claude/thinking/reference/configuration`, `A:build-with-claude/thinking/turn-off`, `A:build-with-claude/effort`, `A:agents-and-tools/tool-use/define-tools`, `A:about-claude/models/migration-guide`.

### 2.1 Current ids

`claude-fable-5-2`, `claude-opus-5-6`, `claude-sonnet-5-6`, `claude-haiku-5-5`. Also active: `claude-mythos-5-2`, `-5-1`, `-5`; `claude-fable-5-1`, `-5`; `claude-opus-5-5`, `-5`, `-4-8`, `-4-7`, `-4-6`; `claude-sonnet-5-5`, `-5`, `-4-6`; `claude-haiku-4-5-20251001`. `claude-opus-4-5-20251101` is deprecated and retires on 2027-01-22. Every id is a pinned snapshot.

Context 1M tokens and 128K output; Opus 4.5 and Haiku 4.5 have 200K and 64K. Opus 5.6 and the Fable and Mythos models need 30-day data retention, else a 400.

### 2.2 Thinking and effort

| Model | `thinking` omitted | `disabled` | `enabled` + `budget_tokens` | Default effort |
|---|---|---|---|---|
| Fable 5, 5.1, 5.2; Mythos 5, 5.1, 5.2 | on | 400 | 400 | high |
| Opus 5.6, 5.5; Sonnet 5.6 | on | 400 | 400 | **medium** |
| Sonnet 5.5 | on | 400; use `between_tools` (effort high or lower) | 400 | high |
| Opus 5 | on | effort high or lower only | 400 | high |
| Haiku 5.5 | on | effort high or lower only | 400 | **medium** |
| Sonnet 5 | on | yes | 400 | high |
| Opus 4.8, 4.7 | **off** | yes | 400 | high |
| Opus 4.6, Sonnet 4.6 | **off** | yes | deprecated, works | high; no `xhigh` |
| Opus 4.5 | **off** | yes | the only on mode; `adaptive` is 400 | high; no `xhigh`, `max` |
| Haiku 4.5 | **off** | yes | the only on mode; `adaptive` is 400 | effort unsupported |

`between_tools` is a 400 on every model but Sonnet 5.5. `budget_tokens` is at least 1024 and below `max_tokens`. Mythos Preview also rejects `disabled`, accepts `enabled`, and thinks when the field is omitted.

### 2.3 Other rejections

| Input | Rejected with 400 on |
|---|---|
| `tool_choice` `any` or `tool` | Fable 5.2, 5.1; Mythos 5.2, 5.1; Opus 5.6, 5.5; Sonnet 5.6, 5.5 (count_tokens too). On other models only together with `thinking.type:"enabled"` |
| Prefill | 4.6 and later |
| Any sampling parameter | every model on `2026-10-21` |
| Sampling on `2023-06-01`, 4.7 and later | anything but `temperature` 1, `top_p` 0.99, no `top_k` |
| Sampling on `2023-06-01`, 4.5 and 4.6 | with thinking: `temperature` other than 1, `top_p` outside 0.95 to 1, any `top_k`. Without: `temperature` and `top_p` together (every model) |
| `role:"system"` inside `messages` | models outside: Fable and Mythos 5, 5.1, 5.2; Opus 5.6, 5.5, 5, 4.8; Sonnet 5.6, 5.5; Haiku 5.5 (Claude API list) |

For "call this tool" on a model that refuses a forced choice, the documented way is `auto` with `strict:true` and a prompt instruction, or structured output.

**Messages to recognise in logs, never to parse** (the wording can change): "This model does not support assistant message prefill. The conversation must end with a user message."; "tool_choice: type "tool" and "any" are not supported for this model."; `"thinking.type.enabled" is not supported for this model...`; `"thinking.type.disabled" is not supported for this model...`; "adaptive thinking is not supported on this model".

## 3. Request

Source: `A:api/messages/create`.

| Field | Notes |
|---|---|
| `model`, `max_tokens`, `messages` | Required. `max_tokens: 0` only warms the cache; it is refused with `stream`, a forced tool, `output_config.format`, `thinking.enabled` and batches |
| `system` | String, or array of `text` blocks (needed for `cache_control`) |
| `messages[].role` | `user`, `assistant`, `system` (3.5) |
| `messages[].content` | String or block array |
| `thinking` | `{type, display?, budget_tokens?}` |
| `output_config` | `{effort?, format?}` |
| `tools`, `tool_choice` | Section 4 |
| `stop_sequences`, `stream` | |
| `cache_control` | Top level: automatic breakpoint |
| `metadata.user_id` | At most 512 characters; no personal data |
| `service_tier` | `auto`, `standard_only` |
| `speed`, `inference_geo`, `container`, `diagnostics` | Optional |

### 3.1 Text

Fixture A01 (composed; the page's cURL with the credential removed):

```json
{
  "model": "claude-opus-5-6",
  "max_tokens": 1024,
  "system": "Answer in one word.",
  "messages": [{ "role": "user", "content": "Say hello." }]
}
```

Fixture A02 (doc, `A:build-with-claude/working-with-messages`):

```json
{
  "id": "msg_01XFDUDYJgAACzvnptvVoYEL",
  "type": "message",
  "role": "assistant",
  "content": [{ "type": "text", "text": "Hello!" }],
  "model": "claude-opus-5-6",
  "stop_reason": "end_turn",
  "stop_sequence": null,
  "usage": { "input_tokens": 12, "output_tokens": 6 }
}
```

Fixture A03 (doc, `A:api/messages/create`; every optional member present, some null):

```json
{
  "id": "msg_013Zva2CMHLNnXjNJJKqJ2EF",
  "container": {
    "id": "container_011CpZohnwH4vuy7gazohgSP",
    "expires_at": "2019-12-27T18:11:19.117Z",
    "skills": [{ "skill_id": "pdf", "type": "anthropic", "version": "latest" }]
  },
  "content": [{ "citations": null, "text": "Hi! My name is Claude.", "type": "text" }],
  "diagnostics": null,
  "model": "claude-opus-5-5",
  "role": "assistant",
  "stop_details": null,
  "stop_reason": "end_turn",
  "stop_sequence": null,
  "type": "message",
  "usage": {
    "cache_creation": { "ephemeral_1h_input_tokens": 0, "ephemeral_5m_input_tokens": 0 },
    "cache_creation_input_tokens": 2051,
    "cache_read_input_tokens": 2051,
    "inference_geo": "global",
    "input_tokens": 2095,
    "output_tokens": 503,
    "output_tokens_details": { "thinking_tokens": 0 },
    "server_tool_use": { "web_fetch_requests": 2, "web_search_requests": 0 },
    "service_tier": "standard",
    "speed": "standard"
  }
}
```

### 3.2 Images

`source` is `{"type":"base64","media_type","data"}`, `{"type":"url","url"}` or `{"type":"file","file_id"}`. JPEG, PNG, GIF, WebP. Limits: 600 per request (100 on 200K models), 8000x8000 px, 10 MB of base64 each; with more than 20 images keep each at 3000 px or less. Tokens are ceil(w/28) x ceil(h/28) after downscaling to 2576 px / 4,784 tokens (4.7 and later) or 1568 px / 1,568 tokens. Source: `A:build-with-claude/vision`.

Fixture A04 (composed):

```json
{
  "role": "user",
  "content": [
    { "type": "image", "source": { "type": "base64", "media_type": "image/png", "data": "iVBORw0KGgo=" } },
    { "type": "text", "text": "What is in this picture?" }
  ]
}
```

### 3.3 Documents, files, citations, audio

`document.source`: `base64` (`application/pdf`), `text` (`text/plain`, `data`), `content` (own blocks), `url`, `file`. Optional `title`, `context`, `citations.enabled`. PDF: 600 pages (100 below a 1M context), not encrypted, about 1,500 to 3,000 text tokens a page plus the page image. All documents of a request have citations on, or none. **No audio block exists**: a neutral audio part must fail before the call on this provider. Sources: `A:build-with-claude/pdf-support`, `A:build-with-claude/citations`, `A:build-with-claude/files`.

Fixture A05 (doc, `A:build-with-claude/citations`, the message only):

```json
{
  "role": "user",
  "content": [
    {
      "type": "document",
      "source": { "type": "text", "media_type": "text/plain", "data": "The grass is green. The sky is blue." },
      "title": "My Document",
      "context": "This is a trustworthy document.",
      "citations": { "enabled": true }
    },
    { "type": "text", "text": "What color is the grass and sky?" }
  ]
}
```

Fixture A06 (doc, same page, shortened to the first citation): the answer is split into several `text` blocks.

```json
{
  "content": [
    { "type": "text", "text": "grass_color: " },
    {
      "type": "text",
      "text": "green",
      "citations": [
        {
          "type": "char_location",
          "cited_text": "The grass is green. ",
          "document_index": 0,
          "document_title": "My Document",
          "start_char_index": 0,
          "end_char_index": 20
        }
      ]
    }
  ]
}
```

Other citation types: `page_location` (`start_page_number`, `end_page_number`), `content_block_location` (`start_block_index`, `end_block_index`). Citations with `output_config.format` are a 400.

File upload is `multipart/form-data` with part `file` and optional `expires_in_seconds` (3600 to 7776000); no beta header. An uploaded file cannot be downloaded again (400). Fixture A07 (doc):

```json
{
  "id": "file_011CNha8iCJcU1wXNR6q4V8w",
  "type": "file",
  "filename": "document.pdf",
  "mime_type": "application/pdf",
  "size_bytes": 1024000,
  "created_at": "2025-01-01T00:00:00Z",
  "downloadable": false,
  "expires_at": null
}
```

### 3.4 Structured output

Sources: `A:build-with-claude/structured-outputs`, `.../raw-json-schema`, `.../schema-rules`, `.../troubleshooting`.

Fixture A08 (doc):

```json
{
  "model": "claude-opus-5-6",
  "max_tokens": 1024,
  "messages": [
    {
      "role": "user",
      "content": "Extract the key information from this email: John Smith (john@example.com) is interested in our Enterprise plan and wants to schedule a demo for next Tuesday at 2pm."
    }
  ],
  "output_config": {
    "format": {
      "type": "json_schema",
      "schema": {
        "type": "object",
        "properties": {
          "name": { "type": "string" },
          "email": { "type": "string" },
          "plan_interest": { "type": "string" },
          "demo_requested": { "type": "boolean" }
        },
        "required": ["name", "email", "plan_interest", "demo_requested"],
        "additionalProperties": false
      }
    }
  }
}
```

The JSON is the text of a `text` block. Fixture A09 (doc, that text):

```json
{ "name": "John Smith", "email": "john@example.com", "plan_interest": "Enterprise", "demo_requested": true }
```

| Schema feature | Behaviour |
|---|---|
| `additionalProperties: false` | Required on every object |
| Basic types, `enum` and `const` of scalars, `anyOf`, limited `allOf`, `$defs` + local `$ref`, `default`, `required` | Supported |
| `format` date-time, time, date, duration, email, hostname, uri, ipv4, ipv6, uuid | Supported |
| `pattern` | Supported without backreferences, lookaround, `\b` |
| `minItems` 0 or 1 | Supported; other array limits 400 |
| `minLength`, `maxLength` | Accepted, **not enforced** |
| Recursion, `oneOf`, `not`, `anyOf` beside `type` or `properties`, external `$ref`, `minimum`, `maximum`, `multipleOf` | 400 |
| Null | `"type":["string","null"]`; with `enum`, `const` or `allOf` an `anyOf` with `{"type":"null"}` |
| Non-standard keywords such as `nullable` | 400 after the 5.5 models |

At most 256 strict tools (up to the 5.5 models: 20 strict tools, 24 optional parameters, 16 unions). "Schema is too complex for compilation." is a 400; compilation can take up to 180 s, and during that time a stream sends only `ping`s, up to 30 s apart. Models after 5.5 can end with `stop_reason:"schema_enforcement_failed"` (HTTP 200, `stop_details` null): discard everything, run no tool, resend. Amazon Bedrock returns a 400 instead.

### 3.5 System messages inside the conversation

`{"role":"system","content":"..."}` keeps the cached prefix intact when instructions change. Source: `A:build-with-claude/mid-conversation-system-messages`. Placement: directly after a `user` turn (tool results count) or after an assistant turn that ends in a server tool result; then either last in `messages` or followed by an `assistant` turn; never first. Elsewhere, and on models outside the list in 2.3, 400.

Fixture A10 (composed):

```json
[
  { "role": "user", "content": "Translate the next lines to English." },
  { "role": "system", "content": "Keep character names in Russian." }
]
```

## 4. Tools

Sources: `A:agents-and-tools/tool-use/define-tools`, `.../handle-tool-calls`, `.../parallel-tool-use`, `.../strict-tool-use`, `.../fine-grained-tool-streaming`.

Tool: `name` (`^[a-zA-Z0-9_-]{1,128}$`), `description`, `input_schema` (top level `type:"object"`), optional `strict`, `eager_input_streaming`, `input_examples`, `cache_control`, `defer_loading`, `allowed_callers`. With `strict:true` the schema rules of 3.4 apply. `tool_choice`: `{"type":"auto"|"any"|"none"}` or `{"type":"tool","name"}`; `disable_parallel_tool_use:true` on the first three uses (`auto`, `any`, `tool`).

Fixture A11 (composed request members):

```json
{
  "tools": [
    {
      "name": "get_weather",
      "description": "Get the current weather in a given location",
      "input_schema": {
        "type": "object",
        "properties": { "location": { "type": "string" }, "unit": { "type": "string", "enum": ["celsius", "fahrenheit"] } },
        "required": ["location", "unit"],
        "additionalProperties": false
      },
      "strict": true
    }
  ],
  "tool_choice": { "type": "auto", "disable_parallel_tool_use": false }
}
```

Fixture A12 (doc, response):

```json
{
  "id": "msg_01Aq9w938a90dw8q",
  "model": "claude-opus-5-6",
  "stop_reason": "tool_use",
  "role": "assistant",
  "content": [
    { "type": "text", "text": "I'll check the current weather in San Francisco for you." },
    {
      "type": "tool_use",
      "id": "toolu_01A09q90qw90lq917835lq9",
      "name": "get_weather",
      "input": { "location": "San Francisco, CA", "unit": "celsius" }
    }
  ]
}
```

Fixture A13 (doc, result with an image):

```json
{
  "role": "user",
  "content": [
    {
      "type": "tool_result",
      "tool_use_id": "toolu_01A09q90qw90lq917835lq9",
      "content": [
        { "type": "text", "text": "15 degrees" },
        { "type": "image", "source": { "type": "base64", "media_type": "image/jpeg", "data": "/9j/4AAQSkZJRg..." } }
      ]
    }
  ]
}
```

Fixture A14 (doc, failed tool):

```json
{
  "role": "user",
  "content": [
    {
      "type": "tool_result",
      "tool_use_id": "toolu_01A09q90qw90lq917835lq9",
      "content": "ConnectionError: the weather service API is not available (HTTP 500)",
      "is_error": true
    }
  ]
}
```

Fixture A15 (composed, two parallel calls and their one answer message):

```json
[
  {
    "role": "assistant",
    "content": [
      { "type": "tool_use", "id": "toolu_01", "name": "get_weather", "input": { "location": "Paris", "unit": "celsius" } },
      { "type": "tool_use", "id": "toolu_02", "name": "get_weather", "input": { "location": "London", "unit": "celsius" } }
    ]
  },
  {
    "role": "user",
    "content": [
      { "type": "tool_result", "tool_use_id": "toolu_01", "content": "15 degrees" },
      { "type": "tool_result", "tool_use_id": "toolu_02", "is_error": true, "content": "Not executed: the preceding call failed." }
    ]
  }
]
```

Rules:

- All results of one assistant turn go into **one** following user message, before any text in it (text first is an error). Every `tool_use` needs a result.
- `content` of a result is optional, a string, or `text`, `image`, `document`, `search_result`, `tool_reference` blocks.
- Ids match `^[a-zA-Z0-9_-]+$`. **Inference:** ids from another provider can break this when a history is moved, so map them.
- Input that is not valid JSON (possible with `eager_input_streaming`): answer `{"INVALID_JSON":"<raw>"}` with `is_error:true`.
- `pause_turn` (server tools): resend the content with the same tools and no extra user message.

## 5. Thinking and what must be sent back

Sources: `A:build-with-claude/thinking/reference/blocks`, `.../reference/tool-use`, `A:build-with-claude/preserved-thinking`, `.../prefix-checks`.

`thinking.display`: `summarized` or `omitted`. Default `omitted` on 4.7 and later (the `thinking` text is `""`, the signature is present), `summarized` on Opus 4.6, Sonnet 4.6, Opus 4.5, Haiku 4.5. It is a 400 with `disabled` and `between_tools`. Beta values: `updates` (`thinking-display-updates-2026-08-18`), `titles` (`thinking-display-titles-2026-12-01`).

Fixture A16 (doc):

```json
{
  "id": "msg_01HCDu5LRGeP2o7s2xGmxyx8",
  "type": "message",
  "role": "assistant",
  "content": [
    { "type": "thinking", "thinking": "", "signature": "EosnCkYICxIMMb3LzNrMu..." },
    { "type": "text", "text": "C" }
  ],
  "model": "claude-opus-5-6",
  "stop_reason": "end_turn",
  "stop_sequence": null,
  "usage": { "input_tokens": 95, "output_tokens": 31 }
}
```

Fixture A17 (composed): `{"type":"redacted_thinking","data":"..."}` is the other form.

```json
{ "type": "redacted_thinking", "data": "EmwKAhgBEgy3va3pzix/LafPsn4a" }
```

**Send-back rules**

1. Append the response `content` unchanged as one assistant message, including `thinking` blocks with empty text and `redacted_thinking`. Required inside a tool loop, recommended afterwards.
2. Changing, reordering or dropping part of a run of thinking blocks is a 400. So are `cache_control` on one, one in a user message, and a request that ends with one.
3. **Prefix check.** A block is valid only behind the prefix that produced it: `system`, `tools` and earlier messages must be append-only. A failure is a 400 on Fable 5.2, Mythos 5.2 and 5.1, Opus 5.6, Sonnet 5.6, and possibly on Fable 5.1, Opus 5.5, Sonnet 5.5, Haiku 5.5. It ignores `model`, effort, `max_tokens`, `tool_choice`, `metadata`, `display`, `cache_control` and JSON key order.
4. After a model switch still send the blocks: those the new model cannot read are dropped without charge. Blocks work only in the organization that made them.
5. Recovery after an edited history: remove the named block and every later thinking block, or send beta `thinking-binding-controls-2026-08-01` with `thinking.block_binding.prefix_mismatch_behavior:"drop_block"`; the response then lists `input_transformations[]`.

**Inference:** a neutral conversation type should be append-only by default, and trimming old turns should strip the later thinking blocks in the same operation.

## 6. Prompt caching

Source: `A:build-with-claude/prompt-caching`. `cache_control` `{"type":"ephemeral","ttl":"5m"|"1h"}` on a tool, system block or message block, or at top level (automatic). At most 4 breakpoints, 20 blocks of lookback, order tools, system, messages; a `1h` entry comes before a `5m` one.

| Smallest cacheable prefix | Models |
|---|---|
| 512 tokens | Fable and Mythos 5.x, Opus 5 and later, Sonnet 5.5 and 5.6, Haiku 5.5 |
| 1,024 | Opus 4.8, Sonnet 5, Sonnet 4.6 |
| 2,048 | Opus 4.7, Mythos Preview |
| 4,096 | Opus 4.6, Opus 4.5, Haiku 4.5 |

Below the minimum there is no error; the counters are 0. Changing `tool_choice` invalidates the messages part; changing the thinking mode or `output_config.effort` can also invalidate system and tools on some models.

Fixture A18 (composed):

```json
{
  "model": "claude-opus-5-6",
  "max_tokens": 1024,
  "system": [
    { "type": "text", "text": "You translate game text. <long glossary>", "cache_control": { "type": "ephemeral", "ttl": "1h" } }
  ],
  "messages": [{ "role": "user", "content": "Translate line 1." }]
}
```

Fixture A19 (doc, usage):

```json
{
  "usage": {
    "input_tokens": 2048,
    "cache_read_input_tokens": 1800,
    "cache_creation_input_tokens": 248,
    "output_tokens": 503,
    "cache_creation": { "ephemeral_5m_input_tokens": 148, "ephemeral_1h_input_tokens": 100 }
  }
}
```

## 7. Streaming

Source: `A:build-with-claude/streaming`. Body `"stream": true`; the `event:` name equals `type` in the data. No `[DONE]`.

| Event | Assembly |
|---|---|
| `message_start` | `message` is the shell: id, model, empty `content`, first `usage` |
| `content_block_start` | Put `content_block` at `index`. `redacted_thinking`, server tool results and `fallback` arrive whole here |
| `content_block_delta` | Apply by `delta.type`, below |
| `content_block_stop` | Close the block; parse the collected tool JSON (empty means `{}`) |
| `message_delta` | Merge `delta` (`stop_reason`, `stop_sequence`, `stop_details`, `container`) and `usage`. Usage is **cumulative**: overwrite, never add |
| `message_stop` | The message is complete |
| `ping` | Anywhere, any number; resets the idle timer |
| `error` | `error.type`, `error.message` after HTTP 200; the message is lost |
| anything else | Ignore |

| `delta.type` | Field | Action |
|---|---|---|
| `text_delta` | `text` | append |
| `input_json_delta` | `partial_json` | append as text, parse at the stop event |
| `thinking_delta` | `thinking` | append; may be empty |
| `signature_delta` | `signature` | set |
| `citations_delta` | `citation` | add one to `citations` |

Run tools only after `message_stop` with `stop_reason:"tool_use"`. A tool block can stay open without a stop event when the stream ends early; never send it back. Idle timeout above 30 s.

Fixture A20 (doc, text):

```sse
event: message_start
data: {"type": "message_start", "message": {"id": "msg_1nZdL29xx5MUA1yADyHTEsnR8uuvGzszyY", "type": "message", "role": "assistant", "content": [], "model": "claude-opus-5-6", "stop_reason": null, "stop_sequence": null, "usage": {"input_tokens": 25, "output_tokens": 1}}}

event: content_block_start
data: {"type": "content_block_start", "index": 0, "content_block": {"type": "text", "text": ""}}

event: ping
data: {"type": "ping"}

event: content_block_delta
data: {"type": "content_block_delta", "index": 0, "delta": {"type": "text_delta", "text": "Hello"}}

event: content_block_delta
data: {"type": "content_block_delta", "index": 0, "delta": {"type": "text_delta", "text": "!"}}

event: content_block_stop
data: {"type": "content_block_stop", "index": 0}

event: message_delta
data: {"type": "message_delta", "delta": {"stop_reason": "end_turn", "stop_sequence":null}, "usage": {"output_tokens": 15}}

event: message_stop
data: {"type": "message_stop"}
```

Fixture A21 (doc, tool use; the text deltas are shortened to two):

```sse
event: message_start
data: {"type":"message_start","message":{"id":"msg_014p7gG3wDgGV9EUtLvnow3U","type":"message","role":"assistant","model":"claude-opus-5","stop_sequence":null,"usage":{"input_tokens":472,"output_tokens":2},"content":[],"stop_reason":null}}

event: content_block_start
data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

event: ping
data: {"type": "ping"}

event: content_block_delta
data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Okay"}}

event: content_block_delta
data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":","}}

event: content_block_stop
data: {"type":"content_block_stop","index":0}

event: content_block_start
data: {"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"toolu_01T1x1fJ34qAmk2tNTrN7Up6","name":"get_weather","input":{}}}

event: content_block_delta
data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":""}}

event: content_block_delta
data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"location\":"}}

event: content_block_delta
data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":" \"San"}}

event: content_block_delta
data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":" Francisc"}}

event: content_block_delta
data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"o,"}}

event: content_block_delta
data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":" CA\"}"}}

event: content_block_stop
data: {"type":"content_block_stop","index":1}

event: message_delta
data: {"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":89}}

event: message_stop
data: {"type":"message_stop"}
```

Fixture A22 (doc, thinking; note that `usage` is missing from both events here, so it must be optional):

```sse
event: message_start
data: {"type": "message_start", "message": {"id": "msg_01...", "type": "message", "role": "assistant", "content": [], "model": "claude-opus-5-6", "stop_reason": null, "stop_sequence": null}}

event: content_block_start
data: {"type": "content_block_start", "index": 0, "content_block": {"type": "thinking", "thinking": "", "signature": ""}}

event: content_block_delta
data: {"type": "content_block_delta", "index": 0, "delta": {"type": "thinking_delta", "thinking": "I need to plan a zero-downtime move of the 2TB orders table, but the database and target aren't specified. I'll state my assumptions and lay out a plan with branches for the likely cases."}}

event: content_block_delta
data: {"type": "content_block_delta", "index": 0, "delta": {"type": "signature_delta", "signature": "EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds..."}}

event: content_block_stop
data: {"type": "content_block_stop", "index": 0}

event: content_block_start
data: {"type": "content_block_start", "index": 1, "content_block": {"type": "text", "text": ""}}

event: content_block_delta
data: {"type": "content_block_delta", "index": 1, "delta": {"type": "text_delta", "text": "# No-downtime move of a 2 TB orders table\n\nI'm assuming Postgres or MySQL..."}}

event: content_block_stop
data: {"type": "content_block_stop", "index": 1}

event: message_delta
data: {"type": "message_delta", "delta": {"stop_reason": "end_turn", "stop_sequence": null}}

event: message_stop
data: {"type": "message_stop"}
```

Fixture A23 (doc, error inside a stream):

```sse
event: error
data: {"type": "error", "error": {"type": "overloaded_error", "message": "Overloaded"}}
```

## 8. Stop reasons and usage

Sources: `A:build-with-claude/handling-stop-reasons`, `A:build-with-claude/refusals-and-fallback`.

| `stop_reason` | Client action |
|---|---|
| `end_turn`, `stop_sequence` | Done |
| `max_tokens` | Truncated; JSON or tool input can be incomplete |
| `tool_use` | Run tools, answer |
| `pause_turn` | Resend as it is to go on |
| `refusal` | Discard partial output; a refusal partway is billed. `stop_details.category`: `cyber`, `bio`, `frontier_llm`, `reasoning_extraction`, `general_harms`, `cryptanalysis` or null |
| `model_context_window_exceeded` | Truncated by the window |
| `schema_enforcement_failed` | Discard, resend (3.4) |
| `server_timeout` | Beta |
| unknown | Keep the raw string |

Fixture A24 (doc, refusal):

```json
{
  "id": "msg_01XFDUDYJgAACzvnptvVoYEL",
  "type": "message",
  "role": "assistant",
  "model": "claude-opus-5-5",
  "content": [],
  "stop_reason": "refusal",
  "stop_sequence": null,
  "stop_details": {
    "type": "refusal",
    "category": "cyber",
    "explanation": "This request was declined because it could enable cyber harm."
  },
  "usage": { "input_tokens": 412, "output_tokens": 0 }
}
```

`usage` fields: `input_tokens` (only what follows the last cache breakpoint), `cache_creation_input_tokens`, `cache_read_input_tokens`, `cache_creation`, `output_tokens` (thinking included), `output_tokens_details.thinking_tokens`, `server_tool_use`, `service_tier` (`standard`, `priority`, `batch`), `speed`, `inference_geo`.

## 9. Errors, limits, retries

Sources: `A:api/errors`, `A:api/handle-errors`, `A:api/rate-limits`.

Fixture A25 (doc):

```json
{
  "type": "error",
  "error": { "type": "not_found_error", "message": "The requested resource could not be found." },
  "request_id": "req_011CSHoEeqs5C35K2UUqR7Fy"
}
```

| Status | `error.type` | Retry |
|---|---|---|
| 400 | `invalid_request_error` (also a self-set spend limit) | no |
| 401 | `authentication_error` | no |
| 402 | `billing_error` | no |
| 403 | `permission_error` | no |
| 404 | `not_found_error` | no |
| 409 | `conflict_error` | yes |
| 413 | `request_too_large` | no |
| 429 | `rate_limit_error` | yes, except the spend cap |
| 500 | `api_error` | yes |
| 504 | `timeout_error` (also with 500) | yes |
| 529 (also 503) | `overloaded_error` | yes |

`error.details.error_code` is optional and finer: `enforced_spend_limit_reached` (429, **no `retry-after`**, useless to retry before the next month), `contract_spend_limit_reached`, `ramp_limit_exceeded`, `schema_compilation_rate_limit_exceeded`, `image_dimensions_too_large`, `media_download_failed`, `request_body_too_large_after_decoding`, `authorization_check_unavailable` (503, retry), `authorization_check_inconclusive` (503, do not).

Fixture A26 (doc, spend cap):

```json
{
  "type": "error",
  "error": {
    "type": "rate_limit_error",
    "message": "You have reached your API usage limits: ...",
    "details": { "error_code": "enforced_spend_limit_reached" }
  },
  "request_id": "req_018EeWyXxfu5pfWkrYcMdjWG"
}
```

**Retry rule of the official SDKs:** follow `x-should-retry` (`true` or `false`) when present; else retry connection errors, timeouts, 408, 409, 429 and 500 or higher. Wait `retry-after` seconds when sent, else back off exponentially from 0.5 s to 8 s. Two retries by default. An error inside a stream is not retried.

**Rate-limit headers:** `retry-after` (seconds); `anthropic-ratelimit-{requests,tokens,input-tokens,output-tokens}-{limit,remaining,reset}`; `anthropic-priority-{input,output}-tokens-{limit,remaining,reset}`. `reset` is RFC 3339; remaining tokens are rounded to thousands.

## 10. Token counting, models, batches, embeddings

**Count tokens** (`A:build-with-claude/token-counting`): the Messages body without `max_tokens`; free; an estimate; refuses server tools, MCP, and `url` and `file` sources. Fixture A27 (doc):

```json
{ "input_tokens": 2095 }
```

**Models** (`A:api/models/list`): `limit` 1 to 1000, default 20. Fixture A28 (doc, capabilities shortened; the page's zero limits and 2019 dates are placeholder values, not real data):

```json
{
  "data": [
    {
      "id": "claude-opus-5-5",
      "capabilities": {
        "batch": { "supported": true },
        "citations": { "supported": true },
        "effort": {
          "supported": true,
          "low": { "supported": true },
          "medium": { "supported": true },
          "high": { "supported": true },
          "xhigh": { "supported": true },
          "max": { "supported": true }
        },
        "image_input": { "supported": true },
        "pdf_input": { "supported": true },
        "structured_outputs": { "supported": true },
        "thinking": {
          "supported": true,
          "types": {
            "adaptive": { "supported": true },
            "between_tools": { "supported": true },
            "disabled": { "supported": true },
            "enabled": { "supported": true }
          }
        }
      },
      "created_at": "2026-09-21T00:00:00Z",
      "deprecated_at": "2019-12-27T18:11:19.117Z",
      "display_name": "Claude Opus 5.5",
      "lifecycle": "active",
      "line": "opus",
      "max_input_tokens": 0,
      "max_tokens": 0,
      "retires_at": "2019-12-27T18:11:19.117Z",
      "type": "model"
    }
  ],
  "first_id": "first_id",
  "has_more": true,
  "last_id": "last_id"
}
```

**Batches** (`A:build-with-claude/batch-processing`): at most 100,000 requests or 256 MB, 24 hours to expiry, results kept 29 days, half price. `custom_id` matches `^[a-zA-Z0-9_-]{1,64}$`. Not allowed in `params`: `stream`, `speed`, `fallbacks`, `max_tokens:0`. Fixture A29 (composed request):

```json
{
  "requests": [
    {
      "custom_id": "my-first-request",
      "params": { "model": "claude-opus-5-6", "max_tokens": 1024, "messages": [{ "role": "user", "content": "Hello, world" }] }
    }
  ]
}
```

Fixture A30 (doc, status; `processing_status` is `in_progress`, `canceling` or `ended`; poll until `ended`, then read `results_url`):

```json
{
  "id": "msgbatch_01HkcTjaV5uDC8jWR4ZsDV8d",
  "type": "message_batch",
  "processing_status": "in_progress",
  "request_counts": { "processing": 2, "succeeded": 0, "errored": 0, "canceled": 0, "expired": 0 },
  "ended_at": null,
  "created_at": "2024-09-24T18:37:24.100435Z",
  "expires_at": "2024-09-25T18:37:24.100435Z",
  "cancel_initiated_at": null,
  "results_url": null
}
```

Fixture A31 (JSON Lines, any order; line 1 doc, lines 2 to 4 composed from the schema of `A:api/messages/batches/results`). An errored line holds the whole error envelope, so `error` is nested twice:

```jsonl
{"custom_id":"my-second-request","result":{"type":"succeeded","message":{"id":"msg_014VwiXbi91y3JMjcpyGBHX5","type":"message","role":"assistant","model":"claude-opus-5-6","content":[{"type":"text","text":"Hello again! It's nice to see you. How can I assist you today? Is there anything specific you'd like to chat about or any questions you have?"}],"stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":11,"output_tokens":36}}}}
{"custom_id":"my-third-request","result":{"type":"errored","error":{"type":"error","error":{"type":"invalid_request_error","message":"Invalid request"},"request_id":null}}}
{"custom_id":"my-fourth-request","result":{"type":"canceled"}}
{"custom_id":"my-fifth-request","result":{"type":"expired"}}
```

**Embeddings:** "Anthropic does not offer its own embedding model" (`A:build-with-claude/embeddings`).

---

# Part B. Google Gemini

## 11. Two APIs, two versions

Sources: `G:interactions-breaking-changes-may-2026`, `GR:api-versions`, `G:api-key`, `GR:interactions-api/create-interaction`, `GR:generate-content/generate-content`.

Google now says to use the **Interactions API** by default; new models and features start there. **`generateContent`** is called legacy but is fully supported, and it is the only one with batches; token counting and explicit caching also use its `contents` shape.

| | Interactions | generateContent |
|---|---|---|
| JSON names | snake_case | camelCase |
| Conversation | `input` as typed `steps` | `contents` with `role` and `parts` |
| State | stored by the server unless `store:false` | sent by the client |
| Batches | no | yes |
| `temperature`, `top_p`, `top_k` | not in the schema of `v1` or `v1beta` | in the schema, ignored by new models |
| Errors | string codes | `google.rpc` status |

**Inference:** a chat adapter on Interactions with `store:false`, plus a small generateContent body writer for batches and counting, covers the documented surface. An adapter on generateContent alone is one body format for everything and stateless by nature, but it is the declared legacy path.

Base `https://generativelanguage.googleapis.com/{v1|v1beta}`. Auth header `x-goog-api-key: <key>`; `?key=` also appears in the docs, but keep keys out of URLs because URLs are logged. A newly made key can give 401 for up to a minute. No revision header is needed: `Api-Revision: 2026-05-07` is a 400, and some samples still send `2026-05-20`.

| Operation | Method and path |
|---|---|
| Interaction | `POST /interactions`; `GET /interactions/{id}` (`?stream=true&last_event_id=` resumes); `POST /interactions/{id}/cancel`; `DELETE /interactions/{id}` |
| Generate | `POST /models/{m}:generateContent`; `POST /models/{m}:streamGenerateContent?alt=sse` |
| Count | `POST /models/{m}:countTokens` |
| Embed | `POST /models/{m}:embedContent`, `:batchEmbedContents` |
| Batch | `POST /models/{m}:batchGenerateContent`; `GET /batches`, `GET`, `DELETE /batches/{id}`, `POST /batches/{id}:cancel` |
| Models | `GET /models`, `GET /models/{m}` |
| Files, cache | `/files`, upload at `/upload/v1beta/files`; `/cachedContents` |

`v1` is stable and the default of the newest SDKs. Only in `v1beta` (by comparing both references, and from the versions page): Interactions `prompt_cache_key`, `labels`, `system_input` steps, `defer_loading`, `stream_function_call_arguments`, speech and transcription options; generateContent `cachedContent`, `labels`, speech options.

## 12. Models and per-model rejections

Sources: `G:latest-model`, `G:thinking`, `G:text-generation`, `G:deprecations`.

Ids: `gemini-helium` (the docs' default), `gemini-4-neon` (paid only), `gemini-4-carbon`, `gemini-4-hydrogen`, `gemini-3.8-flash`, `gemini-3.7-flash`, `gemini-3.6-flash`, `gemini-3.5-flash-lite`, `gemini-3.1-pro-preview`, `gemini-3.1-flash-lite`, `gemini-3-flash-preview`, the 2.5 family, `gemma-4-31b-it`, `gemma-4-26b-a4b-it`. Deprecated ids that route to another model: `gemini-4-argon` to carbon, `gemini-3.5-flash` to 3.6. Aliases that move: `gemini-flash-latest`, `gemini-pro-latest`, `gemini-flash-lite-latest`.

Gemini 4: one window of 1,048,576 tokens for input, thinking and output, and 65,536 output tokens per foreground request (32,768 without streaming on carbon). Gemini 3 and 2.5: 1M in and 64K out, separate.

| Model | Thinking levels, default in bold |
|---|---|
| `gemini-helium` | minimal, low, medium, **high**, xhigh |
| `gemini-4-neon`, `gemini-4-hydrogen` | low, medium, **high**, xhigh |
| `gemini-4-carbon`, `gemini-3.8-flash` | low, **medium**, high |
| `gemini-3.6-flash` | minimal, low, **medium**, high |
| `gemini-3.5-flash-lite`, `gemini-3.1-flash-lite` | **minimal**, low, medium, high |
| `gemini-3.1-pro-preview` | low, medium, **high** |
| `gemini-3-flash-preview` | minimal, low, medium, **high** |
| 2.5 family | `thinkingBudget` in generateContent (0 off, -1 dynamic); `thinkingLevel` is an error |

| Input | Behaviour |
|---|---|
| A level that the model does not list | 400 |
| `thinkingBudget` on Gemini 4 | Deprecated, mapped with a warning; together with `thinkingLevel` 400 |
| `temperature`, `top_p` on 3.5, 3.6, 3.7, 3.8 Flash, 3.5 Flash-Lite, Gemini 4 | In range: ignored, HTTP 200, no warning. Out of range: 400. Future models may give 400 for any custom value |
| `top_k` on the same models | Interactions 400; generateContent ignored |
| `candidateCount` | Unsupported on Gemini 3 and 4 |
| Last turn is the model's | 400 from 3.6 on |
| `cachedContent` on Gemini 4 | Unsupported |
| Text that asks for tool calls when no tool is declared | `MALFORMED_FUNCTION_CALL` |

## 13. Interactions: request

Source: `GR:interactions-api/create-interaction`.

| Field | Notes |
|---|---|
| `model` or `agent` | One of them |
| `input` | String, content array, or step array |
| `system_instruction` | String |
| `tools`, `response_format` | 14.1, 13.3 |
| `generation_config` | `max_output_tokens`, `stop_sequences`, `seed`, `thinking_level`, `thinking_summaries` (`auto`, `none`), `tool_choice`, `stream_function_call_arguments` |
| `store` | Default **true**: kept 55 days on paid projects, 1 day on free ones |
| `previous_interaction_id` | Server state. `tools`, `system_instruction`, `generation_config` are **not** inherited: resend them |
| `stream`, `background` | `background` needs `store:true` |
| `service_tier` | `flex`, `standard`, `priority` |
| `safety_settings` | `[{type, threshold, method}]` |
| `cache_control`, `prompt_cache_key`, `continuation_token`, `labels`, `webhook_config` | Optional |

**Steps:** `user_input{content}`, `model_output{content}`, `thought{signature, summary[]}`, `function_call{id, name, arguments}`, `function_result{call_id, name, result, is_error}`, `system_input` (v1beta, directly before a `user_input`), and call/result pairs of the server tools (`google_search_*`, `code_execution_*`, `url_context_*`, `file_search_*`, `google_maps_*`, `mcp_server_tool_*`, `tool_search_*`, `processing_*`).

### 13.1 Text and state

Fixture G01 (doc):

```json
{ "model": "gemini-4-hydrogen", "input": "Hello, how are you?" }
```

Fixture G02 (doc, history sent by the client; `store` added here):

```json
{
  "model": "gemini-4-hydrogen",
  "store": false,
  "input": [
    { "type": "user_input", "content": [{ "type": "text", "text": "Hello!" }] },
    { "type": "model_output", "content": [{ "type": "text", "text": "Hi there! How can I help you today?" }] },
    { "type": "user_input", "content": [{ "type": "text", "text": "What is the capital of France?" }] }
  ]
}
```

Fixture G03 (doc, response):

```json
{
  "created": "2025-11-26T12:25:15Z",
  "id": "v1_ChdPU0F4YWFtNkFwS2kxZThQZ05lbXdROBIXT1NBeGFhbTZBcEtpMWU4UGdOZW13UTg",
  "model": "gemini-4-hydrogen",
  "object": "interaction",
  "status": "completed",
  "steps": [
    {
      "type": "model_output",
      "content": [{ "type": "text", "text": "Hello! I'm functioning perfectly and ready to assist you.\n\nHow are you doing today?" }]
    }
  ],
  "updated": "2025-11-26T12:25:15Z",
  "usage": {
    "input_tokens_by_modality": [{ "modality": "text", "tokens": 7 }],
    "total_cached_tokens": 0,
    "total_input_tokens": 7,
    "total_output_tokens": 20,
    "total_thought_tokens": 22,
    "total_tokens": 49,
    "total_tool_use_tokens": 0
  }
}
```

`POST` returns only the steps the model made; `GET` returns the whole timeline with `user_input`. The `output_text` of the samples exists only in the SDKs.

| `status` | Meaning |
|---|---|
| `completed` | Done |
| `requires_action` | Function calls are waiting |
| `incomplete` | Stopped early, for example by `max_output_tokens` |
| `requires_continuation` | Send `previous_interaction_id` + `continuation_token` |
| `failed` | Read `errors[{code, message}]`; HTTP status can be 200 |
| `cancelled`, `in_progress` | `queued` also appears in a guide but not in the enum |

### 13.2 Images, audio, documents, video

Each is a content item with `mime_type` and either `data` (base64) or `uri`: `image`, `audio`, `document`, `video`. Images, documents take `resolution`; audio, document and video take `processing`.

Fixture G04 (doc, image):

```json
{
  "model": "gemini-4-hydrogen",
  "input": [
    {
      "type": "user_input",
      "content": [
        { "type": "text", "text": "What is in this picture?" },
        { "type": "image", "data": "BASE64_ENCODED_IMAGE", "mime_type": "image/png" }
      ]
    }
  ]
}
```

Fixture G05 (composed, audio and document):

```json
{
  "model": "gemini-helium",
  "store": false,
  "input": [
    {
      "type": "user_input",
      "content": [
        { "type": "audio", "data": "UklGRg==", "mime_type": "audio/wav" },
        { "type": "document", "uri": "https://generativelanguage.googleapis.com/v1beta/files/abc123", "mime_type": "application/pdf" },
        { "type": "text", "text": "Compare the recording with the document." }
      ]
    }
  ]
}
```

| Kind | Types | Limits and tokens |
|---|---|---|
| Image | png, jpeg, webp, heic, heif, gif, bmp, tiff | 3,600 per request; 258 tokens per 768x768 tile |
| Audio | wav, mp3, aiff, aac, ogg, flac, m4a, l16, opus, alaw, mulaw, webm | 9.5 hours per prompt; 32 tokens/s; mixed to one channel |
| Document | pdf, csv, Office, OpenDocument | 50 MB; 1,000 PDF pages, 2,000 Office pages; 280, 560 or 1,120 tokens a page by `resolution`; 258 on 2.5 |
| Video | common types, YouTube URI | about 263 tokens/s |

The pages contradict each other on the inline total: 20 MB (`G:image-understanding`, `G:audio`) and 100 MB, 50 MB for PDF (`G:file-input-methods`). **Inference:** move to the Files API above 20 MB. On `gemini-helium` a PDF is read as page images only unless `processing.content_layers` includes `page_text`.

### 13.3 Structured output

Source: `G:structured-output`. Fixture G06 (composed):

```json
{
  "model": "gemini-helium",
  "store": false,
  "input": "John Smith (john@example.com) wants the Enterprise plan.",
  "response_format": {
    "type": "text",
    "mime_type": "application/json",
    "schema": {
      "type": "object",
      "properties": { "name": { "type": "string" }, "email": { "type": ["string", "null"] } },
      "required": ["name", "email"]
    }
  }
}
```

| Schema feature | Behaviour |
|---|---|
| Types, `["string","null"]`, `title`, `description`, `properties`, `required`, `additionalProperties`, `enum`, `format`, `minimum`, `maximum`, `items`, `prefixItems`, `minItems`, `maxItems`, `anyOf` alone, `oneOf` (treated as `anyOf`), `$defs` + `$ref`, recursion through an optional property | Supported |
| `minLength`, `maxLength`, `minProperties`, `maxProperties`, `uniqueItems`, `contains`, `allOf`, `anyOf` or `oneOf` beside `type` | **Ignored silently** |
| Too complex | 400 |

**Inference, the common subset for a neutral schema:** closed objects (`additionalProperties:false`), all properties in `required`, scalar `enum`, null through a type union or `anyOf` alone, local `$defs` without recursion, and no numeric or length bounds. Validate bounds on the client. For a nullable value both document `"type":["string","null"]`; with `enum` or `const` Anthropic wants an `anyOf` with a `{"type":"null"}` branch.

## 14. Interactions: tools and thinking

Sources: `G:function-calling`, `G:thinking`, `G:thought-signatures`, `G:text-generation`.

### 14.1 Function calling

Tool: `{"type":"function","name","description","parameters"}` with JSON Schema, top level `type:"object"`. `generation_config.tool_choice`: `"auto"`, `"any"`, `"none"`, `"validated"`, or `{"allowed_tools":{"mode":"any","tools":["get_weather"]}}`.

Fixture G07 (doc):

```json
{
  "model": "gemini-4-hydrogen",
  "tools": [
    {
      "type": "function",
      "name": "get_weather",
      "description": "Get the current weather in a given location",
      "parameters": {
        "type": "object",
        "properties": { "location": { "type": "string", "description": "The city and state, e.g. San Francisco, CA" } },
        "required": ["location"]
      }
    }
  ],
  "input": "What is the weather like in Boston, MA?"
}
```

Fixture G08 (doc, response, usage left out):

```json
{
  "created": "2025-11-26T12:22:47Z",
  "id": "v1_ChdPU0F4YWFtNkFwS2kxZThQZ05lbXdROBIXT1NBeGFhbTZBcEtpMWU4UGdOZW13UTg",
  "model": "gemini-4-hydrogen",
  "object": "interaction",
  "status": "requires_action",
  "steps": [{ "name": "get_weather", "type": "function_call", "arguments": { "location": "Boston, MA" }, "id": "gth23981" }],
  "updated": "2025-11-26T12:22:47Z"
}
```

Fixture G09 (composed after the stateless example of `G:function-calling`; two parallel calls, all model steps sent back):

```json
{
  "model": "gemini-helium",
  "store": false,
  "input": [
    { "type": "user_input", "content": "Weather in Paris and London?" },
    { "type": "thought", "signature": "EpoGCpcGAXLI2nx..." },
    { "type": "function_call", "id": "call_1", "name": "get_weather", "arguments": { "location": "Paris" } },
    { "type": "function_call", "id": "call_2", "name": "get_weather", "arguments": { "location": "London" } },
    { "type": "function_result", "call_id": "call_1", "name": "get_weather", "result": [{ "type": "text", "text": "15 degrees" }] },
    { "type": "function_result", "call_id": "call_2", "name": "get_weather", "result": [{ "type": "text", "text": "timeout" }], "is_error": true }
  ],
  "tools": [
    {
      "type": "function",
      "name": "get_weather",
      "description": "Get the current weather in a given location",
      "parameters": { "type": "object", "properties": { "location": { "type": "string" } }, "required": ["location"] }
    }
  ]
}
```

`result` is a string, an object or a content array; from Gemini 3 on it can hold images, documents, audio and video.

### 14.2 Thinking

`generation_config.thinking_level` as in section 12; summaries come only with `thinking_summaries:"auto"`. `max_output_tokens` includes thinking, so a small limit can end in `incomplete` with no text at all (**inference** from that rule).

**Send-back rule with `store:false`:** resend every step the model made, exactly as received, also after a model switch: `thought`, `function_call`, and each server tool, `processing_*` and `tool_search_*` step with its `signature`. With `previous_interaction_id` the server does it.

`G:thinking` says that standard function calls never carry a signature, but the argument-streaming example of `G:function-calling` has a `signature` on a `function_call` step. Raw-JSON replay makes the difference irrelevant.

## 15. Interactions: streaming

Source: `G:streaming`. `"stream":true` in the body. The `event:` name equals `event_type`; `event_id` is optional and used to resume.

| Event | Assembly |
|---|---|
| `interaction.created` | Shell: id, model, status |
| `interaction.status_update` | `status`, sometimes `usage`, `continuation_token` |
| `step.start` | `step` at `index`. **It can already hold content, a summary or a signature**: start the accumulator from it |
| `step.delta` | Apply by `delta.type`, below |
| `step.stop` | Close; optional `usage` (running) and `step_usage` |
| `interaction.completed` | Final `status` and `usage`; no steps |
| `error` | `error.code`, `error.message`, after HTTP 200 |
| `done` | Data is the literal `[DONE]`, not JSON |
| anything else | Ignore |

| `delta.type` | Action |
|---|---|
| `text` | Append `text` to the last text item. Some examples leave `type` out: treat a delta with `text` as this |
| `arguments_delta` | Append `arguments` as text; parse at `step.stop` |
| `thought_summary` | Add `content` to `summary` |
| `thought_signature` | Set `signature` |
| `image`, `audio`, `document`, `video` | Add media with `mime_type` and `data` or `uri` |
| `text_annotation_delta`, `image_annotation_delta` | Add annotations; offsets are bytes, end exclusive |
| server tool deltas | Merge `arguments` or `result`, `signature`, `is_error` |

Fixture G10 (doc, text; the page's `...` gap closed):

```sse
event: interaction.created
data: {"interaction":{"id":"v1_...","status":"in_progress","object":"interaction","model":"gemini-helium"},"event_type":"interaction.created"}

event: interaction.status_update
data: {"interaction_id":"v1_...","status":"in_progress","event_type":"interaction.status_update"}

event: step.start
data: {"index":0,"step":{"type":"thought"},"event_type":"step.start"}

event: step.delta
data: {"index":0,"delta":{"signature":"...","type":"thought_signature"},"event_type":"step.delta"}

event: step.stop
data: {"index":0,"event_type":"step.stop"}

event: step.start
data: {"index":1,"step":{"type":"model_output"},"event_type":"step.start"}

event: step.delta
data: {"index":1,"delta":{"text":"1, 2, 3, 4, 5, 6, ","type":"text"},"event_type":"step.delta"}

event: step.delta
data: {"index":1,"delta":{"text":"7, 8, 9, 10, 11, 12, 13,","type":"text"},"event_type":"step.delta"}

event: step.stop
data: {"index":1,"event_type":"step.stop"}

event: interaction.completed
data: {"interaction":{"id":"v1_...","status":"completed","usage":{"total_tokens":346,"total_input_tokens":11,"input_tokens_by_modality":[{"modality":"text","tokens":11}],"total_cached_tokens":0,"total_output_tokens":90,"total_tool_use_tokens":0,"total_thought_tokens":245},"created":"2026-05-12T18:44:51Z","updated":"2026-05-12T18:44:51Z","service_tier":"standard","object":"interaction","model":"gemini-helium"},"event_type":"interaction.completed"}

event: done
data: [DONE]
```

Fixture G11 (doc, server tool and function call):

```sse
event: interaction.created
data: {"interaction":{"id":"v1_...","status":"in_progress","object":"interaction","model":"gemini-helium"},"event_type":"interaction.created"}

event: interaction.status_update
data: {"interaction_id":"v1_...","status":"in_progress","event_type":"interaction.status_update"}

event: step.start
data: {"index":0,"step":{"id":"mkutnkgn","signature":"","type":"google_search_call"},"event_type":"step.start"}

event: step.delta
data: {"index":0,"delta":{"signature":"...","type":"google_search_call","arguments":{"queries":["largest mountain in Europe"]}},"event_type":"step.delta"}

event: step.stop
data: {"index":0,"event_type":"step.stop"}

event: step.start
data: {"index":1,"step":{"call_id":"mkutnkgn","signature":"","type":"google_search_result"},"event_type":"step.start"}

event: step.delta
data: {"index":1,"delta":{"signature":"...","type":"google_search_result","is_error":false},"event_type":"step.delta"}

event: step.stop
data: {"index":1,"event_type":"step.stop"}

event: step.start
data: {"index":2,"step":{"type":"thought"},"event_type":"step.start"}

event: step.delta
data: {"index":2,"delta":{"signature":"...","type":"thought_signature"},"event_type":"step.delta"}

event: step.stop
data: {"index":2,"event_type":"step.stop"}

event: step.start
data: {"index":3,"step":{"id":"ktr5aysg","type":"function_call","name":"get_weather","arguments":{}},"event_type":"step.start"}

event: step.delta
data: {"index":3,"delta":{"arguments":"{\"location\":\"Mount Elbrus, Russia\"}","type":"arguments_delta"},"event_type":"step.delta"}

event: step.stop
data: {"index":3,"event_type":"step.stop"}

event: interaction.completed
data: {"interaction":{"id":"v1_...","status":"requires_action","usage":{"total_tokens":299,"total_input_tokens":138,"input_tokens_by_modality":[{"modality":"text","tokens":138}],"total_cached_tokens":0,"total_output_tokens":20,"total_tool_use_tokens":0,"total_thought_tokens":141},"created":"2026-05-12T17:24:26Z","updated":"2026-05-12T17:24:26Z","service_tier":"standard","object":"interaction","model":"gemini-helium"},"event_type":"interaction.completed"}

event: done
data: [DONE]
```

Fixture G12 (doc, single events: summary, usage at a stop, error):

```sse
event: step.delta
data: {"index": 0, "delta": {"type": "thought_summary", "content": {"type": "text", "text": "I need to find the GCD..."}}, "event_type": "step.delta"}

event: step.stop
data: {"index": 2, "event_type": "step.stop", "usage": {"total_tokens": 4650, "total_input_tokens": 3577, "total_output_tokens": 305, "total_cached_tokens": 0}, "step_usage": {"total_tokens": 303, "total_input_tokens": 31, "total_output_tokens": 3, "total_cached_tokens": 0}}

event: error
data: {"error":{"message":"Deadline expired before operation could complete.","code":"gateway_timeout"},"event_type":"error"}
```

**Usage fields:** `total_input_tokens` (cached included), `initial_input_tokens`, `total_cached_tokens`, `total_output_tokens` (thinking **not** included; in every example with all counts, `total_tokens` = input + output + thought), `total_thought_tokens`, `total_tool_use_tokens`, `total_tokens`, `*_by_modality[{modality, tokens}]`, `grounding_tool_count`.

## 16. generateContent

Sources: `GR:generate-content/generate-content`, `GR:generate-content/stream-generate-content`, and the `?generate-content=true` variants of `G:function-calling`, `G:thought-signatures`, `G:thinking`, `G:structured-output`.

| Field | Notes |
|---|---|
| `contents` | `[{role:"user"\|"model", parts}]`; tool results are a `user` turn |
| `systemInstruction` | `{parts:[{text}]}` |
| `tools` | `[{functionDeclarations:[{name, description, parameters \| parametersJsonSchema}]}]`. `parameters` is the OpenAPI subset; `parametersJsonSchema` is JSON Schema |
| `toolConfig.functionCallingConfig` | `mode` `AUTO`, `ANY`, `NONE`, `VALIDATED`; `allowedFunctionNames` |
| `generationConfig` | `maxOutputTokens`, `stopSequences` (at most 5), `seed`, `temperature`, `topP`, `topK`, `candidateCount`, `presencePenalty`, `frequencyPenalty`, `responseLogprobs`, `logprobs`, `responseFormat`, `responseMimeType` with `responseSchema` or `responseJsonSchema`, `thinkingConfig{includeThoughts, thinkingLevel, thinkingBudget}`, `mediaResolution` |
| `safetySettings`, `cachedContent`, `serviceTier`, `store`, `labels`, `cacheControl`, `continuationToken` | Optional |

**Parts:** `text`, `inlineData{mimeType, data}`, `fileData{fileUri, mimeType}`, `functionCall{id, name, args}`, `functionResponse{id, name, response, parts}`, `executableCode`, `codeExecutionResult`, `toolCall`, `toolResponse`; beside them `thought` (boolean, a summary and not the answer) and `thoughtSignature`.

Fixture G13 (composed request: image, structured output, thinking summaries):

```json
{
  "systemInstruction": { "parts": [{ "text": "Answer briefly." }] },
  "contents": [
    {
      "role": "user",
      "parts": [{ "inlineData": { "mimeType": "image/png", "data": "iVBORw0KGgo=" } }, { "text": "What is in this picture?" }]
    }
  ],
  "generationConfig": {
    "maxOutputTokens": 1024,
    "thinkingConfig": { "includeThoughts": true, "thinkingLevel": "low" },
    "responseFormat": {
      "text": {
        "mimeType": "APPLICATION_JSON",
        "schema": { "type": "object", "properties": { "caption": { "type": "string" } }, "required": ["caption"] }
      }
    }
  }
}
```

Fixture G14 (doc, response; text shortened by the page):

```json
{
  "candidates": [{ "content": { "parts": [{ "text": "..." }], "role": "model" }, "finishReason": "STOP", "index": 0 }],
  "modelVersion": "gemini-3.8-flash",
  "responseId": "7xH5aO2bKoGqz7IPv9fx-AQ",
  "usageMetadata": {
    "candidatesTokenCount": 96,
    "promptTokenCount": 8,
    "promptTokensDetails": [{ "modality": "TEXT", "tokenCount": 8 }],
    "thoughtsTokenCount": 412,
    "totalTokenCount": 516
  }
}
```

Fixture G15 (composed after `G:thought-signatures`; the second request of a parallel call, with a failed second tool):

```json
{
  "contents": [
    { "role": "user", "parts": [{ "text": "Check the weather in Paris and London." }] },
    {
      "role": "model",
      "parts": [
        {
          "functionCall": { "id": "fc_1", "name": "get_current_temperature", "args": { "location": "Paris" } },
          "thoughtSignature": "<Signature_A>"
        },
        { "functionCall": { "id": "fc_2", "name": "get_current_temperature", "args": { "location": "London" } } }
      ]
    },
    {
      "role": "user",
      "parts": [
        { "functionResponse": { "id": "fc_1", "name": "get_current_temperature", "response": { "temp": "15C" } } },
        { "functionResponse": { "id": "fc_2", "name": "get_current_temperature", "response": { "error": "timeout" } } }
      ]
    }
  ],
  "tools": [
    {
      "functionDeclarations": [
        {
          "name": "get_current_temperature",
          "description": "Get the current temperature for a location.",
          "parametersJsonSchema": { "type": "object", "properties": { "location": { "type": "string" } }, "required": ["location"] }
        }
      ]
    }
  ],
  "toolConfig": { "functionCallingConfig": { "mode": "AUTO" } }
}
```

**Signature rules (Gemini 3 and 4)**

- Return `thoughtSignature` on the exact part that carried it, at every thinking level. In parallel calls only the first `functionCall` has one: do not copy it to the others. In sequential steps the first call of each step has its own.
- Missing in the current turn: 400, "Function call `FC1` in the `1.` content block is missing a `thought_signature`." On other parts it is only recommended; on 2.5 optional.
- All calls first, then all responses in the same order. Interleaving is a 400.
- For history from another provider use the documented dummy value `"context_engineering_is_the_way_to_go"` or `"skip_thought_signature_validator"`.
- `functionCall.id` is always set from Gemini 3 on; return it. There is no error flag: put an `error` key into `response`.

**Finish reasons:** `STOP` (**also with function calls**), `MAX_TOKENS`, `SAFETY`, `RECITATION`, `LANGUAGE`, `OTHER`, `BLOCKLIST`, `PROHIBITED_CONTENT`, `SPII`, `MALFORMED_FUNCTION_CALL`, `UNEXPECTED_TOOL_CALL`, `TOO_MANY_TOOL_CALLS`, `MISSING_THOUGHT_SIGNATURE`, `MALFORMED_RESPONSE`, `IMAGE_SAFETY`, `IMAGE_PROHIBITED_CONTENT`, `IMAGE_RECITATION`, `IMAGE_OTHER`, `NO_IMAGE`, `ESCALATION`, `PUP_LIMITED_DISABLED`, `CONTINUATION`.

A blocked prompt is HTTP 200 **without `candidates`**. Fixture G16 (composed):

```json
{ "promptFeedback": { "blockReason": "PROHIBITED_CONTENT" }, "usageMetadata": { "promptTokenCount": 8, "totalTokenCount": 8 } }
```

**Usage:** `promptTokenCount` (cached included), `cachedContentTokenCount`, `candidatesTokenCount`, `thoughtsTokenCount`, `toolUsePromptTokenCount`, `totalTokenCount`, `*TokensDetails[{modality, tokenCount}]`.

**Streaming:** `:streamGenerateContent?alt=sse`. Each `data:` is a whole `GenerateContentResponse` with only the new parts; there is no `event:` line and no documented terminator. Without `alt=sse` the body is one JSON array. Append text, keeping `thought:true` parts apart; a function call arrives whole; the last `usageMetadata` wins; a `thoughtSignature` can arrive on a part with empty text, so read to the end and require a `finishReason`.

Fixture G17 (first chunk composed, last chunk doc except the shortened text):

```sse
data: {"candidates":[{"content":{"parts":[{"text":"She opened the backpack."}],"role":"model"},"index":0}],"modelVersion":"gemini-3.8-flash","responseId":"7xH5aO2bKoGqz7IPv9fx-AQ"}

data: {"candidates":[{"content":{"parts":[{"text":" At the bottom was a note in her own handwriting."}],"role":"model"},"finishReason":"STOP","index":0}],"modelVersion":"gemini-3.8-flash","responseId":"7xH5aO2bKoGqz7IPv9fx-AQ","usageMetadata":{"candidatesTokenCount":62,"promptTokenCount":8,"promptTokensDetails":[{"modality":"TEXT","tokenCount":8}]}}
```

## 17. Errors and retries

Sources: `G:api-errors` (both variants), `G:troubleshooting`, `G:rate-limits`, `G:safety-settings`.

Fixture G18 (doc, Interactions; message shortened by the page's `...`):

```json
{ "error": { "code": "invalid_request", "message": "The value 'invalid_tool_type_xyz' is not supported for 'type' at 'tools[0]'. ..." } }
```

Fixture G19 (doc, generateContent; note that a bad key is **400**, not 401):

```json
{
  "error": {
    "code": 400,
    "message": "API key not valid. Please pass a valid API key.",
    "status": "INVALID_ARGUMENT",
    "details": [
      {
        "@type": "type.googleapis.com/google.rpc.ErrorInfo",
        "reason": "API_KEY_INVALID",
        "domain": "googleapis.com",
        "metadata": { "service": "generativelanguage.googleapis.com" }
      },
      {
        "@type": "type.googleapis.com/google.rpc.LocalizedMessage",
        "locale": "en-US",
        "message": "API key not valid. Please pass a valid API key."
      }
    ]
  }
}
```

One parser must read `error.code` as a string or an integer.

| Status | Interactions `code` | Retry |
|---|---|---|
| 400 | `invalid_request`, `failed_precondition`, `parameter_unknown` | no |
| 400 | blocked: `safety`, `recitation`, `language`, `prohibited_content`, `spii`, `blocklist`, `jailbreak`, `image_*`, `content_blocked`. Map to a refusal, not to a bad request | no |
| 401, 403 | `authentication`, `permission_denied` | no |
| 402 | `payment_required` (generateContent: status `RESOURCE_EXHAUSTED`, so test the HTTP status first) | no |
| 404 | `not_found`, `model_not_found` | no |
| 409 | `already_exists`; `aborted` ("retry at a higher application level") | not automatically |
| 416, 501 | `out_of_range`, `unimplemented` | no |
| 429 | `rate_limit_exceeded`, `too_many_requests` | yes |
| 429 | `quota_exceeded` (daily, resets at midnight Pacific time) | not soon |
| 499 | `cancelled` | no |
| 500, 503, 504 | `api_error`, `service_unavailable`, `deadline_exceeded` (a stream example says `gateway_timeout`) | yes |

A generation that fails can also report `malformed_function_call`, `malformed_tool_call`, `unexpected_tool_call`, `too_many_tool_calls`, `missing_thought_signature`, `no_image`.

**Retry:** exponential backoff with jitter from 1 s on 408, 429 and 5xx; the Python SDK makes four retries with at most 60 s between them. **No page read names a `Retry-After` header or any rate-limit header: Unknown.** A live 429 would settle it; until then honour `Retry-After` when present, and read a `google.rpc.RetryInfo` detail if one appears (**inference**, undocumented here). Give hard prompts an HTTP timeout of 15 minutes or more.

**Safety settings (Interactions):** types `hate_speech`, `dangerous_content`, `harassment`, `sexually_explicit`, `jailbreak`; thresholds `block_low_and_above`, `block_medium_and_above`, `block_only_high`, `off`; off by default from 2.5 on.

## 18. Caching, counting, models, embeddings, files, batches

**Caching** (`G:caching`): implicit and on by default from 4,096 tokens; read `total_cached_tokens` or `cachedContentTokenCount`. From 2027-01-12 cache writes on Gemini 4 cost 1.25 times the input price; opt out with `cache_control:{"mode":"off"}` (a 400 in batches). Explicit caches are `v1beta`, Gemini 3 and 2.5 only. Fixture G20 (composed after the doc's request; the answer's `name` goes into `cachedContent`):

```json
{
  "model": "models/gemini-3.8-flash",
  "contents": [{ "role": "user", "parts": [{ "text": "<long transcript>" }] }],
  "systemInstruction": { "parts": [{ "text": "You are an expert at analyzing transcripts." }] },
  "ttl": "300s"
}
```

**Counting** (`GR:tokens/count-tokens`): send `contents`, or `generateContentRequest` to include the system text and tools, never both. Fixture G21 (request doc, response composed from the schema):

```json
[
  { "contents": [{ "parts": [{ "text": "The quick brown fox." }] }] },
  { "totalTokens": 5, "promptTokensDetails": [{ "modality": "TEXT", "tokenCount": 5 }] }
]
```

Interactions has no counting call of its own.

**Models** (`GR:models`): `pageSize` (default 50, at most 1000), `pageToken`. The page has no example answer. Fixture G22 (composed; the values are illustrative):

```json
{
  "models": [
    {
      "name": "models/gemini-3.8-flash",
      "baseModelId": "gemini-3.8-flash",
      "version": "001",
      "displayName": "Gemini 3.8 Flash",
      "description": "Example entry",
      "inputTokenLimit": 1048576,
      "outputTokenLimit": 65536,
      "supportedGenerationMethods": ["generateContent", "countTokens"],
      "temperature": 1,
      "maxTemperature": 2,
      "topP": 0.95,
      "topK": 64,
      "thinking": true
    }
  ],
  "nextPageToken": "abc"
}
```

**Embeddings** (`G:embeddings`, `GR:embeddings/embed-content`): `gemini-embedding-2` takes text and media, 8,192 tokens, 3,072 dimensions by default (128 to 3,072, normalised). It ignores `taskType`: put the task into the text (`task: search result | query: ...`, `title: none | text: ...`). **Several parts in one content give one combined vector**: use the batch call for several texts. `gemini-embedding-001` is text only, uses `taskType`, and dimensions other than 3,072 must be normalised by the client. Vectors of the two models cannot be compared (**inference**).

Fixture G23 (composed after the doc; batch request, then answer, in request order):

```json
[
  {
    "requests": [
      { "model": "models/gemini-embedding-2", "content": { "parts": [{ "text": "task: search result | query: What is the meaning of life?" }] } },
      { "model": "models/gemini-embedding-2", "content": { "parts": [{ "text": "title: none | text: An answer." }] } }
    ]
  },
  {
    "embeddings": [{ "values": [0.0123, -0.0456] }, { "values": [0.0789, 0.0012] }],
    "usageMetadata": { "promptTokenCount": 21 }
  }
]
```

The single call takes `{model, content, output_dimensionality}` and returns `{"embedding":{"values":[...]}, "usageMetadata":{...}}`.

**Files** (`G:files`): resumable upload.

1. `POST /upload/v1beta/files` with `X-Goog-Upload-Protocol: resumable`, `X-Goog-Upload-Command: start`, `X-Goog-Upload-Header-Content-Length`, `X-Goog-Upload-Header-Content-Type` and body `{"file":{"display_name":"..."}}`. The answer has the header `x-goog-upload-url`.
2. `POST` the bytes there with `X-Goog-Upload-Offset: 0` and `X-Goog-Upload-Command: upload, finalize`.
3. The answer is `{"file":{name, uri, mimeType, state}}`. While `state` is `PROCESSING`, poll `GET /v1beta/files/{id}` until `ACTIVE`.

2 GB per file, 20 GB per project, kept 48 hours.

**Batches** (`G:batch-api`): generateContent bodies only, half price. Inline up to 20 MB, or `input_config.file_name` with a JSON Lines file (`{"key","request"}`, 2 GB). Fixture G24 (composed after the doc):

```json
{
  "batch": {
    "display_name": "my-batch",
    "input_config": {
      "requests": {
        "requests": [
          { "request": { "contents": [{ "parts": [{ "text": "Describe photosynthesis." }] }] }, "metadata": { "key": "request-1" } }
        ]
      }
    }
  }
}
```

It returns a long-running operation `{name:"batches/...", metadata:{state}, done, response, error}`. States in the docs: `JOB_STATE_PENDING`, `RUNNING`, `SUCCEEDED`, `FAILED`, `CANCELLED`, `EXPIRED` (after 48 hours), all with that prefix. Results are `response.inlinedResponses` or `response.responsesFile`, downloaded from `/download/v1beta/{file}:download?alt=media`. Match on `key`, not on order.

**Long outputs:** above 65,536 output tokens use `background:true` and poll `GET` until the status is not `in_progress`, or loop on `requires_continuation`. generateContent uses `finishReason:"CONTINUATION"` with `continuationToken` and the same `contents`.

**OpenAI-compatible endpoint** (`G:openai`): `https://generativelanguage.googleapis.com/v1beta/openai/` offers `chat/completions` and `embeddings`; `reasoning_effort` maps to the thinking level and Gemini fields go into `extra_body`. An OpenAI Chat Completions adapter can therefore reach Gemini.

---

# Part C. Contradictions and unknowns

**Contradictions in Google's own pages**

- The migration guide shows a `status:"done"` on steps and `user_input` in the `POST` answer; the reference has neither.
- `google_search_call.arguments` is `query` in one place, `queries` in others.
- `function_result.result` is a content array in the function calling pages; one example of `G:streaming` sends `{"content":[...]}`. Send the array.
- Status `queued`, the inline size limit, and signatures on function calls: see 13.1, 13.2, 14.2.

**Unknown, and what settles it**

| Unknown | Settled by |
|---|---|
| Gemini `Retry-After` and rate-limit headers | A live 429 |
| End of a generateContent SSE body (any `[DONE]`?) | One live stream |
| Whether Gemini counts `total_tool_use_tokens` in `total_tokens` | A live call with a server tool |
| Whether a retried create `POST` runs and is billed twice. No page read describes an idempotency key, and Gemini states that creating a batch is **not** idempotent (two sends, two jobs), so never retry a batch creation blindly | Provider support |
| Sampling and forced tool choice per future Anthropic model | No API reports it: a 400, or the documentation |
| Live shape of every `(composed)` fixture | One recorded call each, with keys from the owner |
