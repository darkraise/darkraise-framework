using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.WebP;

/// <summary>
/// Writes an animated WebP frame by frame from straight BGRA8, encoding each frame as a still through a WebP
/// <see cref="IImageCodec"/>. Every frame covers the full canvas at 0, 0 with no blending and dispose none, so
/// a frame never shows the previous one through its transparent pixels. The RIFF size is patched by
/// <see cref="Finish"/>, which is why the stream must be seekable. Disposing never patches and never closes the
/// stream.
/// </summary>
public sealed class WebPAnimationWriter : IDisposable
{
    private const int MaxSide = 16_383;
    private const int MaxDurationMs = 0xFF_FFFF;
    private const byte NoBlendDisposeNone = 0x02;

    private readonly Stream _output;
    private readonly long _start;
    private readonly SizeI _canvas;
    private readonly IImageCodec _webP;
    private readonly EncoderOptions _options;
    private int _frames;
    private bool _finished;
    private bool _disposed;

    public WebPAnimationWriter(Stream output, SizeI canvas, IImageCodec webP, EncoderOptions options, bool loopForever)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(webP);
        ArgumentNullException.ThrowIfNull(options);
        if (!output.CanSeek)
            throw new ArgumentException("An animated WebP needs a seekable stream.", nameof(output));
        if (canvas.Width is < 1 or > MaxSide || canvas.Height is < 1 or > MaxSide)
            throw new ArgumentOutOfRangeException(nameof(canvas), canvas, "A WebP side must be 1 to 16,383 pixels.");
        _output = output;
        _start = output.Position;
        _canvas = canvas;
        _webP = webP;
        _options = options;

        Span<byte> header = stackalloc byte[12 + 18 + 14];
        "RIFF"u8.CopyTo(header);
        "WEBP"u8.CopyTo(header[8..]);
        "VP8X"u8.CopyTo(header[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 10);
        header[20] = WebPContainer.AnimationFlag | WebPContainer.AlphaFlag;
        WebPContainer.WriteU24(header[24..], canvas.Width - 1);
        WebPContainer.WriteU24(header[27..], canvas.Height - 1);
        "ANIM"u8.CopyTo(header[30..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[34..], 6);
        BinaryPrimitives.WriteUInt16LittleEndian(header[42..], (ushort)(loopForever ? 0 : 1));
        _output.Write(header);
    }

    public void AddFrame(ReadOnlySpan<byte> bgraStraight, int durationMs, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
            throw new InvalidOperationException("The animated WebP is already finished.");
        if (bgraStraight.Length != _canvas.Width * _canvas.Height * 4)
            throw new ArgumentException($"Expected {_canvas.Width * _canvas.Height * 4} bytes of BGRA.", nameof(bgraStraight));
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(durationMs, MaxDurationMs);

        byte[] still = EncodeStill(bgraStraight, cancellationToken);
        WebPContainerInfo info;
        try
        {
            info = WebPContainer.Read((ReadOnlyMemory<byte>)still);
        }
        catch (MalformedFileException e)
        {
            throw new InvalidOperationException("The WebP encoder returned a malformed file.", e);
        }
        if (info.Animated || info.Canvas != _canvas)
            throw new InvalidOperationException("The WebP encoder did not return a still image of the canvas size.");

        var kept = WebPContainer
            .TopLevelChunks((ReadOnlyMemory<byte>)still)
            .FindAll(c => c.Id == WebPContainer.AlphId || c.Id == WebPContainer.Vp8Id || c.Id == WebPContainer.Vp8lId);
        int payload = 16;
        foreach (RiffChunk chunk in kept)
            payload += WebPContainer.PaddedSize(chunk);

        Span<byte> anmf = stackalloc byte[8 + 16];
        "ANMF"u8.CopyTo(anmf);
        BinaryPrimitives.WriteUInt32LittleEndian(anmf[4..], (uint)payload);
        WebPContainer.WriteU24(anmf[14..], _canvas.Width - 1);
        WebPContainer.WriteU24(anmf[17..], _canvas.Height - 1);
        WebPContainer.WriteU24(anmf[20..], durationMs);
        anmf[23] = NoBlendDisposeNone;
        _output.Write(anmf);
        foreach (RiffChunk chunk in kept)
        {
            _output.Write(still.AsSpan(checked((int)chunk.DataOffset - 8), checked(8 + (int)chunk.Size)));
            if ((chunk.Size & 1) != 0)
                _output.WriteByte(0);
        }
        _frames++;
    }

    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
            throw new InvalidOperationException("The animated WebP is already finished.");
        if (_frames == 0)
            throw new InvalidOperationException("An animated WebP needs at least one frame.");
        long end = _output.Position;
        long riffSize = end - _start - 8;
        if (riffSize > uint.MaxValue)
            throw new InvalidOperationException("The animated WebP is larger than a RIFF file can hold.");
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)riffSize);
        _output.Position = _start + 4;
        _output.Write(size);
        _output.Position = end;
        _finished = true;
    }

    public void Dispose() => _disposed = true;

    private byte[] EncodeStill(ReadOnlySpan<byte> bgraStraight, CancellationToken cancellationToken)
    {
        byte[] pixels = bgraStraight.ToArray();
        var frame = new EncodeFrame(PixelBuffer.Wrap(pixels, _canvas.Width, _canvas.Height, PixelFormat.Bgra8, _canvas.Width * 4));
        using var still = new MemoryStream();
        _webP.Encode([frame], still, _options, cancellationToken);
        return still.ToArray();
    }
}
