namespace Darkraise.Win32UI.Controls;

public enum CursorType
{
    Arrow,
    Hand,
    IBeam,
    Cross,
    SizeWE,
    SizeNS,
    SizeAll,
    Wait,
    SizeNWSE, // FX-08
    SizeNESW,
    No,
    Help, // over an affordance that explains rather than acts — a form row's help glyph
    None, // suppress the system cursor (canvas paints its own outline)
}
