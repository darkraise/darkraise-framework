using System.Text;
using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.Http;

namespace Darkraise.Tests.Llm.Http;

public sealed class ErrorReaderTests
{
    // Each fixture of the research under its id: the status, the body, then what is made of it. "composed" marks those that the research
    // put together from a schema or a source; the others are from the providers' documentation.
    public static TheoryData<string, int, string, LlmErrorKind, string?, string> Fixtures() =>
        new()
        {
            {
                "A25",
                404,
                """
                {
                  "type": "error",
                  "error": { "type": "not_found_error", "message": "The requested resource could not be found." },
                  "request_id": "req_011CSHoEeqs5C35K2UUqR7Fy"
                }
                """,
                LlmErrorKind.NotFound,
                "not_found_error",
                "The requested resource could not be found."
            },
            {
                "A26",
                429,
                """
                {
                  "type": "error",
                  "error": {
                    "type": "rate_limit_error",
                    "message": "You have reached your API usage limits: ...",
                    "details": { "error_code": "enforced_spend_limit_reached" }
                  },
                  "request_id": "req_018EeWyXxfu5pfWkrYcMdjWG"
                }
                """,
                LlmErrorKind.Billing,
                "enforced_spend_limit_reached",
                "You have reached your API usage limits: ..."
            },
            {
                "G18",
                400,
                """{ "error": { "code": "invalid_request", "message": "The value 'invalid_tool_type_xyz' is not supported for 'type' at 'tools[0]'. ..." } }""",
                LlmErrorKind.InvalidRequest,
                "invalid_request",
                "The value 'invalid_tool_type_xyz' is not supported for 'type' at 'tools[0]'. ..."
            },
            {
                "G19",
                400,
                """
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
                """,
                LlmErrorKind.Authentication,
                "API_KEY_INVALID",
                "API key not valid. Please pass a valid API key."
            },
            {
                "F-ERR-1 composed",
                400,
                """{"error":{"message":"Invalid schema for response_format 'person': In context=(), 'additionalProperties' is required to be supplied and to be false.","type":"invalid_request_error","param":"text.format.schema","code":"invalid_json_schema"}}""",
                LlmErrorKind.InvalidRequest,
                "invalid_json_schema",
                "Invalid schema for response_format 'person': In context=(), 'additionalProperties' is required to be supplied and to be false."
            },
            {
                "F-OLL-E1",
                500,
                """{"error":"the model failed to generate a response"}""",
                LlmErrorKind.ServerError,
                null,
                "the model failed to generate a response"
            },
            {
                "F-OR-1",
                429,
                """{"error":{"code":429,"message":"Rate limit exceeded","metadata":{"error_type":"rate_limit_exceeded","provider_code":"rate_limited"}}}""",
                LlmErrorKind.RateLimited,
                "rate_limit_exceeded",
                "Rate limit exceeded"
            },
            {
                "F-GROQ-1",
                400,
                """{"error":{"message":"Invalid tool call generated","type":"invalid_request_error","failed_generation":{"reason":"Tool call arguments are not valid JSON","tool_call_id":"call_abc123","attempted_arguments":"{'location': 'New York'}"}}}""",
                LlmErrorKind.InvalidOutput,
                "invalid_request_error",
                "Invalid tool call generated"
            },
            {
                "F-MIS-2 composed",
                422,
                """{"object":"Error","message":"Input should be less than or equal to 1.5","type":"invalid_request_error","code":422,"param":"temperature","detail":[{"loc":["body","temperature"],"msg":"Input should be less than or equal to 1.5","type":"less_than_equal"}]}""",
                LlmErrorKind.InvalidRequest,
                "invalid_request_error",
                "Input should be less than or equal to 1.5"
            },
            {
                "F-MIS-2 composed, the plain form",
                422,
                """{"detail":[{"loc":["body","messages",0],"msg":"Field required","type":"missing"},{"msg":"Wrong"}]}""",
                LlmErrorKind.InvalidRequest,
                null,
                "body.messages.0: Field required; Wrong"
            },
            {
                "F-VLLM-1 composed",
                404,
                """{"error":{"message":"The model `x` does not exist.","type":"NotFoundError","param":"model","code":404}}""",
                LlmErrorKind.NotFound,
                "NotFoundError",
                "The model `x` does not exist."
            },
            {
                "F-LCPP-1",
                401,
                """{"error":{"code":401,"message":"Invalid API Key","type":"authentication_error"}}""",
                LlmErrorKind.Authentication,
                "authentication_error",
                "Invalid API Key"
            },
            {
                "F-LCPP-2 composed",
                400,
                """{"error":{"code":400,"message":"the request exceeds the available context size","type":"exceed_context_size_error","n_prompt_tokens":9000,"n_ctx":8192}}""",
                LlmErrorKind.ContextTooLong,
                "exceed_context_size_error",
                "the request exceeds the available context size"
            },
        };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Each_known_form_is_read(string id, int status, string body, LlmErrorKind kind, string? code, string message)
    {
        var error = new ErrorReader("").Read(status, Encoding.UTF8.GetBytes(body));

        Assert.True((kind, code, message, status) == (error.Kind, error.Code, error.Message, error.StatusCode), $"{id}: {error}");
        Assert.Equal(body, error.Body);
        Assert.Equal(
            id.StartsWith('A') ? JsonDocument.Parse(body).RootElement.GetProperty("request_id").GetString() : null,
            error.RequestId
        );
    }

