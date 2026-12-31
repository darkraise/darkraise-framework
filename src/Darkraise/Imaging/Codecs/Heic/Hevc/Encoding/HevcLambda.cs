// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/rate_control.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The Lagrange multiplier of a QP, 0.57 * 2^((QP - 12) / 3), as the bits of the double the reference computes: a power
// function may round otherwise on another system, and one bit can turn a decision.
internal static class HevcLambda
{
    private static ReadOnlySpan<ulong> Bits =>
        [
            0x3FA23D70A3D70A3D,
            0x3FA6FB2030F84A42,
            0x3FACF44622C607E8,
            0x3FB23D70A3D70A3D,
            0x3FB6FB2030F84A42,
            0x3FBCF44622C607E8,
            0x3FC23D70A3D70A3D,
            0x3FC6FB2030F84A42,
            0x3FCCF44622C607E9,
            0x3FD23D70A3D70A3D,
            0x3FD6FB2030F84A42,
            0x3FDCF44622C607E9,
            0x3FE23D70A3D70A3D,
            0x3FE6FB2030F84A42,
            0x3FECF44622C607E8,
            0x3FF23D70A3D70A3D,
            0x3FF6FB2030F84A42,
            0x3FFCF44622C607E9,
            0x40023D70A3D70A3D,
            0x4006FB2030F84A42,
            0x400CF44622C607E8,
            0x40123D70A3D70A3D,
            0x4016FB2030F84A42,
            0x401CF44622C607E8,
            0x40223D70A3D70A3D,
            0x4026FB2030F84A41,
            0x402CF44622C607EA,
            0x40323D70A3D70A3D,
            0x4036FB2030F84A41,
            0x403CF44622C607EA,
            0x40423D70A3D70A3D,
            0x4046FB2030F84A41,
            0x404CF44622C607EA,
            0x40523D70A3D70A3D,
            0x4056FB2030F84A41,
            0x405CF44622C607EA,
            0x40623D70A3D70A3D,
            0x4066FB2030F84A44,
            0x406CF44622C607E5,
            0x40723D70A3D70A3D,
            0x4076FB2030F84A44,
            0x407CF44622C607E5,
            0x40823D70A3D70A3D,
            0x4086FB2030F84A44,
            0x408CF44622C607E5,
            0x40923D70A3D70A3D,
            0x4096FB2030F84A44,
            0x409CF44622C607E5,
            0x40A23D70A3D70A3D,
            0x40A6FB2030F84A44,
            0x40ACF44622C607E5,
            0x40B23D70A3D70A3D,
        ];

    // qp is 0 to 51.
    internal static double For(int qp) => BitConverter.UInt64BitsToDouble(Bits[qp]);
}
