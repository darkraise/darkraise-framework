using System.Buffers.Binary;
using System.Text.Json.Serialization;
using Darkraise.Inference;
using Darkraise.Llm;

namespace Darkraise.AotTests.Modules;

internal sealed record LampSetting(LampColor Color, bool IsOn);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(LampSetting))]
internal sealed partial class LampSettingJson : JsonSerializerContext;

internal static partial class InferenceChecks
{
    private const string ToolTemplate =
        "{% for t in tools or [] %}{{ t | tojson }}{% endfor %}{{ bos_token }}{% for m in messages %}{{ m.role }}: {{ m.content }}"
        + "{% for c in m.tool_calls or [] %}<tool_call>{{ c.function.arguments | tojson }}</tool_call>{% endfor %}\n{% endfor %}";

    private static void RegisterTools(List<Check> checks)
    {
        checks.Add(
            new("Inference", "a language model calls a typed tool between its marks", context =>
                CallTool(context, ToolTemplate, "<tool_call>", "</tool_call>")
            )
        );
        checks.Add(
            new("Inference", "a language model without marks calls a typed tool", context => CallTool(context, PlainTemplate))
        );
    }

    private static void CallTool(CheckContext context, string template, params string[] marks)
    {
        byte[] file = ReadLanguageModel();
        // The text of the tools is longer than what the file says that the model takes.
        ReadOnlySpan<byte> length = "llama.context_length"u8;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(file.AsSpan().IndexOf(length) + length.Length + sizeof(int)), 2048);
        string path = WriteLanguageModel(context, AddTokenizer(file, template, marks));
        using LanguageModel model = LanguageModel.Load(path, options => options.Threads = 2);
        using IChatClient client = model.AsChatClient();
        LampSetting? given = null;
        ChatTool tool = ChatTool.Create("l", "", LampSettingJson.Default.LampSetting, (setting, _) =>
        {
            given = setting;
            return Task.FromResult("ok");
        });
        ChatOptions options = new()
        {
            Tools = [tool],
            ToolChoice = ChatToolChoice.Required,
            ParallelToolCalls = false,
            Temperature = 0,
            MaxOutputTokens = 300,
        };
        ChatSession session = new(client, new() { Chat = options, MaxToolRounds = 1 });

        // The numbers of the model are made up, so the grammar alone makes it a call, and the answer behind it is any text.
        ChatResponse response = client.CompleteAsync("a", options).GetAwaiter().GetResult();
        session.SendAsync("a").GetAwaiter().GetResult();

        context.Require(
            response is { Error: null, FinishReason: ChatFinishReason.ToolCalls, Text: "" }
                && response.Message!.Parts.OfType<ToolCallPart>().SingleOrDefault()?.Name == "l",
            $"the answer ends with {response.FinishReason}, {response.Usage} and {response.Error}"
        );
        context.Require(given is not null && Enum.IsDefined(given.Color), $"the tool got {given}");
    }
}
