using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public sealed class ScrVar
{
    public required string Name { get; init; }
    public required ScrVarType Type { get; init; }
    public object? Value { get; init; }

    /// <summary>Array variables carry count placeholder pairs the writer must reproduce exactly.</summary>
    public int ArrayCount { get; init; }
}

/// <summary>
/// A compiled Space Rangers HD script. Everything from the local-variable section onward is held as
/// an opaque <see cref="Tail"/>: the header is fully understood and verified by the offset pointer,
/// and preserving the remainder verbatim is what makes a byte-identical rewrite possible without
/// modelling structures no caller edits.
/// </summary>
public sealed class ScrScript
{
    public const uint MinVersion = 6;
    public const uint MaxVersion = 8;

    public required uint Version { get; init; }
    public required List<ScrVar> GlobalVars { get; init; }
    public required string GlobalCode { get; set; }
    public required byte[] Tail { get; init; }
}
