using System.Text;
using System.Text.RegularExpressions;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>
/// Finds requirement ids (<c>FR-</c>, <c>NFR-</c>, <c>FX-</c>) and decision ids (<c>D</c> and up to three digits) in the
/// text of C# string literals. <c>D50</c> and <c>D65</c> are white points and are allowed. Comments are skipped, and
/// an interpolation hole's code is not text, though a literal nested inside one is.
/// </summary>
public static partial class UiStringScan
{
    public readonly record struct Hit(int Line, string Id, string Literal);

    [GeneratedRegex(@"\b(?:FR|NFR|FX)-[A-Z0-9-]+|\bD\d{1,3}\b")]
    private static partial Regex IdPattern();

    public static IReadOnlyList<Hit> Hits(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var hits = new List<Hit>();
        foreach (var (line, text) in new Lexer(source).Run())
        foreach (Match match in IdPattern().Matches(text))
            if (match.Value is not ("D50" or "D65"))
                hits.Add(new Hit(line, match.Value, text));
        return hits;
    }

    /// <summary>Every hit under <paramref name="sourceRoot"/>'s <c>.cs</c> files, outside <c>bin</c> and <c>obj</c>.</summary>
    public static IReadOnlyList<string> FindIn(string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(sourceRoot);
        var found = new List<string>();
        var files = Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal);
        foreach (string file in files)
        {
            string relative = Path.GetRelativePath(sourceRoot, file);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Contains("bin") || segments.Contains("obj"))
                continue;
            foreach (var hit in Hits(File.ReadAllText(file)))
                found.Add($"{relative}:{hit.Line}: {hit.Id} in \"{hit.Literal}\"");
        }
        return found;
    }

    private sealed class Lexer(string source)
    {
        private readonly List<(int Line, string Text)> _found = [];
        private int _i;
        private int _line = 1;

        public List<(int Line, string Text)> Run()
        {
            while (_i < source.Length)
            {
                if (TryComment())
                    continue;
                if (source[_i] == '\'')
                {
                    SkipChar();
                    continue;
                }
                if (TryString())
                    continue;
                Advance();
            }
            return _found;
        }

        private char At(int offset) => _i + offset < source.Length ? source[_i + offset] : '\0';

        private void Advance()
        {
            if (source[_i] == '\n')
                _line++;
            _i++;
        }

        private bool TryComment()
        {
            if (At(0) != '/')
                return false;
            if (At(1) == '/')
            {
                while (_i < source.Length && source[_i] != '\n')
                    _i++;
                return true;
            }
            if (At(1) != '*')
                return false;
            _i += 2;
            while (_i < source.Length && !(At(0) == '*' && At(1) == '/'))
                Advance();
            _i = Math.Min(_i + 2, source.Length);
            return true;
        }

        private void SkipChar()
        {
            _i++;
            while (_i < source.Length && source[_i] != '\'' && source[_i] != '\n')
                _i += source[_i] == '\\' ? 2 : 1;
            if (_i < source.Length && source[_i] == '\'')
                _i++;
        }

        private bool TryString()
        {
            int p = _i;
            bool verbatim = false,
                interpolated = false;
            while (p < source.Length && (source[p] == '$' || source[p] == '@'))
            {
                if (source[p] == '@')
                    verbatim = true;
                else
                    interpolated = true;
                p++;
            }
            if (p >= source.Length || source[p] != '"')
                return false;
            _i = p;
            ReadString(verbatim, interpolated);
            return true;
        }

        private int QuoteRun()
        {
            int n = 0;
            while (At(n) == '"')
                n++;
            return n;
        }

        private void ReadString(bool verbatim, bool interpolated)
        {
            int line = _line;
            var text = new StringBuilder();
            int quotes = QuoteRun();
            if (!verbatim && quotes >= 3)
            {
                _i += quotes;
                while (_i < source.Length)
                {
                    if (QuoteRun() >= quotes)
                    {
                        _i += quotes;
                        break;
                    }
                    if (interpolated && source[_i] == '{')
                    {
                        SkipHole();
                        continue;
                    }
                    text.Append(source[_i]);
                    Advance();
                }
            }
            else
            {
                _i++;
                while (_i < source.Length)
                {
                    char c = source[_i];
                    if (c == '"')
                    {
                        if (verbatim && At(1) == '"')
                        {
                            text.Append('"');
                            _i += 2;
                            continue;
                        }
                        _i++;
                        break;
                    }
                    if (!verbatim && c == '\\')
                    {
                        text.Append(At(1));
                        _i += 2;
                        continue;
                    }
                    if (interpolated && c == '{')
                    {
                        if (At(1) == '{')
                        {
                            text.Append('{');
                            _i += 2;
                            continue;
                        }
                        SkipHole();
                        continue;
                    }
                    if (interpolated && c == '}' && At(1) == '}')
                    {
                        text.Append('}');
                        _i += 2;
                        continue;
                    }
                    text.Append(c);
                    Advance();
                }
            }
            _found.Add((line, text.ToString()));
        }

        private void SkipHole()
        {
            int depth = 0;
            do
            {
                char c = source[_i];
                if (c == '\'')
                {
                    SkipChar();
                    continue;
                }
                if (TryString())
                    continue;
                if (c == '{')
                    depth++;
                else if (c == '}')
                    depth--;
                Advance();
            } while (depth > 0 && _i < source.Length);
        }
    }
}
