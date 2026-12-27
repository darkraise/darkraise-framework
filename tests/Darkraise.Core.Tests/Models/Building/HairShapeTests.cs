using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Building;

/// <summary>Hair whose locks sweep round the head, hair over a part of the head alone, and the parting.</summary>
public sealed class HairShapeTests
{
    // Round in every row, so that a point's angle on the head is the angle its lock has there.
    private const string Hull = """
        { "name": "hull", "shape": "loft", "guide": true, "round": 2, "rows": {
          "20": [-3, 3, -3, 3], "26": [-14, 14, -14, 14], "40": [-22, 22, -22, 22], "70": [-24, 24, -24, 24], "100": [-28, 28, -28, 28] } }
        """;
    private const string Alike = "\"locks\": 12, \"uneven\": 0, \"tips\": 0, \"tuck\": 0, \"hem\": 90";

    /// <summary>The rows of points from the parting to the crown, and those to the hem, as "steps" 17 gives them.</summary>
    private const int CapRows = 7;
    private const int Rows = 17;

    [Fact]
    public void WithoutFlowOrArc_BelowTheCrown_HairIsWhatItAlwaysWas()
    {
        Spot[] hair = Make(
            """
            "locks": 12, "bulge": 3, "tips": 4, "crown": 36, "hem": { "0": 45, "40": 50, "60": 95, "180": 98 }
            """
        ).Places;

        // Taken from the first version that made hair.
        Spot[] known =
        [
            new(3.531, -17.671, 36.278),
            new(-4.79, -20.243, 38.637),
            new(11.757, -18.29, 39.793),
            new(5.89, -19.685, 41.433),
            new(4.128, -10.209, 44.296),
            new(8.807, -13.701, 47.048),
            new(-3.743, 21.669, 50.566),
            new(10.666, 20.386, 56.688),
            new(-11.018, 20.808, 63.402),
            new(-20.326, -5.078, 70.195),
            new(-20.147, 14.45, 77.877),
            new(-20.22, -12.106, 84.574),
            new(-18.904, -2.661, 88.885),
            new(18.534, 8.577, 92.595),
            new(-20.155, 12.17, 98.322),
        ];
        Assert.Equal((19 * 72) + 2, hair.Length);
        Assert.All(known, spot => Assert.True(hair.Min(other => (other - spot).Length) < 0.01, spot.ToString()));
    }

    [Fact]
    public void Flow_TakesEveryLockRoundTheHead_ToTheHemOfTheAngleItReaches()
    {
        const string Hem = """{ "0": 60, "90": 90, "180": 96, "270": 70 }""";
        string keys = Alike.Replace("90", Hem, StringComparison.Ordinal);
        Surface straight = Make(keys);
        Surface swept = Make(keys + ", \"flow\": 40");
        using var hem = FileNode.Parse(Encoding.UTF8.GetBytes(Hem), 4);
        var rows = new LoftShape.AngleTable(FileNode.Root(hem));

        double before = 0;
        for (int row = CapRows - 1; row < Rows; row++)
        {
            double[] turned = Turned(straight, swept, row);
            Assert.All(turned, degrees => Assert.Equal(turned[0], degrees, 0.01));
            Assert.True(row < CapRows ? turned[0] == 0 : turned[0] > before, $"{row}: {turned[0]}");
            before = turned[0];
        }

        Assert.Equal(40, before, 0.01);
        Assert.True(Turned(straight, swept, CapRows)[0] < 2);
        Assert.All(Row(swept, Rows - 1), place => Assert.Equal(rows.At(AngleOf(place)), place.R, 0.01));
        Assert.Empty(MeshFaults.Find(Build(keys + ", \"flow\": 40").Model).All);
    }

