using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Pictures of moments of a clip.</summary>
public sealed class ClipShotsTests
{
    [Fact]
    public void AMoment_ShowsTheFigureJustAsAPoseLikeItDoes()
    {
        PolygonMesh mesh = Waving();
        var posed = new PolygonView("posed")
        {
            Size = 64,
            Bones = true,
            Pose = [new PolygonTurn("LeftArm", 'y', -30)],
        };
        var moment = new PolygonView("run")
        {
            Size = 64,
            Bones = true,
            Clip = "made",
            Moments = [new PolygonMoment(10 / 30.0)],
        };

        PolygonShot a = Assert.Single(posed.Shots(mesh, posed.ModelOf(mesh)));
        PolygonShot b = Assert.Single(moment.Shots(mesh, moment.ModelOf(mesh)));

        Assert.Equal(("posed", "run-0"), (a.Name, b.Name));
        Assert.Equal(["run-0"], moment.ShotNames);
        Assert.Equal(["posed"], posed.ShotNames);
        Near(a.Camera.Position, b.Camera.Position);
        Near(a.Camera.Target, b.Camera.Target);
        for (int bone = 0; bone < mesh.Skin!.Bones.Count; bone++)
            Near(a.Skin!.Bones[bone].Place, b.Skin!.Bones[bone].Place);
        (byte[] one, byte[] two) = (Drawn(posed.ModelOf(mesh), a), Drawn(moment.ModelOf(mesh), b));
        Assert.Contains(one, dot => dot != one[0]);
        Assert.InRange(one.Zip(two).Count(dots => Math.Abs(dots.First - dots.Second) > 8), 0, one.Length / 200);
    }

    [Fact]
    public void AllMoments_AreSeenFromOnePlace_ThatHoldsThemAll()
    {
        PolygonMesh mesh = Waving();
        var view = new PolygonView("run") { Clip = "made", Moments = [new(0), new(1 / 3.0), new(2 / 3.0)] };

        PolygonShot[] shots = [.. view.Shots(mesh, view.ModelOf(mesh))];

        Assert.Equal(["run-0", "run-1", "run-2"], shots.Select(shot => shot.Name));
        Assert.All(shots, shot => Assert.Equal(shots[0].Camera.Target, shot.Camera.Target));
        Assert.All(shots, shot => Assert.Equal(shots[0].Camera.Position, shot.Camera.Position));
        // The arm goes up as the clip goes on.
        int hand = mesh.Skin!.Number("LeftHand");
        float[] heights = [.. shots.Select(shot => shot.Skin!.Bones[hand].Place.Z)];
        Assert.Equal(heights.Order(), heights);
        Assert.True(heights[2] > heights[0] + 0.3f);
    }

    [Fact]
    public void On_FollowsThePose_ABoxStays_AndAMomentMayHaveAViewerOfItsOwn()
    {
        PolygonMesh mesh = Waving();
        PolygonMoment[] moments = [new(0), new(2 / 3.0)];
        var on = new PolygonView("on")
        {
            Clip = "made",
            Moments = moments,
            On = ["LeftHand"],
        };
        var box = new PolygonView("box")
        {
            Clip = "made",
            Moments = moments,
            Box = new PolygonBox(new(0, 0, 0.5f), Vector3.One),
        };
        var look = new PolygonLook(new Vector3(0.5f, 0, 1.4f), 90, 0, 0.5);
        var own = new PolygonView("own")
        {
            Turn = 10,
            Parallel = true,
            Clip = "made",
            Moments = [new(0) { Look = look }, new(0.1)],
        };

        PolygonShot[] followed = [.. on.Shots(mesh, on.ModelOf(mesh))];
        PolygonShot[] still = [.. box.Shots(mesh, box.ModelOf(mesh))];
        PolygonShot[] shots = [.. own.Shots(mesh, own.ModelOf(mesh))];

        Assert.True(followed[1].Camera.Target.Y > followed[0].Camera.Target.Y + 0.3f);
        Assert.Equal(still[0].Camera.Target, still[1].Camera.Target);
        Near(new Vector3(0.5f, 1.4f, 0), shots[0].Camera.Target);
        Assert.Equal(0.5, shots[0].Camera.ParallelHeight!.Value, 5);
        Near(Vector3.UnitX, Vector3.Normalize(shots[0].Camera.Position - shots[0].Camera.Target));
        Assert.True(shots[1].Camera.ParallelHeight > 1.5f);
        // Seen in perspective half the width at that distance is the tangent of half the angle.
        PolygonShot near = (own with { Parallel = false }).Shots(mesh, own.ModelOf(mesh)).First();
        float distance = (near.Camera.Position - near.Camera.Target).Length();
        Assert.Equal(0.25, distance * Math.Tan(near.Camera.VerticalFieldOfView / 2), 4);
    }

    [Fact]
    public void AMomentPastTheEnd_AndAClipThatIsNotThere_AreRefused()
    {
        PolygonMesh mesh = Waving();
        var view = new PolygonView("run") { Clip = "made", Moments = [new(0), new(0.9)] };

        Assert.Contains(
            "the view 'run': moments[1] is at 0.9 s, but the clip 'made' goes from 0 to 0.667",
            Assert.Throws<MalformedFileException>(() => view.Shots(mesh, view.ModelOf(mesh)).ToArray()).Message
        );
        Assert.Contains(
            "no clip 'mad'",
            Assert.Throws<MalformedFileException>(() => (view with { Clip = "mad" }).ModelOf(mesh)).Message
        );
        Assert.False(view.ShowsTheSameAs(new PolygonView("run")));
        Assert.True(view.ShowsTheSameAs(view with { Moments = [new(0)], Turn = 4 }));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        PolygonView good = view with { Moments = [new(0)] };
        Assert.ThrowsAny<OperationCanceledException>(() => good.Shots(mesh, good.ModelOf(mesh), stop.Token).ToArray());
    }