    [Theory]
    [InlineData(300, LlmErrorKind.InvalidRequest)]
    [InlineData(400, LlmErrorKind.InvalidRequest)]
    [InlineData(401, LlmErrorKind.Authentication)]
    [InlineData(402, LlmErrorKind.Billing)]
    [InlineData(403, LlmErrorKind.PermissionDenied)]
    [InlineData(404, LlmErrorKind.NotFound)]
    [InlineData(408, LlmErrorKind.ServerError)]
    [InlineData(409, LlmErrorKind.ServerError)]
    [InlineData(413, LlmErrorKind.ContextTooLong)]
    [InlineData(422, LlmErrorKind.InvalidRequest)]
    [InlineData(429, LlmErrorKind.RateLimited)]
    [InlineData(498, LlmErrorKind.Overloaded)]
    [InlineData(500, LlmErrorKind.ServerError)]
    [InlineData(501, LlmErrorKind.InvalidRequest)]
    [InlineData(502, LlmErrorKind.ServerError)]
    [InlineData(503, LlmErrorKind.Overloaded)]
    [InlineData(504, LlmErrorKind.ServerError)]
    [InlineData(529, LlmErrorKind.Overloaded)]
    public void Without_a_code_the_status_decides(int status, LlmErrorKind expected)
    {
        var reader = new ErrorReader("");

        var empty = reader.Read(status, []);
        var page = reader.Read(status, "<html><h1>Sorry</h1></html>"u8);
        var unknown = reader.Read(status, """{"error":{"type":"a_new_error"}}"""u8);

        Assert.Equal([expected, expected, expected], [empty.Kind, page.Kind, unknown.Kind]);
        Assert.Contains($"HTTP {status}", empty.Message);
        Assert.Null(empty.Body);
        Assert.Equal("<html><h1>Sorry</h1></html>", page.Body);
        Assert.Equal("a_new_error", unknown.Code);
    }

    [Theory]
    [InlineData("project_spend_limit_exceeded", LlmErrorKind.Billing)]
    [InlineData("organization_usage_limit_exceeded", LlmErrorKind.Billing)]
    [InlineData("payment_required", LlmErrorKind.Billing)]
    [InlineData("slow_down", LlmErrorKind.RateLimited)]
    [InlineData("server_is_overloaded", LlmErrorKind.Overloaded)]
    [InlineData("context_length_exceeded", LlmErrorKind.ContextTooLong)]
    [InlineData("prohibited_content", LlmErrorKind.Refused)]
    [InlineData("image_safety", LlmErrorKind.Refused)]
    [InlineData("image_prohibited_content", LlmErrorKind.Refused)]
    [InlineData("image_dimensions_too_large", LlmErrorKind.InvalidRequest)]
    [InlineData("permission_denied", LlmErrorKind.PermissionDenied)]
    [InlineData("model_not_found", LlmErrorKind.NotFound)]
    [InlineData("deadline_exceeded", LlmErrorKind.ServerError)]
    [InlineData("malformed_function_call", LlmErrorKind.InvalidOutput)]
    [InlineData("unimplemented", LlmErrorKind.InvalidRequest)]
    [InlineData("failed_precondition", LlmErrorKind.InvalidRequest)]
    [InlineData("parameter_unknown", LlmErrorKind.InvalidRequest)]
    [InlineData("out_of_range", LlmErrorKind.InvalidRequest)]
    [InlineData("missing_thought_signature", LlmErrorKind.InvalidRequest)]
    [InlineData("no_image", LlmErrorKind.InvalidOutput)]
    [InlineData("cancelled", LlmErrorKind.Interrupted)]
    [InlineData("data_residency_mismatch", LlmErrorKind.InvalidRequest)]
    [InlineData("invalid_image_url", LlmErrorKind.InvalidRequest)]
    [InlineData("image_too_large", LlmErrorKind.InvalidRequest)]
    [InlineData("image_too_small", LlmErrorKind.InvalidRequest)]
    [InlineData("image_parse_error", LlmErrorKind.InvalidRequest)]
    [InlineData("image_file_too_large", LlmErrorKind.InvalidRequest)]
    [InlineData("image_file_not_found", LlmErrorKind.InvalidRequest)]
    [InlineData("unsupported_image_media_type", LlmErrorKind.InvalidRequest)]
    [InlineData("empty_image_file", LlmErrorKind.InvalidRequest)]
    [InlineData("failed_to_download_image", LlmErrorKind.InvalidRequest)]
    [InlineData("image_content_policy_violation", LlmErrorKind.Refused)]
    [InlineData("vector_store_timeout", LlmErrorKind.ServerError)]
    public void A_known_code_needs_no_status_and_wins_over_one(string code, LlmErrorKind expected)
    {
        var body = $$$"""{"error":{"code":"{{{code}}}","message":"m"}}""";

        Assert.Equal(expected, new ErrorReader("").Read(400, Encoding.UTF8.GetBytes(body)).Kind);
        Assert.Equal(expected, new ErrorReader("").Read(JsonText.Parse(body)).Kind);
    }

