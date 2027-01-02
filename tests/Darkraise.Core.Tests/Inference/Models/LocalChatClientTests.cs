using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Inference;
using Darkraise.Inference.Running;
using Darkraise.Inference.Templates;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Running;

namespace Darkraise.Tests.Inference.Models;

public sealed class LocalChatClientTests
{
    private const string Template =
        "{% for m in messages %}{{ m.role[0] | upper }}:{{ m.content }};{% endfor %}"
        + "{% if enable_thinking is defined and not enable_thinking %}<think></think>{% endif %}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_conversation_is_written_read_and_answered()
    {
        Script script = new("[He asks.]Blue. And green.$");
        using LanguageModel model = script.Model();
        using IChatClient client = model.AsChatClient();
        ChatRequest request = Request(
            new ChatOptions { System = "Be short." },
            ChatMessage.User("sea?"),
            new ChatMessage(ChatRole.Assistant, [new ReasoningPart("It is easy."), new TextPart("Blue.")]),
            ChatMessage.User("And <think>?")
        );

        List<ChatUpdate> updates = [];
        await foreach (ChatUpdate update in client.StreamAsync(request, Token))
            updates.Add(update);
        ChatResponse response = updates[^1].Response!;

        Assert.Equal(TinyLanguage.Tokenizer.Encode("S:Be short.;U:sea?;A:Blue.;U:And <think>?;"), script.Prompt);
        Assert.Equal("He asks.", string.Concat(updates.Select(update => update.Reasoning)));
        Assert.Equal("Blue. And green.", string.Concat(updates.Select(update => update.Text)));
        Assert.Equal([new ReasoningPart("He asks."), new TextPart("Blue. And green.")], response.Message!.Parts);
        Assert.Equal(
            (ChatFinishReason.Stop, "Complete", null),
            (response.FinishReason, response.RawFinishReason, response.Error)
        );
        Assert.Equal((model.Info.Name, "local"), (response.Model, client.Provider));
        Assert.NotNull(response.Usage);
        Assert.Equal(
            (script.Prompt.Length, 0, "[He asks.]Blue. And green.".Length),
            (response.Usage.InputTokens, response.Usage.CacheReadTokens, response.Usage.OutputTokens)
        );
        Assert.Empty(response.Warnings);
        Assert.Equal(response.Text, (await client.CompleteAsync(request, Token)).Text);
    }

