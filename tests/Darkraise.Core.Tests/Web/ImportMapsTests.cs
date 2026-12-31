using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web;

// What a page's import maps make of a name, and where they end.
[Trait("Category", "Webview")]
public sealed class ImportMapsTests
{
    private const string Page = "https://site.test/app/";

    private readonly ScriptEngine _engine = new();
    private readonly ImportMaps _maps = new();
    private readonly List<string> _warnings = [];

    // Gives the error of a map that is none.
    private string? Add(string map)
    {
        ScriptResult result = _engine.RunTask(() =>
        {
            _maps.Add(_engine.Realm, map, Page, _warnings.Add);
            return JsValue.Undefined;
        });
        return result.Error?.Message;
    }

    private string Of(string name, string from = Page) => _maps.Resolve(name, from) is var to ? to.Address ?? to.Refusal! : "";

    [Theory]
    [InlineData("a", "https://site.test/one.js")]
    [InlineData("a/b/c.js", "https://site.test/deep/c.js")]
    [InlineData("a/c.js", "https://site.test/a/c.js")]
    [InlineData("https://old.test/x.js", "https://new.test/x.js")]
    [InlineData("./here.js", "https://site.test/there.js")]
    [InlineData("/app/here.js", "https://site.test/there.js")]
    [InlineData("./a", "https://site.test/app/a")]
    [InlineData("node:fs", "node:fs")]
    [InlineData(
        "a/b/../../../x",
        "Failed to resolve module specifier \"a/b/../../../x\": it leads out of what the import map names for \"a/b/\"."
    )]
    public void The_longest_rule_counts(string name, string expected)
    {
        Assert.Null(
            Add(
                """
                { "imports": { "a": "/one.js", "a/": "/a/", "a/b/": "/deep/", "https://old.test/": "https://new.test/", "./here.js": "../there.js" } }
                """
            )
        );
        Assert.Equal(expected, Of(name));
        Assert.Empty(_warnings);
    }

    [Theory]
    [InlineData("https://site.test/lib/deep/m.js", "https://site.test/3")]
    [InlineData("https://site.test/lib/m.js", "https://site.test/2")]
    [InlineData("https://site.test/lib", "https://site.test/1")]
    [InlineData("https://site.test/only.js", "https://site.test/4")]
    public void The_nearest_scope_counts(string from, string expected)
    {
        Assert.Null(
            Add(
                """
                { "imports": { "a": "/1" }, "scopes": { "/lib/": { "a": "/2" }, "/lib/deep/": { "a": "/3" }, "/only.js": { "a": "/4" }, "http://[": {} } }
                """
            )
        );
        Assert.Equal(expected, Of("a", from));
        Assert.Equal(["Import map: the scope \"http://[\" is no address, so its rules are left out."], _warnings);
    }

    [Fact]
    public void Scopes_of_a_later_map_leave_out_what_was_imported_there()
    {
        Assert.Equal("https://site.test/lib/x.js", Of("./x.js", "https://site.test/lib/m.js"));
        Assert.Null(
            Add("""{ "scopes": { "/lib/": { "/lib/x.js": "/other", "b": "/b" }, "/far/": { "/lib/x.js": "/other" } } }""")
        );
        Assert.Null(Add("""{ "scopes": { "/lib/": { "b": "/no", "c": "/c" } }, "imports": { "/lib/": "/no/" } }"""));
        Assert.Equal("https://site.test/lib/x.js", Of("./x.js", "https://site.test/lib/m.js"));
        Assert.Equal("https://site.test/other", Of("/lib/x.js", "https://site.test/far/m.js"));
        Assert.Equal("https://site.test/b", Of("b", "https://site.test/lib/m.js"));
        Assert.Equal("https://site.test/c", Of("c", "https://site.test/lib/m.js"));
        Assert.Equal(3, _warnings.Count);
    }

    [Fact]
    public void Maps_and_names_have_an_end()
    {
        Assert.Equal(
            "Failed to parse import map: the page's import maps are longer than 1048576 characters",
            Add("{}" + new string(' ', ImportMaps.MaxText))
        );
        Assert.Null(Add("{}"));
        for (int i = 0; i <= ImportMaps.MaxNames; i++)
            Of("./" + i);
        Assert.Equal("Failed to parse import map: it comes after too many imports", Add("{}"));
        Assert.Equal("https://site.test/app/x", Of("./x"));
    }

    [Theory]
    [InlineData("""{ "integrity": [] }""")]
    [InlineData("""{ "integrity": "x" }""")]
    public void An_integrity_that_is_no_object_ends_the_map(string map)
    {
        Assert.Equal("Failed to parse import map: \"integrity\" top-level key must be a JSON object", Add(map));
    }

    [Fact]
    public void The_first_integrity_of_an_address_stands()
    {
        Assert.Null(Add("""{ "integrity": { "./a.js": "sha256-a", "https://b.test/b.js": "sha256-b" } }"""));
        Assert.Null(Add("""{ "integrity": { "/app/a.js": "sha256-c", "/c.js": "sha256-c" } }"""));
        Assert.Equal(
            ["sha256-a", "sha256-b", "sha256-c", null],
            new[] { Page + "a.js", "https://b.test/b.js", "https://site.test/c.js", Page + "d.js" }.Select(_maps.IntegrityOf)
        );
        Assert.Equal(["Import map: \"https://site.test/app/a.js\" has an integrity in an earlier map, which stands."], _warnings);
    }

    // The clock goes on by a millisecond each time it is read, which the engine does once in so many steps.
    [Fact]
    public void Scopes_are_compared_with_who_imported_in_the_time_of_the_script()
    {
        TimeSpan now = TimeSpan.Zero;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => now += TimeSpan.FromMilliseconds(1),
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(20) },
            }
        );
        for (int i = 0; i < 900; i++)
            Of("./x", $"https://site.test/{i}.js");
        string scopes = string.Join(',', Enumerable.Range(0, 1000).Select(i => $"\"/s{i}/\":{{\"a\":\"/a\"}}"));

        ScriptResult result = engine.RunTask(() =>
        {
            _maps.Add(engine.Realm, $"{{\"scopes\":{{{scopes}}}}}", Page, _warnings.Add);
            return JsValue.Undefined;
        });

        Assert.Equal(ScriptErrorKind.Timeout, result.Error?.Kind);
    }

    [Fact]
    public void Scopes_without_end_do_not_run_over_the_count()
    {
        for (int i = 0; i < 49_000; i++)
            Of("./x", $"https://site.test/{i}.js");
        // As many as fit in the text of a map: 49,000 times 50,000 comparisons are more than an int holds.
        string scopes = string.Join(',', Enumerable.Range(0, 50_000).Select(i => $"\"/{i}/\":{{\"a\":0}}"));
        Assert.Null(Add($"{{\"scopes\":{{{scopes}}}}}"));
        Assert.StartsWith("Failed to resolve module specifier \"a\". Relative", Of("a", "https://site.test/49999/m.js"));
    }

    [Fact]
    public void Rules_against_many_names_cost_a_bounded_time()
    {
        for (int i = 0; i < 40_000; i++)
            Of("./" + i);
        string rules = string.Join(',', Enumerable.Range(0, 20_000).Select(i => $"\"n{i}/\":\"/n/\""));
        Assert.Null(Add($"{{\"imports\":{{{rules}}}}}"));
        // Past the work a map may ask for its rules are left out.
        Assert.Equal("https://site.test/n/x", Of("n0/x"));
        Assert.StartsWith("Failed to resolve", Of("n19999/x"));
    }
}
