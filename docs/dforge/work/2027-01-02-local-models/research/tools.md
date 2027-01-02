# Tool calls with local models

Research of 2027-01-01. Engine read at commit 33483ed4cb of `/root/darkraise-framework-ai`.

Three kinds of statement are kept apart. **Source**: read in the named source. **Measured**: run here (section 9).
**Recommended**: my inference for the design; nothing of it was tried with a real model, because no weights were loaded.

## 1. Sources

Copies lie under `/root/.cache/darkraise-models/next/research/tools-src/`, called `S/` below. `T.jinja` is the full chat template of a model;
the texts of sections 2 and 3 come from it, and section 10 showed each one rendered.

| Source | Revision, date | Copy |
| --- | --- | --- |
| github.com/huggingface/transformers | bca8e2bce57fcb10b418a54c37b8585d35449c16, 2026-12-31 | `S/transformers` |
| github.com/ggml-org/llama.cpp | 1eaa3059aaa0c7d61c950bf6a35657cec2582816, 2027-01-01 | `S/llama.cpp` |
| github.com/vllm-project/vllm | 492aa8a8269804b2ac1b926d9cbbf435186cfc6a, 2026-12-22 | `S/web/vllm_*` |
| github.com/mistralai/mistral-common | 9db9a26128ca9956cede7d59a5d5d37ae4fea330, 2026-12-23 | `S/web/mc_*.py` |
| github.com/meta-llama/llama-models, `models/llama3_2/text_prompt_format.md`, `models/llama3_1/prompt_format.md` | a059b09c423d05633c039e1874581da5f855b044, 2026-12-25 | `S/web/llama32_text.md`, `llama31.md` |
| github.com/google-gemma/cookbook, `.archive/Gemma/[Gemma_3]Function_Calling_with_HF.ipynb` | 847b986df334ce361694b58d5a9d633d4a044150 | `S/web/nb_hf.ipynb` |
| philschmid.de/gemma-function-calling (a Google engineer's page) | read 2027-01-01 | `S/web/phil.html` |

Models on huggingface.co (revision, date where noted); copies in `S/hf/<org>__<model>/`:

| Model | Revision |
| --- | --- |
| Qwen/Qwen3-0.6B, -8B (same template) | c1899de289a04d12100db370d81485cdf75e47ca (2025-07-26), b968826d9c46dd6066d109eabc6255188de91218 |
| Qwen/Qwen2.5-7B-Instruct | a09a35458c702b33eeacc393d103063234e8bc28 |
| Qwen/Qwen3.5-0.8B, -2B, -4B, -9B (2026-03-02) | 2fc06364715b967f1860aea9cf38778875588b17, 15852e8c16360a2fea060d615a32b45270f8a8fc, 851bf6e806efd8d0a36b00ddf55e13ccb7b8cd0a, c202236235762e1c871ad0ccb60c8ee5ba337b9a |
| unsloth/Llama-3.2-3B-Instruct, unsloth/Meta-Llama-3.1-8B-Instruct | 006f5dcd1393c3add266de40994ba96225e9689d (2025-06-02), a2856192dd7c25b842431f39c179a6c2c2f627d1 (2025-02-15) |
| mistralai/Mistral-7B-Instruct-v0.3 | c170c708c41dac9275d15a8fff4eca08d52bab71 (2025-12-03) |
| mistralai/Mistral-Nemo-Instruct-2407, Ministral-8B-Instruct-2410 (same template) | 04d8a90549d23fc6bd7f642064003592df51e9b3 (2025-07-28), 2f494a194c5b980dfb9772cb92d26cbb671fce5a |
| mistralai/Ministral-3-8B-Instruct-2512, -3B | d2ff65a33fc5f72d77a65a2bc366feefd44ca320, d07744a1b69c36ce86636d90ac03c7ca710d40d4 (2026-11-24) |
| tencent/Hunyuan-4B-Instruct, -1.8B, -7B | 167d1128f3f49ab2b644afe494428526309f12cb (2025-10-31), de940610ab5d45b4fedbd37e08444d0dc502837c, 6fd6ecb05e76589bc43b79f49e3619445c6b4593 |
| tencent/HY-MT1.5-1.8B, Hunyuan-MT-7B | dbad03788f49709801014c95d481a514c272ca52 (2026-01-01), 9305c78383f0bcc94358e08667ee2c76107877e3 |
| unsloth/gemma-3-4b-it | bf46152c47f5dd20b896357cb51abc4c03b8ee8c (2025-05-12) |

The repositories of meta-llama and google need a login, so those templates are unsloth's copies. Mistral-Small-3.2 has no template
in its repository; llama.cpp ships `S/llama.cpp/models/templates/Mistral-Small-3.2-24B-Instruct-2506.jinja`.

## 2. The input that every template takes

`tools`: a list of `{"type":"function","function":{"name":…,"description":…,"parameters":<JSON Schema>}}`.
`messages`: an assistant message has `content`, optionally `reasoning_content`, and `tool_calls`, a list of
`{"id":…,"type":"function","function":{"name":…,"arguments":<mapping>}}`. A result is its own message:
`{"role":"tool","name":…,"tool_call_id":…,"content":<text>}`.

What transformers' `tojson` does (`S/transformers/src/transformers/utils/chat_template_utils.py`, `_compile_jinja_template`):
`json.dumps` with `ensure_ascii=False`, separators `", "` and `": "`, members in the given order, `/`, `<` and `>` not escaped.

Rules for the messages that we give:

- `arguments` is a **mapping**, never text. Qwen3.5 (`arguments|items`), Llama and Nemo need it; Qwen3 and HunYuan take both.
- `tool_calls` is only set when there are calls. Llama tests `'tool_calls' in message`.
- `content` is `""`, not none, when there is only a call.
- Qwen: give `reasoning_content` as text always, also when empty. Otherwise the template splits `content` at `</think>`, which a
  text can contain.

## 3. The forms

### 3.1 Token ids of the marks (source: `added_tokens_decoder`; Ministral 3: head of `tokenizer.json`)

| Model | Marks | `special` |
| --- | --- | --- |
| Qwen2.5 | `<tool_call>` 151657, `</tool_call>` 151658; the `<tool_response>` tags are no tokens | false |
| Qwen3 | the same, `<tool_response>` 151665, `</tool_response>` 151666, `<think>` 151667, `</think>` 151668 | false |
| Qwen3.5 | `<tool_call>` 248058/248059, `<tool_response>` 248066/248067, `<think>` 248068/248069 | false |
| HunYuan 1.8B, 4B, HY-MT1.5 | `<think>` 120029/120030, `<tool_call>` 120033/120034, `<tool_calls>` 120035/120036, `<tool_response>` 120037/120038, `<tool_responses>` 120041/120042 | false |
| Mistral 7B v0.3 | `[TOOL_CALLS]` 5, `[AVAILABLE_TOOLS]` 6/7, `[TOOL_RESULTS]` 8/9 | true |
| Nemo, Ministral 8B | `[AVAILABLE_TOOLS]` 5/6, `[TOOL_RESULTS]` 7/8, `[TOOL_CALLS]` 9 | true |
| Ministral 3 | as Nemo, and `[SYSTEM_PROMPT]` 17/18, `[TOOL_CONTENT]` 19, `[ARGS]` 32, `[CALL_ID]` 33 | true |
| Llama 3.1, 3.2 | `<\|eom_id\|>` 128008, `<\|eot_id\|>` 128009, `<\|python_tag\|>` 128010 | true |
| Gemma 3 | none | |

Ids are found by the text of the mark in the vocabulary, never written into code. `<function=`, `<parameter=`, `</parameter>`,
`</function>` and `<tools>` are plain text everywhere.

Ends (`generation_config.json`): Qwen3 151645 and 151643; Llama 128001, 128008, 128009, so `<|eom_id|>` already ends the answer;
Mistral 2; HunYuan-4B 120020 (`<｜hy_place▁holder▁no▁2｜>`); Gemma 3 1 and 106. Qwen3.5 has no such file; its `eos_token` is `<|im_end|>`.

### 3.2 Qwen2.5, Qwen3 and the "Hermes" form: tag with JSON

System turn: the system text, `\n\n`, then

(Left out here: the text, which names the tools as one line of JSON each between `<tools>` tags and describes the call. It is in the files of the model.)

Call: `<tool_call>\n{"name": "N", "arguments": {…}}\n</tool_call>`. A `\n` stands before it when text or another call precedes.
Results: consecutive tool messages share one user turn, each as `\n<tool_response>\n…\n</tool_response>` behind `<|im_start|>user`.

Qwen3 keeps reasoning only behind the last real user message. A user message that begins with `<tool_response>` and ends with
`</tool_response>` is not counted as one. `enable_thinking=false` appends `<think>\n\n</think>\n\n`.

### 3.3 Qwen3.5 (also Qwen3-Coder): tag with parameters

The tools stand **before** the system text. The exact text is in section 10. Call:

```
<tool_call>
<function=N>
<parameter=K>
VALUE
</parameter>
</function>
</tool_call>
```

`\n\n` stands before the first call when text precedes, `\n` between calls. VALUE is `tojson` for a mapping or list and Python's
text otherwise, so the history shows `True`, `False` and `None`, not `true`. Results are as in Qwen3, trimmed.

- Default of thinking: 4B and 9B open `<think>\n` unless `enable_thinking` is false; 0.8B and 2B write an empty, closed block unless
  it is true.
- The template raises without a message, without a real user query, and for a system message that is not first.

### 3.4 Mistral: three forms

| | v3: 7B v0.3, Nemo, Ministral 8B | v11: Small 3.2 | v13: Ministral 3 |
| --- | --- | --- | --- |
| Tools | before the **last** user turn | before the last user turn | before the **first** user turn |
| Call | `[TOOL_CALLS][{"name": "N", "arguments": {…}, "id": "9chars"}, …]</s>` | `[TOOL_CALLS]N[CALL_ID]9chars[ARGS]{…}` repeated, `</s>` | `[TOOL_CALLS]N[ARGS]{…}` repeated, `</s>` |
| Result | `[TOOL_RESULTS]{"content": X, "call_id": "9chars"}[/TOOL_RESULTS]` | `[TOOL_RESULTS]9chars[TOOL_CONTENT]text[/TOOL_RESULTS]` | `[TOOL_RESULTS]text[/TOOL_RESULTS]` |
| Text beside calls | dropped by the template | dropped by the template | kept |

Tools are `[AVAILABLE_TOOLS][…][/AVAILABLE_TOOLS]`. 7B v0.3 has a space behind each opening mark.

- Ids have exactly 9 letters or digits in v3 and v11; the template raises otherwise.
- The v3 template writes text members of a tool **without escaping**, so a quote in a description breaks the JSON (section 10).
  mistral-common uses `json.dumps`, which is right. Give a description whose JSON escapes are already made (`\"`, `\\`, `\n`).
- v3 results: mistral-common reads the content as JSON and, if it is none, writes it as a JSON string (`_parse_tool_content`). The
  template writes it as it is, so `12:00` gives broken JSON. Give content that is valid JSON as it is, and any other as a JSON string.
- v3 compares `message == user_messages[-1]`, so two equal user messages both get the tools.
- v3 puts the system text into the user turn, and only when that is the **last** message: behind a tool result it is gone (section 10).
  v11 and v13 have `[SYSTEM_PROMPT]…[/SYSTEM_PROMPT]` at the beginning, with a long default text when there is no system message.

### 3.5 Llama 3.1, 3.2, 3.3: bare JSON

The system turn begins with `Environment: ipython\n` when there are tools. By default the tools go into the first user turn:

(Left out here: the text, with each tool as `tojson(indent=4)`. It is in the files of the model.)

Call: `{"name": "N", "parameters": {…}}<|eot_id|>`. The key is **`parameters`**. There is no mark. Two calls raise
"This model only supports single tool-calls at once!". Result: role `ipython`, the content as a JSON string, `<|eot_id|>`.

Meta's documents also show: for 1B and 3B a Python list `[get_weather(city='San Francisco', metric='celsius')]<|eot_id|>`; for 3.1
`<|python_tag|>{…}<|eom_id|>` and `<function=N>{…}</function>`. The Python-list prompt in full:

(Left out here; the documents have it.)

### 3.6 HunYuan 1.8B and 4B Instruct

Behind the system text: `\n\n`, then

(Left out here: the text. It is in the files of the model.)

Call: ``<tool_calls><tool_call>N\n```json\n{…}\n```</tool_call>\n<tool_call>…</tool_call></tool_calls>`` and the end token.
Results: `<｜hy_User｜><tool_responses><tool_response>…</tool_response>\n<tool_response>…</tool_response></tool_responses><｜hy_Assistant｜>`.
A quirk: a new line separates tools only before the third and later ones.

**Hunyuan-7B-Instruct, Hunyuan-MT-7B and HY-MT1.5-1.8B have no tools in their templates**, although HY-MT1.5 has the tokens. They ignore
`tools`; 7B-Instruct writes results bare behind the answer. vLLM has another form for A13B, a mixture of experts: `<tool_calls>[{"name":…,"arguments":…}]</tool_calls>`.

### 3.7 Gemma 3: no form of its own

The template knows no tools and no tool role, raises unless user and assistant alternate, and puts the system text with `\n\n` before the
first user text. Prompts in use:

1. **tool_code** (Google's notebook and Schmid's page). In the user turn:

   (Left out here; the page has it.)

   Call: a `tool_code` block with `convert(amount=200000.0, currency="USD", new_currency="EUR")`. Result: a user turn with a `tool_output` block.

2. **Python list** (vLLM, `S/web/vllm_gemma3_pythonic.jinja`), in the first user turn behind the system text:

   (Left out here: the text of the template.)

   Results: a user turn with `<tool_response>\n…</tool_response>`.

3. **JSON** `{"name": function name, "parameters": dictionary of argument name and its value}`: Google's page described it for Gemma 3, as far as
   search results show. The page now covers Gemma 4 and the archive refused the request, so its exact text is **unknown**.

Google's notebook says: "Gemma-3 natively doesn't support Function calling at Inference". A small private benchmark
(github.com/gamemaker1/gemma3-function-calling-benchmarks, graded by another model) gives 27B 4.9, 12B 4.0, 4B 2.0 and 1B 0.5 of 5.

## 4. How calls are read back

### 4.1 transformers
`S/transformers/src/transformers/utils/chat_parsing/response_parser.py`, `token_ids.py`; fallbacks for models without their own rule in
`src/transformers/cli/serving/utils.py` (`_RESPONSE_TEMPLATE_FALLBACKS`).

- A model has regions with an open and a close mark and a content parser. Qwen3: `\s*<tool_call>` … `</tool_call>`, JSON. Qwen3.5:
  `\s*<tool_call>\s*<function=(?P<name>[^>\n]+)>` … `</function>\s*</tool_call>` with
  `<parameter=(?P<key>[^>\n]+)>\n?(?P<value>.*?)\n?</parameter>`.
- Values of Qwen3.5 are cast by the schema. Types are tried in order; a text, or a failed cast, keeps the raw text. Booleans take true, false, 1, 0
  in any case, null takes `null` and `None`, an integer also `3.0`.
- Streaming: text goes out except a tail that may begin a mark. **A call goes out whole when its region closes.** One that is cut off is dropped.
- Marks count by **token id** only. The same characters written by other tokens stay text.
- `apply_chat_template(…, sanitize_control_tokens=True)` keeps special tokens, and added tokens that the template writes, from arising in
  messages and tools. It is off by default.

### 4.2 llama.cpp
`S/llama.cpp/common/chat.cpp`, `common/parsers/qwen3-coder.cpp`, `common/parsers/ministral3.cpp`, `docs/autoparser.md`,
`docs/development/parsing.md`; test texts in `tests/test-chat.cpp` (Qwen3.5 from line 2470, Ministral 3 3041, Nemo 7477, tag with JSON 7667, Small 3.2 7850,
Llama 3.2 7925).

- One description makes both the parser and the grammar. The whole text is parsed again at each token and differences go out, so
  arguments also stream in parts.
- Auto: free text, and a **lazy grammar** from the trigger on. The trigger is the mark, or for bare JSON the pattern `\{\s*"name"\s*:`. What
  triggered is replayed into the grammar.
- Required: at least one call, text before it still allowed. No parallel calls: exactly one. None: neither grammar nor parser.
- Qwen3.5: a raw text ends at `\n</parameter>\n`; one `\n` behind `<parameter=K>` is removed and further line breaks are kept; other types are JSON by
  schema; required parameters in any order, then optional ones in any order; an empty text may have a single `\n`.
- **`<tool_call>` also ends an open `<think>`**, and `[TOOL_CALLS]` an open `[THINK]`.
- A response schema wins over tools; there are no calls then.
- Input is marked as in our engine: special tokens in text of a message are not parsed.
- Text that does not fit raises "The model produced output that does not match the expected … format".

## 5. What `Darkraise.Llm` already asks for

- `ChatOptions`: `Tools`, `ToolChoice` (null, `Auto`, `None`, `Required`, `ForTool(name)`), `ParallelToolCalls`, `OutputFormat`.
- `ChatTool.Name` is `^[a-zA-Z0-9_-]{1,64}$`, which no form can misread. `InputSchema` has an object at its root. `IsStrict` is true from `Create<T>` and
  false from the constructor. Typed tools check their arguments again.
- `ToolCallPart(Id, Name, Arguments)` is JSON text. `ChatUpdate.ToolCall` is a **complete** call; the interface has no parts of arguments.
- `HasOpenToolCall` marks a call that was cut off; `ChatSession` makes `Truncated` of it. Calls with a finish reason other than `ToolCalls` are an
  `InvalidResponse`.
- `ChatRequests.Validate` allows one tool message with one result for each call, in order. It does not check names of calls in the history.
- An option that only tunes and has no place becomes a warning; one that changes the meaning is `LlmErrorKind.Unsupported`. A failed result
  begins `Error: ` where the provider has no flag.
- `ToolCallIds.Choose` (`Llm/Http`) makes `call_<n>` or ids of an exact length. Inference may not use `Llm/Http`, which `-p:WithoutNet=true` leaves out:
  move it to `Llm`.

## 6. What `Darkraise.Inference` does today

- `LocalChatClient.FindUnsupported` refuses tools, tool parts and a tool choice. `ToMessages` gives only role and content.
- `ChatTemplate.Render` sets `tools` to none. Everything else is ready: `MarkedText` carries what came from a message through
  concatenation, slices and filters, `TemplateJson` marks its whole result when a part is from a message, and `TextTokenizer.Encode` finds special
  tokens in trusted ranges only.
- **Measured** with tools given to a scratch copy of the template code, compared with Jinja 3.1.6 over section 10: the same text byte for byte for
  Qwen3, Qwen3.5 (0.8B, 4B), Ministral 3, Hunyuan-4B, HY-MT1.5 and Llama 3.2. Only marks that the template wrote were trusted.
- **Measured** refusals at loading, and everything that each template needs:

| Template | Missing |
| --- | --- |
| Mistral 7B v0.3, Nemo, Ministral 8B | filter `selectattr("role", "equalto", "user")`; method `items()`; `for … in … if …` |
| Small 3.2 | `selectattr` as above |
| Llama 3.1 and 3.3 | `reject('equalto', 'code_interpreter')` |
| Qwen3-Coder | `for … in … if …` |
| Ministral 3 Reasoning 14B | `sort(attribute='type')` |
| Hunyuan-7B-Instruct | method `update`, perhaps more behind it |
| vLLM's Gemma template | `rejectattr`, perhaps more behind it |

  These models cannot be chatted with at all today without a template of the caller. With a loop condition, `loop.last` and `loop.index0` count only the
  elements that pass.
- `tojson` has no numbers with a fraction. Schemas and arguments need them: add a raw-number value that keeps the spelling of the source.
- `GeneratedText.Choose` draws without a mask and asks the matcher afterwards; `BeginConstraint` starts one behind the reasoning. A grammar that
  starts at a call fits there.
- `TokenTrie` has no bytes for control tokens, so no grammar can write `[TOOL_CALLS]`, `[ARGS]` or `[CALL_ID]`, and `TokenTextWriter` drops them.
  The marks of Qwen and HunYuan are not control tokens: they have bytes and appear in the text.
- `GenerationUpdate` and `GenerationResult` have no place for calls.

## 7. Recommended design

### 7.1 Forms

| Form | Models | Found by, in the source of the template |
| --- | --- | --- |
| `TaggedJson` | Qwen2.5, Qwen3, Hermes | `<tool_call>` and `arguments` (the source writes its quotes as `\"`) |
| `TaggedParameters` | Qwen3.5, Qwen3-Coder | `<tool_call>` and `<function=` and `<parameter=` |
| `MistralList` | 7B v0.3, Nemo, Ministral 8B | `[TOOL_CALLS]` |
| `MistralNamed`, with or without ids | Small 3.2, Ministral 3 | `[TOOL_CALLS]` and `[ARGS]`; ids when `[CALL_ID]` is there |
| `BareJson` | Llama 3.1 to 3.3 | `ipython` and `"parameters": ` |
| `HunYuan` | 1.8B, 4B Instruct | `<tool_calls>` and `<tool_call>` |
| `Prompted` | Gemma 3, HunYuan-7B, any template that does not read `tools` | the template does not read the variable `tools` |

Test in this order and take the first that fits: `MistralNamed`, `MistralList`, `HunYuan`, `TaggedParameters`, `TaggedJson`, `BareJson`. **Measured**: this gives
the right form (none for FunctionGemma) for the 22 template files in `S/hf` and llama.cpp's Llama 3.1, 3.3 and Small 3.2. The form comes from the template, because a derived model keeps the template and changes its name. Let an
option name it, as with `ChatTemplate`. A template that reads `tools` in no known form is `Unsupported`: silently ignored tools are the worst outcome.

Order of work by value: `TaggedJson`, `TaggedParameters`, `HunYuan`, `BareJson`, then Mistral, then `Prompted`.

Leave out: Python lists, `builtin_tools`, `<|python_tag|>` code, `<function=N>{…}</function>`, A13B's list, FunctionGemma.

### 7.2 `Prompted`

The engine writes the tools into the system text, or the first user text where there is none. The results of one turn become one user message. This
text is mine, built from the published ones, and has to be tried:

```
You can call functions. To call one, answer only with this JSON and nothing else:
{"name": <function name>, "parameters": <object with the arguments>}
Call a function only when it is needed; otherwise answer in plain text.
These are the functions:
{one tool as JSON on each line}
```

History: the call as that JSON in an assistant message; a result as `{"function": "N", "result": <JSON string>}` in a user message. One call at
a time. Warn in the README that models under 12B are weak at it.

### 7.3 The constraint: free text first, then held

State machine for each answer, behind the reasoning:

1. **Free.** No mask. The answer is text, exactly as today.
2. **Start.** Where the mark is a token: the model draws its **id**. Bare JSON: the answer up to here matches `^\s*\{\s*"name"\s*:`; hold back text while it can still
   match, and replay the held bytes into the matcher. Without the `"name"` part, every JSON answer would be forced into a call.
3. **Held.** The grammar of the form. Ends are banned until it is complete. Stop texts do not count here.
4. **Behind a call.** Only another call or an end. `ParallelToolCalls == false` and `BareJson` allow only the end.

Grammars (`ARGS(t)` is the JSON Schema grammar of tool t, `ws` the existing rule `Space`):

```
TaggedJson        <tool_call> "\n" call(t) "\n" </tool_call> ( "\n" <tool_call> … )*
  call(t)         '{' ws '"name"' ':' ws '"N"' ',' ws '"arguments"' ':' ws ARGS(t) ws '}'
TaggedParameters  <tool_call> "\n<function=N>\n" param* "</function>\n" </tool_call> ( "\n" <tool_call> … )*
  param, text     "<parameter=K>\n" raw "\n</parameter>\n"      raw = any UTF-8 text without "\n</parameter>\n"
  param, other    "<parameter=K>\n" JSON(schema of K) "\n</parameter>\n"
HunYuan           <tool_calls> <tool_call> "N\n```json\n" ARGS(t) "\n```" </tool_call> ( "\n" <tool_call> … )* </tool_calls>
MistralList       [TOOL_CALLS] " "? "[" item ( ", " item )* "]"
  item            '{"name": "N", "arguments": ' ARGS(t) ( ', "id": "' [a-zA-Z0-9]{9} '"' )? '}'
MistralNamed      ( [TOOL_CALLS] "N" ( [CALL_ID] [a-zA-Z0-9]{9} )? [ARGS] ARGS(t) )+
BareJson          '{' ws '"name"' ':' ws '"N"' ',' ws '"parameters"' ':' ws ARGS(t) ws '}'
```

The name comes before the arguments, so the choice of the tool picks the schema. Names with a common beginning are no problem for the states.

Details that decide whether it works:

- **Control tokens.** Add a kind of `GrammarElement` for one token id. `GrammarStates.After` and `CreateMask` then take it beside the bytes. It also gives a true
  `</tool_call>`: a grammar over bytes alone also lets the model spell the mark with ordinary tokens. The alternative, one grammar for each part between two marks,
  needs no new element but more code in `GeneratedText`.
- **Raw texts of Qwen3.5.** "Anything without the delimiter" is an automaton over the prefixes of `\n</parameter>\n` with its failure links, one rule for each
  prefix: 14 rules. Each goes on with the next delimiter byte, or with any other byte to the rule of the longest prefix that is then open. In the value
  only valid UTF-8 may come. Values that end in `\n` have to work: llama.cpp has a regression test for it.
- **Types there.** Text by `type`; `enum` and `const` of texts as literals without quotes; a union with text takes raw text, and reading tries the other
  types first. `minLength`, `maxLength` and `format` on raw text: refuse for a strict tool, otherwise check behind the call. An optional parameter is left out, not null.
- **Order.** Members in the declared order, as `JsonSchemaGrammar` does. llama.cpp takes required ones in any order because Qwen does not always keep it; that
  needs a rule for each subset (2^n), so at most for n ≤ 5 and only if the declared order proves harmful.
- **Schemas that the grammar refuses.** A strict tool: `Unsupported` with the place that the exception names. Not strict: any JSON object and a warning. Never an
  unheld call for a strict tool.
- **Limits.** `Grammar.MaxElements` (10,000) holds for all tools of a request together. Over it: `Unsupported` that says so. Cache the constraint by form, tools, choice and
  parallel, beside the 32 schemas that `ConstraintFor` keeps.
- **No own text in the model's way.** The mask is only applied to a refused token, so a model that writes its usual form pays nothing.

### 7.4 Choice

| Choice | What happens |
| --- | --- |
| null, `Auto` | section 7.3 |
| `Required` | behind the reasoning the grammar holds from the first token, so the start mark comes at once. llama.cpp still allows text before; forcing is simpler and cannot run to the token limit without a call |
| `ForTool(N)` | as `Required`, with the grammar of N alone. All tools stay in the prompt, so its cached beginning stays usable |
| `None` | the tools stay in the prompt and the start token is banned. For `BareJson` and `Prompted` leave the tools out of the prompt |

With `OutputFormat` **and** tools: the first token behind the reasoning is either the start mark or the JSON of the schema; the grammar of both is a choice at its root.
This works for the forms whose start is a token. `BareJson` and `Prompted` give `Unsupported`.

Reasoning: `<tool_call>` by id ends an open reasoning and starts the call (as llama.cpp does). The reasoning itself is not held.

### 7.5 Results and streaming

- Read a call from the states of the matcher or from the bytes between its marks, never with a search over the whole answer.
- `TaggedParameters`: remove exactly one `\n` before and behind a value and build the JSON in the order of writing. Without a grammar cast as section 4.1 says.
- Push one `GenerationUpdate` with a complete call at its end mark. Hold white space before a possible call; drop it when the call comes, write it when not.
- Calls and a complete end: `FinishReason.ToolCalls`. The limit inside a call: `Length`, `HasOpenToolCall` and no part of the call as text. The limit behind a complete call:
  keep the call and report `Length`; the session then ends as `Truncated`.
- A call that cannot be read, possible only without a strict grammar: `InvalidOutput`, without the text of the model in the message.
- Ids: `call_<n>`, unique over the conversation. When `MistralList` or v11 is rendered, map every id of the history to nine digits, the same one for a call and its result. Ids
  that the model writes are read and thrown away.
- Names in the history come from the caller: check them with the rule for `ChatTool.Name` before they are rendered.

## 8. Keeping text from becoming a call or a token

1. **Into the prompt.** Names, descriptions, schemas, arguments, ids, results and messages are all `MarkedText.FromMessage`. Only what the template writes, and the
   role, is trusted. No special or added token can then arise from them, also not `<tool_call>` of Qwen, which is not `special` but is an added token. Test:
   put every added token of the vocabulary into each of these places and compare the count of special ids with that of a harmless text.
2. **Out of the model.** A call is only read from tokens that the model generated in this answer, never from the prompt. Where the mark is a token only its id starts a call;
   the same characters from other tokens stay text. Otherwise a model that repeats a hostile page would call a tool.
3. **`BareJson` and `Prompted` have no such mark.** An answer that quotes `{"name": "delete", …` at its very beginning is a call. Only at the beginning does it count; say this in the README.
4. **Marks that are plain text stay a gap.** `</tools>`, `<function=`, `\n</parameter>\n`, `<tool_response>` in Qwen2.5 and the fences can be imitated inside a result. The model
   may be misled; the engine is not, because it reads no calls from there. In the history of Qwen3.5 a raw argument that contains `\n</parameter>\n` looks like
   several parameters: accept it, because changing the text would change what the caller sent.
5. **JSON.** v3 of Mistral needs the escapes of section 3.4 in descriptions and results; without them a result can close its own JSON and add members. `Prompted` always writes results as JSON strings.
6. **Qwen's checks look at text.** A user message of the form `<tool_response>…</tool_response>` is not counted as a question: Qwen3.5 then refuses a conversation with no other one, and
   reasoning is placed differently. Report the template's error as today; nothing unsafe follows.
7. **What stays.** Arguments are chosen by a model that may have read hostile text. The schema holds their form, not their sense. Handlers check them like input from the network.

## 9. What was checked, and how

- Templates were rendered with Jinja 3.1.6 in transformers' settings (`trim_blocks`, `lstrip_blocks`, its `tojson`, `strftime_now` fixed to 2027-01-01). Input:
  `S/golden/input.json`; outputs: `S/golden/<model>.txt`, without a closing line break added. They can serve as golden data.
- The engine's template code was compiled outside of the repository, once unchanged and once with `tools` and the messages passed through. Nothing in the repository changed.
- To find what lies behind the first refusal, the refused construct was removed from a copy and the template parsed again. Those copies were parsed, not compared.
- Not checked: any answer of a real model, the speed of large tool grammars, and how often Qwen3.5 leaves the declared order.

## 10. Rendered conversations

Two tools, one system text, one question, two calls (Llama: one) and their results. `<BOS>` and `<EOS>` stand for the tokens; `<<END` ends each text and is no part of it.
Gemma 3 raises because of the tool role. `"Weather of a "city"."` in the Mistral v3 texts is the broken JSON of section 3.4.

The texts are left out here, because a prompt with tools is mostly the text of its template. `tools/inference/prompts.py show` prints them for the
templates that `models.py fetch templates` gets, and the tests hold their lengths and hashes.
