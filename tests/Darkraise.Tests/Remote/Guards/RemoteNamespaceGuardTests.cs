using Xunit;

namespace Darkraise.Tests.Remote.Guards;

// RG1 to RG6 select types by namespace, so a file under src/Darkraise/Remote declaring another namespace would escape
// them.
public sealed class RemoteNamespaceGuardTests
{
    [Theory]
    [InlineData("internal sealed class A { }\n", "declares no namespace")]
    [InlineData("namespace Darkraise.Net;\n", "declares namespace Darkraise.Net, outside Darkraise.Remote")]
    [InlineData("namespace Darkraise.RemoteControl;\n", "declares namespace Darkraise.RemoteControl, outside Darkraise.Remote")]
    [InlineData("namespace Darkraise.Remote;\n\nnamespace Darkraise.Remote.Ssh;\n", "declares 2 namespaces")]
    [InlineData(
        "namespace Darkraise.Remote\n{\n    internal sealed class A { }\n}\n",
        "declares a block-scoped namespace Darkraise.Remote"
    )]
    [InlineData("namespace Darkraise.Remote;\n", null)]
    [InlineData("using System;\n\nnamespace Darkraise.Remote.Ssh.Transport;\n", null)]
    [InlineData("// namespace Darkraise.Net;\nnamespace Darkraise.Remote;\n", null)]
    public void NamespaceRule_Convicts(string text, string? fault)
    {
        Assert.Equal(fault, RemoteNamespaceRule.Fault(text));
    }

    [Fact]
    public void PlantedFiles_AreReported_AndTheModuleFolderIsClean()
    {
        string folder = Path.Combine(RepositoryRoot(), "src", "Darkraise", "Remote");
        Assert.True(Directory.Exists(folder), folder);
        string copy = Path.Combine(Path.GetTempPath(), "darkraise-remote-namespace-guard-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                Write(copy, Path.GetRelativePath(folder, path), File.ReadAllText(path));
            Write(copy, "Planted/Outside.cs", "namespace Darkraise.Net;\n");
            Write(copy, "Planted/Two.cs", "namespace Darkraise.Remote;\n\nnamespace Darkraise.Remote.Ssh;\n");
            Write(copy, "Planted/None.cs", "internal sealed class A { }\n");
            Write(copy, "Planted/Block.cs", "namespace Darkraise.Remote\n{\n    internal sealed class A { }\n}\n");

            Assert.Equal(
                [
                    "Planted/Block.cs: declares a block-scoped namespace Darkraise.Remote",
                    "Planted/None.cs: declares no namespace",
                    "Planted/Outside.cs: declares namespace Darkraise.Net, outside Darkraise.Remote",
                    "Planted/Two.cs: declares 2 namespaces",
                ],
                RemoteNamespaceRule.Faults(copy)
            );
        }
        finally
        {
            if (Directory.Exists(copy))
                Directory.Delete(copy, recursive: true);
        }

        IReadOnlyList<string> faults = RemoteNamespaceRule.Faults(folder);

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    private static void Write(string directory, string relative, string text)
    {
        string path = Path.Combine(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }
}
