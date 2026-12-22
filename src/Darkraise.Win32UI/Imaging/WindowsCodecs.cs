using Darkraise.Imaging.Codecs;
using Darkraise.Win32UI.Imaging.Codecs;

namespace Darkraise.Win32UI.Imaging;

/// <summary>Registers the Windows Imaging Component codecs.</summary>
public static class WindowsCodecs
{
    /// <summary>
    /// Adds the WIC JPEG and TIFF codecs (decode and encode) and the GIF decoder at <see cref="CodecPriority.SystemFallback"/>, so a portable codec for
    /// the same format wins. A WIC codec is skipped only when the builder already holds a codec of its format id that
    /// can do everything it can, so on a builder from <see cref="CodecRegistry.CreateDefault"/> every WIC codec is
    /// skipped: the managed JPEG codec and the portable GIF and TIFF codecs decode and encode. A host that wants WIC for
    /// JPEG, GIF or TIFF adds <c>new WicJpegCodec()</c>, <c>new WicGifCodec()</c> or <c>new WicTiffCodec()</c> itself at
    /// a priority above <see cref="CodecPriority.Default"/>; WIC then reads every file of that format it can, not only
    /// those the portable codec refuses.
    /// </summary>
    /// <param name="builder">The builder to add to.</param>
    /// <returns><paramref name="builder"/>.</returns>
    public static CodecRegistryBuilder AddWindowsCodecs(this CodecRegistryBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        IReadOnlyList<IImageCodec> present = builder.Codecs;
        foreach (IImageCodec codec in (IImageCodec[])[new WicJpegCodec(), new WicTiffCodec(), new WicGifCodec()])
        {
            bool covered = present.Any(existing =>
                string.Equals(existing.Format.Id, codec.Format.Id, StringComparison.Ordinal)
                && (existing.Capabilities & codec.Capabilities) == codec.Capabilities
            );
            if (!covered)
                builder.Add(codec, CodecPriority.SystemFallback);
        }
        return builder;
    }
}
