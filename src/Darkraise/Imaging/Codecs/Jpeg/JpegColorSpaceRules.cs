// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdapimin.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>The colour space a JPEG's components are stored in.</summary>
internal enum JpegColorSpace
{
    Gray,
    YCbCr,
    Rgb,
    Cmyk,
    Ycck,
}

/// <summary>libjpeg's guess of the stored colour space (<c>default_decompress_parms</c>).</summary>
internal static class JpegColorSpaceRules
{
    /// <summary>
    /// One component is gray. Three are YCbCr under JFIF, else as an Adobe transform says (0 RGB, anything else YCbCr),
    /// else RGB for ids <c>R</c>, <c>G</c>, <c>B</c> or for a lossless frame whose ids are not those, else YCbCr. Four
    /// are CMYK without Adobe or with transform 0, else YCCK.
    /// </summary>
    public static JpegColorSpace Resolve(JpegHeaders headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        JpegFrame frame = headers.Frame;
        switch (frame.Components.Length)
        {
            case 1:
                return JpegColorSpace.Gray;
            case 3:
                if (headers.Jfif is not null)
                    return JpegColorSpace.YCbCr;
                if (headers.Adobe is { } adobe)
                    return adobe.Transform == 0 ? JpegColorSpace.Rgb : JpegColorSpace.YCbCr;
                var (id0, id1, id2) = (frame.Components[0].Id, frame.Components[1].Id, frame.Components[2].Id);
                if (id0 == 1 && id1 == 2 && id2 == 3)
                    return frame.Lossless ? JpegColorSpace.Rgb : JpegColorSpace.YCbCr;
                if (id0 == 'R' && id1 == 'G' && id2 == 'B')
                    return JpegColorSpace.Rgb;
                return frame.Lossless ? JpegColorSpace.Rgb : JpegColorSpace.YCbCr;
            case 4:
                return headers.Adobe is null || headers.Adobe.Transform == 0 ? JpegColorSpace.Cmyk : JpegColorSpace.Ycck;
            default:
                // The marker reader refuses two and more than four components at the frame header.
                throw new UnreachableException($"{frame.Components.Length} components have no colour space.");
        }
    }
}
