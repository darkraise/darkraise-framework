namespace Darkraise.Tests.Llm.OpenAiCompatible;

// Traffic of the Chat Completions dialect as the providers' documentation, schemas and sources describe it on 2026-12-31. The class
// says where it is from. A stream ends with the empty line that ends its last event.

// Copied from the documentation.
internal static class OfficialFixtures
{
    public const string F_CHAT_1_REQUEST = """
        {"model":"gpt-6-luna","messages":[{"role":"user","content":"What is the weather like in Boston today?"}],"tools":[{"type":"function","function":{"name":"get_current_weather","description":"Get the current weather in a given location","parameters":{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location"]}}}],"tool_choice":"auto","reasoning_effort":"none"}
        """;

    public const string F_CHAT_1 = """
        {"id":"chatcmpl-abc123","object":"chat.completion","created":1699896916,"model":"gpt-6-luna","choices":[{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":"{\n\"location\": \"Boston, MA\"\n}"}}]},"logprobs":null,"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":82,"completion_tokens":17,"total_tokens":99,"completion_tokens_details":{"reasoning_tokens":0,"accepted_prediction_tokens":0,"rejected_prediction_tokens":0}}}
        """;

    public const string F_CHAT_S1 = """
        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6.2-sol", "system_fingerprint": "fp_44709d6fcb", "choices":[{"index":0,"delta":{"role":"assistant","content":""},"logprobs":null,"finish_reason":null}]}

        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6.2-sol", "system_fingerprint": "fp_44709d6fcb", "choices":[{"index":0,"delta":{"content":"Hello"},"logprobs":null,"finish_reason":null}]}

        : Intermediate chat completion chunks omitted.

        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6.2-sol", "system_fingerprint": "fp_44709d6fcb", "choices":[{"index":0,"delta":{},"logprobs":null,"finish_reason":"stop"}]}

        data: [DONE]


        """;

    public const string F_OR_1 = """
        {"error":{"code":429,"message":"Rate limit exceeded","metadata":{"error_type":"rate_limit_exceeded","provider_code":"rate_limited"}}}
        """;

    public const string F_OR_S1 = """
        : OPENROUTER PROCESSING

        data: {"id":"gen-abc123","object":"chat.completion.chunk","created":1234567890,"model":"openai/gpt-4o","provider":"OpenAI","error":{"code":429,"message":"Rate limit exceeded","metadata":{"error_type":"rate_limit_exceeded"}},"choices":[{"index":0,"delta":{"content":""},"finish_reason":"error"}]}


        """;

    public const string F_OR_2 = """
        {"choices":[{"message":{"role":"assistant","content":"Based on my analysis, I recommend the following approach...","reasoning_details":[{"type":"reasoning.summary","summary":"Analyzed the problem by breaking it into components","id":"reasoning-summary-1","index":0},{"type":"reasoning.text","text":"Let me work through this systematically:\n1. First consideration...\n2. Second consideration...","signature":null,"id":"reasoning-text-1","index":1}]}}]}
        """;

    public const string F_OR_3 = """
        {"object":"chat.completion.chunk","usage":{"completion_tokens":2,"completion_tokens_details":{"reasoning_tokens":0},"cost":0.95,"cost_details":{"upstream_inference_cost":19},"prompt_tokens":194,"prompt_tokens_details":{"cached_tokens":0,"cache_write_tokens":100,"audio_tokens":0},"total_tokens":196}}
        """;

    public const string F_GROQ_1 = """
        {"error":{"message":"Invalid tool call generated","type":"invalid_request_error","failed_generation":{"reason":"Tool call arguments are not valid JSON","tool_call_id":"call_abc123","attempted_arguments":"{'location': 'New York'}"}}}
        """;

    public const string F_LCPP_1 = """
        {"error":{"code":401,"message":"Invalid API Key","type":"authentication_error"}}
        """;

    public const string F_EMB_1 = """
        {"object":"list","data":[{"object":"embedding","embedding":[0.26726124,0.53452248,0.80178373],"index":0}],"model":"text-embedding-3-small","usage":{"prompt_tokens":2,"total_tokens":2}}
        """;

    public const string F_MOD_1 = """
        {"object":"list","first_id":"gpt-6.3-astra","last_id":"gpt-6-luna","has_more":false,"data":[{"id":"gpt-6.3-astra","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null},{"id":"gpt-6.2-sol","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null},{"id":"gpt-6-luna","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null}]}
        """;
}

// Copied from the documentation, with parts left out.
internal static class TrimmedFixtures
{
    public const string F_DS_S1 = """
        data: {"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion.chunk","created":1793084907,"model":"deepseek-flash","system_fingerprint":"e72d3c7f663d3e1383b00b3884cb4501","choices":[{"index":0,"delta":{"role":"assistant","content":""},"logprobs":null,"finish_reason":null}],"usage":null}

        data: {"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion.chunk","created":1793084907,"model":"deepseek-flash","system_fingerprint":"e72d3c7f663d3e1383b00b3884cb4501","choices":[{"index":0,"delta":{"content":"Hello"},"logprobs":null,"finish_reason":null}],"usage":null}

        data: {"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion.chunk","created":1793084907,"model":"deepseek-flash","system_fingerprint":"e72d3c7f663d3e1383b00b3884cb4501","choices":[{"index":0,"delta":{"content":""},"logprobs":null,"finish_reason":"stop"}],"usage":{"prompt_tokens":7,"completion_tokens":11,"total_tokens":18,"prompt_tokens_details":{"cached_tokens":0},"prompt_cache_hit_tokens":0,"prompt_cache_miss_tokens":7}}

        data: [DONE]


        """;

