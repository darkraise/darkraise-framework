using Darkraise.Imaging;

namespace Darkraise.Ocr.Network;

/// <summary>What the layers share while a network reads one line.</summary>
internal sealed class NetworkRun(int seed, CancellationToken cancellationToken)
{
    // The largest models take 357 MB for the longest line.
    private const long MaxBytes = 1L << 29;

    private long _bytes;

    internal Noise Noise { get; } = new(seed);

    internal CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>Makes room for what a layer gives, as long as all layers together do not ask for too much.</summary>
    internal FeatureMap Create(bool isBytes, int height, int width, int features)
    {
        CancellationToken.ThrowIfCancellationRequested();
        long length = Math.BigMul(checked(height * width), features);
        _bytes += Math.Min(length, MaxBytes) * (isBytes ? sizeof(sbyte) : sizeof(float));
        if (_bytes > MaxBytes)
            throw new ImageLimitExceededException("The OCR model needs more memory for the line than any should.");
        return new FeatureMap(isBytes, height, width, features);
    }
}
