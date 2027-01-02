using System.Text.Json.Nodes;

namespace Darkraise.Tests.Llm.OpenAi;

// Copied from OpenAI's documentation and its published schema, read on 2026-12-31.
internal static class OpenAiDocFixtures
{
    public const string F_RESP_1 =
        """{"id":"resp_67ccd2bed1ec8190b14f964abc0542670bb6a6b452d3795b","object":"response","access_programs":null,"created_at":1741476542,"status":"completed","completed_at":1741476543,"error":null,"incomplete_details":null,"instructions":null,"max_output_tokens":null,"model":"gpt-6.2-sol","output":[{"type":"message","id":"msg_67ccd2bf17f0819081ff3bb2cf6508e60bb6a6b452d3795b","status":"completed","role":"assistant","content":[{"type":"output_text","text":"In a peaceful grove beneath a silver moon, a unicorn named Lumina discovered a hidden pool that reflected the stars. As she dipped her horn into the water, the pool began to shimmer, revealing a pathway to a magical realm of endless night skies. Filled with wonder, Lumina whispered a wish for all who dream to find their own hidden magic, and as she glanced back, her hoofprints sparkled like stardust.","annotations":[],"logprobs":[]}]}],"parallel_tool_calls":true,"previous_response_id":null,"reasoning":{"effort":null,"summary":null},"store":true,"temperature":1.0,"text":{"format":{"type":"text"}},"tool_choice":"auto","tools":[],"top_p":1.0,"truncation":"disabled","usage":{"input_tokens":36,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0},"output_tokens":87,"output_tokens_details":{"reasoning_tokens":0},"total_tokens":123},"user":null,"metadata":{}}""";

    public const string F_RESP_4_Request =
        """{"model":"gpt-6.3-astra","input":"What is the weather like in Boston today?","tools":[{"type":"function","name":"get_current_weather","description":"Get the current weather in a given location","parameters":{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location","unit"]}}],"tool_choice":"auto"}""";

    public const string F_RESP_4 =
        """{"id":"resp_67ca09c5efe0819096d0511c92b8c890096610f474011cc0","object":"response","access_programs":null,"created_at":1741294021,"status":"completed","completed_at":1741294022,"error":null,"incomplete_details":null,"instructions":null,"max_output_tokens":null,"model":"gpt-6.3-astra","output":[{"type":"function_call","id":"fc_67ca09c6bedc8190a7abfec07b1a1332096610f474011cc0","call_id":"call_unLAR8MvFNptuiZK6K6HCy5k","name":"get_current_weather","arguments":"{\"location\":\"Boston, MA\",\"unit\":\"celsius\"}","status":"completed"}],"parallel_tool_calls":true,"previous_response_id":null,"reasoning":{"effort":null,"summary":null},"store":true,"temperature":1.0,"text":{"format":{"type":"text"}},"tool_choice":"auto","tools":[{"type":"function","description":"Get the current weather in a given location","name":"get_current_weather","parameters":{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location","unit"]},"strict":true}],"top_p":1.0,"truncation":"disabled","usage":{"input_tokens":291,"output_tokens":23,"output_tokens_details":{"reasoning_tokens":0},"total_tokens":314,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0}},"user":null,"metadata":{}}""";

    public const string F_RESP_6 =
        """{"id":"resp_1234567890","object":"response","created_at":1721596428,"status":"completed","error":null,"incomplete_details":null,"model":"gpt-4o-2024-08-06","output":[{"id":"msg_1234567890","type":"message","role":"assistant","content":[{"type":"refusal","refusal":"I'm sorry, I cannot assist with that request."}]}],"usage":{"input_tokens":81,"output_tokens":11,"total_tokens":92,"output_tokens_details":{"reasoning_tokens":0}}}""";

    // The comment line stands for deltas that the documentation leaves out.
    public const string F_RESP_S1 = """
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
        """;

    // Only the data of the events, without those of the response around them.
    public const string F_RESP_S2 = """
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
        """;

    // Examples of single events, which are not one stream.
    public const string F_RESP_S3 = """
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
        """;

    // The end of a stream that failed, and of one that was cut off.
    public const string F_RESP_S4 = """
        {"type":"response.failed","response":{"id":"resp_123","object":"response","created_at":1740855869,"status":"failed","error":{"code":"server_error","message":"The model failed to generate a response."},"incomplete_details":null,"model":"gpt-6.3-astra","output":[],"usage":null},"sequence_number":1}
        {"type":"response.incomplete","response":{"id":"resp_123","object":"response","created_at":1740855869,"status":"incomplete","error":null,"incomplete_details":{"reason":"max_output_tokens"},"model":"gpt-6.3-astra","output":[],"usage":null},"sequence_number":1}
        """;
}

// Put together from the published schemas, because the documentation has no whole example.
internal static class OpenAiComposedFixtures
{
    public const string F_ERR_1 =
        """{"error":{"message":"Invalid schema for response_format 'person': In context=(), 'additionalProperties' is required to be supplied and to be false.","type":"invalid_request_error","param":"text.format.schema","code":"invalid_json_schema"}}""";

    public const string F_RESP_2 =
        """{"model":"gpt-6.3-astra","store":false,"input":[{"role":"user","content":"What is the weather like in Boston today?"},{"type":"reasoning","id":"rs_67ca09c6a1b48190","summary":[],"encrypted_content":"gAAAAABpM0Yj-example="},{"type":"function_call","id":"fc_67ca09c6bedc8190a7abfec07b1a1332096610f474011cc0","call_id":"call_unLAR8MvFNptuiZK6K6HCy5k","name":"get_current_weather","arguments":"{\"location\":\"Boston, MA\",\"unit\":\"celsius\"}","status":"completed"},{"type":"function_call_output","call_id":"call_unLAR8MvFNptuiZK6K6HCy5k","output":"{\"temperature\":7,\"unit\":\"celsius\"}"}]}""";

