namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>The one mapping between a variable's <c>.scr</c>/<c>.svr</c> type code and the name
/// the source formats carry in <c>Var.Type</c>.</summary>
public static class ScriptVariableTypes
{
    public static string NameOf(int code) =>
        (ScrVarType)code switch
        {
            ScrVarType.Integer => "Int",
            ScrVarType.Dword => "Dword",
            ScrVarType.Float => "Float",
            ScrVarType.String => "Str",
            ScrVarType.Array => "Array",
            _ => "Unknown",
        };

    /// <summary>The code for a name; a number is accepted as is for payloads written before the
    /// reader named the type.</summary>
    public static int CodeOf(string value)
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
}