    public const string F_GROQ_2 = """
        {"id":"chatcmpl-f51b2cd2-bef7-417e-964e-a08f0b513c22","object":"chat.completion","created":1730241104,"model":"openai/gpt-oss-20b","choices":[{"index":0,"message":{"role":"assistant","content":"Fast language models have gained significant attention in recent years."},"logprobs":null,"finish_reason":"stop"}],"usage":{"queue_time":0.037493756,"prompt_tokens":18,"prompt_time":0.000680594,"completion_tokens":556,"completion_time":0.463333333,"total_tokens":574,"total_time":0.464013927},"system_fingerprint":"fp_179b0f92c9","x_groq":{"id":"req_01jbd6g2qdfw2adyrt2az8hz4w"}}
        """;
}

// Written from the schemas and sources, because nothing complete is published. To be replaced by recorded traffic.
internal static class ConstructedFixtures
{
    public const string F_CHAT_2 = """
        {"model":"gpt-6-luna","messages":[{"role":"user","content":"What is the weather like in Boston today?"},{"role":"assistant","content":null,"tool_calls":[{"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":"{\n\"location\": \"Boston, MA\"\n}"}}]},{"role":"tool","tool_call_id":"call_abc123","content":"{\"temperature\":7,\"unit\":\"celsius\"}"}],"reasoning_effort":"none"}
        """;

    public const string F_CHAT_3 = """
        {"model":"gpt-6.2-sol","messages":[{"role":"user","content":"She go to school."}],"response_format":{"type":"json_schema","json_schema":{"name":"proofread","strict":true,"schema":{"type":"object","properties":{"right":{"type":"string"}},"required":["right"],"additionalProperties":false}}}}
        """;

    public const string F_CHAT_S2 = """
        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{"role":"assistant","content":null,"tool_calls":[{"index":0,"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":""}}]},"logprobs":null,"finish_reason":null}],"usage":null}

        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{\"location\":"}}]},"logprobs":null,"finish_reason":null}],"usage":null}

        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"Boston, MA\"}"}}]},"logprobs":null,"finish_reason":null}],"usage":null}

        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"delta":{},"logprobs":null,"finish_reason":"tool_calls"}],"usage":null}

        data: {"id":"chatcmpl-123","object":"chat.completion.chunk","created":1694268190,"model":"gpt-6-luna","choices":[],"usage":{"prompt_tokens":82,"completion_tokens":17,"total_tokens":99}}

        data: [DONE]


        """;

    public const string F_DS_1 = """
        {"id":"071f229d-daa0-4557-a580-106a22e8df73","object":"chat.completion","created":1793084907,"model":"deepseek-flash","choices":[{"index":0,"message":{"role":"assistant","content":"9.8 is larger.","reasoning_content":"Compare 9.80 and 9.11."},"logprobs":null,"finish_reason":"stop"}],"usage":{"prompt_tokens":12,"completion_tokens":20,"total_tokens":32,"prompt_cache_hit_tokens":0,"prompt_cache_miss_tokens":12,"completion_tokens_details":{"reasoning_tokens":12}}}
        """;

    public const string F_MIS_1 = """
        {"id":"cmpl-e5cc70bb28c444948073e77776eb30ef","object":"chat.completion.chunk","created":1702256327,"model":"mistral-medium-latest","choices":[{"index":0,"delta":{"content":[{"type":"thinking","thinking":[{"type":"text","text":"Check the verb."}],"closed":false}]},"finish_reason":null}]}
        """;

    public const string F_MIS_2 = """
        {"object":"Error","message":"Input should be less than or equal to 1.5","type":"invalid_request_error","code":422,"param":"temperature","detail":[{"loc":["body","temperature"],"msg":"Input should be less than or equal to 1.5","type":"less_than_equal"}]}
        """;

    public const string F_VLLM_1 = """
        {"error":{"message":"The model `x` does not exist.","type":"NotFoundError","param":"model","code":404}}
        """;

    public const string F_LCPP_2 = """
        {"error":{"code":400,"message":"the request exceeds the available context size","type":"exceed_context_size_error","n_prompt_tokens":9000,"n_ctx":8192}}
        """;

    public const string F_LCPP_S1 = """
        data: {"choices":[{"finish_reason":null,"index":0,"delta":{"reasoning_content":"Short answer."}}],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk"}

        data: {"choices":[{"finish_reason":null,"index":0,"delta":{"content":"Hello"}}],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk"}

        data: {"choices":[{"finish_reason":"stop","index":0,"delta":{}}],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk"}

        data: {"choices":[],"created":1757141666,"id":"chatcmpl-ecQULm0WqPrftUqjPZO1CFYeDjGZNbDu","model":"qwen3","object":"chat.completion.chunk","usage":{"completion_tokens":48,"prompt_tokens":44,"total_tokens":92,"prompt_tokens_details":{"cached_tokens":0}},"timings":{"cache_n":0,"prompt_n":44,"predicted_n":48,"predicted_per_second":52.9}}

        data: [DONE]


        """;
}
