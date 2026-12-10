using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

public sealed class ResamplingColourDocumentationTests
{
    private static readonly Assembly Core = typeof(ImagingException).Assembly;

    [Fact]
    public void Both_folders_make_cs1591_an_error()
    {
        foreach (string folder in (string[])["Resampling", "Color"])
        {
            string config = Path.Combine(RepositoryRoot(), "src", "Darkraise", "Imaging", folder, ".editorconfig");
            Assert.True(File.Exists(config), $"Imaging/{folder} has no .editorconfig");
            Assert.Contains(
                File.ReadLines(config),
                line => string.Concat(line.Where(c => !char.IsWhiteSpace(c))) == "dotnet_diagnostic.CS1591.severity=error"
            );
        }

        var documented = XDocument
            .Load(Path.ChangeExtension(Core.Location, ".xml"))
            .Descendants("member")
            .Where(member => member.Element("summary") is not null || member.Element("inheritdoc") is not null)
            .Select(member => (string)member.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        string[] ids =
        [
            .. Core.GetExportedTypes()
                .Where(type => type.Namespace is "Darkraise.Imaging.Resampling" or "Darkraise.Imaging.Color")
                .SelectMany(CodecDocumentationTests.DocIds),
        ];
        Assert.Contains("T:Darkraise.Imaging.Resampling.Resampler", ids);
        Assert.Contains("T:Darkraise.Imaging.Color.ColorProfile", ids);

        string[] missing = [.. ids.Where(id => !documented.Contains(id)).Order(StringComparer.Ordinal)];

        Assert.True(missing.Length == 0, $"{missing.Length} undocumented:\n{string.Join("\n", missing)}");
    }

    internal static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }
}
