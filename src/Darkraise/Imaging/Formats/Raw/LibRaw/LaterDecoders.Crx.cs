// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxLoadRaw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.LibRaw;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class LaterDecoders
{
    static partial void CheckCrxCore(
        IByteSource source,
        RawStream stream,
        ReadOnlySpan<byte> header,
        RawDecodeContext context,
        ref bool done
    )
    {
        CrxDecoder.Check(source, stream, header, context);
        done = true;
    }

    static partial void CrxCore(
        IByteSource source,
        RawStream stream,
        ReadOnlySpan<byte> header,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    )
    {
        CrxDecoder.Decode(source, stream, header, frame, context);
        done = true;
    }
}
