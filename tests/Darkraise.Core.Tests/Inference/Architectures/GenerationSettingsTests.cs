using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Files;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Architectures;

public sealed class GenerationSettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-settings-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_folder_says_how_tokens_are_drawn_and_which_ones_end()
    {
        GenerationSettings settings = ReadFolder(
            """{"do_sample":true,"temperature":0.7,"top_k":20,"top_p":0.8,"repetition_penalty":1.05,"eos_token_id":[7,9]}""",
            """{"eos_token_id":9}""",
            """{"eos_token":{"content":"<end>","special":true}}"""
        );

        Assert.Equal(
            new SamplingSettings
            {
                Temperature = 0.7f,
                TopK = 20,
                TopP = 0.8f,
                RepetitionPenalty = 1.05f,
            },
            Usual(settings)
        );
        Assert.Equal([7, 9], settings.EndTokens);
        Assert.Equal(["<end>"], settings.EndTexts);
    }

    [Theory]
    [InlineData("""{"temperature":0.7}""", 0)]
    [InlineData("""{"do_sample":false,"temperature":0.7}""", 0)]
    [InlineData("""{"do_sample":true}""", 1)]
    [InlineData("""{"do_sample":true,"temperature":null,"top_k":-1}""", 1)]
    [InlineData("""{}""", 0)]
    public void Chance_is_only_there_when_the_file_asks_for_it(string generation, float temperature)
    {
        GenerationSettings settings = ReadFolder(generation, """{"eos_token_id":3}""", """{"eos_token":"</s>"}""");

        Assert.Equal(new SamplingSettings { Temperature = temperature }, Usual(settings));
        Assert.Equal([3], settings.EndTokens);
        Assert.Equal(["</s>"], settings.EndTexts);
    }

    [Fact]
    public void A_folder_without_these_files_gives_the_plain_choice()
    {
        GenerationSettings settings = ReadFolder(null, null, null);

        Assert.Equal(new SamplingSettings(), Usual(settings));
        Assert.Empty(settings.EndTokens);
        Assert.Empty(settings.EndTexts);
    }

    [Theory]
    [InlineData(null, 1, 64, 0.95f)]
    [InlineData("""{"do_sample":true}""", 1, 64, 0.95f)]
    [InlineData("""{"do_sample":true,"top_k":20}""", 1, 20, 0.95f)]
    [InlineData("""{"do_sample":true,"temperature":0.5}""", 0.5f, 0, 1)]
    [InlineData("""{"do_sample":false,"top_k":20}""", 0, 20, 1)]
    public void A_family_says_what_its_files_leave_open(string? generation, float temperature, int topK, float topP)
    {
        GenerationSettings settings = ReadFolder(generation, null, null, DecoderFamily.Gemma3);

        Assert.Equal(
            new SamplingSettings
            {
                Temperature = temperature,
                TopK = topK,
                TopP = topP,
            },
            Usual(settings)
        );
        Assert.Equal(["<end_of_turn>"], settings.EndTexts);
    }

    [Fact]
    public void The_choice_of_a_family_goes_with_its_temperature()
    {
        GenerationSettings settings = ReadGguf(
            DecoderFamily.Gemma3,
            GgufFile.Item("general.sampling.top_k", GgufFile.I32, BitConverter.GetBytes(20)),
            GgufFile.Item("general.sampling.top_p", GgufFile.Fp32, BitConverter.GetBytes(0.5f))
        );

        Assert.Equal(
            new SamplingSettings
            {
                Temperature = 1,
                TopK = 20,
                TopP = 0.5f,
            },
            Usual(settings)
        );
        Assert.Equal(
            new SamplingSettings
            {
                Temperature = 1,
                TopK = 3,
                TopP = 0.5f,
            },
            settings.SamplingFor(new SamplingChoice { TopK = 3 })
        );
        Assert.Equal(0, settings.SamplingFor(new SamplingChoice { Temperature = 0 }).Temperature);
        Assert.Equal(
            new SamplingSettings { Temperature = 0.3f },
            ReadGguf(DecoderFamily.Gemma3).SamplingFor(new SamplingChoice { Temperature = 0.3f })
        );
    }

    [Fact]
    public void Qwen35_has_a_penalty_and_two_ends_whatever_its_files_say()
    {
        SamplingSettings ofPublisher = new()
        {
            Temperature = 1,
            TopK = 20,
            TopP = 0.95f,
            PresencePenalty = 1.5f,
        };

        foreach (
            GenerationSettings settings in new[]
            {
                ReadFolder(null, """{"eos_token_id":248044}""", null, DecoderFamily.Qwen35),
                ReadGguf(DecoderFamily.Qwen35, GgufFile.Item("tokenizer.ggml.eos_token_id", 248046)),
            }
        )
        {
            Assert.Equal(["<|im_end|>", "<|endoftext|>"], settings.EndTexts);
            Assert.Equal(ofPublisher, Usual(settings));
            Assert.Equal(new SamplingSettings(), settings.SamplingFor(new SamplingChoice { Temperature = 0 }));
            Assert.Equal(
                ofPublisher with
                {
                    PresencePenalty = 0,
                },
                settings.SamplingFor(new SamplingChoice { PresencePenalty = 0 })
            );
            Assert.Equal(
                new SamplingSettings { Temperature = 0.7f, PresencePenalty = 2 },
                settings.SamplingFor(new SamplingChoice { Temperature = 0.7f, PresencePenalty = 2 })
            );
        }
    }

    [Theory]
    [InlineData("""{"do_sample":true,"temperature":-1}""", "The temperature is -1 and has to be a number from 0 up.")]
    [InlineData("""{"top_p":1.5}""", "The top-p is 1.5")]
    [InlineData("""{"min_p":1e999}""", "The min-p is")]
    [InlineData("""{"repetition_penalty":0}""", "The repetition penalty is 0")]
    [InlineData("""{"top_k":"many"}""", "has a top_k that is not a number")]
    [InlineData("""{"top_k":""", "generation_config.json of the model is damaged")]
    [InlineData("""[1]""", "is no JSON object")]
    public void Settings_that_cannot_be_are_refused(string generation, string message) =>
        Assert.Contains(message, Assert.Throws<MalformedFileException>(() => ReadFolder(generation, null, null)).Message);

    [Fact]
    public void A_gguf_file_says_the_same_in_its_notes()
    {
        GenerationSettings settings = ReadGguf(
            "llama",
            GgufFile.Item("general.sampling.temp", GgufFile.Fp32, BitConverter.GetBytes(0.7f)),
            GgufFile.Item("general.sampling.top_k", GgufFile.I32, BitConverter.GetBytes(20)),
            GgufFile.Item("general.sampling.top_p", GgufFile.Fp32, BitConverter.GetBytes(0.8f)),
            GgufFile.Item("general.sampling.min_p", GgufFile.Fp32, BitConverter.GetBytes(0.1f)),
            GgufFile.Item("general.sampling.penalty_repeat", GgufFile.Fp32, BitConverter.GetBytes(1.05f)),
            GgufFile.Item("tokenizer.ggml.eos_token_id", 7),
            GgufFile.Item("tokenizer.ggml.eot_token_id", 8),
            GgufFile.Item("tokenizer.ggml.eom_token_id", 7)
        );

        Assert.Equal(
            new SamplingSettings
            {
                Temperature = 0.7f,
                TopK = 20,
                TopP = 0.8f,
                MinP = 0.1f,
                RepetitionPenalty = 1.05f,
            },
            Usual(settings)
        );
        Assert.Equal([7, 8], settings.EndTokens);
        Assert.Equal(new SamplingSettings(), Usual(ReadGguf("llama")));
        Assert.Throws<MalformedFileException>(() =>
            ReadGguf("llama", GgufFile.Item("general.sampling.temp", GgufFile.Fp32, BitConverter.GetBytes(float.NaN)))
        );
    }

    private static SamplingSettings Usual(GenerationSettings settings) => settings.SamplingFor(new SamplingChoice());

    private GenerationSettings ReadFolder(string? generation, string? model, string? tokenizer, string architecture = "llama")
    {
        File.WriteAllBytes(
            Path.Combine(_folder, "model.safetensors"),
            SafetensorsFile.Write(("a", "F32", [1], BitConverter.GetBytes(1f)))
        );
        foreach (
            (string name, string? json) in new[]
            {
                ("generation_config.json", generation),
                ("config.json", model),
                ("tokenizer_config.json", tokenizer),
            }
        )
        {
            if (json is not null)
                File.WriteAllText(Path.Combine(_folder, name), json);
        }

        return Read(_folder, architecture);
    }

    private GenerationSettings ReadGguf(string architecture, params byte[][] items)
    {
        string path = Path.Combine(_folder, "model.gguf");
        File.WriteAllBytes(path, GgufFile.Write(items, ("a", GgufFile.F32, [1], BitConverter.GetBytes(1f))));
        return Read(path, architecture);
    }

    private static GenerationSettings Read(string path, string architecture)
    {
        using ModelFolder folder = ModelFolder.Open(path, InferenceLimits.Default, TestContext.Current.CancellationToken);
        return GenerationSettings.Read(folder, architecture);
    }
}
