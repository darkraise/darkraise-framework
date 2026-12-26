using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models.Building;
using Darkraise.Tests.Models.Comparing;

namespace Darkraise.Tests.Models.Building;

public sealed class FigureFileTests
{
    private const string Tube = """ "name": "a", "shape": "tube", "path": [[0, 0, 10, 5], [0, 0, 50, 5]] """;

    [Theory]
    [InlineData("""{ "name": "a", "shape": "tube", "pth": [[0, 0, 10, 5], [0, 0, 50, 5]] }""", "parts[0].pth", "'path'")]
    [InlineData("""{ "name": "a", "shape": "tub", "path": [] }""", "parts[0].shape", "'tube'")]
    [InlineData("""{ "name": "a", "shape": "tube" }""", "parts[0]", "'path' is missing")]
    [InlineData("""{ "shape": "tube", "path": [[0, 0, 10, 5], [0, 0, 50, 5]] }""", "parts[0]", "'name' is missing")]
    [InlineData("""{ "name": "a", "shape": "tube", "path": [[0, 0, 10, 5], [0, 0, 5]] }""", "parts[0].path[1]", "3 entries")]
    [InlineData("""{ "name": "a", "shape": "tube", "path": [[0, 0, 10, -5], [0, 0, 50, 5]] }""", "parts[0].path[0][3]", "0 to")]
    [InlineData(
        """{ "name": "a", "shape": "tube", "columns": 7.5, "path": [[0, 0, 10, 5], [0, 0, 50, 5]] }""",
        "parts[0].columns",
        "whole"
    )]
    [InlineData("{ " + Tube + """, "colour": "sky" }""", "parts[0].colour", "'skin'")]
    [InlineData("{ " + Tube + """, "colour": "#12345" }""", "parts[0].colour", "#RRGGBB")]
    [InlineData(
        "{ " + Tube + """, "modifiers": [{ "kind": "thikness", "by": 2 }] }""",
        "parts[0].modifiers[0].kind",
        "'thickness'"
    )]
    [InlineData(
        "{ " + Tube + """, "modifiers": [{ "kind": "thickness", "by": 2 }] }""",
        "parts[0].modifiers[0]",
        "\"lids\": false"
    )]
    [InlineData("{ " + Tube + """, "modifiers": [{ "kind": "mirror" }] }""", "parts[0].modifiers[0]", "'name'")]
    [InlineData("{ " + Tube + "}, { " + Tube + "}", "parts[1].name", "'a'")]
    [InlineData(
        """{ "name": "a", "shape": "loft", "rows": { "x": [0, 1, 0, 1], "9": [0, 1, 0, 1] } }""",
        "parts[0].rows.x",
        "row"
    )]
    [InlineData("""{ "name": "a", "shape": "loft", "rows": { "9": [0, 1, 0, 1] } }""", "parts[0].rows", "two rows")]
    [InlineData(
        """{ "name": "a", "shape": "loft", "rows": { "9": [5, 1, 0, 1], "10": [0, 1, 0, 1] } }""",
        "parts[0].rows.9",
        "right"
    )]
    [InlineData(
        """{ "name": "a", "shape": "loft", "rows": { "9": [0, 1, 0, null], "10": [0, 1, 0, null] } }""",
        "parts[0].rows",
        "back"
    )]
    [InlineData(
        """{ "name": "a", "shape": "outlines", "lines": [[[0, 0, 0], [1, 0, 0]], [[0, 0, 0], [1, 0, 0], [2, 0, 0]]] }""",
        "parts[0].lines[1]",
        "as many"
    )]
    public void AWrongPart_IsNamedWithItsPlace(string part, string place, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() =>
            Figures.Read($$"""{ "dlender": 1, {{Figures.Views}}, "colours": { "skin": "#E8C09A" }, "parts": [ {{part}} ] }""")
        );

