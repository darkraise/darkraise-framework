namespace Darkraise.Imaging.Codecs.Tiff;

// The TIFF 6.0, EXIF and technical-note tag numbers the codec reads and writes. The codec module may not reference the
// metadata module's ExifTags, so the numbers are its own.
internal static class TiffTags
{
    internal const ushort NewSubfileType = 254;
    internal const ushort SubfileType = 255;
    internal const ushort ImageWidth = 256;
    internal const ushort ImageLength = 257;
    internal const ushort BitsPerSample = 258;
    internal const ushort Compression = 259;
    internal const ushort Photometric = 262;
    internal const ushort FillOrder = 266;
    internal const ushort StripOffsets = 273;
    internal const ushort Orientation = 274;
    internal const ushort SamplesPerPixel = 277;
    internal const ushort RowsPerStrip = 278;
    internal const ushort StripByteCounts = 279;
    internal const ushort XResolution = 282;
    internal const ushort YResolution = 283;
    internal const ushort PlanarConfiguration = 284;
    internal const ushort FreeOffsets = 288;
    internal const ushort FreeByteCounts = 289;
    internal const ushort T4Options = 292;
    internal const ushort ResolutionUnit = 296;
    internal const ushort Predictor = 317;
    internal const ushort ColorMap = 320;
    internal const ushort TileWidth = 322;
    internal const ushort TileLength = 323;
    internal const ushort TileOffsets = 324;
    internal const ushort TileByteCounts = 325;
    internal const ushort SubIfds = 330;
    internal const ushort InkSet = 332;
    internal const ushort ExtraSamples = 338;
    internal const ushort SampleFormat = 339;
    internal const ushort JpegTables = 347;
    internal const ushort JpegInterchangeFormat = 513;
    internal const ushort JpegInterchangeFormatLength = 514;
    internal const ushort YCbCrCoefficients = 529;
    internal const ushort YCbCrSubsampling = 530;
    internal const ushort ReferenceBlackWhite = 532;
    internal const ushort Xmp = 700;
    internal const ushort Iptc = 33723;
    internal const ushort PhotoshopResources = 34377;
    internal const ushort ExifIfd = 34665;
    internal const ushort IccProfile = 34675;
    internal const ushort GpsIfd = 34853;
    internal const ushort MakerNote = 37500;
    internal const ushort InteropIfd = 40965;
}
