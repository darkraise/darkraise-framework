namespace Darkraise.Imaging.Metadata;

/// <summary>Tag numbers of TIFF 6, EXIF 3.0, the GPS and Interop directories and DNG 1.7.</summary>
/// <remarks>GPS tags share numbers with other directories, so a GPS tag is looked up only in the GPS directory.</remarks>
public static class ExifTags
{
    /// <summary>TIFF 6 <c>SubfileType</c> (0x00FE), in the IFD0.</summary>
    public const ushort NewSubfileType = 0x00FE;

    /// <summary>TIFF 6 <c>OldSubfileType</c> (0x00FF), in the IFD0.</summary>
    public const ushort SubfileType = 0x00FF;

    /// <summary>TIFF 6 <c>ImageWidth</c> (0x0100), in the IFD0.</summary>
    public const ushort ImageWidth = 0x0100;

    /// <summary>TIFF 6 <c>ImageHeight</c> (0x0101), in the IFD0.</summary>
    public const ushort ImageLength = 0x0101;

    /// <summary>TIFF 6 <c>BitsPerSample</c> (0x0102), in the IFD0.</summary>
    public const ushort BitsPerSample = 0x0102;

    /// <summary>TIFF 6 <c>Compression</c> (0x0103), in the IFD0.</summary>
    public const ushort Compression = 0x0103;

    /// <summary>TIFF 6 <c>PhotometricInterpretation</c> (0x0106), in the IFD0.</summary>
    public const ushort PhotometricInterpretation = 0x0106;

    /// <summary>TIFF 6 <c>Thresholding</c> (0x0107), in the IFD0.</summary>
    public const ushort Thresholding = 0x0107;

    /// <summary>TIFF 6 <c>CellWidth</c> (0x0108), in the IFD0.</summary>
    public const ushort CellWidth = 0x0108;

    /// <summary>TIFF 6 <c>CellLength</c> (0x0109), in the IFD0.</summary>
    public const ushort CellLength = 0x0109;

    /// <summary>TIFF 6 <c>FillOrder</c> (0x010A), in the IFD0.</summary>
    public const ushort FillOrder = 0x010A;

    /// <summary>TIFF 6 <c>DocumentName</c> (0x010D), in the IFD0.</summary>
    public const ushort DocumentName = 0x010D;

    /// <summary>TIFF 6 <c>ImageDescription</c> (0x010E), in the IFD0.</summary>
    public const ushort ImageDescription = 0x010E;

    /// <summary>TIFF 6 <c>Make</c> (0x010F), in the IFD0.</summary>
    public const ushort Make = 0x010F;

    /// <summary>TIFF 6 <c>Model</c> (0x0110), in the IFD0.</summary>
    public const ushort Model = 0x0110;

    /// <summary>TIFF 6 <c>StripOffsets</c> (0x0111), in the IFD0.</summary>
    public const ushort StripOffsets = 0x0111;

    /// <summary>TIFF 6 <c>Orientation</c> (0x0112), in the IFD0.</summary>
    public const ushort Orientation = 0x0112;

    /// <summary>TIFF 6 <c>SamplesPerPixel</c> (0x0115), in the IFD0.</summary>
    public const ushort SamplesPerPixel = 0x0115;

    /// <summary>TIFF 6 <c>RowsPerStrip</c> (0x0116), in the IFD0.</summary>
    public const ushort RowsPerStrip = 0x0116;

    /// <summary>TIFF 6 <c>StripByteCounts</c> (0x0117), in the IFD0.</summary>
    public const ushort StripByteCounts = 0x0117;

    /// <summary>TIFF 6 <c>MinSampleValue</c> (0x0118), in the IFD0.</summary>
    public const ushort MinSampleValue = 0x0118;

    /// <summary>TIFF 6 <c>MaxSampleValue</c> (0x0119), in the IFD0.</summary>
    public const ushort MaxSampleValue = 0x0119;

    /// <summary>TIFF 6 <c>XResolution</c> (0x011A), in the IFD0.</summary>
    public const ushort XResolution = 0x011A;

    /// <summary>TIFF 6 <c>YResolution</c> (0x011B), in the IFD0.</summary>
    public const ushort YResolution = 0x011B;

    /// <summary>TIFF 6 <c>PlanarConfiguration</c> (0x011C), in the IFD0.</summary>
    public const ushort PlanarConfiguration = 0x011C;

    /// <summary>TIFF 6 <c>PageName</c> (0x011D), in the IFD0.</summary>
    public const ushort PageName = 0x011D;

    /// <summary>TIFF 6 <c>XPosition</c> (0x011E), in the IFD0.</summary>
    public const ushort XPosition = 0x011E;

    /// <summary>TIFF 6 <c>YPosition</c> (0x011F), in the IFD0.</summary>
    public const ushort YPosition = 0x011F;

    /// <summary>TIFF 6 <c>FreeOffsets</c> (0x0120), in the IFD0.</summary>
    public const ushort FreeOffsets = 0x0120;

    /// <summary>TIFF 6 <c>FreeByteCounts</c> (0x0121), in the IFD0.</summary>
    public const ushort FreeByteCounts = 0x0121;

    /// <summary>TIFF 6 <c>GrayResponseUnit</c> (0x0122), in the IFD0.</summary>
    public const ushort GrayResponseUnit = 0x0122;

    /// <summary>TIFF 6 <c>GrayResponseCurve</c> (0x0123), in the IFD0.</summary>
    public const ushort GrayResponseCurve = 0x0123;

    /// <summary>TIFF 6 <c>T4Options</c> (0x0124), in the IFD0.</summary>
    public const ushort T4Options = 0x0124;

    /// <summary>TIFF 6 <c>T6Options</c> (0x0125), in the IFD0.</summary>
    public const ushort T6Options = 0x0125;

    /// <summary>TIFF 6 <c>ResolutionUnit</c> (0x0128), in the IFD0.</summary>
    public const ushort ResolutionUnit = 0x0128;

    /// <summary>TIFF 6 <c>PageNumber</c> (0x0129), in the IFD0.</summary>
    public const ushort PageNumber = 0x0129;

    /// <summary>TIFF 6 <c>TransferFunction</c> (0x012D), in the IFD0.</summary>
    public const ushort TransferFunction = 0x012D;

    /// <summary>TIFF 6 <c>Software</c> (0x0131), in the IFD0.</summary>
    public const ushort Software = 0x0131;

    /// <summary>TIFF 6 <c>ModifyDate</c> (0x0132), in the IFD0.</summary>
    public const ushort DateTime = 0x0132;

    /// <summary>TIFF 6 <c>Artist</c> (0x013B), in the IFD0.</summary>
    public const ushort Artist = 0x013B;

    /// <summary>TIFF 6 <c>HostComputer</c> (0x013C), in the IFD0.</summary>
    public const ushort HostComputer = 0x013C;

    /// <summary>TIFF 6 <c>Predictor</c> (0x013D), in the IFD0.</summary>
    public const ushort Predictor = 0x013D;

    /// <summary>TIFF 6 <c>WhitePoint</c> (0x013E), in the IFD0.</summary>
    public const ushort WhitePoint = 0x013E;

    /// <summary>TIFF 6 <c>PrimaryChromaticities</c> (0x013F), in the IFD0.</summary>
    public const ushort PrimaryChromaticities = 0x013F;

