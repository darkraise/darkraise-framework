using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>
/// Takes the rows an image codec decodes from one segment, brings their samples back to the file's depth and hands them to
/// the placer. The codecs widen every depth between their sample types to the full range of the wider one, but a raw file's
/// levels are numbers of its own depth.
/// </summary>
/// <param name="placer">The segment's places.</param>
/// <param name="buffer">Holds converted samples; any length from one sample on.</param>
/// <param name="bits">
/// The depth of the file or of the stream, whichever is larger, at most 16; or 0 for a floating-point frame, which takes a
/// stream's floats as they are.
/// </param>
internal sealed class RawCodecSink(RawSegmentPlacer placer, byte[] buffer, int bits) : IPixelSink
{
    private readonly uint _most = (1u << bits) - 1;
    private SampleType _type;
    private int _rowSamples;

    public void Begin(ImageHeader header)
    {
        PixelFormat format = header.Format;
        if (
            format
                is not {
                    ColorModel: ColorModel.Gray or ColorModel.Rgb,
                    AlphaMode: AlphaMode.None,
                    Layout: PixelLayout.Interleaved
                }
            || format.ChannelOrder == ChannelOrder.Bgr
            || format.SampleType == SampleType.Float16
        )
        {
            throw new UnsupportedFormatException($"A segment of a raw picture holds {format} pixels.");
        }

        _type = format.SampleType;
        _rowSamples = header.Extent.Width * (format.ColorModel == ColorModel.Rgb ? 3 : 1);
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        for (int i = 0; i < rowCount && !placer.IsFull; i++)
        {
            ReadOnlySpan<byte> row = rows[(i * stride)..];
            if (bits == 0)
            {
                placer.Write(MemoryMarshal.Cast<byte, float>(row)[.._rowSamples]);
            }
            else
            {
                Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(buffer.AsSpan());
                for (int first = 0; first < _rowSamples; first += samples.Length)
                {
                    Span<ushort> part = samples[..Math.Min(samples.Length, _rowSamples - first)];
                    ToIntegers(row, first, part);
                    placer.Write<ushort>(part);
                }
            }
        }
    }

    private void ToIntegers(ReadOnlySpan<byte> row, int first, Span<ushort> samples)
    {
        switch (_type)
        {
            case SampleType.UInt8:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = Rescale(row[first + i], byte.MaxValue);
                break;
            case SampleType.UInt16:
                ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(row).Slice(first, samples.Length);
                if (_most == ushort.MaxValue)
                {
                    words.CopyTo(samples);
                    break;
                }

                for (int i = 0; i < samples.Length; i++)
                    samples[i] = Rescale(words[i], ushort.MaxValue);
                break;
            default:
                ReadOnlySpan<float> floats = MemoryMarshal.Cast<byte, float>(row).Slice(first, samples.Length);
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = floats[i] > 0 ? (ushort)(Math.Min(floats[i], 1f) * _most + 0.5f) : (ushort)0;
                break;
        }
    }

    private ushort Rescale(uint value, uint range) => (ushort)((value * _most + range / 2) / range);
}
