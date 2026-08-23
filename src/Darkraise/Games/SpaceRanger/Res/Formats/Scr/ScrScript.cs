using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public sealed class ScrVar
{
    public required string Name { get; init; }
    public required ScrVarType Type { get; init; }
    public object? Value { get; init; }

    /// <summary>Array variables carry count placeholder pairs the writer must reproduce exactly.</summary>
    public int ArrayCount { get; init; }

    /// <summary>An array's stored elements, when they carry anything. Empty means every element is the
    /// trivial (empty widestring, Unknown) placeholder, which is what most of the corpus writes.</summary>
    public IReadOnlyList<ScrArrayElement> ArrayElements { get; init; } = [];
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
    /// <see cref="ScrWriter.Write"/> commits these into Tail; assigning <see cref="Tail"/> directly
    /// also clears this, so a pending edit can never splice into bytes it was never recorded
    /// against.</summary>
    private readonly Dictionary<int, (int Length, string Code)> _pendingCode = [];

    private byte[] _tail = null!;

    public required uint Version { get; init; }
    public required List<ScrVar> GlobalVars { get; init; }
    public required string GlobalCode { get; set; }

    public required byte[] Tail
    {
        get => _tail;
        set
        {
            _tail = value;
            _pendingCode.Clear();
        }
    }

    /// <summary>Scanned fresh from <see cref="Tail"/> on every access, so it is always valid against
    /// whatever bytes Tail currently holds — including right after <see cref="ScrWriter.Write"/>
    /// splices pending code into it.</summary>
    public IReadOnlyList<ScrCodeSpan> CodeSpans => ScrTailScanner.Scan(Tail, Version);

    /// <summary>Returns the pending replacement for <paramref name="span"/> if <see cref="SetCode"/>
    /// was called for it since the last <see cref="ScrWriter.Write"/> or <see cref="Tail"/> assignment,
    /// otherwise decodes it straight from Tail.</summary>
    /// <exception cref="ArgumentException"><paramref name="span"/> does not match a span in the
    /// current <see cref="CodeSpans"/> — most likely fetched before a prior <see cref="ScrWriter.Write"/>
    /// changed Tail's layout, so its Start/Length no longer point at the block it once did.</exception>
    public string GetCode(ScrCodeSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        if (!CodeSpans.Contains(span))
        {
            throw new ArgumentException(
                "Span does not match the current tail; it is stale, most likely fetched before an "
                    + "earlier ScrWriter.Write shifted the tail's layout. Fetch a fresh span from CodeSpans.",
                nameof(span)
            );
        }

        return _pendingCode.TryGetValue(span.Start, out var pending)
            ? pending.Code
            : Encoding.Unicode.GetString(Tail, span.Start, span.Length - 2);
    }

    /// <summary>Records a pending replacement; Tail is not touched until <see cref="ScrWriter.Write"/>
    /// splices every pending block into it in one pass.</summary>
    /// <exception cref="ArgumentException"><paramref name="span"/> is stale (see <see cref="GetCode"/>),
    /// or <paramref name="code"/> contains a NUL character — embedded as 0x0000 in UTF-16LE, it would
    /// terminate the spliced widestr early and desynchronise every field the tail scanner reads after
    /// it, in both this walk and the game's own reader.</exception>
    public void SetCode(ScrCodeSpan span, string code)
    {
        ArgumentNullException.ThrowIfNull(span);
        ArgumentNullException.ThrowIfNull(code);
        if (code.Contains('\0'))
        {
            throw new ArgumentException(
                "Code must not contain a NUL character; it would terminate the widestr early and "
                    + "desynchronise every field read after it.",
                nameof(code)
            );
        }
        if (!CodeSpans.Contains(span))
        {
            throw new ArgumentException(
                "Span does not match the current tail; it is stale, most likely fetched before an "
                    + "earlier ScrWriter.Write shifted the tail's layout. Fetch a fresh span from CodeSpans.",
                nameof(span)
            );
        }

        _pendingCode[span.Start] = (span.Length, code);
    }

    internal IReadOnlyDictionary<int, (int Length, string Code)> PendingCode => _pendingCode;
}