    /// <summary>TIFF 6 <c>ColorMap</c> (0x0140), in the IFD0.</summary>
    public const ushort ColorMap = 0x0140;

    /// <summary>TIFF 6 <c>HalftoneHints</c> (0x0141), in the IFD0.</summary>
    public const ushort HalftoneHints = 0x0141;

    /// <summary>TIFF 6 <c>TileWidth</c> (0x0142), in the IFD0.</summary>
    public const ushort TileWidth = 0x0142;

    /// <summary>TIFF 6 <c>TileLength</c> (0x0143), in the IFD0.</summary>
    public const ushort TileLength = 0x0143;

    /// <summary>TIFF 6 <c>TileOffsets</c> (0x0144), in the IFD0.</summary>
    public const ushort TileOffsets = 0x0144;

    /// <summary>TIFF 6 <c>TileByteCounts</c> (0x0145), in the IFD0.</summary>
    public const ushort TileByteCounts = 0x0145;

    /// <summary>TIFF 6 <c>SubIFD</c> (0x014A), in the IFD0.</summary>
    public const ushort SubIfds = 0x014A;

    /// <summary>TIFF 6 <c>InkSet</c> (0x014C), in the IFD0.</summary>
    public const ushort InkSet = 0x014C;

    /// <summary>TIFF 6 <c>InkNames</c> (0x014D), in the IFD0.</summary>
    public const ushort InkNames = 0x014D;

    /// <summary>TIFF 6 <c>NumberofInks</c> (0x014E), in the IFD0.</summary>
    public const ushort NumberOfInks = 0x014E;

    /// <summary>TIFF 6 <c>DotRange</c> (0x0150), in the IFD0.</summary>
    public const ushort DotRange = 0x0150;

    /// <summary>TIFF 6 <c>TargetPrinter</c> (0x0151), in the IFD0.</summary>
    public const ushort TargetPrinter = 0x0151;

    /// <summary>TIFF 6 <c>ExtraSamples</c> (0x0152), in the IFD0.</summary>
    public const ushort ExtraSamples = 0x0152;

    /// <summary>TIFF 6 <c>SampleFormat</c> (0x0153), in the IFD0.</summary>
    public const ushort SampleFormat = 0x0153;

    /// <summary>TIFF 6 <c>SMinSampleValue</c> (0x0154), in the IFD0.</summary>
    public const ushort SMinSampleValue = 0x0154;

    /// <summary>TIFF 6 <c>SMaxSampleValue</c> (0x0155), in the IFD0.</summary>
    public const ushort SMaxSampleValue = 0x0155;

    /// <summary>TIFF 6 <c>TransferRange</c> (0x0156), in the IFD0.</summary>
    public const ushort TransferRange = 0x0156;

    /// <summary>TIFF 6 <c>JPEGProc</c> (0x0200), in the IFD0.</summary>
    public const ushort JpegProc = 0x0200;

    /// <summary>TIFF 6 <c>ThumbnailOffset</c> (0x0201), in the IFD0.</summary>
    public const ushort JpegInterchangeFormat = 0x0201;

    /// <summary>TIFF 6 <c>ThumbnailLength</c> (0x0202), in the IFD0.</summary>
    public const ushort JpegInterchangeFormatLength = 0x0202;

    /// <summary>TIFF 6 <c>JPEGRestartInterval</c> (0x0203), in the IFD0.</summary>
    public const ushort JpegRestartInterval = 0x0203;

    /// <summary>TIFF 6 <c>JPEGLosslessPredictors</c> (0x0205), in the IFD0.</summary>
    public const ushort JpegLosslessPredictors = 0x0205;

    /// <summary>TIFF 6 <c>JPEGPointTransforms</c> (0x0206), in the IFD0.</summary>
    public const ushort JpegPointTransforms = 0x0206;

    /// <summary>TIFF 6 <c>JPEGQTables</c> (0x0207), in the IFD0.</summary>
    public const ushort JpegQTables = 0x0207;

    /// <summary>TIFF 6 <c>JPEGDCTables</c> (0x0208), in the IFD0.</summary>
    public const ushort JpegDCTables = 0x0208;

    /// <summary>TIFF 6 <c>JPEGACTables</c> (0x0209), in the IFD0.</summary>
    public const ushort JpegACTables = 0x0209;

    /// <summary>TIFF 6 <c>YCbCrCoefficients</c> (0x0211), in the IFD0.</summary>
    public const ushort YCbCrCoefficients = 0x0211;

    /// <summary>TIFF 6 <c>YCbCrSubSampling</c> (0x0212), in the IFD0.</summary>
    public const ushort YCbCrSubSampling = 0x0212;

    /// <summary>TIFF 6 <c>YCbCrPositioning</c> (0x0213), in the IFD0.</summary>
    public const ushort YCbCrPositioning = 0x0213;

    /// <summary>TIFF 6 <c>ReferenceBlackWhite</c> (0x0214), in the IFD0.</summary>
    public const ushort ReferenceBlackWhite = 0x0214;

    /// <summary>TIFF 6 <c>Copyright</c> (0x8298), in the IFD0.</summary>
    public const ushort Copyright = 0x8298;

    /// <summary>TIFF 6 <c>ApplicationNotes</c> (0x02BC), in the IFD0.</summary>
    public const ushort Xmp = 0x02BC;

    /// <summary>TIFF 6 <c>IPTC-NAA</c> (0x83BB), in the IFD0.</summary>
    public const ushort Iptc = 0x83BB;

    /// <summary>TIFF 6 <c>PhotoshopSettings</c> (0x8649), in the IFD0.</summary>
    public const ushort PhotoshopResources = 0x8649;

    /// <summary>TIFF 6 <c>ICC_Profile</c> (0x8773), in the IFD0.</summary>
    public const ushort IccProfile = 0x8773;

    /// <summary>TIFF 6 <c>ExifOffset</c> (0x8769), in the IFD0.</summary>
    public const ushort ExifIfd = 0x8769;

    /// <summary>TIFF 6 <c>GPSInfo</c> (0x8825), in the IFD0.</summary>
    public const ushort GpsIfd = 0x8825;

    /// <summary>EXIF 3.0 <c>ExposureTime</c> (0x829A), in the ExifIFD.</summary>
    public const ushort ExposureTime = 0x829A;

    /// <summary>EXIF 3.0 <c>FNumber</c> (0x829D), in the ExifIFD.</summary>
    public const ushort FNumber = 0x829D;

    /// <summary>EXIF 3.0 <c>ExposureProgram</c> (0x8822), in the ExifIFD.</summary>
    public const ushort ExposureProgram = 0x8822;

    /// <summary>EXIF 3.0 <c>SpectralSensitivity</c> (0x8824), in the ExifIFD.</summary>
    public const ushort SpectralSensitivity = 0x8824;

    /// <summary>EXIF 3.0 <c>ISO</c> (0x8827), in the ExifIFD.</summary>
    public const ushort PhotographicSensitivity = 0x8827;

    /// <summary>EXIF 3.0 <c>Opto-ElectricConvFactor</c> (0x8828), in the ExifIFD.</summary>
    public const ushort Oecf = 0x8828;

