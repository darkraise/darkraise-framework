# Wire contract: OpenAI, OpenAI-compatible servers, Ollama

All sources were read on 2026-12-31. No live API call was made: every statement comes from documentation, a published schema or server source, not from observed traffic. "Inference" marks my own conclusion; "Unknown" marks what the sources do not say.

Fixtures have an id (`F-…`) and an origin:

- `official`: copied unchanged from the source named beside it.
- `trimmed`: official, with parts left out as described.
- `constructed`: written here from the schema, because no complete official example exists. Replace it with a recorded one when a key is available.

Contents: 1 Decisions the wire forces. 2 OpenAI transport, errors, retry. 3 Responses. 4 Strict schema limits. 5 Chat Completions. 6 Embeddings, models, files, batches. 7 Ollama native. 8 Compatible servers. 9 Sources.

## 1. Decisions the wire forces

1. **Two OpenAI dialects are needed.** Responses is the full surface of OpenAI's own API: Chat Completions never returns reasoning, has no function calling at a reasoning effort other than `none` from GPT-5.4 on, and has none at all on GPT-6 Astra and GPT-6.1 Sol. Chat Completions is the common dialect of every other server.
2. **Provider-owned opaque data must survive a round trip.** Each of these must be sent back unchanged, in order, on the next turn: Responses output items (`reasoning.encrypted_content`, `compaction`, message `phase`, unknown item types), OpenRouter `reasoning_details`, DeepSeek `reasoning_content` (400 without it when `tools` are sent), Mistral `thinking` chunks with `signature`. A neutral message that holds only text and tool calls is not enough; keep the raw JSON of each part beside the neutral view.
3. **Tool arguments differ in type.** OpenAI and most servers: a JSON *string*. Ollama native: a JSON *object*. Mistral: either.
4. **There is no common "stream ended well" signal.** Responses: `response.completed`, `response.incomplete` or `response.failed`. Chat: `finish_reason` and then `data: [DONE]`. Ollama: a line with `done:true`. Any other end of the body is an interrupted stream, also after HTTP 200.
5. **Errors arrive in four places:** an HTTP error status, a body with `error` under HTTP 200 (OpenRouter), an SSE event or chunk in the middle of the stream, and a Responses object with `status:"failed"`.
6. **Never send a default.** An explicit `temperature`, `top_p`, `n` or `reasoning.effort` equal to the documented default can still give a 400 on reasoning models. Unset options are left out of the JSON, not sent as `null`.
7. **Parsing is tolerant.** OpenAI declares new object properties, new event types and new formats of opaque ids to be compatible changes (https://developers.openai.com/api/reference/overview.md). Unknown enum values, item types, events and fields must not throw.

## 2. OpenAI transport, errors, retry

### 2.1 Address, authentication, headers

Base `https://api.openai.com/v1`; all bodies are UTF-8 JSON except multipart `/files`.

| Request header | Use |
|---|---|
| `Authorization: Bearer <key or access token>` | required |
| `OpenAI-Organization`, `OpenAI-Project` | optional, for keys that reach more than one |
| `X-Client-Request-Id` | optional, own id; ASCII, at most 512 characters, otherwise 400. Never added automatically |

All request headers together stay under 64 KiB. Response headers: `x-request-id` (log it, put it on every error and result), `openai-organization`, `openai-processing-ms`, `openai-version` (`2020-10-01`), and the rate-limit headers in 2.3.

Source: https://developers.openai.com/api/reference/overview.md

### 2.2 Error body

```text
{"error":{"message":string,"type":string,"param":string|null,"code":string|null,"misalignment"?:object}}
```

`F-ERR-1` (constructed from schema `ErrorResponse` and the error-codes guide):

```json
{"error":{"message":"Invalid schema for response_format 'person': In context=(), 'additionalProperties' is required to be supplied and to be false.","type":"invalid_request_error","param":"text.format.schema","code":"invalid_json_schema"}}
```

| Status | `code` (or `type`) | Retry |
|---|---|---|
| 400 | `invalid_json_schema` (`param` `text.format.schema` or `tools[0].parameters`), `unsupported_parameter`, `unsupported_value`, `context_length_exceeded`, `invalid_encrypted_content`, `compaction_model_incompatible`, `saved_prompts_deprecated`, `invalid_prompt` | no |
| 401 | bad or missing key | no |
| 403 | region not supported; `misalignment_policy_violation` | never |
| 404 | `model_not_found` | no |
| 429 | `rate_limit_exceeded`, `slow_down` (`type` `rate_limit_error`), `flex_unavailable` | yes |
| 429 | `billing_not_active`, `credit_balance_exhausted`, `api_key_spend_limit_exceeded`, `project_spend_limit_exceeded`, `organization_spend_limit_exceeded`, `organization_usage_limit_exceeded` (`type` may be `insufficient_quota`) | **no** |
| 500 | server error | yes |
| 503 | `server_is_overloaded` (`type` `service_unavailable_error`) | yes |

A 429 is therefore retried by `code`, not by status. Inference: an unknown 429 code is retried a bounded number of times.

Source: https://developers.openai.com/api/docs/guides/error-codes.md

### 2.3 Retry and rate-limit headers

Order of the documented retry rule:

1. Stop when the caller cancelled, the attempt limit is reached, or the request is not safe to repeat. Never repeat a stream whose events the caller has already seen.
2. `x-should-retry: false` stops.
3. `retry-after-ms` is the delay in milliseconds.
4. Otherwise `Retry-After`, in seconds or as an HTTP date.
5. Otherwise bounded exponential backoff with jitter.
6. Wait at least the full server delay. When that passes the deadline, fail now rather than retry early.

Information only: `x-ratelimit-{limit,remaining,reset}-{requests,tokens,project-tokens}`. Resets are durations such as `1s` and `6m0s` (Groq: `2m59.56s`). Do not schedule retries from them.

Sources: https://developers.openai.com/api/docs/guides/error-codes.md, https://developers.openai.com/api/docs/guides/rate-limits.md

### 2.4 SSE framing

- Responses sends `event:` and `data:` lines; the JSON repeats the name in `type`, so parsing `data` alone is enough. No `[DONE]` is documented for it; accept one anyway.
- Chat Completions sends only `data:` lines and ends with `data: [DONE]`.
- Lines that start with `:` are comments and keep-alives (`: OPENROUTER PROCESSING`, `: keep-alive`). Skip them, but let them reset an idle timer.
- Several `data:` lines of one event are joined with `\n`. A UTF-8 sequence can be split between two reads.

## 3. Responses API

`POST /v1/responses`. Schema: https://raw.githubusercontent.com/openai/openai-openapi/main/openapi.json (version 2.3.0, commit `8485dc76e807cb2a35b6aa1dee6843ae8f73286e`).

### 3.1 Request fields

| Field | Type and rule |
|---|---|
| `model` | string |
| `input` | string, or array of items (3.2) |
| `instructions` | string; **not** carried over by `previous_response_id`, send it each time |
| `previous_response_id` / `conversation` | server-side state; one or the other |
| `store` | bool, default **true**; `false` = stateless |
| `stream`, `stream_options.include_obfuscation` | bool; obfuscation adds random padding in `obfuscation` on delta events |
| `max_output_tokens` | int; includes reasoning tokens |
| `max_tool_calls` | int; hosted tools only |
| `temperature`, `top_p` | leave out for reasoning models; even `top_p: 1` can give a 400 |
| `top_logprobs` | 0-20 |
| `text.format` | `{"type":"text"}`, `json_schema` (3.4) or `json_object` |
| `text.verbosity` | `low`, `medium`, `high` |
| `tools`, `tool_choice`, `parallel_tool_calls` | 3.3 |
| `reasoning.effort` | `none`, `minimal`, `low`, `medium`, `high`, `xhigh`, `max`; the default and the allowed set depend on the model (GPT-6 Astra rejects `none`) |
| `reasoning.summary` | `auto`, `concise`, `detailed`; without it no summary is returned |
| `reasoning.mode` | `standard`, `pro` |
| `reasoning.context` | `auto`, `current_turn`, `all_turns` |
| `include` | array: `message.output_text.logprobs`, `web_search_call.results`, `web_search_call.action.sources`, `file_search_call.results`, `code_interpreter_call.outputs`, `computer_call_output.output.image_url`, `message.input_image.image_url`, `reasoning.encrypted_content` |
| `truncation` | `disabled` (default: 400 when too long), `auto` |
| `context_management` | `[{"type":"compaction","compact_threshold":n}]` |
| `prompt_cache_key`, `prompt_cache_options{mode,ttl}` | `ttl` `30m` or `12h`; `prompt_cache_retention` is deprecated |
| `service_tier` | `auto`, `default`, `flex`, `scale`, `priority`, `fast`, `ultrafast` |
| `safety_identifier` | at most 128 characters; replaces the deprecated `user` |
| `metadata` | 16 pairs, key 64 and value 512 characters |
| `background`, `background_options{completion_window,continuation_id}` | asynchronous run; window `soonest`, `2h`, `8h` |

`prompt` (saved prompts) is gone: 400 `saved_prompts_deprecated`.

`F-RESP-1` request and response, plain text (official, spec `/responses` example "Text input"):

Request:

```json
{"model":"gpt-6.2-sol","input":"Tell me a three sentence bedtime story about a unicorn."}
```

Response:

```json
{"id":"resp_67ccd2bed1ec8190b14f964abc0542670bb6a6b452d3795b","object":"response","access_programs":null,"created_at":1741476542,"status":"completed","completed_at":1741476543,"error":null,"incomplete_details":null,"instructions":null,"max_output_tokens":null,"model":"gpt-6.2-sol","output":[{"type":"message","id":"msg_67ccd2bf17f0819081ff3bb2cf6508e60bb6a6b452d3795b","status":"completed","role":"assistant","content":[{"type":"output_text","text":"In a peaceful grove beneath a silver moon, a unicorn named Lumina discovered a hidden pool that reflected the stars. As she dipped her horn into the water, the pool began to shimmer, revealing a pathway to a magical realm of endless night skies. Filled with wonder, Lumina whispered a wish for all who dream to find their own hidden magic, and as she glanced back, her hoofprints sparkled like stardust.","annotations":[],"logprobs":[]}]}],"parallel_tool_calls":true,"previous_response_id":null,"reasoning":{"effort":null,"summary":null},"store":true,"temperature":1.0,"text":{"format":{"type":"text"}},"tool_choice":"auto","tools":[],"top_p":1.0,"truncation":"disabled","usage":{"input_tokens":36,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0},"output_tokens":87,"output_tokens_details":{"reasoning_tokens":0},"total_tokens":123},"user":null,"metadata":{}}
```

`output_text` in the documentation is an SDK property, not a wire field: join all `output_text` parts of all `message` items. Do not assume `output[0]` is the message.

### 3.2 Input and output items

| `type` | Fields |
|---|---|
| `message` (type may be left out) | `role` `user`, `system`, `developer`, `assistant`; `content` string or parts |
| `reasoning` | `id`, `summary[{type:"summary_text",text}]`, `content?[{type:"reasoning_text",text}]`, `encrypted_content?`, `status?` |
| `function_call` | `id`, `call_id`, `name`, `arguments` (string), `status` |
| `function_call_output` | `call_id`, `output` string or array of input parts |
| `custom_tool_call` / `custom_tool_call_output` | `call_id`, `name`, `input` (free text) / `call_id`, `output` |
| `compaction` | `id`, `encrypted_content` |
| `compaction_trigger`, `configuration_update`, `item_reference`, `additional_tools`, hosted tool calls | keep as raw JSON |

User parts: `input_text{text}`, `input_image{image_url | file_id, detail}` (`image_url` is a plain string: URL or data URL; `detail` `low`, `high`, `auto`, `original`), `input_file{file_id | file_data | file_url, filename}`, `input_audio`. Assistant parts: `output_text{text, annotations, logprobs}`, `refusal{refusal}`. Assistant messages can carry `phase` (`commentary` or `final_answer`), which must be kept on replay.

**The link between a call and its result is `call_id`, not `id`.**

`F-RESP-2` second turn with a tool result, stateless (constructed from the item schemas; `encrypted_content` shortened):

```json
{"model":"gpt-6.3-astra","store":false,"input":[{"role":"user","content":"What is the weather like in Boston today?"},{"type":"reasoning","id":"rs_67ca09c6a1b48190","summary":[],"encrypted_content":"gAAAAABpM0Yj-example="},{"type":"function_call","id":"fc_67ca09c6bedc8190a7abfec07b1a1332096610f474011cc0","call_id":"call_unLAR8MvFNptuiZK6K6HCy5k","name":"get_current_weather","arguments":"{\"location\":\"Boston, MA\",\"unit\":\"celsius\"}","status":"completed"},{"type":"function_call_output","call_id":"call_unLAR8MvFNptuiZK6K6HCy5k","output":"{\"temperature\":7,\"unit\":\"celsius\"}"}]}
```

#### Reasoning that must be sent back

- With `store:false`, or for an organization with zero data retention, reasoning items carry `encrypted_content` **by default**. The older `include:["reasoning.encrypted_content"]` is still accepted. The reasoning guide calls it unneeded while the persistent-reasoning guide still tells callers to send it; sending it is harmless on OpenAI (inference) and may be needed on servers that copy the older contract.
- Append every item of `output`, in order and unchanged, to the next `input`; then add tool outputs or the next user message.
- When streaming, take the item from `response.output_item.done`. The copy in `response.output_item.added` can be incomplete.
- `id` and `encrypted_content` are opaque. Never edit, merge or reorder them.
- Reasoning can be reused only by the same model family. From GPT-6.2 on, a change to earlier history also makes the API drop it. A drop is not an error: the response lists it in `input_transformations` as `{"type":"reasoning","id","action":"removed","reason"}` with `organization_mismatch`, `end_user_mismatch`, `model_mismatch`, `prefix_mismatch` or `turn_boundary`. An unreadable value gives 400 `invalid_encrypted_content`.
- With `previous_response_id` the server keeps all of this, but only for stored responses.

`F-RESP-3` reasoning item with a summary and encrypted content (constructed from schema `ReasoningItem`):

```json
{"type":"reasoning","id":"rs_6876cf02e0bc8192b74af0fb64b715ff","summary":[{"type":"summary_text","text":"**Answering a simple question**\n\nThe capital of France is Paris."}],"encrypted_content":"gAAAAABpM0Yj-example=","status":"completed"}
```

Sources: https://developers.openai.com/api/docs/guides/reasoning.md, https://developers.openai.com/api/docs/guides/persistent-reasoning.md, https://developers.openai.com/api/docs/guides/conversation-state.md

### 3.3 Tools

- Function: `{"type":"function","name","description","parameters","strict"}`. The fields are **flat**, unlike Chat Completions. Optional: `defer_loading`, `output_schema`, `async`.
- `strict` left out: the server tries strict mode and falls back when the schema does not allow it; the response shows the result as `strict:true` or `strict:false`.
- Custom: `{"type":"custom","name","description","format"}` with `format` `{"type":"text"}` or `{"type":"grammar","syntax":"lark"|"regex","definition"}`. The model answers with free text in `input`.
- `tool_choice`: `"none"`, `"auto"`, `"required"`, `{"type":"function","name":"x"}`, `{"type":"allowed_tools","mode":"auto"|"required","tools":[…]}`.
- Several calls can come in one response; answer all of them. `parallel_tool_calls:false` limits it to one.

`F-RESP-4` function call (official; JSON put on one line, spec example "Functions"):

Request:

```json
{"model":"gpt-6.3-astra","input":"What is the weather like in Boston today?","tools":[{"type":"function","name":"get_current_weather","description":"Get the current weather in a given location","parameters":{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location","unit"]}}],"tool_choice":"auto"}
```

Response:

```json
{"id":"resp_67ca09c5efe0819096d0511c92b8c890096610f474011cc0","object":"response","access_programs":null,"created_at":1741294021,"status":"completed","completed_at":1741294022,"error":null,"incomplete_details":null,"instructions":null,"max_output_tokens":null,"model":"gpt-6.3-astra","output":[{"type":"function_call","id":"fc_67ca09c6bedc8190a7abfec07b1a1332096610f474011cc0","call_id":"call_unLAR8MvFNptuiZK6K6HCy5k","name":"get_current_weather","arguments":"{\"location\":\"Boston, MA\",\"unit\":\"celsius\"}","status":"completed"}],"parallel_tool_calls":true,"previous_response_id":null,"reasoning":{"effort":null,"summary":null},"store":true,"temperature":1.0,"text":{"format":{"type":"text"}},"tool_choice":"auto","tools":[{"type":"function","description":"Get the current weather in a given location","name":"get_current_weather","parameters":{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location","unit"]},"strict":true}],"top_p":1.0,"truncation":"disabled","usage":{"input_tokens":291,"output_tokens":23,"output_tokens_details":{"reasoning_tokens":0},"total_tokens":314,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0}},"user":null,"metadata":{}}
```

Source: https://developers.openai.com/api/docs/guides/function-calling.md

### 3.4 Structured output

`F-RESP-5` request (constructed from schema `TextResponseFormatJsonSchema`):

```json
{"model":"gpt-6.2-sol","input":[{"role":"system","content":"List the errors in the paragraph."},{"role":"user","content":"She go to school."}],"text":{"format":{"type":"json_schema","name":"proofread","strict":true,"schema":{"type":"object","properties":{"errors":{"type":"array","items":{"type":"object","properties":{"wrong":{"type":"string"},"right":{"type":"string"},"note":{"type":["string","null"]}},"required":["wrong","right","note"],"additionalProperties":false}}},"required":["errors"],"additionalProperties":false}}}}
```

- `name`: `a-z A-Z 0-9 _ -`, at most 64 characters. `strict` and `description` are optional.
- The answer is JSON text in the normal `output_text` part. It can be cut short when `status` is `incomplete`; do not parse it then.
- A refusal replaces the JSON: a part of type `refusal` with `status:"completed"`.
- `json_object` (older): the word "JSON" must appear in the context, otherwise 400.

`F-RESP-6` refusal (trimmed, structured-outputs guide):

```json
{"id":"resp_1234567890","object":"response","created_at":1721596428,"status":"completed","error":null,"incomplete_details":null,"model":"gpt-4o-2024-08-06","output":[{"id":"msg_1234567890","type":"message","role":"assistant","content":[{"type":"refusal","refusal":"I'm sorry, I cannot assist with that request."}]}],"usage":{"input_tokens":81,"output_tokens":11,"total_tokens":92,"output_tokens_details":{"reasoning_tokens":0}}}
```

Source: https://developers.openai.com/api/docs/guides/structured-outputs.md

### 3.5 Result: status, finish reason, usage

`status`: `completed`, `incomplete`, `failed`, `cancelled`, `in_progress`, `queued`. There is no `finish_reason`. A suggested mapping (inference):

| Condition | Neutral reason |
|---|---|
| `completed` and an output item is `function_call` or `custom_tool_call` | tool calls |
| `completed` and a part is `refusal` | refusal |
| `completed` otherwise | stop |
| `incomplete`, `incomplete_details.reason` `max_output_tokens` | length |
| `incomplete`, `content_filter` | content filter |
| `incomplete`, `max_messages`, `steered`, `reasoning_deadline_exceeded`, unknown | other, keep the raw string |
| `failed` | error, from `error{code,message}` |

`error.code` of a failed response: `server_error`, `rate_limit_exceeded`, `invalid_prompt`, `data_residency_mismatch`, `bio_policy`, `misalignment_policy_violation`, `vector_store_timeout`, and image errors.

Usage: `input_tokens` (includes `input_tokens_details.cached_tokens` and `cache_write_tokens`), `output_tokens` (includes `output_tokens_details.reasoning_tokens`), `total_tokens`. It is `null` until the terminal event, and older examples leave details out.

### 3.6 Streaming events

`F-RESP-S1` text stream (official; JSON put on one line, spec example "Streaming"; its comment line stands for omitted deltas, so the joined deltas do not equal the final text):

```text
event: response.created
data: {"type":"response.created","response":{"id":"resp_67c9fdcecf488190bdd9a0409de3a1ec07b8b0ad4e5eb654","object":"response","access_programs":null,"created_at":1741290958,"status":"in_progress","error":null,"incomplete_details":null,"instructions":"You are a helpful assistant.","max_output_tokens":null,"model":"gpt-6.2-sol","output":[],"parallel_tool_calls":true,"previous_response_id":null,"reasoning":{"effort":null,"summary":null},"store":true,"temperature":1.0,"text":{"format":{"type":"text"}},"tool_choice":"auto","tools":[],"top_p":1.0,"truncation":"disabled","usage":null,"user":null,"metadata":{}},"sequence_number":0}

event: response.in_progress
data: {"type":"response.in_progress","response":{"id":"resp_67c9fdcecf488190bdd9a0409de3a1ec07b8b0ad4e5eb654","object":"response","access_programs":null,"created_at":1741290958,"status":"in_progress","error":null,"incomplete_details":null,"instructions":"You are a helpful assistant.","max_output_tokens":null,"model":"gpt-6.2-sol","output":[],"parallel_tool_calls":true,"previous_response_id":null,"reasoning":{"effort":null,"summary":null},"store":true,"temperature":1.0,"text":{"format":{"type":"text"}},"tool_choice":"auto","tools":[],"top_p":1.0,"truncation":"disabled","usage":null,"user":null,"metadata":{}},"sequence_number":1}

event: response.output_item.added
data: {"type":"response.output_item.added","output_index":0,"item":{"id":"msg_67c9fdcf37fc8190ba82116e33fb28c507b8b0ad4e5eb654","type":"message","status":"in_progress","role":"assistant","content":[]},"sequence_number":2}

event: response.content_part.added
data: {"type":"response.content_part.added","item_id":"msg_67c9fdcf37fc8190ba82116e33fb28c507b8b0ad4e5eb654","output_index":0,"content_index":0,"part":{"type":"output_text","text":"","annotations":[],"logprobs":[]},"sequence_number":3}

event: response.output_text.delta
data: {"type":"response.output_text.delta","item_id":"msg_67c9fdcf37fc8190ba82116e33fb28c507b8b0ad4e5eb654","output_index":0,"content_index":0,"delta":"Hi","sequence_number":4,"logprobs":[]}

: Intermediate response events omitted.

event: response.output_text.done
data: {"type":"response.output_text.done","item_id":"msg_67c9fdcf37fc8190ba82116e33fb28c507b8b0ad4e5eb654","output_index":0,"content_index":0,"text":"Hi there! How can I assist you today?","sequence_number":10,"logprobs":[]}

event: response.content_part.done
data: {"type":"response.content_part.done","item_id":"msg_67c9fdcf37fc8190ba82116e33fb28c507b8b0ad4e5eb654","output_index":0,"content_index":0,"part":{"type":"output_text","text":"Hi there! How can I assist you today?","annotations":[],"logprobs":[]},"sequence_number":11}

event: response.output_item.done
data: {"type":"response.output_item.done","output_index":0,"item":{"id":"msg_67c9fdcf37fc8190ba82116e33fb28c507b8b0ad4e5eb654","type":"message","status":"completed","role":"assistant","content":[{"type":"output_text","text":"Hi there! How can I assist you today?","annotations":[],"logprobs":[]}]},"sequence_number":12}

event: response.completed
data: {"type":"response.completed","response":{"id":"resp_67c9fdcecf488190bdd9a0409de3a1ec07b8b0ad4e5eb654","object":"response","access_programs":null,"created_at":1741290958,"status":"completed","error":null,"incomplete_details":null,"instructions":"You are a helpful assistant.","max_output_tokens":null,"model":"gpt-6.2-sol","output":[{"id":"msg_67c9fdcf37fc8190ba82116e33fb28c507b8b0ad4e5eb654","type":"message","status":"completed","role":"assistant","content":[{"type":"output_text","text":"Hi there! How can I assist you today?","annotations":[],"logprobs":[]}]}],"parallel_tool_calls":true,"previous_response_id":null,"reasoning":{"effort":null,"summary":null},"store":true,"temperature":1.0,"text":{"format":{"type":"text"}},"tool_choice":"auto","tools":[],"top_p":1.0,"truncation":"disabled","usage":{"input_tokens":37,"output_tokens":11,"output_tokens_details":{"reasoning_tokens":0},"total_tokens":48,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0}},"user":null,"metadata":{}},"sequence_number":13}
```

`F-RESP-S2` function call stream (official, function-calling guide; only `data` payloads are shown there, without `event:` lines and without the surrounding `response.*` events):

```text
{"type":"response.output_item.added","sequence_number":2,"output_index":0,"item":{"type":"function_call","id":"fc_1234xyz","call_id":"call_1234xyz","name":"get_weather","arguments":""}}
{"type":"response.function_call_arguments.delta","sequence_number":3,"item_id":"fc_1234xyz","output_index":0,"delta":"{\""}
{"type":"response.function_call_arguments.delta","sequence_number":4,"item_id":"fc_1234xyz","output_index":0,"delta":"location"}
{"type":"response.function_call_arguments.delta","sequence_number":5,"item_id":"fc_1234xyz","output_index":0,"delta":"\":\""}
{"type":"response.function_call_arguments.delta","sequence_number":6,"item_id":"fc_1234xyz","output_index":0,"delta":"Paris"}
{"type":"response.function_call_arguments.delta","sequence_number":7,"item_id":"fc_1234xyz","output_index":0,"delta":","}
{"type":"response.function_call_arguments.delta","sequence_number":8,"item_id":"fc_1234xyz","output_index":0,"delta":" France"}
{"type":"response.function_call_arguments.delta","sequence_number":9,"item_id":"fc_1234xyz","output_index":0,"delta":"\"}"}
{"type":"response.function_call_arguments.done","sequence_number":10,"item_id":"fc_1234xyz","output_index":0,"arguments":"{\"location\":\"Paris, France\"}"}
{"type":"response.output_item.done","sequence_number":11,"output_index":0,"item":{"type":"function_call","id":"fc_1234xyz","call_id":"call_1234xyz","name":"get_weather","arguments":"{\"location\":\"Paris, France\"}"}}
```

`F-RESP-S3` reasoning summary, refusal and failure events (official, spec event examples, one per line; long texts shortened; `sequence_number` is `1` in each because they are separate examples):

```text
{"type":"response.reasoning_summary_part.added","item_id":"rs_6806bfca0b2481918a5748308061a2600d3ce51bdffd5476","output_index":0,"summary_index":0,"part":{"type":"summary_text","text":""},"sequence_number":1}
{"type":"response.reasoning_summary_text.delta","item_id":"rs_6806bfca0b2481918a5748308061a2600d3ce51bdffd5476","output_index":0,"summary_index":0,"delta":"**Responding to a greeting**","sequence_number":1}
{"type":"response.reasoning_summary_text.done","item_id":"rs_6806bfca0b2481918a5748308061a2600d3ce51bdffd5476","output_index":0,"summary_index":0,"text":"**Responding to a greeting**","sequence_number":1}
{"type":"response.reasoning_summary_part.done","item_id":"rs_6806bfca0b2481918a5748308061a2600d3ce51bdffd5476","output_index":0,"summary_index":0,"part":{"type":"summary_text","text":"**Responding to a greeting**"},"sequence_number":1}
{"type":"response.reasoning_text.delta","item_id":"rs_123","output_index":0,"content_index":0,"delta":"The","sequence_number":1}
{"type":"response.refusal.delta","item_id":"msg_123","output_index":0,"content_index":0,"delta":"refusal text so far","sequence_number":1}
{"type":"response.refusal.done","item_id":"item-abc","output_index":1,"content_index":2,"refusal":"final refusal text","sequence_number":1}
{"type":"response.custom_tool_call_input.delta","sequence_number":1,"output_index":0,"item_id":"ctc_1234567890abcdef","delta":"partial input text"}
{"type":"response.output_text.annotation.added","item_id":"item-abc","output_index":0,"content_index":0,"annotation_index":0,"annotation":{"type":"file_citation","file_id":"file-abc","index":0,"filename":"example.txt"},"sequence_number":1}
{"type":"error","code":"ERR_SOMETHING","message":"Something went wrong","param":null,"sequence_number":1}
```

`F-RESP-S4` terminal events that are not a success (trimmed, spec event examples; null fields left out):

```text
{"type":"response.failed","response":{"id":"resp_123","object":"response","created_at":1740855869,"status":"failed","error":{"code":"server_error","message":"The model failed to generate a response."},"incomplete_details":null,"model":"gpt-6.3-astra","output":[],"usage":null},"sequence_number":1}
{"type":"response.incomplete","response":{"id":"resp_123","object":"response","created_at":1740855869,"status":"incomplete","error":null,"incomplete_details":{"reason":"max_output_tokens"},"model":"gpt-6.3-astra","output":[],"usage":null},"sequence_number":1}
```

Every event has `type` and `sequence_number`. All 59 types:

| Events (`response.` left out) | Payload | Action |
|---|---|---|
| `created`, `queued`, `in_progress` | `response` | keep the id |
| `completed`, `incomplete`, `failed` | `response` | **terminal**; this object is authoritative |
| `error` (no prefix) | flat `code`, `message`, `param` | terminal failure |
| `output_item.added`, `output_item.done` | `output_index`, `item` | open an item; replace it with the `done` copy |
| `content_part.added`, `content_part.done` | `item_id`, `output_index`, `content_index`, `part` | open or close a part |
| `output_text.delta` / `.done` | `delta`, `logprobs` / `text` | append / replace |
| `output_text.annotation.added` | `annotation_index`, `annotation` | append |
| `refusal.delta` / `.done` | `delta` / `refusal` | append / replace |
| `function_call_arguments.delta` / `.done` | `delta` / `arguments` | append / replace |
| `custom_tool_call_input.delta` / `.done` | `delta` / `input` | append / replace |
| `reasoning_summary_part.added` / `.done`, `reasoning_summary_text.delta` / `.done` | `summary_index` | summary text |
| `reasoning_text.delta` / `.done` | `content_index` | raw reasoning (open models) |
| `compaction.compacting` | progress | ignore |
| `audio.*`, `audio.transcript.*` (`delta`, `done`) | | ignore if audio is out of scope |
| `web_search_call.*`, `file_search_call.*` (`in_progress`, `searching`, `completed`) | `item_id`, `output_index` | progress |
| `code_interpreter_call.*` (`in_progress`, `interpreting`, `completed`), `code_interpreter_call_code.*` (`delta`, `done`) | | progress |
| `image_generation_call.*` (`in_progress`, `generating`, `partial_image`, `completed`) | | progress |
| `mcp_call_arguments.*` (`delta`, `done`), `mcp_call.*` and `mcp_list_tools.*` (`in_progress`, `completed`, `failed`) | | progress |
| `shell_call_command.*` (`added`, `delta`, `done`), `shell_call_output_content.*` (`delta`, `done`) | | progress |

Assembly:

1. Key by `output_index`, and inside an item by `content_index` or `summary_index`. Items can interleave.
2. The name and `call_id` of a function call are only in `output_item.added` and `.done`; the argument events carry `item_id` and `output_index`.
3. Run a tool only after `output_item.done`, better after the terminal event.
4. Treat text as provisional until the terminal event.
5. A body that ends without a terminal event is an interrupted stream.

Source: https://developers.openai.com/api/docs/guides/streaming-responses.md

### 3.7 Neighbouring endpoints

| Call | Answer |
|---|---|
| `GET /responses/{id}` with `stream`, `starting_after`, `include`, `include_obfuscation` | response; `starting_after` takes a `sequence_number` and resumes a background stream only |
| `POST /responses/{id}/cancel` | response; background only |
| `DELETE /responses/{id}` | `{"id":"resp_123","object":"response.deleted","deleted":true}` |
| `GET /responses/{id}/input_items` | list object |
| `POST /responses/input_tokens` | `{"object":"response.input_tokens","input_tokens":11}` |
| `POST /responses/compact` | below; send all of `output` back unchanged. Rejects `configuration_update` items |

`F-RESP-7` compaction (official; JSON put on one line, spec example):

Request:

```json
{"model":"gpt-6.3-astra","input":[{"role":"user","content":"Create a simple landing page for a dog petting café."},{"id":"msg_001","type":"message","status":"completed","content":[{"type":"output_text","annotations":[],"logprobs":[],"text":"Below is a single file, ready-to-use landing page for a dog petting café:..."}],"role":"assistant"}]}
```

Response:

```json
{"id":"resp_001","object":"response.compaction","created_at":1764967971,"output":[{"id":"msg_000","type":"message","status":"completed","content":[{"type":"input_text","text":"Create a simple landing page for a dog petting cafe."}],"role":"user"},{"id":"cmp_001","type":"compaction","encrypted_content":"gAAAAABpM0Yj-...="}],"usage":{"input_tokens":139,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0},"output_tokens":438,"output_tokens_details":{"reasoning_tokens":64},"total_tokens":577}}
```

A WebSocket mode also exists (`response.create` messages, 60-minute connections). It adds no capability that a normal client needs.

## 4. Strict schema limits (Responses, Chat, strict tools)

| Rule | Limit |
|---|---|
| Types | string, number, boolean, integer, object, array, enum, `anyOf` |
| Root | an object; not `anyOf` |
| Objects | `additionalProperties:false`, and **every** property in `required` |
| Optional value | a union with null, `"type":["string","null"]`; an enum then also lists `null` |
| Size | 5,000 properties; 10 levels of nesting; 1,000 enum values; 120,000 characters over all property names, definition names, enum and const values; 15,000 characters for one string enum with more than 250 values |
| References | `$defs`, `$ref`, recursion through `#` |
| String | `minLength`, `maxLength`, `pattern`, `format` (`date-time`, `time`, `date`, `duration`, `email`, `hostname`, `ipv4`, `ipv6`, `uuid`) |
| Number | `multipleOf`, `minimum`, `maximum`, `exclusiveMinimum`, `exclusiveMaximum` |
| Array | `minItems`, `maxItems` |
| Not supported | `allOf`, `not`, `dependentRequired`, `dependentSchemas`, `if`, `then`, `else` |

Keys come out in schema order, so a "reason" field placed before a "verdict" field is written first. A violation gives 400 `invalid_json_schema`. The schema generator for C# types should produce the strict form always: it is also valid for every non-strict server.

Source: https://developers.openai.com/api/docs/guides/structured-outputs.md

## 5. Chat Completions

`POST /v1/chat/completions`.

### 5.1 Request

| Field | Rule |
|---|---|
| `model`, `messages` | required |
| `max_completion_tokens` | OpenAI's name; `max_tokens` is deprecated and rejected by reasoning models |
| `reasoning_effort` | as in 3.1; never send `null`; `max` can be rejected |
| `verbosity` | `low`, `medium`, `high` |
| `temperature`, `top_p`, `frequency_penalty`, `presence_penalty`, `logit_bias`, `seed` | leave out unless set |
| `n` | leave out; new models reject it even as `1` |
| `stop` | string or up to 4; not on `gpt-6.3-astra` and `gpt-6-luna` |
| `logprobs`, `top_logprobs` | bool; 0-20 |
| `response_format` | `{"type":"json_schema","json_schema":{"name","schema","strict","description"}}`, `{"type":"json_object"}`, `{"type":"text"}` |
| `tools` | `{"type":"function","function":{"name","description","parameters","strict"}}`; `strict` is **false** by default here |
| `tool_choice` | `"none"`, `"auto"`, `"required"`, `{"type":"function","function":{"name":"x"}}`, `{"type":"allowed_tools",…}` |
| `parallel_tool_calls` | bool |
| `stream`, `stream_options{include_usage,include_obfuscation}` | `include_usage` must be asked for |

Messages: `developer` or `system`, `user`, `assistant{content|null, refusal, tool_calls}`, `tool{tool_call_id, content}`. User parts: `text{text}`, `image_url{image_url:{url,detail}}`, `input_audio{input_audio:{data,format}}`, `file{file:{file_id|file_data,filename}}`. The names and nesting differ from Responses (`text`/`input_text`, object/string image URL).

`F-CHAT-1` function call (official; JSON put on one line, spec example "Functions"):

Request:

```json
{"model":"gpt-6-luna","messages":[{"role":"user","content":"What is the weather like in Boston today?"}],"tools":[{"type":"function","function":{"name":"get_current_weather","description":"Get the current weather in a given location","parameters":{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location"]}}}],"tool_choice":"auto","reasoning_effort":"none"}
```

Response:

```json
{"id":"chatcmpl-abc123","object":"chat.completion","created":1699896916,"model":"gpt-6-luna","choices":[{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":"{\n\"location\": \"Boston, MA\"\n}"}}]},"logprobs":null,"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":82,"completion_tokens":17,"total_tokens":99,"completion_tokens_details":{"reasoning_tokens":0,"accepted_prediction_tokens":0,"rejected_prediction_tokens":0}}}
```

`F-CHAT-2` following turn (constructed from the message schemas):

```json
{"model":"gpt-6-luna","messages":[{"role":"user","content":"What is the weather like in Boston today?"},{"role":"assistant","content":null,"tool_calls":[{"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":"{\n\"location\": \"Boston, MA\"\n}"}}]},{"role":"tool","tool_call_id":"call_abc123","content":"{\"temperature\":7,\"unit\":\"celsius\"}"}],"reasoning_effort":"none"}
```

`F-CHAT-3` structured output request (constructed; the schema is the one of `F-RESP-5`, one level deeper):

```json
{"model":"gpt-6.2-sol","messages":[{"role":"user","content":"She go to school."}],"response_format":{"type":"json_schema","json_schema":{"name":"proofread","strict":true,"schema":{"type":"object","properties":{"right":{"type":"string"}},"required":["right"],"additionalProperties":false}}}}
```

`finish_reason`: `stop`, `length`, `tool_calls`, `content_filter`, `function_call` (old). A refusal is `message.refusal`; test that field, not `finish_reason` (`stop` there is inference). Usage: `prompt_tokens`, `completion_tokens`, `total_tokens`, `prompt_tokens_details{cached_tokens,cache_write_tokens,audio_tokens}`, `completion_tokens_details{reasoning_tokens,accepted_prediction_tokens,rejected_prediction_tokens,audio_tokens}`.

### 5.2 Stream

`F-CHAT-S1` text (official; JSON put on one line, spec example "Streaming"):

```text
data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6.2-sol", "system_fingerprint": "fp_44709d6fcb", "choices":[{"index":0,"delta":{"role":"assistant","content":""},"logprobs":null,"finish_reason":null}]}

data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6.2-sol", "system_fingerprint": "fp_44709d6fcb", "choices":[{"index":0,"delta":{"content":"Hello"},"logprobs":null,"finish_reason":null}]}

: Intermediate chat completion chunks omitted.

data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6.2-sol", "system_fingerprint": "fp_44709d6fcb", "choices":[{"index":0,"delta":{},"logprobs":null,"finish_reason":"stop"}]}

data: [DONE]
```

`F-CHAT-S2` tool call and usage (constructed from schema `CreateChatCompletionStreamResponse`):

```text
data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{"role":"assistant","content":null,"tool_calls":[{"index":0,"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":""}}]},"logprobs":null,"finish_reason":null}],"usage":null}

data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{\"location\":"}}]},"logprobs":null,"finish_reason":null}],"usage":null}

data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"Boston, MA\"}"}}]},"logprobs":null,"finish_reason":null}],"usage":null}

data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{},"logprobs":null,"finish_reason":"tool_calls"}],"usage":null}

data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[],"usage":{"prompt_tokens":82,"completion_tokens":17,"total_tokens":99}}

data: [DONE]
```

Assembly, written to hold for all servers of section 8:

1. Key a tool call by `choices[].index` and `tool_calls[].index`. `id`, `type` and `function.name` come once, in the first delta; `arguments` are appended. A missing `index` counts as 0 (Mistral's schema default). Ignore an empty `name` in later deltas (an old LM Studio bug).
2. `choices` can be empty. Read `usage` from **any** chunk and let the last non-null one win: OpenAI and llama.cpp send it with empty `choices`, DeepSeek and OpenRouter with one choice.
3. Do not stop at `finish_reason`: the usage chunk comes after it. Read to `[DONE]` or the end of the body.
4. Check every chunk for a top-level `error`.
5. The end of the body after a `finish_reason` but without `[DONE]`: accept (inference). Without either: interrupted.

## 6. Embeddings, models, files, batches

### 6.1 Embeddings

`POST /v1/embeddings`. `input`: string, array of strings, token array, or array of token arrays (strings and token arrays not mixed); at most 2,048 inputs, 8,192 tokens each, 300,000 tokens together. `encoding_format` `float` (default) or `base64`. `dimensions` only for `text-embedding-3` and later. Order results by `data[].index`. Base64 decodes to little-endian float32 values (inference: the spec does not state the layout).

`F-EMB-1` (official; JSON put on one line, spec example):

Request:

```json
{"input":"Hello world","model":"text-embedding-3-small","encoding_format":"float","dimensions":3}
```

Response:

```json
{"object":"list","data":[{"object":"embedding","embedding":[0.26726124,0.53452248,0.80178373],"index":0}],"model":"text-embedding-3-small","usage":{"prompt_tokens":2,"total_tokens":2}}
```

### 6.2 Models

`GET /v1/models`, `GET /v1/models/{id}`. The list says nothing about context length or capabilities. Compatible servers often return only `object` and `data`.

`F-MOD-1` (official; JSON put on one line, spec example):

```json
{"object":"list","first_id":"gpt-6.3-astra","last_id":"gpt-6-luna","has_more":false,"data":[{"id":"gpt-6.3-astra","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null},{"id":"gpt-6.2-sol","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null},{"id":"gpt-6-luna","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null}]}
```

### 6.3 Batches

1. Write JSONL: one request per line, one model per file, a unique `custom_id`. At most 50,000 lines and 200 MB; for `/v1/embeddings` at most 50,000 inputs in all.
2. `POST /v1/files`, multipart: `purpose=batch`, `file=@…jsonl`.
3. `POST /v1/batches` with `{"input_file_id","endpoint","completion_window":"24h","metadata"?,"output_expires_after"?}`.
4. Poll `GET /v1/batches/{id}`. `status`: `validating`, `in_progress`, `finalizing`, `cancelling` are open; `completed`, `failed`, `expired`, `cancelled` are final.
5. Read `GET /v1/files/{output_file_id}/content` and the same for `error_file_id`. Order is not guaranteed: match by `custom_id`. An expired or cancelled batch can still have partial output.

Also: `POST /v1/batches/{id}/cancel`; `GET /v1/batches?after=&limit=` (1-100, default 20). At most 2,000 batches an hour. The discount is 50%.

`F-BATCH-1` input lines (official, batch guide):

```json
{"custom_id": "request-1", "method": "POST", "url": "/v1/responses", "body": {"model": "gpt-6-luna", "input": "Reply with the word blue.", "reasoning": {"effort": "none"}, "max_output_tokens": 64}}
{"custom_id": "request-2", "method": "POST", "url": "/v1/responses", "body": {"model": "gpt-6-luna", "input": "Reply with the word green.", "reasoning": {"effort": "none"}, "max_output_tokens": 64}}
```

`F-BATCH-2` output lines (official, batch guide), then `F-BATCH-3` an expired request in the error file (official):

```json
{"id": "batch_req_2", "custom_id": "request-2", "response": {"status_code": 200, "request_id": "req_2", "body": {"id": "resp_2", "object": "response", "status": "completed", "output": [{"type": "message", "role": "assistant", "content": [{"type": "output_text", "text": "green"}]}]}}, "error": null}
{"id": "batch_req_1", "custom_id": "request-1", "response": {"status_code": 200, "request_id": "req_1", "body": {"id": "resp_1", "object": "response", "status": "completed", "output": [{"type": "message", "role": "assistant", "content": [{"type": "output_text", "text": "blue"}]}]}}, "error": null}
```

```json
{"id": "batch_req_123", "custom_id": "request-3", "response": null, "error": {"code": "batch_expired", "message": "This request could not be executed before the completion window expired."}}
```

`F-FILE-1` file object and `F-BATCH-4` batch object (official; JSON put on one line, spec examples; the file example uses another purpose):

```json
{"id":"file-abc123","object":"file","bytes":120000,"created_at":1677610602,"expires_at":1680202602,"filename":"salesOverview.pdf","purpose":"user_data","status":"processed"}
```

```json
{"id":"batch_abc123","object":"batch","endpoint":"/v1/completions","errors":null,"input_file_id":"file-abc123","completion_window":"24h","status":"completed","output_file_id":"file-cvaTdG","error_file_id":"file-HOWS94","created_at":1711471533,"in_progress_at":1711471538,"expires_at":1711557933,"finalizing_at":1711493133,"completed_at":1711493163,"failed_at":null,"expired_at":null,"cancelling_at":null,"cancelled_at":null,"request_counts":{"total":100,"completed":95,"failed":5},"metadata":{"customer_id":"user_123456789","batch_description":"Nightly eval job"}}
```

Source: https://developers.openai.com/api/docs/guides/batch.md

## 7. Ollama native API

Local `http://localhost:11434/api`, no authentication. Cloud `https://ollama.com/api` with `Authorization: Bearer <key>`. The API is "not strictly versioned"; read against release v0.40.26 (2026-12-24) and the `main` branch.

| Call | Use |
|---|---|
| `POST /api/chat`, `POST /api/generate` | text |
| `POST /api/embed` | embeddings (`/api/embeddings` with `prompt` is the old one) |
| `GET /api/tags`, `POST /api/show`, `GET /api/ps`, `GET /api/version` | installed, details, loaded, version |
| `POST /api/pull`, `DELETE /api/delete`, `/api/copy`, `/api/create`, `/api/push` | model management |

### 7.1 Chat request

| Field | Rule |
|---|---|
| `model`, `messages` | required |
| `stream` | default **true**; send `false` explicitly for one object |
| `format` | `"json"` or a JSON schema object. Put the schema in the prompt too; the docs advise it. Not supported by Ollama's cloud |
| `tools` | same shape as Chat Completions. No `tool_choice`, no `strict` |
| `think` | `true`, `false`, a level string, or `null` for the default |
| `keep_alive` | number = seconds, or a string `"5m"`; negative = for ever; `0` = unload after the call; default 5 minutes |
| `options` | see below |
| `truncate`, `shift` | behaviour when the context is full |
| `logprobs`, `top_logprobs` | bool; 0-20 |

Message: `role` (`system`, `user`, `assistant`, `tool`), `content`, `thinking`, `images` (raw base64, **no** `data:` prefix), `tool_calls[{id?,function{index?,name,arguments:object}}]`, `tool_name` and `tool_call_id` on a tool result.

`options`: `num_ctx`, `num_predict` (-1 = no limit), `temperature` (0.8), `top_k` (40), `top_p` (0.9), `min_p`, `seed`, `stop` (array), `repeat_penalty` (1.0), `repeat_last_n` (64), `presence_penalty`, `frequency_penalty`, `num_keep`, `num_batch` (512), `num_gpu` (-1), `main_gpu`, `use_mmap`, `num_thread`, `draft_num_predict`; `typical_p` is deprecated. **`num_ctx` decides how much of a long prompt the model sees**; with `truncate` on, the rest is dropped without an error, so compare `prompt_eval_count` with the expectation (the last advice is inference).

`think`: `POST /api/show` returns `thinking:{"values":["low","medium","high"],"default":"medium"}`; `values` can hold booleans. `[false]` means no thinking. A thinking model thinks when `think` is left out (server source), so a translation call should send `false`. `think:true` on a model without thinking gives 400 `"<model>" does not support thinking`.

`F-OLL-1` structured request and answer (official, repository `docs/api.md`):

```json
{"model":"llama3.1","messages":[{"role":"user","content":"Ollama is 22 years old and busy saving the world. Return a JSON object with the age and availability."}],"stream":false,"format":{"type":"object","properties":{"age":{"type":"integer"},"available":{"type":"boolean"}},"required":["age","available"]},"options":{"temperature":0}}
```

```json
{"model":"llama3.1","created_at":"2024-12-06T00:46:58.265747Z","message":{"role":"assistant","content":"{\"age\": 22, \"available\": false}"},"done_reason":"stop","done":true,"total_duration":2254970291,"load_duration":574751416,"prompt_eval_count":34,"prompt_eval_duration":1502000000,"eval_count":12,"eval_duration":175000000}
```

`F-OLL-2` history with a tool result, and its answer (official; the comments of the source are left out):

```json
{"model":"llama3.2","messages":[{"role":"user","content":"what is the weather in Toronto?"},{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_weather","arguments":{"city":"Toronto"}}}]},{"role":"tool","content":"11 degrees celsius","tool_name":"get_weather"}],"stream":false,"tools":[{"type":"function","function":{"name":"get_weather","description":"Get the weather in a given city","parameters":{"type":"object","properties":{"city":{"type":"string","description":"The city to get the weather for"}},"required":["city"]}}}]}
```

```json
{"model":"llama3.2","created_at":"2025-07-07T20:43:37.688511Z","message":{"role":"assistant","content":"The current temperature in Toronto is 11°C."},"done_reason":"stop","done":true,"total_duration":890771750,"load_duration":707634750,"prompt_eval_count":94,"prompt_eval_duration":91703208,"eval_count":11,"eval_duration":90282125}
```

### 7.2 Stream (NDJSON)

`Content-Type: application/x-ndjson`, one JSON object per line, no prefix, no `[DONE]`. Ollama's Go client accepts lines up to 8 MB; do not use a small line limit.

`F-OLL-S1` text (official objects from `docs/api.md`, put on one line each):

```text
{"model":"llama3.2","created_at":"2023-08-04T08:52:19.385406455-07:00","message":{"role":"assistant","content":"The","images":null},"done":false}
{"model":"llama3.2","created_at":"2023-08-04T19:22:45.499127Z","message":{"role":"assistant","content":""},"done":true,"total_duration":4883583458,"load_duration":1334875,"prompt_eval_count":26,"prompt_eval_duration":342546000,"eval_count":282,"eval_duration":4535599000}
```

`F-OLL-S2` tool call (official, same):

```text
{"model":"llama3.2","created_at":"2025-07-07T20:22:19.184789Z","message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_weather","arguments":{"city":"Tokyo"}}}]},"done":false}
{"model":"llama3.2","created_at":"2025-07-07T20:22:19.19314Z","message":{"role":"assistant","content":""},"done_reason":"stop","done":true,"total_duration":182242375,"load_duration":41295167,"prompt_eval_count":169,"prompt_eval_duration":24573166,"eval_count":15,"eval_duration":115959084}
```

`F-OLL-S3` thinking (constructed from the message type):

```text
{"model":"qwen3","created_at":"2025-10-26T17:15:24.097767Z","message":{"role":"assistant","content":"","thinking":"Okay, "},"done":false}
{"model":"qwen3","created_at":"2025-10-26T17:15:24.109172Z","message":{"role":"assistant","content":"","thinking":"three."},"done":false}
{"model":"qwen3","created_at":"2025-10-26T17:15:24.121485Z","message":{"role":"assistant","content":"There are 3."},"done":false}
{"model":"qwen3","created_at":"2025-10-26T17:15:24.132802Z","message":{"role":"assistant","content":""},"done":true,"done_reason":"stop","prompt_eval_count":17,"eval_count":9}
```

`F-OLL-S4` error in the middle of a `/api/generate` stream (official, errors page; shortened to two lines):

```text
{"model":"gemma4","created_at":"2025-10-26T17:21:21.196249Z","response":" Yes","done":false}
{"error":"an error was encountered while running the model"}
```

Assembly:

- Append `message.content` and `message.thinking`; add every `tool_calls` entry. Tool calls arrive whole, never as argument pieces, and can be spread over several lines. The final line can also carry content or tool calls.
- `done_reason`: `stop`, `length`, `load`, `unload`, or missing. **A tool call also ends with `stop`**, so derive "tool calls" from the collected list.
- `id` of a tool call can be missing: create one for the neutral model and answer with `tool_name` (the creation of an id is a design choice, not part of the API).
- Durations are nanoseconds; counters equal to 0 are left out. Usage is `prompt_eval_count`, `prompt_eval_cached_count`, `eval_count`. Reasoning tokens are not reported separately.
- A stream without `done:true` is incomplete, even with HTTP 200 (stated in the docs).

### 7.3 Generate, embed

`/api/generate`: `prompt`, `suffix`, `system`, `template`, `raw`, `images`, `context` (deprecated) and the common fields. The answer text is `response`, reasoning is `thinking`. An empty `prompt` or empty `messages` only loads the model; with `keep_alive:0` it unloads it (`done_reason` `load` / `unload`).

`/api/embed`: `input` is a string, a list, an object `{text,image,audio}` or a mixed list; `dimensions`; `truncate` default **true** (cuts silently; `false` gives an error).

`F-OLL-3` (official):

```json
{"model":"all-minilm","input":["Why is the sky blue?","Why is the grass green?"]}
```

```json
{"model":"all-minilm","embeddings":[[0.010071029,-0.0017594862,0.05007221,0.04692972,0.054916814,0.008599704,0.105441414,-0.025878139,0.12958129,0.031952348],[-0.0098027075,0.06042469,0.025257962,-0.006364387,0.07272725,0.017194884,0.09032035,-0.051705178,0.09951512,0.09072481]]}
```

### 7.4 Models and pull

`F-OLL-4` `GET /api/tags` (trimmed to one model). Newer servers add `capabilities`, `details.context_length` and `details.embedding_length`:

```json
{"models":[{"name":"llama3.2:latest","model":"llama3.2:latest","modified_at":"2025-05-04T17:37:44.706015396-07:00","size":2019393189,"digest":"a80c4f17acd55265feec403c7aef86be0c25983ab279d83f3bcd3abbcb5b8b72","details":{"parent_model":"","format":"gguf","family":"llama","families":["llama"],"parameter_size":"3.2B","quantization_level":"Q4_K_M"}}]}
```

`F-OLL-5` `POST /api/show` with `{"model":"llava"}` (trimmed; the source is JSON5, turned into JSON here). Find the context length by `general.architecture` + `.context_length`. `parameters` is one text block, not an object. `capabilities` include `completion`, `vision`, `tools`, `thinking`, `embedding`:

```json
{"parameters":"num_keep                       24\nstop                           \"<|eot_id|>\"","license":"MIT License...","licenses":["MIT License..."],"details":{"parent_model":"","format":"gguf","family":"llama","families":["llama"],"parameter_size":"8.0B","quantization_level":"Q4_0"},"model_info":{"general.architecture":"llama","general.parameter_count":8030261248,"llama.context_length":8192,"llama.embedding_length":4096},"capabilities":["completion","vision"]}
```

`F-OLL-6` `GET /api/ps` (official):

```json
{"models":[{"name":"mistral:latest","model":"mistral:latest","size":5137025024,"digest":"2ae6f6dd7a3dd734790bbbf58b8909a606e0e7e97e94b7604e0aa7ae4490e6d8","details":{"parent_model":"","format":"gguf","family":"llama","families":["llama"],"parameter_size":"7.2B","quantization_level":"Q4_0"},"expires_at":"2024-06-04T14:38:31.83753-07:00","size_vram":5137025024}]}
```

`F-OLL-S5` `POST /api/pull` with `{"model":"llama3.2"}` (official objects, one per line):

```text
{"status":"pulling manifest"}
{"status":"pulling digestname","digest":"digestname","total":2142590208,"completed":241970}
{"status":"verifying sha256 digest"}
{"status":"writing manifest"}
{"status":"removing any unused layers"}
{"status":"success"}
```

Progress is per layer: sum over distinct `digest` values. `completed` can be missing, and `status` is free text. Success is only a last line with `"status":"success"`; an error comes as `{"error":"…"}` after HTTP 200. A pull that was cancelled resumes when repeated, and parallel pulls share progress. With `stream:false` there is one `{"status":"success"}` after the whole download, so any read timeout must allow for it.

### 7.5 Errors

`F-OLL-E1` body: a **string**, not an object (official):

```json
{"error":"the model failed to generate a response"}
```

Statuses: 400, 401 (cloud; can carry `signin_url`), 402, 403, 404 (`model 'x' not found`), 413, 429 (with `Retry-After` on some cloud endpoints), 499, 500, 502, 503 (queue full, `OLLAMA_MAX_QUEUE`). Retry 429, 502 and 503 (inference). Ollama's own `/v1` endpoints answer with the OpenAI error object, but the local cloud proxy can still return the string form there: **accept `error` as a string or an object on every server.**

Loading a model happens inside the request, so the first byte can take minutes. A first-token timeout must be longer than for hosted providers.

### 7.6 Ollama `/v1`

Chat Completions, Responses (stateless only), Embeddings, Models. Not supported: `tool_choice`, `logit_bias`, `n`, `user`, `logprobs`, image URLs. Reasoning is in `reasoning` (message and delta); `reasoning_effort` is accepted. The context size, `keep_alive` and pull are available only in the native API, which is why a native adapter is worth having.

Sources: https://docs.ollama.com/api/chat.md, `/api/errors.md`, `/api/streaming.md`, `/api/usage.md`, `/api/embed.md`, `/api/pull.md`, `/capabilities/thinking.md`, `/api/openai-compatibility.md`; https://github.com/ollama/ollama/blob/main/docs/api.md, `api/types.go`, `server/routes.go`, `openai/openai.go`.

## 8. Compatible servers (Chat Completions dialect)

### 8.1 Overview

| Server | Base URL | Token limit field | Reasoning out | Reasoning in | Usage in a stream |
|---|---|---|---|---|---|
| OpenAI | `https://api.openai.com/v1` | `max_completion_tokens` | none | `reasoning_effort` | on request; own chunk, empty `choices` |
| OpenRouter | `https://openrouter.ai/api/v1` | both | `reasoning`, `reasoning_details[]` | `reasoning{effort,max_tokens,enabled,exclude}` or `reasoning_effort` | always; last chunk, **one** choice |
| DeepSeek | `https://api.deepseek.com` | `max_tokens` | `reasoning_content` | `thinking{type}`, `reasoning_effort` | always; on the last content chunk |
| Groq | `https://api.groq.com/openai/v1` | `max_completion_tokens` (`max_tokens` deprecated) | `reasoning` | `reasoning_effort`, `reasoning_format` or `include_reasoning` | place Unknown |
| Mistral | `https://api.mistral.ai/v1` | `max_tokens` | `thinking` chunks inside `content` | `reasoning_effort` | `usage` on a chunk; when is Unknown |
| vLLM | `http://host:8000/v1` | both (`max_tokens` deprecated) | `reasoning` (before: `reasoning_content`) | `reasoning_effort`, `chat_template_kwargs` | on request |
| LM Studio | `http://localhost:1234/v1` | `max_tokens` | `reasoning` for gpt-oss, `reasoning_content` for DeepSeek R1 | `reasoning.effort` on Responses | on request (`include_usage`) |
| llama.cpp | `http://localhost:9931/v1` | both | `reasoning_content` | `reasoning_effort`, `chat_template_kwargs`, `reasoning_format` | on request; own chunk, empty `choices` |
| Ollama `/v1` | `http://localhost:11434/v1` | both | `reasoning` | `reasoning_effort` | on request |

| Server | Structured output | Tools | Error body |
|---|---|---|---|
| OpenAI | `json_schema` strict, `json_object` | full | object, `code` string |
| OpenRouter | per endpoint; set `provider.require_parameters:true` | per endpoint | object, `code` **number**, `metadata` |
| DeepSeek | **`json_object` only** | strict only on `https://api.deepseek.com/beta` | shape Unknown |
| Groq | `json_schema`; strict on some models | not together with structured output | `{message,type}`, `failed_generation` |
| Mistral | `json_schema`, `json_object` | `tool_choice` adds `any` | 422 with `detail[]` |
| vLLM | `json_schema`, `json_object`, `structured_outputs{…}` | needs server flags | object, `code` number |
| LM Studio | `json_schema` | `none`, `auto`, `required` (llama.cpp engine only) | OpenAI form |
| llama.cpp | `json_schema`, `json_object` + `schema` | needs a fitting template (`--jinja`) | object, `code` number |

**Rules that cover all of them:**

- Read reasoning from `reasoning_details`, else `reasoning`, else `reasoning_content`, else `thinking` chunks. The same text can be present twice; do not add them together.
- Read `error` as string or object, and `error.code` as string, number or null.
- Send `system`, not `developer`, to anything but OpenAI (DeepSeek does not document `developer`; most local chat templates know only `system` — inference).
- Keep these as data in a per-server profile: name of the token field, reasoning field, whether `json_schema` works, whether `stream_options` may be sent, whether reasoning must be replayed. Detection at run time is not possible from documented endpoints (inference).
- Structured output without server support: put the schema in the prompt, use `json_object` if there is one, validate, and ask again on failure.

### 8.2 OpenRouter

- Errors after the start come under HTTP 200. Non-streaming: a body with only `error` and an `id`, or `choices[0].error`. Streaming: a chunk with a top-level `error` and `finish_reason:"error"`, after which the stream ends. On its Responses endpoint: `response.failed` with an extra `error_type`, or the flat `error` event.
- `metadata.error_type` is the stable code: `rate_limit_exceeded`, `provider_overloaded`, `provider_unavailable`, `context_length_exceeded`, `max_tokens_exceeded`, `authentication`, `payment_required`, `permission_denied`, `server` and others.
- Headers: `X-Generation-Id`; `Retry-After` on 429, 503 and some 402; `X-RateLimit-Reset` in epoch **milliseconds**; `X-Should-Retry`.
- Usage adds `cost`, `cost_details`, `is_byok`. The final usage chunk repeats `finish_reason`: do not report the end twice.
- `reasoning_details[]` types: `reasoning.text{text,signature}`, `reasoning.summary{summary}`, `reasoning.encrypted{data}`, each with `id`, `format`, `index`. In a stream concatenate by `index`; send the list back unmodified on the assistant message.
- Empty content with `finish_reason:"length"` means that reasoning used the whole budget; a retry does not help.

`F-OR-1` error (official) and `F-OR-S1` error in a stream (official):

```json
{"error":{"code":429,"message":"Rate limit exceeded","metadata":{"error_type":"rate_limit_exceeded","provider_code":"rate_limited"}}}
```

```text
: OPENROUTER PROCESSING

data: {"id":"gen-abc123","object":"chat.completion.chunk","created":1234567890,"model":"openai/gpt-4o","provider":"OpenAI","error":{"code":429,"message":"Rate limit exceeded","metadata":{"error_type":"rate_limit_exceeded"}},"choices":[{"index":0,"delta":{"content":""},"finish_reason":"error"}]}
```

`F-OR-2` reasoning (official) and `F-OR-3` a usage chunk (official):

```json
{"choices":[{"message":{"role":"assistant","content":"Based on my analysis, I recommend the following approach...","reasoning_details":[{"type":"reasoning.summary","summary":"Analyzed the problem by breaking it into components","id":"reasoning-summary-1","index":0},{"type":"reasoning.text","text":"Let me work through this systematically:\n1. First consideration...\n2. Second consideration...","signature":null,"id":"reasoning-text-1","index":1}]}}]}
```

```json
{"object":"chat.completion.chunk","usage":{"completion_tokens":2,"completion_tokens_details":{"reasoning_tokens":0},"cost":0.95,"cost_details":{"upstream_inference_cost":19},"prompt_tokens":194,"prompt_tokens_details":{"cached_tokens":0,"cache_write_tokens":100,"audio_tokens":0},"total_tokens":196}}
```

Sources: https://openrouter.ai/docs/api_reference/errors-and-debugging.md, https://openrouter.ai/docs/api_reference/streaming.md, https://openrouter.ai/docs/guides/best-practices/reasoning-tokens.md, https://openrouter.ai/openapi.json

### 8.3 DeepSeek

- Models `deepseek-flash` and `deepseek-v4-pro`. Thinking is **on** by default: `"thinking":{"type":"disabled"}` turns it off. `reasoning_effort`: `none`, `low`, `high`, `max`.
- When the request has `tools`, `reasoning_content` of **all** earlier assistant turns must be sent back, otherwise 400. Without tools it is ignored.
- In thinking mode `tool_choice` `required` or a named tool gives 400, and temperature and penalties are ignored.
- `json_object` needs the word "json" in the prompt and can still return only white space.
- `finish_reason` adds `insufficient_system_resource` and `aborted`. Usage adds `prompt_cache_hit_tokens` and `prompt_cache_miss_tokens`.
- Keep-alive before the start: empty lines in a non-streaming body, `: keep-alive` in a stream. Skip leading white space before parsing JSON. The connection closes after 10 minutes without a start.
- Retry 429 (concurrency), 500, 503, 504; 402 means no balance.

`F-DS-S1` (trimmed; official stream without its middle chunks):

```text
data: {"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion.chunk","created":1793084907,"model":"deepseek-flash","system_fingerprint":"e72d3c7f663d3e1383b00b3884cb4501","choices":[{"index":0,"delta":{"role":"assistant","content":""},"logprobs":null,"finish_reason":null}],"usage":null}

data: {"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion.chunk","created":1793084907,"model":"deepseek-flash","system_fingerprint":"e72d3c7f663d3e1383b00b3884cb4501","choices":[{"index":0,"delta":{"content":"Hello"},"logprobs":null,"finish_reason":null}],"usage":null}

data: {"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion.chunk","created":1793084907,"model":"deepseek-flash","system_fingerprint":"e72d3c7f663d3e1383b00b3884cb4501","choices":[{"index":0,"delta":{"content":""},"logprobs":null,"finish_reason":"stop"}],"usage":{"prompt_tokens":7,"completion_tokens":11,"total_tokens":18,"prompt_tokens_details":{"cached_tokens":0},"prompt_cache_hit_tokens":0,"prompt_cache_miss_tokens":7}}

data: [DONE]
```

`F-DS-1` message with reasoning (constructed from the documented fields):

```json
{"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion","created":1793084907,"model":"deepseek-flash","choices":[{"index":0,"message":{"role":"assistant","content":"9.8 is larger.","reasoning_content":"Compare 9.80 and 9.11."},"logprobs":null,"finish_reason":"stop"}],"usage":{"prompt_tokens":12,"completion_tokens":20,"total_tokens":32,"prompt_cache_hit_tokens":0,"prompt_cache_miss_tokens":12,"completion_tokens_details":{"reasoning_tokens":12}}}
```

Source: https://api-docs.deepseek.com/api/create-chat-completion and its guides on thinking mode, JSON output, tool calls, rate limit and error codes.

### 8.4 Groq

- 400 for `logprobs`, `top_logprobs`, `logit_bias`, `messages[].name` and `n` other than 1.
- `reasoning_format` `parsed`, `raw` or `hidden`, exclusive with `include_reasoning`. `raw` together with JSON mode or tools gives 400.
- Structured output cannot be combined with streaming or tools (stated on its page). Strict mode: `gpt-oss-20b`, `gpt-oss-120b`, `qwen3.8-27b`, `muse-spark-open`.
- Statuses beyond the usual: 422, 424, 498 (flex capacity), 499. `retry-after` comes only with 429. In `x-ratelimit-*`, `requests` counts per day and `tokens` per minute.
- Usage adds `queue_time`, `prompt_time`, `completion_time`, `total_time` in seconds. `x_groq.id` is the request id.

`F-GROQ-1` failed tool call, HTTP 400 (official) and `F-GROQ-2` result (trimmed text):

```json
{"error":{"message":"Invalid tool call generated","type":"invalid_request_error","failed_generation":{"reason":"Tool call arguments are not valid JSON","tool_call_id":"call_abc123","attempted_arguments":"{'location': 'New York'}"}}}
```

```json
{"id":"chatcmpl-f51b2cd2-bef7-417e-964e-a08f0b513c22","object":"chat.completion","created":1730241104,"model":"openai/gpt-oss-20b","choices":[{"index":0,"message":{"role":"assistant","content":"Fast language models have gained significant attention in recent years."},"logprobs":null,"finish_reason":"stop"}],"usage":{"queue_time":0.037493756,"prompt_tokens":18,"prompt_time":0.000680594,"completion_tokens":556,"completion_time":0.463333333,"total_tokens":574,"total_time":0.464013927},"system_fingerprint":"fp_179b0f92c9","x_groq":{"id":"req_01jbd6g2qdfw2adyrt2az8hz4w"}}
```

`failed_generation` is an object in this example; accept a string too (inference).

Sources: https://console.groq.com/docs/api-reference, `/docs/tool-use/local-tool-calling.md`, `/docs/structured-outputs`, `/docs/reasoning`, `/docs/errors`, `/docs/rate-limits`

### 8.5 Mistral

- `random_seed` instead of `seed`; `tool_choice` `auto`, `none`, `any`, `required` or a named tool; `reasoning_effort`; `prefix:true` on the last assistant message to continue it.
- `content` is a string **or an array of chunks**, in messages and in deltas. Reasoning is `{"type":"thinking","thinking":[{"type":"text","text"}],"signature","closed"}` and is replayed with its signature.
- `function.arguments` is a string or an object. `finish_reason`: `stop`, `length`, `model_length`, `error`, `tool_calls`.
- Embeddings use `output_dimension` and `output_dtype`.
- 422: `{"object":"Error","message","type","code":<int>,"param","detail":[{"loc":[…],"msg","type"}]}`. The same schema file also defines the plain form with only `detail`; accept both.

`F-MIS-1` delta with reasoning and `F-MIS-2` validation error (both constructed from the OpenAPI schemas):

```json
{"id":"cmpl-e5cc70bb28c444948073e77776eb30ef","object":"chat.completion.chunk","created":1702256327,"model":"mistral-medium-latest","choices":[{"index":0,"delta":{"content":[{"type":"thinking","thinking":[{"type":"text","text":"Check the verb."}],"closed":false}]},"finish_reason":null}]}
```

```json
{"object":"Error","message":"Input should be less than or equal to 1.5","type":"invalid_request_error","code":422,"param":"temperature","detail":[{"loc":["body","temperature"],"msg":"Input should be less than or equal to 1.5","type":"less_than_equal"}]}
```

Source: https://docs.mistral.ai/openapi.yaml

### 8.6 vLLM

- `reasoning` in message and delta; the server still accepts `reasoning_content` in input and renames it. Reasoning and automatic tool calls need a parser chosen at server start; `tool_choice:"required"` without one gives 400.
- Extra body fields: `top_k`, `min_p`, `repetition_penalty`, `stop_token_ids`, `chat_template_kwargs{"enable_thinking":false}`, `thinking_token_budget`, `include_reasoning`, `structured_outputs{"json"|"regex"|"choice"|"grammar"|"structural_tag"}`. The old `guided_*` fields were removed in v0.12.0.
- Without `strict:true` on a tool, `auto` calls are not constrained by a grammar: arguments can be invalid JSON.
- `stream_options` without `stream:true` is rejected (validator in its source). `stop_reason` names the matched stop string or token.
- Error: `{"error":{"message","type","param","code":<int>}}`. The form of an error in the middle of a stream: Unknown (not read). `prompt_tokens_details` is left out when empty.

`F-VLLM-1` (constructed from `ErrorResponse`):

```json
{"error":{"message":"The model `x` does not exist.","type":"NotFoundError","param":"model","code":404}}
```

Sources: https://github.com/vllm-project/vllm/tree/main/docs/features (`reasoning_outputs.md`, `structured_outputs.md`, `tool_calling.md`), `vllm/entrypoints/serve/engine/protocol.py`

### 8.7 llama.cpp server

- Authentication only with `--api-key`. `GET /health` needs no key. `GET /props` describes the model and the context.
- `response_format` takes the OpenAI wrapper, and also `{"type":"json_schema","schema":{…}}` and `{"type":"json_object","schema":{…}}`.
- `chat_template_kwargs`; `reasoning_effort:"none"` turns thinking off; `reasoning_format:"none"` leaves the tags in `content`; all sampling fields of `/completion` are accepted.
- The finish chunk has an empty `delta`; the usage chunk follows it with empty `choices`. The last chunk also has `timings` (`prompt_n`, `cache_n`, `predicted_n`, `predicted_per_second`, …).
- Tool calls stream argument pieces. `finish_reason` is `tool_calls` when a call was parsed.
- Error types: `invalid_request_error` 400, `authentication_error` 401, `permission_error` 403, `not_found_error` 404, `server_error` 500, `not_supported_error` 501, `unavailable_error` 503 (loading), `exceed_context_size_error` 400 with `n_prompt_tokens` and `n_ctx`. In a stream: `data: {"error":{…}}`.

`F-LCPP-1` error (official) and `F-LCPP-2` context error (constructed from source):

```json
{"error":{"code":401,"message":"Invalid API Key","type":"authentication_error"}}
```

```json
{"error":{"code":400,"message":"the request exceeds the available context size","type":"exceed_context_size_error","n_prompt_tokens":9000,"n_ctx":8192}}
```

`F-LCPP-S1` stream (constructed from `server-task.cpp` and `server-chat.cpp`):

```text
data: {"choices":[{"finish_reason":null,"index":0,"delta":{"reasoning_content":"Short answer."}}],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk"}

data: {"choices":[{"finish_reason":null,"index":0,"delta":{"content":"Hello"}}],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk"}

data: {"choices":[{"finish_reason":"stop","index":0,"delta":{}}],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk"}

data: {"choices":[],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk","usage":{"completion_tokens":48,"prompt_tokens":44,"total_tokens":92,"prompt_tokens_details":{"cached_tokens":0}},"timings":{"cache_n":0,"prompt_n":44,"predicted_n":48,"predicted_per_second":52.9}}

data: [DONE]
```

Sources: https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md, `server-common.cpp`, `server-task.cpp`, `server-chat.cpp`, `server-context.cpp`

### 8.8 LM Studio

- No authentication by default; from 0.4.0 an API token (`Authorization: Bearer`) can be required.
- `/v1/chat/completions`, `/v1/responses` (with `previous_response_id`), `/v1/embeddings`, `/v1/models`. It has a separate native API at `/api/v1`, not covered here.
- Structured output through `response_format.json_schema`; models under 7B are often not able to follow it (its docs).
- `delta.tool_calls` as in OpenAI: the first delta has `id` and `name`, later ones only `arguments`. A model without native tool support is prompted with a `[TOOL_REQUEST]` text format; a badly formed call then stays in `content`.
- Reasoning field by model: `reasoning` for gpt-oss, `reasoning_content` for DeepSeek R1. For other models: Unknown; read both.

Sources: https://lmstudio.ai/docs/developer/openai-compat (`/chat-completions`, `/responses`, `/structured-output`, `/tools`), https://lmstudio.ai/docs/developer/api-changelog, https://lmstudio.ai/docs/developer/core/authentication

## 9. Unknown, and what would settle it

| Unknown | Settled by |
|---|---|
| DeepSeek's error body | one request with a wrong key |
| Where Groq puts usage in a stream (`usage` or `x_groq.usage`) | one streamed request |
| Whether Mistral needs `stream_options` for usage | one streamed request |
| vLLM's error form in the middle of a stream | reading its serving source, or a local server |
| Whether a Responses stream ever ends with `[DONE]` at OpenAI | one streamed request |
| Real order of interleaved events with parallel tool calls and reasoning | recorded streams |

All `constructed` fixtures should be replaced by recorded traffic when keys and local servers are available.
