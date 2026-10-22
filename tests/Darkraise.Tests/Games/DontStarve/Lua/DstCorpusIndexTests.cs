namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Games.DontStarve.Lua;

/// <summary>
/// Builds the index from the configured install's scripts.zip and checks the shapes the editor's acceptance statements
/// depend on: the player entity as common_postinit and master_postinit see it, beefalo, Health and AnimState. Runs only
/// when DARKRAISE_DST_INSTALL is set; the report goes to %TEMP%\dst-corpus-index.txt.
/// </summary>
public class DstCorpusIndexTests(ITestOutputHelper output)
{
    private static string Describe(EntityShape shape) =>
        string.Join(", ", shape.Components.Select(c => c.Key + (c.Value.ServerOnly ? "*" : "") + "<" + c.Value.Origin));

    [Fact]
    public void TheRealCorpusYieldsThePlayerBeefaloHealthAndAnimState()
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_DST_INSTALL") is not { Length: > 0 } install)
            return;
        var source = DstScriptSource.Find(install);
        Assert.NotNull(source);
        long before = GC.GetTotalMemory(forceFullCollection: true);
        var clock = Stopwatch.StartNew();
        var index = DstIndexBuilder.Build(source.ReadAll());
        clock.Stop();
        long after = GC.GetTotalMemory(forceFullCollection: true);
        GC.KeepAlive(index);

        var factory = index.FindFunction("M:prefabs/player_common");
        var report = new StringBuilder();
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"buildMs={clock.ElapsedMilliseconds} files={index.FileCount} errorFiles={index.ErrorFileCount} indexMB={(after - before) / (1024.0 * 1024.0):0.0}"
        );
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"components={index.Components.Count} prefabs={index.Prefabs.Count} functions={index.Functions.Count} globals={index.Globals.Count}"
        );
        if (factory is not null)
        {
            report.AppendLine(
                "common_postinit sees: " + (factory.ParamCalls.TryGetValue(3, out var c) ? Describe(c) : "(no call)")
            );
            report.AppendLine(
                "master_postinit sees: " + (factory.ParamCalls.TryGetValue(4, out var m) ? Describe(m) : "(no call)")
            );
        }
        if (index.FindPrefab("beefalo") is { } beefaloShape)
            report.AppendLine("beefalo: " + Describe(beefaloShape));
        report.AppendLine(
            "AnimState: "
                + string.Join(
                    ", ",
                    index
                        .EngineMethodsOf("AnimState")
                        .OrderByDescending(p => p.Value.Uses)
                        .Take(12)
                        .Select(p => p.Key + "×" + p.Value.Uses.ToString(CultureInfo.InvariantCulture))
                )
        );
        output.WriteLine(report.ToString());
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "dst-corpus-index.txt"), report.ToString());

        Assert.NotNull(factory);
        var common = factory.ParamCalls[3];
        var master = factory.ParamCalls[4];
        Assert.DoesNotContain("health", common.Components.Keys);
        foreach (string name in new[] { "health", "hunger", "sanity", "combat" })
        {
            Assert.True(master.Components.ContainsKey(name), $"master_postinit lacks {name}");
            Assert.True(master.Components[name].ServerOnly, $"{name} is not marked server only");
        }
        var beefalo = index.FindPrefab("beefalo");
        Assert.NotNull(beefalo);
        Assert.Contains("domesticatable", beefalo.Components.Keys);
        Assert.Contains("rideable", beefalo.Components.Keys);
        var health = index.FindComponent("health");
        Assert.NotNull(health);
        Assert.Equal("components/health.lua", health.File);
        Assert.Equal(new[] { "amount" }, health.Methods["SetMaxHealth"].Parameters);
        Assert.Contains("DoDelta", health.Methods.Keys);
        var animState = index.EngineMethodsOf("AnimState");
        Assert.Contains("SetBank", animState.Keys);
        Assert.Contains("PlayAnimation", animState.Keys);
        Assert.True(index.FindClass("EntityScript")!.Methods.Count >= 100, "EntityScript has fewer than 100 methods");
        Assert.Contains("health", index.FindPrefab("wilson")!.Components.Keys);
    }
}
