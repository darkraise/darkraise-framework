using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Files;

namespace Darkraise.Tests.Inference.Files;

public sealed class ModelFolderTests : IDisposable
{
    private static readonly byte[] Ct2 = Ct2File.Write([Ct2File.Variable("ct2", Ct2File.F32, [1], Ct2File.Floats(1))]);
    private static readonly byte[] Torch = TorchFile.Zip(
        TorchFile.State(("torch", TorchFile.Tensor(TorchFile.Storage("0", 1), 0, [1], [1]))),
        ("0", Ct2File.Floats(1))
    );

    private static readonly byte[] Onnx = OnnxFile.Model(OnnxFile.Weight("onnx", OnnxFile.F32, [1], Ct2File.Floats(1)));
    private static readonly byte[] Gguf = GgufFile.Write([], ("gguf", GgufFile.F32, [1], Ct2File.Floats(1)));
    private static readonly byte[] Safetensors = SafetensorsFile.Write(("safetensors", "F32", [1], Ct2File.Floats(1)));

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-model-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_first_known_kind_of_weights_is_read()
    {
        foreach (
            (string file, byte[] content, Type type) in new[]
            {
                ("model.onnx", Onnx, typeof(OnnxContainer)),
                ("pytorch_model.bin", Torch, typeof(PyTorchContainer)),
                ("other.safetensors", Safetensors, typeof(SafetensorsContainer)),
                ("model.bin", Ct2, typeof(Ct2Container)),
                ("any-name.GGUF", Gguf, typeof(GgufContainer)),
            }
        )
        {
            Put(file, content);
            using ModelFolder folder = Open(_folder + Path.DirectorySeparatorChar);
            Assert.Equal(Path.GetFileName(_folder), folder.Name);
            Assert.Equal(type, folder.Weights.GetType());
            Assert.Single(folder.Weights.Weights);
        }
    }

    [Fact]
    public void A_gguf_file_is_a_whole_model()
    {
        string file = Put("model.gguf", Gguf);
        Put("config.json", "{}"u8);
        // A note of macOS on the file.
        Put("._model.gguf", [0]);

        using (ModelFolder model = Open(file))
        {
            Assert.Equal("model", model.Name);
            Assert.Equal(["gguf"], model.Weights.Weights.Keys);
            Assert.Null(model.ReadFile("config.json"));
        }

        using (ModelFolder folder = Open(_folder))
            Assert.Equal("{}"u8.ToArray(), folder.ReadFile("config.json")!);

        Put("other.gguf", Gguf);
        Assert.Contains("model.gguf, other.gguf", Assert.Throws<UnsupportedFormatException>(() => Open(_folder)).Message);
        Open(file).Dispose();
    }

    [Fact]
    public void A_file_of_an_inner_folder_is_read()
    {
        Put("model.safetensors", Safetensors);
        Put("secret.json", "{}"u8);
        Directory.CreateDirectory(Path.Combine(_folder, "1_Pooling"));
        Put(Path.Combine("1_Pooling", "config.json"), "[]"u8);
        using ModelFolder folder = Open(_folder);

        Assert.Equal("[]"u8.ToArray(), folder.ReadFile("1_Pooling", "config.json")!);
        Assert.Null(folder.ReadFile("1_Pooling", "other.json"));
        Assert.Null(folder.ReadFile("2_Dense", "config.json"));
        foreach (string inner in new[] { "", ".", "..", ".hidden", "1_Pooling/..", "1_Pooling\\..", "/", "c:", "a\n" })
            Assert.Contains(
                "no plain name",
                Assert.Throws<MalformedFileException>(() => folder.ReadFile(inner, "secret.json")).Message
            );
    }

    [Fact]
    public void All_parts_of_a_gguf_model_are_opened()
    {
        string first = Put(
            "big-00001-of-00002.gguf",
            GgufFile.Write(GgufFile.Part(0, 2, 1), ("a", GgufFile.F32, [1], Ct2File.Floats(1)))
        );
        Assert.Contains("big-00002-of-00002.gguf", Assert.Throws<FileNotFoundException>(() => Open(first)).Message);
        string second = Put("big-00002-of-00002.gguf", GgufFile.Write(GgufFile.Part(1, 2, 1)));

        foreach (string path in new[] { first, second, _folder })
        {
            using ModelFolder model = Open(path);
            Assert.Equal(["a"], model.Weights.Weights.Keys);
            Assert.Equal(path == _folder ? Path.GetFileName(_folder) : "big", model.Name);
        }

        Put("big-00001-of-00003.gguf", Gguf);
        Assert.Contains("several files", Assert.Throws<UnsupportedFormatException>(() => Open(_folder)).Message);
    }

    [Theory]
    [InlineData("m-00001-of-00003.gguf", "m", 3)]
    [InlineData("m-00003-of-00003.gguf", "m", 3)]
    [InlineData("m-00001-of-00001.gguf", "m", 1)]
    [InlineData("m-00004-of-00003.gguf", "m-00004-of-00003", 0)]
    [InlineData("m-00000-of-00003.gguf", "m-00000-of-00003", 0)]
    [InlineData("m-0001-of-0003.gguf", "m-0001-of-0003", 0)]
    [InlineData("m-+0001-of-00003.gguf", "m-+0001-of-00003", 0)]
    [InlineData("-00001-of-00003.gguf", "-00001-of-00003", 0)]
    [InlineData("m.v1.5.gguf", "m.v1.5", 0)]
    public void The_name_of_a_part_says_which_others_there_are(string file, string model, int parts)
    {
        GgufName name = GgufName.Parse(Path.Combine(_folder, file));

        Assert.Equal((model, parts), (name.Model, name.Parts));
        Assert.Equal(Math.Max(1, parts), name.Files.Count());
        if (parts != 0)
            Assert.Equal(Path.Combine(_folder, $"m-00001-of-0000{parts}.gguf"), name.Files.First());
        else
            Assert.Equal([Path.Combine(_folder, file)], name.Files);
    }

