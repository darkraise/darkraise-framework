// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/mux/anim_encode.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.WebP;

// One frame as libwebpmux holds it after WebPMuxPushFrame: its rectangle (offsets even, the size its bitstream
// declares), duration, blend and dispose methods, and the payloads WebPEncode wrote: the VP8 or VP8L payload unpadded
// and, beside VP8, the ALPH payload.
internal sealed record WebPEncodedFrame(
    int X,
    int Y,
    int Width,
    int Height,
    int DurationMs,
    bool Blend,
    bool DisposeToBackground,
    byte[] Image,
    bool Lossless,
    byte[]? Alph
);

// WebPAnimEncoder for the configuration WebPCodec uses: WebPAnimEncoderOptionsInit's defaults (bgcolor 0xffffffff,
// verbose 0) with allow_mixed 0 and minimize_size 0, every frame imported with use_argb, and the end always added with
// a NULL frame. The branches only allow_mixed or minimize_size reach are not ported (the colour-count heuristic of
// GenerateCandidates, last_config_reversed, DisableKeyframes for minimize_size, trying both dispose methods), nor is
// WebPAnimEncoderAssemble's average duration of a last frame no NULL frame ended. Assembly is WebPMuxWriter's; this
// class keeps the frames WebPMuxPushFrame would have pushed.
internal sealed class WebPAnimEncoder
{
    private const long DeltaInfinity = 1L << 32;
    private const int KeyframeNone = -1;
    private const int MaxCachedFrames = 30;
    private const int MaxDuration = 1 << 24;

    // This value is used to match a later call to WebPReplaceTransparentPixels(), making it a no-op for lossless.
    private const uint TransparentColor = 0x00000000;

    private const int LlDispNone = 0;
    private const int LlDispBg = 1;
    private const int LossyDispNone = 2;
    private const int LossyDispBg = 3;
    private const int CandidateCount = 4;

    // IncreasePreviousDuration's 1x1 transparent frames: the payloads of its lossless_1x1_bytes and lossy_1x1_bytes
    // files, and those files' sizes.
    private static readonly byte[] Lossless1x1 = [0x2f, 0x00, 0x00, 0x00, 0x10, 0x88, 0x88, 0x08];
    private static readonly byte[] Lossy1x1Alph = [0x00, 0x00];
    private static readonly byte[] Lossy1x1 =
    [
        0x30,
        0x01,
        0x00,
        0x9d,
        0x01,
        0x2a,
        0x01,
        0x00,
        0x01,
        0x00,
        0x02,
        0x00,
        0x34,
        0x25,
        0xa4,
        0x00,
        0x03,
        0x70,
        0x00,
        0xfe,
        0xfb,
        0xfd,
        0x50,
        0x00,
    ];
    private const int Lossless1x1FileSize = 28;
    private const int Lossy1x1FileSize = 72;

    private readonly int _canvasWidth;
    private readonly int _canvasHeight;
    private readonly int _kmin;
    private readonly int _kmax;

    private FrameRectangle _prevRect;
    private WebPEncoderOptions? _lastConfig;

    private uint[]? _currCanvas;
    private readonly uint[] _currCanvasCopy;
    private bool _currCanvasCopyModified;
    private readonly uint[] _prevCanvas;
    private readonly uint[] _prevCanvasDisposed;

    private readonly EncodedFrame[] _encodedFrames;
    private readonly int _size;
    private int _start;
    private int _count;
    private int _flushCount;

    private long _bestDelta;
    private int _keyframe;
    private int _countSinceKeyFrame;

    private int _prevTimestamp;
    private bool _prevCandidateUndecided;

    private bool _isFirstFrame;
    private bool _gotNullFrame;

    private int _inFrameCount;
    private int _outFrameCount;

    private readonly List<WebPEncodedFrame> _mux = [];
    private int _addedFrames;
    private int _candidates;

    // WebPAnimEncoderNew: kmin and kmax as WebPAnimEncoderOptions carries them, sanitized here.
    internal WebPAnimEncoder(int canvasWidth, int canvasHeight, int kmin, int kmax)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(canvasWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(canvasHeight, 1);
        _canvasWidth = canvasWidth;
        _canvasHeight = canvasHeight;
        (_kmin, _kmax) = SanitizeEncoderOptions(kmin, kmax);

        int pixels = canvasWidth * canvasHeight;
        _currCanvasCopy = new uint[pixels];
        _prevCanvas = new uint[pixels];
        _prevCanvasDisposed = new uint[pixels];
        _currCanvasCopyModified = true;

        ResetCounters();
        // Note: one extra storage is for the previous frame.
        long size = (long)_kmax - _kmin + 1;
        // We need space for at least 2 frames. But when kmin, kmax are both zero, size will be 1.
        _size = size < 2 ? 2 : (int)size;
        _encodedFrames = new EncodedFrame[_size];
        for (int i = 0; i < _size; i++)
            _encodedFrames[i] = new EncodedFrame();

        _countSinceKeyFrame = 0;
        _prevTimestamp = 0;
        _prevCandidateUndecided = false;
        _isFirstFrame = true;
        _gotNullFrame = false;
    }

    private void ResetCounters()
    {
        _start = 0;
        _count = 0;
        _flushCount = 0;
        _bestDelta = DeltaInfinity;
        _keyframe = KeyframeNone;
    }

