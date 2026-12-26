using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class ReferenceSetTests
{
    private const string Front = """ "picture": "front.png", "centre": 50, "turn": 0 """;
    private static readonly byte[] Picture = new DrawnPicture(100, 80).Box(30, 20, 70, 60).Png();

    [Fact]
    public void Read_FillAndCutChangeTheFigure_LeaveOutDoesNot()
    {
        ReferenceSet set = Read(
            Views(
                Front
                    + """
                    , "fill": [[[70, 20], [80, 20], [80, 60], [70, 60]]], "cut": [[[30, 20], [70, 20], [70, 30], [30, 30]]],
                    "leaveOut": [[[0, 0], [100, 0], [100, 40], [0, 40]]]
                    """
            )
        );

        ReferenceView view = Assert.Single(set.Views);
        Assert.Equal((40 * 40) + (10 * 40) - (40 * 10), view.Figure.Count());
        Assert.True(view.Figure[75, 25]);
        Assert.False(view.Figure[35, 25]);
        Assert.Equal(100 * 40, view.LeftOut!.Count());
    }

    [Fact]
    public void Read_GivesTheNumbersOfTheFileAndTheUsualOnes()
    {
        ReferenceSet set = Read("""{ "metresPerDot": 0.002, "groundRow": 60, "back": { "picture": "x", "centre": 49.5 } }""");

        Assert.Equal((0.002, 60, 8000, 40), (set.MetresPerDot, set.GroundRow, set.Distance, set.EyeRow));
        Assert.Equal(
            ("back", "x", 49.5, 180.0),
            (set.Views[0].Name, set.Views[0].Picture, set.Views[0].Centre, set.Views[0].Turn)
        );
    }

    [Fact]
    public void ToJson_ReadAgain_IsTheSameSet()
    {
        ReferenceSet set = Read(
            Views(
                Front
                    + """
                    , "fill": [[[70, 20], [80.5, 20], [80, 60.1]], [[1, 2], [3, 4], [5, 7]]], "cut": [[[30, 20], [70, 20], [70, 30]]],
                    "leaveOut": [[[-1, 0], [100, 0], [100, 40], [0, 40]]]
                    """
            )
        );

        Assert.Equal(set.Hash, Read(set.ToJson()).Hash);
        Assert.Contains("\"picture\": \"front.png\"", set.ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ViewsNamedByAPath_AreReadFromThereWithPicturesBesideThem()
    {
        var asked = new List<string>();
        ReferenceSet set = ReferenceSet.Read(
            Encoding.UTF8.GetBytes("""{ "dlender": 1, "views": "refs/views.json" }"""),
            path =>
            {
                asked.Add(path.Replace('\\', '/'));
                return ByteSource.FromMemory(
                    path.EndsWith(".json", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes(Views(Front)) : Picture
                );
            }
        );

        Assert.Equal(["refs/views.json", "refs/front.png"], asked);
        Assert.Equal(Read(Views(Front)).Hash, set.Hash);
    }

    [Fact]
    public void Hash_CoversNumbersAndPictures_NotPathsOrLayout()
    {
        string hash = Read(Views(Front)).Hash;

        Assert.Equal(16, hash.Length);
        Assert.Equal(hash, Read(Views(""" "turn": 0.0,   "centre": 5e1, "picture": "elsewhere/a.png" """)).Hash);
        Assert.NotEqual(hash, Read(Views(Front.Replace("50", "51"))).Hash);
        Assert.NotEqual(hash, Read(Views(Front + """, "leaveOut": [[[0, 0], [1, 0], [1, 1]]] """)).Hash);
        Assert.NotEqual(hash, Read(Views(Front), new DrawnPicture(100, 80).Box(30, 20, 70, 61).Png()).Hash);
    }

    [Theory]
    [InlineData(
        """ "picture": "a", "centre": 50, "tunr": 0 """,
        "views.front.tunr: this key is not known; the nearest is 'turn'"
    )]
    [InlineData(""" "centre": 50 """, "views.front: 'picture' is missing")]
    [InlineData(""" "picture": "a", "centre": "50" """, "views.front.centre: a number is expected here")]
    [InlineData(
        """ "picture": "a", "centre": 1e300 """,
        "views.front.centre: 1e300 is out of range, allowed is -100000 to 100000"
    )]
    [InlineData(
        """ "picture": "a", "centre": 50, "cut": [[[1, 2], [3, 4]]] """,
        "views.front.cut[0]: the list has 2 entries, allowed are 3 to"
    )]
    [InlineData(
        """ "picture": "a", "centre": 50, "cut": [[[0, 0], [99, 0], [99, 99], [0, 99]]] """,
        "views.front: 'cut' leaves nothing"
    )]
    [InlineData(""" "picture": "a" "centre" """, "line 1: this is not valid JSON")]
    [InlineData(""" "picture": "a", "picture": "b", "centre": 50 """, "this is not valid JSON: Duplicate property 'picture'")]
    public void Read_AWrongView_IsRefusedWithItsPlace(string front, string expected)
    {
        var error = Assert.ThrowsAny<FileFormatException>(() => Read($$"""{ "views": {{Views(front)}} }"""));

        Assert.StartsWith(expected, error.Message);
    }

    [Fact]
    public void Read_AMissingPicture_IsRefusedWithItsPlace()
    {
        var error = Assert.Throws<MalformedFileException>(() =>
            ReferenceSet.Read(Encoding.UTF8.GetBytes(Views(Front)), path => throw new FileNotFoundException("no such file", path))
        );

        Assert.StartsWith("front.picture: the file 'front.png' cannot be read", error.Message);
    }

    [Fact]
    public void Read_APicturePastTheLimit_IsRefused()
    {
        var limits = new ReferenceLimits { MaxPicturePixels = 7999 };

        var error = Assert.Throws<ModelLimitExceededException>(() => Read(Views(Front), limits: limits));

        Assert.StartsWith("front.picture: ", error.Message);
        Assert.Throws<ModelLimitExceededException>(() => Read(Views(Front), limits: new ReferenceLimits { MaxFileBytes = 10 }));
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(Views(Front), limits: new ReferenceLimits { MaxPictureBytes = 10 })
        );
    }

    [Fact]
    public void Read_Cancelled_Stops()
    {
        using var stop = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            ReferenceSet.Read(
                Encoding.UTF8.GetBytes(Views(Front)),
                _ =>
                {
                    stop.Cancel();
                    return ByteSource.FromMemory(Picture);
                },
                cancellationToken: stop.Token
            )
        );
    }

    private static string Views(string front) => $$"""{ "metresPerDot": 0.01, "groundRow": 60, "front": { {{front}} } }""";

    private static ReferenceSet Read(string file, byte[]? picture = null, ReferenceLimits? limits = null) =>
        ReferenceSet.Read(Encoding.UTF8.GetBytes(file), _ => ByteSource.FromMemory(picture ?? Picture), limits);
}