    [Theory]
    [InlineData("34s", 34.0)]
    [InlineData("0.250s", 0.25)]
    [InlineData("34", null)]
    [InlineData("-3s", null)]
    [InlineData("s", null)]
    public void The_details_of_google_tell_how_long_to_wait(string delay, double? seconds)
    {
        var body =
            $$$"""{"error":{"code":429,"message":"m","details":[{"@type":"type.googleapis.com/google.rpc.Help"},{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"{{{delay}}}"}]}}""";

        Assert.Equal(seconds, new ErrorReader("").Read(429, Encoding.UTF8.GetBytes(body)).RetryAfter?.TotalSeconds);
    }

    // The flat event of the Responses API, the number that OpenRouter gives under HTTP 200, and F-OLL-S4 from the middle of a stream.
    [Theory]
    [InlineData(
        """{"type":"error","code":"rate_limit_exceeded","message":"m","param":null,"sequence_number":1}""",
        LlmErrorKind.RateLimited,
        "rate_limit_exceeded",
        null
    )]
    [InlineData("""{"error":{"code":502,"message":"m"}}""", LlmErrorKind.ServerError, null, 502)]
    [InlineData("""{"error":{"code":402,"message":"m"}}""", LlmErrorKind.Billing, null, 402)]
    [InlineData("""{"error":{"code":700,"message":"m"}}""", LlmErrorKind.ServerError, null, null)]
    [InlineData("""{"error":"an error was encountered while running the model"}""", LlmErrorKind.ServerError, null, null)]
    [InlineData("""{"error":{"code":"invalid_prompt","message":"m"}}""", LlmErrorKind.InvalidRequest, "invalid_prompt", null)]
    [InlineData("""{"error":{"type":"overloaded_error"}}""", LlmErrorKind.Overloaded, "overloaded_error", null)]
    [InlineData("""{"error":[1]}""", LlmErrorKind.ServerError, null, null)]
    [InlineData("7", LlmErrorKind.ServerError, null, null)]
    public void An_error_under_a_success_is_read_without_the_status(string json, LlmErrorKind kind, string? code, int? status)
    {
        var error = new ErrorReader("").Read(JsonText.Parse(json), 200);

        Assert.Equal((kind, code, status), (error.Kind, error.Code, error.StatusCode));
        Assert.NotEqual("", error.Message);
    }

    [Theory]
    [InlineData("input length is longer than the context length")]
    [InlineData("the input length exceeds the context length")]
    [InlineData("input after truncation exceeds maximum context length")]
    [InlineData("input exceeds maximum context length and cannot be truncated further")]
    public void Ollama_says_in_words_that_the_prompt_is_too_long(string message)
    {
        var body = Encoding.UTF8.GetBytes($$"""{"error":"{{message}}"}""");

        Assert.Equal(LlmErrorKind.ContextTooLong, new ErrorReader("").Read(400, body).Kind);
    }

    [Fact]
    public void A_request_id_that_would_break_the_log_is_dropped()
    {
        var body = """{"error":{"message":"m"},"request_id":"req_1\nWarning: forged"}"""u8;

        Assert.Null(new ErrorReader("").Read(400, body).RequestId);
    }
}
