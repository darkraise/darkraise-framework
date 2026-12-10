using Darkraise.Audio;
using Darkraise.Win32UI.Audio;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests.Audio;

/// <summary>The view under test has no caption unless a test asks for it, so its waveform fills its 200 by 100 bounds.</summary>
[Collection("ThemeManager")]
public sealed class WaveformViewTests : IDisposable
{
    private const int VkSpace = 0x20;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    private readonly FakeOutput _output = new();

    public WaveformViewTests() => ThemeManager.Initialize();

    public void Dispose() => _output.Dispose();

    [Theory]
    [InlineData(0, "0:00.0")]
    [InlineData(75.29, "1:15.2")]
    [InlineData(3725.5, "1:02:05.5")]
    public void Times_AreMinutesSecondsAndTenths(double seconds, string expected)
    {
        Assert.Equal(expected, WaveformView.FormatTime(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void TheFormat_NamesRateChannelsBitRateAndCodec()
    {
        Assert.Equal(
            "44.1 kHz · Stereo · 128 kbps · Vorbis",
            WaveformView.FormatInfo(new AudioStreamInfo("Vorbis", 44100, 2, 10, 128_000, null))
        );
        Assert.Equal("8 kHz · Mono · PCM", WaveformView.FormatInfo(new AudioStreamInfo("PCM", 8000, 1, 10, null, 8)));
        Assert.Equal("22.05 kHz · 6 channels · PCM", WaveformView.FormatInfo(new AudioStreamInfo("PCM", 22050, 6, 10, null, 16)));
    }

    [Theory]
    [InlineData(WaveformViewState.Empty, "No audio")]
    [InlineData(WaveformViewState.Reading, "Reading…")]
    [InlineData(WaveformViewState.Failed, "The file is not audio.")]
    public void AStateWithoutAWaveform_SaysSo(WaveformViewState state, string text)
    {
        WaveformView view = Make();
        if (state == WaveformViewState.Reading)
            view.SetReading();
        else if (state == WaveformViewState.Failed)
            view.SetFailed("The file is not audio.");

        RecordingDrawingContext ctx = Paint(view);

        Assert.Equal(state, view.State);
        Assert.Contains(ctx.Texts, recorded => recorded.Text == text);
        Assert.DoesNotContain(ctx.Rects, rect => rect.Op == "FillRectangle");
    }

    [Fact]
    public void ThePlayedPart_IsPrimary_AndTheRestMuted()
    {
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0.5f, alternate: true));
        view.Position = 500;

        List<RecordingDrawingContext.RecordedRect> columns = Columns(Paint(view));

        Assert.Equal(200, columns.Count);
        Assert.All(columns.Take(100), rect => Assert.Equal(Tokens.Primary.Base, rect.Color));
        Assert.All(columns.Skip(100), rect => Assert.Equal(Tokens.ForegroundMuted, rect.Color));
        Assert.All(columns, rect => Assert.Equal((25f, 50f), (rect.Y, rect.H)));
    }

    [Fact]
    public void ThePlayhead_IsALineAtThePosition()
    {
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0.5f));
        view.Position = 250;

        var head = Assert.Single(Paint(view).Rects, rect => rect.Color == Tokens.Foreground && rect.Op == "FillRectangle");

