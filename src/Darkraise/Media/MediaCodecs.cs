namespace Darkraise.Media;

/// <summary>
/// The names of the codecs, with the form of <see cref="MediaTrack.CodecData"/> and <see cref="MediaPacket.Data"/>, which is the
/// same for every container.
/// </summary>
public static class MediaCodecs
{
    /// <summary>
    /// H.264. The data is an <c>AVCDecoderConfigurationRecord</c>; in a packet a length of the size it tells stands before each
    /// unit.
    /// </summary>
    public const string H264 = "h264";

    /// <summary>
    /// HEVC. The data is an <c>HEVCDecoderConfigurationRecord</c>; in a packet a length of the size it tells stands before each
    /// unit.
    /// </summary>
    public const string Hevc = "hevc";

    /// <summary>AV1. The data is an <c>AV1CodecConfigurationRecord</c>; a packet has no temporal delimiter.</summary>
    public const string Av1 = "av1";

    /// <summary>VP8, without data.</summary>
    public const string Vp8 = "vp8";

    /// <summary>VP9. The data is a <c>VPCodecConfigurationRecord</c>, or empty when the file has none.</summary>
    public const string Vp9 = "vp9";

    /// <summary>MPEG-4 Visual. The data is what stands before the first picture.</summary>
    public const string Mpeg4 = "mpeg4";

    /// <summary>MPEG-1 and MPEG-2 video, without data.</summary>
    public const string Mpeg2 = "mpeg2video";

    /// <summary>JPEG pictures, without data.</summary>
    public const string MotionJpeg = "mjpeg";

    /// <summary>AAC. The data is an <c>AudioSpecificConfig</c>; a packet has no ADTS header.</summary>
    public const string Aac = "aac";

    /// <summary>MP3, and MPEG audio of the layers I and II, without data.</summary>
    public const string Mp3 = "mp3";

    /// <summary>Opus. The data is an <c>OpusHead</c> as in an Ogg file.</summary>
    public const string Opus = "opus";

    /// <summary>
    /// Vorbis. The data is its three headers: the byte 2, the lengths of the first two in bytes of up to 255, and the headers.
    /// </summary>
    public const string Vorbis = "vorbis";

    /// <summary>FLAC. The data is <c>fLaC</c> and the metadata blocks, of which the first is the <c>STREAMINFO</c>.</summary>
    public const string Flac = "flac";

    /// <summary>Apple Lossless. The data is its <c>ALACSpecificConfig</c>.</summary>
    public const string Alac = "alac";

    /// <summary>Dolby Digital, without data.</summary>
    public const string Ac3 = "ac3";

    /// <summary>Dolby Digital Plus, without data.</summary>
    public const string Eac3 = "eac3";

    /// <summary>Uncompressed whole numbers, the least byte first; of 8 bits, they begin at 0, else they have signs.</summary>
    public const string PcmLittleEndian = "pcm_le";

    /// <summary>Uncompressed whole numbers with signs, the greatest byte first.</summary>
    public const string PcmBigEndian = "pcm_be";

    /// <summary>Uncompressed floating-point numbers, the least byte first.</summary>
    public const string PcmFloat = "pcm_float";

    /// <summary>Subtitles in plain text with a few tags, as in SubRip files.</summary>
    public const string SubRip = "subrip";

    /// <summary>Subtitles of WebVTT: the text of a cue. The data is what stands before the first cue.</summary>
    public const string WebVtt = "webvtt";

    /// <summary>Subtitles of Sub Station Alpha. The data is the file up to the first event.</summary>
    public const string Ass = "ass";

    /// <summary>3GPP timed text, as in MP4 files: two bytes of length, the text, and boxes with its look.</summary>
    public const string TimedText = "mov_text";
}