    /// <summary>EXIF 3.0 <c>SensitivityType</c> (0x8830), in the ExifIFD.</summary>
    public const ushort SensitivityType = 0x8830;

    /// <summary>EXIF 3.0 <c>StandardOutputSensitivity</c> (0x8831), in the ExifIFD.</summary>
    public const ushort StandardOutputSensitivity = 0x8831;

    /// <summary>EXIF 3.0 <c>RecommendedExposureIndex</c> (0x8832), in the ExifIFD.</summary>
    public const ushort RecommendedExposureIndex = 0x8832;

    /// <summary>EXIF 3.0 <c>ISOSpeed</c> (0x8833), in the ExifIFD.</summary>
    public const ushort IsoSpeed = 0x8833;

    /// <summary>EXIF 3.0 <c>ISOSpeedLatitudeyyy</c> (0x8834), in the ExifIFD.</summary>
    public const ushort IsoSpeedLatitudeYyy = 0x8834;

    /// <summary>EXIF 3.0 <c>ISOSpeedLatitudezzz</c> (0x8835), in the ExifIFD.</summary>
    public const ushort IsoSpeedLatitudeZzz = 0x8835;

    /// <summary>EXIF 3.0 <c>ExifVersion</c> (0x9000), in the ExifIFD.</summary>
    public const ushort ExifVersion = 0x9000;

    /// <summary>EXIF 3.0 <c>DateTimeOriginal</c> (0x9003), in the ExifIFD.</summary>
    public const ushort DateTimeOriginal = 0x9003;

    /// <summary>EXIF 3.0 <c>CreateDate</c> (0x9004), in the ExifIFD.</summary>
    public const ushort DateTimeDigitized = 0x9004;

    /// <summary>EXIF 3.0 <c>OffsetTime</c> (0x9010), in the ExifIFD.</summary>
    public const ushort OffsetTime = 0x9010;

    /// <summary>EXIF 3.0 <c>OffsetTimeOriginal</c> (0x9011), in the ExifIFD.</summary>
    public const ushort OffsetTimeOriginal = 0x9011;

    /// <summary>EXIF 3.0 <c>OffsetTimeDigitized</c> (0x9012), in the ExifIFD.</summary>
    public const ushort OffsetTimeDigitized = 0x9012;

    /// <summary>EXIF 3.0 <c>ComponentsConfiguration</c> (0x9101), in the ExifIFD.</summary>
    public const ushort ComponentsConfiguration = 0x9101;

    /// <summary>EXIF 3.0 <c>CompressedBitsPerPixel</c> (0x9102), in the ExifIFD.</summary>
    public const ushort CompressedBitsPerPixel = 0x9102;

    /// <summary>EXIF 3.0 <c>ShutterSpeedValue</c> (0x9201), in the ExifIFD.</summary>
    public const ushort ShutterSpeedValue = 0x9201;

    /// <summary>EXIF 3.0 <c>ApertureValue</c> (0x9202), in the ExifIFD.</summary>
    public const ushort ApertureValue = 0x9202;

    /// <summary>EXIF 3.0 <c>BrightnessValue</c> (0x9203), in the ExifIFD.</summary>
    public const ushort BrightnessValue = 0x9203;

    /// <summary>EXIF 3.0 <c>ExposureCompensation</c> (0x9204), in the ExifIFD.</summary>
    public const ushort ExposureBiasValue = 0x9204;

    /// <summary>EXIF 3.0 <c>MaxApertureValue</c> (0x9205), in the ExifIFD.</summary>
    public const ushort MaxApertureValue = 0x9205;

    /// <summary>EXIF 3.0 <c>SubjectDistance</c> (0x9206), in the ExifIFD.</summary>
    public const ushort SubjectDistance = 0x9206;

    /// <summary>EXIF 3.0 <c>MeteringMode</c> (0x9207), in the ExifIFD.</summary>
    public const ushort MeteringMode = 0x9207;

    /// <summary>EXIF 3.0 <c>LightSource</c> (0x9208), in the ExifIFD.</summary>
    public const ushort LightSource = 0x9208;

    /// <summary>EXIF 3.0 <c>Flash</c> (0x9209), in the ExifIFD.</summary>
    public const ushort Flash = 0x9209;

    /// <summary>EXIF 3.0 <c>FocalLength</c> (0x920A), in the ExifIFD.</summary>
    public const ushort FocalLength = 0x920A;

    /// <summary>EXIF 3.0 <c>SubjectArea</c> (0x9214), in the ExifIFD.</summary>
    public const ushort SubjectArea = 0x9214;

    /// <summary>EXIF 3.0 <c>MakerNote</c> (0x927C), in the ExifIFD.</summary>
    public const ushort MakerNote = 0x927C;

    /// <summary>EXIF 3.0 <c>UserComment</c> (0x9286), in the ExifIFD.</summary>
    public const ushort UserComment = 0x9286;

    /// <summary>EXIF 3.0 <c>SubSecTime</c> (0x9290), in the ExifIFD.</summary>
    public const ushort SubSecTime = 0x9290;

    /// <summary>EXIF 3.0 <c>SubSecTimeOriginal</c> (0x9291), in the ExifIFD.</summary>
    public const ushort SubSecTimeOriginal = 0x9291;

    /// <summary>EXIF 3.0 <c>SubSecTimeDigitized</c> (0x9292), in the ExifIFD.</summary>
    public const ushort SubSecTimeDigitized = 0x9292;

    /// <summary>EXIF 3.0 <c>AmbientTemperature</c> (0x9400), in the ExifIFD.</summary>
    public const ushort Temperature = 0x9400;

    /// <summary>EXIF 3.0 <c>Humidity</c> (0x9401), in the ExifIFD.</summary>
    public const ushort Humidity = 0x9401;

    /// <summary>EXIF 3.0 <c>Pressure</c> (0x9402), in the ExifIFD.</summary>
    public const ushort Pressure = 0x9402;

    /// <summary>EXIF 3.0 <c>WaterDepth</c> (0x9403), in the ExifIFD.</summary>
    public const ushort WaterDepth = 0x9403;

    /// <summary>EXIF 3.0 <c>Acceleration</c> (0x9404), in the ExifIFD.</summary>
    public const ushort Acceleration = 0x9404;

    /// <summary>EXIF 3.0 <c>CameraElevationAngle</c> (0x9405), in the ExifIFD.</summary>
    public const ushort CameraElevationAngle = 0x9405;

    /// <summary>EXIF 3.0 <c>FlashpixVersion</c> (0xA000), in the ExifIFD.</summary>
    public const ushort FlashpixVersion = 0xA000;

    /// <summary>EXIF 3.0 <c>ColorSpace</c> (0xA001), in the ExifIFD.</summary>
    public const ushort ColorSpace = 0xA001;

    /// <summary>EXIF 3.0 <c>ExifImageWidth</c> (0xA002), in the ExifIFD.</summary>
    public const ushort PixelXDimension = 0xA002;

    /// <summary>EXIF 3.0 <c>ExifImageHeight</c> (0xA003), in the ExifIFD.</summary>
    public const ushort PixelYDimension = 0xA003;

    /// <summary>EXIF 3.0 <c>RelatedSoundFile</c> (0xA004), in the ExifIFD.</summary>
    public const ushort RelatedSoundFile = 0xA004;

