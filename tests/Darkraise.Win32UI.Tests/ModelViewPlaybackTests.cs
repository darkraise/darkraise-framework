namespace Darkraise.Win32UI.Tests;

using System.Numerics;
using Darkraise.Models;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ModelViewTests;

/// <summary>
/// Clip playback and the skeleton overlay. The model has a two-joint skeleton: "Lift" moves the root joint from Y 0 to
/// Y 4 over 2 seconds, "Hold" is a single key, so it has no length.
/// </summary>
[Collection("ThemeManager")]
public class ModelViewPlaybackTests
{
    private const int VkSpace = 0x20;
    private const int VkComma = 0xBC;
    private const int VkPeriod = 0xBE;

    public ModelViewPlaybackTests() => ThemeManager.Initialize();

    private static ModelAnimation Lift() =>
        new()
        {
            Name = "Lift",
            Channels =
            [
                new AnimationChannel
                {
                    Node = 0,
                    Path = AnimationPath.Translation,
                    Interpolation = AnimationInterpolation.Linear,
                    Times = new float[] { 0, 2 },
                    Values = new float[] { 0, 0, 0, 0, 4, 0 },
                },
            ],
        };

    private static ModelAnimation Hold() =>
        new()
        {
            Name = "Hold",
            Channels =
            [
                new AnimationChannel
                {
                    Node = 0,
                    Path = AnimationPath.Translation,
                    Times = new float[] { 0 },
                    Values = new float[] { 0, 1, 0 },
                },
            ],
        };