        Assert.Equal((50f, 0f, 1f, 100f), (head.X, head.Y, head.W, head.H));
    }

    [Fact]
    public void Silence_IsALineAPixelHigh()
    {
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0));

        Assert.All(Columns(Paint(view)), rect => Assert.Equal(1f, rect.H));
    }

    [Fact]
    public void AStereoFile_HasTwoLanes()
    {
        WaveformView view = Loaded(new ConstantStream(1000, 2, 1));

        List<RecordingDrawingContext.RecordedRect> columns = Columns(Paint(view));

        Assert.Equal(400, columns.Count);
        Assert.Equal(2, columns.Select(rect => rect.Y).Distinct().Count());
    }

    [Fact]
    public void TheCaption_ShowsPositionLengthAndFormat()
    {
        WaveformView view = Loaded(new ConstantStream(90_000, 1, 0.1f), caption: true);
        view.Position = 12_300;

        RecordingDrawingContext ctx = Paint(view);

        Assert.Contains(ctx.Texts, text => text.Text == "0:12.3 / 1:30.0");
        Assert.Contains(ctx.Texts, text => text.Text == "1 kHz · Mono · PCM");
    }

    [Fact]
    public void AnUnknownLength_IsADash_WhileReading()
    {
        WaveformView view = Make();

        view.SetReading(new AudioStreamInfo("MP3", 44100, 2, null, 128_000, null));

        Assert.Equal("0:00.0 / —", view.PositionTextForTest);
    }

    [Fact]
    public void APoint_MapsToTheFrameUnderIt()
    {
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0.5f));
        Rectangle area = view.LocalContentBox();

        Assert.Equal(0, view.FrameAtForTest(-10, area));
        Assert.Equal(500, view.FrameAtForTest(100, area));
        Assert.Equal(1000, view.FrameAtForTest(500, area));
    }

    [Fact]
    public void ADrag_SeeksThePlayerOnRelease_Only()
    {
        using AudioPlayer player = Player(new ConstantStream(1000, 1, 0.5f));
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0.5f));
        view.Player = player;
        int seeks = 0;
        view.Seeked += (_, _) => seeks++;

        view.OnMouseDown(MouseButton.Left, 40, 50);
        view.OnMouseMove(120, 50);

        Assert.Equal(0, player.Position);
        Assert.Equal(0, seeks);
        Assert.Equal(Tokens.Primary.Base, Columns(Paint(view))[119].Color);

        view.OnMouseUp(MouseButton.Left, 150, 50);

        Assert.Equal(750, player.Position);
        Assert.Equal(1, seeks);
    }

    [Fact]
    public void Keys_MoveByFiveSeconds_AndToEitherEnd()
    {
        WaveformView view = Loaded(new ConstantStream(20_000, 1, 0.5f));

        Assert.True(view.OnKeyDown(VkRight));
        Assert.Equal(5000, view.Position);
        Assert.True(view.OnKeyDown(VkLeft));
        Assert.True(view.OnKeyDown(VkLeft));
        Assert.Equal(0, view.Position);
        Assert.True(view.OnKeyDown(VkEnd));
        Assert.Equal(20_000, view.Position);
        Assert.True(view.OnKeyDown(VkHome));
        Assert.Equal(0, view.Position);
    }

    [Fact]
    public void Space_PlaysAndPausesThePlayer()
    {
        using AudioPlayer player = Player(new ConstantStream(1000, 1, 0.5f));
        player.StepForTest(0);
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0.5f));
        view.Player = player;
        int changes = 0;
        view.PlaybackChanged += (_, _) => changes++;

        Assert.True(view.OnKeyDown(VkSpace));
        Assert.True(player.IsPlaying);
        Assert.True(view.OnKeyDown(VkSpace));
        Assert.False(player.IsPlaying);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void WithNoDevice_SpaceIsLeft_AndTheCaptionSaysSo()
    {
        _output.Default = null;
        using AudioPlayer player = Player(new ConstantStream(1000, 1, 0.5f));
        player.StepForTest(0);
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0.5f), caption: true);
        view.Player = player;

        Assert.False(view.OnKeyDown(VkSpace));
        Assert.Contains(Paint(view).Texts, text => text.Text == "No audio output device");
    }

    [Fact]
    public void AFrame_RepaintsOnlyWhenThePlayheadMoves()
    {
        using AudioPlayer player = Player(new ConstantStream(1000, 1, 0.5f));
        player.StepForTest(0);
        WaveformView view = Loaded(new ConstantStream(1000, 1, 0.5f));
        view.Player = player;
        int changes = 0;
        view.PlaybackChanged += (_, _) => changes++;

        Tick(view);
        Assert.False(((IQuietFrameTickable)view).LastTickChangedVisuals);

        player.IsPlaying = true;
        player.StepForTest(0);
        _output.Consume(10);
        player.StepForTest(0);
        Tick(view);

        Assert.True(((IQuietFrameTickable)view).LastTickChangedVisuals);
        Assert.Equal(1, changes);
    }

    private static ThemeTokens Tokens => ThemeManager.Current;

    private AudioPlayer Player(AudioStream stream) => new(stream, _output, startThread: false);

    private static WaveformView Make(bool caption = false)
    {
        var view = new WaveformView
        {
            Width = 200,
            Height = caption ? 140 : 100,
            ShowCaption = caption,
        };
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, view.Width, view.Height));
        return view;
    }

    private static WaveformView Loaded(AudioStream stream, bool caption = false)
    {
        WaveformView view = Make(caption);
        using (stream)
            view.SetAudio(stream.Info, WaveformPeaks.Compute(stream, WaveformView.PeakColumns));
        return view;
    }

    private static RecordingDrawingContext Paint(WaveformView view)
    {
        var ctx = new RecordingDrawingContext();
        view.PaintContentForTest(ctx, view.LocalContentBox());
        return ctx;
    }

    // The one-pixel columns of the waveform, the playhead left out.
    private static List<RecordingDrawingContext.RecordedRect> Columns(RecordingDrawingContext ctx) =>
        [.. ctx.Rects.Where(rect => rect.Op == "FillRectangle" && rect.W == 1 && rect.Color != Tokens.Foreground)];

    private static void Tick(WaveformView view) => ((IFrameTickable)view).OnFrameTick(16);
}