    // SanitizeEncoderOptions with minimize_size 0 (verbose 0 prints nothing).
    private static (int Kmin, int Kmax) SanitizeEncoderOptions(int kmin, int kmax)
    {
        if (kmax == 1)
            return (0, 0); // All frames will be key-frames.
        if (kmax <= 0)
        {
            // DisableKeyframes
            kmax = int.MaxValue;
            kmin = kmax - 1;
        }

        if (kmin >= kmax)
        {
            kmin = kmax - 1;
        }
        else
        {
            int kminLimit = kmax / 2 + 1;
            // This ensures that keyframe + kmin >= kmax is always true. So, we can flush all the frames in the
            // 'count_since_key_frame == kmax' case.
            if (kmin < kminLimit && kminLimit < kmax)
                kmin = kminLimit;
        }
        // Limit the max number of frames that are allocated.
        if ((long)kmax - kmin > MaxCachedFrames)
            kmin = kmax - MaxCachedFrames;
        return (kmin, kmax);
    }

    // WebPAnimEncoderAdd of a frame: argb is the canvas-sized frame (0xAARRGGBB words), timestamp its start in ms
    // (wrapping as an int), config the frame's WebPConfig.
    internal void Add(uint[] frame, int timestamp, WebPEncoderOptions config, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(config);
        WebPCheckpoints.Check(WebPCheckpoint.EncodeFrame, _addedFrames++, ct);
        AdvanceTimestamp(timestamp);
        if (frame.Length != _canvasWidth * _canvasHeight)
            throw new ArgumentException(
                $"A frame of the {_canvasWidth}x{_canvasHeight} canvas has {_canvasWidth * _canvasHeight} pixels, not {frame.Length}.",
                nameof(frame)
            );

        _currCanvas = frame; // Store reference.
        CopyCurrentCanvas();

        CacheFrame(config, ct);
        FlushFrames();

        _currCanvas = null;
        _currCanvasCopyModified = true;
        _prevTimestamp = timestamp;
    }

    // WebPAnimEncoderAdd with a NULL frame: the end of the last frame.
    internal void AddEnd(int timestamp)
    {
        AdvanceTimestamp(timestamp);
        _gotNullFrame = true;
        _prevTimestamp = timestamp;
    }

    private void AdvanceTimestamp(int timestamp)
    {
        if (_isFirstFrame)
            return;
        // Make sure timestamps are non-decreasing (integer wrap-around is OK).
        uint prevFrameDuration = unchecked((uint)timestamp - (uint)_prevTimestamp);
        if (prevFrameDuration >= MaxDuration)
            throw new ArgumentOutOfRangeException(
                nameof(timestamp),
                timestamp,
                "Timestamps must be non-decreasing, and a frame shorter than 16,777,216 ms."
            );
        IncreasePreviousDuration((int)prevFrameDuration);
        // IncreasePreviousDuration() may add a frame to avoid exceeding MAX_DURATION which could cause CacheFrame()
        // to over read 'encoded_frames' before the next flush.
        if (_count == _size)
            FlushFrames();
    }

    // WebPAnimEncoderAssemble up to the frames it pushes, then OptimizeSingleFrame. A single frame covering the canvas
    // is what WebPMuxAssemble writes as a still (MuxCleanup).
    internal IReadOnlyList<WebPEncodedFrame> Assemble(CancellationToken ct)
    {
        if (_inFrameCount == 0)
            throw new InvalidOperationException("There are no frames to assemble.");
        if (!_gotNullFrame)
            throw new InvalidOperationException("AddEnd must end the last frame before the animation is assembled.");

        // Flush any remaining frames.
        _flushCount = _count;
        FlushFrames();

        if (_outFrameCount == 1)
            OptimizeSingleFrame(ct);
        return _mux;
    }

    // The encoded payloads held: frames pushed for assembly, and both candidates of each frame still cached.
    internal long HeldBytes
    {
        get
        {
            long held = 0;
            foreach (WebPEncodedFrame frame in _mux)
                held += frame.Image.Length + (frame.Alph?.Length ?? 0);
            for (int position = 0; position < _count; position++)
            {
                EncodedFrame cached = GetFrame(position);
                held += Payload(cached.SubFrame) + Payload(cached.KeyFrame);
            }
            return held;
        }
    }

    private static long Payload(FrameInfo info) => (info.Image?.Length ?? 0) + (info.Alph?.Length ?? 0);

    // Drops an assembled frame's payloads once they are written.
    internal void ReleaseFrame(int index) => _mux[index] = _mux[index] with { Image = [], Alph = null };

    private EncodedFrame GetFrame(int position) => _encodedFrames[_start + position];

    // ComparePixelsLossless: true if 'length' pixels in src and dst are equal, with the given steps between pixels.
    private static bool ComparePixelsLossless(uint[] src, int srcAt, int srcStep, uint[] dst, int dstAt, int dstStep, int length)
    {
        while (length-- > 0)
        {
            if (src[srcAt] != dst[dstAt])
                return false;
            srcAt += srcStep;
            dstAt += dstStep;
        }
        return true;
    }

