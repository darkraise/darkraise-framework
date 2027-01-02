namespace Darkraise.Tests.Llm.Gemini;

// Copied from Google's documentation, read on 2026-12-31. "..." stands where the pages shorten a value.
internal static class GeminiDocFixtures
{
    public const string G02 =
        """{"model":"gemini-4-hydrogen","store":false,"input":[{"type":"user_input","content":[{"type":"text","text":"Hello!"}]},{"type":"model_output","content":[{"type":"text","text":"Hi there! How can I help you today?"}]},{"type":"user_input","content":[{"type":"text","text":"What is the capital of France?"}]}]}""";

    public const string G03 =
        """{"created":"2025-11-26T12:25:15Z","id":"v1_ChdPU0F4YWFtNkFwS2kxZThQZ05lbXdROBIXT1NBeGFhbTZBcEtpMWU4UGdOZW13UTg","model":"gemini-4-hydrogen","object":"interaction","status":"completed","steps":[{"type":"model_output","content":[{"type":"text","text":"Hello! I'm functioning perfectly and ready to assist you.\n\nHow are you doing today?"}]}],"updated":"2025-11-26T12:25:15Z","usage":{"input_tokens_by_modality":[{"modality":"text","tokens":7}],"total_cached_tokens":0,"total_input_tokens":7,"total_output_tokens":20,"total_thought_tokens":22,"total_tokens":49,"total_tool_use_tokens":0}}""";

    public const string G04 =
        """{"model":"gemini-4-hydrogen","input":[{"type":"user_input","content":[{"type":"text","text":"What is in this picture?"},{"type":"image","data":"BASE64_ENCODED_IMAGE","mime_type":"image/png"}]}]}""";

    public const string G07 =
        """{"model":"gemini-4-hydrogen","tools":[{"type":"function","name":"get_weather","description":"Get the current weather in a given location","parameters":{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"}},"required":["location"]}}],"input":"What is the weather like in Boston, MA?"}""";

    public const string G08 =
        """{"created":"2025-11-26T12:22:47Z","id":"v1_ChdPU0F4YWFtNkFwS2kxZThQZ05lbXdROBIXT1NBeGFhbTZBcEtpMWU4UGdOZW13UTg","model":"gemini-4-hydrogen","object":"interaction","status":"requires_action","steps":[{"name":"get_weather","type":"function_call","arguments":{"location":"Boston, MA"},"id":"gth23981"}],"updated":"2025-11-26T12:22:47Z"}""";

    public const string G10 = """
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


        """;

    public const string G11 = """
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


        """;

    public const string G18 =
        """{"error":{"code":"invalid_request","message":"The value 'invalid_tool_type_xyz' is not supported for 'type' at 'tools[0]'. ..."}}""";

    public const string G19 =
        """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID","domain":"googleapis.com","metadata":{"service":"generativelanguage.googleapis.com"}},{"@type":"type.googleapis.com/google.rpc.LocalizedMessage","locale":"en-US","message":"API key not valid. Please pass a valid API key."}]}}""";

    // Examples of single events, which are not one stream.
    public const string G12 = """
        {"index": 0, "delta": {"type": "thought_summary", "content": {"type": "text", "text": "I need to find the GCD..."}}, "event_type": "step.delta"}
        {"index": 2, "event_type": "step.stop", "usage": {"total_tokens": 4650, "total_input_tokens": 3577, "total_output_tokens": 305, "total_cached_tokens": 0}, "step_usage": {"total_tokens": 303, "total_input_tokens": 31, "total_output_tokens": 3, "total_cached_tokens": 0}}
        {"error":{"message":"Deadline expired before operation could complete.","code":"gateway_timeout"},"event_type":"error"}
        """;
}

