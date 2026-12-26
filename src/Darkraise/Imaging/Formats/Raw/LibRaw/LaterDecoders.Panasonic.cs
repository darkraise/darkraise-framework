// Origin: https://www.libraw.org LibRaw/src/decoders/decoders_libraw.cpp (panasonicC6_load_raw, panasonicC7_load_raw, panasonicC8_load_raw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.LibRaw;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class LaterDecoders
{
    static partial void PanasonicCore(
        IByteSource source,
        RawStream stream,
        int format,
        TiffReader reader,
        TiffIfd directory,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    )
    {
        const int Strips = 8;
        if (format == Strips)
            PanasonicStrips.Decode(source, reader, directory, frame, context);
        else
            PanasonicBlocks.Decode(source, stream, format, frame, context);
        done = true;
    }
}
