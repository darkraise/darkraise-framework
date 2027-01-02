using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Running;
using Darkraise.Inference.Templates;
using Darkraise.Inference.Tokenization;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Constraints;
using Darkraise.Tests.Inference.Running;

namespace Darkraise.Tests.Inference.Models;

/// <summary>Calls of tools through the chat client, by models that write a script or are random.</summary>
public sealed class ToolCallTests
{
    private const string Messages =
        "{% for m in messages %}{{ m.role }}:{{ m.content }}"
        + "{% for c in m.tool_calls or [] %}<tool_call>{{ c.function | tojson }}</tool_call>{% endfor %}|{% endfor %}";

    private const string Tools = "{% for t in tools or [] %}{{ t.function | tojson }}{% endfor %}";
    internal const string Tagged = "{# <tool_call> arguments #}" + Tools + Messages;
    private const string Parts =
        "{# <tool_call> #}"
        + Tools
        + "{% for m in messages %}{{ m.role }}:{{ m.content }}"
        + "{% for c in m.tool_calls or [] %}<tool_call>\n<function={{ c.function.name }}>\n"
        + "{% for name, value in c.function.arguments | items %}<parameter={{ name }}>\n{{ value | string if value is string else value | tojson }}\n</parameter>\n"
        + "{% endfor %}</function>\n</tool_call>{% endfor %}|{% endfor %}";
    private const string Bare = "{# ipython \"parameters\": #}" + Tools + Messages;
    private const string Plain = Messages;

