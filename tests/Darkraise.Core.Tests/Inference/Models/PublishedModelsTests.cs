using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Translation;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Constraints;
using Darkraise.Translation;

namespace Darkraise.Tests.Inference.Models;

/// <summary>
/// Uses the language models that <c>tools/inference/models.py fetch decoders</c> downloads, and Gemma 3 4B of <c>measuring</c>.
/// <c>DARKRAISE_INFERENCE_MODELS</c> names their folder.
/// </summary>
[Trait("Category", "ModelFiles")]
public sealed class PublishedModelsTests
{
    // What the server of llama.cpp b13865 writes for the first ten Russian lines of neutral.json with the same file and prompt,
    // always the likeliest token.
    private static readonly (string Text, int[] Tokens)[] Reference =
    [
        ("In the morning we drink tea in the kitchen.", [937, 252, 11780, 459, 8819, 17890, 280, 252, 25048, 13, 120020]),
        ("It is raining in the city today.", [2171, 316, 114141, 280, 252, 5069, 5247, 13, 120020]),
        ("My sister is learning to play the violin.", [7752, 18905, 316, 4211, 287, 2442, 252, 64522, 13, 120020]),
        ("The train to Kazan departs at half nine.", [628, 8314, 287, 39087, 263, 1852, 10763, 552, 5111, 15876, 13, 120020]),
        ("The library is closed on Mondays.", [628, 6924, 316, 8788, 377, 74252, 1183, 13, 120020]),
        ("He forgot his umbrella on the bus.", [4933, 24937, 1207, 57322, 377, 252, 3154, 13, 120020]),
        ("Children build a house out of sand.", [24060, 3020, 244, 5205, 904, 279, 11718, 13, 120020]),
        ("There are three green apples on the table.", [2644, 431, 2310, 6571, 16589, 377, 252, 4078, 13, 120020]),
        ("Yesterday I bought a new desk lamp.", [110549, 360, 15721, 244, 990, 34926, 31995, 13, 120020]),
        ("What will the weather be like tomorrow?", [2581, 823, 252, 9969, 362, 1447, 32104, 30, 120020]),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HunYuan_translates_with_the_tokens_of_llama_cpp()
    {
        string path = PathOf("Hy-MT3-1.8B-GGUF/Hy-MT3-1.8B-Q8_0.gguf");
        TranslationInput[] inputs =
        [
            .. ReadLines()
                .Take(Reference.Length)
                .Select(line => new TranslationInput(Languages.Russian, Languages.English, line)),
        ];
        string?[] translations;
        using (LanguageModel model = LanguageModel.Load(path))
        using (IChatClient client = model.AsChatClient())
        {
            ChatTranslator translator = new(
                client,
                new ChatTranslatorOptions
                {
                    Prompt = TranslationPrompts.HunYuan,
                    Chat = new ChatOptions { Temperature = 0 },
                }
            );
            TranslationResult[] results = await Task.WhenAll(inputs.Select(input => translator.TranslateAsync(input, Token)));
            Assert.All(results, result => Assert.Null(result.Error));
            translations = [.. results.Select(result => result.TargetText)];
        }

        int texts = translations.Zip(Reference).Count(pair => pair.First == pair.Second.Text);
        int tokens = CountEqualTokens(path, [.. inputs.Select(input => TranslationPrompts.HunYuan(input, []))]);

        Assert.True(texts >= 9 && tokens >= 9, $"{texts} texts and the tokens of {tokens} are equal");
    }

    [Fact]
    public async Task A_small_model_gives_typed_answers()
    {
        using LanguageModel model = LanguageModel.Load(PathOf("Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf"));
        using IChatClient client = model.AsChatClient();
        ChatOptions options = new() { Temperature = 0, Reasoning = ReasoningEffort.None };

        ChatResponse<City> city = await client.CompleteAsync(
            "Paris is the capital of France and has two million inhabitants. Describe the city of this sentence.",
            CityJson.Default.City,
            options,
            Token
        );
        ChatResponse thought = await client.CompleteAsync("What is 2 + 3?", new ChatOptions { Temperature = 0 }, Token);

        Assert.Null(city.Error);
        Assert.Equal(("Paris", "France", true), (city.Value!.Name, city.Value.Country, city.Value.IsCapital));
        Assert.Empty(city.Message!.Parts.OfType<ReasoningPart>());
        Assert.NotEmpty(Assert.Single(thought.Message!.Parts.OfType<ReasoningPart>()).Text);
        Assert.Contains("5", thought.Text);
        Assert.Equal(ChatFinishReason.Stop, thought.FinishReason);
    }

    [Theory]
    [InlineData("Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf", 1)]
    [InlineData("Qwen3.5-0.8B", 2)]
    [InlineData("Qwen3.5-0.8B-merged-GGUF/Qwen3.5-0.8B-Q8_0.gguf", 2)]
    // These two know no tools and read of them in the words of the engine. Of the smaller one only the form of its answers is held.
    [InlineData("gemma-3-4b-it-GGUF/gemma-3-4b-it-Q4_K_M.gguf", 4)]
    [InlineData("gemma-3-1b-it-GGUF/gemma-3-1b-it-Q4_K_M.gguf", 10)]
    public async Task A_small_model_calls_the_right_tool_of_two(string path, int mostWrong)
    {
        (string Question, string Tool, string Argument)[] asked =
        [
            ("What is the weather in Paris?", "get_weather", "Paris"),
            ("Is it raining in Oslo right now?", "get_weather", "Oslo"),
            ("How warm is it in Lisbon today?", "get_weather", "Lisbon"),
            ("Will I need a coat in Toronto today?", "get_weather", "Toronto"),
            ("Tell me the weather of Nairobi.", "get_weather", "Nairobi"),
            ("How many euros are 20 dollars?", "convert_money", "20"),
            ("Convert 150 yen to pounds.", "convert_money", "150"),
            ("I have 75 Swiss francs. What is that in dollars?", "convert_money", "75"),
            ("What are 300 pesos worth in euros?", "convert_money", "300"),
            ("Change 42 pounds into kroner, please.", "convert_money", "42"),
        ];
        using LanguageModel model = LanguageModel.Load(PathOf(path), o =>
            o.Device = path.StartsWith("gemma-3-4b", StringComparison.Ordinal) ? DevicePreference.PreferGpu : o.Device
        );
        using IChatClient client = model.AsChatClient();
        ChatOptions options = new()
        {
            Temperature = 0,
            Tools =
            [
                ChatTool.Create("get_weather", "The weather of a city today.", CityJson.Default.Place, (_, _) =>
                    Task.FromResult("")
                ),
                ChatTool.Create(
                    "convert_money",
                    "Converts an amount of money from one currency to another.",
                    CityJson.Default.Money,
                    (_, _) => Task.FromResult("")
                ),
            ],
        };

        List<string> wrong = [];
        foreach ((string question, string tool, string argument) in asked)
        {
            ChatResponse response = await client.CompleteAsync(question, options, Token);
            ToolCallPart[] calls = [.. response.Message!.Parts.OfType<ToolCallPart>()];
            if (
                response.FinishReason != ChatFinishReason.ToolCalls
                || calls is not [var call]
                || call.Name != tool
                || !call.Arguments.Contains(argument, StringComparison.Ordinal)
            )
                wrong.Add($"{question} [{string.Join(", ", calls.Select(made => made.Name + made.Arguments))}] {response.Text}");
            Assert.DoesNotMatch(
                """^\s*(```\w*\s*)?\{[\s\S]*"(name|function)"\s*:[\s\S]*"(parameters|arguments)"\s*:""",
                response.Text
            );
            foreach (ToolCallPart made in calls)
            {
                JsonElement schema = JsonElement.Parse(options.Tools.Single(t => t.Name == made.Name).InputSchema.ToJsonString());
                Assert.True(SchemaCheck.Fits(JsonElement.Parse(made.Arguments), schema, schema));
            }
        }

        Assert.True(wrong.Count <= mostWrong, $"{wrong.Count} of {asked.Length} are wrong: {string.Join('\n', wrong)}");
    }

    [Fact]
    public async Task A_session_answers_with_what_a_tool_says()
    {
        using LanguageModel model = LanguageModel.Load(PathOf("Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf"));
        string? asked = null;
        ChatTool weather = ChatTool.Create("get_weather", "The weather of a city today.", CityJson.Default.Place, (city, _) =>
        {
            asked = city.Name;
            return Task.FromResult("Heavy rain, 23 degrees.");
        });
        using IChatClient client = model.AsChatClient();
        ChatSession session = new(
            client,
            new()
            {
                Chat = new() { Tools = [weather], Temperature = 0 },
            }
        );
        ChatSession sampled = new(client, new() { Chat = new() { Tools = [weather] } });

        ChatResponse response = await session.SendAsync("Do I need an umbrella in Huế? How many degrees are there?", Token);
        ChatResponse other = await sampled.SendAsync("Do I need an umbrella in Huế?", Token);

        Assert.Equal((null, ChatFinishReason.Stop), (response.Error, response.FinishReason));
        Assert.Equal("Huế", asked);
        Assert.Contains("23", response.Text);
        Assert.Contains("umbrella", response.Text);
        Assert.Equal((null, ChatFinishReason.Stop), (other.Error, other.FinishReason));
        Assert.NotEqual("", other.Text);
    }

    // The reference is given to the model, which has to want each of its tokens most.
    private static int CountEqualTokens(string path, string[] messages)
    {
        TextTokenizer tokenizer;
        ConversationWriter conversations;
        using (StoredModel stored = DecoderCorpus.Open(path))
        {
            tokenizer = TextTokenizer.Open(stored.Folder, InferenceLimits.Default, Token);
            conversations = ConversationWriter.Create(
                ConversationWriter.FindTemplate(stored.Folder)!,
                stored.Folder,
                tokenizer,
                InferenceLimits.Default,
                TimeProvider.System,
                Token
            );
        }

        using DecoderRunner runner = new(path, cacheType: TensorType.F16);
        int equal = 0;
        foreach ((string message, (_, int[] expected)) in messages.Zip(Reference))
        {
            var prompt = conversations.Write([new("user", message)], [], thinking: null, Token);
            int[] asked = [.. tokenizer.Encode(prompt.Text, prompt.Trusted).Select(token => token.Token)],
                all = [.. asked, .. expected[..^1]];
            float[] logits = runner.Run(new DecoderPiece(0, 0, all))[0].Logits;
            int columns = logits.Length / all.Length;
            int[] wanted =
            [
                .. Enumerable
                    .Range(asked.Length - 1, expected.Length)
                    .Select(row => Probabilities.IndexOfLargest(logits.AsSpan(row * columns, columns))),
            ];
            if (wanted.SequenceEqual(expected))
                equal++;
        }

        return equal;
    }

    private static string[] ReadLines()
    {
        using JsonDocument neutral = JsonDocument.Parse(
            File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/conformance/inference/neutral.json"))
        );
        return [.. neutral.RootElement.GetProperty("russian").EnumerateArray().Select(line => line.GetString()!)];
    }

    private static string PathOf(string name)
    {
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        string path = Path.Combine(folder, name);
        Assert.SkipUnless(Path.Exists(path), $"{name} was not downloaded");
        return path;
    }
}

internal sealed record Place(string Name);

internal sealed record Money(decimal Amount, string From, string To);

internal sealed record City(string Name, string Country, bool IsCapital);

[JsonSerializable(typeof(City))]
[JsonSerializable(typeof(Money))]
[JsonSerializable(typeof(Place))]
internal sealed partial class CityJson : JsonSerializerContext;
