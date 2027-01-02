using Darkraise.Audio;
using Darkraise.Imaging;
using Darkraise.Win32UI.Audio;

namespace Darkraise.Win32UI.Tests.Audio;

internal sealed class FakeOutput : IAudioOutput
{
    public string? Default { get; set; } = "speakers-1";

    public string? DeviceId { get; private set; }

    public int BufferFrames => 64;

    public List<float> Queued { get; } = [];

    public List<float> Heard { get; } = [];

    public bool Started { get; private set; }

    public bool Lost { get; set; }

    public bool Closed { get; private set; }

    public int Opened { get; private set; }

    public Exception? RefusesOpen { get; set; }

    /// <summary>How many devices from the next one opened are lost at their first use.</summary>
    public int LostWhenOpened { get; set; }

    public Exception? RefusesStop { get; set; }

    public string? DefaultDeviceId() => Default;

    public bool Open(int sampleRate, int channels)
    {
        Close();
        if (Default is null)
            return false;
        if (RefusesOpen is { } refusal)
            throw refusal;
        (DeviceId, Lost, Closed) = (Default, LostWhenOpened > 0, false);
        LostWhenOpened = Math.Max(0, LostWhenOpened - 1);
        Opened++;
        return true;
    }

    public int QueuedFrames() => Lost ? throw new AudioDeviceLostException() : Queued.Count;

    public void Write(ReadOnlySpan<float> samples)
    {
        if (Lost)
            throw new AudioDeviceLostException();
        Assert.True(Queued.Count + samples.Length <= BufferFrames);
        Queued.AddRange(samples.ToArray());
    }

    public void Start() => Started = true;

    public void Stop() => Started = RefusesStop is { } refusal ? throw refusal : false;

    public void Reset() => Queued.Clear();

    public void Close()
    {
        Queued.Clear();
        Started = false;
        DeviceId = null;
        Closed = true;
    }

    public void Consume(int frames)
    {
        frames = Math.Min(frames, Queued.Count);
        Heard.AddRange(Queued.Take(frames));
        Queued.RemoveRange(0, frames);
    }

    public void Dispose() => Close();
}

// Mono frames whose sample tells their index.
internal sealed class RampStream(int frames, int failAt = -1, bool knownLength = true)
    : AudioStream(new AudioStreamInfo("Test", 1000, 1, knownLength ? frames : null, null, null))
{
    private int _frame;

    public bool Disposed { get; private set; }

    public bool SeekFails { get; set; }

    public static float Sample(int frame) => frame / 10_000f;

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        if (failAt >= 0 && _frame + destination.Length > failAt)
            throw new FileFormatException("bad packet");
        int read = Math.Min(destination.Length, frames - _frame);
        for (int i = 0; i < read; i++)
            destination[i] = Sample(_frame + i);
        _frame += read;
        return read;
    }

    protected override long SeekFrames(long frame, CancellationToken cancellationToken) =>
        SeekFails ? throw new FileFormatException("bad seek") : _frame = (int)Math.Min(frame, frames);

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}

// Frames whose every sample is the same value, or with alternate the value and its negative frame by frame.
internal sealed class ConstantStream(
    int frames,
    int channels,
    float value,
    int sampleRate = 1000,
    bool knownLength = true,
    bool alternate = false
) : AudioStream(new AudioStreamInfo("PCM", sampleRate, channels, knownLength ? frames : null, null, 16))
{
    private int _frame;

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        int read = Math.Min(destination.Length / channels, frames - _frame);
        for (int f = 0; f < read; f++)
            destination.Slice(f * channels, channels).Fill(alternate && (_frame + f) % 2 == 1 ? -value : value);
        _frame += read;
        return read;
    }

    protected override long SeekFrames(long frame, CancellationToken cancellationToken) => _frame = (int)Math.Min(frame, frames);
}