// Put together from the documented schemas, because the documentation has no whole example.
internal static class GeminiComposedFixtures
{
    public const string G05 =
        """{"model":"gemini-helium","store":false,"input":[{"type":"user_input","content":[{"type":"audio","data":"UklGRg==","mime_type":"audio/wav"},{"type":"document","uri":"https://generativelanguage.googleapis.com/v1beta/files/abc123","mime_type":"application/pdf"},{"type":"text","text":"Compare the recording with the document."}]}]}""";

    public const string G06 =
        """{"model":"gemini-helium","store":false,"input":"John Smith (john@example.com) wants the Enterprise plan.","response_format":{"type":"text","mime_type":"application/json","schema":{"type":"object","properties":{"name":{"type":"string"},"email":{"type":["string","null"]}},"required":["name","email"]}}}""";

    public const string G09 =
        """{"model":"gemini-helium","store":false,"input":[{"type":"user_input","content":"Weather in Paris and London?"},{"type":"thought","signature":"EpoGCpcGAXLI2nx..."},{"type":"function_call","id":"call_1","name":"get_weather","arguments":{"location":"Paris"}},{"type":"function_call","id":"call_2","name":"get_weather","arguments":{"location":"London"}},{"type":"function_result","call_id":"call_1","name":"get_weather","result":[{"type":"text","text":"15 degrees"}]},{"type":"function_result","call_id":"call_2","name":"get_weather","result":[{"type":"text","text":"timeout"}],"is_error":true}],"tools":[{"type":"function","name":"get_weather","description":"Get the current weather in a given location","parameters":{"type":"object","properties":{"location":{"type":"string"}},"required":["location"]}}]}""";

    public const string G22 =
        """{"models":[{"name":"models/gemini-3.8-flash","baseModelId":"gemini-3.8-flash","version":"001","displayName":"Gemini 3.8 Flash","description":"Example entry","inputTokenLimit":1048576,"outputTokenLimit":65536,"supportedGenerationMethods":["generateContent","countTokens"],"temperature":1,"maxTemperature":2,"topP":0.95,"topK":64,"thinking":true}],"nextPageToken":"abc"}""";

    public const string G23_Request =
        """{"requests":[{"model":"models/gemini-embedding-2","content":{"parts":[{"text":"task: search result | query: What is the meaning of life?"}]}},{"model":"models/gemini-embedding-2","content":{"parts":[{"text":"title: none | text: An answer."}]}}]}""";

    public const string G23 =
        """{"embeddings":[{"values":[0.0123,-0.0456]},{"values":[0.0789,0.0012]}],"usageMetadata":{"promptTokenCount":21}}""";

    // What the events of Turn give when they are put together.
    public const string TurnResponse =
        """{"id":"v1_t","status":"requires_action","object":"interaction","model":"gemini-helium","steps":[{"type":"thought","signature":"c2ln","summary":[{"type":"text","text":"Two places."},{"type":"text","text":"Two calls."}]},{"type":"google_search_call","id":"s1","signature":"czE=","arguments":{"queries":["погода"]}},{"type":"google_search_result","call_id":"s1","signature":"czI=","is_error":false,"result":[{"title":"a"},{"title":"b"}]},{"type":"model_output","content":[{"type":"text","text":"Смотрю погоду.","annotations":[{"type":"url_citation","start_index":0,"end_index":4}]},{"type":"image","mime_type":"image/png","data":"iVBORw=="},{"type":"text","text":" Сейчас."}]},{"type":"function_call","id":"call_1","name":"get_weather","signature":"czM=","arguments":{"location":"Москва"}},{"type":"function_call","id":"call_2","name":"get_weather","arguments":{"location":"Paris"}}],"usage":{"total_tokens":180,"total_input_tokens":120,"total_cached_tokens":100,"total_output_tokens":20,"total_thought_tokens":40}}""";

