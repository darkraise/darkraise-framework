namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

/// <summary>
/// The GIType field at offset 40 of the GI header. Names mirror the VB6 ConvertGI* dispatch.
/// </summary>
public enum GiType
{
    /// <summary>Single layer, uncompressed 32-bit BGRA or 16-bit RGB565.</summary>
    Uncompressed = 0,

    /// <summary>Single encoded 565 layer.</summary>
    Encoded565 = 1,

    /// <summary>Three encoded layers (color + alpha + shadow), 565 + 1-bit shadow.</summary>
    Encoded565WithShadow = 2,

    /// <summary>Two encoded indexed layers (color + alpha-shadow).</summary>
    IndexedEncoded = 3,

    /// <summary>Indexed 8-bit color + 32-bit palette layer.</summary>
    Indexed8 = 4,

    /// <summary>Single layer, OKGR F5 delta-RGBA8888.</summary>
    DeltaRgba = 5,

    /// <summary>Single layer, OKGR F6 delta-5655.</summary>
    Delta5655 = 6,
}
