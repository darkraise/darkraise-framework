using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;

namespace Darkraise.Imaging.Serving;

// One output's steps on the decoded rows: resize, convert colour, orient, into a buffer of its own at the target size.
internal sealed class OutputChain : IDisposable
{
    private readonly OutputPlan _plan;
    private readonly ServeOutput _output;
    private readonly int _orientation;
    private readonly SourceProfile _sourceProfile;
    private readonly CancellationToken _cancellationToken;
    private readonly TargetSink _target;

    private ResamplingSink? _resampler;
    private ColorConvertingSink? _colour;

    public OutputChain(
        OutputPlan plan,
        ServeOutput output,
        int orientation,
        SourceProfile sourceProfile,
        CancellationToken cancellationToken
    )
    {
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _orientation = orientation;
        _sourceProfile = sourceProfile ?? throw new ArgumentNullException(nameof(sourceProfile));
        _cancellationToken = cancellationToken;
        _target = new TargetSink(plan.Index, plan.TargetSize, orientation);
    }

    public OutputPlan Plan => _plan;

    public ResizeMode Mode => _output.Mode;

    public bool LinearLightApplied { get; private set; }

    public ColorConversionOutcome Outcome { get; private set; } = ColorConversionOutcome.AssumedDefault;

    public string? IgnoredProfileReason { get; private set; }

    public bool ConvertsColour => _colour is not null;

    // Begins a frame from the decoded header; the sinks are built at the first frame and begun again for each later one.
    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (_resampler is null)
        {
            PixelFormat format = header.Format;
            bool grayOrRgb = format.ColorModel is ColorModel.Gray or ColorModel.Rgb;
            LinearLightApplied = _output.LinearLight && grayOrRgb;
            bool staysGray = format.ColorModel == ColorModel.Gray && header.IccProfile is null && _output.Profile is null;
            IPixelSink afterResize = _target;
            if (!staysGray)
            {
                _colour = new ColorConvertingSink(
                    _target,
                    _output.Profile ?? ColorProfile.SRgb,
                    null,
                    _sourceProfile.Parse,
                    _cancellationToken
                );
                afterResize = _colour;
            }

            var options = new ResampleOptions
            {
                Filter = _output.Filter,
                LinearLight = LinearLightApplied,
                SourceRegion = _plan.StoredRegion,
            };
            _resampler = new ResamplingSink(afterResize, _plan.PreOrientationSize, options, _cancellationToken);
        }

        _resampler.Begin(header);
        if (_colour is not null)
        {
            Outcome = _colour.Outcome;
            IgnoredProfileReason = _colour.IgnoredProfileReason;
        }
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (_resampler is null)
            throw new InvalidOperationException("Begin has not been called.");
        _resampler.WriteRows(plane, y, rowCount, rows, stride);
    }

    // The frame's upright pixels at the target size; the chain keeps no reference to them.
    public PixelBuffer TakeFrame() => _target.Take();

    // The frame's upright pixels, still the chain's: the next frame is written into the same buffer.
    public PixelBuffer CurrentFrame => _target.Current;

    // Disposes the resampler and the frame the chain still holds, if one was not taken.
    public void Dispose()
    {
        _resampler?.Dispose();
        _target.Dispose();
    }

    // Allocates a frame's buffer at the oriented target size in the format the colour step delivers, or reuses the
    // previous frame's when it was not taken, then orients the rows into it.
    private sealed class TargetSink(int index, SizeI size, int orientation) : IPixelSink, IDisposable
    {
        private PixelBuffer? _buffer;
        private OrientingSink? _orienting;

        public PixelBuffer Current => _buffer ?? throw new InvalidOperationException("No frame has begun, or it was taken.");

        public void Begin(ImageHeader header)
        {
            PixelFormat format = header.Format;
            PixelBuffer buffer;
            if (_buffer is { } previous && previous.Format == format)
            {
                buffer = previous;
            }
            else
            {
                int stride = format.MinStride(0, size.Width);
                byte[] memory = CodecBuffers.Allocate(checked(stride * size.Height));
                _buffer?.Dispose();
                buffer = PixelBuffer.Wrap(memory, size.Width, size.Height, format, stride);
                ServingTestSeams.BufferCreated(buffer);
            }
            var orienting = new OrientingSink(buffer, orientation);
            orienting.Begin(header);
            _buffer = buffer;
            _orienting = orienting;
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            if (_orienting is null)
                throw new InvalidOperationException("Begin has not been called.");
            _orienting.WriteRows(plane, y, rowCount, rows, stride);
            ServingTestSeams.ResizedRows(index, y, rowCount);
        }

        public PixelBuffer Take()
        {
            PixelBuffer buffer = _buffer ?? throw new InvalidOperationException("No frame has begun, or it was taken.");
            _buffer = null;
            _orienting = null;
            return buffer;
        }

        public void Dispose()
        {
            _buffer?.Dispose();
            _buffer = null;
            _orienting = null;
        }
    }
}

// The source's ICC profile, parsed once per serve for every chain's colour step; a parse failure is kept and thrown
// again to each, which records it as the ignored profile's reason.
internal sealed class SourceProfile(ColorProfileLimits limits, CancellationToken cancellationToken)
{
    private byte[]? _icc;
    private ColorProfile? _profile;
    private FileFormatException? _failure;

    public ColorProfile Parse(byte[] icc)
    {
        ArgumentNullException.ThrowIfNull(icc);
        if (_icc is null || !(ReferenceEquals(icc, _icc) || icc.AsSpan().SequenceEqual(_icc)))
        {
            _profile = null;
            _failure = null;
            try
            {
                _profile = ColorProfile.Parse(icc, limits, cancellationToken);
            }
            catch (FileFormatException failure)
            {
                _failure = failure;
            }
            _icc = icc;
        }

        return _failure is { } failed ? throw failed : _profile!;
    }
}