    [Theory]
    [InlineData("""{ "0": 0, "60": 30, "120": 30, "180": 0 }""", -1)]
    [InlineData("""{ "0": 0, "60": 30, "120": 30, "180": 0, "240": 30, "300": 30 }""", 1)]
    [InlineData("30", 1)]
    public void Flow_TurnsBothSidesLikeAMirror_OnlyByATableForBothSides(string flow, int onTheRight)
    {
        Surface straight = Make(Alike);
        double[] turned = Turned(straight, Make(Alike + ", \"flow\": " + flow), Rows - 1);
        double[] angles = [.. Row(straight, Rows - 1).Select(AngleOf)];

        Assert.All(
            angles.Zip(turned).Where(p => p.First is (> 60 and < 120) or (> 240 and < 300)),
            p => Assert.Equal(p.First < 180 ? 30 : 30 * onTheRight, p.Second, 0.01)
        );
    }

    [Fact]
    public void Flow_BendsATip_BecauseTheShorterEdgesOfALockStopEarlierOnTheSameWay()
    {
        string keys = Alike.Replace("\"tips\": 0", "\"tips\": 25", StringComparison.Ordinal) + ", \"columns\": 6";
        Surface straight = Make(keys);
        Surface swept = Make(keys + ", \"flow\": 40");
        (double Row, double Turned)[][] way =
        [
            .. Enumerable
                .Range(CapRows - 1, Rows - CapRows + 1)
                .Select(row => Row(swept, row).Select(place => place.R).Zip(Turned(straight, swept, row)).ToArray()),
        ];

        // The first strand is a lock's edge, the fourth its middle.
        (double edgeEnd, double edgeTurned) = way[^1][0];
        Assert.Equal(40, way[^1][3].Turned, 0.01);
        Assert.Equal(65, edgeEnd, 0.01);
        int below = Array.FindIndex(way, row => row[3].Row >= edgeEnd);
        (double Row, double Turned) over = way[below - 1][3];
        (double Row, double Turned) under = way[below][3];
        double middle = double.Lerp(over.Turned, under.Turned, (edgeEnd - over.Row) / (under.Row - over.Row));
        Assert.InRange(edgeTurned, 10, 30);
        Assert.Equal(middle, edgeTurned, 0.5);
        Assert.Empty(MeshFaults.Find(Build(keys + ", \"flow\": 40").Model).All);
    }

    [Theory]
    [InlineData("0", 3, 0)]
    [InlineData("1", 5, 0)]
    [InlineData("-1", 1, 0)]
    [InlineData("""{ "0": 1, "180": 1 }""", 5, 0)]
    [InlineData("""{ "0": 1, "180": 1 }""", 1, 11)]
    public void Lean_HangsTheTipTowardsOneEdgeOfItsLock(string lean, int tip, int lock_)
    {
        string keys = Alike.Replace("\"tips\": 0", "\"tips\": 20", StringComparison.Ordinal) + ", \"columns\": 6";
        string leaning = $"{keys}, \"lean\": {lean}";
        Spot[] hem = Row(Make(leaning), Rows - 1);
        double[] rows = [.. Enumerable.Range(lock_ * 6, 7).Select(i => hem[i % hem.Length].R)];

        Assert.Equal(90, rows[tip], 0.01);
        Assert.Equal(70, rows[0], 0.01);
        Assert.Equal(70, rows[6], 0.01);
        Assert.All(rows[..tip].Zip(rows[1..(tip + 1)]), pair => Assert.True(pair.First < pair.Second));
        Assert.All(rows[tip..6].Zip(rows[(tip + 1)..]), pair => Assert.True(pair.First > pair.Second));
        Assert.Empty(MeshFaults.Find(Build(leaning).Model).All);
        Assert.Empty(MeshFaults.Find(Build(leaning + ", \"arc\": [-70, 80], \"flow\": 20").Model).All);
    }

    [Theory]
    [InlineData("""{ "0": 0, "80": 60, "100": 0, "260": 0 }""", "80", "100")]
    [InlineData("""{ "0": 0, "90": 0, "180": 40 }""", "160", "200")]
    public void LocksThatWouldCross_AreRefused_WithBothAngles(string flow, string from, string to)
    {
        var error = Assert.ThrowsAny<FileFormatException>(() => Build(Alike + ", \"flow\": " + flow));

        Assert.StartsWith("parts[1].flow: ", error.Message, StringComparison.Ordinal);
        double[] named = [.. error.Message.Split(' ').Where(word => char.IsAsciiDigit(word[0])).Select(Figures.Number)];
        Assert.Equal(2, named.Length);
        Assert.All(named, angle => Assert.InRange(angle, Figures.Number(from), Figures.Number(to)));
        Assert.True(named[0] < named[1]);
    }