    // Helper to check if each channel in 'src' and 'dst' is at most off by 'max_allowed_diff'.
    private static bool PixelsAreSimilar(uint src, uint dst, int maxAllowedDiff)
    {
        int srcA = (int)(src >> 24) & 0xff;
        int srcR = (int)(src >> 16) & 0xff;
        int srcG = (int)(src >> 8) & 0xff;
        int srcB = (int)(src >> 0) & 0xff;
        int dstA = (int)(dst >> 24) & 0xff;
        int dstR = (int)(dst >> 16) & 0xff;
        int dstG = (int)(dst >> 8) & 0xff;
        int dstB = (int)(dst >> 0) & 0xff;

        return srcA == dstA
            && Math.Abs(srcR - dstR) * dstA <= maxAllowedDiff * 255
            && Math.Abs(srcG - dstG) * dstA <= maxAllowedDiff * 255
            && Math.Abs(srcB - dstB) * dstA <= maxAllowedDiff * 255;
    }

    private static bool ComparePixelsLossy(
        uint[] src,
        int srcAt,
        int srcStep,
        uint[] dst,
        int dstAt,
        int dstStep,
        int length,
        int maxAllowedDiff
    )
    {
        while (length-- > 0)
        {
            if (!PixelsAreSimilar(src[srcAt], dst[dstAt], maxAllowedDiff))
                return false;
            srcAt += srcStep;
            dstAt += dstStep;
        }
        return true;
    }

    private static bool ComparePixels(
        bool isLossless,
        uint[] src,
        int srcAt,
        int srcStep,
        uint[] dst,
        int dstAt,
        int dstStep,
        int length,
        int maxAllowedDiff
    ) =>
        isLossless
            ? ComparePixelsLossless(src, srcAt, srcStep, dst, dstAt, dstStep, length)
            : ComparePixelsLossy(src, srcAt, srcStep, dst, dstAt, dstStep, length, maxAllowedDiff);

    private static int QualityToMaxDiff(float quality)
    {
        double val = WebPMath.Pow(quality / 100.0, 0.5);
        double maxDiff = 31 * (1 - val) + 1 * val;
        return (int)(maxDiff + 0.5);
    }

    // Assumes that an initial valid guess of change rectangle 'rect' is passed.
    private void MinimizeChangeRectangle(uint[] src, uint[] dst, ref FrameRectangle rect, bool isLossless, float quality)
    {
        int stride = _canvasWidth;
        int maxAllowedDiffLossy = QualityToMaxDiff(quality);
        int maxAllowedDiff = isLossless ? 0 : maxAllowedDiffLossy;

        // Left boundary.
        for (int i = rect.X; i < rect.X + rect.Width; ++i)
        {
            int at = rect.Y * stride + i;
            if (ComparePixels(isLossless, src, at, stride, dst, at, stride, rect.Height, maxAllowedDiff))
            {
                --rect.Width; // Redundant column.
                ++rect.X;
            }
            else
            {
                break;
            }
        }
        if (rect.Width == 0)
        {
            rect = default;
            return;
        }

        // Right boundary.
        for (int i = rect.X + rect.Width - 1; i >= rect.X; --i)
        {
            int at = rect.Y * stride + i;
            if (ComparePixels(isLossless, src, at, stride, dst, at, stride, rect.Height, maxAllowedDiff))
                --rect.Width; // Redundant column.
            else
                break;
        }
        if (rect.Width == 0)
        {
            rect = default;
            return;
        }

        // Top boundary.
        for (int j = rect.Y; j < rect.Y + rect.Height; ++j)
        {
            int at = j * stride + rect.X;
            if (ComparePixels(isLossless, src, at, 1, dst, at, 1, rect.Width, maxAllowedDiff))
            {
                --rect.Height; // Redundant row.
                ++rect.Y;
            }
            else
            {
                break;
            }
        }
        if (rect.Height == 0)
        {
            rect = default;
            return;
        }

        // Bottom boundary.
        for (int j = rect.Y + rect.Height - 1; j >= rect.Y; --j)
        {
            int at = j * stride + rect.X;
            if (ComparePixels(isLossless, src, at, 1, dst, at, 1, rect.Width, maxAllowedDiff))
                --rect.Height; // Redundant row.
            else
                break;
        }
        if (rect.Height == 0)
            rect = default;
    }

    // Snap rectangle to even offsets (and adjust dimensions if needed).
    private static void SnapToEvenOffsets(ref FrameRectangle rect)
    {
        rect.Width += rect.X & 1;
        rect.Height += rect.Y & 1;
        rect.X &= ~1;
        rect.Y &= ~1;
    }

    // GetSubRect: the rectangle only; the sub-frame picture is a view, so EncodeCandidate copies the rectangle out of
    // the canvas when it encodes.
    private void GetSubRect(
        uint[] prevCanvas,
        uint[] currCanvas,
        bool isKeyFrame,
        bool isFirstFrame,
        bool emptyRectAllowed,
        bool isLossless,
        float quality,
        ref FrameRectangle rect
    )
    {
        if (!isKeyFrame || isFirstFrame)
        {
            // Optimize frame rectangle.
            // Note: This behaves as expected for first frame, as 'prev_canvas' is initialized to a fully transparent
            // canvas in the beginning.
            MinimizeChangeRectangle(prevCanvas, currCanvas, ref rect, isLossless, quality);
        }

        if (rect.IsEmpty)
        {
            if (emptyRectAllowed)
                return; // No need to get 'sub_frame'.
            // Force a 1x1 rectangle.
            rect.Width = 1;
            rect.Height = 1;
        }

        SnapToEvenOffsets(ref rect);
    }

