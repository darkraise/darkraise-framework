namespace Darkraise.Tests.Llm.Ollama;

// The examples of the research, by their ids. Those of the first class stand in Ollama's documentation; that of the second was put
// together from the type of its messages and has not been seen on the wire.
internal static class OllamaDocFixtures
{
    public const string F_OLL_1_REQUEST = """
        {"model":"llama3.1","messages":[{"role":"user","content":"Ollama is 22 years old and busy saving the world. Return a JSON object with the age and availability."}],"stream":false,"format":{"type":"object","properties":{"age":{"type":"integer"},"available":{"type":"boolean"}},"required":["age","available"]},"options":{"temperature":0}}
        """;

    public const string F_OLL_1 = """
        {"model":"llama3.1","created_at":"2024-12-06T00:46:58.265747Z","message":{"role":"assistant","content":"{\"age\": 22, \"available\": false}"},"done_reason":"stop","done":true,"total_duration":2254970291,"load_duration":574751416,"prompt_eval_count":34,"prompt_eval_duration":1502000000,"eval_count":12,"eval_duration":175000000}
        """;

    public const string F_OLL_2_REQUEST = """
        {"model":"llama3.2","messages":[{"role":"user","content":"what is the weather in Toronto?"},{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_weather","arguments":{"city":"Toronto"}}}]},{"role":"tool","content":"11 degrees celsius","tool_name":"get_weather"}],"stream":false,"tools":[{"type":"function","function":{"name":"get_weather","description":"Get the weather in a given city","parameters":{"type":"object","properties":{"city":{"type":"string","description":"The city to get the weather for"}},"required":["city"]}}}]}
        """;

    public const string F_OLL_2 = """
        {"model":"llama3.2","created_at":"2025-07-07T20:43:37.688511Z","message":{"role":"assistant","content":"The current temperature in Toronto is 11°C."},"done_reason":"stop","done":true,"total_duration":890771750,"load_duration":707634750,"prompt_eval_count":94,"prompt_eval_duration":91703208,"eval_count":11,"eval_duration":90282125}
        """;

    public const string F_OLL_3_REQUEST = """
        {"model":"all-minilm","input":["Why is the sky blue?","Why is the grass green?"]}
        """;

    public const string F_OLL_3 = """
        {"model":"all-minilm","embeddings":[[0.010071029,-0.0017594862,0.05007221,0.04692972,0.054916814,0.008599704,0.105441414,-0.025878139,0.12958129,0.031952348],[-0.0098027075,0.06042469,0.025257962,-0.006364387,0.07272725,0.017194884,0.09032035,-0.051705178,0.09951512,0.09072481]]}
        """;

    public const string F_OLL_4 = """
        {"models":[{"name":"llama3.2:latest","model":"llama3.2:latest","modified_at":"2025-05-04T17:37:44.706015396-07:00","size":2019393189,"digest":"a80c4f17acd55265feec403c7aef86be0c25983ab279d83f3bcd3abbcb5b8b72","details":{"parent_model":"","format":"gguf","family":"llama","families":["llama"],"parameter_size":"3.2B","quantization_level":"Q4_K_M"}}]}
        """;

    public const string F_OLL_S1 = """
        {"model":"llama3.2","created_at":"2023-08-04T08:52:19.385406455-07:00","message":{"role":"assistant","content":"The","images":null},"done":false}
        {"model":"llama3.2","created_at":"2023-08-04T19:22:45.499127Z","message":{"role":"assistant","content":""},"done":true,"total_duration":4883583458,"load_duration":1334875,"prompt_eval_count":26,"prompt_eval_duration":342546000,"eval_count":282,"eval_duration":4535599000}
        """;

    public const string F_OLL_S2 = """
        {"model":"llama3.2","created_at":"2025-07-07T20:22:19.184789Z","message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_weather","arguments":{"city":"Tokyo"}}}]},"done":false}
        {"model":"llama3.2","created_at":"2025-07-07T20:22:19.19314Z","message":{"role":"assistant","content":""},"done_reason":"stop","done":true,"total_duration":182242375,"load_duration":41295167,"prompt_eval_count":169,"prompt_eval_duration":24573166,"eval_count":15,"eval_duration":115959084}
        """;

    public const string F_OLL_S4 = """
        {"model":"gemma4","created_at":"2025-10-26T17:21:21.196249Z","response":" Yes","done":false}
        {"error":"an error was encountered while running the model"}
        """;

    public const string F_OLL_E1 = """
        {"error":"the model failed to generate a response"}
        """;
}

internal static class OllamaConstructedFixtures
{
    public const string F_OLL_S3 = """
        {"model":"qwen3","created_at":"2025-10-26T17:15:24.097767Z","message":{"role":"assistant","content":"","thinking":"Okay, "},"done":false}
        {"model":"qwen3","created_at":"2025-10-26T17:15:24.109172Z","message":{"role":"assistant","content":"","thinking":"three."},"done":false}
        {"model":"qwen3","created_at":"2025-10-26T17:15:24.121485Z","message":{"role":"assistant","content":"There are 3."},"done":false}
        {"model":"qwen3","created_at":"2025-10-26T17:15:24.132802Z","message":{"role":"assistant","content":""},"done":true,"done_reason":"stop","prompt_eval_count":17,"eval_count":9}
        """;
}