    [Fact]
    public void LocksThatWouldCross_BecauseOneIsShorterAndTurnsSooner_AreRefused_WithBothAngles()
    {
        // The flow is the same for all, so the locks end side by side; on the way the short one passes the long one.
        const string Sweep = "\"locks\": 12, \"uneven\": 0, \"tuck\": 0, \"tips\": 0, \"crown\": 36, \"flow\": 20, ";

        var error = Assert.ThrowsAny<FileFormatException>(() =>
            Build(Sweep + "\"hem\": { \"0\": 45, \"40\": 50, \"60\": 95, \"180\": 98 }")
        );
        Build(Sweep + "\"hem\": { \"0\": 45, \"180\": 98 }");

        Assert.StartsWith("parts[1].flow: ", error.Message, StringComparison.Ordinal);
        double[] named = [.. error.Message.Split(' ').Where(word => char.IsAsciiDigit(word[0])).Select(Figures.Number)];
        Assert.InRange(named[0], 0, 60);
        Assert.InRange(named[1], named[0], 60);
    }

    [Theory]
    [InlineData("\"flow\": 361", "flow")]
    [InlineData("\"flow\": { \"-70\": 3 }", "flow.-70")]
    [InlineData("\"lean\": { \"70\": 1.1 }", "lean.70")]
    [InlineData("\"arc\": [80, -70]", "arc")]
    [InlineData("\"arc\": [0, 360]", "arc")]
    [InlineData("\"arc\": [0, 361]", "arc[1]")]
    public void WhatHairCannotHave_IsRefusedAtItsPlace(string key, string place)
    {
        var error = Assert.ThrowsAny<FileFormatException>(() => Build(Alike + ", " + key));

        Assert.StartsWith("parts[1]." + place + ": ", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-70, 80, 4)]
    [InlineData(100, 300, 0)]
    [InlineData(-175, 175, 3)]
    public void AnArc_IsClosed_AndStaysWithinItsAngles(double from, double to, double bulge)
    {
        string keys = $"{Alike}, \"bulge\": {Figures.Text(bulge)}, \"arc\": [{Figures.Text(from)}, {Figures.Text(to)}]";
        BuiltFigure figure = Build(keys);

        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.True(figure.Mesh("hair").Volume() > 500);
        Assert.All(
            Make(keys).Places.Where(place => OutOf(place) > 0.01),
            place => Assert.InRange(((AngleOf(place) - from + 361) % 360) - 1, -0.01, to - from + 0.01)
        );
        // It is a skin on the hull, not a body that fills it.
        Assert.All(Make(keys).Places.Where(place => place.R > 45), place => Assert.True(OutOf(place) > 22 - bulge - 2.01));
    }

    [Theory]
    [InlineData("\"arc\": [-20, 20]")]
    [InlineData("\"arc\": [1, 360], \"flow\": -300, \"uneven\": 1, \"tips\": 9")]
    public void TheCoarsestArc_IsClosed(string keys)
    {
        BuiltFigure figure = Build("\"locks\": 3, \"columns\": 3, \"steps\": 4, \"hem\": 60, " + keys);

        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.True(figure.Mesh("hair").Volume() > 0);
    }