    private static Model Rigged(bool clips = true) =>
        new()
        {
            Nodes =
            [
                new ModelNode
                {
                    Name = "Root",
                    Children = [1],
                    Rest = NodeTransform.Identity,
                },
                new ModelNode
                {
                    Name = "Tip",
                    Parent = 0,
                    LocalTransform = Matrix4x4.CreateTranslation(0, 1, 0),
                    Rest = NodeTransform.Identity with { Translation = new Vector3(0, 1, 0) },
                },
                new ModelNode { Mesh = 0, Skin = 0 },
            ],
            SceneRoots = [0, 2],
            Meshes = [new ModelMesh()],
            Skins = [new ModelSkin { Joints = [0, 1], InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.Identity] }],
            Animations = clips ? [Lift(), Hold()] : [],
        };

    private static ModelView Showing(Model model, FakeRenderer? renderer = null, Queue<Action>? work = null)
    {
        var view = Make(renderer ?? new FakeRenderer(), work);
        view.Model = model;
        return view;
    }

    private static float RootY(FakeRenderer renderer) => renderer.Prepared[^1].Poses[^1][0].Translation.Y;

    [Fact]
    public void AModelWithClips_StartsPlayingItsFirstClip_Looping_AtSpeedOne()
    {
        var view = Showing(Rigged());

        Assert.Equal(["Lift", "Hold"], view.Clips.Select(clip => clip.Name));
        Assert.Equal(0, view.ClipIndex);
        Assert.True(view.IsPlaying);
        Assert.True(view.Loop);
        Assert.Equal(1f, view.Speed);
        Assert.Equal(0f, view.Time);
        Assert.Equal(2f, view.Duration);
    }

    [Fact]
    public void AModelWithoutClips_HasNoClip_AndNeverPlays()
    {
        var view = Showing(Rigged(clips: false));

        view.IsPlaying = true;

        Assert.Equal(-1, view.ClipIndex);
        Assert.False(view.IsPlaying);
        Assert.Equal(0f, view.Duration);
        Assert.False(view.OnKeyDown(VkSpace));
        Assert.False(view.OnKeyDown(VkPeriod));
    }

    [Fact]
    public void Ticks_AdvanceTheTime_ScaledByTheSpeed()
    {
        var view = Showing(Rigged());

        Tick(view, 100);
        Assert.Equal(0.1f, view.Time, 4);

        view.Speed = 2;
        Tick(view, 100);
        Assert.Equal(0.3f, view.Time, 4);
    }

    [Fact]
    public void PastTheEnd_ALoopingClip_StartsAgain()
    {
        var view = Showing(Rigged());
        view.Time = 1.95f;

        Tick(view, 100);

        Assert.Equal(0.05f, view.Time, 4);
        Assert.True(view.IsPlaying);
    }

    [Fact]
    public void PastTheEnd_AClipThatDoesNotLoop_StopsAtTheEnd_AndPlaysAgainFromTheStart()
    {
        var view = Showing(Rigged());
        view.Loop = false;
        view.Time = 1.95f;

        Tick(view, 100);

        Assert.Equal(2f, view.Time);
        Assert.False(view.IsPlaying);

        view.IsPlaying = true;
        Assert.Equal(0f, view.Time);
    }

    [Fact]
    public void AClipOfNoLength_NeverPlays_ButShowsItsPose()
    {
        var renderer = new FakeRenderer();
        var view = Showing(Rigged(), renderer);

        view.ClipIndex = 1;
        view.IsPlaying = true;

        Assert.False(view.IsPlaying);
        Assert.Equal(1f, RootY(renderer));
    }

    [Fact]
    public void ChoosingAClip_StartsItAtZero_PlayingOrPausedAsBefore()
    {
        var view = Showing(Rigged());
        Tick(view, 100);
        view.IsPlaying = false;

        view.ClipIndex = 0;

        Assert.Equal(0f, view.Time);
        Assert.False(view.IsPlaying);
        Assert.Throws<ArgumentOutOfRangeException>(() => view.ClipIndex = 2);
    }

    [Fact]
    public void SettingTheTime_HoldsItInTheClip_DoesNotPause_AndSaysSo()
    {
        var view = Showing(Rigged());
        int changes = 0;
        view.PlaybackChanged += (_, _) => changes++;

        view.Time = 5;

        Assert.Equal(2f, view.Time);
        Assert.True(view.IsPlaying);
        Assert.Equal(1, changes);
        view.Time = -1;
        Assert.Equal(0f, view.Time);
    }

    [Fact]
    public void StepFrame_Pauses_AndMovesByOneThirtiethOfASecond_HeldInTheClip()
    {
        var view = Showing(Rigged());

        view.StepFrame(1);
        Assert.False(view.IsPlaying);
        Assert.Equal(1f / ModelView.StepsPerSecond, view.Time, 5);

        view.StepFrame(-3);
        Assert.Equal(0f, view.Time);

        view.Time = 2;
        view.StepFrame(1);
        Assert.Equal(2f, view.Time);
    }

    [Fact]
    public void TheKeys_PlayAndPause_AndStepFrames()
    {
        var view = Showing(Rigged());

        Assert.True(view.OnKeyDown(VkSpace));
        Assert.False(view.IsPlaying);
        Assert.True(view.OnKeyDown(VkSpace));
        Assert.True(view.IsPlaying);

        Assert.True(view.OnKeyDown(VkPeriod));
        Assert.True(view.OnKeyDown(VkPeriod));
        Assert.True(view.OnKeyDown(VkComma));
        Assert.False(view.IsPlaying);
        Assert.Equal(1f / ModelView.StepsPerSecond, view.Time, 5);
    }

    [Fact]
    public void TheSpeed_IsPositive()
    {
        var view = Showing(Rigged());

        Assert.Throws<ArgumentOutOfRangeException>(() => view.Speed = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => view.Speed = float.NaN);
    }

    [Fact]
    public void EachFrame_PosesTheModelAtItsTime_BeforeDrawingIt()
    {
        var renderer = new FakeRenderer();
        var view = Showing(Rigged(), renderer);
        Assert.Equal(["pose", "render"], renderer.Events);
        view.IsPlaying = false;
        renderer.Events.Clear();

        view.Time = 1;

        Assert.Equal(["pose", "render"], renderer.Events);
        Assert.Equal(2f, RootY(renderer));
        // The tip follows its parent: the world transforms are composed.
        Assert.Equal(3f, renderer.Prepared[^1].Poses[^1][1].Translation.Y);
    }

    [Fact]
    public void AFrameWhoseCameraAloneMoved_IsNotPosedAgain()
    {
        var renderer = new FakeRenderer();
        var view = Showing(Rigged(), renderer);
        view.IsPlaying = false;
        renderer.Events.Clear();

        view.FrameModel();

        Assert.Equal(["render"], renderer.Events);
    }

    [Fact]
    public void APoseIsNeverAppliedWhileAFrameIsDrawn()
    {
        var work = new Queue<Action>();
        var renderer = new FakeRenderer();
        var view = Showing(Rigged(), renderer, work);
        work.Dequeue()(); // prepared; the first frame is queued
        view.IsPlaying = false;

        view.Time = 1;
        view.Time = 1.5f;

        Assert.Empty(renderer.Events);
        work.Dequeue()();
        Assert.Equal(["pose", "render"], renderer.Events);
        work.Dequeue()();
        Assert.Equal(["pose", "render", "pose", "render"], renderer.Events);
        Assert.Equal(3f, RootY(renderer));
        Assert.Empty(work);
    }

    [Fact]
    public void WhilePlaying_FramesAreDrawnAsWhileMoving_AndAFullFrameOncePaused()
    {
        var renderer = new FakeRenderer();
        var view = Showing(Rigged(), renderer);

        Tick(view, 16);
        Assert.Equal(1, renderer.Renders[^1].Options.Supersampling);

        view.IsPlaying = false;
        Assert.Equal(2, renderer.Renders[^1].Options.Supersampling);
        Assert.True(view.FrameIsFull);
    }

    [Fact]
    public void AHiddenView_DoesNotAdvance()
    {
        var view = Showing(Rigged());
        view.Visible = false;

        Tick(view, 100);

        Assert.Equal(0f, view.Time);
    }

    [Fact]
    public void ANewModel_StartsPlaybackAfresh_AndKeepsTheSkeletonSetting()
    {
        var view = Showing(Rigged());
        view.ShowSkeleton = true;
        view.Loop = false;
        view.Speed = 2;
        view.ClipIndex = 1;

        view.Model = Rigged();

        Assert.Equal((0, true, 1f, true), (view.ClipIndex, view.Loop, view.Speed, view.IsPlaying));
        Assert.True(view.ShowSkeleton);
    }

    [Fact]
    public void TheSkeleton_IsABonePerJointWithAJointParent()
    {
        var view = Showing(Rigged());
        Rectangle area = view.LocalContentBox();

        Assert.True(view.HasSkeleton);
        Assert.Single(view.SkeletonForTest(area).Bones);
        Assert.Equal(2, view.SkeletonForTest(area).Joints.Count);
        Assert.False(Showing(new Model()).HasSkeleton);
    }

    [Fact]
    public void TheSkeleton_IsDrawnOnlyWhenShown_OverTheFrame()
    {
        var view = Showing(Rigged());
        view.ShowAxes = false;

        int before = Paint(view).Rects.Count(rect => rect.Op is "DrawLine" or "FillEllipse");
        view.ShowSkeleton = true;
        RecordingDrawingContext ctx = Paint(view);

        Assert.Equal(0, before);
        Assert.Equal(2, ctx.Rects.Count(rect => rect.Op == "DrawLine"));
        Assert.Equal(4, ctx.Rects.Count(rect => rect.Op == "FillEllipse"));
        Assert.True(ctx.Rects.First(rect => rect.Op == "DrawLine").Sequence > ctx.Images[0].Sequence);
    }

    [Fact]
    public void TheSkeleton_FollowsThePoseOfTheFrameShown()
    {
        var work = new Queue<Action>();
        var view = Showing(Rigged(), work: work);
        while (work.Count > 0)
            work.Dequeue()();
        view.IsPlaying = false;
        while (work.Count > 0)
            work.Dequeue()();
        Rectangle area = view.LocalContentBox();
        (float X, float Y) rest = view.SkeletonForTest(area).Joints[0];

        view.Time = 1;
        Assert.Equal(rest, view.SkeletonForTest(area).Joints[0]);

        work.Dequeue()();
        Assert.True(view.SkeletonForTest(area).Joints[0].Y < rest.Y);
    }

    [Fact]
    public void AModelWithoutSkins_HasNoSkeletonToDraw()
    {
        var model = new Model { Nodes = [new ModelNode { Rest = NodeTransform.Identity }], Animations = [Lift()] };
        var view = Showing(model);
        view.ShowAxes = false;
        view.ShowSkeleton = true;

        Assert.False(view.HasSkeleton);
        Assert.DoesNotContain(Paint(view).Rects, rect => rect.Op is "DrawLine" or "FillEllipse");
    }
}
