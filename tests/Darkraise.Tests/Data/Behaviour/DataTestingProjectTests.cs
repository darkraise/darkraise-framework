using System.Xml.Linq;
using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class DataTestingProjectTests
{
    [Fact]
    public void The_library_stays_free_of_test_frameworks()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);

        XDocument project = XDocument.Load(
            Path.Combine(root, "tests", "Darkraise.Data.Testing", "Darkraise.Data.Testing.csproj")
        );

        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Equal("true", Assert.Single(project.Descendants("IsAotCompatible")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("TreatWarningsAsErrors")).Value);
        Assert.DoesNotContain(
            typeof(DatabaseServers).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name!.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
        );
    }
}