    /// <summary>EXIF 3.0 <c>InteropOffset</c> (0xA005), in the ExifIFD.</summary>
    public const ushort InteropIfd = 0xA005;

    /// <summary>EXIF 3.0 <c>FlashEnergy</c> (0xA20B), in the ExifIFD.</summary>
    public const ushort FlashEnergy = 0xA20B;

    /// <summary>EXIF 3.0 <c>SpatialFrequencyResponse</c> (0xA20C), in the ExifIFD.</summary>
    public const ushort SpatialFrequencyResponse = 0xA20C;

    /// <summary>EXIF 3.0 <c>FocalPlaneXResolution</c> (0xA20E), in the ExifIFD.</summary>
    public const ushort FocalPlaneXResolution = 0xA20E;

    /// <summary>EXIF 3.0 <c>FocalPlaneYResolution</c> (0xA20F), in the ExifIFD.</summary>
    public const ushort FocalPlaneYResolution = 0xA20F;

    /// <summary>EXIF 3.0 <c>FocalPlaneResolutionUnit</c> (0xA210), in the ExifIFD.</summary>
    public const ushort FocalPlaneResolutionUnit = 0xA210;

    /// <summary>EXIF 3.0 <c>SubjectLocation</c> (0xA214), in the ExifIFD.</summary>
    public const ushort SubjectLocation = 0xA214;

    /// <summary>EXIF 3.0 <c>ExposureIndex</c> (0xA215), in the ExifIFD.</summary>
    public const ushort ExposureIndex = 0xA215;

    /// <summary>EXIF 3.0 <c>SensingMethod</c> (0xA217), in the ExifIFD.</summary>
    public const ushort SensingMethod = 0xA217;

    /// <summary>EXIF 3.0 <c>FileSource</c> (0xA300), in the ExifIFD.</summary>
    public const ushort FileSource = 0xA300;

    /// <summary>EXIF 3.0 <c>SceneType</c> (0xA301), in the ExifIFD.</summary>
    public const ushort SceneType = 0xA301;

    /// <summary>EXIF 3.0 <c>CFAPattern</c> (0xA302), in the ExifIFD.</summary>
    public const ushort CfaPattern = 0xA302;

    /// <summary>EXIF 3.0 <c>CustomRendered</c> (0xA401), in the ExifIFD.</summary>
    public const ushort CustomRendered = 0xA401;

    /// <summary>EXIF 3.0 <c>ExposureMode</c> (0xA402), in the ExifIFD.</summary>
    public const ushort ExposureMode = 0xA402;

    /// <summary>EXIF 3.0 <c>WhiteBalance</c> (0xA403), in the ExifIFD.</summary>
    public const ushort WhiteBalance = 0xA403;

    /// <summary>EXIF 3.0 <c>DigitalZoomRatio</c> (0xA404), in the ExifIFD.</summary>
    public const ushort DigitalZoomRatio = 0xA404;

    /// <summary>EXIF 3.0 <c>FocalLengthIn35mmFormat</c> (0xA405), in the ExifIFD.</summary>
    public const ushort FocalLengthIn35mmFilm = 0xA405;

    /// <summary>EXIF 3.0 <c>SceneCaptureType</c> (0xA406), in the ExifIFD.</summary>
    public const ushort SceneCaptureType = 0xA406;

    /// <summary>EXIF 3.0 <c>GainControl</c> (0xA407), in the ExifIFD.</summary>
    public const ushort GainControl = 0xA407;

    /// <summary>EXIF 3.0 <c>Contrast</c> (0xA408), in the ExifIFD.</summary>
    public const ushort Contrast = 0xA408;

    /// <summary>EXIF 3.0 <c>Saturation</c> (0xA409), in the ExifIFD.</summary>
    public const ushort Saturation = 0xA409;

    /// <summary>EXIF 3.0 <c>Sharpness</c> (0xA40A), in the ExifIFD.</summary>
    public const ushort Sharpness = 0xA40A;

    /// <summary>EXIF 3.0 <c>DeviceSettingDescription</c> (0xA40B), in the ExifIFD.</summary>
    public const ushort DeviceSettingDescription = 0xA40B;

    /// <summary>EXIF 3.0 <c>SubjectDistanceRange</c> (0xA40C), in the ExifIFD.</summary>
    public const ushort SubjectDistanceRange = 0xA40C;

    /// <summary>EXIF 3.0 <c>ImageUniqueID</c> (0xA420), in the ExifIFD.</summary>
    public const ushort ImageUniqueId = 0xA420;

    /// <summary>EXIF 3.0 <c>OwnerName</c> (0xA430), in the ExifIFD.</summary>
    public const ushort CameraOwnerName = 0xA430;

    /// <summary>EXIF 3.0 <c>SerialNumber</c> (0xA431), in the ExifIFD.</summary>
    public const ushort BodySerialNumber = 0xA431;

    /// <summary>EXIF 3.0 <c>LensInfo</c> (0xA432), in the ExifIFD.</summary>
    public const ushort LensSpecification = 0xA432;

    /// <summary>EXIF 3.0 <c>LensMake</c> (0xA433), in the ExifIFD.</summary>
    public const ushort LensMake = 0xA433;

    /// <summary>EXIF 3.0 <c>LensModel</c> (0xA434), in the ExifIFD.</summary>
    public const ushort LensModel = 0xA434;

    /// <summary>EXIF 3.0 <c>LensSerialNumber</c> (0xA435), in the ExifIFD.</summary>
    public const ushort LensSerialNumber = 0xA435;

    /// <summary>EXIF 3.0 <c>ImageTitle</c> (0xA436), in the ExifIFD.</summary>
    public const ushort ImageTitle = 0xA436;

    /// <summary>EXIF 3.0 <c>Photographer</c> (0xA437), in the ExifIFD.</summary>
    public const ushort Photographer = 0xA437;

    /// <summary>EXIF 3.0 <c>ImageEditor</c> (0xA438), in the ExifIFD.</summary>
    public const ushort ImageEditor = 0xA438;

    /// <summary>EXIF 3.0 <c>CameraFirmware</c> (0xA439), in the ExifIFD.</summary>
    public const ushort CameraFirmware = 0xA439;

    /// <summary>EXIF 3.0 <c>RAWDevelopingSoftware</c> (0xA43A), in the ExifIFD.</summary>
    public const ushort RawDevelopingSoftware = 0xA43A;

    /// <summary>EXIF 3.0 <c>ImageEditingSoftware</c> (0xA43B), in the ExifIFD.</summary>
    public const ushort ImageEditingSoftware = 0xA43B;

    /// <summary>EXIF 3.0 <c>MetadataEditingSoftware</c> (0xA43C), in the ExifIFD.</summary>
    public const ushort MetadataEditingSoftware = 0xA43C;

    /// <summary>EXIF 3.0 <c>CompositeImage</c> (0xA460), in the ExifIFD.</summary>
    public const ushort CompositeImage = 0xA460;

    /// <summary>EXIF 3.0 <c>CompositeImageCount</c> (0xA461), in the ExifIFD.</summary>
    public const ushort SourceImageNumberOfCompositeImage = 0xA461;

