using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// A raw file's stored samples, decompressed and otherwise as the camera wrote them. A format reader creates and fills it
/// and hands it to the caller, who disposes it. Several threads may use different rows at once.
/// </summary>
internal sealed class RawFrame : IDisposable
{
    private byte[]? _samples;

    private RawFrame(byte[] samples, int width, int height, int channels, bool isFloat, RawFrameFacts facts)
    {
        _samples = samples;
        Width = width;
        Height = height;
        Channels = channels;
        IsFloat = isFloat;
        Facts = facts;
    }

    /// <summary>The width of the stored picture, masked borders included.</summary>
    public int Width { get; }

    /// <summary>The height of the stored picture, masked borders included.</summary>
    public int Height { get; }

    /// <summary>1 for a mosaic or a monochrome sensor; 3, interleaved red, green and blue, for a picture without a mosaic.</summary>
    public int Channels { get; }

    /// <summary>Whether the samples are 32-bit floats rather than 16-bit unsigned integers.</summary>
    public bool IsFloat { get; }

    /// <summary>
    /// What the reader knows of the picture. Black may be measured on the decoded samples, so a reader may set the facts again
    /// until it hands the frame over; nobody does afterwards.
    /// </summary>
    public RawFrameFacts Facts { get; set; }

    /// <summary>
    /// Checks the size against <paramref name="limits"/>, then rents the samples. They hold whatever the buffer held
    /// before: the reader writes or clears every row.
    /// </summary>
    /// <exception cref="MalformedFileException">A side is shorter than 1.</exception>
    /// <exception cref="ImageLimitExceededException">The picture passes a limit.</exception>
    public static RawFrame Create(int width, int height, int channels, bool isFloat, RawFrameFacts facts, DecodeLimits limits)
    {
        if (width < 1 || height < 1)
            throw new MalformedFileException($"A raw picture of {width}x{height} samples is not possible.");

        limits.CheckImage(width, height);
        long bytes = checked((long)width * height * channels * (isFloat ? sizeof(float) : sizeof(ushort)));
        long most = Math.Min(limits.MaxDecompressedBytes, Array.MaxLength);
        if (bytes > most)
        {
            throw new ImageLimitExceededException(
                $"The raw picture {width}x{height} with {channels} channels needs {bytes} bytes; the most a decode may hold is {most}."
            );
        }

        return new RawFrame(CodecBuffers.Rent((int)bytes), width, height, channels, isFloat, facts);
    }

    /// <summary>One row of an integer frame.</summary>
    public Span<ushort> Row(int y) => MemoryMarshal.Cast<byte, ushort>(RowBytes(y, sizeof(ushort)));

    /// <summary>One row of a floating-point frame.</summary>
    public Span<float> FloatRow(int y) => MemoryMarshal.Cast<byte, float>(RowBytes(y, sizeof(float)));

    /// <summary>
    /// Hands the samples to the caller, who gives them back to <see cref="CodecBuffers"/>; rows follow each other without a
    /// gap. The frame has none afterwards.
    /// </summary>
    public byte[] TakeSamples()
    {
        byte[] samples = _samples ?? throw new ObjectDisposedException(nameof(RawFrame));
        _samples = null;
        return samples;
    }

    public void Dispose()
    {
        if (_samples is null)
            return;

        CodecBuffers.Return(_samples);
        _samples = null;
    }

    private Span<byte> RowBytes(int y, int sampleSize)
    {
        ObjectDisposedException.ThrowIf(_samples is null, this);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)y, (uint)Height, nameof(y));
        int stride = Width * Channels * sampleSize;
        return _samples.AsSpan(y * stride, stride);
    }
}