    // Picks optimal frame rectangle for both lossless and lossy compression. The initial guess for frame rectangles
    // will be the full canvas.
    private void GetSubRects(
        uint[] prevCanvas,
        uint[] currCanvas,
        bool isKeyFrame,
        bool isFirstFrame,
        float quality,
        SubFrameParams parameters
    )
    {
        // Lossless frame rectangle.
        parameters.RectLl = new FrameRectangle(0, 0, _canvasWidth, _canvasHeight);
        GetSubRect(
            prevCanvas,
            currCanvas,
            isKeyFrame,
            isFirstFrame,
            parameters.EmptyRectAllowed,
            true,
            quality,
            ref parameters.RectLl
        );
        // Lossy frame rectangle.
        parameters.RectLossy = parameters.RectLl; // seed with lossless rect.
        GetSubRect(
            prevCanvas,
            currCanvas,
            isKeyFrame,
            isFirstFrame,
            parameters.EmptyRectAllowed,
            false,
            quality,
            ref parameters.RectLossy
        );
    }

    // DisposeFrameRectangle with WEBP_MUX_DISPOSE_BACKGROUND: WebPUtilClearPic of the rectangle, TRANSPARENT_COLOR
    // being 0.
    private void ClearRectangle(uint[] picture, FrameRectangle rect)
    {
        for (int j = rect.Y; j < rect.Y + rect.Height; ++j)
            picture.AsSpan(j * _canvasWidth + rect.X, rect.Width).Clear();
    }

    private static uint RectArea(FrameRectangle rect) => (uint)rect.Width * (uint)rect.Height;

    private bool IsLosslessBlendingPossible(uint[] src, uint[] dst, FrameRectangle rect)
    {
        for (int j = rect.Y; j < rect.Y + rect.Height; ++j)
        {
            for (int i = rect.X; i < rect.X + rect.Width; ++i)
            {
                uint srcPixel = src[j * _canvasWidth + i];
                uint dstPixel = dst[j * _canvasWidth + i];
                uint dstAlpha = dstPixel >> 24;
                // In this case, if we use blending, we can't attain the desired 'dst_pixel' value for this pixel.
                if (dstAlpha != 0xff && srcPixel != dstPixel)
                    return false;
            }
        }
        return true;
    }

    private bool IsLossyBlendingPossible(uint[] src, uint[] dst, FrameRectangle rect, float quality)
    {
        int maxAllowedDiffLossy = QualityToMaxDiff(quality);
        for (int j = rect.Y; j < rect.Y + rect.Height; ++j)
        {
            for (int i = rect.X; i < rect.X + rect.Width; ++i)
            {
                uint srcPixel = src[j * _canvasWidth + i];
                uint dstPixel = dst[j * _canvasWidth + i];
                uint dstAlpha = dstPixel >> 24;
                if (dstAlpha != 0xff && !PixelsAreSimilar(srcPixel, dstPixel, maxAllowedDiffLossy))
                    return false;
            }
        }
        return true;
    }

    // For pixels in 'rect', replace those pixels in 'dst' that are same as 'src' by transparent pixels. Returns true
    // if at least one pixel gets modified.
    private bool IncreaseTransparency(uint[] src, FrameRectangle rect, uint[] dst)
    {
        bool modified = false;
        for (int j = rect.Y; j < rect.Y + rect.Height; ++j)
        {
            int row = j * _canvasWidth;
            for (int i = rect.X; i < rect.X + rect.Width; ++i)
            {
                if (src[row + i] == dst[row + i] && dst[row + i] != TransparentColor)
                {
                    dst[row + i] = TransparentColor;
                    modified = true;
                }
            }
        }
        return modified;
    }

    // Replace similar blocks of pixels by a 'see-through' transparent block with uniform average color. Returns true
    // if at least one pixel gets modified.
    private bool FlattenSimilarBlocks(uint[] src, FrameRectangle rect, uint[] dst, float quality)
    {
        int maxAllowedDiffLossy = QualityToMaxDiff(quality);
        int stride = _canvasWidth;
        bool modified = false;
        const int blockSize = 8;
        // The starts round up past an aligned offset too, so a block starting at the rectangle's edge is skipped.
        int yStart = (rect.Y + blockSize) & ~(blockSize - 1);
        int yEnd = (rect.Y + rect.Height) & ~(blockSize - 1);
        int xStart = (rect.X + blockSize) & ~(blockSize - 1);
        int xEnd = (rect.X + rect.Width) & ~(blockSize - 1);
        // Iterate over each block and count similar pixels.
        for (int j = yStart; j < yEnd; j += blockSize)
        {
            for (int i = xStart; i < xEnd; i += blockSize)
            {
                int cnt = 0;
                int avgR = 0,
                    avgG = 0,
                    avgB = 0;
                int block = j * stride + i;
                for (int y = 0; y < blockSize; ++y)
                {
                    for (int x = 0; x < blockSize; ++x)
                    {
                        uint srcPixel = src[block + x + y * stride];
                        int alpha = (int)(srcPixel >> 24);
                        if (alpha == 0xff && PixelsAreSimilar(srcPixel, dst[block + x + y * stride], maxAllowedDiffLossy))
                        {
                            ++cnt;
                            avgR += (int)(srcPixel >> 16) & 0xff;
                            avgG += (int)(srcPixel >> 8) & 0xff;
                            avgB += (int)(srcPixel >> 0) & 0xff;
                        }
                    }
                }
                // If we have a fully similar block, we replace it with an average transparent block. This compresses
                // better in lossy mode.
                if (cnt == blockSize * blockSize)
                {
                    uint color = (0x00u << 24) | ((uint)(avgR / cnt) << 16) | ((uint)(avgG / cnt) << 8) | (uint)(avgB / cnt);
                    for (int y = 0; y < blockSize; ++y)
                        dst.AsSpan(block + y * stride, blockSize).Fill(color);
                    modified = true;
                }
            }
        }
        return modified;
    }

