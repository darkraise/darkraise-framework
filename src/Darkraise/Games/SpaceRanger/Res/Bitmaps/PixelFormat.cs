namespace Darkraise.Games.SpaceRanger.Res.Bitmaps;

public enum PixelFormat
{
    /// <summary>Channel layout not recognized by the converter; raw bytes only.</summary>
    Unknown = 0,

    /// <summary>8 bits per channel, byte order B, G, R, A (matches Windows GDI+ Format32bppArgb pre-multiplied semantics).</summary>
    Bgra32 = 1,

    /// <summary>16-bit RGB565 packed pixel.</summary>
    Rgb565 = 2,

    /// <summary>8-bit palette index plus separate palette buffer.</summary>
    Indexed8 = 3,
}
