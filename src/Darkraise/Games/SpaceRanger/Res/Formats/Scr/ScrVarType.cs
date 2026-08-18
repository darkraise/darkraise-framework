namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>Type tag preceding a script variable's payload. Array is 9, not 5 — a reader that
/// assumes otherwise desynchronises on the first array variable it meets.</summary>
public enum ScrVarType : byte
{
    Unknown = 0,
    Integer = 1,
    Dword = 2,
    Float = 3,
    String = 4,
    Array = 9,
}
