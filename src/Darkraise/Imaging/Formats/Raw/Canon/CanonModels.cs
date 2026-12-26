// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>What the number of a camera's model, which its maker note states, says of it.</summary>
internal static class CanonModels
{
    /// <summary>The number of the EOS 5D Mark II, whose firmware changed the colours of its small raws.</summary>
    public const uint Eos5DMarkII = Eos | 0x218;

    /// <summary>The number of the EOS 80D.</summary>
    public const uint Eos80D = Eos | 0x350;

    private const uint Eos = 0x8000_0000;

    // A camera has another name on each market, "EOS DIGITAL REBEL XTi" and "EOS Kiss Digital X" for the 400D, and the
    // camera table one row. dcraw has 0x422 and 0x432 the other way round.
    private static readonly Dictionary<uint, string> s_names = new()
    {
        [0x001] = "EOS-1D",
        [0x167] = "EOS-1DS",
        [0x168] = "EOS 10D",
        [0x169] = "EOS-1D Mark III",
        [0x170] = "EOS 300D",
        [0x174] = "EOS-1D Mark II",
        [0x175] = "EOS 20D",
        [0x176] = "EOS 450D",
        [0x188] = "EOS-1Ds Mark II",
        [0x189] = "EOS 350D",
        [0x190] = "EOS 40D",
        [0x213] = "EOS 5D",
        [0x215] = "EOS-1Ds Mark III",
        [0x218] = "EOS 5D Mark II",
        [0x232] = "EOS-1D Mark II N",
        [0x234] = "EOS 30D",
        [0x236] = "EOS 400D",
        [0x250] = "EOS 7D",
        [0x252] = "EOS 500D",
        [0x254] = "EOS 1000D",
        [0x261] = "EOS 50D",
        [0x269] = "EOS-1D X",
        [0x270] = "EOS 550D",
        [0x281] = "EOS-1D Mark IV",
        [0x285] = "EOS 5D Mark III",
        [0x286] = "EOS 600D",
        [0x287] = "EOS 60D",
        [0x288] = "EOS 1100D",
        [0x289] = "EOS 7D Mark II",
        [0x301] = "EOS 650D",
        [0x302] = "EOS 6D",
        [0x324] = "EOS-1D C",
        [0x325] = "EOS 70D",
        [0x326] = "EOS 700D",
        [0x327] = "EOS 1200D",
        [0x328] = "EOS-1D X Mark II",
        [0x331] = "EOS M",
        [0x346] = "EOS 100D",
        [0x347] = "EOS 760D",
        [0x349] = "EOS 5D Mark IV",
        [0x350] = "EOS 80D",
        [0x382] = "EOS 5DS",
        [0x393] = "EOS 750D",
        [0x401] = "EOS 5DS R",
        [0x404] = "EOS 1300D",
        [0x405] = "EOS 800D",
        [0x406] = "EOS 6D Mark II",
        [0x408] = "EOS 77D",
        [0x412] = "EOS M50",
        [0x417] = "EOS 200D",
        [0x422] = "EOS 3000D",
        [0x432] = "EOS 1500D",
        [0x435] = "EOS 850D",
        [0x436] = "EOS 250D",
        [0x468] = "EOS M50 Mark II",
    };

    /// <summary>The name <see cref="Cameras.CameraTable"/> lists a model under, or <paramref name="stated"/>.</summary>
    /// <param name="id">The number of the model, or 0.</param>
    /// <param name="stated">The name the file states, without the maker's.</param>
    /// <remarks>The cameras of 2022 and later write "EOS R5m2" for the EOS R5 Mark II.</remarks>
    public static string Name(uint id, string stated)
    {
        if (s_names.TryGetValue(id & ~Eos, out string? name))
            return name;

        return stated.EndsWith("m2", StringComparison.Ordinal) ? stated[..^2] + " Mark II"
            : stated.EndsWith("m3", StringComparison.Ordinal) ? stated[..^2] + " Mark III"
            : stated;
    }

    /// <summary>Refuses the cameras whose sensors have cyan, magenta, yellow and green filters.</summary>
    /// <exception cref="UnsupportedFormatException">The model is one of them.</exception>
    public static void RequireThreeColors(string model)
    {
        if (
            model
            is "PowerShot 600"
                or "PowerShot A5"
                or "PowerShot A5 Zoom"
                or "PowerShot A50"
                or "PowerShot Pro70"
                or "PowerShot Pro90 IS"
                or "PowerShot G1"
        )
        {
            throw new UnsupportedFormatException(
                $"The Canon {model} has a sensor of four colours (cyan, magenta, yellow and green), which is not supported."
            );
        }
    }
}
