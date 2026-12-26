// Origin: https://www.libraw.org LibRaw/src/decoders/decoders_libraw.cpp (nikon_load_sraw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class LaterDecoders
{
    static partial void NikonSmallCore(
        IByteSource source,
        RawStream stream,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    )
    {
        LibRaw.NikonSmall.Decode(source, stream, frame, context);
        done = true;
    }
}