    [Fact]
    public void AnArc_HasItsPlacesAcross_FromItsFirstAngleToItsLast_OnBothSkins()
    {
        Surface fringe = Make(Alike + ", \"arc\": [-70, 80]");
        const int Count = (12 * 6) + 1;

        for (int row = 1; row < Rows; row++)
        {
            int first = Array.FindIndex(fringe.Along, along => Math.Abs(along - ((double)row / (Rows - 1))) < 1e-9);
            double[] across = fringe.Across[first..(first + Count)];
            Assert.Equal(0, across[0]);
            Assert.Equal(1, across[^1]);
            Assert.All(across.Zip(across.Skip(1)), pair => Assert.True(pair.First < pair.Second));
            Assert.Equal(-70, Signed(AngleOf(fringe.Places[first])), 0.01);
            Assert.Equal(80, Signed(AngleOf(fringe.Places[first + Count - 1])), 0.01);
        }

        // Every other point is one of the inner skin: under the outer one with the same places, and further in.
        Spot[] places = fringe.Places;
        foreach (
            IGrouping<(double, double), int> pair in Enumerable
                .Range(0, places.Length)
                .GroupBy(i => (fringe.Along[i], fringe.Across[i]))
                .Where(g => g.Count() == 2 && g.Key.Item1 > 0.5)
        )
        {
            double[] far = [.. pair.Select(i => OutOf(places[i]))];
            Assert.True(far[0] > far[1], $"{pair.Key}: {far[0]}, {far[1]}");
            Assert.Equal(AngleOf(places[pair.First()]), AngleOf(places[pair.Last()]), 0.01);
        }

        Assert.Equal(1 + (Rows * Count) + ((Rows - 1) * (Count - 2)), places.Length);
        static double Signed(double angle) => angle > 180 ? angle - 360 : angle;
    }

    [Theory]
    [InlineData(4)]
    [InlineData(17)]
    [InlineData(40)]
    public void TheGrooves_BeginAtNothing_AndAreFullAtTheCrown(int steps)
    {
        string keys = Alike + ", \"steps\": " + Figures.Text(steps);
        Surface smooth = Make(keys + ", \"bulge\": 0");
        Surface grooved = Make(keys + ", \"bulge\": 4");
        int cap = Math.Max(2, (int)Math.Round(steps * 0.4));

        double[] deep =
        [
            .. Enumerable
                .Range(0, cap)
                .Select(row => Row(smooth, row).Zip(Row(grooved, row)).Max(p => (p.First - p.Second).Length)),
        ];

        Assert.True(deep[0] <= 0.2, $"{deep[0]}");
        Assert.Equal(4, deep[^1], 0.01);
        Assert.All(deep.Zip(deep.Skip(1)), pair => Assert.True(pair.First < pair.Second));
    }

    [Fact]
    public void AFringe_HasTheSameBytesTwice_AndHearsAStop()
    {
        const string Fringe =
            "\"tips\": 3, \"hem\": { \"0\": 60, \"80\": 80, \"290\": 70 }, \"arc\": [-70, 80], \"flow\": { \"0\": 25, \"80\": 15, \"290\": 10 }";

        Assert.Equal(Build(Fringe).Glb(), Build(Fringe).Glb());
        Assert.Throws<OperationCanceledException>(() => Make(Fringe, new CancellationToken(true)));
    }

    private static string Hair(string keys) =>
        $$"""{ "name": "hair", "shape": "hair", "over": "hull", "parting": [0, 0], {{keys}} }""";

    private static BuiltFigure Build(string keys) => Figures.Build(Hull, Hair(keys));

    private static Surface Make(string keys, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PartSpec> parts = Figures.Read(Figures.File(Hull, Hair(keys))).Parts;
        return parts[1].Skin.MakeOuter(new Others(parts), cancellationToken);
    }

    /// <summary>The points of a row of hair that goes all round.</summary>
    private static Spot[] Row(Surface hair, int row) => hair.Places[(row * hair.RowPoints)..((row + 1) * hair.RowPoints)];

    /// <summary>How many degrees further each point of a row lies than the same one of other hair, from -180 to 180.</summary>
    private static double[] Turned(Surface from, Surface to, int row) =>
        [.. Row(from, row).Zip(Row(to, row)).Select(p => ((AngleOf(p.Second) - AngleOf(p.First) + 540) % 360) - 180)];

    /// <summary>How far from the middle of the head a point lies.</summary>
    private static double OutOf(Spot place) => (place with { R = 0 }).Length;

    /// <summary>The angle round the head, from 0 to 360.</summary>
    private static double AngleOf(Spot place) => ((Math.Atan2(place.X, -place.Y) * 180 / Math.PI) + 360) % 360;
}