    [Fact]
    public void InAFile_TheyAreReadAndWritten_AndCounted()
    {
        PolygonMesh mesh = Waving();
        PolygonView view = Read(
            "\"turn\": 30, \"clip\": \"made\", \"moments\": [0, 0.1, { \"at\": 0.2 }, { \"at\": 0.3, \"centre\": [0, 0.1, 0.9], \"up\": 5, \"across\": 2 }]"
        );

        Assert.Equal("made", view.Clip);
        Assert.Equal([0, 0.1, 0.2, 0.3], view.Moments.Select(moment => moment.At));
        Assert.All(view.Moments.Take(3), moment => Assert.Null(moment.Look));
        Assert.Equal(new PolygonLook(new Vector3(0, 0.1f, 0.9f), 30, 5, 2), view.Moments[3].Look);
        byte[] once = Polygons.Write(new PolygonMeshFile(mesh, []) { Views = [view] });
        Assert.Equal(once, Polygons.Write(PolygonMeshFile.Read(once)));

        Refused("views[0].clip: 'clip' and 'moments' go together", "\"clip\": \"made\"");
        Refused("views[0].moments: 'clip' and 'moments' go together", "\"moments\": [0]");
        Refused("views[0].clip: there is no clip 'mad'", "\"clip\": \"mad\", \"moments\": [0]");
        Refused(
            "views[0].pose: the clip says already",
            "\"clip\": \"made\", \"moments\": [0], \"pose\": { \"Head\": [\"z\", 4] }"
        );
        Refused("views[0].moments[0]: 'centre' is missing", "\"clip\": \"made\", \"moments\": [{ \"at\": 0, \"across\": 1 }]");
        Refused("views[0].moments[1]: -1 is out of range", "\"clip\": \"made\", \"moments\": [0, -1]");
        Refused("views[0].moments: the list has 0 entries", "\"clip\": \"made\", \"moments\": []");
        const string Two = "\"size\": 100, \"clip\": \"made\", \"moments\": [0, 0.1]";
        Assert.Throws<ModelLimitExceededException>(() => Read(Two, new PolygonLimits { MaxViewDots = 19_999 }));
        Assert.Throws<MalformedFileException>(() => Read(Two, new PolygonLimits { MaxMoments = 1 }));
        Read(Two, new PolygonLimits { MaxViewDots = 20_000, MaxMoments = 2 });

        PolygonView Read(string keys, PolygonLimits? limits = null)
        {
            string file = System.Text.Encoding.UTF8.GetString(Polygons.Write(new PolygonMeshFile(mesh, [])));
            int end = file.LastIndexOf('}');
            string views = $", \"views\": [{{ \"name\": \"run\", {keys} }}] }}";
            // The writer may have an empty list of views already.
            file = file.Contains("\"views\"", StringComparison.Ordinal)
                ? file[..file.LastIndexOf("\"views\"", StringComparison.Ordinal)] + views[2..]
                : file[..end] + views;
            return PolygonMeshFile.Read(System.Text.Encoding.UTF8.GetBytes(file), limits).Views.Single();
        }

        void Refused(string said, string keys) =>
            Assert.Contains(said, Assert.Throws<MalformedFileException>(() => Read(keys)).Message);
    }

    [Theory]
    [InlineData("LeftArm", 1)]
    [InlineData("mixamorig:RightHandIndex1", -1)]
    [InlineData("thigh_l", 1)]
    [InlineData("upper.R", -1)]
    [InlineData("Bip001 L Thigh", 1)]
    [InlineData("r_toe", -1)]
    [InlineData("ball", 0)]
    [InlineData("Hips", 0)]
    public void TheSideOfABone_IsToldByItsName_AndElseByWhatItHangsOn(string name, int side)
    {
        PolygonBone[] bones =
        [
            new("tip", 1, default, Quaternion.Identity),
            new(name, 2, default, Quaternion.Identity),
            new("root", -1, default, Quaternion.Identity),
        ];
        var skin = new PolygonSkin { Bones = bones, Weights = default };

        Assert.Equal([side, side, 0], Enumerable.Range(0, 3).Select(skin.SideOf));
    }

    /// <summary>A figure whose left arm goes up by 60 degrees within 20 frames.</summary>
    private static PolygonMesh Waving()
    {
        ClipSource source = new TwoLegs().Clip(21, (role, frame) => role == "LeftArm" ? DoubleTurn.About('y', -3 * frame) : null);
        return TwoLegs.Body(source.Skin).With(clips: [source.Clip]);
    }

    private static byte[] Drawn(Model model, PolygonShot shot)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel shown = renderer.Prepare(model, CancellationToken.None);
        if (!shot.World.IsEmpty)
            shown.Pose(shot.World.Span);
        using PixelBuffer picture = PixelBuffer.Allocate(64, 64, PixelFormat.Bgra8);
        renderer.Render(shown, shot.Camera, picture, new RenderOptions { Supersampling = 4 }, CancellationToken.None);
        return [.. Enumerable.Range(0, 64).SelectMany(y => picture.GetRow(0, y)[..256].ToArray())];
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{expected} expected, {actual} is there");
}
