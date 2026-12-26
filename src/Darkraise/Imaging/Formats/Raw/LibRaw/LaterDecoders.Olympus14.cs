// Origin: https://www.libraw.org LibRaw/src/decoders/olympus14.cpp (olympus_load_raw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.LibRaw;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class LaterDecoders
{
    static partial void Olympus14Core(
        IByteSource source,
        RawStream stream,
        MakerNote imageProcessing,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    )
    {
        new Olympus14(imageProcessing).Decode(source, stream, frame, context);
        done = true;
    }
}
