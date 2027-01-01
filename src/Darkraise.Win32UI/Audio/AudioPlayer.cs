using Darkraise.Audio;
using Darkraise.Imaging;

namespace Darkraise.Win32UI.Audio;

/// <summary>What an <see cref="AudioPlayer"/> is doing.</summary>
public enum AudioPlayerState
{
    /// <summary>Not playing; <see cref="AudioPlayer.IsPlaying"/> starts it.</summary>
    Paused,

    /// <summary>Playing.</summary>
    Playing,

    /// <summary>There is no audio output device; the player waits for one, paused.</summary>
    NoDevice,

    /// <summary>The stream could not be decoded or the device refused it; <see cref="AudioPlayer.Error"/> says why.</summary>
    Failed,
}

/// <summary>
/// Plays an <see cref="AudioStream"/> on the default render device through WASAPI in shared mode, on a thread of its
/// own, which alone reads the stream. Windows converts the stream's rate and channels to the device's. The player
/// follows a change of the default device within <see cref="DeviceCheckMilliseconds"/>, from the frame heard. Its
/// members may be called from any thread; it raises no events, so a view polls <see cref="Position"/> and
/// <see cref="State"/>.
/// </summary>
public sealed class AudioPlayer : IDisposable
{
    /// <summary>How often the player asks which device is the default.</summary>
    public const int DeviceCheckMilliseconds = 500;

    private const int StepMilliseconds = 10;
    private const int ChunkFrames = 1024;

    private readonly AudioStream _stream;
    private readonly IAudioOutput _output;
    private readonly int _channels;
    private readonly float[] _buffer;
    private readonly Thread? _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly CancellationTokenSource _disposing = new();

    // Set by callers, read by the render thread.
    private volatile bool _wantPlaying;
    private volatile bool _loop;
    private volatile float _volume = 1;
    private long _seekRequest = -1;

    // Set by the render thread, read by callers.
    private long _position;
    private long _learnedFrameCount = -1;
    private volatile AudioPlayerState _state = AudioPlayerState.Paused;
    private volatile string? _error;

    // The render thread's own.
    private readonly List<(long Start, long Length)> _segments = [];
    private bool _open;
    private bool _playing;
    private bool _drained;
    private long _nextDeviceCheck = long.MinValue;
    private bool _disposed;

    /// <summary>Creates a paused player at the stream's start; the player owns the stream and disposes it.</summary>
    /// <param name="stream">The stream, read by the player alone from now on.</param>
    public AudioPlayer(AudioStream stream)
        : this(stream, new WasapiOutput(), startThread: true) { }

    internal AudioPlayer(AudioStream stream, IAudioOutput output, bool startThread)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        _output = output;
        _channels = stream.Info.Channels;
        _buffer = new float[ChunkFrames * _channels];
        _position = stream.Position;
        if (!startThread)
            return;

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Audio player",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    /// <summary>What the stream holds.</summary>
    public AudioStreamInfo Info => _stream.Info;

    /// <summary>The stream's frame count, or once it has been played to its end the frames it held; null until then.</summary>
    public long? FrameCount =>
        Info.FrameCount ?? (Interlocked.Read(ref _learnedFrameCount) is >= 0 and var learned ? learned : null);

    /// <summary>The frame being heard, or where playback starts when paused.</summary>
    public long Position => Interlocked.Read(ref _position);

    /// <summary>What the player is doing.</summary>
    public AudioPlayerState State => _state;

    /// <summary>Why the player failed, when <see cref="State"/> is <see cref="AudioPlayerState.Failed"/>.</summary>
    public string? Error => _error;

    /// <summary>
    /// Whether the player plays. Set it to play or pause; it turns false at the end unless <see cref="Loop"/> is on, with no
    /// device and on a failure. Playing from the end starts over.
    /// </summary>
    public bool IsPlaying
    {
        get => _wantPlaying;
        set
        {
            _wantPlaying = value;
            _wake.Set();
        }
    }

    /// <summary>The gain from 0 (silent) to 1 (as decoded); the frames already queued keep the gain they had.</summary>
    public float Volume
    {
        get => _volume;
        set => _volume = float.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
    }

    /// <summary>Whether playback goes on from the start at the end.</summary>
    public bool Loop
    {
        get => _loop;
        set => _loop = value;
    }

    /// <summary>Moves playback to <paramref name="frame"/>, or to the end past it; what was queued is dropped.</summary>
    /// <param name="frame">The frame to hear next.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frame"/> is negative.</exception>
    public void Seek(long frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        if (FrameCount is long count)
            frame = Math.Min(frame, count);
        Interlocked.Exchange(ref _seekRequest, frame);
        Interlocked.Exchange(ref _position, frame);
        _wake.Set();
    }