    /// <summary>EXIF 3.0 <c>CompositeImageExposureTimes</c> (0xA462), in the ExifIFD.</summary>
    public const ushort SourceExposureTimesOfCompositeImage = 0xA462;

    /// <summary>EXIF 3.0 <c>Gamma</c> (0xA500), in the ExifIFD.</summary>
    public const ushort Gamma = 0xA500;

    /// <summary>EXIF 3.0 <c>InteropIndex</c> (0x0001), in the Interop IFD.</summary>
    public const ushort InteroperabilityIndex = 0x0001;

    /// <summary>EXIF 3.0 <c>InteropVersion</c> (0x0002), in the Interop IFD.</summary>
    public const ushort InteroperabilityVersion = 0x0002;

    /// <summary>EXIF 3.0 <c>RelatedImageFileFormat</c> (0x1000), in the Interop IFD.</summary>
    public const ushort RelatedImageFileFormat = 0x1000;

    /// <summary>EXIF 3.0 <c>RelatedImageWidth</c> (0x1001), in the Interop IFD.</summary>
    public const ushort RelatedImageWidth = 0x1001;

    /// <summary>EXIF 3.0 <c>RelatedImageHeight</c> (0x1002), in the Interop IFD.</summary>
    public const ushort RelatedImageLength = 0x1002;

    /// <summary>GPS <c>GPSVersionID</c> (0x0000), in the GPS IFD.</summary>
    public const ushort GpsVersionId = 0x0000;

    /// <summary>GPS <c>GPSLatitudeRef</c> (0x0001), in the GPS IFD.</summary>
    public const ushort GpsLatitudeRef = 0x0001;

    /// <summary>GPS <c>GPSLatitude</c> (0x0002), in the GPS IFD.</summary>
    public const ushort GpsLatitude = 0x0002;

    /// <summary>GPS <c>GPSLongitudeRef</c> (0x0003), in the GPS IFD.</summary>
    public const ushort GpsLongitudeRef = 0x0003;

    /// <summary>GPS <c>GPSLongitude</c> (0x0004), in the GPS IFD.</summary>
    public const ushort GpsLongitude = 0x0004;

    /// <summary>GPS <c>GPSAltitudeRef</c> (0x0005), in the GPS IFD.</summary>
    public const ushort GpsAltitudeRef = 0x0005;

    /// <summary>GPS <c>GPSAltitude</c> (0x0006), in the GPS IFD.</summary>
    public const ushort GpsAltitude = 0x0006;

    /// <summary>GPS <c>GPSTimeStamp</c> (0x0007), in the GPS IFD.</summary>
    public const ushort GpsTimeStamp = 0x0007;

    /// <summary>GPS <c>GPSSatellites</c> (0x0008), in the GPS IFD.</summary>
    public const ushort GpsSatellites = 0x0008;

    /// <summary>GPS <c>GPSStatus</c> (0x0009), in the GPS IFD.</summary>
    public const ushort GpsStatus = 0x0009;

    /// <summary>GPS <c>GPSMeasureMode</c> (0x000A), in the GPS IFD.</summary>
    public const ushort GpsMeasureMode = 0x000A;

    /// <summary>GPS <c>GPSDOP</c> (0x000B), in the GPS IFD.</summary>
    public const ushort GpsDop = 0x000B;

    /// <summary>GPS <c>GPSSpeedRef</c> (0x000C), in the GPS IFD.</summary>
    public const ushort GpsSpeedRef = 0x000C;

    /// <summary>GPS <c>GPSSpeed</c> (0x000D), in the GPS IFD.</summary>
    public const ushort GpsSpeed = 0x000D;

    /// <summary>GPS <c>GPSTrackRef</c> (0x000E), in the GPS IFD.</summary>
    public const ushort GpsTrackRef = 0x000E;

    /// <summary>GPS <c>GPSTrack</c> (0x000F), in the GPS IFD.</summary>
    public const ushort GpsTrack = 0x000F;

    /// <summary>GPS <c>GPSImgDirectionRef</c> (0x0010), in the GPS IFD.</summary>
    public const ushort GpsImgDirectionRef = 0x0010;

    /// <summary>GPS <c>GPSImgDirection</c> (0x0011), in the GPS IFD.</summary>
    public const ushort GpsImgDirection = 0x0011;

    /// <summary>GPS <c>GPSMapDatum</c> (0x0012), in the GPS IFD.</summary>
    public const ushort GpsMapDatum = 0x0012;

    /// <summary>GPS <c>GPSDestLatitudeRef</c> (0x0013), in the GPS IFD.</summary>
    public const ushort GpsDestLatitudeRef = 0x0013;

    /// <summary>GPS <c>GPSDestLatitude</c> (0x0014), in the GPS IFD.</summary>
    public const ushort GpsDestLatitude = 0x0014;

    /// <summary>GPS <c>GPSDestLongitudeRef</c> (0x0015), in the GPS IFD.</summary>
    public const ushort GpsDestLongitudeRef = 0x0015;

    /// <summary>GPS <c>GPSDestLongitude</c> (0x0016), in the GPS IFD.</summary>
    public const ushort GpsDestLongitude = 0x0016;

    /// <summary>GPS <c>GPSDestBearingRef</c> (0x0017), in the GPS IFD.</summary>
    public const ushort GpsDestBearingRef = 0x0017;

    /// <summary>GPS <c>GPSDestBearing</c> (0x0018), in the GPS IFD.</summary>
    public const ushort GpsDestBearing = 0x0018;

    /// <summary>GPS <c>GPSDestDistanceRef</c> (0x0019), in the GPS IFD.</summary>
    public const ushort GpsDestDistanceRef = 0x0019;

    /// <summary>GPS <c>GPSDestDistance</c> (0x001A), in the GPS IFD.</summary>
    public const ushort GpsDestDistance = 0x001A;

    /// <summary>GPS <c>GPSProcessingMethod</c> (0x001B), in the GPS IFD.</summary>
    public const ushort GpsProcessingMethod = 0x001B;

    /// <summary>GPS <c>GPSAreaInformation</c> (0x001C), in the GPS IFD.</summary>
    public const ushort GpsAreaInformation = 0x001C;

    /// <summary>GPS <c>GPSDateStamp</c> (0x001D), in the GPS IFD.</summary>
    public const ushort GpsDateStamp = 0x001D;

    /// <summary>GPS <c>GPSDifferential</c> (0x001E), in the GPS IFD.</summary>
    public const ushort GpsDifferential = 0x001E;

    /// <summary>GPS <c>GPSHPositioningError</c> (0x001F), in the GPS IFD.</summary>
    public const ushort GpsHPositioningError = 0x001F;

    /// <summary>DNG 1.7 <c>DNGVersion</c> (0xC612), in the IFD0 or raw IFD.</summary>
    public const ushort DngVersion = 0xC612;

    /// <summary>DNG 1.7 <c>DNGBackwardVersion</c> (0xC613), in the IFD0 or raw IFD.</summary>
    public const ushort DngBackwardVersion = 0xC613;

    /// <summary>DNG 1.7 <c>UniqueCameraModel</c> (0xC614), in the IFD0 or raw IFD.</summary>
    public const ushort UniqueCameraModel = 0xC614;

    /// <summary>DNG 1.7 <c>LocalizedCameraModel</c> (0xC615), in the IFD0 or raw IFD.</summary>
    public const ushort LocalizedCameraModel = 0xC615;

