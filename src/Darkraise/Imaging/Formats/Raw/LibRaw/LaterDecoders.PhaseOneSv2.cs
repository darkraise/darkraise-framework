// Origin: https://www.libraw.org LibRaw/src/decoders/decoders_libraw.cpp (phase_one_load_raw_s)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class LaterDecoders
{
    static partial void PhaseOneSv2Core(
        IByteSource source,
        RawStream stream,
        long rowOffsets,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    )
    {
        LibRaw.PhaseOneSv2.Decode(source, stream, rowOffsets, frame, context);
        done = true;
    }
}
