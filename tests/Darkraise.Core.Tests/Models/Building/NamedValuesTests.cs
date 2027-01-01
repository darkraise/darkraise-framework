using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Polygons;
using Darkraise.Tests.Models.Painting;
using Darkraise.Tests.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Building;

/// <summary>The values a file names, worked out before its reader looks at it.</summary>
public sealed class NamedValuesTests
{
    private const long Room = 1024 * 1024;

    [Theory]
    [InlineData("=wide", "0.2")]
    [InlineData("=-wide", "-0.2")]
    [InlineData("=wide/2", "0.1")]
    [InlineData("= wide * 3 ", "0.6")]
    [InlineData("=0.1+wide", "0.3")]
    [InlineData("=1-2-3", "-4")]
    [InlineData("=12/3/2", "2")]
    [InlineData("=1+2*3", "7")]
    [InlineData("=(1+2)*3", "9")]
    [InlineData("=-(1+2)*-3", "9")]
    [InlineData("=--4", "4")]
    [InlineData("=+4-+1", "3")]
    [InlineData("=1/3*3", "1")]
    [InlineData("=third*3", "1")]
    [InlineData("=.5+1.5e1", "15.5")]
    [InlineData("=5e-1", "0.5")]
    [InlineData("=0*-1", "0")]
    [InlineData("=-nothing", "0")]
    [InlineData("=long", "0.12345678901234568")]
    [InlineData("=-long", "-0.12345678901234568")]
    [InlineData("=tint", "\"#AA5533\"")]
    [InlineData("=other", "\"#AA5533\"")]
    [InlineData("=half", "0.1")]
    [InlineData("=seed", "1")]
    [InlineData("wide", "\"wide\"")]
    [InlineData("", "\"\"")]
    public void AText_ThatBeginsWithTheSign_IsWorkedOut(string text, string becomes)
    {
        const string Named = """
            "named": { "wide": 0.2, "tint": "#AA5533", "half": "=wide/2", "third": "=1/3", "nothing": 0,
                       "long": 0.12345678901234568, "other": "=tint" }
            """;

        Assert.Equal($$"""{"a":[{{becomes}}]}""", Opened($$"""{ {{Named}}, "a": ["{{text}}"] }"""));
    }

    [Fact]
    public void AKey_ThatBeginsWithTheSign_BecomesTheNumberItComesOutAs()
    {
        const string File = """
            { "named": { "top": 100 }, "rows": { "=top+12": ["=top"], "=top/3": 1, "=-top": 2, "top": 3, "7": 4 } }
            """;

        Assert.Equal("""{"rows":{"112":[100],"33.333333":1,"-100":2,"top":3,"7":4}}""", Opened(File));
    }

