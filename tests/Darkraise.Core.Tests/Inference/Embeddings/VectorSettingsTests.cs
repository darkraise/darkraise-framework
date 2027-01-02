using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Translation;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Encoders;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Embeddings;

/// <summary>What the files of a model say about its vectors, and which of them are refused.</summary>
public sealed class VectorSettingsTests : IDisposable
{
    private const string Modules = "modules.json";
    private const string Pooling = "1_Pooling/config.json";
    private const string Text = "sentence_bert_config.json";
    private const string Prompts = "config_sentence_transformers.json";

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-embedder-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(Pooling, "pooling_mode", "\"max\"", "the pooling 'max'")]
    [InlineData(Pooling, "pooling_mode", "\"weightedmean\"", "the pooling 'weightedmean'")]
    [InlineData(Pooling, "pooling_mode", "[\"cls\",\"mean\"]", "several poolings together, 'cls, mean'")]
    [InlineData(Pooling, "pooling_mode_max_tokens", "true", "several poolings together")]
    [InlineData(Pooling, "pooling_mode_mean_sqrt_len_tokens", "true", "several poolings together")]
    [InlineData(Pooling, "include_prompt", "false", "a pooling that leaves out the prompt")]
    [InlineData(Text, "do_lower_case", "true", "a setting to make texts lower case")]
    [InlineData(Text, "query_length", "32", "the setting query_length")]
    [InlineData(Text, "document_length", "180", "the setting document_length")]
    [InlineData(Text, "query_expansion", "{\"strategy\":\"fixed\"}", "the setting query_expansion")]
    [InlineData(Text, "config_kwargs", "{\"is_causal\":false}", "settings of its network in config_kwargs")]
    [InlineData(Text, "model_args", "{\"num_hidden_layers\":1}", "settings of its network in model_args")]
    [InlineData(Text, "tokenizer_args", "{\"do_lower_case\":true}", "settings of its tokenizer in tokenizer_args")]
    [InlineData(
        Text,
        "processing_kwargs",
        "{\"text\":{\"add_special_tokens\":false}}",
        "settings of its tokenizer in processing_kwargs"
    )]
    [InlineData(Text, "transformer_task", "\"fill-mask\"", "the transformer_task 'fill-mask'")]
    [InlineData(Text, "module_output_name", "\"sentence_embedding\"", "the module_output_name 'sentence_embedding'")]
    [InlineData(
        Text,
        "modality_config",
        "{\"text\":{\"method\":\"forward\",\"method_output_name\":\"pooler_output\"}}",
        "the method_output_name 'pooler_output'"
    )]
    [InlineData(
        Text,
        "modality_config",
        "{\"text\":{\"method\":\"get_text_features\",\"method_output_name\":\"last_hidden_state\"}}",
        "the method 'get_text_features'"
    )]
    [InlineData(Text, "modality_config", "{\"message\":{\"method\":\"forward\"}}", "texts that are put into a chat")]
    [InlineData("config.json", "is_decoder", "true", "a mask that hides what follows")]
    public void A_setting_that_would_change_vectors_is_refused(string file, string name, string value, string message)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        EmbedderCorpus.Set(_folder, file, name, value);

        Assert.Contains(message, Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Theory]
    [InlineData(Pooling, "pooling_mode", "7")]
    [InlineData(Pooling, "pooling_mode", "null")]
    [InlineData(Pooling, "pooling_mode", "[null]")]
    [InlineData(Pooling, "pooling_mode", "[]")]
    [InlineData(Pooling, "include_prompt", "\"no\"")]
    [InlineData(Text, "max_seq_length", "0")]
    [InlineData(Text, "max_seq_length", "\"many\"")]
    [InlineData(Text, "model_kwargs", "7")]
    [InlineData(Text, "modality_config", "{\"text\":7}")]
    [InlineData(Prompts, "prompts", "[]")]
    [InlineData(Prompts, "prompts", "{\"query\":1}")]
    public void A_setting_of_another_kind_is_malformed(string file, string name, string value)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        EmbedderCorpus.Set(_folder, file, name, value);

        Assert.Throws<MalformedFileException>(Load);
    }

    [Theory]
    [InlineData(Pooling, "pooling_mode", "[\"mean\"]")]
    [InlineData(Pooling, "pooling_mode_mean_tokens", null)]
    [InlineData(Pooling, "include_prompt", "true")]
    [InlineData(Text, "query_length", "null")]
    [InlineData(Text, "max_seq_length", "null")]
    [InlineData(Text, "model_args", "{\"torch_dtype\":\"float16\",\"attn_implementation\":\"sdpa\"}")]
    [InlineData(Text, "processor_kwargs", "{\"padding_side\":\"left\"}")]
    [InlineData(Text, "transformer_task", "\"feature-extraction\"")]
    [InlineData(Text, "module_output_name", "\"token_embeddings\"")]
    [InlineData(Text, "modality_config", "{\"text\":{\"method\":\"forward\",\"method_output_name\":\"last_hidden_state\"}}")]
    [InlineData(Prompts, "prompts", "null")]
    [InlineData(Prompts, "prompts", "{\"query\":null}")]
    public void A_setting_that_changes_nothing_is_read(string file, string name, string? value)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        EmbedderCorpus.Set(_folder, file, name, value);

        Load().Dispose();
    }

    [Theory]
    [InlineData("Transformer Pooling LayerNorm", "the module 'sentence_transformers.models.LayerNorm'")]
    [InlineData("Transformer", "the modules 'Transformer'")]
    [InlineData("Pooling Transformer", "the modules 'Pooling Transformer'")]
    [InlineData("Transformer Normalize Pooling", "the modules 'Transformer Normalize Pooling'")]
    [InlineData("Transformer Pooling Normalize Dense", "the modules 'Transformer Pooling Normalize Dense'")]
    [InlineData("Transformer Pooling Pooling", "the modules 'Transformer Pooling Pooling'")]
    [InlineData("Transformer Pooling Normalize Normalize", "the modules 'Transformer Pooling Normalize Normalize'")]
    public void Modules_of_another_kind_or_order_are_refused(string modules, string message)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        WriteModules(modules.Split(' '));

        Assert.Contains(message, Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Fact]
    public void A_module_with_code_of_the_model_is_refused()
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        string file = Path.Combine(_folder, Modules);
        File.WriteAllText(file, File.ReadAllText(file).Replace("sentence_transformers.models.Pooling", "custom.Pooling"));

        Assert.Contains("the module 'custom.Pooling'", Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Theory]
    [InlineData("sentence_transformers.sentence_transformer.modules.pooling.Pooling")]
    [InlineData("sentence_transformers.sentence_transformer.modules.Pooling")]
    public void The_modules_of_newer_files_have_longer_names(string type)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        string file = Path.Combine(_folder, Modules);
        File.WriteAllText(file, File.ReadAllText(file).Replace("sentence_transformers.models.Pooling", type));

        Load().Dispose();
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("c:")]
    [InlineData("a\0b")]
    public void A_module_never_leaves_the_folder(string path)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        WriteModules(["Transformer", "Pooling"], path);

        Assert.Contains("no plain name", Assert.Throws<MalformedFileException>(Load).Message);
    }

    [Fact]
    public void The_network_lies_in_the_folder_itself()
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        string file = Path.Combine(_folder, Modules);
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"path\": \"\"", "\"path\": \"0_Transformer\""));

        Assert.Contains("'0_Transformer' of its own", Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Theory]
    [InlineData(
        "activation_function",
        "\"torch.nn.modules.activation.Tanh\"",
        "the activation 'torch.nn.modules.activation.Tanh'"
    )]
    [InlineData("activation_function", null, "the activation 'Tanh'")]
    [InlineData("use_residual", "true", "adds what it got")]
    [InlineData("module_input_name", "\"token_embeddings\"", "does not take the vector")]
    public void A_dense_layer_is_refused_by_what_it_does(string name, string? value, string message)
    {
        WriteDense();
        EmbedderCorpus.Set(_folder, "2_Dense/config.json", name, value);

        Assert.Contains(message, Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Theory]
    [InlineData("in_features", null, typeof(MalformedFileException), "has no in_features")]
    [InlineData("out_features", "-1", typeof(MalformedFileException), "no whole number above zero")]
    [InlineData("out_features", "2000000000", typeof(InferenceLimitExceededException), "are allowed")]
    public void The_sizes_of_a_dense_layer_are_checked(string name, string? value, Type type, string message)
    {
        WriteDense();
        EmbedderCorpus.Set(_folder, "2_Dense/config.json", name, value);

        Exception e = Assert.ThrowsAny<FileFormatException>(Load);

        Assert.Equal(type, e.GetType());
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void The_weights_of_a_dense_layer_have_to_be_there_and_fit()
    {
        EmbedderCorpus.Copy("gemma3-mean", _folder);
        EmbedderCorpus.Set(_folder, "3_Dense/config.json", "in_features", "32");
        Assert.Contains("'3_Dense' for 32 columns behind one that gives 48", Assert.Throws<MalformedFileException>(Load).Message);

        EmbedderCorpus.Set(_folder, "3_Dense/config.json", "in_features", "48");
        EmbedderCorpus.Set(_folder, "3_Dense/config.json", "out_features", "25");
        Assert.Contains("linear.weight", Assert.ThrowsAny<FileFormatException>(Load).Message);

        EmbedderCorpus.Set(_folder, "3_Dense/config.json", "out_features", "24");
        EmbedderCorpus.Set(_folder, "3_Dense/config.json", "bias", "true");
        Assert.Contains("linear.bias", Assert.ThrowsAny<FileFormatException>(Load).Message);

        EmbedderCorpus.Set(_folder, "3_Dense/config.json", "bias", "false");
        Load().Dispose();
        File.Delete(Path.Combine(_folder, "3_Dense", "model.safetensors"));
        Assert.Contains("'3_Dense' of the model holds no weights", Assert.Throws<FileNotFoundException>(Load).Message);
    }

    [Fact]
    public void Too_many_of_something_are_refused()
    {
        WriteDense();
        WriteModules(["Transformer", "Pooling", .. Enumerable.Repeat("Dense", 5)]);
        Assert.Contains("5 dense layers, and 4", Assert.Throws<InferenceLimitExceededException>(Load).Message);
        WriteModules(["Transformer", "Pooling", .. Enumerable.Repeat("Dense", 15)]);
        Assert.Contains("17 modules, and 16", Assert.Throws<InferenceLimitExceededException>(Load).Message);

        WriteModules(["Transformer", "Pooling"]);
        EmbedderCorpus.Set(_folder, Prompts, "prompts", new JsonObject { ["query"] = new string('a', 4096) }.ToJsonString());
        Load().Dispose();
        EmbedderCorpus.Set(_folder, Prompts, "prompts", new JsonObject { ["query"] = new string('a', 4097) }.ToJsonString());
        Assert.Contains("4097 characters", Assert.Throws<InferenceLimitExceededException>(Load).Message);
        JsonObject many = new(Enumerable.Range(0, 65).Select(i => KeyValuePair.Create($"p{i}", (JsonNode?)"a")));
        EmbedderCorpus.Set(_folder, Prompts, "prompts", many.ToJsonString());
        Assert.Contains("the 64 prompts", Assert.Throws<InferenceLimitExceededException>(Load).Message);
    }

    [Theory]
    [InlineData("{}", "no JSON array")]
    [InlineData("[7]", "a module without a type")]
    [InlineData("[{\"path\":\"\"}]", "a module without a type")]
    public void A_damaged_list_of_modules_is_malformed(string json, string message)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        File.WriteAllText(Path.Combine(_folder, Modules), json);

        Assert.Contains(message, Assert.Throws<MalformedFileException>(Load).Message);
    }

    [Fact]
    public void A_missing_file_is_named()
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        Directory.Delete(Path.Combine(_folder, "1_Pooling"), recursive: true);
        Assert.Contains(Pooling, Assert.Throws<FileNotFoundException>(Load).Message);

        File.Delete(Path.Combine(_folder, Modules));
        Assert.Contains(Modules, Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Theory]
    [InlineData("bert-mean")]
    [InlineData("xlm-roberta-first")]
    public void A_network_without_its_positions_is_refused(string id)
    {
        EmbedderCorpus.Copy(id, _folder);
        string file = Path.Combine(_folder, "model.safetensors");
        byte[] content = File.ReadAllBytes(file);
        int length = BitConverter.ToInt32(content);
        string header = System
            .Text.Encoding.UTF8.GetString(content, 8, length)
            .Replace("embeddings.position_embeddings.weight", "embeddings.another.weight");
        File.WriteAllBytes(file, SafetensorsFile.Raw(header, content[(8 + length)..]));

        Assert.Contains("position_embeddings.weight", Assert.ThrowsAny<FileFormatException>(Load).Message);
    }

    [Fact]
    public void A_tokenizer_that_frames_no_text_is_refused()
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        EmbedderCorpus.Set(_folder, "tokenizer.json", "post_processor", "null");

        Assert.Contains("no token around a text", Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Fact]
    public void A_model_of_another_kind_names_the_class_that_loads_it()
    {
        string[] embedders =
        [
            .. new[] { "xlm-roberta-first", "qwen3-last", "gemma3-mean", "gemma3-last" }.Select(EmbedderCorpus.Folder),
            EmbedderCorpus.Gguf("qwen3-last"),
            EmbedderCorpus.Gguf("gemma3-mean"),
        ];
        foreach (
            Func<string, IDisposable> load in new Func<string, IDisposable>[]
            {
                path => MarianTranslator.Load(path),
                path => TextClassifier.Load(path),
                path => TokenTagger.Load(path),
                path => GrammarTagger.Load(path),
                path => LanguageModel.Load(path),
            }
        )
        {
            foreach (string embedder in embedders)
                Assert.EndsWith(
                    "It is loaded with EmbeddingModel.",
                    Assert.Throws<UnsupportedFormatException>(() => load(embedder)).Message
                );
        }

        MarianCorpus.CopyWhole("base", "int8", _folder);
        foreach (
            (string path, string loader) in new[]
            {
                (_folder, nameof(MarianTranslator)),
                (EncoderCorpus.Folder("bert-texts"), nameof(TextClassifier)),
                (EncoderCorpus.Folder("gector"), nameof(GrammarTagger)),
                (DecoderCorpus.PathOf("qwen3", isGguf: false), nameof(LanguageModel)),
                (DecoderCorpus.PathOf("qwen3", isGguf: true), nameof(LanguageModel)),
            }
        )
            Assert.EndsWith(
                $"It is loaded with {loader}.",
                Assert.Throws<UnsupportedFormatException>(() => EmbeddingModel.Load(path)).Message
            );
    }

    [Theory]
    [InlineData("Transformer")]
    [InlineData("Transformer LogitScore")]
    public void A_list_of_modules_without_a_pooling_takes_no_model_from_its_class(string modules)
    {
        foreach (
            (string source, string loader, Func<string, IDisposable> load) in new (string, string, Func<string, IDisposable>)[]
            {
                (EncoderCorpus.Folder("bert-texts"), nameof(TextClassifier), path => TextClassifier.Load(path)),
                (EncoderCorpus.Folder("xlm-roberta-words"), nameof(TokenTagger), path => TokenTagger.Load(path)),
                (DecoderCorpus.PathOf("qwen3", isGguf: false), nameof(LanguageModel), OpenLanguageModel),
            }
        )
        {
            foreach (string file in Directory.EnumerateFiles(source))
                File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)), overwrite: true);
            WriteModules(modules.Split(' '));

            load(_folder).Dispose();
            Assert.EndsWith($"It is loaded with {loader}.", Assert.Throws<UnsupportedFormatException>(Load).Message);
        }

        // The folder has no tokenizer.
        static IDisposable OpenLanguageModel(string path)
        {
            StoredModel model = DecoderCorpus.Open(path);
            model.RequireLanguage();
            return model;
        }
    }

    [Theory]
    [InlineData(4u, "ranks pairs of texts")]
    [InlineData(9u, "'qwen3.pooling_type' 9")]
    public void The_pooling_of_a_gguf_model_is_read(uint type, string message)
    {
        string file = Path.Combine(_folder, "model.gguf");
        byte[] content = File.ReadAllBytes(DecoderCorpus.PathOf("qwen3", isGguf: true));
        ulong items = BitConverter.ToUInt64(content, 16);
        byte[] item = GgufFile.Item("qwen3.pooling_type", type);
        // A whole multiple of the alignment leaves the weights where the file says they are.
        int rest = (item.Length + GgufFile.Item("filler", "").Length) % 32;
        byte[] filler = GgufFile.Item("filler", new string('a', (32 - rest) % 32));
        File.WriteAllBytes(file, [.. content[..16], .. BitConverter.GetBytes(items + 2), .. item, .. filler, .. content[24..]]);

        Assert.Contains(message, Assert.Throws<UnsupportedFormatException>(() => EmbeddingModel.Load(file)).Message);
    }

    [Fact]
    public void A_gguf_model_without_its_dense_layers_or_its_pooling_is_refused()
    {
        string file = Path.Combine(_folder, "model.gguf");
        byte[] content = File.ReadAllBytes(EmbedderCorpus.Gguf("gemma3-mean"));

        Replace("dense_3.weight", "other_3.weight");
        Assert.Contains("has no 'dense_3.weight'", Assert.Throws<UnsupportedFormatException>(LoadFile).Message);
        Replace("dense_2.weight", "other_2.weight");
        Assert.Contains(
            "no 'dense_2.weight' and no 'dense_3.weight'",
            Assert.Throws<UnsupportedFormatException>(LoadFile).Message
        );

        content = File.ReadAllBytes(EmbedderCorpus.Gguf("gemma3-mean"));
        Replace("gemma-embedding.pooling_type", "gemma-embedding.another_type");
        Assert.Contains("does not say how it pools", Assert.Throws<UnsupportedFormatException>(LoadFile).Message);

        IDisposable LoadFile() => EmbeddingModel.Load(file);

        void Replace(string name, string other)
        {
            System
                .Text.Encoding.ASCII.GetBytes(other)
                .CopyTo(content, content.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(name)));
            File.WriteAllBytes(file, content);
        }
    }

    [Theory]
    [InlineData("qwen3-last", "is_causal", "false", "attention to what follows a token")]
    [InlineData("qwen3-last", "use_bidirectional_attention", "true", "attention to what follows a token")]
    [InlineData("gemma3-last", "is_causal", "false", "attention to what follows a token")]
    public void A_decoder_that_sees_what_follows_is_refused_where_it_is_not_known(
        string id,
        string name,
        string value,
        string message
    )
    {
        EmbedderCorpus.Copy(id, _folder);
        EmbedderCorpus.Set(_folder, "config.json", name, value);

        Assert.Contains(message, Assert.Throws<UnsupportedFormatException>(Load).Message);
    }

    [Fact]
    public void A_network_without_an_output_needs_the_files_that_say_how_it_pools()
    {
        EmbedderCorpus.Copy("qwen3-last", _folder);
        File.Delete(Path.Combine(_folder, Modules));

        Assert.Contains(Modules, Assert.Throws<UnsupportedFormatException>(Load).Message);
        Assert.Contains(Modules, Assert.Throws<UnsupportedFormatException>(() => LanguageModel.Load(_folder)).Message);
    }

    private EmbeddingModel Load() => EmbedderCorpus.Load(_folder);

    private void WriteDense()
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        WriteModules(["Transformer", "Pooling", "Dense", "Normalize"]);
        Directory.CreateDirectory(Path.Combine(_folder, "2_Dense"));
        File.WriteAllText(
            Path.Combine(_folder, "2_Dense", "config.json"),
            """{"in_features":32,"out_features":48,"bias":true,"activation_function":"torch.nn.modules.linear.Identity"}"""
        );
    }

    private void WriteModules(IReadOnlyList<string> kinds, string pooling = "1_Pooling") =>
        File.WriteAllText(
            Path.Combine(_folder, Modules),
            new JsonArray([
                .. kinds.Select(kind => new JsonObject
                {
                    ["type"] = "sentence_transformers.models." + kind,
                    ["path"] = kind switch
                    {
                        "Transformer" => "",
                        "Pooling" => pooling,
                        _ => "2_" + kind,
                    },
                }),
            ]).ToJsonString()
        );
}
