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

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-model-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_first_known_file_with_weights_is_read()
    {
        File.WriteAllBytes(Path.Combine(_folder, "pytorch_model.bin"), Torch);
        using (ModelFolder folder = Open(_folder + Path.DirectorySeparatorChar))
        {
            Assert.Equal(Path.GetFileName(_folder), folder.Name);
            Assert.IsType<PyTorchContainer>(folder.Weights);
            Assert.Equal(["torch"], folder.Weights.Weights.Keys);
        }

        File.WriteAllBytes(Path.Combine(_folder, "model.bin"), Ct2);
        using (ModelFolder folder = Open(_folder))
        {
            Assert.IsType<Ct2Container>(folder.Weights);
            Assert.Equal(["ct2"], folder.Weights.Weights.Keys);
        }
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
            Assert.Throws<InferenceLimitExceededException>(() => folder.ReadFile("config.json"));
    }

    [Fact]
    public void What_is_no_model_folder_is_named()
    {
        string file = Path.Combine(_folder, "model.gguf");
        File.WriteAllBytes(file, "GGUF"u8);

        Assert.Contains("is a file", Assert.Throws<UnsupportedFormatException>(() => Open(file)).Message);
        Assert.Contains("model.bin or pytorch_model.bin", Assert.Throws<FileNotFoundException>(() => Open(_folder)).Message);
        Assert.Throws<DirectoryNotFoundException>(() => Open(Path.Combine(_folder, "none")));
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
    }

    private static ModelFolder Open(string path, InferenceLimits? limits = null) =>
        ModelFolder.Open(path, limits ?? InferenceLimits.Default, TestContext.Current.CancellationToken);
}
