using System.ComponentModel;
using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Llm.Gemini;
using Darkraise.Llm.Http;
using Darkraise.Llm.Ollama;
using Darkraise.Llm.OpenAi;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Translation;

namespace Darkraise.Tests.Llm;

// Every C# sample of the README is a marked piece of this file, in the same order. The pieces that would call a provider run
// against a scripted client.
public sealed partial class LlmDocumentationTests : IDisposable
{
    // The samples write to it in place of the console.
    private readonly StringWriter Console = new() { NewLine = "\n" };

    public void Dispose() => Console.Dispose();

    [Fact]
    public void Every_sample_of_the_README_is_code_of_this_file()
    {
        var samples = Blocks("src/Darkraise/Llm/README.md", "```csharp", "```");

        Assert.Equal(
            Blocks("tests/Darkraise.Core.Tests/Llm/LlmDocumentationTests.cs", "// README:begin", "// README:end"),
            samples
        );
        Assert.NotEmpty(samples);
    }

    [Fact]
    public async Task The_first_sample_refuses_an_empty_key_before_it_sends_anything()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => AskFirstAsync(""));
    }

    private async Task AskFirstAsync(string apiKey)
    {
        // README:begin
        using var chat = new AnthropicClient(apiKey, "claude-haiku-5-5");
        ChatResponse answer = await chat.CompleteAsync("Translate to English: Привет, рейнджер!");
        Console.WriteLine(answer.IsSuccessful ? answer.Text : answer.Error.Message);
        // README:end
    }

    [Fact]
    public void A_client_for_each_provider()
    {
        var apiKey = "sk-readme";

        // README:begin
        using var openAi = new OpenAiClient(apiKey, "gpt-5.4-nano");
        using var gemini = new GeminiClient(apiKey, "gemini-3.8-flash");
        using var ollama = new OllamaClient("qwen3");
        using var deepSeek = new OpenAiCompatibleClient(CompatibleServer.DeepSeek, apiKey, "deepseek-flash");
        // README:end

        Assert.Equal(
            ["openai", "gemini", "ollama", "deepseek"],
            new IChatClient[] { openAi, gemini, ollama, deepSeek }.Select(client => client.Provider)
        );
    }

    [Fact]
    public async Task A_stream()
    {
        using var chat = new ScriptedChatClient().Answer("Once upon a time.");

        // README:begin
        await foreach (ChatUpdate update in chat.StreamAsync("Tell a story."))
        {
            Console.Write(update.Text);
            if (update.Response is { IsSuccessful: false } failed)
                Console.WriteLine(failed.Error.Message);
        }
        // README:end

        Assert.Equal("Once upon a time.", Console.ToString());
    }

    [Fact]
    public async Task A_typed_answer()
    {
        using var chat = new ScriptedChatClient().Answer("""{"result":[{"Wrong":"go","Right":"goes","Kind":"Grammar"}]}""");
        var paragraph = "She go to school.";

        // README:begin
        ChatResponse<List<Finding>> found = await chat.CompleteAsync(
            $"List the language errors in this paragraph:\n{paragraph}",
            ProofJson.Default.ListFinding
        );
        if (!found.IsSuccessful)
            Console.WriteLine(found.Error.Message);
        else
            foreach (Finding finding in found.Value)
                Console.WriteLine($"{finding.Wrong} -> {finding.Right}");
        // README:end

        Assert.Equal("go -> goes\n", Console.ToString());
    }

    // README:begin
    enum FindingKind
    {
        Spelling,
        Grammar,
    }

    sealed record Finding([Description("The wrong words, exactly as in the text")] string Wrong, string Right, FindingKind Kind);

    [JsonSourceGenerationOptions(UseStringEnumConverter = true)]
    [JsonSerializable(typeof(List<Finding>))]
    sealed partial class ProofJson : JsonSerializerContext;

    // README:end

    [Fact]
    public async Task A_session_with_a_tool()
    {
        using var chat = new ScriptedChatClient()
            .Call(new ToolCallPart("call_1", "find_term", """{"Term":"рейнджер"}"""))
            .Answer("A ranger.");
        var glossary = new Dictionary<string, string> { ["рейнджер"] = "ranger" };

        // README:begin
        ChatTool findTerm = ChatTool.Create(
            "find_term",
            "Finds the English name of a game term.",
            GameJson.Default.TermQuery,
            (query, cancellationToken) => Task.FromResult(glossary.GetValueOrDefault(query.Term, "unknown"))
        );
        var session = new ChatSession(chat, new ChatSessionOptions { Chat = new ChatOptions { Tools = [findTerm] } });
        ChatResponse reply = await session.SendAsync("What is a рейнджер called in English?");
        Console.WriteLine(reply.IsSuccessful ? reply.Text : reply.Error.Message);
        // README:end

        Assert.Equal("A ranger.\n", Console.ToString());
        var result = Assert.IsType<ToolResultPart>(Assert.Single(session.Messages[2].Parts));
        Assert.Equal([new TextPart("ranger")], result.Output.Parts);
    }

    // README:begin
    sealed record TermQuery([Description("The term in its basic form")] string Term);

    [JsonSerializable(typeof(TermQuery))]
    sealed partial class GameJson : JsonSerializerContext;

    // README:end

    [Fact]
    public async Task A_picture()
    {
        using var chat = new ScriptedChatClient().Answer("Keep out.");
        byte[] picture = [1, 2, 3];

        // README:begin
        ChatMessage question = ChatMessage.User(new TextPart("What does the sign say?"), new FilePart(picture, "image/png"));
        ChatResponse seen = await chat.CompleteAsync(new ChatRequest { Messages = [question] });
        Console.WriteLine(seen.IsSuccessful ? seen.Text : seen.Error.Message);
        // README:end

        Assert.Equal("Keep out.\n", Console.ToString());
    }

    [Fact]
    public async Task A_translation()
    {
        using var chat = new ScriptedChatClient().Answer("Hello, <Player>, brave ranger!");
        var text = "Привет, <Player>, отважный рейнджер!";

        // README:begin
        var translator = new ChatTranslator(
            chat,
            new ChatTranslatorOptions
            {
                Instructions = "Quest text of a space game. Keep it short and lively.",
                Glossary = [new("космический рейнджер", "space ranger") { Stem = "рейнджер" }],
                ProtectedText = SpaceRangerText.ProtectedText,
            }
        );
        TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
        Console.WriteLine(line.IsSuccessful ? line.TargetText : line.Error);
        // README:end

        Assert.Equal("Hello, <Player>, brave ranger!\n", Console.ToString());
        Assert.Contains("космический рейнджер = space ranger", Assert.Single(chat.Requests).Messages[0].Text);
    }

    [Fact]
    public void Settings_for_retries()
    {
        var apiKey = "sk-readme";

        // README:begin
        using var chat = new OpenAiClient(
            new OpenAiOptions
            {
                ApiKey = apiKey,
                Model = "gpt-5.4-nano",
                Timeout = TimeSpan.FromMinutes(2),
                Retry = new LlmRetryOptions { MaxRetries = 2, RetryLostAnswers = true },
            }
        );
        // README:end

        Assert.Equal("gpt-5.4-nano", chat.Model);
    }

    [Fact]
    public void A_server_without_a_profile()
    {
        // README:begin
        CompatibleServer server = CompatibleServer.At("http://localhost:8080/v1") with
        {
            Name = "my-server",
            StructuredOutput = StructuredOutputSupport.JsonObject,
            TopKField = "top_k",
        };
        using var own = new OpenAiCompatibleClient(server, apiKey: "", "my-model");
        // README:end

        Assert.Equal("my-server", own.Provider);
    }

    [Fact]
    public void Registration()
    {
        var apiKey = "sk-readme";
        using var container = new ServiceContainer();

        // README:begin
        container.AddAnthropic(options =>
        {
            options.ApiKey = apiKey;
            options.Model = "claude-haiku-5-5";
        });
        container.AddOllama(options => options.Model = "qwen3", key: "local");
        container.AddChatTranslator(options => options.ProtectedText = SpaceRangerText.ProtectedText, clientKey: "local");

        var hosted = container.GetRequiredService<IChatClient>();
        var local = container.GetRequiredKeyedService<IChatClient>("local");
        // README:end

        Assert.Equal(("anthropic", "ollama"), (hosted.Provider, local.Provider));
        Assert.IsType<ChatTranslator>(container.GetRequiredService<ITranslator>());
    }

    // Without the indentation, which is deeper here than there.
    private static List<string> Blocks(string path, string begin, string end)
    {
        var blocks = new List<string>();
        List<string>? block = null;
        foreach (var line in File.ReadAllLines(RepositoryFiles.Path(path)).Select(line => line.Trim()))
        {
            if (line == begin)
                block = [];
            else if (line == end && block is not null)
            {
                blocks.Add(string.Join('\n', block).Trim());
                block = null;
            }
            else
                block?.Add(line);
        }
        return blocks;
    }
}
