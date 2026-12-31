using System.Collections.Generic;
using System.Linq;

namespace Darkraise.Documents.Epub.Format;

public enum EpubContentType
{
    Xhtml11 = 1,
    Dtbook,
    DtbookNcx,
    Oeb1Document,
    Xml,
    Css,
    Oeb1Css,
    ImageGif,
    ImageJpeg,
    ImagePng,
    ImageSvg,
    FontTruetype,
    FontOpentype,
    Other,
    FontWoff,
    FontWoff2,
    ImageWebp,
    AudioMpeg,
    AudioMp4,
    AudioOpus,
    Smil,
    Script,
}

internal class ContentType
{
    public static readonly IReadOnlyDictionary<string, EpubContentType> MimeTypeToContentType = new Dictionary<
        string,
        EpubContentType
    >
    {
        { "application/xhtml+xml", EpubContentType.Xhtml11 },
        { "application/x-dtbook+xml", EpubContentType.Dtbook },
        { "application/x-dtbncx+xml", EpubContentType.DtbookNcx },
        { "text/x-oeb1-document", EpubContentType.Oeb1Document },
        { "application/xml", EpubContentType.Xml },
        { "text/css", EpubContentType.Css },
        { "text/x-oeb1-css", EpubContentType.Oeb1Css },
        { "image/gif", EpubContentType.ImageGif },
        { "image/jpeg", EpubContentType.ImageJpeg },
        { "image/png", EpubContentType.ImagePng },
        { "image/svg+xml", EpubContentType.ImageSvg },
        { "font/truetype", EpubContentType.FontTruetype },
        { "font/opentype", EpubContentType.FontOpentype },
        { "application/vnd.ms-opentype", EpubContentType.FontOpentype },
        { "font/ttf", EpubContentType.FontTruetype },
        { "font/otf", EpubContentType.FontOpentype },
        { "application/font-sfnt", EpubContentType.FontTruetype },
        { "application/x-font-ttf", EpubContentType.FontTruetype },
        { "application/x-font-truetype", EpubContentType.FontTruetype },
        { "application/x-font-opentype", EpubContentType.FontOpentype },
        { "font/woff", EpubContentType.FontWoff },
        { "application/font-woff", EpubContentType.FontWoff },
        { "font/woff2", EpubContentType.FontWoff2 },
        { "image/webp", EpubContentType.ImageWebp },
        { "audio/mpeg", EpubContentType.AudioMpeg },
        { "audio/mp4", EpubContentType.AudioMp4 },
        { "audio/ogg", EpubContentType.AudioOpus },
        { "application/smil+xml", EpubContentType.Smil },
        { "text/javascript", EpubContentType.Script },
        { "application/javascript", EpubContentType.Script },
        { "application/ecmascript", EpubContentType.Script },
    };

    /// <summary>The media type each is written with: the one that EPUB 3 names first.</summary>
    public static readonly IReadOnlyDictionary<EpubContentType, string> ContentTypeToMimeType = MimeTypeToContentType
        .Where(pair => pair.Key is not ("font/truetype" or "font/opentype"))
        .GroupBy(pair => pair.Value)
        .ToDictionary(
            group => group.Key,
            group =>
                group.Key switch
                {
                    EpubContentType.FontTruetype => "font/ttf",
                    EpubContentType.FontOpentype => "font/otf",
                    _ => group.First().Key,
                }
        );
}