        Assert.StartsWith(place + ": ", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "parts": [] }""", "'dlender' is missing")]
    [InlineData("""{ "dlender": 2, "parts": [] }""", "dlender: ")]
    [InlineData("""{ "dlender": 1, "part": [] }""", "part: this key is not known; the nearest is 'parts'")]
    [InlineData("""{ "dlender": 1, "walk": {} }""", "walk: ")]
    [InlineData("""{ "dlender": 1, "views": { "metresPerDot": 0.01 }, "parts": [] }""", "views: 'groundRow' is missing")]
    [InlineData("""{ "dlender": 1, "parts": [""", "line 1: this is not valid JSON")]
    [InlineData("""{ "\ud800": 1, "dlender": 1 }""", "a key is not valid Unicode")]
    [InlineData("""{ "dlender": 1, "name": "\ud800", "views": {} }""", "name: the text is not valid Unicode")]
    public void AWrongFile_SaysWhat(string json, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() => Figures.Read(json));

        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    // Found by figure-read on 2026-12-27: the numbers of a part's bones were counted before their keys were read, and a key
    // of broken bytes ended the count in an InvalidOperationException.
    [Theory]
    [InlineData("""{ "?": 1, "to": "b" }""")]
    [InlineData("""{ "to": "b", "rows": { "?": 1 } }""")]
    public void AKeyOfBrokenBytesInABlend_IsRefusedAtItsPlace(string blend)
    {
        const string Part = """ "name": "a", "shape": "tube", "path": [[0, 0, 1, 1], [0, 0, 9, 1]] """;
        byte[] file = Encoding.ASCII.GetBytes(
            $$"""
            { "dlender": 1, {{Figures.Views}}, "rig": { "b": { "from": [0, 0, 1], "to": [0, 0, 9] } },
              "parts": [ { {{Part}}, "bones": ["b", {{blend}}] } ] }
            """
        );
        file[Array.IndexOf(file, (byte)'?')] = 0xE9;

        var error = Assert.Throws<MalformedFileException>(() =>
            FigureFile.Read(file, path => throw new FileNotFoundException(path))
        );

        Assert.StartsWith("parts[0].bones[1]", error.Message, StringComparison.Ordinal);
        Assert.Contains("not valid Unicode", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        """{ "name": "a", "shape": "loft", "rows": { "0": [0, 1, 0, 1], "0.00000000001": [0, 2, 0, 2], "9": [0, 1, 0, 1] } }""",
        "twice"
    )]
    [InlineData(
        """{ "name": "a", "shape": "loft", "top": { "0": 1, "0.00000000001": 2 }, "rows": { "0": [0, 1, 0, 1], "9": [0, 1, 0, 1] } }""",
        "twice"
    )]
    [InlineData("""{ "name": "a", "shape": "tube", "on": ["b", "b"], "path": [[0, 0, 1, 1], [0, 0, 9, 1]] }""", "twice")]
    public void WhatStandsTwice_IsRefused(string part, string says)
    {
        const string Before = """{ "name": "b", "shape": "tube", "path": [[0, 0, 1, 1], [0, 0, 9, 1]] }""";

        var error = Assert.Throws<MalformedFileException>(() => Figures.Read(Figures.File(Before, part)));

        Assert.StartsWith("parts[1].", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("rows", "[0, 1, 0, 1]")]
    [InlineData("top", "5")]
    public void ATableOfTooManyLines_IsRefused(string key, string value)
    {
        string lines = string.Join(", ", Enumerable.Range(0, 5_000).Select(i => $"\"{Figures.Text(i / 100.0)}\": {value}"));
        string rows = key == "rows" ? "" : """, "rows": { "0": [0, 1, 0, 1], "9": [0, 1, 0, 1] }""";

        var error = Assert.Throws<MalformedFileException>(() =>
            Figures.Read(Figures.File($$"""{ "name": "a", "shape": "loft", "{{key}}": { {{lines}} }{{rows}} }"""))
        );

        Assert.StartsWith($"parts[0].{key}: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("4096", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheViewsAreReadWithTheirPictures()
    {
        byte[] picture = new DrawnPicture(100, 80).Box(30, 20, 70, 60).Png();

        FigureFile file = Figures.Read(
            """
            { "dlender": 1, "name": "one", "views": "refs/views.json", "parts": [
              { "name": "a", "shape": "tube", "path": [[0, 0, 10, 5], [0, 0, 50, 5]], "modifiers": [{ "kind": "mirror", "name": "b" }] } ] }
            """,
            open: path =>
                ByteSource.FromMemory(
                    path == "refs/views.json"
                        ? """{ "metresPerDot": 0.02, "groundRow": 60, "front": { "picture": "f.png", "centre": 50 } }"""u8.ToArray()
                        : picture
                )
        );

        Assert.Equal(("one", 0.02, 60.0), (file.Name, file.MetresPerDot, file.GroundRow));
        Assert.Equal("front", Assert.Single(file.References!.Views).Name);
        Assert.Equal(["a", "b"], file.PartNames);
    }
}
