using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Inference;
using Darkraise.Inference.Constraints;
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

    private const string TagTemplate =
        "{# <tool_call> <function= <parameter= #}{% for t in tools or [] %}{{ t | tojson }}{% endfor %}"
        + "{{ bos_token }}{% for m in messages %}{{ m.role }}: {{ m.content }}{% for c in m.tool_calls or [] %}"
        + "{% for name, value in c.function.arguments | items %}{{ name }}: {{ value | string }}{% endfor %}{% endfor %}\n{% endfor %}";

    private static void RegisterTools(List<Check> checks)
    {
        checks.Add(
            new("Inference", "a language model calls a typed tool between its marks", context =>
                CallTool(context, ToolTemplate, "<tool_call>", "</tool_call>")
            )
        );
        checks.Add(new("Inference", "a language model calls a typed tool with its arguments in tags", context =>
            {
                CallTool(context, TagTemplate, "<tool_call>", "</tool_call>");
                ReadTags(context);
            }));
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

    private static void ReadTags(CheckContext context)
    {
        const string schema = """
            {"type":"object","properties":{"text":{"type":["string","null"]},"none":{"type":["string","null"]},"day":{"format":"date"},
            "flag":{},"list":{"type":["string","array"],"items":{"type":"integer"}},"size":{"type":"number","multipleOf":2}}}
            """;
        ToolGrammar grammar = ToolGrammar.Create(
            ToolCallForm.TaggedParameters,
            [new ToolSchema("t", JsonElement.Parse(schema), IsStrict: false)]
        );
        string[] values = ["text>\n\"é\"\n", "none>\nNone", "day>\n2026-12-31", "flag>\nTrue", "list>\n[1, 2]", "size>\n1.50"];

        string arguments = grammar
            .Read(
                Encoding.UTF8.GetBytes(
                    $"\n<function=t>\n{string.Concat(values.Select(v => $"<parameter={v}\n</parameter>\n"))}</function>\n"
                )
            )
            .Arguments;

        context.Require(
            arguments == """{"text":"\"é\"\n","none":null,"day":"2026-12-31","flag":true,"list":[1, 2],"size":1.50}""",
            $"the arguments are {arguments}"
        );
        context.Require(grammar.Loose.Count == 1, $"{grammar.Loose.Count} arguments are not held");
    }
}
