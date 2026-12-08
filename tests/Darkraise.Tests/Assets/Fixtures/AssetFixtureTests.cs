using Darkraise.Assets.Sweep;
using Darkraise.Imaging.Testing;

namespace Darkraise.Tests.Assets.Fixtures;

/// <summary>The committed asset fixtures of <c>tests/assets/verification/fixtures</c>.</summary>
public sealed class AssetFixtureTests
{
    // A larger file belongs to a corpus in Git LFS, not to the fixtures every checkout carries.
    private const long LargestFixture = 64 * 1024;

    private static readonly string Root = VerificationAssets.Path("fixtures");

    [Fact]
    public void Every_fixture_has_an_origin_and_a_licence() => Assert.Empty(FixtureTable.Check(Root));

    [Fact]
    public void Every_in_scope_format_has_a_fixture()
    {
        // Through the tool's own scan: a fixture in a folder it ignores, such as one named obj, would never be swept.
        var present = Manifest.Scan([Root], Manifest.DefaultIgnored).Roots[0].Totals.Select(total => total.Format).ToHashSet();

        string[] without = [.. SweepFormats.Ids.Where(format => !present.Contains(format))];
        Assert.Empty(without);
    }

    [Fact]
    public void Every_fixture_is_small()
    {
        string[] large =
        [
            .. FixtureTable.Files(Root).Where(file => new FileInfo(Path.Combine(Root, file)).Length > LargestFixture),
        ];

        Assert.Empty(large);
    }

    [Fact]
    public void Every_fixture_whose_format_has_a_reader_loads()
    {
        List<string> read = [];
        List<string> refused = [];
        foreach (string file in FixtureTable.Files(Root))
        {
            if (SweepFormats.FromPath(file) is not { } format || Readers.For(format) is not { } reader)
                continue;
            read.Add(file);
            try
            {
                reader(Path.Combine(Root, file));
            }
            catch (Exception exception)
            {
                refused.Add($"{file}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        Assert.Empty(refused);
        Assert.NotEmpty(read);
    }
}