    [Theory]
    [InlineData("tools")]
    [InlineData("tool choice")]
    [InlineData("tool result")]
    [InlineData("file")]
    [InlineData("extra body")]
    [InlineData("schema")]
    [InlineData("schema with half a pair of surrogates")]
    [InlineData("schema that is too deep")]
    public async Task What_it_cannot_do_is_an_error_and_not_left_out(string what)
    {
        Script script = new("Blue.$");
        using LanguageModel model = script.Model();
        using IChatClient client = model.AsChatClient();
        ChatOptions options = what switch
        {
            "tools" => new() { Tools = [new ChatTool("look", "Looks.", new JsonObject { ["type"] = "object" }, LookAsync)] },
            "tool choice" => new() { ToolChoice = ChatToolChoice.Required },
            "extra body" => new() { ExtraBody = new JsonObject { ["top_a"] = 1 } },
            "schema" => new() { OutputFormat = new ChatOutputFormat("a", new JsonObject { ["not"] = new JsonObject() }) },
            "schema with half a pair of surrogates" => new()
            {
                OutputFormat = new ChatOutputFormat(
                    "a",
                    JsonNode.Parse("""{"type":"object","properties":{},"title":"\ud800"}""")!.AsObject()
                ),
            },
            "schema that is too deep" => new() { OutputFormat = new ChatOutputFormat("a", DeepSchema(2_000)) },
            _ => new(),
        };
        ChatMessage[] messages = what switch
        {
            "tool result" =>
            [
                ChatMessage.User("a"),
                new(ChatRole.Assistant, [new ToolCallPart("1", "look", "{}")]),
                new(ChatRole.Tool, [new ToolResultPart("1", "look", ToolOutput.FromText("b"))]),
            ],
            "file" => [new(ChatRole.User, [new TextPart("a"), new FilePart(new byte[] { 1 }, "image/png")])],
            _ => [ChatMessage.User("a")],
        };

        ChatResponse response = await client.CompleteAsync(Request(options, messages), Token);

        Assert.Equal(LlmErrorKind.Unsupported, response.Error?.Kind);
        Assert.Null(response.Message);
        Assert.Empty(script.Prompt);

        static Task<ToolOutput> LookAsync(JsonElement arguments, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        static JsonObject DeepSchema(int levels)
        {
            JsonObject schema = new() { ["type"] = "string" };
            for (int i = 0; i < levels; i++)
                schema = new JsonObject { ["type"] = "array", ["items"] = schema };
            return schema;
        }
    }

    [Fact]
    public async Task Each_end_and_failure_has_its_kind()
    {
        Assert.Equal((ChatFinishReason.Length, "Bl", null), await Ask(new ChatOptions { MaxOutputTokens = 2 }));
        Assert.Equal((ChatFinishReason.Stop, "Bl", null), await Ask(new ChatOptions { StopSequences = ["ue"] }));
        Assert.Equal((ChatFinishReason.None, "", LlmErrorKind.InvalidRequest), await Ask(new ChatOptions { Temperature = -1 }));
        Assert.Equal(
            (ChatFinishReason.None, "", LlmErrorKind.InvalidRequest),
            await Ask(new ChatOptions(), "{{ raise_exception('No.') }}")
        );
        Assert.Equal((ChatFinishReason.None, "", LlmErrorKind.InvalidRequest), await Ask(new ChatOptions(), "{# #}"));
        Assert.Equal((ChatFinishReason.None, "", LlmErrorKind.Unsupported), await Ask(new ChatOptions(), template: null));
        Assert.Equal(
            (ChatFinishReason.None, "", LlmErrorKind.ContextTooLong),
            await Ask(new ChatOptions { System = new string('a', 200) })
        );
        Assert.Equal((ChatFinishReason.None, "", LlmErrorKind.NotFound), await Ask(new ChatOptions { Model = "other" }));
        Assert.Equal((ChatFinishReason.None, "Bl", LlmErrorKind.ServerError), await Ask(new ChatOptions(), failsAt: 3));

        static async Task<(ChatFinishReason, string, LlmErrorKind?)> Ask(
            ChatOptions options,
            string? template = Template,
            int failsAt = 0
        )
        {
            Script script = new("Blue.$") { FailsAt = failsAt };
            using LanguageModel model = script.Model(template);
            using IChatClient client = model.AsChatClient();
            ChatResponse response = await client.CompleteAsync(Request(options, ChatMessage.User("a")), Token);
            return (response.FinishReason, response.Text, response.Error?.Kind);
        }
    }

    [Fact]
    public async Task A_typed_answer_fits_its_type()
    {
        string folder = Directory.CreateTempSubdirectory("darkraise-typed-").FullName;
        try
        {
            // The numbers of this model are random, so only the schema makes its answers what they are.
            using LanguageModel model = LanguageModel.Load(TinyModel.WriteGguf(folder));
            using IChatClient client = model.AsChatClient();

            for (int seed = 0; seed < 4; seed++)
            {
                ChatResponse<Pet> response = await client.CompleteAsync(
                    "Which one?",
                    PetJson.Default.Pet,
                    new ChatOptions { Seed = seed, Temperature = 1 },
                    Token
                );

                Assert.Null(response.Error);
                Assert.True(Enum.IsDefined(response.Value!.Kind));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(ReasoningEffort.None, true, true, false)]
    [InlineData(ReasoningEffort.High, true, false, false)]
    [InlineData(ReasoningEffort.Maximum, true, false, false)]
    [InlineData(ReasoningEffort.Minimal, true, false, true)]
    [InlineData(ReasoningEffort.Medium, true, false, true)]
    [InlineData(ReasoningEffort.None, false, false, true)]
    [InlineData(ReasoningEffort.High, false, false, true)]
    public async Task Reasoning_goes_through_the_switch_of_the_template(
        ReasoningEffort effort,
        bool hasSwitch,
        bool isSwitchedOff,
        bool warns
    )
    {
        Script script = new("Blue.$");
        using LanguageModel model = script.Model(hasSwitch ? Template : "U:{{ messages[0].content }};");
        using IChatClient client = model.AsChatClient();

        ChatResponse response = await client.CompleteAsync("a", new ChatOptions { Reasoning = effort }, Token);

        Assert.Equal("Blue.", response.Text);
        int[] asked = [.. TinyLanguage.Tokenizer.Encode("U:a;")];
        Assert.Equal(isSwitchedOff ? [.. asked, TinyLanguage.ReasoningStart, TinyLanguage.ReasoningEnd] : asked, script.Prompt);
        Assert.Equal(warns, response.Warnings.Count > 0);
    }

    [Theory]
    [InlineData(null, "TopP, TopK, MinP, Seed")]
    [InlineData(0.0, null)]
    [InlineData(1.0, null)]
    public async Task Sampling_that_the_usual_temperature_leaves_out_is_named(double? temperature, string? named)
    {
        using LanguageModel model = new Script("Blue.$").Model();
        using IChatClient client = model.AsChatClient();
        ChatOptions options = new()
        {
            Temperature = temperature,
            TopP = 0.9,
            TopK = 50,
            MinP = 0.1,
            Seed = 1,
        };

        ChatResponse response = await client.CompleteAsync("a", options, Token);

        Assert.Equal(named is null ? 0 : 1, response.Warnings.Count);
        Assert.Contains(named ?? "", string.Concat(response.Warnings));
        Assert.Empty((await client.CompleteAsync("a", new ChatOptions { RepetitionPenalty = 1.1 }, Token)).Warnings);
    }

    [Fact]
    public async Task An_open_mark_at_the_end_of_the_prompt_begins_the_reasoning()
    {
        Script script = new("He asks.]Blue.$");
        using LanguageModel model = script.Model("{{ messages[0].content }}<think>");
        using IChatClient client = model.AsChatClient();

        ChatResponse response = await client.CompleteAsync("a", cancellationToken: Token);

        Assert.Equal(("He asks.", "Blue."), (Assert.Single(response.Message!.Parts.OfType<ReasoningPart>()).Text, response.Text));
    }

    [Fact]
    public async Task Long_seeds_differ_in_all_their_bits()
    {
        using LanguageModel model = Script.Model(TinyLanguage.Mixes(), Template);
        using IChatClient client = model.AsChatClient();

        string[] answers = await Task.WhenAll(new[] { 1L, 1L, 2L, 1L + (1L << 40) }.Select(AskAsync));

        Assert.Equal(answers[0], answers[1]);
        Assert.Equal(3, answers.Distinct().Count());

        async Task<string> AskAsync(long seed) =>
            (
                await client.CompleteAsync(
                    "a",
                    new ChatOptions
                    {
                        Seed = seed,
                        Temperature = 2,
                        MaxOutputTokens = 20,
                    },
                    Token
                )
            ).Text;
    }

    [Fact]
    public async Task Disposing_a_client_leaves_the_model_alone()
    {
        using LanguageModel model = new Script("Blue.$").Model();
        IChatClient client = model.AsChatClient();
        client.Dispose();

        // As with every client, a mistake shows when the answer is read.
        IAsyncEnumerable<ChatUpdate> updates = client.StreamAsync(Request(new(), ChatMessage.User("a")), Token);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await updates.FirstAsync(Token));
        Assert.Equal("Blue.", (await model.AskAsync("a", cancellationToken: Token)).Text);

        using IChatClient other = model.AsChatClient();
        using CancellationTokenSource stopped = new();
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => other.CompleteAsync("a", cancellationToken: stopped.Token));
    }

    private static ChatRequest Request(ChatOptions options, params ChatMessage[] messages) =>
        new() { Messages = messages, Options = options };

    /// <summary>A model that writes one answer, and remembers what it read.</summary>
    private sealed class Script(string answer)
    {
        private readonly int[] _tokens = TinyLanguage.Tokens(answer);
        private int _step;

        internal int FailsAt { get; init; }

        internal int[] Prompt { get; private set; } = [];

        internal LanguageModel Model(string? template = Template)
        {
            ScriptedBackend backend = new(
                (text, logits) =>
                {
                    if (_step == 0)
                        Prompt = text;
                    logits[_tokens[_step]] = 1;
                    _step = (_step + 1) % _tokens.Length;
                }
            );
            int steps = 0;
            backend.BeforeStep = () =>
            {
                if (++steps == FailsAt)
                    throw new ComputeDeviceException("The card is lost.");
            };
            return Model(backend, template);
        }

        internal static LanguageModel Model(ScriptedBackend backend, string? template) =>
            new(
                TinyLanguage.Runner(backend),
                TinyLanguage.Tokenizer,
                template is null
                    ? null
                    : new ConversationWriter(
                        ChatTemplate.Parse(template, InferenceLimits.Default, Token),
                        new Dictionary<string, string>(),
                        TimeProvider.System
                    ),
                hasOwnTemplate: template is not null
            );
    }
}

internal enum PetKind
{
    Cat,
    Dog,
}

internal sealed record Pet(PetKind Kind, bool IsOld);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Pet))]
internal sealed partial class PetJson : JsonSerializerContext;
