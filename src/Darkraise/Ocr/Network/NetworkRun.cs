using Darkraise.Imaging;

namespace Darkraise.Ocr.Network;

/// <summary>What the layers share while a network reads one line.</summary>
/// <param name="seed">Where the noise begins.</param>
/// <param name="width">How wide the line is, on which it depends how much memory the layers may take.</param>
/// <param name="cancellationToken">Ends the reading.</param>
internal sealed class NetworkRun(int seed, int width, CancellationToken cancellationToken)
{
    // The largest models take less than half of it.
    private const long BytesPerPixel = 1 << 14;
    private const long FreeBytes = 1 << 20;

    private long _left = FreeBytes + width * BytesPerPixel;

    internal Noise Noise { get; } = new(seed);

    internal CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>Makes room for what a layer gives, as long as all layers together do not ask for too much.</summary>
    internal FeatureMap Create(bool isBytes, int height, int width, int features)
    {
        CancellationToken.ThrowIfCancellationRequested();
        long length = Math.BigMul(checked(height * width), features);
        _left -= length * (isBytes ? sizeof(sbyte) : sizeof(float));
        if (_left < 0)
            throw new ImageLimitExceededException("The OCR model needs more memory for the line than any should.");
        return new FeatureMap(isBytes, height, width, features);
    }
}
