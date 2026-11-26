namespace Darkraise.Imaging.Codecs;

/// <summary>What an <see cref="IImageCodec"/> can do; a member outside its capabilities throws <see cref="NotSupportedException"/>.</summary>
[Flags]
public enum CodecCapabilities
{
    /// <summary>No capability.</summary>
    None = 0,

    /// <summary>Identifies and decodes images.</summary>
    Decode = 1,

    /// <summary>Encodes images.</summary>
    Encode = 2,

    /// <summary>A region decode reads only what the region needs.</summary>
    NativeRegionDecode = 4,

    /// <summary>Decodes frames past the first.</summary>
    MultiFrameDecode = 8,

    /// <summary>Encodes more than one frame into one output.</summary>
    MultiFrameEncode = 16,
}