    // EncodeFrame: WebPEncode of the rectangle of the canvas, a use_argb view. The lossless path's
    // WebPReplaceTransparentPixels writes through the view into the canvas, which the next candidates then see.
    private FrameInfo EncodeFrame(
        WebPEncoderOptions config,
        uint[] canvas,
        FrameRectangle rect,
        int filterStrength,
        CancellationToken ct
    )
    {
        WebPCheckpoints.Check(WebPCheckpoint.EncodeCandidate, _candidates++, ct);
        int width = rect.Width,
            height = rect.Height;
        var argb = new uint[width * height];
        for (int j = 0; j < height; j++)
            canvas.AsSpan((rect.Y + j) * _canvasWidth + rect.X, width).CopyTo(argb.AsSpan(j * width, width));

        byte[] image;
        byte[] alph = [];
        if (config.Lossless)
        {
            if (!config.Exact)
            {
                for (int j = rect.Y; j < rect.Y + height; j++)
                {
                    Span<uint> row = canvas.AsSpan(j * _canvasWidth + rect.X, width);
                    for (int i = 0; i < width; i++)
                    {
                        if ((row[i] >> 24) == 0)
                            row[i] = 0;
                    }
                }
            }
            image = Vp8LEncoder.Encode(argb, width, height, config, false, ct);
        }
        else
        {
            WebPPicture picture = WebPPicture.FromArgb(argb, width, height, config.Exact);
            if (picture.A is not null && picture.HasTransparency())
                alph = WebPAlphaEncoder.Encode(picture.A, width, height, config, ct);
            image = Vp8Encoder.Encode(picture, config, filterStrength, ct);
        }
        return new FrameInfo
        {
            Width = width,
            Height = height,
            Image = image,
            Lossless = config.Lossless,
            Alph = alph.Length == 0 ? null : alph,
            FileSize = WebPSimpleWriter.Write(image, config.Lossless, alph, width, height).Length,
        };
    }

    // Generates a candidate encoded frame given a picture and metadata.
    private Candidate EncodeCandidate(
        uint[] canvas,
        FrameRectangle rect,
        WebPEncoderOptions encoderConfig,
        bool useBlending,
        CancellationToken ct
    )
    {
        // Disable filtering to avoid blockiness in reconstructed frames at the time of decoding (autofilter is
        // already 0).
        int filterStrength = !encoderConfig.Lossless && useBlending ? 0 : Vp8EncContext.DefaultFilterStrength;
        FrameInfo info = EncodeFrame(encoderConfig, canvas, rect, filterStrength, ct);
        info.X = rect.X;
        info.Y = rect.Y;
        info.DisposeToBackground = false; // Set later.
        info.Blend = useBlending;
        info.Duration = 0; // Set in next call to WebPAnimEncoderAdd().
        return new Candidate(info, rect);
    }

    private void CopyCurrentCanvas()
    {
        if (_currCanvasCopyModified)
        {
            _currCanvas.AsSpan().CopyTo(_currCanvasCopy);
            _currCanvasCopyModified = false;
        }
    }

    // Generates candidates for a given dispose method given pre-filled sub-frame 'params'. With allow_mixed 0 the
    // frame's own compression is the only one evaluated.
    private void GenerateCandidates(
        Candidate?[] candidates,
        bool disposeNone,
        bool isLossless,
        bool isKeyFrame,
        SubFrameParams parameters,
        WebPEncoderOptions configLl,
        WebPEncoderOptions configLossy,
        CancellationToken ct
    )
    {
        int candidateLl = disposeNone ? LlDispNone : LlDispBg;
        int candidateLossy = disposeNone ? LossyDispNone : LossyDispBg;
        uint[] currCanvas = _currCanvasCopy;
        uint[] prevCanvas = disposeNone ? _prevCanvas : _prevCanvasDisposed;

        CopyCurrentCanvas();
        bool useBlendingLl = !isKeyFrame && IsLosslessBlendingPossible(prevCanvas, currCanvas, parameters.RectLl);
        bool useBlendingLossy =
            !isKeyFrame && IsLossyBlendingPossible(prevCanvas, currCanvas, parameters.RectLossy, configLossy.Quality);

        bool evaluateLl = isLossless;
        bool evaluateLossy = !isLossless;

        if (evaluateLl)
        {
            CopyCurrentCanvas();
            if (useBlendingLl)
                _currCanvasCopyModified = IncreaseTransparency(prevCanvas, parameters.RectLl, currCanvas);
            candidates[candidateLl] = EncodeCandidate(currCanvas, parameters.RectLl, configLl, useBlendingLl, ct);
        }
        if (evaluateLossy)
        {
            CopyCurrentCanvas();
            if (useBlendingLossy)
                _currCanvasCopyModified = FlattenSimilarBlocks(prevCanvas, parameters.RectLossy, currCanvas, configLossy.Quality);
            candidates[candidateLossy] = EncodeCandidate(currCanvas, parameters.RectLossy, configLossy, useBlendingLossy, ct);
            _currCanvasCopyModified = true;
        }
    }