    [Fact]
    public void Safetensors_are_found_by_index_or_name()
    {
        Put("x.safetensors", Safetensors);
        Put("y.safetensors", Safetensors);
        Assert.Contains("x.safetensors, y.safetensors", Assert.Throws<UnsupportedFormatException>(() => Open(_folder)).Message);

        Put("model.safetensors", SafetensorsFile.Write(("main", "F32", [1], Ct2File.Floats(1))));
        using (ModelFolder folder = Open(_folder))
            Assert.Equal(["main"], folder.Weights.Weights.Keys);

        Put(
            "model.safetensors.index.json",
            SafetensorsFile.Index(("safetensors", "y.safetensors"), ("main", "model.safetensors"))
        );
        using (ModelFolder folder = Open(_folder))
            Assert.Equal(["main", "safetensors"], folder.Weights.Weights.Keys.Order(StringComparer.Ordinal));
        Assert.Throws<InferenceLimitExceededException>(() => Open(_folder, InferenceLimits.Default with { MaxConfigBytes = 10 }));

        Put("model.safetensors.index.json", SafetensorsFile.Index(("w", "z.safetensors")));
        Assert.Contains("z.safetensors", Assert.Throws<FileNotFoundException>(() => Open(_folder)).Message);
    }

    [Fact]
    public void Small_files_are_read_up_to_the_limit()
    {
        File.WriteAllBytes(Path.Combine(_folder, "model.bin"), Ct2);
        File.WriteAllBytes(Path.Combine(_folder, "config.json"), "{}"u8);
        File.WriteAllBytes(Path.Combine(_folder, "empty.json"), []);

        using (ModelFolder folder = Open(_folder, InferenceLimits.Default with { MaxConfigBytes = 2 }))
        {
            Assert.Equal("{}"u8.ToArray(), folder.ReadFile("config.json")!);
            Assert.Empty(folder.ReadFile("empty.json")!);
            Assert.Null(folder.ReadFile("vocab.json"));
        }

        using (ModelFolder folder = Open(_folder, InferenceLimits.Default with { MaxConfigBytes = 1 }))
        {
            Assert.Throws<InferenceLimitExceededException>(() => folder.ReadFile("config.json"));
            // The lists of a tokenizer have the limit of the same lists in a GGUF file.
            Assert.Equal("{}"u8.ToArray(), folder.ReadTokenizerFile("config.json")!);
        }

        File.WriteAllBytes(Path.Combine(_folder, "tokenizer.json"), new byte[Ct2.Length + 1]);
        using (ModelFolder folder = Open(_folder, InferenceLimits.Default with { MaxHeaderBytes = Ct2.Length }))
            Assert.Throws<InferenceLimitExceededException>(() => folder.ReadTokenizerFile("tokenizer.json"));
    }

    [Fact]
    public void What_is_no_model_folder_is_named()
    {
        string file = Put("model.tflite", [1]);

        Assert.Contains("is a file", Assert.Throws<UnsupportedFormatException>(() => Open(file)).Message);
        Assert.Contains(
            "model.safetensors, pytorch_model.bin or model.onnx",
            Assert.Throws<FileNotFoundException>(() => Open(_folder)).Message
        );
        Assert.Throws<DirectoryNotFoundException>(() => Open(Path.Combine(_folder, "none")));
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_an_IOException()
    {
        // No system opens a folder as a file, whoever asks.
        Directory.CreateDirectory(Path.Combine(_folder, "part.safetensors"));
        Put("model.safetensors.index.json", SafetensorsFile.Index(("w", "part.safetensors")));

        Assert.Contains("part.safetensors", Assert.ThrowsAny<IOException>(() => Open(_folder)).Message);
    }

    [Fact]
    public void A_file_that_is_refused_is_closed_again()
    {
        string file = Path.Combine(_folder, "model.bin");
        File.WriteAllBytes(file, Ct2[..^1]);

        Assert.Throws<MalformedFileException>(() => Open(_folder));

        // A file that is still mapped cannot be deleted on Windows.
        File.Delete(file);
        File.WriteAllBytes(file, []);
        Assert.Throws<MalformedFileException>(() => Open(_folder));

        string[] parts =
        [
            Put("m-00001-of-00002.gguf", GgufFile.Write(GgufFile.Part(0, 2, 0))),
            Put("m-00002-of-00002.gguf", GgufFile.Write(GgufFile.Part(0, 2, 0))),
        ];
        Assert.Throws<MalformedFileException>(() => Open(_folder));
        Array.ForEach(parts, File.Delete);
    }

    private string Put(string name, ReadOnlySpan<byte> content)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static ModelFolder Open(string path, InferenceLimits? limits = null) =>
        ModelFolder.Open(path, limits ?? InferenceLimits.Default, TestContext.Current.CancellationToken);
}
