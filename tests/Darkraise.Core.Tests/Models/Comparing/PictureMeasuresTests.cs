using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class PictureMeasuresTests
{
    // A post of 40 by 160 dots with an arm to the figure's own left; from its left side it is 30 deep with a nose in front.
    [Fact]
    public void Ceiling_WhatOneViewLeavesOut_StillCountsInTheOther()
    {
        const string File = """
            { "metresPerDot": 0.01, "groundRow": 180,
              "front": { "picture": "front", "centre": 100, "leaveOut": [[[0, 85], [200, 85], [200, 200], [0, 200]]] },
              "back": { "picture": "back", "centre": 100 } }
            """;
        ReferenceSet set = ReferenceSet.Read(
            System.Text.Encoding.UTF8.GetBytes(File),
            name => Darkraise.IO.ByteSource.FromMemory((name == "back" ? Back : Post()).Png())
        );

        // A model like the back picture: the front misses its arm in the rows it has, 20 to 84.
        double front = 100.0 * (40 * 65) / ((40 * 65) + 600);
        double ceiling = PictureMeasures.Of(set).Ceiling;

        Assert.True(ceiling >= (front + 100) / 2);
        Assert.Equal(100 - (50.0 * 600 / ((40 * 160) + 600)), ceiling, 6);
    }

    [Fact]
    public void Ceiling_AViewOppositeToTwoOthers_LosesOnce()
    {
        PictureMeasures measures = Measure(("front", Front, 0), ("back", Post(), 180), ("again", Front, 0));

        double share = 100.0 * (160 * 40) / ((160 * 40) + 600);
        Assert.Equal((100 + 100 + share) / 3, measures.Ceiling, 6);
    }

    private static readonly DrawnPicture Front = Post().Box(120, 60, 150, 80);
    private static readonly DrawnPicture Back = Post().Box(50, 60, 80, 80);
    private static readonly DrawnPicture Left = new DrawnPicture(200, 200).Box(85, 20, 115, 180).Box(75, 40, 85, 50);
    private static readonly DrawnPicture Right = new DrawnPicture(200, 200).Box(85, 20, 115, 180).Box(115, 40, 125, 50);

    [Fact]
    public void Of_ViewsThatAgree_NamesNothing()
    {
        PictureMeasures measures = Measure(("front", Front, 0), ("left", Left, 90), ("back", Back, 180), ("right", Right, 270));

        Assert.Empty(measures.Disagreements);
        Assert.Equal(
            [("front", "back", 100.0), ("left", "right", 100.0)],
            measures.Opposites.Select(p => (p.View, p.Other, p.Share))
        );
        Assert.Equal(100, measures.Ceiling);
    }

    [Fact]
    public void Of_ViewsThatDisagreeInHeightOrWidth_AreNamed()
    {
        DrawnPicture taller = new DrawnPicture(200, 200).Box(85, 10, 115, 180).Box(75, 40, 85, 50);
        DrawnPicture wider = Post().Box(40, 60, 80, 80);

        PictureMeasures measures = Measure(("front", Front, 0), ("left", taller, 90), ("back", wider, 180));

        Assert.Equal(
            ["left is 10 dots taller than front (170 against 160)", "back is 10 dots wider than front (80 against 70)"],
            measures.Disagreements
        );
        double share = 100.0 * ((160 * 40) + (30 * 20)) / ((160 * 40) + (40 * 20));
        Assert.Equal(share, measures.Opposites[0].Share, 6);
        Assert.Equal((100 + share) / 2, measures.Opposites[0].Ceiling, 6);
        Assert.Equal((100 + 100 + share) / 3, measures.Ceiling, 6);
    }

    [Fact]
    public void Of_OppositeViewsThatShareLittle_SaysWhatNoModelCanPass()
    {
        PictureMeasures measures = Measure(("front", Front, 0), ("back", Post(), 180));

        Assert.Contains(
            measures.Disagreements,
            line =>
                line.StartsWith(
                    "front and back, one mirrored, share only 91.4 %: no model passes 95.7 %",
                    StringComparison.Ordinal
                )
        );
    }

    [Fact]
    public void Of_GivesRowsInTheFiguresOwnDirections()
    {
        PictureMeasures measures = Measure(("front", Front, 0), ("left", Left, 90), ("back", Back, 180), ("right", Right, 270));

        PictureViewMeasures front = measures.Views[0];
        Assert.Equal((80, 20, 149, 179, 70, 160), (front.Left, front.Top, front.Right, front.Bottom, front.Width, front.Height));
        Assert.Equal(
            [PictureDirection.OwnLeft, PictureDirection.Back, PictureDirection.OwnLeft, PictureDirection.Back],
            measures.Views.Select(v => v.Direction)
        );
        foreach (PictureViewMeasures view in (PictureViewMeasures[])[measures.Views[0], measures.Views[2]])
            Assert.Equal(new PictureSpan(-20, 50), Assert.Single(Row(view, 70).Spans));
        foreach (PictureViewMeasures view in (PictureViewMeasures[])[measures.Views[1], measures.Views[3]])
        {
            // The nose lies in front, so towards the smaller numbers in both pictures.
            PictureSpan nose = Assert.Single(Row(view, 45).Spans);
            PictureSpan body = Assert.Single(Row(view, 100).Spans);
            Assert.Equal(body.From - 10, nose.From);
            Assert.Equal(body.To, nose.To);
        }
    }

    [Fact]
    public void Of_NamesTheMainColoursWithTheirRows()
    {
        DrawnPicture picture = new DrawnPicture(100, 100)
            .Draw((_, y) => y is > 10 and < 80, (_, _) => (200, 30, 40, 255))
            .Draw((_, y) => y is > 80 and < 90, (_, _) => (20, 30, 240, 255));

        IReadOnlyList<PictureColour> colours = Measure(("front", picture, 0)).Views[0].Colours;

        Assert.Equal(2, colours.Count);
        Assert.Equal((200, 30, 40), (colours[0].Colour.R, colours[0].Colour.G, colours[0].Colour.B));
        Assert.Equal(87.5, colours[0].Share, 6);
        Assert.Equal((80, 89), (colours[1].FromRow, colours[1].ToRow));
    }

    [Fact]
    public void FromPictures_ProposesScaleGroundAndMiddles()
    {
        // The back picture is shifted by 7 dots: its middle has to follow.
        DrawnPicture back = new DrawnPicture(200, 200).Box(87, 20, 127, 180).Box(57, 60, 87, 80);

        ReferenceSet set = Set(("front", Front, 0), ("back", back, 180));

        Assert.Equal(1.6 / 160, set.MetresPerDot, 9);
        Assert.Equal((180, 100), (set.GroundRow, set.EyeRow));
        Assert.Equal((100, 107), (set.Views[0].Centre, set.Views[1].Centre));
    }

    [Fact]
    public void Ceiling_WhatACutOffPictureDoesNotShow_LosesNothing()
    {
        // The front picture ends at the belt, the back one shows the legs too: a right model passes both.
        const string File = """
            { "metresPerDot": 0.01, "groundRow": 180, "front": { "picture": "bust", "centre": 100 }, "back": { "picture": "back", "centre": 100 } }
            """;
        DrawnPicture bust = new DrawnPicture(200, 100).Box(80, 20, 120, 100);

        PictureMeasures measures = PictureMeasures.Of(Read(File, name => name == "bust" ? bust : Post()));

        Assert.Equal((100, 100), (measures.Ceiling, measures.Opposites[0].Share));
    }

    [Fact]
    public void Ceiling_WhatAViewLeavesOutBeyondItsPicture_LosesNothing()
    {
        // The front picture is trimmed to the post; the back one shows an arm that would lie beyond it.
        const string File = """
            { "metresPerDot": 0.01, "groundRow": 180,
              "front": { "picture": "trimmed", "centre": 20, "leaveOut": [[[40, 50], [90, 50], [90, 90], [40, 90]]] },
              "back": { "picture": "back", "centre": 100 } }
            """;
        DrawnPicture trimmed = new DrawnPicture(40, 180).Box(0, 20, 40, 180);

        Assert.Equal(100, PictureMeasures.Of(Read(File, name => name == "back" ? Back : trimmed)).Ceiling);
    }

    private static ReferenceSet Read(string file, Func<string, DrawnPicture> open) =>
        ReferenceSet.Read(System.Text.Encoding.UTF8.GetBytes(file), name => Darkraise.IO.ByteSource.FromMemory(open(name).Png()));

    private static DrawnPicture Post() => new DrawnPicture(200, 200).Box(80, 20, 120, 180);

    private static PictureRow Row(PictureViewMeasures view, int row) => view.Rows.Single(r => r.Row == row);

    private static PictureMeasures Measure(params (string Name, DrawnPicture Picture, double Turn)[] views) =>
        PictureMeasures.Of(Set(views));

    private static ReferenceSet Set(params (string Name, DrawnPicture Picture, double Turn)[] views) =>
        ReferenceSet.FromPictures(
            [.. views.Select(v => new ReferencePicture(v.Name, v.Name + ".png", v.Picture.Png(), v.Turn))],
            1.6
        );
}