    [Fact]
    public void TheRestOfAFile_StaysAsItWasTyped()
    {
        const string File =
            """{"b":[1.50,-0,1e3,[true,false,null]],"named":{},"text":"é + \u003d \u0022 😀","deep":{"a":[],"c":{}},"last":[1,"x",{}]}""";
        const string Rest =
            """{"b":[1.50,-0,1e3,[true,false,null]],"text":"é + = \" 😀","deep":{"a":[],"c":{}},"last":[1,"x",{}]}""";

        using JsonDocument made = JsonDocument.Parse(Opened(File));
        using JsonDocument typed = JsonDocument.Parse(Rest);
        Assert.True(JsonElement.DeepEquals(typed.RootElement, made.RootElement), made.RootElement.GetRawText());
        Assert.StartsWith("""{"b":[1.50,-0,1e3,[""", made.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1", "named: an object { } is expected here")]
    [InlineData("""{ "a": true }""", "named.a: a number or a text is expected here")]
    [InlineData("""{ "a": [1] }""", "named.a: a number or a text is expected here")]
    [InlineData("""{ "a b": 1 }""", "named.a b: a name has 1 to 40 letters a to z, digits and _, and begins with no digit")]
    [InlineData("""{ "2a": 1 }""", "named.2a: a name has")]
    [InlineData("""{ "": 1 }""", "named.: a name has")]
    [InlineData("""{ "é": 1 }""", "named.é: a name has")]
    [InlineData("""{ "any": 1 }""", "named.any: 'any' is the word for chance")]
    [InlineData("""{ "a": 1e30 }""", "named.a: 1e30 is out of range")]
    [InlineData("""{ "seed": 1.5 }""", "named.seed: a whole number is expected here")]
    [InlineData("""{ "seed": -1 }""", "named.seed: -1 is out of range, allowed is 0 to 1000000")]
    [InlineData("""{ "seed": "=1" }""", "named.seed: a number is expected here")]
    [InlineData("""{ "a": "=b", "b": 1 }""", "named.a: 'b' comes later in 'named' or is the entry itself")]
    [InlineData("""{ "a": "=a" }""", "named.a: 'a' comes later in 'named' or is the entry itself")]
    [InlineData("""{ "a": "=any(1)" }""", "named.a: ',' is expected")]
    [InlineData("""{ "a": "=any" }""", "named.a: '(' is expected")]
    [InlineData("""{ "wide": 1, "a": "=wde" }""", "named.a: there is no name 'wde'; the nearest is 'wide'")]
    public void AWrongName_IsRefusedAtItsPlace(string named, string says) => Refuses($$"""{ "named": {{named}} }""", says);

    [Theory]
    [InlineData("=1/0", "it divides by 0")]
    [InlineData("=1/(wide-wide)", "it divides by 0")]
    [InlineData("=wied", "there is no name 'wied'; the nearest is 'wide'")]
    [InlineData("=tint*2", "'tint' is a text")]
    [InlineData("=(tint)", "'tint' is a text")]
    [InlineData("=1e300*1e300", "comes out too large")]
    [InlineData("=1e999", "comes out too large")]
    // Past the largest number only once it is written to 15 digits.
    [InlineData("=1.7976931348623157e308*1", "comes out too large")]
    [InlineData("=", "it ends where a number or a name is expected")]
    [InlineData("=1+", "it ends where a number or a name is expected")]
    [InlineData("=(1", "')' is expected, and it ends")]
    [InlineData("=1)", "')' cannot stand here")]
    [InlineData("=1 2", "'2' cannot stand here")]
    [InlineData("=2wide", "'w' cannot stand here")]
    [InlineData("=1.2.3", "'.' cannot stand here")]
    [InlineData("=.", "'.' cannot stand here")]
    [InlineData("=wide^2", "'^' cannot stand here")]
    [InlineData("=sin(2)", "there is no name 'sin'")]
    [InlineData("=any(1, 2)", "'any' stands in 'named' alone")]
    public void AWrongSum_IsRefusedAtItsPlace(string sum, string says)
    {
        string named = """ "named": { "wide": 0.2, "tint": "#AA5533" } """;

        Refuses($$"""{ {{named}}, "a": [0, { "b": "{{sum}}" }] }""", "a[1].b: ", says);
    }

    [Fact]
    public void AWrongKey_IsRefusedAtItsPlace()
    {
        Refuses("""{ "named": { "t": "x" }, "a": { "=t": 1 } }""", "a.=t: ", "the key has to come out as a number");
        Refuses("""{ "named": { "t": 5 }, "a": { "=u": 1 } }""", "a.=u: ", "there is no name 'u'");
        Refuses(
            """{ "named": { "t": 5 }, "a": { "=t": 1, "5": 2 } }""",
            "a.5: ",
            "this key is there twice: a sum comes out as 5"
        );
        Refuses("""{ "named": { "t": 5 }, "a": { "=t+1": 1, "=6": 2 } }""", "a.=6: ", "this key is there twice");
    }

    [Fact]
    public void TheLimits_AreHeldToTheLast()
    {
        string many = string.Join(", ", Enumerable.Range(0, 256).Select(i => $"\"n{i}\": {i}"));
        Assert.Equal("""{"a":255}""", Opened($$"""{ "named": { {{many}} }, "a": "=n255" }"""));
        Refuses($$"""{ "named": { {{many}}, "more": 1 } }""", "named: ", "257 names, allowed are 256");

        string longest = new('n', 40);
        Assert.Equal("""{"a":1}""", Opened($$"""{ "named": { "{{longest}}": 1 }, "a": "={{longest}}" }"""));
        Refuses($$"""{ "named": { "{{longest}}n": 1 } }""", "named.", "a name has 1 to 40 letters");

        string sum = "=" + new string('+', 198) + "1";
        Assert.Equal("""{"a":1}""", Opened($$"""{ "named": {}, "a": "{{sum}}" }"""));
        Refuses($$"""{ "named": {}, "a": "{{sum}}1" }""", "a: ", "201 characters, allowed are 200");

        string text = new('t', 200);
        Assert.Equal($$"""{"a":"{{text}}"}""", Opened($$"""{ "named": { "t": "{{text}}" }, "a": "=t" }"""));
        Refuses($$"""{ "named": { "t": "{{text}}t" } }""", "named.t: ", "201 characters, allowed are 200");

        string deep = new string('(', 16) + "1" + new string(')', 16);
        Assert.Equal("""{"a":1}""", Opened($$"""{ "named": {}, "a": "={{deep}}" }"""));
        Refuses($$"""{ "named": {}, "a": "=({{deep}})" }""", "a: ", "more than 16 brackets");
    }

    [Fact]
    public void WhatComesOut_MayNotPassTheLimitOfTheFile()
    {
        string names = string.Join(",", Enumerable.Repeat("\"=t\"", 1000));
        string file = $$"""{ "named": { "t": "{{new string('t', 200)}}" }, "a": [{{names}}] }""";

        var error = Assert.Throws<ModelLimitExceededException>(() => Opened(file, most: 100_000));

        Assert.Contains("more than 100000 bytes", error.Message, StringComparison.Ordinal);
        Assert.StartsWith("a[4", error.Message, StringComparison.Ordinal);
        Assert.True(Opened(file).Length > 200_000);
    }

    // Worked out by another program (SplitMix64 from the FNV-1a of the seed's four bytes and the name): they may never change.
    [Theory]
    [InlineData(1, "wide", "0.733396576865781", "0.896397384010475")]
    [InlineData(1, "high", "0.0511544475665805", "0.750958516213952")]
    [InlineData(2, "wide", "0.135285160135026", "0.438001715824361")]
    [InlineData(2, "high", "0.868315652771747", "0.328437190107176")]
    public void ADraw_IsTheSameForASeedAndAName(int seed, string name, string first, string second)
    {
        string one = $$"""{ "named": { "seed": {{seed}}, "{{name}}": "=any(0, 1)" }, "a": "={{name}}" }""";
        string two = $$"""{ "named": { "seed": {{seed}}, "{{name}}": "=any(0, 1)*0+any(0, 1)" }, "a": "={{name}}" }""";

        Assert.Equal($$"""{"a":{{first}}}""", Opened(one));
        Assert.Equal($$"""{"a":{{second}}}""", Opened(two));
    }

    [Fact]
    public void ADraw_LiesBetweenItsTwo_AndNoOtherNameMovesIt()
    {
        var drawn = new HashSet<double>();
        for (int seed = 0; seed < 200; seed++)
        {
            double value = Draw($$""" "seed": {{seed}}, "wide": "=any(0.9, 1.1)" """);
            Assert.InRange(value, 0.9, 1.1);
            Assert.True(drawn.Add(value));
            Assert.Equal(value, Draw($$""" "high": "=any(0, 5)", "wide": "=any(0.9, 1.1)", "low": 1, "seed": {{seed}} """));
        }
        Assert.True(drawn.Min() < 0.91 && drawn.Max() > 1.09);
        Assert.Equal(Draw(""" "seed": 1, "wide": "=any(3, 4)" """), Draw(""" "wide": "=any(3, 4)" """));
        Assert.Equal(2, Draw(""" "wide": "=any(2, 2)" """));

        static double Draw(string named)
        {
            using JsonDocument made = JsonDocument.Parse(Opened($$"""{ "named": { {{named}} }, "a": "=wide" }"""));
            return made.RootElement.GetProperty("a").GetDouble();
        }
    }

    [Theory]
    [InlineData("""{ "a": "=seed" }""", false)]
    [InlineData("""{ "named": {}, "a": 1 }""", false)]
    [InlineData("""{ "named": { "seed": 4, "wide": "=2*3" }, "a": "=wide" }""", false)]
    [InlineData("""{ "named": {}, "a": "=seed" }""", true)]
    [InlineData("""{ "named": { "b": "=seed+1" }, "a": 1 }""", true)]
    [InlineData("""{ "named": {}, "a": { "=seed": 1 } }""", true)]
    [InlineData("""{ "named": { "b": "=any(1, 2)" }, "a": 1 }""", true)]
    public void AFile_SaysWhetherItsSeedDoesAnything(string file, bool uses)
    {
        (JsonDocument document, bool usesSeed) = NamedValues.Parse(Encoding.UTF8.GetBytes(file), 8, Room, null, default);
        document.Dispose();

        Assert.Equal(uses, usesSeed);
    }

    [Fact]
    public void AFileWithoutNames_IsPassedOnAsTheSameBytes()
    {
        byte[] file = Encoding.UTF8.GetBytes($$"""{ "a": "=wide", "b": "{{new string('A', 8_000_000)}}" }""");

        // The parser rents its table from a pool: once before, so that only what is taken beside it counts.
        JsonDocument.Parse(file).Dispose();
        long before = GC.GetAllocatedBytesForCurrentThread();
        (JsonDocument document, _) = NamedValues.Parse(file, 8, file.Length, null, default);
        long taken = GC.GetAllocatedBytesForCurrentThread() - before;

        using (document)
        {
            Assert.True(JsonMarshal.GetRawUtf8Value(document.RootElement).Overlaps(file));
            Assert.Equal("=wide", document.RootElement.GetProperty("a").GetString());
        }
        Assert.True(taken < 1_000_000, $"{taken} bytes");
    }

    [Fact]
    public void AListWithATextInIt_TakesNoMoreForItsPlaces()
    {
        const int Deep = 30;
        var file = new StringBuilder("""{ "named": {}, """);
        for (int i = 0; i < Deep; i++)
            file.Append('"').Append('a', 40).Append("\": {");
        file.Append("\"list\": [").Insert(file.Length, "0,", 50_000).Append("\"\"]").Append('}', Deep + 1);
        byte[] bytes = Encoding.UTF8.GetBytes(file.ToString());

        long before = GC.GetAllocatedBytesForCurrentThread();
        (JsonDocument document, _) = NamedValues.Parse(bytes, 64, Room, null, default);
        long taken = GC.GetAllocatedBytesForCurrentThread() - before;
        document.Dispose();

        // Its places alone, had each entry one, are 60 MB.
        Assert.True(taken < 25_000_000, $"{taken} bytes");
    }

    [Fact]
    public void TheViewsOfAPartsFile_AreReadWithItsNames()
    {
        byte[] picture = SeenFigure.Plain().Png();
        const string Views =
            """{ "metresPerDot": 0.01, "groundRow": "=ground", "front": { "picture": "=what", "centre": "=ground/2" } }""";

        ReferenceSet named = Read($$"""{ "dlender": 1, "named": { "ground": 200, "what": "a.png" }, "views": {{Views}} }""");
        ReferenceSet typed = Read(
            Views
                .Replace("\"=ground\"", "200", StringComparison.Ordinal)
                .Replace("\"=ground/2\"", "100", StringComparison.Ordinal)
                .Replace("=what", "a.png", StringComparison.Ordinal)
        );

        Assert.Equal(typed.GroundRow, named.GroundRow);
        // In a file of views alone it is a view, as every other key.
        ReferenceSet view = Read(
            """{ "metresPerDot": 0.01, "groundRow": 200, "front": { "picture": "a.png", "centre": 100 }, "named": { "picture": "a.png", "centre": 100, "turn": 45 } }"""
        );
        Assert.Equal(["front", "named"], view.Views.Select(one => one.Name));

        ReferenceSet Read(string file) =>
            ReferenceSet.Read(
                Encoding.UTF8.GetBytes(file),
                name => name == "a.png" ? ByteSource.FromMemory(picture) : throw new FileNotFoundException(name)
            );
    }

    [Theory]
    [InlineData("wide", "0.5", """{"a":[0.5,0.25,"red"]}""")]
    [InlineData("wide", "=1+2", """{"a":[3,1.5,"red"]}""")]
    [InlineData("half", "7", """{"a":[0.2,7,"red"]}""")]
    [InlineData("tint", "blue", """{"a":[0.2,0.1,"blue"]}""")]
    [InlineData("tint", "12", """{"a":[0.2,0.1,"12"]}""")]
    [InlineData("seed", "12", """{"a":[0.2,0.1,"red"]}""")]
    public void AValueThatIsSet_TakesThePlaceOfTheOneInTheFile(string name, string value, string becomes)
    {
        const string File = """
            { "named": { "wide": 0.2, "half": "=wide/2", "tint": "red" }, "a": ["=wide", "=half", "=tint"] }
            """;

        Assert.Equal(becomes, Opened(File, new() { [name] = value }));
    }

    [Theory]
    [InlineData("wied", "1", "named: there is no name 'wied' to set; the nearest is 'wide'")]
    [InlineData("wide", "0,3", "named.wide: '0,3' is no number")]
    [InlineData("wide", "NaN", "named.wide: 'NaN' is no number")]
    [InlineData("wide", "=b", "named.wide: there is no name 'b'")]
    [InlineData("seed", "x", "named.seed: a whole number from 0 to 1000000 is expected here, not 'x'")]
    [InlineData("seed", "1000001", "named.seed: a whole number")]
    public void AWrongValueThatIsSet_IsRefused(string name, string value, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() =>
            Opened("""{ "named": { "wide": 0.2 } }""", new() { [name] = value })
        );

        Assert.StartsWith(says, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASeedThatIsSet_IsDrawnFrom_AlsoWhenTheFileNamesNone()
    {
        const string File = """{ "named": { "wide": "=any(0, 1)" }, "a": ["=wide", "=seed"] }""";

        Assert.Equal("""{"a":[0.135285160135026,2]}""", Opened(File, new() { ["seed"] = "2" }));
        Assert.Equal("""{ "a": 1 }""", Opened("""{ "a": 1 }""", new() { ["seed"] = "2" }));
        var error = Assert.Throws<MalformedFileException>(() => Opened("""{ "a": 1 }""", new() { ["wide"] = "2" }));
        Assert.Equal("the file has no 'named', so there is no 'wide' to set", error.Message);
    }

    [Fact]
    public void AFigureWithNames_IsTheOneTypedOut_InItsNumbersToo()
    {
        const string Rest = """
            "dlender": 1, "name": "pillar", "views": { "metresPerDot": 0.01, "groundRow": 200 }, "paint": { "sheet": 512 },
            "rig": { "hips": { "from": [0, 0, 150], "to": [0, 0, 100] } }
            """;
        const string Named = """
            "named": { "wide": 20, "top": 100, "deep": "=wide*0.7", "cloth": "#5A78B8", "seed": 5 },
            "colours": { "cloth": "=cloth" }, "parts": [
              { "name": "a", "shape": "loft", "colour": "cloth", "bones": "hips", "steps": "=wide/4",
                "paint": [{ "kind": "ramp", "colour": "=cloth", "rows": { "=top": 0, "200": 1 } }],
                "rows": { "=top": ["=-wide", "=wide", "=-deep", "=deep"], "=top+50": ["=-wide/2", "=wide/2", -5, 5], "200": [-20, 20, -14, 14] },
                "modifiers": [{ "kind": "folds", "every": "=wide", "run": [1, 0, 0], "depth": 1, "seed": "=seed" }] }]
            """;
        const string Typed = """
            "colours": { "cloth": "#5A78B8" }, "parts": [
              { "name": "a", "shape": "loft", "colour": "cloth", "bones": "hips", "steps": 5,
                "paint": [{ "kind": "ramp", "colour": "#5A78B8", "rows": { "100": 0, "200": 1 } }],
                "rows": { "100": [-20, 20, -14, 14], "150": [-10, 10, -5, 5], "200": [-20, 20, -14, 14] },
                "modifiers": [{ "kind": "folds", "every": 20, "run": [1, 0, 0], "depth": 1, "seed": 5 }] }]
            """;

        FigureFile named = Figures.Read($"{{ {Rest}, {Named} }}");
        FigureFile typed = Figures.Read($"{{ {Rest}, {Typed} }}");

        Assert.Equal(FigureBuilder.Build(typed).Glb(), FigureBuilder.Build(named).Glb());
        Assert.Equal(
            (typed.Numbers, typed.PaintNumbers, typed.RigNumbers),
            (named.Numbers, named.PaintNumbers, named.RigNumbers)
        );
        Assert.True(typed.Numbers > 0 && typed.PaintNumbers > 0 && typed.RigNumbers > 0);
        Assert.True(named.UsesSeed);
        Assert.False(typed.UsesSeed);
    }

    [Fact]
    public void AMeshWithNames_IsTheOneTypedOut()
    {
        const string Named = """
            "version": 1, "named": { "wide": 1, "tint": 0.25, "what": "a" }, "points": [0,0,0, "=wide",0,0, "=wide","=wide","=wide/2"],
            "sizes": [3], "corners": [0,1,2], "materials": [{ "name": "=what", "colour": ["=tint", "=tint*2", 1] }],
            "steps": [{ "do": "turn", "degrees": "=wide*90" }]
            """;
        string typed = Named
            .Replace(""" "named": { "wide": 1, "tint": 0.25, "what": "a" },""", "", StringComparison.Ordinal)
            .Replace("\"=wide/2\"", "0.5", StringComparison.Ordinal)
            .Replace("\"=wide*90\"", "90", StringComparison.Ordinal)
            .Replace("\"=wide\"", "1", StringComparison.Ordinal)
            .Replace("\"=tint*2\"", "0.5", StringComparison.Ordinal)
            .Replace("\"=tint\"", "0.25", StringComparison.Ordinal)
            .Replace("\"=what\"", "\"a\"", StringComparison.Ordinal);

        Assert.DoesNotContain("=", typed, StringComparison.Ordinal);
        Assert.Equal(Write(Read(typed)), Write(Read(Named)));
        Assert.False(Read(Named).UsesSeed);
    }

    [Fact]
    public void AReadersRefusal_NamesThePlaceAndTheNumberThatCameOut()
    {
        string named = Triangle.Replace("[0,1,2]", "[0,1,\"=last+1\"]", StringComparison.Ordinal);

        var error = Assert.Throws<MalformedFileException>(() => Read(named + """, "named": { "last": 2 } """));

        Assert.StartsWith("corners", error.Message, StringComparison.Ordinal);
        error = Assert.Throws<MalformedFileException>(() =>
            Figures.Read($$"""{ "dlender": "=one*2", "named": { "one": 1 }, {{Figures.Views}}, "parts": [] }""")
        );
        Assert.Equal("dlender: 2 is out of range, allowed is 1 to 1", error.Message);
    }

    [Fact]
    public void BothReaders_TakeWhatIsSet()
    {
        using var folder = new TemporaryFolder();
        folder.Write(
            "a.json",
            "{" + Triangle.Replace("1,0,0", "\"=wide\",0,0", StringComparison.Ordinal) + """, "named": { "wide": 1 } }"""
        );
        folder.Write(
            "b.json",
            $$"""{ "dlender": 1, "named": { "who": "ann" }, "name": "=who", {{Figures.Views}}, "parts": [{{Part}}] }"""
        );

        var mesh = PolygonMeshFile.Read(
            folder.Path("a.json"),
            new Dictionary<string, AnimateStep>(),
            new Dictionary<string, string> { ["wide"] = "3" }
        );
        var set = new Dictionary<string, string> { ["who"] = "bob" };

        Assert.Equal(3, mesh.Mesh.Points.Span[1].X);
        Assert.Equal(
            "bob",
            FigureFile.Read(File.ReadAllBytes(folder.Path("b.json")), _ => ByteSource.FromMemory(default), set).Name
        );
        Assert.Equal("ann", FigureFile.Read(folder.Path("b.json")).Name);
    }

    [Fact]
    public void TheExamplesOfThePages_AreRead()
    {
        string example = NamedValues.Page.Example;
        FigureFile figure = Figures.Read($$"""{ "dlender": 1, {{Figures.Views}}, {{example}} }""");
        PolygonMeshFile mesh = PolygonMeshFile.Read(Encoding.UTF8.GetBytes(PolygonFormat.NamedExample));

        Assert.Contains(example, FigureFormat.Page("named"), StringComparison.Ordinal);
        Assert.Contains(PolygonFormat.NamedExample, PolygonFormat.PageOf("named"), StringComparison.Ordinal);
        Assert.Single(FigureBuilder.Build(figure).Parts);
        Assert.True(figure.UsesSeed);
        Assert.True(mesh.UsesSeed);
    }

    private const string Part = """{ "name": "a", "shape": "tube", "path": [[0, 0, 10, 5], [0, 0, 50, 5]] }""";

    private static string Opened(string file, Dictionary<string, string>? set = null, long most = Room)
    {
        (JsonDocument document, _) = NamedValues.Parse(Encoding.UTF8.GetBytes(file), 8, most, set, default);
        using (document)
            return document.RootElement.GetRawText();
    }

    private static void Refuses(string file, params string[] says)
    {
        var error = Assert.Throws<MalformedFileException>(() => Opened(file));

        Assert.StartsWith(says[0], error.Message, StringComparison.Ordinal);
        Assert.Contains(says[^1], error.Message, StringComparison.Ordinal);
    }
}
