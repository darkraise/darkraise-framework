using System;
using System.Collections.Generic;
using System.Text;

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
/// modelling structures no caller edits. <see cref="ScrTailScanner"/> locates the editable code
/// strings inside that tail without modelling anything else in it.
/// </summary>
public sealed class ScrScript
{
    public const uint MinVersion = 6;
    public const uint MaxVersion = 8;

    /// <summary>Keyed by span Start, which uniquely identifies a code block within a given Tail.
    /// <see cref="ScrWriter.Write"/> commits these into Tail and clears this map.</summary>
    private readonly Dictionary<int, (int Length, string Code)> _pendingCode = [];

    public required uint Version { get; init; }
    public required List<ScrVar> GlobalVars { get; init; }
    public required string GlobalCode { get; set; }
    public required byte[] Tail { get; set; }

    /// <summary>Scanned fresh from <see cref="Tail"/> on every access, so it is always valid against
    /// whatever bytes Tail currently holds — including right after <see cref="ScrWriter.Write"/>
    /// splices pending code into it.</summary>
    public IReadOnlyList<ScrCodeSpan> CodeSpans => ScrTailScanner.Scan(Tail, Version);

    /// <summary>Returns the pending replacement for <paramref name="span"/> if <see cref="SetCode"/>
    /// was called for it since the last <see cref="ScrWriter.Write"/>, otherwise decodes it straight
    /// from Tail.</summary>
    public string GetCode(ScrCodeSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        return _pendingCode.TryGetValue(span.Start, out var pending)
            ? pending.Code
            : Encoding.Unicode.GetString(Tail, span.Start, span.Length - 2);
    }

    /// <summary>Records a pending replacement; Tail is not touched until <see cref="ScrWriter.Write"/>
    /// splices every pending block into it in one pass.</summary>
    public void SetCode(ScrCodeSpan span, string code)
    {
        ArgumentNullException.ThrowIfNull(span);
        ArgumentNullException.ThrowIfNull(code);
        _pendingCode[span.Start] = (span.Length, code);
    }

    internal IReadOnlyDictionary<int, (int Length, string Code)> PendingCode => _pendingCode;

    internal void ClearPendingCode() => _pendingCode.Clear();
}