    public const string F_RESP_3 =
        """{"type":"reasoning","id":"rs_6876cf02e0bc8192b74af0fb64b715ff","summary":[{"type":"summary_text","text":"**Answering a simple question**\n\nThe capital of France is Paris."}],"encrypted_content":"gAAAAABpM0Yj-example=","status":"completed"}""";

    public const string F_RESP_5 =
        """{"model":"gpt-6.2-sol","input":[{"role":"system","content":"List the errors in the paragraph."},{"role":"user","content":"She go to school."}],"text":{"format":{"type":"json_schema","name":"proofread","strict":true,"schema":{"type":"object","properties":{"errors":{"type":"array","items":{"type":"object","properties":{"wrong":{"type":"string"},"right":{"type":"string"},"note":{"type":["string","null"]}},"required":["wrong","right","note"],"additionalProperties":false}}},"required":["errors"],"additionalProperties":false}}}}""";

    // A response that holds what the events of Turn end with: its items arrive interleaved there, the second call first.
    public const string TurnResponse =
        """{"id":"resp_1","object":"response","created_at":1741290958,"status":"completed","error":null,"incomplete_details":null,"model":"gpt-6.3-astra","output":[{"type":"reasoning","id":"rs_1","summary":[{"type":"summary_text","text":"**Weather**"}],"encrypted_content":"gAAAAABpM0Yj-example="},{"type":"message","id":"msg_1","status":"completed","role":"assistant","phase":"commentary","content":[{"type":"output_text","text":"Смотрю погоду.","annotations":[],"logprobs":[]}]},{"type":"function_call","id":"fc_1","call_id":"call_a","name":"get_current_weather","arguments":"{\"location\":\"Boston, MA\"}","status":"completed"},{"type":"function_call","id":"fc_2","call_id":"call_b","name":"get_current_weather","arguments":"{\"location\":\"Paris\"}","status":"completed"},{"type":"program","id":"prog_1","code":"x"}],"usage":{"input_tokens":120,"input_tokens_details":{"cached_tokens":100,"cache_write_tokens":7},"output_tokens":60,"output_tokens_details":{"reasoning_tokens":40},"total_tokens":180}}""";

    public static readonly string Turn = OpenAiSse.Of(
        """{"type":"response.created","response":{"id":"resp_1","object":"response","created_at":1741290958,"status":"in_progress","error":null,"incomplete_details":null,"model":"gpt-6.3-astra","output":[],"usage":null},"sequence_number":0}""",
        Opened(0, """{"type":"reasoning","id":"rs_1","summary":[]}"""),
        """{"type":"response.reasoning_summary_text.delta","item_id":"rs_1","output_index":0,"summary_index":0,"delta":"**Wea","sequence_number":2,"obfuscation":"x7"}""",
        """{"type":"response.reasoning_summary_text.delta","item_id":"rs_1","output_index":0,"summary_index":0,"delta":"ther**","sequence_number":3}""",
        Closed(0),
        Opened(1, """{"type":"message","id":"msg_1","status":"in_progress","role":"assistant","content":[]}"""),
        Opened(3, """{"type":"function_call","id":"fc_2","call_id":"call_b","name":"get_current_weather","arguments":""}"""),
        TextDelta(1, "Смотрю"),
        Closed(3),
        Opened(2, """{"type":"function_call","id":"fc_1","call_id":"call_a","name":"get_current_weather","arguments":""}"""),
        TextDelta(1, " погоду."),
        Closed(2),
        """{"type":"response.program.running","sequence_number":14,"note":["unknown"]}""",
        Closed(4),
        Closed(1),
        $$$"""{"type":"response.completed","response":{{{TurnResponse}}},"sequence_number":17}"""
    );

    public static string Opened(int index, string item) =>
        $$$"""{"type":"response.output_item.added","output_index":{{{index}}},"item":{{{item}}}}""";

    public static string Closed(int index, string item) =>
        $$$"""{"type":"response.output_item.done","output_index":{{{index}}},"item":{{{item}}}}""";

    public static string TextDelta(int index, string text, int part = 0) =>
        $$$"""{"type":"response.output_text.delta","output_index":{{{index}}},"content_index":{{{part}}},"delta":"{{{text}}}"}""";

    public static string Message(params string[] texts) =>
        """{"type":"message","role":"assistant","status":"completed","content":["""
        + string.Join(',', texts.Select(text => $$"""{"type":"output_text","text":"{{text}}"}"""))
        + "]}";

    public static string Response(string status, params string[] output) =>
        $$$"""{"id":"resp_1","object":"response","status":"{{{status}}}","error":null,"model":"gpt-6.2-sol","output":[{{{string.Join(',', output)}}}],"usage":{"input_tokens":5,"output_tokens":2}}""";

    public static string Ended(string status, params string[] output) =>
        $$$"""{"type":"response.{{{status}}}","response":{{{Response(status, output)}}}}""";

    private static string Closed(int index) => Closed(index, JsonNode.Parse(TurnResponse)!["output"]![index]!.ToJsonString());
}

internal static class OpenAiSse
{
    // Each argument may hold the data of several events, one on each line.
    public static string Of(params string[] data) =>
        string.Concat(data.SelectMany(lines => lines.Split('\n')).Select(line => $"data: {line}\n\n"));
}
