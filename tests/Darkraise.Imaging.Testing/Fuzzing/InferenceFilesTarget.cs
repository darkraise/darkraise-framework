using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.Inference.NGrams;
using Darkraise.Inference.Templates;
using Darkraise.Inference.Tokenization;
using Darkraise.IO;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Files;
using Darkraise.Tests.Inference.NGrams;
using Darkraise.Tests.Inference.Tokenization;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>inference-files</c> target: a selector byte, then a file with the weights of a model, or a whole folder of one: its
/// small files, a zero byte after each, and the weights.
/// </summary>
/// <remarks>
/// A reader refuses a file with a <c>FileFormatException</c>, and a folder that lacks a file with a
/// <c>FileNotFoundException</c>; every other exception is a finding.
/// </remarks>
public static class InferenceFilesTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the readers.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const long HeapCeiling = 1L << 30;

    // The forms of which a selector byte was first the remainder.
    private const int FirstForms = 12;

    private const string Sentence = "старый ship lands here soon again";

    /// <summary>The small files of a folder, in the order in which an input has them. An empty one is not there.</summary>
    private static readonly string[] SmallFiles =
    [
        "config.json",
        "generation_config.json",
        "tokenizer_config.json",
        "gector-meta.json",
        "language-rules.json",
        "verb-form-vocab.txt",
    ];

    /// <summary>The same for a folder whose model makes vectors.</summary>
    private static readonly string[] EmbedderFiles =
    [
        "config.json",
        "modules.json",
        "1_Pooling/config.json",
        "2_Dense/config.json",
        "config_sentence_transformers.json",
        "sentence_bert_config.json",
    ];

    // Instrumented code must not run before the fuzzer is there, so nothing of the engine is made with the class.
    private static readonly Lazy<TextTokenizer> Words = new(() => TokenizerFiles.Open(TokenizerFiles.WordPieces()));

    /// <summary>
    /// What an input is. A new form goes to the end, and its number is its only selector: every other byte means what it did
    /// before, so that stored inputs keep their reader.
    /// </summary>
    internal enum Form
    {
        CTranslate2,
        PyTorch,
        Gguf,
        Safetensors,
        SafetensorsWithIndex,
        Onnx,
        KenLm,
        CTranslate2Folder,
        PyTorchFolder,
        GgufFolder,
        SafetensorsFolder,
        OnnxFolder,
        EmbedderFolder,
    }

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "inference-files",
            ["Darkraise.Inference", "Darkraise.IO.MappedFile"],
            [
                "src/Darkraise/Inference/Files",
                "src/Darkraise/Inference/Architectures",
                "src/Darkraise/Inference/NGrams",
                "src/Darkraise/Inference/Quantization",
                "src/Darkraise/Inference/Templates",
                "src/Darkraise/Inference/Tokenization",
                "src/Darkraise/Inference/ConversationWriter.cs",
                "src/Darkraise/Inference/GrammarRules.cs",
                "src/Darkraise/Inference/InferenceLimits.cs",
                "src/Darkraise/IO/MappedFile.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/InferenceFilesTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/InferenceInput.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(InferenceInput.MaxRequest, 0, InferenceInput.BufferBudget, HeapCeiling),
            "inference-files.dict",
            false,
            Run,
            exception => exception is FileFormatException and not CodecFaultException
        );

    /// <summary>The form that the first byte of an input picks.</summary>
    internal static Form FormOf(byte selector) =>
        (Form)(selector < Enum.GetValues<Form>().Length ? selector : selector % FirstForms);

    /// <summary>The seeds, by their names: a file of each form, and a folder with each.</summary>
    internal static Dictionary<string, byte[]> Seeds()
    {
        byte[] numbers = Ct2File.Floats(1, 2, 3, 4);
        byte[] llama = Json(
            """{"model_type":"llama","architectures":["LlamaForCausalLM"],"vocab_size":6,"hidden_size":4,"intermediate_size":6,"num_hidden_layers":1,"num_attention_heads":2,"num_key_value_heads":1,"hidden_act":"silu","rms_norm_eps":1e-5,"rope_theta":10000,"max_position_embeddings":32,"tie_word_embeddings":false,"eos_token_id":2}"""
        );
        byte[] bert = Json(
            """{"model_type":"bert","architectures":["BertForSequenceClassification"],"vocab_size":6,"hidden_size":4,"intermediate_size":6,"num_hidden_layers":1,"num_attention_heads":2,"hidden_act":"gelu","layer_norm_eps":1e-12,"max_position_embeddings":8,"type_vocab_size":2,"id2label":{"0":"good","1":"bad"}}"""
        );
        byte[] modules = Json(
            """[{"path":"","type":"sentence_transformers.models.Transformer"},{"path":"1_Pooling","type":"sentence_transformers.models.Pooling"},{"path":"2_Normalize","type":"sentence_transformers.models.Normalize"}]"""
        );
        byte[] qwen3 = Json(
            """{"model_type":"qwen3","architectures":["Qwen3Model"],"vocab_size":6,"hidden_size":4,"intermediate_size":6,"num_hidden_layers":1,"num_attention_heads":2,"num_key_value_heads":1,"head_dim":2,"hidden_act":"silu","rms_norm_eps":1e-6,"max_position_embeddings":32,"tie_word_embeddings":true}"""
        );
        byte[] gemma = Json(
            """{"model_type":"gemma3","architectures":["Gemma3ForConditionalGeneration"],"text_config":{"model_type":"gemma3_text","vocab_size":6,"hidden_size":4,"intermediate_size":6,"num_hidden_layers":2,"num_attention_heads":2,"num_key_value_heads":1,"head_dim":2,"hidden_activation":"gelu_pytorch_tanh","rms_norm_eps":1e-6,"query_pre_attn_scalar":2,"sliding_window":4,"max_position_embeddings":32,"layer_types":["sliding_attention","full_attention"],"rope_parameters":{"sliding_attention":{"rope_type":"default","rope_theta":10000},"full_attention":{"rope_type":"linear","factor":8,"rope_theta":1000000}}}}"""
        );
        byte[] qwen35 = Json(
            """{"model_type":"qwen3_5","architectures":["Qwen3_5ForConditionalGeneration"],"text_config":{"model_type":"qwen3_5_text","vocab_size":6,"hidden_size":4,"intermediate_size":6,"num_hidden_layers":2,"num_attention_heads":1,"num_key_value_heads":1,"head_dim":8,"layer_types":["linear_attention","full_attention"],"linear_num_key_heads":1,"linear_num_value_heads":2,"linear_key_head_dim":4,"linear_value_head_dim":4,"linear_conv_kernel_dim":4,"rope_parameters":{"rope_type":"default","rope_theta":10000,"partial_rotary_factor":0.25},"hidden_act":"silu","rms_norm_eps":1e-6,"max_position_embeddings":32,"tie_word_embeddings":true}}"""
        );
        byte[] gector = Json(
            """{"keep_label":"$KEEP","incorrect_label":"$INCORRECT","id2label":{"0":"$KEEP","1":"$DELETE","2":"$APPEND_a"},"d_id2label":{"0":"$CORRECT","1":"$INCORRECT"}}"""
        );
        return new()
        {
            ["ct2"] = Seed(
                Form.CTranslate2,
                Ct2File.Write(
                    [
                        Ct2File.Variable("a/weight", Ct2File.F32, [2, 2], numbers),
                        Ct2File.Variable("b/weight", Ct2File.I8, [2, 2], Ct2File.Bytes(1, -2, 3, -4)),
                        Ct2File.Variable("b/weight_scale", Ct2File.F32, [2], Ct2File.Floats(1, 2)),
                        Ct2File.Variable("heads", Ct2File.I16, [], [2, 0]),
                    ],
                    ("c/weight", "a/weight")
                )
            ),
            ["pytorch-zip"] = Seed(Form.PyTorch, TorchFile.Zip(State(null), ("0", numbers))),
            ["pytorch-legacy"] = Seed(Form.PyTorch, TorchFile.Legacy(State(TorchFile.None), ("0", 4, numbers))),
            ["gguf"] = Seed(
                Form.Gguf,
                GgufFile.Write([.. TokenizerFiles.SpaceNotes().Values], ("a.weight", GgufFile.F32, [2, 2], numbers))
            ),
            ["gguf-gemma"] = Seed(
                Form.Gguf,
                GgufFile.Write(TokenizerFiles.GemmaNotes(), ("a.weight", GgufFile.F32, [2, 2], numbers))
            ),
            ["safetensors"] = Seed(Form.Safetensors, SafetensorsFile.Write(("a.weight", "F32", [2, 2], numbers))),
            ["safetensors-index"] = Seed(
                Form.SafetensorsWithIndex,
                InferenceInput.Join(
                    SafetensorsFile.Index(("a.weight", "a.safetensors")),
                    SafetensorsFile.Write(("a.weight", "F32", [2, 2], numbers))
                )
            ),
            ["onnx"] = Seed(Form.Onnx, OnnxFile.Model(OnnxFile.Weight("a.weight", OnnxFile.F32, [2, 2], numbers))),
            ["kenlm"] = Seed(Form.KenLm, KenLm()),
            ["folder-ct2"] = Folder(Form.CTranslate2Folder, new TinyCt2Model().Write(), Json("""{"layer_norm_epsilon":1e-5}""")),
            ["folder-pytorch"] = Folder(Form.PyTorchFolder, Torch(Network(bert)), bert),
            ["folder-gguf"] = Folder(Form.GgufFolder, Gguf()),
            ["folder-gguf-qwen35"] = Folder(Form.GgufFolder, Qwen35Gguf()),
            ["folder-gguf-embedder"] = Folder(Form.GgufFolder, EmbedderGguf()),
            ["folder-safetensors"] = Folder(
                Form.SafetensorsFolder,
                Safetensors(Network(llama)),
                llama,
                Json("""{"do_sample":true,"temperature":0.7,"top_p":0.9,"top_k":20,"eos_token_id":[2,1]}"""),
                Json(
                    """{"eos_token":{"content":"</s>"},"bos_token":"<s>","chat_template":"{% for m in messages %}{{ m.content }}{% endfor %}"}"""
                )
            ),
            ["folder-gemma"] = Folder(
                Form.SafetensorsFolder,
                Safetensors(Network(gemma)),
                gemma,
                Json("""{"do_sample":true,"top_k":64,"top_p":0.95,"eos_token_id":[1,5]}""")
            ),
            ["folder-qwen35"] = Folder(Form.SafetensorsFolder, Safetensors(Network(qwen35)), qwen35),
            ["folder-onnx"] = Folder(
                Form.OnnxFolder,
                Gector(Network(bert)),
                gector,
                [],
                [],
                Json("""{"defaults":{"keep_confidence":0.1,"min_error_prob":0.5}}"""),
                Json("""{"virtualTerminator":true,"elision":{"nonElidingArticles":["la"]}}"""),
                "goes_go:vbz_vb\ngo_goes:vb_vbz\n"u8.ToArray()
            ),
            ["folder-embedder"] = Folder(
                Form.EmbedderFolder,
                Safetensors(Network(bert, modules)),
                bert,
                modules,
                Json("""{"word_embedding_dimension":4,"pooling_mode_cls_token":false,"pooling_mode_mean_tokens":true}"""),
                Json(
                    """{"in_features":4,"out_features":2,"bias":true,"activation_function":"torch.nn.modules.linear.Identity"}"""
                ),
                Json("""{"prompts":{"query":"query: ","passage":"passage: "},"similarity_fn_name":"cosine"}"""),
                Json("""{"max_seq_length":8,"do_lower_case":false}""")
            ),
            ["folder-embedder-dense"] = Folder(
                Form.EmbedderFolder,
                // The dense layer reads the same file as the network.
                Safetensors([.. Network(qwen3, modules), new("linear.weight", [2, 4]), new("linear.bias", [2])]),
                qwen3,
                Json(
                    """[{"path":"","type":"sentence_transformers.models.Transformer"},{"path":"1_Pooling","type":"sentence_transformers.models.Pooling"},{"path":"2_Dense","type":"sentence_transformers.models.Dense"},{"path":"3_Normalize","type":"sentence_transformers.models.Normalize"}]"""
                ),
                Json("""{"word_embedding_dimension":4,"pooling_mode":"lasttoken","include_prompt":true}"""),
                Json(
                    """{"in_features":4,"out_features":2,"bias":true,"activation_function":"torch.nn.modules.linear.Identity"}"""
                )
            ),
        };
    }

    private static byte[] Seed(Form form, byte[] file) => [(byte)form, .. file];

    private static byte[] Folder(Form form, byte[] weights, params byte[][] small)
    {
        IEnumerable<byte[]> missing = Enumerable.Repeat(Array.Empty<byte>(), FilesOf(form).Length - small.Length);
        return Seed(form, InferenceInput.Join([.. small, .. missing, weights]));
    }

    private static string[] FilesOf(Form form) => form == Form.EmbedderFolder ? EmbedderFiles : SmallFiles;

    private static byte[] Json(string json) => Encoding.UTF8.GetBytes(json);

    private static byte[] State(byte[]? view) =>
        TorchFile.State(("a.weight", TorchFile.Tensor(TorchFile.Storage("0", 4, view: view), 0, [2, 2], [2, 1])));

    private static byte[] KenLm()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] text = Encoding.UTF8.GetBytes(ArpaFile.Write(ArpaFile.Reference));
            using (NgramModel model = NgramModel.Load(text, InferenceLimits.Default, default))
                model.Save(path);
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Torch(List<Weight> weights) =>
        TorchFile.Zip(
            TorchFile.State([.. weights.Select((weight, number) => (weight.Name, Tensor(weight, number)))]),
            [.. weights.Select((weight, number) => ($"{number}", weight.Data))]
        );

    private static byte[] Tensor(Weight weight, int number) =>
        TorchFile.Tensor(
            TorchFile.Storage($"{number}", weight.Count),
            0,
            weight.Shape,
            weight.Shape is [_, var columns] ? [columns, 1] : [1]
        );

    private static byte[] Safetensors(List<Weight> weights) =>
        SafetensorsFile.Write([.. weights.Select(weight => (weight.Name, "F32", weight.Shape, weight.Data))]);

    // What the engine itself asks for when a model has this configuration, all of it ones.
    private static List<Weight> Network(byte[] config, byte[]? modules = null) =>
        Network(folder =>
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, SmallFiles[0]), config);
            File.WriteAllBytes(Path.Combine(folder.FullName, "model.safetensors"), SafetensorsFile.Write());
            if (modules is null)
                return;
            File.WriteAllBytes(Path.Combine(folder.FullName, EmbedderFiles[1]), modules);
            folder.CreateSubdirectory("1_Pooling");
            File.WriteAllText(Path.Combine(folder.FullName, EmbedderFiles[2]), "{}");
        });

    private static List<Weight> Network(Action<DirectoryInfo> write)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-fuzz-");
        try
        {
            write(folder);
            using StoredModel model = StoredModel.Open(folder.FullName, InferenceInput.Limits, default);
            NameMap names = model.Spec.Language is null
                ? EncoderFamily.Names(model.Config, model.Spec.Head!.Kind, model.Folder.Weights.Weights)
                : DecoderFamily.Names(model.Config, model.Spec, model.Folder.Weights.Weights);
            return
            [
                .. model
                    .Graphs.Needs()
                    .SelectMany(need =>
                    {
                        string[] stored = names.Find(need.Name);
                        int rows = names.RowsOf(need.Name)?.Stored ?? need.Rows;
                        int[] shape =
                            need.Use == WeightUse.Vector ? [need.Columns / stored.Length] : [rows / stored.Length, need.Columns];
                        return stored.Select(name => new Weight(name, shape));
                    })
                    .DistinctBy(weight => weight.Name),
            ];
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static byte[] Gguf()
    {
        const int width = 4,
            hidden = 6;
        Dictionary<string, byte[]> tokenizer = TokenizerFiles.SpaceNotes();
        int tokens = TokenizerFiles.SpaceTokens.Count;
        byte[][] notes =
        [
            GgufFile.Item("general.architecture", "qwen3"),
            GgufFile.Item("qwen3.embedding_length", width),
            GgufFile.Item("qwen3.feed_forward_length", hidden),
            GgufFile.Item("qwen3.block_count", 1),
            GgufFile.Item("qwen3.attention.head_count", 2),
            GgufFile.Item("qwen3.attention.head_count_kv", 1),
            GgufFile.Item("qwen3.attention.key_length", 2),
            GgufFile.Item("qwen3.attention.layer_norm_rms_epsilon", GgufFile.Fp32, Ct2File.Floats(1e-6f)),
            GgufFile.Item("qwen3.context_length", 32),
            GgufFile.Item("general.sampling.temp", GgufFile.Fp32, Ct2File.Floats(0.7f)),
            GgufFile.Item("tokenizer.chat_template", "{% for m in messages %}{{ m.role }}: {{ m.content }}{% endfor %}"),
            .. tokenizer.Values,
        ];
        return GgufFile.Write(
            notes,
            Matrix("token_embd", tokens, width),
            Vector("output_norm", width),
            Vector("blk.0.attn_norm", width),
            Matrix("blk.0.attn_q", 4, width),
            Matrix("blk.0.attn_k", 2, width),
            Matrix("blk.0.attn_v", 2, width),
            Matrix("blk.0.attn_output", width, 4),
            Vector("blk.0.attn_q_norm", 2),
            Vector("blk.0.attn_k_norm", 2),
            Vector("blk.0.ffn_norm", width),
            Matrix("blk.0.ffn_gate", hidden, width),
            Matrix("blk.0.ffn_up", hidden, width),
            Matrix("blk.0.ffn_down", width, hidden)
        );

        static (string, uint, ulong[], byte[]) Matrix(string name, int rows, int columns) =>
            (name + ".weight", GgufFile.F32, [(ulong)columns, (ulong)rows], new Weight("", [rows, columns]).Data);

        static (string, uint, ulong[], byte[]) Vector(string name, int columns) =>
            (name + ".weight", GgufFile.F32, [(ulong)columns], new Weight("", [columns]).Data);
    }

    // One recurrent layer with two pairs of matrices in one each, one with attention, and a block that is no layer.
    private static byte[] Qwen35Gguf() =>
        Gguf(
            [
                GgufFile.Item("general.architecture", "qwen35"),
                GgufFile.Item("qwen35.embedding_length", 4),
                GgufFile.Item("qwen35.feed_forward_length", 6),
                GgufFile.Item("qwen35.block_count", 3),
                GgufFile.Item("qwen35.nextn_predict_layers", 1),
                GgufFile.List("qwen35.attention.recurrent_layers", GgufFile.Bool, 3, [1, 0, 0]),
                GgufFile.Item("qwen35.attention.head_count", 1),
                GgufFile.Item("qwen35.attention.key_length", 8),
                GgufFile.Item("qwen35.attention.value_length", 8),
                GgufFile.Item("qwen35.attention.layer_norm_rms_epsilon", GgufFile.Fp32, Ct2File.Floats(1e-6f)),
                GgufFile.Item("qwen35.context_length", 32),
                GgufFile.Item("qwen35.rope.dimension_count", 2),
                GgufFile.Item("qwen35.ssm.conv_kernel", 4),
                GgufFile.Item("qwen35.ssm.state_size", 4),
                GgufFile.Item("qwen35.ssm.group_count", 1),
                GgufFile.Item("qwen35.ssm.time_step_rank", 2),
                GgufFile.Item("qwen35.ssm.inner_size", 8),
                .. TokenizerFiles.SpaceNotes().Values,
            ],
            new("token_embd.weight", [TokenizerFiles.SpaceTokens.Count, 4]),
            new("blk.0.attn_qkv_gate.weight", [24, 4]),
            new("blk.0.ssm_beta_alpha.weight", [4, 4])
        );

    private static byte[] EmbedderGguf() =>
        Gguf(
            [
                GgufFile.Item("general.architecture", "gemma-embedding"),
                GgufFile.Item("gemma-embedding.embedding_length", 4),
                GgufFile.Item("gemma-embedding.feed_forward_length", 6),
                GgufFile.Item("gemma-embedding.block_count", 2),
                GgufFile.Item("gemma-embedding.attention.head_count", 2),
                GgufFile.Item("gemma-embedding.attention.head_count_kv", 1),
                GgufFile.Item("gemma-embedding.attention.key_length", 2),
                GgufFile.Item("gemma-embedding.attention.value_length", 2),
                GgufFile.Item("gemma-embedding.attention.sliding_window", 4),
                GgufFile.List("gemma-embedding.attention.sliding_window_pattern", GgufFile.Bool, 2, [1, 0]),
                GgufFile.Item("gemma-embedding.attention.layer_norm_rms_epsilon", GgufFile.Fp32, Ct2File.Floats(1e-6f)),
                GgufFile.Item("gemma-embedding.context_length", 32),
                GgufFile.Item("gemma-embedding.rope.freq_base", GgufFile.Fp32, Ct2File.Floats(1e6f)),
                GgufFile.Item("gemma-embedding.rope.freq_base_swa", GgufFile.Fp32, Ct2File.Floats(1e4f)),
                GgufFile.Item("gemma-embedding.pooling_type", 1),
                // The first one names another network.
                .. TokenizerFiles.GemmaNotes().Skip(1),
            ],
            new("token_embd.weight", [TokenizerFiles.GemmaCount, 4]),
            new("dense_2.weight", [6, 4]),
            new("dense_3.weight", [4, 6])
        );

    // With the weights by which the engine tells what the file is, and all others that it then asks for.
    private static byte[] Gguf(byte[][] notes, params Weight[] telling)
    {
        IEnumerable<Weight> needed = Network(folder =>
            File.WriteAllBytes(Path.Combine(folder.FullName, "model.gguf"), Write(telling))
        );
        return Write([.. telling.Concat(needed).DistinctBy(weight => weight.Name)]);

        byte[] Write(IEnumerable<Weight> weights) =>
            GgufFile.Write(
                notes,
                [
                    .. weights.Select(weight =>
                        (weight.Name, GgufFile.F32, weight.Shape.Reverse().Select(size => (ulong)size).ToArray(), weight.Data)
                    ),
                ]
            );
    }

    // The network of a BERT classifier as the exporter of the GECToR models writes it, with the two heads of these.
    private static byte[] Gector(List<Weight> weights)
    {
        IEnumerable<Weight> encoder = weights
            .Where(weight => weight.Name.StartsWith("bert.", StringComparison.Ordinal) && !weight.Name.Contains("pooler"))
            .Select(weight => new Weight(EncoderFamily.GectorPrefix + weight.Name["bert.".Length..], weight.Shape));
        return OnnxFile.Model([
            .. encoder
                .Concat([
                    new("m.labels_head.weight", [3, 4]),
                    new("m.labels_head.bias", [3]),
                    new("m.detect_head.weight", [2, 4]),
                    new("m.detect_head.bias", [2]),
                ])
                .Select(weight => OnnxFile.Weight(weight.Name, OnnxFile.F32, weight.Shape, weight.Data)),
            OnnxFile.Numbers("shape", 0, -1, 2, 2),
            OnnxFile.Node(
                "Reshape",
                "/m/encoder/encoder/layer.0/attention/self/Reshape",
                ["/m/encoder/encoder/layer.0/attention/self/query/Add_output_0", "shape"],
                "queries"
            ),
            OnnxFile.Node("LayerNormalization", "norm", ["queries"], "normed", OnnxFile.Real("epsilon", 1e-12f)),
            OnnxFile.Node("Erf", "erf", ["normed"], "bent"),
        ]);
    }

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length > MaxInputBytes)
            return;
        context.MarkIdentifyDone();
        Form form = FormOf(input.Span[0]);
        ReadOnlyMemory<byte> rest = input[1..];
        CancellationToken cancellation = context.CancellationToken;
        switch (form)
        {
            case Form.KenLm:
                InferenceInput.Score(rest, Sentence, cancellation);
                break;
            case Form.SafetensorsWithIndex:
                SafetensorsIndex index = SafetensorsIndex.Read(
                    InferenceInput.Take(ref rest).ToArray(),
                    InferenceInput.Limits,
                    cancellation
                );
                ReadWeights(
                    new SafetensorsContainer(
                        [.. index.Files.Select(_ => MappedFile.FromMemory(rest))],
                        index.Places,
                        InferenceInput.Limits,
                        cancellation
                    ),
                    cancellation
                );
                break;
            case >= Form.CTranslate2Folder:
                ReadFolder(form, rest, cancellation);
                break;
            default:
                ReadWeights(Open(form, MappedFile.FromMemory(rest), cancellation), cancellation);
                break;
        }
    }

    private static IWeightContainer Open(Form form, MappedFile file, CancellationToken cancellation) =>
        form switch
        {
            Form.CTranslate2 => new Ct2Container(file, InferenceInput.Limits, cancellation),
            Form.PyTorch => new PyTorchContainer(file, InferenceInput.Limits, cancellation),
            Form.Gguf => new GgufContainer([file], InferenceInput.Limits, cancellation),
            Form.Safetensors => new SafetensorsContainer([file], null, InferenceInput.Limits, cancellation),
            _ => new OnnxContainer(file, InferenceInput.Limits, cancellation),
        };

    private static void ReadWeights(IWeightContainer container, CancellationToken cancellation)
    {
        using (container)
        {
            foreach (WeightEntry weight in container.Weights.Values)
            {
                container.Slice(weight, 0, checked((int)weight.Length));
                if (weight.Scales is { } scales)
                    container.Slice(scales, 0, checked((int)scales.Length));
            }

            if (container is GgufContainer gguf)
                InferenceInput.Encode(
                    TextTokenizer.Open(gguf.Metadata, InferenceInput.Limits, cancellation),
                    "ab  bй <s>[INST]\n",
                    cancellation
                );
        }
    }

    private static void ReadFolder(Form form, ReadOnlyMemory<byte> rest, CancellationToken cancellation)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-fuzz-");
        try
        {
            foreach (string name in FilesOf(form))
            {
                ReadOnlyMemory<byte> file = InferenceInput.Take(ref rest);
                if (file.IsEmpty)
                    continue;
                string path = Path.Combine(folder.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Span);
            }

            string weights = form switch
            {
                Form.CTranslate2Folder => "model.bin",
                Form.PyTorchFolder => "pytorch_model.bin",
                Form.GgufFolder => "model.gguf",
                Form.SafetensorsFolder or Form.EmbedderFolder => "model.safetensors",
                _ => "model.onnx",
            };
            File.WriteAllBytes(Path.Combine(folder.FullName, weights), rest.Span);
            string dense = Path.Combine(folder.FullName, "2_Dense");
            if (Directory.Exists(dense))
                File.WriteAllBytes(Path.Combine(dense, weights), rest.Span);
            using StoredModel model = StoredModel.Open(folder.FullName, InferenceInput.Limits, cancellation);
            ReadModel(model, cancellation);
        }
        // Names the file that the folder lacks.
        catch (FileNotFoundException) { }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void ReadModel(StoredModel model, CancellationToken cancellation)
    {
        model.ReadGenerationSettings();
        foreach (WeightForm form in Enum.GetValues<WeightForm>())
        {
            foreach ((WeightRequest request, IWeightSource source) in model.Weights(form, null).Sources)
            {
                cancellation.ThrowIfCancellationRequested();
                byte[] row = new byte[request.Type.RowBytes(request.Columns)];
                foreach (int number in new[] { 0, request.Rows - 1 })
                {
                    source.ReadRows(number, row);
                    if (request.Type == TensorType.I8Row)
                        source.ReadScales(number, new float[1]);
                }
            }
        }

        if (ConversationWriter.FindTemplate(model.Folder) is { } template)
        {
            // Only a GGUF file has the special tokens in its tokenizer.
            TextTokenizer tokenizer =
                model.Folder.Weights is GgufContainer
                    ? TextTokenizer.Open(model.Folder, InferenceInput.Limits, cancellation)
                    : Words.Value;
            ConversationWriter
                .Create(template, model.Folder, tokenizer, InferenceInput.Limits, TimeProvider.System, cancellation)
                .Write([new TemplateMessage("user", Sentence)], [], thinking: null, cancellation);
        }

        if (model.Spec.Head?.Kind == HeadKind.Edits)
            GrammarRules.Read(model);
    }

    private sealed record Weight(string Name, int[] Shape)
    {
        internal int Count => Shape.Aggregate(1, (a, b) => a * b);

        internal byte[] Data => Ct2File.Floats([.. Enumerable.Repeat(1f, Count)]);
    }
}
