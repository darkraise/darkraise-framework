namespace Darkraise.Imaging.Codecs.Heic;

/// <summary>What an auxiliary image of a HEIC file holds, from its <c>auxC</c> URN.</summary>
public enum HeicAuxiliaryKind
{
    /// <summary>
    /// Alpha: <c>urn:mpeg:mpegB:cicp:systems:auxiliary:alpha</c> or <c>urn:mpeg:hevc:2015:auxid:1</c>. The codec also
    /// joins it to the decoded image.
    /// </summary>
    Alpha,

    /// <summary>
    /// A depth map: <c>urn:mpeg:hevc:2015:auxid:2</c> or <c>urn:mpeg:mpegB:cicp:systems:auxiliary:depth</c>.
    /// </summary>
    Depth,

    /// <summary>Any other URN, such as Apple's portrait mattes and HDR gain map; the URN is reported unchanged.</summary>
    Other,
}
