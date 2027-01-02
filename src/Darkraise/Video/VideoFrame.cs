using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Video;

/// <summary>
/// One decoded picture of a video. Its samples can be read until it is disposed, and may then serve for a later picture; what is
/// not disposed only costs more memory.
/// </summary>
public sealed class VideoFrame : IDisposable
{
    private Picture? _picture;

    internal VideoFrame(Picture picture, int width, int height, int bitDepth, ChromaFormat chroma, CicpColour? color)
    {
        picture.Keep();
        (_picture, Width, Height, BitDepth, Chroma, Color) = (picture, width, height, bitDepth, chroma, color);
    }

    /// <summary>How many pixels it is wide.</summary>
    public int Width { get; }

    /// <summary>How many pixels it is high.</summary>
    public int Height { get; }

    /// <summary>How many bits a sample has: 8, 10 or 12, and up to 14 with H.264.</summary>
    public int BitDepth { get; }

    /// <summary>How many samples its colours have.</summary>
    public ChromaFormat Chroma { get; }

    /// <summary>What its colours mean, or null when the video does not say.</summary>
    public CicpColour? Color { get; internal set; }

    /// <summary>When it is shown.</summary>
    public TimeSpan Time { get; internal init; }

    /// <summary>How long it is shown; zero when that is not known.</summary>
    public TimeSpan Duration { get; internal init; }

    /// <summary>Whether it is a key picture, with which decoding can begin.</summary>
    public bool IsKey { get; internal init; }

    /// <summary>How many columns and rows of the picture stand before what is shown.</summary>
    internal int CropLeft { get; init; }

    internal int CropTop { get; init; }

    /// <summary>1 for a grey picture, else 3: the brightness (Y) and the two colours (U and V, or Cb and Cr).</summary>
    public int PlaneCount => Chroma == ChromaFormat.Monochrome ? 1 : 3;

    /// <summary>How many bytes a sample has in <see cref="CopyPlane"/>: one up to 8 bits, else two, the least first.</summary>
    public int BytesPerSample => BitDepth > 8 ? 2 : 1;

    /// <summary>Tells how many samples a plane has.</summary>
    /// <param name="plane">0 for the brightness, 1 and 2 for the colours.</param>
    public (int Width, int Height) GetPlaneSize(int plane)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)plane, (uint)PlaneCount, nameof(plane));
        if (plane == 0)
            return (Width, Height);
        return (
            Chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv422 ? (Width + 1) / 2 : Width,
            Chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv440 ? (Height + 1) / 2 : Height
        );
    }

    /// <summary>Copies the samples of a plane.</summary>
    /// <param name="plane">0 for the brightness, 1 and 2 for the colours.</param>
    /// <param name="target">Where they go.</param>
    /// <param name="stride">How many bytes lie between the beginnings of two rows there.</param>
    /// <exception cref="ObjectDisposedException">The frame was disposed.</exception>
    public void CopyPlane(int plane, Span<byte> target, int stride)
    {
        Picture picture = Live();
        (int width, int height) = GetPlaneSize(plane);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * BytesPerSample);
        (int left, int top) = StartOf(plane);
        for (int row = 0; row < height; row++)
        {
            Span<byte> to = target.Slice(row * stride, width * BytesPerSample);
            if (BytesPerSample == 1)
            {
                picture.CopyRow(plane, top + row, left, to);
                continue;
            }

            Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(to);
            picture.CopyRow(plane, top + row, left, samples);
            if (!BitConverter.IsLittleEndian)
                BinaryPrimitives.ReverseEndianness(samples, samples);
        }
    }

    /// <summary>Makes a picture of red, green and blue, or of grey, with 8 bits a sample, or 16 for more than 8.</summary>
    /// <remarks>
    /// Where nothing tells the colours, those of BT.709 are taken for 720 rows or more, and else those of BT.601. Brightness and
    /// colours are as the video has them: neither HDR nor wide colours are fitted to a screen.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The frame was disposed.</exception>
    /// <exception cref="UnsupportedFormatException">The colours are mixed in a way that is rare, such as BT.2020 with constant brightness.</exception>
    public PixelBuffer ToPixels() => FramePixels.Convert(this);

    /// <summary>Gives the samples back.</summary>
    public void Dispose()
    {
        Interlocked.Exchange(ref _picture, null)?.Release();
    }

    /// <summary>Copies the samples of a row.</summary>
    internal void CopyRow(int plane, int row, Span<ushort> target)
    {
        (int left, int top) = StartOf(plane);
        Live().CopyRow(plane, top + row, left, target);
    }

    /// <summary>The same picture for one more, who disposes it too; it is shown as long as this one when nothing else is said.</summary>
    internal VideoFrame Share(TimeSpan time, CicpColour? color, TimeSpan? duration = null) =>
        new(Live(), Width, Height, BitDepth, Chroma, color)
        {
            Time = time,
            Duration = duration ?? Duration,
            IsKey = IsKey,
            CropLeft = CropLeft,
            CropTop = CropTop,
        };

    internal ushort[] ReadPlane(int plane)
    {
        Picture picture = Live();
        (int width, int height) = GetPlaneSize(plane);
        var samples = new ushort[width * height];
        (int left, int top) = StartOf(plane);
        for (int row = 0; row < height; row++)
            picture.CopyRow(plane, top + row, left, samples.AsSpan(row * width, width));
        return samples;
    }

    private (int Left, int Top) StartOf(int plane) =>
        plane == 0
            ? (CropLeft, CropTop)
            : (
                Chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv422 ? CropLeft / 2 : CropLeft,
                Chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv440 ? CropTop / 2 : CropTop
            );

    private Picture Live()
    {
        Picture? picture = _picture;
        ObjectDisposedException.ThrowIf(picture is null, this);
        return picture;
    }
}