    // Sets dispose method of the previous frame to be 'dispose_method'.
    private void SetPreviousDisposeMethod(bool disposeToBackground)
    {
        EncodedFrame prevEncFrame = GetFrame(_count - 2);
        if (_prevCandidateUndecided)
        {
            prevEncFrame.SubFrame.DisposeToBackground = disposeToBackground;
            prevEncFrame.KeyFrame.DisposeToBackground = disposeToBackground;
        }
        else
        {
            FrameInfo prevInfo = prevEncFrame.IsKeyFrame ? prevEncFrame.KeyFrame : prevEncFrame.SubFrame;
            prevInfo.DisposeToBackground = disposeToBackground;
        }
    }

    private void IncreasePreviousDuration(int duration)
    {
        EncodedFrame prevEncFrame = GetFrame(_count - 1);
        int newDuration = prevEncFrame.SubFrame.Duration + duration;
        if (newDuration >= MaxDuration)
        {
            // Special case. Separate out previous frame from earlier merged frames to avoid overflow. We add a 1x1
            // transparent frame for the previous frame, with blending on.
            bool canUseLossless = _lastConfig!.Lossless;
            EncodedFrame currEncFrame = GetFrame(_count);
            currEncFrame.IsKeyFrame = false;
            currEncFrame.SubFrame = new FrameInfo
            {
                X = 0,
                Y = 0,
                Width = 1,
                Height = 1,
                DisposeToBackground = false,
                Blend = true,
                Duration = duration,
                Image = canUseLossless ? Lossless1x1 : Lossy1x1,
                Lossless = canUseLossless,
                Alph = canUseLossless ? null : Lossy1x1Alph,
                FileSize = canUseLossless ? Lossless1x1FileSize : Lossy1x1FileSize,
            };
            ++_count;
            ++_countSinceKeyFrame;
            _flushCount = _count - 1;
            _prevCandidateUndecided = false;
            _prevRect = new FrameRectangle(0, 0, 1, 1);
        }
        else
        {
            // Regular case. Increase duration of the previous frame by 'duration'.
            prevEncFrame.SubFrame.Duration = newDuration;
            prevEncFrame.KeyFrame.Duration = newDuration;
        }
    }

    // Pick the candidate encoded frame with smallest size and release other candidates.
    private void PickBestCandidate(Candidate?[] candidates, bool isKeyFrame, EncodedFrame encodedFrame)
    {
        int bestIdx = -1;
        long bestSize = long.MaxValue;
        for (int i = 0; i < CandidateCount; ++i)
        {
            if (candidates[i] is { } candidate && candidate.Info.FileSize < bestSize)
            {
                bestIdx = i;
                bestSize = candidate.Info.FileSize;
            }
        }

        Candidate best = candidates[bestIdx]!;
        if (isKeyFrame)
        {
            encodedFrame.KeyFrame = best.Info;
        }
        else
        {
            encodedFrame.SubFrame = best.Info;
            // Note: Previous dispose method only matters for non-keyframes. Also, we don't want to modify previous
            // dispose method that was selected when a non key-frame was assumed.
            SetPreviousDisposeMethod(bestIdx is LlDispBg or LossyDispBg);
        }
        _prevRect = best.Rect; // save for next frame.
    }

    // Depending on the configuration, tries different dispose methods and blending to encode the current frame and
    // outputs the best one in 'encoded_frame'. Returns true if this frame should actually be skipped.
    private bool SetFrame(WebPEncoderOptions config, bool isKeyFrame, EncodedFrame encodedFrame, CancellationToken ct)
    {
        uint[] currCanvas = _currCanvasCopy;
        uint[] prevCanvas = _prevCanvas;
        var candidates = new Candidate?[CandidateCount];
        bool isLossless = config.Lossless;
        bool considerLossless = isLossless;
        bool considerLossy = !isLossless;
        bool isFirstFrame = _isFirstFrame;

        // First frame cannot be skipped as there is no 'previous frame' to merge it to. So, empty rectangle is not
        // allowed for the first frame.
        bool emptyRectAllowedNone = !isFirstFrame;

        // Even if there is exact pixel match between 'disposed previous canvas' and 'current canvas', we can't skip
        // current frame, as there may not be exact pixel match between 'previous canvas' and 'current canvas'. So, we
        // don't allow empty rectangle in this case.
        const bool emptyRectAllowedBg = false;

        // If current frame is a key-frame, dispose method of previous frame doesn't matter, so we don't try dispose
        // to background. Also, if key-frame insertion is on, and previous frame could be picked as either a sub-frame
        // or a key-frame, then we can't be sure about what frame rectangle would be disposed. In that case too, we
        // don't try dispose to background.
        bool disposeBgPossible = !isKeyFrame && !_prevCandidateUndecided;

        var disposeNoneParams = new SubFrameParams(true, emptyRectAllowedNone);
        var disposeBgParams = new SubFrameParams(false, emptyRectAllowedBg);

        WebPEncoderOptions configLl = config with { Lossless = true };
        WebPEncoderOptions configLossy = config with { Lossless = false };
        _lastConfig = config;

        // Change-rectangle assuming previous frame was DISPOSE_NONE.
        GetSubRects(prevCanvas, currCanvas, isKeyFrame, isFirstFrame, configLossy.Quality, disposeNoneParams);

        if ((considerLossless && disposeNoneParams.RectLl.IsEmpty) || (considerLossy && disposeNoneParams.RectLossy.IsEmpty))
        {
            // Don't encode the frame at all. Instead, the duration of the previous frame will be increased later.
            return true;
        }

        if (disposeBgPossible)
        {
            // Change-rectangle assuming previous frame was DISPOSE_BACKGROUND.
            prevCanvas.AsSpan().CopyTo(_prevCanvasDisposed);
            ClearRectangle(_prevCanvasDisposed, _prevRect);

            GetSubRects(_prevCanvasDisposed, currCanvas, isKeyFrame, isFirstFrame, configLossy.Quality, disposeBgParams);

            if (
                (isLossless && RectArea(disposeBgParams.RectLl) < RectArea(disposeNoneParams.RectLl))
                || (!isLossless && RectArea(disposeBgParams.RectLossy) < RectArea(disposeNoneParams.RectLossy))
            )
            {
                disposeBgParams.ShouldTry = true; // Pick DISPOSE_BACKGROUND.
                disposeNoneParams.ShouldTry = false;
            }
        }

        if (disposeNoneParams.ShouldTry)
            GenerateCandidates(candidates, true, isLossless, isKeyFrame, disposeNoneParams, configLl, configLossy, ct);

        if (disposeBgParams.ShouldTry)
            GenerateCandidates(candidates, false, isLossless, isKeyFrame, disposeBgParams, configLl, configLossy, ct);

        PickBestCandidate(candidates, isKeyFrame, encodedFrame);
        return false;
    }

