namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Text.Json;
using Darkraise.Games.DontStarve.Lua;

public sealed class DstApiIndexJsonTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dst-json-" + Guid.NewGuid().ToString("N"));

    public DstApiIndexJsonTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void RoundTrip_KeepsEveryLookup_AndWritesTheSameBytesAgain()
    {
        var index = DstIndexBuilder.Build(DstMiniCorpus.Files);
        string first = Path.Combine(_dir, "a.json");
        string second = Path.Combine(_dir, "b.json");
        DstApiIndexJson.Save(index, first);
        var loaded = DstApiIndexJson.Load(first);
        DstApiIndexJson.Save(loaded, second);
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));

        Assert.Equal(index.FileCount, loaded.FileCount);
        Assert.Equal(new[] { "amount" }, loaded.FindComponent("health")!.Methods["SetMaxHealth"].Parameters);
        Assert.Equal("Sets the maximum health and refills to it.", loaded.FindComponent("health")!.Methods["SetMaxHealth"].Doc);
        Assert.True(loaded.FindPrefab("beefalo")!.Components["rideable"].ServerOnly);
        Assert.True(loaded.FindFunction("M:prefabs/player_common")!.ParamCalls[4].Components["health"].ServerOnly);
        Assert.Equal(new[] { "talker" }, loaded.FindFunction("M:prefabs/player_common")!.ParamCalls[3].Components.Keys);
        Assert.Single(loaded.FindFunction("M:prefabs/player_common")!.Prefabs);
        Assert.Contains("sanity", loaded.FindPlayer()!.Components.Keys);
        Assert.Equal(3, loaded.EngineMethodsOf("AnimState")["SetBank"].Uses);
        Assert.Contains("SPEAR", loaded.FindStrings()!.Children["NAMES"].Children.Keys);
        Assert.Equal(new[] { "prefab", "fn" }, loaded.AllModEnvironment()["AddPrefabPostInit"]);
        Assert.Null(loaded.AllModEnvironment()["GLOBAL"]);
        Assert.Equal(DstTypeRef.Class("M:components/health"), loaded.FindModuleExport("components/health"));
        Assert.Contains("player", loaded.AllTags());
        Assert.Equal(index.FindPrefabLocation("beefalo"), loaded.FindPrefabLocation("beefalo"));
        Assert.Equal(index.FindPrefabLocation("wilson"), loaded.FindPrefabLocation("wilson"));
        Assert.NotNull(loaded.FindPrefabLocation("beefalo"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A39_Load_RefusesAnotherFormatVersion_AndARebuildFindsPrefabLocations(int format)
    {
        Assert.Equal(2, DstApiIndex.FormatVersion);
        string path = Path.Combine(_dir, "old.json");
        File.WriteAllText(path, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{{\"format\":{format}}}"));
        Assert.Throws<InvalidDataException>(() => DstApiIndexJson.Load(path));
        Assert.NotNull(DstIndexBuilder.Build(DstMiniCorpus.Files).FindPrefabLocation("beefalo"));
    }

    [Fact]
    public void Load_RefusesATruncatedFile()
    {
        var index = DstIndexBuilder.Build(DstMiniCorpus.Files);
        string path = Path.Combine(_dir, "cut.json");
        DstApiIndexJson.Save(index, path);
        byte[] bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
        Assert.ThrowsAny<JsonException>(() => DstApiIndexJson.Load(path));
    }

    [Theory]
    [InlineData("\\[\"[^\"]*\",\"[^\"]*\",(?:true|false)\\]", "[\"x\"]")]
    [InlineData("\"\\d+\":\\{\"c\":", "\"99999999999\":{\"c\":")]
    [InlineData("\"\\d+\":\\{\"c\":", "\"four\":{\"c\":")]
    public void Load_ReportsDamagedContentAsInvalidData(string pattern, string replacement)
    {
        string path = Path.Combine(_dir, "damaged.json");
        DstApiIndexJson.Save(DstIndexBuilder.Build(DstMiniCorpus.Files), path);
        string text = File.ReadAllText(path);
        var regex = new System.Text.RegularExpressions.Regex(pattern);
        Assert.Matches(regex, text);
        File.WriteAllText(path, regex.Replace(text, replacement, 1));
        Assert.Throws<InvalidDataException>(() => DstApiIndexJson.Load(path));
    }
}
