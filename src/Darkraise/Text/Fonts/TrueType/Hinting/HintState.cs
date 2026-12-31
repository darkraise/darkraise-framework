// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttobjs.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.TrueType.Hinting;

internal enum HintRounding
{
    HalfGrid,
    Grid,
    DoubleGrid,
    DownToGrid,
    UpToGrid,
    Off,
    Super,
    Super45,
}

// What a program sets besides the points. Distances have 6 fraction bits, unit vectors 14.
internal struct HintState
{
    public int Reference0;
    public int Reference1;
    public int Reference2;
    public int ProjectionX;
    public int ProjectionY;
    public int DualX;
    public int DualY;
    public int FreedomX;
    public int FreedomY;
    public int Loop;
    public int MinimumDistance;
    public int ControlValueCutIn;
    public int SingleWidthCutIn;
    public int SingleWidthValue;
    public int DeltaBase;
    public int DeltaShift;
    public bool AutoFlip;
    public int InstructControl;

    public static HintState Default =>
        new()
        {
            ProjectionX = 0x4000,
            DualX = 0x4000,
            FreedomX = 0x4000,
            Loop = 1,
            MinimumDistance = 64,
            ControlValueCutIn = 68,
            DeltaBase = 9,
            DeltaShift = 3,
            AutoFlip = true,
        };

    // What the program of the control values leaves to the glyphs; the rest starts anew in each run.
    public readonly HintState Kept =>
        Default with
        {
            MinimumDistance = MinimumDistance,
            ControlValueCutIn = ControlValueCutIn,
            SingleWidthCutIn = SingleWidthCutIn,
            SingleWidthValue = SingleWidthValue,
            DeltaBase = DeltaBase,
            DeltaShift = DeltaShift,
            AutoFlip = AutoFlip,
            InstructControl = InstructControl,
        };
}
