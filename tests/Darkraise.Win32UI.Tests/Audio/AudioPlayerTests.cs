using Darkraise.Audio;
using Darkraise.Win32UI.Audio;

namespace Darkraise.Win32UI.Tests.Audio;

public sealed class AudioPlayerTests : IDisposable
{
    private readonly FakeOutput _output = new();
    private long _now;

    public void Dispose() => _output.Dispose();

    [Fact]
    public void ANewPlayer_IsPausedAtTheStart_AndWritesNothing()
    {
        using AudioPlayer player = Player(new RampStream(1000));

        Step(player);

        Assert.Equal(AudioPlayerState.Paused, player.State);
        Assert.False(player.IsPlaying);
        Assert.Equal(0, player.Position);
        Assert.Empty(_output.Queued);
    }

    [Fact]
    public void Playing_FillsTheBuffer_AtTheVolume()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.Volume = 0.5f;

        player.IsPlaying = true;
        Step(player);

        Assert.Equal(AudioPlayerState.Playing, player.State);
        Assert.True(_output.Started);
        Assert.Equal(_output.BufferFrames, _output.Queued.Count);
        Assert.Equal(RampStream.Sample(10) * 0.5f, _output.Queued[10]);
    }

    [Fact]
    public void ThePosition_IsTheFrameHeard_NotTheFrameWritten()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);

        _output.Consume(30);
        Step(player);

        Assert.Equal(30, player.Position);
        Assert.Equal(_output.BufferFrames, _output.Queued.Count);
    }

    [Fact]
    public void Pausing_StopsTheOutput_AndKeepsThePosition()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);
        _output.Consume(40);
        Step(player);

        player.IsPlaying = false;
        Step(player);

        Assert.False(_output.Started);
        Assert.Equal(40, player.Position);
        Assert.Equal(AudioPlayerState.Paused, player.State);
    }

    [Fact]
    public void TheEnd_PausesThere_AndPlayingAgainStartsOver()
    {
        using AudioPlayer player = Player(new RampStream(150));
        player.IsPlaying = true;
        PlayOut(player, 150);

        Assert.False(player.IsPlaying);
        Assert.Equal(150, player.Position);
        Assert.Equal(150, _output.Heard.Count);

        player.IsPlaying = true;
        Step(player);

        Assert.Equal(RampStream.Sample(0), _output.Queued[0]);
        Assert.Equal(0, player.Position);
    }

    [Fact]
    public void Looping_WrapsToTheStart_WithoutAGap()
    {
        using AudioPlayer player = Player(new RampStream(150));
        player.Loop = true;
        player.IsPlaying = true;

        PlayOut(player, 180);

        Assert.True(player.IsPlaying);
        Assert.Equal(RampStream.Sample(149), _output.Heard[149]);
        Assert.Equal(RampStream.Sample(0), _output.Heard[150]);
        Assert.Equal(30, player.Position);
    }

    [Fact]
    public void Seeking_WhilePlaying_DropsWhatWasQueued()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);

        player.Seek(500);
        Assert.Equal(500, player.Position);
        Step(player);

        Assert.Equal(RampStream.Sample(500), _output.Queued[0]);
        Assert.Equal(500, player.Position);
        Assert.True(_output.Started);
    }

    [Fact]
    public void Seeking_PastTheEnd_GoesToTheEnd()
    {
        using AudioPlayer player = Player(new RampStream(100));

        player.Seek(5000);
        Step(player);

        Assert.Equal(100, player.Position);
    }

    [Fact]
    public void ANewDefaultDevice_TakesOverFromTheFrameHeard()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);
        _output.Consume(25);
        Step(player);

        _output.Default = "speakers-2";
        _now += AudioPlayer.DeviceCheckMilliseconds;
        Step(player);

        Assert.Equal("speakers-2", _output.DeviceId);
        Assert.Equal(RampStream.Sample(25), _output.Queued[0]);
        Assert.True(_output.Started);
        Assert.Equal(25, player.Position);
    }

    [Fact]
    public void TheDeviceIsNotCheckedMoreOftenThanItsInterval()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);

        _output.Default = "speakers-2";
        _now += AudioPlayer.DeviceCheckMilliseconds - 1;
        Step(player);

        Assert.Equal("speakers-1", _output.DeviceId);
    }

    [Fact]
    public void ALostDevice_IsReopened_AtTheFrameHeard()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);
        _output.Consume(10);
        Step(player);

        _output.Lost = true;
        Step(player);

        Assert.Equal(2, _output.Opened);
        Assert.Equal(RampStream.Sample(10), _output.Queued[0]);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void WithNoDevice_PlayIsRefused_UntilOneAppears()
    {
        _output.Default = null;
        using AudioPlayer player = Player(new RampStream(1000));
        Step(player);

        player.IsPlaying = true;
        Step(player);

        Assert.Equal(AudioPlayerState.NoDevice, player.State);
        Assert.False(player.IsPlaying);

        _output.Default = "speakers-1";
        _now += AudioPlayer.DeviceCheckMilliseconds;
        Step(player);

        Assert.Equal(AudioPlayerState.Paused, player.State);
    }

    [Fact]
    public void ADeviceThatGoesAway_PausesWhereItWas()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);
        _output.Consume(15);
        Step(player);

        _output.Default = null;
        _output.Lost = true;
        Step(player);

        Assert.Equal(AudioPlayerState.NoDevice, player.State);
        Assert.False(player.IsPlaying);
        Assert.Equal(15, player.Position);
    }

    [Fact]
    public void ALostDevice_WhoseSuccessorDoesNotOpen_FailsThePlayer()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);

        _output.Lost = true;
        _output.RefusesOpen = new InvalidOperationException("in use");
        Step(player);

        Assert.Equal(AudioPlayerState.Failed, player.State);
        Assert.Equal("in use", player.Error);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public void ADeviceLostAgainWhileItIsReopened_IsReopenedByTheNextStep_AndPlaysOn()
    {
        using AudioPlayer player = Player(new RampStream(1000));
        player.IsPlaying = true;
        Step(player);
        _output.Consume(10);
        Step(player);

        _output.Lost = true;
        _output.LostWhenOpened = 1;
        Step(player);

        Assert.True(_output.Closed);
        Assert.True(player.IsPlaying);
        Assert.Equal(10, player.Position);

        Step(player);

        Assert.Equal(AudioPlayerState.Playing, player.State);
        Assert.Equal(RampStream.Sample(10), _output.Queued[0]);
        Assert.True(_output.Started);
    }

    [Fact]
    public void ALostDevice_WhoseStreamCannotGoBack_FailsThePlayer_WithItsReason()
    {
        var stream = new RampStream(1000);
        using AudioPlayer player = Player(stream);
        player.IsPlaying = true;
        Step(player);

        stream.SeekFails = true;
        _output.Lost = true;
        Step(player);

        Assert.Equal(AudioPlayerState.Failed, player.State);
        Assert.Equal("bad seek", player.Error);
    }

    [Fact]
    public void AFailure_KeepsItsReason_WhenTheDeviceDoesNotStopEither()
    {
        using AudioPlayer player = Player(new RampStream(1000, failAt: 50));
        Step(player);

        player.IsPlaying = true;
        _output.RefusesStop = new InvalidOperationException("no stop");

        Step(player);

        Assert.Equal(AudioPlayerState.Failed, player.State);
        Assert.Equal("bad packet", player.Error);
    }

    [Fact]
    public void MalformedData_FailsThePlayer_WithItsReason()
    {
        using AudioPlayer player = Player(new RampStream(1000, failAt: 50));
        player.IsPlaying = true;

        Step(player);

        Assert.Equal(AudioPlayerState.Failed, player.State);
        Assert.Equal("bad packet", player.Error);
        Assert.False(player.IsPlaying);
        Assert.False(_output.Started);
    }

    [Fact]
    public void TheVolume_IsKeptBetweenSilenceAndFull()
    {
        using AudioPlayer player = Player(new RampStream(10));

        player.Volume = 2;
        Assert.Equal(1, player.Volume);
        player.Volume = -1;
        Assert.Equal(0, player.Volume);
    }

    [Fact]
    public void Disposing_ClosesTheOutput_AndTheStream()
    {
        var stream = new RampStream(1000);
        AudioPlayer player = Player(stream);
        player.IsPlaying = true;
        Step(player);

        player.Dispose();

        Assert.True(_output.Closed);
        Assert.True(stream.Disposed);
    }

    [Fact]
    public void AStreamOfUnknownLength_LearnsItAtTheEnd()
    {
        using AudioPlayer player = Player(new RampStream(120, knownLength: false));
        Assert.Null(player.FrameCount);

        player.IsPlaying = true;
        PlayOut(player, 120);

        Assert.Equal(120, player.FrameCount);
    }

    private AudioPlayer Player(RampStream stream) => new(stream, _output, startThread: false);

    private void Step(AudioPlayer player) => player.StepForTest(_now);

    // Lets the device play frame by frame chunks until it has heard the frames, or the player stops.
    private void PlayOut(AudioPlayer player, int frames)
    {
        Step(player);
        while (_output.Heard.Count < frames && (player.IsPlaying || _output.Queued.Count > 0))
        {
            _output.Consume(Math.Min(17, frames - _output.Heard.Count));
            Step(player);
        }
    }
}
