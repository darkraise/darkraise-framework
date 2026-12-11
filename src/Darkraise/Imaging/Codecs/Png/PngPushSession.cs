using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Png;

// An APNG written one frame at a time: frame 0's own form (no reduction across frames, which needs every frame), an
// acTL whose frame count is patched at Finish, frame 0 as the IDAT image and each later frame's changed region as fdAT,
// exactly as PngCodec.Encode crops them. Each frame is written as it is added; the session keeps an owned copy of the
// previous frame to find the next frame's changed region, and retains no encoded bytes. The output must be seekable.
internal sealed class PngPushSession : IPushEncodeSession
{
    private readonly Stream _output;
    private readonly PngEncoderOptions _options;
    private readonly CancellationToken _ct;
    private readonly long _start;

    private PngImageWriter? _writer;
    private byte[]? _previousArray;
    private PixelBuffer? _previous;
    private int _count;
    private int _sequence;
    private bool _finished;

    internal PngPushSession(Stream output, PngEncoderOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        if (!output.CanSeek || !output.CanWrite)
            throw new ArgumentException("An APNG pushed frame by frame needs a writable, seekable output.", nameof(output));
        if (options.ColorType is not null || options.BitDepth is not null)
            throw new NotSupportedException(
                "Pushed APNG frames are written in their own form; leave ColorType and BitDepth unset."
            );
        _output = output;
        _options = options;
        _ct = cancellationToken;
        _start = output.Position;
    }

    public long Add(EncodeFrame frame)
    {
        if (_finished)
            throw new InvalidOperationException("The APNG sequence has been finished.");
        _ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(frame);
        PixelBuffer buffer = frame.Buffer;
        (ushort Num, ushort Den) delay = PngCodec.Delay(frame.Delay, _count, nameof(frame));
        if (_previous is null)
        {
            PngCodec.CheckFormat(buffer.Format, nameof(frame));
            PngForm form = PngImageWriter.OwnForm(buffer.Format);
            PngCodec.WriteHead(_output, buffer, form, _options.Interlace, (0, _options.LoopCount), _options.Metadata, null, null);
            _writer = new PngImageWriter(form, buffer.Format, null);
            PngCodec.WriteFctl(_output, _sequence++, new RectI(0, 0, buffer.Width, buffer.Height), delay);
            PngCodec.WriteIdat(_output, _writer, buffer, _options.Interlace, _ct);
            _previous = Copy(buffer);
        }
        else
        {
            Check(buffer, nameof(frame));
            RectI region = PngFrameBuffer.Changed(_previous, buffer, _ct);
            PngCodec.WriteFctl(_output, _sequence++, region, delay);
            using (PixelBuffer cropped = PngFrameBuffer.Crop(buffer, region))
                _sequence = PngCodec.WriteFdat(_output, _writer!, cropped, _options.Interlace, _sequence, _ct);
            CopyRows(buffer, _previous);
        }
        _count++;
        return 0;
    }

    public void Finish()
    {
        if (_finished)
            throw new InvalidOperationException("The APNG sequence has been finished.");
        _finished = true;
        if (_count == 0)
            throw new InvalidOperationException("There is no frame to encode: Add was never called.");
        PngCodec.WriteChunk(_output, "IEND"u8, []);

        // The acTL's frame count, then its CRC over the type and both fields.
        long end = _output.Position;
        Span<byte> actl = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(actl, _count);
        BinaryPrimitives.WriteInt32BigEndian(actl[4..], _options.LoopCount);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.Compute("acTL"u8, actl));
        _output.Position = _start + PngCodec.ActlOffset + 8;
        _output.Write(actl[..4]);
        _output.Position = _start + PngCodec.ActlOffset + 8 + 8;
        _output.Write(crc);
        _output.Position = end;
    }

    public void Dispose()
    {
        _previous?.Dispose();
        _previous = null;
        if (_previousArray is not null)
            CodecBuffers.Return(_previousArray);
        _previousArray = null;
    }

    private void Check(PixelBuffer buffer, string paramName)
    {
        PixelBuffer first = _previous!;
        if (buffer.Format != first.Format)
            throw new ArgumentException(
                $"Frame {_count} is {buffer.Format}; every frame must be frame 0's {first.Format}.",
                paramName
            );
        if (buffer.Width != first.Width || buffer.Height != first.Height)
            throw new ArgumentException(
                $"Frame {_count} is {buffer.Width}x{buffer.Height}; every frame must be frame 0's {first.Width}x{first.Height}.",
                paramName
            );
    }

    private PixelBuffer Copy(PixelBuffer source)
    {
        int rowBytes = source.Format.MinStride(0, source.Width);
        _previousArray = CodecBuffers.Rent(rowBytes * source.Height);
        PixelBuffer copy = PixelBuffer.Wrap(
            _previousArray.AsMemory(0, rowBytes * source.Height),
            source.Width,
            source.Height,
            source.Format,
            rowBytes
        );
        CopyRows(source, copy);
        return copy;
    }

    private void CopyRows(PixelBuffer source, PixelBuffer target)
    {
        int rowBytes = source.Format.MinStride(0, source.Width);
        for (int y = 0; y < source.Height; y++)
        {
            if (y % PngCodec.BandRows == 0)
                _ct.ThrowIfCancellationRequested();
            source.GetRow(0, y)[..rowBytes].CopyTo(target.GetRow(0, y));
        }
    }
}
