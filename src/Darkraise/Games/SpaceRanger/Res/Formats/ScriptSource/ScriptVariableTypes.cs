namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>
/// The variable-type maps for the two binary formats. They are NOT the same enum: <c>.scr</c>
/// stores <see cref="ScrVarType"/> (Float=3, Str=4, Array=9), while <c>.svr</c> stores the
/// editor's own codes (Str=3, Float=4, Array=5) — verified against the original editor source
/// and by name-matching variables across paired .svr/.rson corpus files.
/// </summary>
public static class ScriptVariableTypes
{
    public static string NameOfScr(int code) =>
        (ScrVarType)code switch
        {
            ScrVarType.Integer => "Int",
            ScrVarType.Dword => "Dword",
            ScrVarType.Float => "Float",
            ScrVarType.String => "Str",
            ScrVarType.Array => "Array",
            _ => "Unknown",
        };

    /// <summary>The .scr code for a name; a number is accepted as is for payloads written
    /// before the reader named the type.</summary>
    public static int ScrCodeOf(string value)
    {
        if (int.TryParse(value, out int code))
            return code;
        return value switch
        {
            "Int" => (int)ScrVarType.Integer,
            "Dword" => (int)ScrVarType.Dword,
            "Float" => (int)ScrVarType.Float,
            "Str" => (int)ScrVarType.String,
            "Array" => (int)ScrVarType.Array,
            _ => (int)ScrVarType.Unknown,
        };
    }

    public static string NameOfSvr(int code) =>
        code switch
        {
            1 => "Int",
            2 => "Dword",
            3 => "Str",
            4 => "Float",
            5 => "Array",
            _ => "Unknown",
        };

    /// <summary>The .svr code for a name; a number is accepted as is.</summary>
    public static int SvrCodeOf(string value)
    {
        if (int.TryParse(value, out int code))
            return code;
        return value switch
        {
            "Int" => 1,
            "Dword" => 2,
            "Str" => 3,
            "Float" => 4,
            "Array" => 5,
            _ => 0,
        };
    }
}
