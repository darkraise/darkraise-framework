using System.Text;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ModuleInfoExtraLanguagesTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"sr_modinfo_extra_{Guid.NewGuid():N}");

    public ModuleInfoExtraLanguagesTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private ModuleInfo Load(string content)
    {
        var path = Path.Combine(_tempDir, $"{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, content, Encoding.Unicode);
        return ModuleInfoLoader.FromFile(path);
    }

    private const string WithGerman = """
        Name=Mod
        Author=A
        Languages=Rus,Eng,Ger
        SmallDescription=ru
        SmallDescriptionEng=en
        SectionGer=Optimierungen
        SmallDescriptionGer=kurz
        FullDescriptionGer=eins
        FullDescriptionGer=zwei
        FullDescriptionGer=drei
        Compatibility=2.1
        SectionFooBar=x
        SectionRus=y
        """;

    [Fact]
    public void Load_RoutesSuffixedKeysIntoExtraLanguages()
    {
        var info = Load(WithGerman);

        var entry = Assert.Single(info.ExtraLanguages);
        Assert.Equal("Ger", entry.Key);
        Assert.Equal("Optimierungen", entry.Value.Section);
        Assert.Equal("kurz", entry.Value.SmallDescription);
        Assert.Equal(new[] { "eins", "zwei", "drei" }, entry.Value.FullDescription);
    }

    [Fact]
    public void Load_KeepsEveryOtherUnknownKeyInAdditionalData()
    {
        var info = Load(WithGerman);

        Assert.Equal("2.1", info.AdditionalData["Compatibility"]);
        Assert.Equal("x", info.AdditionalData["SectionFooBar"]);
        Assert.Equal("y", info.AdditionalData["SectionRus"]);
        Assert.False(info.ExtraLanguages.ContainsKey("Rus"));
    }

    [Fact]
    public void RoundTrip_WritesTheGermanBlockAfterEnglish_AndReloadsIt()
    {
        var nl = Environment.NewLine;
        var text = Load(WithGerman).ToString();

        Assert.EndsWith(
            $"SmallDescriptionEng=en{nl}{nl}SectionGer=Optimierungen{nl}SmallDescriptionGer=kurz{nl}"
                + $"FullDescriptionGer=eins{nl}FullDescriptionGer=zwei{nl}FullDescriptionGer=drei{nl}",
            text
        );
        var german = Load(text).ExtraLanguages["Ger"];
        Assert.Equal(new[] { "eins", "zwei", "drei" }, german.FullDescription);
    }

    [Fact]
    public void Write_KeepsInsertionOrder_AndSkipsEmptyLanguages()
    {
        var info = new ModuleInfo("fixture") { Name = "M", Languages = "Rus,Eng,Ger,Ita,Fra" };
        info.ExtraLanguages.Add("Ger", new ModuleInfoLanguage { SmallDescription = "g" });
        info.ExtraLanguages.Add("Ita", new ModuleInfoLanguage());
        info.ExtraLanguages.Add("Fra", new ModuleInfoLanguage { SmallDescription = "f" });

        var text = info.ToString();

        // Both present first: IndexOf's -1 for a missing Ger line would otherwise pass the order check.
        Assert.Contains("SmallDescriptionGer=g", text);
        Assert.Contains("SmallDescriptionFra=f", text);
        Assert.True(
            text.IndexOf("SmallDescriptionGer=g", StringComparison.Ordinal)
                < text.IndexOf("SmallDescriptionFra=f", StringComparison.Ordinal)
        );
        Assert.DoesNotContain("DescriptionIta", text);
        Assert.DoesNotContain("SectionIta", text);
    }

    [Fact]
    public void RoundTrip_KeepsAWhitespaceOnlyValue()
    {
        var info = new ModuleInfo("fixture") { Name = "M" };
        info.ExtraLanguages.Add("Ger", new ModuleInfoLanguage { Section = " " });

        var reloaded = Load(info.ToString());

        Assert.Equal(" ", reloaded.ExtraLanguages["Ger"].Section);
    }

    [Fact]
    public void Write_WithoutExtras_MatchesTheExistingLayoutFieldByField()
    {
        // Synthetic: every optional part of the existing writer at once — empty and filled values, the
        // English block, NoNormalResources and an AdditionalData key — pinned line by line.
        var info = new ModuleInfo("fixture")
        {
            Name = "N",
            Author = "A",
            Dependence = "Base",
            Priority = -1,
            Languages = "Rus",
            FullDescription = ["", "two"],
            SmallDescriptionEng = "en",
            FullDescriptionEng = ["e1"],
            NoNormalResources = 1,
        };
        info.AdditionalData["Compatibility"] = "2.1";

        string[] expected =
        [
            "Name=N",
            "Author=A",
            "Conflict=",
            "Dependence=Base",
            "Priority=",
            "Section=",
            "Languages=Rus",
            "NoNormalResources=1",
            "Compatibility=2.1",
            "",
            "SmallDescription=",
            "FullDescription=",
            "FullDescription=two",
            "",
            "SmallDescriptionEng=en",
            "FullDescriptionEng=e1",
        ];
        Assert.Equal(string.Join(Environment.NewLine, expected) + Environment.NewLine, info.ToString());
    }

    [Fact]
    public void Write_WithoutExtras_IsUnchanged()
    {
        // The base game's German translation mod, verbatim: no extra-language keys, so its output must
        // be exactly what the writer produced before extra languages existed.
        var info = Load(
            """
            Name=Deutsch Modifikation
            Author=Johannes S.
            Conflict=ShuQuest,PBEngine,PBFirstPerson,PBNewMaps,PBNewSky,Spanish
            Dependence=
            Priority=5
            Section=Твики
            SectionEng=Tweaks
            Languages=Rus,Eng
            SmallDescription=Ein Sprachmodifikation um mit deutscher Sprache spielen zu können <color=0,132,15>(legal)</color>
            FullDescription=Ein Sprachmodifikation um mit deutscher Sprache spielen zu können. Version 1.001
            FullDescription=<clr><clrEnd>
            FullDescription=<color=0,132,15>Steam Version mit aktiven Achievements.</color>
            """
        );

        string[] expected =
        [
            "Name=Deutsch Modifikation",
            "Author=Johannes S.",
            "Conflict=ShuQuest,PBEngine,PBFirstPerson,PBNewMaps,PBNewSky,Spanish",
            "Dependence=",
            "Priority=5",
            "Section=Твики",
            "SectionEng=Tweaks",
            "Languages=Rus,Eng",
            "",
            "SmallDescription=Ein Sprachmodifikation um mit deutscher Sprache spielen zu können <color=0,132,15>(legal)</color>",
            "FullDescription=Ein Sprachmodifikation um mit deutscher Sprache spielen zu können. Version 1.001",
            "FullDescription=<clr><clrEnd>",
            "FullDescription=<color=0,132,15>Steam Version mit aktiven Achievements.</color>",
            "",
        ];
        Assert.Equal(string.Join(Environment.NewLine, expected) + Environment.NewLine, info.ToString());
    }
}
