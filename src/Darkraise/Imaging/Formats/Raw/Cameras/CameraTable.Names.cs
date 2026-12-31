// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class CameraTable
{
    // Panasonic sells a camera under other names by country and by the kind of its socket, and Leica sells some as its own.
    // The table lists each under the first of these names.
    private static readonly string[][] s_sameCameras =
    [
        ["Panasonic DC-FZ80", "Panasonic DC-FZ81", "Panasonic DC-FZ82", "Panasonic DC-FZ83", "Panasonic DC-FZ85"],
        ["Panasonic DC-FZ1000M2", "Panasonic DC-FZ10002", "Leica V-Lux 5"],
        ["Panasonic DC-G99", "Panasonic DC-G90", "Panasonic DC-G91", "Panasonic DC-G95"],
        ["Panasonic DC-G100", "Panasonic DC-G110"],
        ["Panasonic DC-GF9", "Panasonic DC-GX800", "Panasonic DC-GX850"],
        ["Panasonic DC-GF10", "Panasonic DC-GF90", "Panasonic DC-GX880"],
        ["Panasonic DC-GX9", "Panasonic DC-GX7MK3"],
        ["Panasonic DC-LX100M2", "Leica D-Lux 7"],
        ["Panasonic DC-ZS70", "Panasonic DC-TZ90", "Panasonic DC-TZ91", "Panasonic DC-TZ92", "Panasonic DC-TZ93"],
        ["Panasonic DC-ZS80", "Panasonic DC-TZ95", "Panasonic DC-TZ96"],
        [
            "Panasonic DC-ZS200",
            "Panasonic DC-ZS220",
            "Panasonic DC-TX2",
            "Panasonic DC-TZ200",
            "Panasonic DC-TZ202",
            "Panasonic DC-TZ220",
            "Leica C-Lux",
        ],
        ["Panasonic DMC-FZ40", "Panasonic DMC-FZ45"],
        ["Panasonic DMC-FZ2500", "Panasonic DMC-FZ2000", "Panasonic DMC-FZH1"],
        ["Panasonic DMC-G8", "Panasonic DMC-G80", "Panasonic DMC-G81", "Panasonic DMC-G85"],
        ["Panasonic DMC-GX85", "Panasonic DMC-GX80", "Panasonic DMC-GX7MK2"],
        ["Panasonic DMC-LX9", "Panasonic DMC-LX10", "Panasonic DMC-LX15"],
        ["Panasonic DMC-ZS40", "Panasonic DMC-TZ60", "Panasonic DMC-TZ61"],
        ["Panasonic DMC-ZS50", "Panasonic DMC-TZ70", "Panasonic DMC-TZ71"],
        ["Panasonic DMC-ZS60", "Panasonic DMC-TZ80", "Panasonic DMC-TZ81", "Panasonic DMC-TZ85"],
        [
            "Panasonic DMC-ZS100",
            "Panasonic DMC-ZS110",
            "Panasonic DMC-TZ100",
            "Panasonic DMC-TZ101",
            "Panasonic DMC-TZ110",
            "Panasonic DMC-TX1",
        ],
    ];

    // The name under which the table lists a camera; a D at the end marks a later issue of the same one.
    private static string ListedName(string make, string model)
    {
        string name = $"{make} {model}";
        foreach (string[] names in s_sameCameras)
        {
            foreach (string other in names.AsSpan(1))
            {
                if (name.StartsWith(other, StringComparison.OrdinalIgnoreCase) && name.AsSpan(other.Length) is "" or "D" or "d")
                    return names[0];
            }
        }

        return name;
    }
}