    private const string Color = """{"type":"object","properties":{"c":{"enum":["red","blue"]}},"required":["c"]}""";
    private const string Nothing = """{"type":"object","properties":{},"additionalProperties":false}""";
    private const string Any = """{"type":"object","properties":{"t":{"type":"string"}}}""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    // The form with marks.
    [InlineData(
        Tagged,
        "«\n{\"name\": \"paint\", \"arguments\": {\"c\": \"red\"}}\n»$",
        "",
        "paint{\"c\": \"red\"}",
        "ToolCalls"
    )]
    [InlineData(Tagged, "I look. \n\n«\n{\"name\":\"stop\",\"arguments\":{}}\n»$", "I look.", "stop{}", "ToolCalls")]
    [InlineData(
        Tagged,
        "«\n{\"name\": \"stop\", \"arguments\": {}}\n»\n«\n{\"name\": \"paint\", \"arguments\": {\"c\": \"blue\"}}\n»$",
        "",
        "stop{}|paint{\"c\": \"blue\"}",
        "ToolCalls"
    )]
    [InlineData(Tagged, "«\n{\"name\": \"stop\", \"arguments\": {}}\n»and so on$", "", "stop{}", "ToolCalls")]
    [InlineData(Tagged, "«\n{\"name\": \"stop\", \"arguments\": {}}\n»\nand so on$", "", "stop{}", "ToolCalls")]
    [InlineData(Tagged, "«\n{\"name\": \"say\", \"arguments\": {\"t\": \"a\\n\"}}\n»$", "", "say{\"t\": \"a\\n\"}", "ToolCalls")]
    [InlineData(
        Tagged,
        "«\n{\"name\": \"say\", \"arguments\": {\"t\": \"</tool_call>\"}}\n»$",
        "",
        "say{\"t\": \"</tool_call>\"}",
        "ToolCalls"
    )]
    [InlineData(Tagged, "«\n{\"name\": \"paint\", \"argum", "", "", "Length")]
    [InlineData(Tagged, "<tool_call>\n{\"name\": \"stop\", \"arguments\": {}}\n</tool_call>$", "=", "", "Stop")]
    [InlineData(Tagged, "{\"name\": \"stop\", \"arguments\": {}}$", "=", "", "Stop")]
    [InlineData(Tagged, "a \n b \n$", "a \n b \n", "", "Stop")]
    // The form with a tag for each argument.
    [InlineData(
        Parts,
        "«\n<function=paint>\n<parameter=c>\nred\n</parameter>\n</function>\n»$",
        "",
        "paint{\"c\":\"red\"}",
        "ToolCalls"
    )]
    [InlineData(Parts, "I look.\n\n«\n<function=stop>\n</function>\n»$", "I look.", "stop{}", "ToolCalls")]
    [InlineData(
        Parts,
        "«\n<function=stop>\n</function>\n»\n«\n<function=paint>\n<parameter=c>\nblue\n</parameter>\n</function>\n»$",
        "",
        "stop{}|paint{\"c\":\"blue\"}",
        "ToolCalls"
    )]
    [InlineData(Parts, "«\n<function=stop>\n</function>\n»\nand so on$", "", "stop{}", "ToolCalls")]
    [InlineData(Parts, "«\n<function=say>\n</function>\n»$", "", "say{}", "ToolCalls")]
    [InlineData(
        Parts,
        "«\n<function=say>\n<parameter=t>\n\na </parameter>\n\n\n</parameter>\n</function>\n»$",
        "",
        "say{\"t\":\"\\na </parameter>\\n\\n\"}",
        "ToolCalls"
    )]
    [InlineData(
        Parts,
        "«\n<function=say>\n<parameter=t>\n</function>\n</tool_call>\n</parameter>\n</function>\n»$",
        "",
        "say{\"t\":\"</function>\\n</tool_call>\"}",
        "ToolCalls"
    )]
    [InlineData(Parts, "«\n<function=say>\n<parameter=t>\n\n</parameter>\n</function>\n»$", "", "say{\"t\":\"\"}", "ToolCalls")]
    [InlineData(Parts, "«\n<function=say>\n<parameter=t>\n</parameter>\n</function>\n»$", "", "say{\"t\":\"\"}", "ToolCalls")]
    [InlineData(Parts, "«\n<function=say>\n<parameter=t>\nsome", "", "", "Length")]
    [InlineData(Parts, "«\n<function=stop>\n</function>\n", "", "", "Length")]
    [InlineData(Parts, "<tool_call>\n<function=stop>\n</function>\n</tool_call>$", "=", "", "Stop")]
    [InlineData(Parts, "<function=stop>\n</function>$", "=", "", "Stop")]
    // The form without marks that Llama has.
    [InlineData(Bare, "{\"name\": \"paint\", \"parameters\": {\"c\": \"red\"}}", "", "paint{\"c\": \"red\"}", "ToolCalls")]
    [InlineData(
        Bare,
        "†{\"type\": \"function\", \"name\": \"paint\", \"parameters\": {\"c\": \"blue\"}}",
        "",
        "paint{\"c\": \"blue\"}",
        "ToolCalls"
    )]
    [InlineData(Bare, "\n {\n  \"name\" : \"stop\" , \"parameters\" : { }\n}", "", "stop{ }", "ToolCalls")]
    [InlineData(Bare, "{\"name\": \"say\", \"parameters\": {\"t\": \"a\\n\"}}", "", "say{\"t\": \"a\\n\"}", "ToolCalls")]
    [InlineData(Bare, "{\"name\": \"paint\", \"parameters\": {\"c\"", "", "", "Length")]
    [InlineData(Bare, "Here: {\"name\": \"stop\", \"parameters\": {}}$", "=", "", "Stop")]
    [InlineData(Bare, "{\"names\": [\"stop\"]}$", "=", "", "Stop")]
    [InlineData(Bare, " \n{\"type\": \"text\"}$", "=", "", "Stop")]
    [InlineData(Bare, "{\"na$", "=", "", "Stop")]
    [InlineData(Bare, "```\n{\"name\": \"stop\", \"parameters\": {}}\n```$", "=", "", "Stop")]
    // The form that the engine asks for.
    [InlineData(Plain, "{\"name\": \"paint\", \"parameters\": {\"c\": \"red\"}}", "", "paint{\"c\": \"red\"}", "ToolCalls")]
    [InlineData(Plain, "```json\n{\"name\": \"stop\", \"parameters\": {}}", "", "stop{}", "ToolCalls")]
    [InlineData(Plain, "```tool_code\n{\n\"name\": \"stop\", \"parameters\": {}}", "", "stop{}", "ToolCalls")]
    [InlineData(Plain, "```\n\n{\"name\": \"say\", \"parameters\": {\"t\": \"a\\n\"}}", "", "say{\"t\": \"a\\n\"}", "ToolCalls")]
    [InlineData(
        Plain,
        "{\"type\": \"function\", \"function\": {\"name\": \"paint\", \"parameters\": {\"c\": \"red\"}}}",
        "",
        "paint{\"c\": \"red\"}",
        "ToolCalls"
    )]
    [InlineData(Plain, "{\"type\": \"function\", \"function\": {\"name\": \"stop\", \"parameters\": {}}", "", "", "Length")]
    [InlineData(Plain, "{\"type\": \"function\", \"function\": \"none\"}$", "=", "", "Stop")]
    [InlineData(Plain, "```json\n{\"name\": \"stop\", \"param", "", "", "Length")]
    [InlineData(Plain, "```json\n{\"a\": 1}\n```$", "=", "", "Stop")]
    [InlineData(Plain, "```csharp\nstop()$", "=", "", "Stop")]
    [InlineData(Plain, "I call {\"name\": \"stop\", \"parameters\": {}}$", "=", "", "Stop")]
    public async Task A_call_is_found_held_and_read(string template, string written, string text, string calls, string finish)
    {
        string shown = text == "=" ? written[..^1] : text;
        Script script = new(written);
        ChatOptions options = Options() with
        {
            MaxOutputTokens = finish == "Length" ? ToolLanguage.Tokens(written).Length : null,
        };

        (ChatResponse response, List<ChatUpdate> updates) = await script.AskAsync(template, options);

        Assert.Null(response.Error);
        Assert.Equal(
            (shown, calls, finish),
            (response.Text, Describe(response.Message!.Parts.OfType<ToolCallPart>()), $"{response.FinishReason}")
        );
        Assert.Equal(shown, string.Concat(updates.Select(update => update.Text)));
        Assert.Equal(calls, Describe(updates.Select(update => update.ToolCall).OfType<ToolCallPart>()));
        Assert.Equal(finish == "Length", response.HasOpenToolCall);
        Assert.Equal(
            Enumerable.Range(1, calls.Length == 0 ? 0 : calls.Split('|').Length).Select(i => $"call_{i}"),
            response.Message.Parts.OfType<ToolCallPart>().Select(call => call.Id)
        );
    }

    [Theory]
    [InlineData(Tagged, "«\n{\"name\": \"paint\", \"arguments\": {\"c\": \"green\"}}\n»")]
    [InlineData(Tagged, "«\n{\"name\": \"fly\", \"arguments\": {\"c\": \"blue\"}}\n»")]
    [InlineData(Tagged, "«$")]
    [InlineData(Parts, "«\n<function=paint>\n<parameter=c>\ngreen\n</parameter>\n</function>\n»")]
    [InlineData(Parts, "«\n<function=paint>\n</function>\n»")]
    [InlineData(Parts, "«\n<function=fly>\n</function>\n»")]
    [InlineData(Parts, "«{\"name\": \"stop\", \"arguments\": {}}»$")]
    [InlineData(Bare, "{\"name\": \"paint\", \"parameters\": {\"c\": \"green\"}}")]
    [InlineData(Bare, "{\"name\": \"fly\", \"parameters\": {}}")]
    [InlineData(Plain, "```json\n{\"name\": $")]
    [InlineData(Plain, "{\"name\": \"paint\", \"description\": \"\", \"parameters\": {\"type\": \"object\"}}")]
    [InlineData(
        Plain,
        "```json\n{\"name\": \"paint\", \"parameters\": {\"type\": \"object\", \"properties\": {\"c\": {}}}}\n```$"
    )]
    public async Task A_call_that_goes_wrong_is_held_to_the_tools(string template, string written)
    {
        ChatOptions options = Options("paint", "stop") with { MaxOutputTokens = 200 };

        (ChatResponse response, _) = await new Script(written).AskAsync(template, options);

        Assert.Equal("", response.Text);
        if (response.HasOpenToolCall)
            Assert.Equal(ChatFinishReason.Length, response.FinishReason);
        else
            AssertFits(options, Assert.Single(response.Message!.Parts.OfType<ToolCallPart>()));
    }

    [Theory]
    [InlineData(Tagged, "red. «\n{\"name\": \"stop\", \"arguments\": {}}\n»$")]
    [InlineData(Parts, "red. «\n<function=stop>\n</function>\n»$")]
    [InlineData(Bare, "†red. {\"name\": \"stop\", \"parameters\": {}}$")]
    [InlineData(Plain, "red. {\"name\": \"stop\", \"parameters\": {}}$")]
    public async Task Each_choice_holds_against_a_model_that_wants_the_opposite(string template, string written)
    {
        bool isTagged = template is Tagged or Parts;
        string wanted = written[(written.IndexOf('.', StringComparison.Ordinal) + 2)..];

        // It wants to write a text.
        foreach (ChatToolChoice choice in new[] { ChatToolChoice.Required, ChatToolChoice.ForTool("stop") })
        {
            foreach (string thought in new[] { "", "‹why$not›" })
            {
                ChatOptions options = Options("stop") with { ToolChoice = choice, MaxOutputTokens = 300 };
                (ChatResponse response, _) = await new Script(thought + written).AskAsync(template, options);
                Assert.Equal(
                    ("", "stop", ChatFinishReason.ToolCalls),
                    (response.Text, Assert.Single(response.Message!.Parts.OfType<ToolCallPart>()).Name, response.FinishReason)
                );
                Assert.Equal(thought.Length > 0, response.Message.Parts.OfType<ReasoningPart>().Any());
            }
        }

        // It wants to call a tool.
        Script banned = new(wanted);
        (ChatResponse none, _) = await banned.AskAsync(
            template,
            Options() with
            {
                ToolChoice = ChatToolChoice.None,
                MaxOutputTokens = 30,
            }
        );
        Assert.Empty(none.Message!.Parts.OfType<ToolCallPart>());
        Assert.NotEqual("", none.Text);
        Assert.Equal(isTagged, banned.Prompt.Contains("paint", StringComparison.Ordinal));

        // It wants to go on behind a call.
        (ChatResponse one, _) = await new Script(wanted[..^1] + "\n" + wanted).AskAsync(
            template,
            Options() with
            {
                ParallelToolCalls = false,
            }
        );
        Assert.Equal(
            ("stop{}", ChatFinishReason.ToolCalls),
            (Describe(one.Message!.Parts.OfType<ToolCallPart>()), one.FinishReason)
        );
    }

    [Theory]
    [InlineData(Tagged, "«\n{\"name\": \"stop\", \"arguments\": {}}\n»$")]
    [InlineData(Parts, "«\n<function=stop>\n</function>\n»$")]
    [InlineData(Bare, "{\"name\": \"stop\", \"parameters\": {}}")]
    [InlineData(Plain, "{\"name\": \"stop\", \"parameters\": {}}")]
    public async Task A_named_tool_is_the_one_called_and_the_prompt_stays(string template, string written)
    {
        Script free = new(written),
            named = new(written);

        (ChatResponse chosen, _) = await free.AskAsync(template, Options());
        (ChatResponse forced, _) = await named.AskAsync(
            template,
            Options() with
            {
                ToolChoice = ChatToolChoice.ForTool("paint"),
                MaxOutputTokens = 300,
            }
        );

        Assert.Equal(free.Prompt, named.Prompt);
        Assert.Equal("stop", Assert.Single(chosen.Message!.Parts.OfType<ToolCallPart>()).Name);
        ToolCallPart call = Assert.Single(forced.Message!.Parts.OfType<ToolCallPart>());
        Assert.Equal("paint", call.Name);
        AssertFits(Options(), call);
    }

    [Theory]
    [InlineData(Tagged, "‹Why. «\n{\"name\": \"stop\", \"arguments\": {}}\n»$", "Why.", "")]
    [InlineData(Tagged, "‹Why.›I look.«\n{\"name\": \"stop\", \"arguments\": {}}\n»$", "Why.", "I look.")]
    [InlineData(Parts, "‹Why. «\n<function=stop>\n</function>\n»$", "Why.", "")]
    [InlineData(Parts, "‹Why.›I look.«\n<function=stop>\n</function>\n»$", "Why.", "I look.")]
    [InlineData(Bare, "‹Why {\"name\": \"stop\"?›{\"name\": \"stop\", \"parameters\": {}}", "Why {\"name\": \"stop\"?", "")]
    public async Task Calls_stand_behind_the_reasoning(string template, string written, string reasoning, string text)
    {
        foreach (bool opens in new[] { false, true })
        {
            (ChatResponse response, _) = await new Script(opens ? written[1..] : written).AskAsync(
                opens ? template + "<think>" : template,
                Options()
            );

            Assert.Equal(
                (reasoning, text, "stop{}", ChatFinishReason.ToolCalls),
                (
                    Assert.Single(response.Message!.Parts.OfType<ReasoningPart>()).Text,
                    response.Text,
                    Describe(response.Message.Parts.OfType<ToolCallPart>()),
                    response.FinishReason
                )
            );
        }

        // A banned mark is banned there too.
        (ChatResponse none, _) = await new Script(written).AskAsync(
            template,
            Options() with
            {
                ToolChoice = ChatToolChoice.None,
                MaxOutputTokens = 60,
            }
        );
        Assert.Empty(none.Message!.Parts.OfType<ToolCallPart>());
    }

    [Fact]
    public async Task Stop_texts_and_limits_know_what_is_a_call()
    {
        const string call = "«\n{\"name\": \"stop\", \"arguments\": {}}\n»";

        (ChatResponse within, _) = await new Script(call + "$").AskAsync(Tagged, Options() with { StopSequences = ["stop"] });
        (ChatResponse before, _) = await new Script("I st" + call + "$").AskAsync(
            Tagged,
            Options() with
            {
                StopSequences = ["stop"],
            }
        );
        (ChatResponse held, _) = await new Script("a \n" + call + "$").AskAsync(
            Tagged,
            Options() with
            {
                StopSequences = [" \nb"],
            }
        );
        (ChatResponse behind, _) = await new Script(call + "\n" + call + "$").AskAsync(
            Tagged,
            Options() with
            {
                MaxOutputTokens = ToolLanguage.Tokens(call).Length,
            }
        );

        (ChatResponse opening, _) = await new Script("{\"name\": \"stop\", \"parameters\": {}}").AskAsync(
            Bare,
            Options() with
            {
                StopSequences = ["name"],
            }
        );
        (ChatResponse text, _) = await new Script("{\"names\": [1]}$").AskAsync(
            Bare,
            Options() with
            {
                StopSequences = ["name"],
            }
        );

        Assert.Equal("stop{}", Describe(opening.Message!.Parts.OfType<ToolCallPart>()));
        Assert.Equal(("{\"", ChatFinishReason.Stop), (text.Text, text.FinishReason));
        Assert.Equal("stop{}", Describe(within.Message!.Parts.OfType<ToolCallPart>()));
        Assert.Equal(("I st", "stop{}"), (before.Text, Describe(before.Message!.Parts.OfType<ToolCallPart>())));
        Assert.Equal(("a", "stop{}"), (held.Text, Describe(held.Message!.Parts.OfType<ToolCallPart>())));
        Assert.Equal(
            ("stop{}", ChatFinishReason.Length, false),
            (Describe(behind.Message!.Parts.OfType<ToolCallPart>()), behind.FinishReason, behind.HasOpenToolCall)
        );
    }

    [Fact]
    public async Task A_history_with_calls_is_written_for_the_model()
    {
        ChatMessage[] history =
        [
            ChatMessage.User("sky?"),
            new(ChatRole.Assistant, [new TextPart("I look."), Call("call_1", "stop", " "), Call("x", "say", """{"t":1.50}""")]),
            new(
                ChatRole.Tool,
                [
                    new ToolResultPart("call_1", "stop", ToolOutput.FromError("no \"way\"")),
                    new ToolResultPart("x", "say", ToolOutput.FromText("ok")),
                ]
            ),
        ];
        Script tagged = new("‹a›b«\n{\"name\": \"stop\", \"arguments\": {}}\n»$"),
            plain = new("b$");

        (ChatResponse response, _) = await tagged.AskAsync(Tagged, Options("stop"), history);
        await plain.AskAsync(Plain, Options("stop"), history);

        Assert.EndsWith(
            "user:sky?|assistant:I look.<tool_call>{\"name\": \"stop\", \"arguments\": {}}</tool_call>"
                + "<tool_call>{\"name\": \"say\", \"arguments\": {\"t\": 1.50}}</tool_call>|tool:Error: no \"way\"|tool:ok|",
            tagged.Prompt
        );
        // The ids of the history are not used again.
        Assert.Equal("call_2", Assert.Single(response.Message!.Parts.OfType<ToolCallPart>()).Id);
        string prompt = plain.Prompt;
        Assert.StartsWith(
            "user:These functions can help you:\n{\"name\": \"stop\", \"description\": \"\", \"parameters\": {\"type\"",
            prompt
        );
        Assert.Contains("}\n\nTo call one, reply only with this ", prompt);
        Assert.EndsWith(
            "\n\nThe message:\nsky?|assistant:I look.\n{\"name\": \"stop\", \"parameters\": {}}\n{\"name\": \"say\", \"parameters\": {\"t\": 1.50}}|"
                + "user:{\"function\": \"stop\", \"result\": \"Error: no \\\"way\\\"\"}\n"
                + "{\"function\": \"say\", \"result\": \"ok\"}|",
            prompt
        );
    }

    [Theory]
    [InlineData("no tools", LlmErrorKind.InvalidRequest)]
    [InlineData("a schema of the answer", LlmErrorKind.Unsupported)]
    [InlineData("an unknown form", LlmErrorKind.Unsupported)]
    [InlineData("a history in an unknown form", LlmErrorKind.Unsupported)]
    [InlineData("a name that no tag can have", LlmErrorKind.Unsupported)]
    [InlineData("parameters in tags without marks", LlmErrorKind.Unsupported)]
    [InlineData("a strict schema for tags", LlmErrorKind.Unsupported)]
    [InlineData("a strict text with a length for tags", LlmErrorKind.Unsupported)]
    [InlineData("too many tools for tags", LlmErrorKind.Unsupported)]
    [InlineData("no marks", LlmErrorKind.Unsupported)]
    [InlineData("marks for which the model has no row", LlmErrorKind.Unsupported)]
    [InlineData("a strict schema", LlmErrorKind.Unsupported)]
    [InlineData("a schema that is too deep", LlmErrorKind.Unsupported)]
    [InlineData("a schema with half a pair of surrogates", LlmErrorKind.Unsupported)]
    [InlineData("too many tools", LlmErrorKind.Unsupported)]
    [InlineData("arguments that are a list", LlmErrorKind.InvalidRequest)]
    [InlineData("arguments that are cut off", LlmErrorKind.InvalidRequest)]
    [InlineData("a name in the history", LlmErrorKind.InvalidRequest)]
    [InlineData("a template that refuses", LlmErrorKind.InvalidRequest)]
    public async Task What_cannot_be_done_is_an_error(string what, LlmErrorKind kind)
    {
        ChatOptions options = what switch
        {
            "no tools" => new() { ToolChoice = ChatToolChoice.Required },
            "a schema of the answer" => Options() with { OutputFormat = new ChatOutputFormat("a", Schema(Color)) },
            "a history in an unknown form" => new(),
            "a name that no tag can have" => new() { Tools = [Tool("odd", """{"type":"object","properties":{"a>b":{}}}""")] },
            "a strict text with a length for tags" => new()
            {
                Tools = [Strict("say", """{"type":"object","properties":{"a":{"type":"string","maxLength":3}}}""")],
            },
            "a strict schema" or "a strict schema for tags" => new()
            {
                Tools = [Strict("paint", """{"type":"object","not":{}}""")],
            },
            "a schema that is too deep" => new() { Tools = [new ChatTool("deep", "", Deep(70), Run)] },
            "a schema with half a pair of surrogates" => new()
            {
                Tools = [Tool("half", """{"type":"object","properties":{},"title":"\ud800"}""")],
            },
            "too many tools" or "too many tools for tags" => new()
            {
                Tools = [.. Enumerable.Range(0, 400).Select(i => Tool($"paint_{i}", Color))],
            },
            _ => Options(),
        };
        string template = what switch
        {
            "an unknown form" or "a history in an unknown form" => Tools + Messages,
            "a name that no tag can have" => Parts,
            _ when what.Contains(" tags", StringComparison.Ordinal) => Parts,
            "a template that refuses" => Tagged + "{% if messages | length > 1 %}{{ raise_exception('One.') }}{% endif %}",
            _ => Tagged,
        };
        ToolCallPart? call = what switch
        {
            "arguments that are a list" => Call("1", "say", "[]"),
            "arguments that are cut off" => Call("1", "say", "{"),
            "a name in the history" => Call("1", "say\n", "{}"),
            "a history in an unknown form" or "a template that refuses" => Call("1", "say", "{}"),
            _ => null,
        };
        ChatMessage[] messages = call is null
            ? [ChatMessage.User("a")]
            :
            [
                ChatMessage.User("a"),
                new(ChatRole.Assistant, [call]),
                new(ChatRole.Tool, [new ToolResultPart(call.Id, call.Name, ToolOutput.FromText("b"))]),
            ];
        Script script = new("a$")
        {
            Tokenizer = what switch
            {
                "no marks" or "parameters in tags without marks" => ToolLanguage.Create(hasMarks: false),
                "marks for which the model has no row" => ToolLanguage.Create(hasMarks: true, areBehindRows: true),
                _ => ToolLanguage.Tokenizer,
            },
        };

        (ChatResponse response, _) = await script.AskAsync(template, options, messages);

        Assert.Equal(kind, response.Error?.Kind);
        Assert.Null(response.Message);
        Assert.Equal("", script.Prompt);

        static JsonObject Deep(int levels)
        {
            JsonObject schema = [];
            for (int i = 0; i < levels; i++)
                schema = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject { ["a"] = schema },
                };
            return schema;
        }
    }

    [Fact]
    public async Task A_schema_that_is_not_held_is_named_and_leaves_any_object()
    {
        ChatOptions options = new() { Tools = [Tool("odd", """{"type":"object","not":{}}"""), Tool("stop", Nothing)] };
        Script script = new("«\n{\"name\": \"odd\", \"arguments\": {\"a\": [1, {\"b\": null}]}}\n»$");

        (ChatResponse response, _) = await script.AskAsync(Tagged, options);

        Assert.Equal("odd{\"a\": [1, {\"b\": null}]}", Describe(response.Message!.Parts.OfType<ToolCallPart>()));
        Assert.Contains("'odd'", Assert.Single(response.Warnings));
    }

    [Fact]
    public async Task Several_calls_are_named_where_a_model_makes_one()
    {
        ChatOptions options = Options() with { ParallelToolCalls = true };

        Assert.Empty((await new Script("a$").AskAsync(Tagged, options)).Response.Warnings);
        Assert.Contains("ParallelToolCalls", Assert.Single((await new Script("a$").AskAsync(Bare, options)).Response.Warnings));
    }

    [Fact]
    public async Task A_session_runs_the_tool_and_gives_its_answer()
    {
        Script script = new("«\n{\"name\": \"paint\", \"arguments\": {\"c\": \"blue\"}}\n»$", "It is blue.$");
        using LanguageModel model = script.Model(Tagged);
        string? asked = null;
        ChatTool tool = new("paint", "", Schema(Color), (arguments, _) =>
        {
            asked = arguments.GetRawText();
            return Task.FromResult(ToolOutput.FromText("painted"));
        });
        using IChatClient client = model.AsChatClient();
        ChatSession session = new(client, new() { Chat = new() { Tools = [tool] } });

        ChatResponse response = await session.SendAsync("blue?", Token);

        Assert.Equal(("It is blue.", """{"c": "blue"}"""), (response.Text, asked));
        Assert.Contains("tool:painted", script.Prompt);
    }

    [Theory]
    [InlineData(Tagged, "«\n{\"name\": \"open\", \"arguments\": {\"v\": {\"a\": 1, \"a\": 2}}}\n»$")]
    [InlineData(Parts, "«\n<function=open>\n<parameter=v>\n{\"a\": 1, \"a\": 2}\n</parameter>\n</function>\n»$")]
    [InlineData(Plain, "{\"name\": \"open\", \"parameters\": {\"v\": {\"a\": 1, \"a\": 2}}}")]
    public async Task A_member_that_stands_twice_is_told_to_the_model(string template, string written)
    {
        Script script = new(written, "I see.$");
        using LanguageModel model = script.Model(template);
        using IChatClient client = model.AsChatClient();
        ChatTool tool = Tool("open", """{"type":"object","properties":{"v":{}}}""");
        ChatSession session = new(client, new() { Chat = new() { Tools = [tool] } });

        ChatResponse response = await session.SendAsync("go", Token);

        Assert.Equal(("I see.", null), (response.Text, response.Error));
        Assert.Equal(4, session.Messages.Count);
        Assert.Contains("{\"a\": 2}", script.Prompt);
        Assert.Contains("Error: The arguments are no ", script.Prompt);
    }

    [Fact]
    public async Task What_a_tag_is_not_held_to_is_named()
    {
        const string schema =
            """{"type":"object","properties":{"code":{"pattern":"^a"},"size":{"type":"number","multipleOf":5}}}""";
        Script script = new(
            "«\n<function=odd>\n<parameter=code>\nb\n</parameter>\n<parameter=size>\n7\n</parameter>\n</function>\n»$"
        );

        (ChatResponse response, _) = await script.AskAsync(Parts, new() { Tools = [Tool("odd", schema), Tool("stop", Nothing)] });

        Assert.Equal("odd{\"code\":\"b\",\"size\":7}", Describe(response.Message!.Parts.OfType<ToolCallPart>()));
        Assert.Equal(2, response.Warnings.Count);
        Assert.Contains("#/properties/code/pattern", response.Warnings[0]);
        Assert.Contains("#/properties/size/multipleOf", response.Warnings[1]);
    }

    [Theory]
    [InlineData(Tagged)]
    [InlineData(Parts)]
    [InlineData(Bare)]
    [InlineData(Plain)]
    public async Task A_random_model_keeps_the_schema_of_a_strict_tool(string template)
    {
        const string schema = """
            {"type":"object","properties":{"kind":{"enum":["cat","dog"]},"age":{"type":"integer","minimum":0,"maximum":30},
            "isOld":{"type":"boolean"},"born":{"type":["string","null"],"format":"date"},"names":{"type":"array","maxItems":2,
            "items":{"type":["null","string"],"maxLength":5}}},"required":["kind","age"],"additionalProperties":false}
            """;
        ChatOptions options = new()
        {
            Tools = [Strict("pet", schema), Strict("stop", Nothing)],
            ToolChoice = ChatToolChoice.Required,
            ParallelToolCalls = false,
            Temperature = 1,
            MaxOutputTokens = 3500,
        };
        using LanguageModel model = Model(new CpuBackend(2), template, context: 4096);
        using IChatClient client = model.AsChatClient();

        ChatResponse[] responses = await Task.WhenAll(
            Enumerable
                .Range(0, 200)
                .Select(seed =>
                    client.CompleteAsync(
                        new() { Messages = [ChatMessage.User("a")], Options = options with { Seed = seed } },
                        Token
                    )
                )
        );

        foreach (ChatResponse response in responses)
        {
            Assert.Equal((ChatFinishReason.ToolCalls, ""), (response.FinishReason, response.Text));
            AssertFits(options, Assert.Single(response.Message!.Parts.OfType<ToolCallPart>()));
        }

        Assert.Equal(2, responses.Select(r => r.Message!.Parts.OfType<ToolCallPart>().Single().Name).Distinct().Count());
        (ChatResponse none, _) = await AskAsync(client, options with { ToolChoice = ChatToolChoice.None, MaxOutputTokens = 200 });
        Assert.Empty(none.Message!.Parts.OfType<ToolCallPart>());
        (ChatResponse named, _) = await AskAsync(client, options with { ToolChoice = ChatToolChoice.ForTool("stop") });
        Assert.Equal("stop", Assert.Single(named.Message!.Parts.OfType<ToolCallPart>()).Name);
    }

    [Fact]
    public async Task A_random_model_that_finds_no_end_of_a_text_has_an_open_call()
    {
        ChatOptions options = new()
        {
            Tools = [Strict("say", Any), Strict("stop", Nothing)],
            ToolChoice = ChatToolChoice.Required,
            ParallelToolCalls = false,
            Temperature = 1,
            MaxOutputTokens = 300,
        };
        using LanguageModel model = Model(new CpuBackend(2), Parts, context: 1024);
        using IChatClient client = model.AsChatClient();

        ChatResponse[] responses = await Task.WhenAll(
            Enumerable
                .Range(0, 50)
                .Select(seed =>
                    client.CompleteAsync(
                        new() { Messages = [ChatMessage.User("a")], Options = options with { Seed = seed } },
                        Token
                    )
                )
        );

        foreach (ChatResponse response in responses)
        {
            Assert.Equal(("", null), (response.Text, response.Error));
            Assert.Equal(response.HasOpenToolCall ? ChatFinishReason.Length : ChatFinishReason.ToolCalls, response.FinishReason);
            foreach (ToolCallPart call in response.Message?.Parts.OfType<ToolCallPart>() ?? [])
                AssertFits(options, call);
        }

        Assert.Contains(responses, response => response.HasOpenToolCall);
        Assert.Contains(responses, response => !response.HasOpenToolCall);
    }

    [Theory]
    [InlineData(Tagged)]
    [InlineData(Parts)]
    [InlineData(Bare)]
    [InlineData(Plain)]
    public void No_text_of_a_caller_becomes_a_mark(string template)
    {
        ConversationWriter writer = Writer(template);
        int harmless = Count("x");
        foreach (string mark in ToolLanguage.Marks)
            Assert.Equal(harmless, Count(mark));

        int Count(string text)
        {
            JsonElement json = JsonElement.Parse(
                new JsonObject { [text] = new JsonArray(text, 1.5, new JsonObject { ["a"] = text }) }.ToJsonString()
            );
            TemplateCall call = new(text, text, json);
            TemplatePrompt prompt = writer.Write(
                [
                    new("system", text),
                    new("user", text),
                    new("assistant", text) { Reasoning = text, Calls = [call, call] },
                    new("tool", text) { Answered = call },
                    new("tool", text) { Answered = call },
                    new("user", text),
                ],
                [new TemplateTool(text, text, json)],
                thinking: null,
                Token
            );
            Assert.Null(prompt.Error);
            return ToolLanguage.Tokenizer.Encode(prompt.Text, prompt.Trusted).Count(token => token.Token is > 90 or 1 or 2);
        }
    }

    [Theory]
    [InlineData(nameof(ToolCallForm.TaggedJson), "«\n{\"name\": \"say\", \"arguments\": {\"t\": \"aaaa\"}}\n»\n")]
    [InlineData(nameof(ToolCallForm.TaggedParameters), "«\n<function=say>\n<parameter=t>\naaaa\n</parameter>\n</function>\n»\n")]
    [InlineData(nameof(ToolCallForm.BareJson), "{\"name\": \"say\", \"parameters\": {\"t\": \"aaaa\"}}")]
    public async Task The_penalty_for_presence_rests_in_a_call(string form, string call)
    {
        ToolCallForm known = Enum.Parse<ToolCallForm>(form);
        ToolGrammar grammar = ToolGrammar.Create(known, [new ToolSchema("say", JsonElement.Parse(Any), IsStrict: true)]);
        bool canBeTwo = known != ToolCallForm.BareJson;

        List<ToolCall> calls =
        [
            .. (await AnswerAsync(canBeTwo ? call + call : call)).Select(update => update.Call).OfType<ToolCall>(),
        ];
        List<GenerationUpdate> text = await AnswerAsync("aaaa$");

        Assert.Equal(canBeTwo ? 2 : 1, calls.Count);
        Assert.All(calls, made => Assert.Equal("aaaa", JsonElement.Parse(made.Arguments).GetProperty("t").GetString()));
        Assert.DoesNotContain("aa", text[^1].Result!.Text);

        async Task<List<GenerationUpdate>> AnswerAsync(string written)
        {
            int[] tokens = ToolLanguage.Tokens(written);
            using GenerationRunner runner = Runner(
                new ScriptedBackend((text, logits) => logits[text.Length <= tokens.Length ? tokens[text.Length - 1] : 2] = 1),
                ToolLanguage.Tokenizer,
                context: 1024
            );
            return (
                await runner.AnswerAsync(
                    new GenerationPrompt(ToolLanguage.Tokens("a")),
                    new()
                    {
                        MaxTokens = tokens.Length + 1,
                        PresencePenalty = 1.5f,
                        Tools = new ToolRules(ToolUse.Free, grammar, IsSingle: false),
                    }
                )
            ).Updates;
        }
    }

    [Fact]
    public async Task The_tokens_for_calls_are_ready_before_the_model_works()
    {
        ScriptedBackend backend = new((_, logits) => logits[2] = 1);
        using GenerationRunner runner = Runner(backend, ToolLanguage.Tokenizer, 1024);
        GenerationVocabulary vocabulary = VocabularyOf(runner);
        bool? wasReady = null;
        backend.BeforeStep = () => wasReady ??= TrieOf(vocabulary) is not null;
        ToolGrammar grammar = ToolGrammar.Create(
            ToolCallForm.TaggedJson,
            [new ToolSchema("stop", JsonElement.Parse(Nothing), IsStrict: true)]
        );

        await runner.AnswerAsync(
            new GenerationPrompt(ToolLanguage.Tokens("a")),
            new() { Tools = new ToolRules(ToolUse.Free, grammar, IsSingle: false) }
        );

        Assert.True(wasReady);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_vocabulary")]
    private static extern ref GenerationVocabulary VocabularyOf(GenerationRunner runner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_trie")]
    private static extern ref TokenTrie? TrieOf(GenerationVocabulary vocabulary);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern ChatTool Create(
        string name,
        string description,
        JsonObject schema,
        Func<JsonElement, CancellationToken, Task<ToolOutput>> handler,
        bool isStrict
    );

    private static ChatTool Strict(string name, string schema) => Create(name, "", Schema(schema), Run, isStrict: true);

    private static ChatTool Tool(string name, string schema) => new(name, "", Schema(schema), Run);

    private static Task<ToolOutput> Run(JsonElement arguments, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    private static JsonObject Schema(string json) => JsonNode.Parse(json)!.AsObject();

    private static ToolCallPart Call(string id, string name, string arguments) => new(id, name, arguments);

    /// <summary>A request with the three tools of the tests, or some of them.</summary>
    private static ChatOptions Options(params string[] names) =>
        new()
        {
            Tools =
            [
                .. new[] { Tool("paint", Color), Tool("stop", Nothing), Tool("say", Any) }.Where(tool =>
                    names.Length == 0 || names.Contains(tool.Name)
                ),
            ],
        };

    private static string Describe(IEnumerable<ToolCallPart> calls) =>
        string.Join('|', calls.Select(call => call.Name + call.Arguments));

    private static void AssertFits(ChatOptions options, ToolCallPart call)
    {
        JsonElement schema = JsonElement.Parse(options.Tools.Single(tool => tool.Name == call.Name).InputSchema.ToJsonString());
        Assert.True(SchemaCheck.Fits(JsonElement.Parse(call.Arguments), schema, schema), call.Arguments);
    }

    [Theory]
    [InlineData("<tool_call> </tool_call>")]
    [InlineData("</think>")]
    public void A_mark_without_a_row_in_the_model_is_none(string marks)
    {
        TextTokenizer tokenizer = TinyLanguage.CreateTokenizer(
            LeadingSpaces.AreKept,
            endsReasoning: false,
            [.. marks.Split(' ').Select((mark, i) => new SpecialToken(mark, 96 + i, IsControl: true))]
        );
        using LanguageModel model = new(
            Runner(TinyLanguage.Mixes(), tokenizer, context: 128),
            tokenizer,
            Writer(Tagged),
            hasOwnTemplate: true
        );

        Assert.Null(model.ToolForm);
        Assert.False(model.MarksReasoning);
    }

    private static ConversationWriter Writer(string template) =>
        new(ChatTemplate.Parse(template, InferenceLimits.Default, Token), new Dictionary<string, string>(), TimeProvider.System);

    private static GenerationRunner Runner(IComputeBackend backend, TextTokenizer tokenizer, int context) =>
        TinyLanguage.Runner(backend, new GenerationSizes(4, context, 512, 128), tokenizer: tokenizer);

    private static LanguageModel Model(IComputeBackend backend, string template, int context, TextTokenizer? tokenizer = null)
    {
        tokenizer ??= ToolLanguage.Tokenizer;
        return new LanguageModel(Runner(backend, tokenizer, context), tokenizer, Writer(template), hasOwnTemplate: true);
    }

    private static async Task<(ChatResponse Response, List<ChatUpdate> Updates)> AskAsync(
        IChatClient client,
        ChatOptions options,
        params ChatMessage[] messages
    )
    {
        List<ChatUpdate> updates = [];
        ChatRequest request = new() { Messages = messages.Length == 0 ? [ChatMessage.User("a")] : messages, Options = options };
        await foreach (ChatUpdate update in client.StreamAsync(request, Token))
            updates.Add(update);
        return (updates[^1].Response!, updates);
    }

    /// <summary>A model that wants one token after the other, whatever it is allowed, and then no one in particular.</summary>
    internal sealed class Script(params string[] answers)
    {
        private int _answer = -1;
        private int _start;
        private int _length;

        internal TextTokenizer Tokenizer { get; init; } = ToolLanguage.Tokenizer;

        /// <summary>What the model read before its last answer.</summary>
        internal string Prompt { get; private set; } = "";

        internal LanguageModel Model(string template) =>
            ToolCallTests.Model(
                new ScriptedBackend(
                    (text, logits) =>
                    {
                        if (text.Length != _length + 1)
                        {
                            _answer++;
                            _start = text.Length;
                            Prompt = ToolLanguage.Tokenizer.Decode(text);
                        }

                        _length = text.Length;
                        int[] tokens = ToolLanguage.Tokens(answers[_answer]);
                        if (text.Length - _start < tokens.Length)
                            logits[tokens[text.Length - _start]] = 1;
                    }
                ),
                template,
                context: 8192,
                Tokenizer
            );

        internal async Task<(ChatResponse Response, List<ChatUpdate> Updates)> AskAsync(
            string template,
            ChatOptions options,
            params ChatMessage[] messages
        )
        {
            using LanguageModel model = Model(template);
            using IChatClient client = model.AsChatClient();
            return await ToolCallTests.AskAsync(client, options, messages);
        }
    }
}
