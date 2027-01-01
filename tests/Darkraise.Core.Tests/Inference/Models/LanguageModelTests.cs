using System.Text.Json.Nodes;
using Darkraise.DependencyInjection;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Inference.Models;

public sealed class LanguageModelTests : IDisposable
{
    private static readonly GenerationOptions Short = new() { MaxTokens = 12, Temperature = 0 };

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-language-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_model_answers_as_its_template_says(bool isGguf)
    {
        List<ModelLoadProgress> steps = [];
        using LanguageModel model = await LanguageModel.LoadAsync(
            Write(isGguf),
            options => options.Threads = 2,
            new Listener(steps),
            Token
        );

        GenerationResult answer = await model.AskAsync("a <s> b", Short, Token);

        Assert.Null(answer.Error);
        Assert.NotEqual(0, answer.AnswerTokens);
        Assert.Equal((true, "CPU"), (model.Info.HasChatTemplate, model.Device.Backend));
        Assert.Equal(steps.Select(step => step.LoadedBytes).Order(), steps.Select(step => step.LoadedBytes));
        Assert.Equal(steps[^1].TotalBytes, steps[^1].LoadedBytes);
        // The marks of the template are a token each, and those of the message are three characters.
        Assert.Equal(1 + "user: a <s> b\nassistant:".Length + 1, answer.PromptTokens);
    }

    [Fact]
    public async Task A_text_goes_on_without_the_template()
    {
        using LanguageModel model = LanguageModel.Load(TinyModel.WriteGguf(_folder, template: null));

        GenerationUpdate[] updates = await model.StreamAsync("a <s> b", Short, Token).ToArrayAsync(Token);
        GenerationResult asked = await model.AskAsync("a", Short, Token);

        Assert.Equal("a <s> b".Length, updates[^1].Result!.PromptTokens);
        Assert.Equal(updates[^1].Result!.Text, string.Concat(updates.Select(update => update.Text)));
        Assert.Equal("a <s> b", model.Tokenizer.Decode(model.Tokenizer.Encode("a <s> b")));
        Assert.False(model.Info.HasChatTemplate);
        Assert.Contains("LanguageModelOptions.ChatTemplate", asked.Error);
    }

    [Theory]
    [InlineData("text", 1)]
    [InlineData("list", 2)]
    [InlineData("file", 3)]
    [InlineData("option", 4)]
    [InlineData("other list", 0)]
    public async Task A_template_is_found_wherever_a_model_keeps_it(string place, int expected)
    {
        JsonObject Named(string name, string template) => new() { ["name"] = name, ["template"] = template };
        TinyModel.WriteFolder(
            _folder,
            new JsonObject
            {
                ["bos_token"] = null,
                ["chat_template"] = place switch
                {
                    "list" => new JsonArray(Named("tool_use", "abcde"), Named("default", "ab")),
                    "other list" => new JsonArray(Named("tool_use", "abcde")),
                    _ => "a",
                },
            }
        );
        if (place is "file" or "option")
            File.WriteAllText(Path.Combine(_folder, "chat_template.jinja"), "abc");
        using LanguageModel model = LanguageModel.Load(_folder, options =>
            options.ChatTemplate = place == "option" ? "abcd{{ bos_token }}" : null
        );

        Assert.Equal(expected, (await model.AskAsync("x", Short, Token)).PromptTokens);
        Assert.Equal(expected > 0, model.Info.HasChatTemplate);
    }

    [Theory]
    [InlineData("chat_template.jinja", "{% if %}")]
    [InlineData("tokenizer_config.json", "[1]")]
    [InlineData("tokenizer_config.json", "{")]
    public void A_damaged_file_is_refused(string name, string content)
    {
        TinyModel.WriteFolder(_folder, settings: null);
        File.WriteAllText(Path.Combine(_folder, name), content);

        Assert.ThrowsAny<FileFormatException>(() => LanguageModel.Load(_folder));
    }

    [Fact]
    public async Task Another_kind_of_model_is_refused_with_the_name_of_its_class()
    {
        Assert.Contains("MarianTranslator", Refuse(MarianCorpus.Folder("base", "int8")));
        Assert.Contains("GrammarTagger", Refuse(EncoderCorpus.Folder("gector")));
        Assert.Throws<ArgumentException>(() => LanguageModel.Load(""));
        await Assert.ThrowsAnyAsync<IOException>(() =>
            LanguageModel.LoadAsync(Path.Combine(_folder, "none.gguf"), cancellationToken: Token)
        );

        static string Refuse(string path) => Assert.Throws<UnsupportedFormatException>(() => LanguageModel.Load(path)).Message;
    }

    [Fact]
    public async Task Loading_can_be_stopped()
    {
        using CancellationTokenSource stop = new();
        List<ModelLoadProgress> steps = [];

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LanguageModel.LoadAsync(TinyModel.WriteGguf(_folder), null, new Listener(steps, stop.Cancel), stop.Token)
        );

        Assert.Single(steps);
    }

    [Fact]
    public async Task A_wrong_option_throws_and_a_disposed_model_too()
    {
        LanguageModel model = LanguageModel.Load(TinyModel.WriteGguf(_folder));
        await Assert.ThrowsAsync<ArgumentException>(() => model.AskAsync("a", new() { MaxTokens = 0 }, Token));
        Assert.Throws<ArgumentException>(() => model.StreamAsync("a", new() { Temperature = -1 }, Token));

        model.Dispose();
        model.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => model.AskAsync("a", cancellationToken: Token));
        Assert.Throws<ObjectDisposedException>(() => model.StreamAsync("a", cancellationToken: Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("small")]
    public async Task AddLanguageModel_loads_one_model_when_it_is_asked_for(string? key)
    {
        LanguageModel model;
        using (ServiceContainer container = new())
        {
            int loads = 0;
            container.AddLanguageModel(Path.Combine(_folder, "tiny.gguf"), _ => loads++, key);
            Assert.Equal(0, loads);
            TinyModel.WriteGguf(_folder);

            IChatClient client = key is null
                ? container.GetRequiredService<IChatClient>()
                : container.GetRequiredKeyedService<IChatClient>(key);
            model = key is null
                ? container.GetRequiredService<LanguageModel>()
                : container.GetRequiredKeyedService<LanguageModel>(key);

            Assert.Equal((1, model.Info.Name, "local"), (loads, client.Model, client.Provider));
            Assert.Null((await client.CompleteAsync("a", new ChatOptions { MaxOutputTokens = 3 }, Token)).Error);
        }

        await Assert.ThrowsAsync<ObjectDisposedException>(() => model.AskAsync("a", cancellationToken: Token));
    }

    private string Write(bool isGguf)
    {
        if (isGguf)
            return TinyModel.WriteGguf(_folder);
        TinyModel.WriteFolder(
            _folder,
            new JsonObject
            {
                ["bos_token"] = new JsonObject { ["content"] = "<s>" },
                ["eos_token"] = "</s>",
                ["chat_template"] = TinyModel.Template,
            }
        );
        return _folder;
    }

    // Progress<T> would report on other threads, in any order.
    private sealed class Listener(List<ModelLoadProgress> steps, Action? onStep = null) : IProgress<ModelLoadProgress>
    {
        public void Report(ModelLoadProgress value)
        {
            steps.Add(value);
            onStep?.Invoke();
        }
    }
}