    /// <summary>DNG 1.7 <c>CFAPlaneColor</c> (0xC616), in the IFD0 or raw IFD.</summary>
    public const ushort CfaPlaneColor = 0xC616;

    /// <summary>DNG 1.7 <c>CFALayout</c> (0xC617), in the IFD0 or raw IFD.</summary>
    public const ushort CfaLayout = 0xC617;

    /// <summary>DNG 1.7 <c>LinearizationTable</c> (0xC618), in the IFD0 or raw IFD.</summary>
    public const ushort LinearizationTable = 0xC618;

    /// <summary>DNG 1.7 <c>BlackLevelRepeatDim</c> (0xC619), in the IFD0 or raw IFD.</summary>
    public const ushort BlackLevelRepeatDim = 0xC619;

    /// <summary>DNG 1.7 <c>BlackLevel</c> (0xC61A), in the IFD0 or raw IFD.</summary>
    public const ushort BlackLevel = 0xC61A;

    /// <summary>DNG 1.7 <c>BlackLevelDeltaH</c> (0xC61B), in the IFD0 or raw IFD.</summary>
    public const ushort BlackLevelDeltaH = 0xC61B;

    /// <summary>DNG 1.7 <c>BlackLevelDeltaV</c> (0xC61C), in the IFD0 or raw IFD.</summary>
    public const ushort BlackLevelDeltaV = 0xC61C;

    /// <summary>DNG 1.7 <c>WhiteLevel</c> (0xC61D), in the IFD0 or raw IFD.</summary>
    public const ushort WhiteLevel = 0xC61D;

    /// <summary>DNG 1.7 <c>DefaultScale</c> (0xC61E), in the IFD0 or raw IFD.</summary>
    public const ushort DefaultScale = 0xC61E;

    /// <summary>DNG 1.7 <c>DefaultCropOrigin</c> (0xC61F), in the IFD0 or raw IFD.</summary>
    public const ushort DefaultCropOrigin = 0xC61F;

    /// <summary>DNG 1.7 <c>DefaultCropSize</c> (0xC620), in the IFD0 or raw IFD.</summary>
    public const ushort DefaultCropSize = 0xC620;

    /// <summary>DNG 1.7 <c>ColorMatrix1</c> (0xC621), in the IFD0 or raw IFD.</summary>
    public const ushort ColorMatrix1 = 0xC621;

    /// <summary>DNG 1.7 <c>ColorMatrix2</c> (0xC622), in the IFD0 or raw IFD.</summary>
    public const ushort ColorMatrix2 = 0xC622;

    /// <summary>DNG 1.7 <c>CameraCalibration1</c> (0xC623), in the IFD0 or raw IFD.</summary>
    public const ushort CameraCalibration1 = 0xC623;

    /// <summary>DNG 1.7 <c>CameraCalibration2</c> (0xC624), in the IFD0 or raw IFD.</summary>
    public const ushort CameraCalibration2 = 0xC624;

    /// <summary>DNG 1.7 <c>ReductionMatrix1</c> (0xC625), in the IFD0 or raw IFD.</summary>
    public const ushort ReductionMatrix1 = 0xC625;

    /// <summary>DNG 1.7 <c>ReductionMatrix2</c> (0xC626), in the IFD0 or raw IFD.</summary>
    public const ushort ReductionMatrix2 = 0xC626;

    /// <summary>DNG 1.7 <c>AnalogBalance</c> (0xC627), in the IFD0 or raw IFD.</summary>
    public const ushort AnalogBalance = 0xC627;

    /// <summary>DNG 1.7 <c>AsShotNeutral</c> (0xC628), in the IFD0 or raw IFD.</summary>
    public const ushort AsShotNeutral = 0xC628;

    /// <summary>DNG 1.7 <c>AsShotWhiteXY</c> (0xC629), in the IFD0 or raw IFD.</summary>
    public const ushort AsShotWhiteXY = 0xC629;

    /// <summary>DNG 1.7 <c>BaselineExposure</c> (0xC62A), in the IFD0 or raw IFD.</summary>
    public const ushort BaselineExposure = 0xC62A;

    /// <summary>DNG 1.7 <c>BaselineNoise</c> (0xC62B), in the IFD0 or raw IFD.</summary>
    public const ushort BaselineNoise = 0xC62B;

    /// <summary>DNG 1.7 <c>BaselineSharpness</c> (0xC62C), in the IFD0 or raw IFD.</summary>
    public const ushort BaselineSharpness = 0xC62C;

    /// <summary>DNG 1.7 <c>BayerGreenSplit</c> (0xC62D), in the IFD0 or raw IFD.</summary>
    public const ushort BayerGreenSplit = 0xC62D;

    /// <summary>DNG 1.7 <c>LinearResponseLimit</c> (0xC62E), in the IFD0 or raw IFD.</summary>
    public const ushort LinearResponseLimit = 0xC62E;

    /// <summary>DNG 1.7 <c>CameraSerialNumber</c> (0xC62F), in the IFD0 or raw IFD.</summary>
    public const ushort CameraSerialNumber = 0xC62F;

    /// <summary>DNG 1.7 <c>DNGLensInfo</c> (0xC630), in the IFD0 or raw IFD.</summary>
    public const ushort LensInfo = 0xC630;

    /// <summary>DNG 1.7 <c>ChromaBlurRadius</c> (0xC631), in the IFD0 or raw IFD.</summary>
    public const ushort ChromaBlurRadius = 0xC631;

    /// <summary>DNG 1.7 <c>AntiAliasStrength</c> (0xC632), in the IFD0 or raw IFD.</summary>
    public const ushort AntiAliasStrength = 0xC632;

    /// <summary>DNG 1.7 <c>ShadowScale</c> (0xC633), in the IFD0 or raw IFD.</summary>
    public const ushort ShadowScale = 0xC633;

    /// <summary>DNG 1.7 <c>DNGPrivateData</c> (0xC634), in the IFD0 or raw IFD.</summary>
    public const ushort DngPrivateData = 0xC634;

    /// <summary>DNG 1.7 <c>MakerNoteSafety</c> (0xC635), in the IFD0 or raw IFD.</summary>
    public const ushort MakerNoteSafety = 0xC635;

    /// <summary>DNG 1.7 <c>CalibrationIlluminant1</c> (0xC65A), in the IFD0 or raw IFD.</summary>
    public const ushort CalibrationIlluminant1 = 0xC65A;

    /// <summary>DNG 1.7 <c>CalibrationIlluminant2</c> (0xC65B), in the IFD0 or raw IFD.</summary>
    public const ushort CalibrationIlluminant2 = 0xC65B;

    /// <summary>DNG 1.7 <c>BestQualityScale</c> (0xC65C), in the IFD0 or raw IFD.</summary>
    public const ushort BestQualityScale = 0xC65C;

    /// <summary>DNG 1.7 <c>RawDataUniqueID</c> (0xC65D), in the IFD0 or raw IFD.</summary>
    public const ushort RawDataUniqueId = 0xC65D;

    /// <summary>DNG 1.7 <c>OriginalRawFileName</c> (0xC68B), in the IFD0 or raw IFD.</summary>
    public const ushort OriginalRawFileName = 0xC68B;

