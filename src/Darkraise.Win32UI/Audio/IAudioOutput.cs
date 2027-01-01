namespace Darkraise.Win32UI.Audio;

/// <summary>
/// An audio device that takes interleaved float frames at a stream's rate and channel count. Every call comes from the
/// player's render thread.
/// </summary>
internal interface IAudioOutput : IDisposable
{
    /// <summary>The id of the device open, or null when none is.</summary>
    string? DeviceId { get; }

    /// <summary>The frames the device's buffer holds.</summary>
    int BufferFrames { get; }

    /// <summary>The id of the current default render device, or null when there is none.</summary>
    /// <exception cref="AudioDeviceLostException">The device went away while it was asked.</exception>
    string? DefaultDeviceId();

    /// <summary>Closes any device open, then opens the default one, stopped and empty.</summary>
    /// <returns>False when there is no device to open.</returns>
    /// <exception cref="AudioDeviceLostException">The device went away while it was opened.</exception>
    /// <exception cref="InvalidOperationException">The device refused the stream, such as one another program holds alone.</exception>
    bool Open(int sampleRate, int channels);

    /// <summary>The frames written and not yet played.</summary>
    /// <exception cref="AudioDeviceLostException">The device went away.</exception>
    int QueuedFrames();

    /// <summary>Queues whole frames; no more than <see cref="BufferFrames"/> less the queued frames.</summary>
    /// <exception cref="AudioDeviceLostException">The device went away.</exception>
    void Write(ReadOnlySpan<float> samples);

    /// <summary>Starts playing what is queued.</summary>
    void Start();

    /// <summary>Stops playing, keeping what is queued.</summary>
    void Stop();

    /// <summary>Drops what is queued; the device is stopped.</summary>
    void Reset();

    /// <summary>Closes the device open, if any.</summary>
    void Close();
}

/// <summary>The device a player was writing to went away, or stopped taking audio.</summary>
internal sealed class AudioDeviceLostException : Exception
{
    public AudioDeviceLostException()
        : base("The audio device went away.") { }
}
