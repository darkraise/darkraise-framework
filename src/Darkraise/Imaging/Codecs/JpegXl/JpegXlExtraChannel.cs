using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl;

/// <summary>One decoded extra channel of a JPEG XL frame: its description and its samples.</summary>
/// <remarks>
/// The samples are one <see cref="SampleType.Float32"/> gray plane at the image's full resolution, cut to the request's
/// region: integer samples scaled to 0-1 by their own bit depth, float samples as stored. Orientation is reported in
/// <see cref="PixelBuffer.Orientation"/>, never applied. Dispose the channel to return its pooled memory.
/// </remarks>
public sealed class JpegXlExtraChannel : IDisposable
{
    internal JpegXlExtraChannel(JpegXlExtraChannelInfo info, PixelBuffer pixels)
    {
        Info = info;
        Pixels = pixels;
    }

    /// <summary>What the channel holds.</summary>
    public JpegXlExtraChannelInfo Info { get; }

    /// <summary>The channel's samples, a <see cref="SampleType.Float32"/> gray buffer.</summary>
    public PixelBuffer Pixels { get; }

    /// <summary>Returns the samples' pooled memory.</summary>
    public void Dispose() => Pixels.Dispose();
}