    /// <summary>Stops the sound at once, then releases the device and the stream.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _disposing.Cancel();
        if (_thread is not null)
        {
            _wake.Set();
            _thread.Join();
        }
        else
        {
            Release();
        }
        _wake.Dispose();
        _disposing.Dispose();
    }

    internal void StepForTest(long now) => Step(now);

    private void Run()
    {
        // The device is a COM object of this thread's apartment.
        _ = Imaging.Wic.CoInitializeEx(0, 0);
        try
        {
            while (!_disposing.IsCancellationRequested)
            {
                Step(Environment.TickCount64);
                _wake.WaitOne(StepMilliseconds);
            }
        }
        finally
        {
            Release();
        }
    }

    private void Release()
    {
        _output.Dispose();
        _stream.Dispose();
    }

    private void Step(long now)
    {
        if (_state == AudioPlayerState.Failed)
            return;
        try
        {
            try
            {
                Advance(now);
            }
            catch (AudioDeviceLostException)
            {
                Reopen();
            }
        }
        catch (AudioDeviceLostException)
        {
            // Lost again while it was being reopened. The next step tries anew, and _wantPlaying makes it play on.
            _output.Close();
            _open = false;
            _playing = false;
            _nextDeviceCheck = now;
        }
        catch (OperationCanceledException) when (_disposing.IsCancellationRequested) { }
        catch (Exception exception) when (exception is FileFormatException or InvalidOperationException or IOException)
        {
            Fail(exception.Message);
        }
    }

    private void Advance(long now)
    {
        CheckDevice(now);
        if (!_open)
        {
            _wantPlaying = false;
            _playing = false;
            _state = AudioPlayerState.NoDevice;
            return;
        }

        long seek = Interlocked.Exchange(ref _seekRequest, -1);
        if (seek >= 0)
            Restart(seek);

        if (_wantPlaying && !_playing)
        {
            if (AtEnd())
                Restart(0);
            _playing = true;
            Fill();
            _output.Start();
        }
        else if (!_wantPlaying && _playing)
        {
            _output.Stop();
            _playing = false;
        }

        int queued = _playing ? Fill() : _output.QueuedFrames();
        if (_playing && _drained && queued == 0)
        {
            _output.Stop();
            _playing = false;
            _wantPlaying = false;
        }
        UpdatePosition(queued);
        _state = _playing ? AudioPlayerState.Playing : AudioPlayerState.Paused;
    }

    private void CheckDevice(long now)
    {
        if (now < _nextDeviceCheck)
            return;
        _nextDeviceCheck = now + DeviceCheckMilliseconds;
        if (!_open)
        {
            if (_output.DefaultDeviceId() is not null)
                Reopen();
        }
        else if (_output.DefaultDeviceId() != _output.DeviceId)
        {
            Reopen();
        }
    }

    // Opens the default device and goes on from the frame heard; with no device, waits paused there.
    private void Reopen()
    {
        long heard = Position;
        _open = _output.Open(_stream.Info.SampleRate, _channels);
        if (!_open)
        {
            _playing = false;
            _wantPlaying = false;
            _state = AudioPlayerState.NoDevice;
            return;
        }

        bool playing = _playing;
        _playing = false;
        Restart(heard);
        if (playing)
        {
            _playing = true;
            Fill();
            _output.Start();
        }
        _state = _playing ? AudioPlayerState.Playing : AudioPlayerState.Paused;
    }

    private void Restart(long frame)
    {
        _output.Stop();
        _output.Reset();
        _stream.Seek(frame, _disposing.Token);
        _segments.Clear();
        _segments.Add((_stream.Position, 0));
        _drained = false;
        Interlocked.Exchange(ref _position, _stream.Position);
        if (_playing)
        {
            Fill();
            _output.Start();
        }
    }

    private bool AtEnd() => _drained || (FrameCount is long count && Position >= count);

    // Tops the device's buffer up from the stream; returns the frames queued after.
    private int Fill()
    {
        int queued = _output.QueuedFrames();
        int free = _output.BufferFrames - queued;
        while (free > 0 && !_drained)
        {
            int frames = _stream.Read(_buffer.AsSpan(0, Math.Min(free, ChunkFrames) * _channels), _disposing.Token);
            if (frames == 0)
            {
                Interlocked.Exchange(ref _learnedFrameCount, _stream.Position);
                if (!_loop || _stream.Position == 0)
                {
                    _drained = true;
                    break;
                }
                _stream.Seek(0, _disposing.Token);
                _segments.Add((0, 0));
                continue;
            }

            Span<float> samples = _buffer.AsSpan(0, frames * _channels);
            float volume = _volume;
            if (volume != 1)
            {
                foreach (ref float sample in samples)
                    sample *= volume;
            }
            _output.Write(samples);
            (long start, long length) = _segments[^1];
            _segments[^1] = (start, length + frames);
            free -= frames;
            queued += frames;
        }
        return queued;
    }

    // The frame heard is the one the device reached in what was written since the last restart.
    private void UpdatePosition(int queued)
    {
        long heard = -queued;
        foreach ((_, long length) in _segments)
            heard += length;
        while (_segments.Count > 1 && heard >= _segments[0].Length)
        {
            heard -= _segments[0].Length;
            _segments.RemoveAt(0);
        }
        (long start, long segmentLength) = _segments[0];
        Interlocked.Exchange(ref _position, start + Math.Min(Math.Max(heard, 0), segmentLength));
    }

    private void Fail(string message)
    {
        _error = message;
        _state = AudioPlayerState.Failed;
        _wantPlaying = false;
        _playing = false;
        try
        {
            _output.Stop();
        }
        catch (Exception exception) when (exception is AudioDeviceLostException or InvalidOperationException) { }
    }
}
