namespace Darkraise.Tests.Llm.Anthropic;

// The examples of the research, by their ids. Those of the first class stand on the pages of Anthropic's documentation; those of the
// second were put together from its schema and have not been seen on the wire.
internal static class AnthropicDocFixtures
{
    public const string A02 = """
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
        """;

    public const string A03 = """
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
        """;

    public const string A05 = """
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
        """;

    public const string A06 = """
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
        """;

    public const string A08 = """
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
        """;

    public const string A12 = """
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
        """;

    public const string A13 = """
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
        """;

    public const string A14 = """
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
        """;

    public const string A16 = """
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
        """;

    public const string A19 = """
        {
          "usage": {
            "input_tokens": 2048,
            "cache_read_input_tokens": 1800,
            "cache_creation_input_tokens": 248,
            "output_tokens": 503,
            "cache_creation": { "ephemeral_5m_input_tokens": 148, "ephemeral_1h_input_tokens": 100 }
          }
        }
        """;

    public const string A20 = """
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


        """;

    public const string A21 = """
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


        """;

    public const string A22 = """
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


        """;

    public const string A23 = """
        event: error
        data: {"type": "error", "error": {"type": "overloaded_error", "message": "Overloaded"}}


        """;

    public const string A24 = """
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
        """;

    public const string A25 = """
        {
          "type": "error",
          "error": { "type": "not_found_error", "message": "The requested resource could not be found." },
          "request_id": "req_011CSHoEeqs5C35K2UUqR7Fy"
        }
        """;

    public const string A26 = """
        {
          "type": "error",
          "error": {
            "type": "rate_limit_error",
            "message": "You have reached your API usage limits: ...",
            "details": { "error_code": "enforced_spend_limit_reached" }
          },
          "request_id": "req_018EeWyXxfu5pfWkrYcMdjWG"
        }
        """;

    public const string A27 = """
        { "input_tokens": 2095 }
        """;

    public const string A28 = """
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
        """;
}

internal static class AnthropicComposedFixtures
{
    public const string A01 = """
        {
          "model": "claude-opus-5-6",
          "max_tokens": 1024,
          "system": "Answer in one word.",
          "messages": [{ "role": "user", "content": "Say hello." }]
        }
        """;

    public const string A04 = """
        {
          "role": "user",
          "content": [
            { "type": "image", "source": { "type": "base64", "media_type": "image/png", "data": "iVBORw0KGgo=" } },
            { "type": "text", "text": "What is in this picture?" }
          ]
        }
        """;

    public const string A11 = """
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
        """;

    public const string A15 = """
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
        """;

    public const string A17 = """
        { "type": "redacted_thinking", "data": "EmwKAhgBEgy3va3pzix/LafPsn4a" }
        """;

    public const string A18 = """
        {
          "model": "claude-opus-5-6",
          "max_tokens": 1024,
          "system": [
            { "type": "text", "text": "You translate game text. <long glossary>", "cache_control": { "type": "ephemeral", "ttl": "1h" } }
          ],
          "messages": [{ "role": "user", "content": "Translate line 1." }]
        }
        """;
}
