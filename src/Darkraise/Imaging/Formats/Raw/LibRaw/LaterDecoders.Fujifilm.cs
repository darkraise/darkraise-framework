// Origin: https://www.libraw.org LibRaw/src/decoders/fuji_compressed.cpp (fuji_compressed_load_raw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2016-2019 Alexey Danilchenko and 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.LibRaw;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class LaterDecoders
{
    static partial void FujifilmCore(
        IByteSource source,
        RawStream stream,
        RawMosaic mosaic,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    )
    {
        FujifilmCompressed.Decode(source, stream, mosaic, frame, context);
        done = true;
    }
}
