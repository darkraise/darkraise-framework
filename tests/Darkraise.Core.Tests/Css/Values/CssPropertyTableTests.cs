using System.Text.Json;
using Darkraise.Css.Values;

namespace Darkraise.Tests.Css.Values;

// The table against tools/webview/floor.json, the subset phase 1 fixed from D3 and the blind pages.
[Trait("Category", "Webview")]
public sealed class CssPropertyTableTests
{
    private static readonly string[] FontFaceDescriptors = ["src", "font-display", "unicode-range"];

    [Fact]
    public void Every_property_of_the_floor_has_a_grammar_or_is_a_descriptor()
    {
        string[] missing =
        [
            .. Floor("properties").Where(name => CssProperties.Find(name) is null && !FontFaceDescriptors.Contains(name)),
        ];
        Assert.Empty(missing);
    }

    [Fact]
    public void The_ignored_properties_are_the_floor_s()
    {
        Assert.Equal(Floor("ignoredProperties").Order(), CssProperties.Ignored.Order());
        Assert.DoesNotContain(CssProperties.Ignored, name => CssProperties.Find(name) is not null);
    }

    [Fact]
    public void Every_longhand_s_initial_value_parses_by_its_own_grammar()
    {
        foreach (CssProperty longhand in CssProperties.Longhands)
            Assert.NotNull(longhand.Initial);
        Assert.Equal(Enumerable.Range(0, CssProperties.Longhands.Length), CssProperties.Longhands.Select(l => l.Id));
    }

    [Fact]
    public void Every_keyword_of_the_floor_parses_for_its_property()
    {
        using JsonDocument floor = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Path("tools/webview/floor.json")));
        var refused = new List<string>();
        foreach (JsonProperty property in floor.RootElement.GetProperty("css").GetProperty("keywords").EnumerateObject())
        {
            foreach (JsonElement keyword in property.Value.EnumerateArray())
            {
                if (Status(property.Name, keyword.GetString()!) != CssDeclarationStatus.Valid)
                    refused.Add($"{property.Name}: {keyword.GetString()}");
            }
        }
        Assert.Empty(refused);
    }

    [Fact]
    public void Every_property_takes_the_CSS_wide_keywords()
    {
        foreach (string name in CssProperties.Names)
        {
            foreach (string keyword in Floor("globalKeywords"))
                Assert.Equal(CssDeclarationStatus.Valid, Status(name, keyword));
        }
    }

    [Theory]
    [InlineData("src", "url(a.woff2) format(\"woff2\"), local(Arial), url(b.ttf) format(truetype)")]
    [InlineData("font-family", "\"Box\"")]
    [InlineData("font-weight", "100 900")]
    [InlineData("font-style", "oblique 10deg")]
    [InlineData("font-stretch", "75% 125%")]
    [InlineData("font-display", "swap")]
    [InlineData("unicode-range", "U+0000-00FF, U+0131")]
    public void The_font_face_descriptors_parse(string name, string value) =>
        Assert.NotNull(CssDescriptors.Parse(name, CssDeclarationParser.Components(value)));

    [Theory]
    [InlineData("src", "local(serif)")]
    [InlineData("font-family", "serif")]
    [InlineData("font-display", "late")]
    [InlineData("src", "url(a.ttf) other(x)")]
    public void Malformed_descriptors_do_not_parse(string name, string value) =>
        Assert.Null(CssDescriptors.Parse(name, CssDeclarationParser.Components(value)));

    private static CssDeclarationStatus Status(string property, string value) =>
        CssDeclarationParser.Parse(property, CssDeclarationParser.Components(value)).Status;

    private static string[] Floor(string list)
    {
        using JsonDocument floor = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Path("tools/webview/floor.json")));
        return [.. floor.RootElement.GetProperty("css").GetProperty(list).EnumerateArray().Select(e => e.GetString()!)];
    }
}
