using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Textures;

/// <summary>Writes a texture file from an image with the mip chain of <see cref="MipChain"/>.</summary>
public static class TextureEncoding
{
    /// <summary>
    /// Encodes <paramref name="source"/> as a DDS 2D texture whose mip levels are made by <see cref="MipChain.Generate"/>,
    /// which <see cref="DdsEncoder"/>'s own box filter does not offer: a Kaiser filter, constant alpha coverage,
    /// renormalised normal-map levels. <see cref="DdsEncoderOptions.Mipmaps"/> and
    /// <see cref="DdsEncoderOptions.MipCount"/> say how many levels are stored; <see cref="MipOptions.MaxLevels"/> and
    /// <see cref="DdsEncoderOptions.Layout"/> are ignored.
    /// </summary>
    /// <param name="source">The image, in any interleaved gray or RGB format.</param>
    /// <param name="output">Receives the DDS file; nothing is written when the encode is refused or cancelled.</param>
    /// <param name="options">The DDS options, or null for the defaults.</param>
    /// <param name="mipOptions">
    /// How the levels are filtered; null is a box filter that is sRGB-correct when <see cref="DdsEncoderOptions.Srgb"/>
    /// is set.
    /// </param>
    /// <param name="cancellationToken">Cancels the encode.</param>
    /// <exception cref="ArgumentException">The options do not fit together, or the file would pass 2 GiB.</exception>
    /// <exception cref="NotSupportedException">The image's format is planar or otherwise unreadable.</exception>
    public static void EncodeDds(
        PixelBuffer source,
        Stream output,
        DdsEncoderOptions? options = null,
        MipOptions? mipOptions = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        options ??= new DdsEncoderOptions();
        if (options.MipCount < 1)
            throw new ArgumentException("The DDS mip count is at least 1.", nameof(options));
        int levels = options.Mipmaps switch
        {
            DdsMipmaps.None => 1,
            DdsMipmaps.Full => MipChain.LevelCount(source.Width, source.Height),
            _ => Math.Min(options.MipCount, MipChain.LevelCount(source.Width, source.Height)),
        };
        mipOptions = (mipOptions ?? new MipOptions { SrgbCorrect = options.Srgb }) with { MaxLevels = levels };
        // A premultiplied texture's levels are filtered from the multiplied pixels, so each is the average of what is
        // stored above it. The channels of a normal map are a direction, which is filtered as it is.
        bool premultiplied = options.Alpha == DdsAlphaHandling.Premultiplied && !mipOptions.NormalMap;
        var writer = new DdsWriter(options with { Layout = DdsFrameLayout.MipLevels }, premultiplied);
        using PixelBuffer? multiplied = premultiplied ? DdsWriter.Premultiply(source, cancellationToken) : null;
        IReadOnlyList<PixelBuffer> chain = MipChain.GenerateLevels(
            multiplied ?? source,
            mipOptions,
            premultiplied,
            cancellationToken
        );
        try
        {
            foreach (PixelBuffer level in chain)
                writer.Add(level, cancellationToken);
            writer.Finish(output, cancellationToken);
        }
        finally
        {
            foreach (PixelBuffer level in chain)
                level.Dispose();
        }
    }
}