    /// <summary>DNG 1.7 <c>OriginalRawFileData</c> (0xC68C), in the IFD0 or raw IFD.</summary>
    public const ushort OriginalRawFileData = 0xC68C;

    /// <summary>DNG 1.7 <c>ActiveArea</c> (0xC68D), in the IFD0 or raw IFD.</summary>
    public const ushort ActiveArea = 0xC68D;

    /// <summary>DNG 1.7 <c>MaskedAreas</c> (0xC68E), in the IFD0 or raw IFD.</summary>
    public const ushort MaskedAreas = 0xC68E;

    /// <summary>DNG 1.7 <c>AsShotICCProfile</c> (0xC68F), in the IFD0 or raw IFD.</summary>
    public const ushort AsShotIccProfile = 0xC68F;

    /// <summary>DNG 1.7 <c>AsShotPreProfileMatrix</c> (0xC690), in the IFD0 or raw IFD.</summary>
    public const ushort AsShotPreProfileMatrix = 0xC690;

    /// <summary>DNG 1.7 <c>CurrentICCProfile</c> (0xC691), in the IFD0 or raw IFD.</summary>
    public const ushort CurrentIccProfile = 0xC691;

    /// <summary>DNG 1.7 <c>CurrentPreProfileMatrix</c> (0xC692), in the IFD0 or raw IFD.</summary>
    public const ushort CurrentPreProfileMatrix = 0xC692;

    /// <summary>DNG 1.7 <c>ColorimetricReference</c> (0xC6BF), in the IFD0 or raw IFD.</summary>
    public const ushort ColorimetricReference = 0xC6BF;

    /// <summary>DNG 1.7 <c>CameraCalibrationSig</c> (0xC6F3), in the IFD0 or raw IFD.</summary>
    public const ushort CameraCalibrationSignature = 0xC6F3;

    /// <summary>DNG 1.7 <c>ProfileCalibrationSig</c> (0xC6F4), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileCalibrationSignature = 0xC6F4;

    /// <summary>DNG 1.7 <c>ProfileIFD</c> (0xC6F5), in the IFD0 or raw IFD.</summary>
    public const ushort ExtraCameraProfiles = 0xC6F5;

    /// <summary>DNG 1.7 <c>AsShotProfileName</c> (0xC6F6), in the IFD0 or raw IFD.</summary>
    public const ushort AsShotProfileName = 0xC6F6;

    /// <summary>DNG 1.7 <c>NoiseReductionApplied</c> (0xC6F7), in the IFD0 or raw IFD.</summary>
    public const ushort NoiseReductionApplied = 0xC6F7;

    /// <summary>DNG 1.7 <c>ProfileName</c> (0xC6F8), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileName = 0xC6F8;

    /// <summary>DNG 1.7 <c>ProfileHueSatMapDims</c> (0xC6F9), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileHueSatMapDims = 0xC6F9;

    /// <summary>DNG 1.7 <c>ProfileHueSatMapData1</c> (0xC6FA), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileHueSatMapData1 = 0xC6FA;

    /// <summary>DNG 1.7 <c>ProfileHueSatMapData2</c> (0xC6FB), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileHueSatMapData2 = 0xC6FB;

    /// <summary>DNG 1.7 <c>ProfileToneCurve</c> (0xC6FC), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileToneCurve = 0xC6FC;

    /// <summary>DNG 1.7 <c>ProfileEmbedPolicy</c> (0xC6FD), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileEmbedPolicy = 0xC6FD;

    /// <summary>DNG 1.7 <c>ProfileCopyright</c> (0xC6FE), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileCopyright = 0xC6FE;

    /// <summary>DNG 1.7 <c>ForwardMatrix1</c> (0xC714), in the IFD0 or raw IFD.</summary>
    public const ushort ForwardMatrix1 = 0xC714;

    /// <summary>DNG 1.7 <c>ForwardMatrix2</c> (0xC715), in the IFD0 or raw IFD.</summary>
    public const ushort ForwardMatrix2 = 0xC715;

    /// <summary>DNG 1.7 <c>PreviewApplicationName</c> (0xC716), in the IFD0 or raw IFD.</summary>
    public const ushort PreviewApplicationName = 0xC716;

    /// <summary>DNG 1.7 <c>PreviewApplicationVersion</c> (0xC717), in the IFD0 or raw IFD.</summary>
    public const ushort PreviewApplicationVersion = 0xC717;

    /// <summary>DNG 1.7 <c>PreviewSettingsName</c> (0xC718), in the IFD0 or raw IFD.</summary>
    public const ushort PreviewSettingsName = 0xC718;

    /// <summary>DNG 1.7 <c>PreviewSettingsDigest</c> (0xC719), in the IFD0 or raw IFD.</summary>
    public const ushort PreviewSettingsDigest = 0xC719;

    /// <summary>DNG 1.7 <c>PreviewColorSpace</c> (0xC71A), in the IFD0 or raw IFD.</summary>
    public const ushort PreviewColorSpace = 0xC71A;

    /// <summary>DNG 1.7 <c>PreviewDateTime</c> (0xC71B), in the IFD0 or raw IFD.</summary>
    public const ushort PreviewDateTime = 0xC71B;

    /// <summary>DNG 1.7 <c>RawImageDigest</c> (0xC71C), in the IFD0 or raw IFD.</summary>
    public const ushort RawImageDigest = 0xC71C;

    /// <summary>DNG 1.7 <c>OriginalRawFileDigest</c> (0xC71D), in the IFD0 or raw IFD.</summary>
    public const ushort OriginalRawFileDigest = 0xC71D;

    /// <summary>DNG 1.7 <c>SubTileBlockSize</c> (0xC71E), in the IFD0 or raw IFD.</summary>
    public const ushort SubTileBlockSize = 0xC71E;

    /// <summary>DNG 1.7 <c>RowInterleaveFactor</c> (0xC71F), in the IFD0 or raw IFD.</summary>
    public const ushort RowInterleaveFactor = 0xC71F;

    /// <summary>DNG 1.7 <c>ProfileLookTableDims</c> (0xC725), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileLookTableDims = 0xC725;

    /// <summary>DNG 1.7 <c>ProfileLookTableData</c> (0xC726), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileLookTableData = 0xC726;

    /// <summary>DNG 1.7 <c>OpcodeList1</c> (0xC740), in the IFD0 or raw IFD.</summary>
    public const ushort OpcodeList1 = 0xC740;

    /// <summary>DNG 1.7 <c>OpcodeList2</c> (0xC741), in the IFD0 or raw IFD.</summary>
    public const ushort OpcodeList2 = 0xC741;

    /// <summary>DNG 1.7 <c>OpcodeList3</c> (0xC74E), in the IFD0 or raw IFD.</summary>
    public const ushort OpcodeList3 = 0xC74E;

    /// <summary>DNG 1.7 <c>NoiseProfile</c> (0xC761), in the IFD0 or raw IFD.</summary>
    public const ushort NoiseProfile = 0xC761;

    /// <summary>DNG 1.7 <c>OriginalDefaultFinalSize</c> (0xC791), in the IFD0 or raw IFD.</summary>
    public const ushort OriginalDefaultFinalSize = 0xC791;

