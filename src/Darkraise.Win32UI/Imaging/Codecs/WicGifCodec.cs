using Darkraise.Imaging.Codecs;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>GIF decode, first frame only, through the Windows Imaging Component.</summary>
public sealed class WicGifCodec : WicCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public WicGifCodec()
        : base(new ImageFormatInfo("gif", "GIF", ["image/gif"], [".gif"]), MetadataSupport.None, []) { }

    /// <inheritdoc />
    public override int SniffLength => 6;

    /// <inheritdoc />
    public override bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8);
}
