using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Text.Unicode.Data;

namespace Darkraise.Text.Unicode;

/// <summary>
/// Enumerates the script runs of a text (<see cref="ScriptRuns.Enumerate"/>) in one forward pass: the run's
/// candidate scripts are a set narrowed by each character's Script_Extensions, and the open brackets wait on a stack
/// of 63 entries for the closing brackets that take their scripts.
/// </summary>
public ref struct ScriptRunEnumerator
{
    private const int StackDepth = 63;
    private const byte Unresolved = byte.MaxValue;

    private static readonly byte CommonIndex = PaletteIndexOf(UnicodeScript.Common);
    private static readonly byte InheritedIndex = PaletteIndexOf(UnicodeScript.Inherited);
    private static readonly byte UnknownIndex = PaletteIndexOf(UnicodeScript.Unknown);

    private readonly ReadOnlySpan<char> _text;
    private readonly CancellationToken _cancellationToken;
    private int _index;
    private int _nextCheck;
    private int _runStart;

    // The run's candidate scripts as palette indices of ScriptData.ScriptTags; none while the run holds only Common,
    // Inherited and unassigned characters.
    private ScriptSet _candidates;
    private bool _hasCandidates;

    private BracketStack _brackets;
    private int _depth;

    // The stack entries pushed during the current run, which take its script once it has one.
    private int _runDepth;

    internal ScriptRunEnumerator(ReadOnlySpan<char> text, CancellationToken cancellationToken)
    {
        _text = text;
        _cancellationToken = cancellationToken;
        _nextCheck = 4096;
        Current = default;
    }

    /// <summary>The current run.</summary>
    public ScriptRun Current { get; private set; }

    /// <summary>The code points read and the stack entries and scripts visited so far, for the scaling tests.</summary>
    internal long Steps { get; private set; }

    /// <summary>Returns this enumerator, so a <c>foreach</c> can run over it.</summary>
    public readonly ScriptRunEnumerator GetEnumerator() => this;

    /// <summary>Advances to the next run.</summary>
    /// <returns>Whether there was another run.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public bool MoveNext()
    {
        if (_runStart >= _text.Length)
            return false;

        while (_index < _text.Length)
        {
            int at = _index;
            int codePoint = Read(at, out int width);
            _index += width;
            ScriptSet set = ScriptsOf(codePoint, out bool wildcard, out BidiBracketType bracket);

            if (at == _runStart || wildcard)
            {
                if (!wildcard)
                    Narrow(set);
            }
            else if (!_hasCandidates)
            {
                Narrow(set);
            }
            else
            {
                ScriptSet shared = _candidates.Intersect(set);
                Steps += ScriptSet.Words;
                if (!shared.IsEmpty)
                {
                    _candidates = shared;
                    ResolveBrackets();
                }
                else if (!IsMark(codePoint))
                {
                    // The character starts the next run.
                    Current = new ScriptRun(_runStart, at - _runStart, FinishRun());
                    _runStart = at;
                    _candidates = set;
                    _hasCandidates = true;
                    ResolveBrackets();
                    Push(codePoint, bracket);
                    return true;
                }
            }
            Push(codePoint, bracket);
        }

        Current = new ScriptRun(_runStart, _text.Length - _runStart, FinishRun());
        _runStart = _text.Length;
        return true;
    }

    private static bool IsMark(int codePoint) =>
        UnicodeProperties.GetGeneralCategory(codePoint) is GeneralCategory.Mn or GeneralCategory.Mc or GeneralCategory.Me;

    // Narrows a run that may have no candidates yet.
    private void Narrow(in ScriptSet set)
    {
        if (_hasCandidates)
        {
            ScriptSet shared = _candidates.Intersect(set);
            Steps += ScriptSet.Words;
            if (shared.IsEmpty)
                return;
            _candidates = shared;
        }
        else
        {
            _candidates = set;
            _hasCandidates = true;
        }
        ResolveBrackets();
    }

    // Gives the brackets opened in this run the run's script once one script is left.
    private void ResolveBrackets()
    {
        if (_runDepth < _depth && _candidates.Count == 1)
            AssignBrackets(_candidates.First);
    }

    private void AssignBrackets(byte script)
    {
        for (int i = _runDepth; i < _depth; i++)
        {
            Steps++;
            if (_brackets[i].Script == Unresolved)
                _brackets[i].Script = script;
        }
        _runDepth = _depth;
    }

    // The run's script; the brackets opened in it take it, and the next run starts with no candidates.
    private UnicodeScript FinishRun()
    {
        byte script = _hasCandidates ? _candidates.First : CommonIndex;
        if (_hasCandidates)
            AssignBrackets(script);
        _runDepth = _depth;
        _hasCandidates = false;
        _candidates = default;
        return (UnicodeScript)ScriptData.ScriptTags[script];
    }

    // The character's scripts: its Script_Extensions, or the script of the opening bracket a closing one pairs with.
    private ScriptSet ScriptsOf(int codePoint, out bool wildcard, out BidiBracketType bracket)
    {
        bracket = UnicodeProperties.GetBracketType(codePoint);
        if (bracket == BidiBracketType.Close && TryPop(Canonical(codePoint), out byte opener))
        {
            if (opener != Unresolved)
            {
                wildcard = false;
                return ScriptSet.Of(opener);
            }
            wildcard = true;
            return default;
        }

        ScriptExtensions extensions = UnicodeProperties.GetScriptExtensions(codePoint);
        Steps += extensions.Count;
        if (extensions.Count == 1)
        {
            byte index = extensions.GetPaletteIndex(0);
            wildcard = index == CommonIndex || index == InheritedIndex || index == UnknownIndex;
            return wildcard ? default : ScriptSet.Of(index);
        }
        wildcard = false;
        var set = default(ScriptSet);
        for (int i = 0; i < extensions.Count; i++)
            set.Add(extensions.GetPaletteIndex(i));
        return set;
    }

    private void Push(int codePoint, BidiBracketType bracket)
    {
        if (bracket != BidiBracketType.Open || _depth == StackDepth)
            return;
        UnicodeProperties.TryGetPairedBracket(codePoint, out int closer);
        byte script = _hasCandidates && _candidates.Count == 1 ? _candidates.First : Unresolved;
        _brackets[_depth] = new Bracket(Canonical(closer), script);
        _depth++;
        if (script != Unresolved)
            _runDepth = _depth;
    }

    // Pops the innermost open bracket the closing one pairs with and every bracket opened after it.
    private bool TryPop(int closer, out byte script)
    {
        for (int i = _depth - 1; i >= 0; i--)
        {
            Steps++;
            if (_brackets[i].Closer != closer)
                continue;
            script = _brackets[i].Script;
            _depth = i;
            _runDepth = Math.Min(_runDepth, i);
            return true;
        }
        script = Unresolved;
        return false;
    }

    // U+2329 and U+232A pair as their canonical equivalents U+3008 and U+3009 do.
    private static int Canonical(int bracket) =>
        bracket switch
        {
            0x2329 => 0x3008,
            0x232A => 0x3009,
            _ => bracket,
        };

    private int Read(int index, out int width)
    {
        Steps++;
        if (index >= _nextCheck)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _nextCheck = index + 4096;
        }
        return Utf16.Read(_text, index, out width);
    }

    private static byte PaletteIndexOf(UnicodeScript script)
    {
        ReadOnlySpan<uint> tags = ScriptData.ScriptTags;
        for (int i = 0; i < tags.Length; i++)
        {
            if (tags[i] == (uint)script)
                return (byte)i;
        }
        throw new InvalidOperationException($"The script table lacks {script}.");
    }

    private record struct Bracket(int Closer, byte Script);

    [InlineArray(StackDepth)]
    private struct BracketStack
    {
        private Bracket _element;
    }

    // A set of palette indices (fewer than 256 scripts).
    private struct ScriptSet
    {
        internal const int Words = 4;

        private ulong _w0;
        private ulong _w1;
        private ulong _w2;
        private ulong _w3;

        internal readonly bool IsEmpty => (_w0 | _w1 | _w2 | _w3) == 0;

        internal readonly int Count =>
            BitOperations.PopCount(_w0) + BitOperations.PopCount(_w1) + BitOperations.PopCount(_w2) + BitOperations.PopCount(_w3);

        // The lowest index: the palette lists Unknown first, then the other scripts in ISO 15924 code order.
        internal readonly byte First =>
            (byte)(
                _w0 != 0 ? BitOperations.TrailingZeroCount(_w0)
                : _w1 != 0 ? 64 + BitOperations.TrailingZeroCount(_w1)
                : _w2 != 0 ? 128 + BitOperations.TrailingZeroCount(_w2)
                : 192 + BitOperations.TrailingZeroCount(_w3)
            );

        internal static ScriptSet Of(byte index)
        {
            var set = default(ScriptSet);
            set.Add(index);
            return set;
        }

        internal void Add(byte index)
        {
            ulong bit = 1UL << (index & 63);
            switch (index >> 6)
            {
                case 0:
                    _w0 |= bit;
                    break;
                case 1:
                    _w1 |= bit;
                    break;
                case 2:
                    _w2 |= bit;
                    break;
                default:
                    _w3 |= bit;
                    break;
            }
        }

        internal readonly ScriptSet Intersect(in ScriptSet other) =>
            new()
            {
                _w0 = _w0 & other._w0,
                _w1 = _w1 & other._w1,
                _w2 = _w2 & other._w2,
                _w3 = _w3 & other._w3,
            };
    }
}
