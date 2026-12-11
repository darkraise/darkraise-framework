using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Serving;

// One animated output's encode during the decode. Frame k is handed over when frame k + 1 begins, before its rows are
// written into the chain's buffer; a push encoder takes it at once, any other codec gets every kept frame after the
// decode. A sequence that ends with one kept frame is encoded as a still.
internal sealed class AnimatedOutput : IDisposable
{
    private readonly CodecRegistry _codecs;
    private readonly OutputChain _chain;
    private readonly ServeOutput _output;
    private readonly ImageMetadata _kept;
    private readonly EncoderOptions _options;
    private readonly bool _pushes;
    private readonly List<EncodeFrame> _buffered = [];

    private IPushEncodeSession? _session;
    private long _retained;
    private TimeSpan _delay;
    private bool _finished;

    public AnimatedOutput(
        CodecRegistry codecs,
        OutputChain chain,
        ServeOutput output,
        ImageMetadata sourceBlocks,
        int sourceLoopCount,
        long encodedCap
    )
    {
        _codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
        _chain = chain ?? throw new ArgumentNullException(nameof(chain));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        ArgumentNullException.ThrowIfNull(sourceBlocks);
        (_kept, Warnings) = OutputEncoder.Metadata(sourceBlocks, output.Metadata, chain.Plan.Encoder);
        _options = OutputEncoder.Options(output, _kept, output.LoopCount ?? sourceLoopCount);
        _pushes = Pushes(chain.Plan.Encoder, _options);
        Stream = new CappedBufferStream(encodedCap, $"Output {chain.Plan.Index}");
    }

    public OutputChain Chain => _chain;

    public CappedBufferStream Stream { get; }

    public IReadOnlyList<MetadataWarning> Warnings { get; }

    public int FramesKept { get; private set; }

    // Whether the codec takes the frames one at a time: a first-party push encoder, GIF only with local tables.
    public static bool Pushes(IImageCodec codec, EncoderOptions? options) =>
        codec is IPushEncodingCodec && !(codec is GifCodec && options is GifEncoderOptions { Palette: GifPaletteMode.Global });

    // Called as frame index begins, before any of its rows reach the chain: hands over frame index - 1.
    public void BeginFrame(int index, TimeSpan delay, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_finished, this);
        if (index > 0)
            Hand(cancellationToken);
        _delay = OutputEncoder.Delay(_output.FormatId, delay);
        FramesKept++;
    }

    // Hands over the last frame and ends the file in Stream.
    public void Finish(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_finished, this);
        cancellationToken.ThrowIfCancellationRequested();
        _finished = true;
        if (FramesKept == 1)
        {
            ImageServer.EncodeStill(_codecs, _chain, _output, _kept, Stream, cancellationToken);
            return;
        }

        Hand(cancellationToken);
        if (_session is { } session)
        {
            // Finish writes the held frames into the stream, where its own cap counts them.
            Stream.Release(_retained);
            _retained = 0;
            Push(session.Finish);
            return;
        }

        _codecs.Encode(_output.FormatId, _buffered, Stream, _options, cancellationToken);
    }

    public void Dispose()
    {
        _finished = true;
        _session?.Dispose();
        foreach (EncodeFrame frame in _buffered)
            frame.Buffer.Dispose();
        _buffered.Clear();
        Stream.Dispose();
    }

    private void Hand(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IImageCodec codec = _chain.Plan.Encoder;
        if (!_pushes)
        {
            PixelBuffer taken = _chain.TakeFrame();
            PixelBuffer prepared = OutputEncoder.Prepare(taken, codec, _output);
            if (!ReferenceEquals(prepared, taken))
            {
                ServingTestSeams.BufferCreated(prepared);
                taken.Dispose();
            }
            _chain.Plan.EncodeFormat = prepared.Format;
            _buffered.Add(new EncodeFrame(prepared, _delay));
            return;
        }

        PixelBuffer frame = _chain.CurrentFrame;
        PixelBuffer encoded = OutputEncoder.Prepare(frame, codec, _output);
        if (!ReferenceEquals(encoded, frame))
            ServingTestSeams.BufferCreated(encoded);
        try
        {
            _chain.Plan.EncodeFormat = encoded.Format;
            IPushEncodeSession session = _session ??= Push(() =>
                ((IPushEncodingCodec)codec).BeginPush(Stream, _options, cancellationToken)
            );
            long retained = Push(() => session.Add(new EncodeFrame(encoded, _delay)));
            if (retained > _retained)
                Stream.Charge(retained - _retained);
            else
                Stream.Release(_retained - retained);
            _retained = retained;
        }
        finally
        {
            if (!ReferenceEquals(encoded, frame))
                encoded.Dispose();
        }
    }

    private void Push(Action call) =>
        Push(() =>
        {
            call();
            return true;
        });

    // A push encoder's fault reads as CodecRegistry.Encode's would for a pull encoder.
    private T Push<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (Exception ex)
            when (ex is not (OperationCanceledException or FileFormatException or IOException or OutOfMemoryException))
        {
            throw new CodecFaultException(_chain.Plan.Encoder.Format.Id, ex);
        }
    }
}
