using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Testing;

public sealed class SliceGuardTests
{
    private static readonly string[] MovedFiles =
    [
        "IO/AllocationHookTests.cs",
        "IO/Bits/BitReaderTests.cs",
        "IO/Bits/BitWriterTests.cs",
        "IO/ByteSourceTests.cs",
        "IO/Compression/BoolCoderTests.cs",
        "IO/Compression/HuffmanCodeBuilderTests.cs",
        "IO/Compression/HuffmanDecodeTableTests.cs",
        "IO/Compression/LzwTests.cs",
        "IO/Compression/QmDecoderTests.cs",
        "IO/Containers/ContainerLimitsTests.cs",
        "IO/Containers/HeifMetaTests.cs",
        "IO/Containers/IsoBmffReaderTests.cs",
        "IO/Containers/IsoTrackTests.cs",
        "IO/Containers/RiffReaderTests.cs",
        "IO/Containers/TiffIfdWriterTests.cs",
        "IO/Containers/TiffReaderTests.cs",
        "Text/FuzzyMatcherTests.cs",
        "Text/Html/HtmlCollectionConcurrencyTests.cs",
        "Text/Html/HtmlDomTests.cs",
        "Text/Html/HtmlExtensionsTests.cs",
        "Text/Html/HtmlParserTests.cs",
        "Text/Html/XPathTests.cs",
        "Text/Structured/StructuredTextReaderTests.cs",
        "Text/TextEncryptorTests.cs",
    ];

    private static string NewProject => Path.Combine(CallSiteCensus.RepositoryRoot(), "tests", "Darkraise.Core.Tests");

    [Fact]
    public void The_old_folders_hold_no_file()
    {
        string root = CallSiteCensus.RepositoryRoot();
        foreach (string folder in new[] { "IO", "Text" })
        {
            string directory = Path.Combine(root, "tests", "Darkraise.Tests", folder);
            if (!Directory.Exists(directory))
                continue;
            string? first = Directory
                .EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();
            Assert.True(
                first is null,
                $"move the file to tests/Darkraise.Core.Tests: {Path.GetRelativePath(root, first ?? "").Replace('\\', '/')}"
            );
        }
    }

    [Fact]
    public void The_new_project_holds_the_moved_files()
    {
        string[] missing = MovedFiles.Where(file => !File.Exists(Path.Combine(NewProject, file))).ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void No_file_of_the_new_project_names_xunit()
    {
        Assert.True(Directory.Exists(NewProject), "tests/Darkraise.Core.Tests does not exist");
        string[] files = Directory
            .EnumerateFiles(NewProject, "*", SearchOption.AllDirectories)
            .Where(file =>
                !Path.GetRelativePath(NewProject, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")
            )
            .ToArray();

        Assert.True(files.Length >= MovedFiles.Length, $"only {files.Length} files under tests/Darkraise.Core.Tests");
        Assert.DoesNotContain(files, file => File.ReadAllText(file).Contains("Xunit", StringComparison.Ordinal));
    }
}