    // Calculate the penalty incurred if we encode given frame as a key frame instead of a sub-frame.
    private static long KeyFramePenalty(EncodedFrame encodedFrame) =>
        (long)encodedFrame.KeyFrame.FileSize - encodedFrame.SubFrame.FileSize;

    private void CacheFrame(WebPEncoderOptions config, CancellationToken ct)
    {
        bool frameSkipped;
        int position = _count;
        EncodedFrame encodedFrame = GetFrame(position);

        ++_count;

        if (_isFirstFrame)
        {
            // Add this as a key-frame. The first frame can't be skipped, even if empty.
            SetFrame(config, true, encodedFrame, ct);
            encodedFrame.IsKeyFrame = true;
            _flushCount = 0;
            _countSinceKeyFrame = 0;
            _prevCandidateUndecided = false;
            frameSkipped = false;
        }
        else
        {
            ++_countSinceKeyFrame;
            if (_countSinceKeyFrame <= _kmin)
            {
                // Add this as a frame rectangle.
                frameSkipped = SetFrame(config, false, encodedFrame, ct);
                if (!frameSkipped)
                {
                    encodedFrame.IsKeyFrame = false;
                    _flushCount = _count - 1;
                    _prevCandidateUndecided = false;
                }
            }
            else
            {
                // Add this as a frame rectangle to enc.
                frameSkipped = SetFrame(config, false, encodedFrame, ct);
                if (!frameSkipped)
                {
                    FrameRectangle prevRectSub = _prevRect;

                    // Add this as a key-frame to enc, too. A key-frame cannot be an empty rectangle.
                    SetFrame(config, true, encodedFrame, ct);
                    FrameRectangle prevRectKey = _prevRect;

                    // Analyze size difference of the two variants.
                    long currDelta = KeyFramePenalty(encodedFrame);
                    if (currDelta <= _bestDelta)
                    {
                        // Pick this as the key-frame.
                        if (_keyframe != KeyframeNone)
                            GetFrame(_keyframe).IsKeyFrame = false;
                        encodedFrame.IsKeyFrame = true;
                        _prevCandidateUndecided = true;
                        _keyframe = position;
                        _bestDelta = currDelta;
                        _flushCount = _count - 1; // We can flush previous frames.
                    }
                    else
                    {
                        encodedFrame.IsKeyFrame = false;
                        _prevCandidateUndecided = false;
                    }
                    // Note: We need '>=' below because when kmin and kmax are both zero, count_since_key_frame will
                    // always be > kmax.
                    if (_countSinceKeyFrame >= _kmax)
                    {
                        _flushCount = _count - 1;
                        _countSinceKeyFrame = 0;
                        _keyframe = KeyframeNone;
                        _bestDelta = DeltaInfinity;
                    }
                    if (!_prevCandidateUndecided)
                        _prevRect = encodedFrame.IsKeyFrame ? prevRectKey : prevRectSub;
                }
            }
        }

        if (!frameSkipped)
        {
            // Update previous to previous and previous canvases for next call.
            _currCanvas.AsSpan().CopyTo(_prevCanvas);
            _isFirstFrame = false;
        }

        ++_inFrameCount;

        if (frameSkipped)
        {
            encodedFrame.Release();
            // We reset some counters, as the frame addition was skipped.
            --_count;
            if (!_isFirstFrame)
                --_countSinceKeyFrame;
        }
    }

    private void FlushFrames()
    {
        while (_flushCount > 0)
        {
            EncodedFrame curr = GetFrame(0);
            FrameInfo info = curr.IsKeyFrame ? curr.KeyFrame : curr.SubFrame;
            PushFrame(info);
            ++_outFrameCount;
            curr.Release();
            ++_start;
            --_flushCount;
            --_count;
            if (_keyframe != KeyframeNone)
                --_keyframe;
        }

        if (_count == 1 && _start != 0)
        {
            // Move start to index 0.
            (_encodedFrames[0], _encodedFrames[_start]) = (_encodedFrames[_start], _encodedFrames[0]);
            _encodedFrames[_start].Release();
            _start = 0;
        }
    }

