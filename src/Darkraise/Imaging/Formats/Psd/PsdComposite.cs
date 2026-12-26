namespace Darkraise.Imaging.Formats.Psd;

/// <summary>A PSD's merged composite, without its layers: what a viewer or a thumbnail shows.</summary>
public static class PsdComposite
{
    /// <summary>Decodes the composite as straight 8-bit BGRA rows, <paramref name="width"/> × 4 bytes each.</summary>
    /// <exception cref="UnsupportedFormatException">A colour mode, depth or channel count other than RGB 8/16-bit with 3 or 4 channels.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; it is checked at every row.</exception>
    public static byte[] DecodeBgra8(byte[] data, out int width, out int height, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        return PsdCodec.DecodeCompositeBgra8(data, out width, out height, ct);
    }

    /// <summary>True when the bytes start with the PSD signature <c>8BPS</c>.</summary>
    public static bool IsPsd(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[0] == (byte)'8' && data[1] == (byte)'B' && data[2] == (byte)'P' && data[3] == (byte)'S';
}