    /// <summary>DNG 1.7 <c>OriginalBestQualitySize</c> (0xC792), in the IFD0 or raw IFD.</summary>
    public const ushort OriginalBestQualityFinalSize = 0xC792;

    /// <summary>DNG 1.7 <c>OriginalDefaultCropSize</c> (0xC793), in the IFD0 or raw IFD.</summary>
    public const ushort OriginalDefaultCropSize = 0xC793;

    /// <summary>DNG 1.7 <c>ProfileHueSatMapEncoding</c> (0xC7A3), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileHueSatMapEncoding = 0xC7A3;

    /// <summary>DNG 1.7 <c>ProfileLookTableEncoding</c> (0xC7A4), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileLookTableEncoding = 0xC7A4;

    /// <summary>DNG 1.7 <c>BaselineExposureOffset</c> (0xC7A5), in the IFD0 or raw IFD.</summary>
    public const ushort BaselineExposureOffset = 0xC7A5;

    /// <summary>DNG 1.7 <c>DefaultBlackRender</c> (0xC7A6), in the IFD0 or raw IFD.</summary>
    public const ushort DefaultBlackRender = 0xC7A6;

    /// <summary>DNG 1.7 <c>NewRawImageDigest</c> (0xC7A7), in the IFD0 or raw IFD.</summary>
    public const ushort NewRawImageDigest = 0xC7A7;

    /// <summary>DNG 1.7 <c>RawToPreviewGain</c> (0xC7A8), in the IFD0 or raw IFD.</summary>
    public const ushort RawToPreviewGain = 0xC7A8;

    /// <summary>DNG 1.7 <c>DefaultUserCrop</c> (0xC7B5), in the IFD0 or raw IFD.</summary>
    public const ushort DefaultUserCrop = 0xC7B5;

    /// <summary>DNG 1.7 <c>DepthFormat</c> (0xC7E9), in the IFD0 or raw IFD.</summary>
    public const ushort DepthFormat = 0xC7E9;

    /// <summary>DNG 1.7 <c>DepthNear</c> (0xC7EA), in the IFD0 or raw IFD.</summary>
    public const ushort DepthNear = 0xC7EA;

    /// <summary>DNG 1.7 <c>DepthFar</c> (0xC7EB), in the IFD0 or raw IFD.</summary>
    public const ushort DepthFar = 0xC7EB;

    /// <summary>DNG 1.7 <c>DepthUnits</c> (0xC7EC), in the IFD0 or raw IFD.</summary>
    public const ushort DepthUnits = 0xC7EC;

    /// <summary>DNG 1.7 <c>DepthMeasureType</c> (0xC7ED), in the IFD0 or raw IFD.</summary>
    public const ushort DepthMeasureType = 0xC7ED;

    /// <summary>DNG 1.7 <c>EnhanceParams</c> (0xC7EE), in the IFD0 or raw IFD.</summary>
    public const ushort EnhanceParams = 0xC7EE;

    /// <summary>DNG 1.7 <c>ProfileGainTableMap</c> (0xCD2D), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileGainTableMap = 0xCD2D;

    /// <summary>DNG 1.7 <c>SemanticName</c> (0xCD2E), in the IFD0 or raw IFD.</summary>
    public const ushort SemanticName = 0xCD2E;

    /// <summary>DNG 1.7 <c>SemanticInstanceID</c> (0xCD30), in the IFD0 or raw IFD.</summary>
    public const ushort SemanticInstanceId = 0xCD30;

    /// <summary>DNG 1.7 <c>CalibrationIlluminant3</c> (0xCD31), in the IFD0 or raw IFD.</summary>
    public const ushort CalibrationIlluminant3 = 0xCD31;

    /// <summary>DNG 1.7 <c>CameraCalibration3</c> (0xCD32), in the IFD0 or raw IFD.</summary>
    public const ushort CameraCalibration3 = 0xCD32;

    /// <summary>DNG 1.7 <c>ColorMatrix3</c> (0xCD33), in the IFD0 or raw IFD.</summary>
    public const ushort ColorMatrix3 = 0xCD33;

    /// <summary>DNG 1.7 <c>ForwardMatrix3</c> (0xCD34), in the IFD0 or raw IFD.</summary>
    public const ushort ForwardMatrix3 = 0xCD34;

    /// <summary>DNG 1.7 <c>IlluminantData1</c> (0xCD35), in the IFD0 or raw IFD.</summary>
    public const ushort IlluminantData1 = 0xCD35;

    /// <summary>DNG 1.7 <c>IlluminantData2</c> (0xCD36), in the IFD0 or raw IFD.</summary>
    public const ushort IlluminantData2 = 0xCD36;

    /// <summary>DNG 1.7 <c>IlluminantData3</c> (0xCD37), in the IFD0 or raw IFD.</summary>
    public const ushort IlluminantData3 = 0xCD37;

    /// <summary>DNG 1.7 <c>MaskSubArea</c> (0xCD38), in the IFD0 or raw IFD.</summary>
    public const ushort MaskSubArea = 0xCD38;

    /// <summary>DNG 1.7 <c>ProfileHueSatMapData3</c> (0xCD39), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileHueSatMapData3 = 0xCD39;

    /// <summary>DNG 1.7 <c>ReductionMatrix3</c> (0xCD3A), in the IFD0 or raw IFD.</summary>
    public const ushort ReductionMatrix3 = 0xCD3A;

    /// <summary>DNG 1.7 <c>RGBTables</c> (0xCD3F), in the IFD0 or raw IFD.</summary>
    public const ushort RgbTables = 0xCD3F;

    /// <summary>DNG 1.7 <c>ProfileGainTableMap2</c> (0xCD40), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileGainTableMap2 = 0xCD40;

    /// <summary>DNG 1.7 <c>ColumnInterleaveFactor</c> (0xCD43), in the IFD0 or raw IFD.</summary>
    public const ushort ColumnInterleaveFactor = 0xCD43;

    /// <summary>DNG 1.7 <c>ImageSequenceInfo</c> (0xCD44), in the IFD0 or raw IFD.</summary>
    public const ushort ImageSequenceInfo = 0xCD44;

    /// <summary>DNG 1.7 <c>ImageStats</c> (0xCD46), in the IFD0 or raw IFD.</summary>
    public const ushort ImageStats = 0xCD46;

    /// <summary>DNG 1.7 <c>ProfileDynamicRange</c> (0xCD47), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileDynamicRange = 0xCD47;

    /// <summary>DNG 1.7 <c>ProfileGroupName</c> (0xCD48), in the IFD0 or raw IFD.</summary>
    public const ushort ProfileGroupName = 0xCD48;

    /// <summary>DNG 1.7 <c>JXLDistance</c> (0xCD49), in the IFD0 or raw IFD.</summary>
    public const ushort JxlDistance = 0xCD49;

    /// <summary>DNG 1.7 <c>JXLEffort</c> (0xCD4A), in the IFD0 or raw IFD.</summary>
    public const ushort JxlEffort = 0xCD4A;

    /// <summary>DNG 1.7 <c>JXLDecodeSpeed</c> (0xCD4B), in the IFD0 or raw IFD.</summary>
    public const ushort JxlDecodeSpeed = 0xCD4B;
}