    // WebPMuxPushFrame: the image chunks GetImageData takes from the bitstream, and the ANMF fields with the offsets
    // snapped to even (they already are) and the size the bitstream declares.
    private void PushFrame(FrameInfo info)
    {
        if (info.Duration < 0 || info.Duration >= MaxDuration)
            throw new InvalidOperationException($"A frame lasts {info.Duration} ms, more than an ANMF chunk holds.");
        _mux.Add(
            new WebPEncodedFrame(
                info.X & ~1,
                info.Y & ~1,
                info.Width,
                info.Height,
                info.Duration,
                info.Blend,
                info.DisposeToBackground,
                info.Image!,
                info.Lossless,
                info.Alph
            )
        );
    }

    // Convert a single-frame animation to a non-animated image if appropriate: MuxCleanup has already made a frame
    // that covers the canvas a still (WebPMuxGetFrame then reports no ANMF); otherwise FrameToFullCanvas re-encodes
    // the frame decoded onto a transparent canvas with last_config, and the still is kept if its file is smaller.
    private void OptimizeSingleFrame(CancellationToken ct)
    {
        WebPEncodedFrame frame = _mux[0];
        if (frame.Width == _canvasWidth && frame.Height == _canvasHeight)
            return;

        long animatedSize;
        using (var assembled = new MemoryStream())
        {
            WebPMuxWriter.WriteAnimation(assembled, _mux, _canvasWidth, _canvasHeight, 0, null);
            animatedSize = assembled.Length;
        }

        // DecodeFrameOntoCanvas: WebPUtilClearPic of the canvas, then the frame decoded (BGRA) into its rectangle.
        uint[] canvas = _currCanvasCopy;
        Array.Clear(canvas);
        DecodeOnto(frame, canvas, ct);
        WebPEncoderOptions config = _lastConfig!;
        FrameInfo full = EncodeFrame(
            config,
            canvas,
            new FrameRectangle(0, 0, _canvasWidth, _canvasHeight),
            Vp8EncContext.DefaultFilterStrength,
            ct
        );

        // WebPMuxSetImage of the full image and WebPMuxAssemble: the still WebPEncode wrote.
        if (full.FileSize < animatedSize)
        {
            _mux[0] = new WebPEncodedFrame(
                0,
                0,
                _canvasWidth,
                _canvasHeight,
                frame.DurationMs,
                frame.Blend,
                frame.DisposeToBackground,
                full.Image!,
                full.Lossless,
                full.Alph
            );
        }
    }

    private void DecodeOnto(WebPEncodedFrame frame, uint[] canvas, CancellationToken ct)
    {
        byte[] file = WebPSimpleWriter.Write(frame.Image, frame.Lossless, frame.Alph ?? [], frame.Width, frame.Height);
        using var sink = new BufferSink();
        new WebPCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, ct);
        using PixelBuffer decoded = sink.TakeBuffer();
        for (int y = 0; y < frame.Height; y++)
        {
            ReadOnlySpan<byte> row = decoded.GetRow(0, y);
            int at = (frame.Y + y) * _canvasWidth + frame.X;
            for (int x = 0; x < frame.Width; x++)
            {
                int o = 4 * x;
                canvas[at + x] = (uint)row[o + 3] << 24 | (uint)row[o] << 16 | (uint)row[o + 1] << 8 | row[o + 2];
            }
        }
    }

    // Stores frame rectangle dimensions.
    private struct FrameRectangle(int x, int y, int width, int height)
    {
        public int X = x;
        public int Y = y;
        public int Width = width;
        public int Height = height;

        public readonly bool IsEmpty => Width == 0 || Height == 0;
    }

    // WebPMuxFrameInfo with its bitstream: the encoded payloads, the size of WebPEncode's file, and the bitstream's
    // width and height.
    private sealed class FrameInfo
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Duration;
        public bool Blend;
        public bool DisposeToBackground;
        public byte[]? Image;
        public bool Lossless;
        public byte[]? Alph;
        public long FileSize;
    }

    // Two candidates of encoded data for an animation frame; one of the two is chosen later.
    private sealed class EncodedFrame
    {
        public FrameInfo SubFrame = new(); // Encoded frame rectangle.
        public FrameInfo KeyFrame = new(); // Encoded frame if it is a key-frame.
        public bool IsKeyFrame; // True if 'key_frame' has been chosen.

        // FrameRelease
        public void Release()
        {
            SubFrame = new FrameInfo();
            KeyFrame = new FrameInfo();
            IsKeyFrame = false;
        }
    }

    private sealed class SubFrameParams(bool shouldTry, bool emptyRectAllowed)
    {
        public bool ShouldTry = shouldTry; // Should try this set of parameters.
        public readonly bool EmptyRectAllowed = emptyRectAllowed; // Frame with empty rectangle can be skipped.
        public FrameRectangle RectLl; // Frame rectangle for lossless compression.

        // Frame rectangle for lossy compression. Could be smaller than 'rect_ll' as pixels with small diffs can be
        // ignored.
        public FrameRectangle RectLossy;
    }

    private sealed record Candidate(FrameInfo Info, FrameRectangle Rect);
}