    // The steps arrive interleaved, the second call before the text has ended.
    public static readonly string Turn = GeminiSse.Of(
        """{"event_type":"interaction.created","interaction":{"id":"v1_t","status":"in_progress","object":"interaction","model":"gemini-helium"}}""",
        Start(0, """{"type":"thought"}"""),
        Delta(0, """{"type":"thought_summary","content":{"type":"text","text":"Two places."}}"""),
        Delta(0, """{"type":"thought_summary","content":{"type":"text","text":"Two calls."}}"""),
        Delta(0, """{"type":"thought_signature","signature":"c2ln"}"""),
        """{"event_type":"step.stop","index":0,"usage":{"total_input_tokens":120,"total_output_tokens":0,"total_thought_tokens":40},"step_usage":{"total_tokens":40}}""",
        Start(1, """{"type":"google_search_call","id":"s1","signature":""}"""),
        Delta(1, """{"type":"google_search_call","signature":"czE=","arguments":{"queries":["погода"]}}"""),
        Stop(1),
        Start(2, """{"type":"google_search_result","call_id":"s1","signature":""}"""),
        Delta(2, """{"type":"google_search_result","is_error":false,"result":[{"title":"a"}]}"""),
        Delta(2, """{"type":"google_search_result","signature":"czI=","result":[{"title":"b"}]}"""),
        Stop(2),
        Start(3, """{"type":"model_output","content":[{"type":"text","text":"Смо"}]}"""),
        Delta(3, """{"text":"трю"}"""),
        Start(5, """{"type":"function_call","id":"call_2","name":"get_weather","arguments":{}}"""),
        Delta(5, """{"type":"arguments_delta","arguments":"{\"location\":\"Par"}"""),
        Delta(3, """{"type":"text","text":" погоду."}"""),
        Delta(5, """{"type":"arguments_delta","arguments":"is\"}"}"""),
        Stop(5),
        Delta(3, """{"type":"text_annotation_delta","annotations":[{"type":"url_citation","start_index":0,"end_index":4}]}"""),
        Delta(3, """{"type":"image","mime_type":"image/png","data":"iVBORw=="}"""),
        Delta(3, """{"type":"text","text":" Сейчас."}"""),
        Delta(3, """{"type":"a_new_delta","text":"?"}"""),
        """{"event_type":"a.new.event","index":-1}""",
        Start(
            4,
            """{"type":"function_call","id":"call_1","name":"get_weather","signature":"czM=","arguments":{"location":"Москва"}}"""
        ),
        Stop(4),
        Stop(3),
        """{"event_type":"interaction.completed","interaction":{"id":"v1_t","status":"requires_action","object":"interaction","model":"gemini-helium","usage":{"total_tokens":180,"total_input_tokens":120,"total_cached_tokens":100,"total_output_tokens":20,"total_thought_tokens":40}}}"""
    );

    public static string Start(long index, string step) =>
        $$$"""{"event_type":"step.start","index":{{{index}}},"step":{{{step}}}}""";

    public static string Delta(long index, string delta) =>
        $$$"""{"event_type":"step.delta","index":{{{index}}},"delta":{{{delta}}}}""";

    public static string Stop(long index) => $$"""{"event_type":"step.stop","index":{{index}}}""";

    public static string Ended(string status) =>
        $$$$"""{"event_type":"interaction.completed","interaction":{"id":"v1_1","status":"{{{{status}}}}","model":"gemini-helium","usage":{"total_input_tokens":5,"total_output_tokens":2,"total_thought_tokens":3}}}""";

    // A whole stream of one text; the text is that inside a JSON string.
    public static string Saying(string text) =>
        GeminiSse.Of(
            Start(0, $$$"""{"type":"model_output","content":[{"type":"text","text":"{{{text}}}"}]}"""),
            Stop(0),
            Ended("completed")
        );
}

internal static class GeminiSse
{
    // Each argument may hold the data of several events, one on each line.
    public static string Of(params string[] data) =>
        string.Concat(data.SelectMany(lines => lines.Split('\n')).Select(line => $"data: {line}\n\n"));
}
