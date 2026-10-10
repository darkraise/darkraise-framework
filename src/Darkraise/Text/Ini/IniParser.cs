using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Darkraise.Extensions;

namespace Darkraise.Text.Ini;

public class IniParser(IniScheme scheme)
{
    private readonly IniScheme _scheme = scheme;

    /// <summary>
    /// Per-call parse state. Held on the stack rather than on the parser so one instance can
    /// be shared across threads and reused re-entrantly without one parse corrupting another.
    /// </summary>
    private sealed class ParseState
    {
        public List<IniComment> Comments { get; set; } = [];
        public string? SectionName { get; set; }
        public string? SectionValue { get; set; }
        public int BlankLines { get; set; }
    }

    public IniParser()
        : this(new IniScheme()) { }

    public IniFile Parse(string iniFile, Encoding encoding)
    {
        using var reader = new StreamReader(iniFile, encoding);
        return Parse(reader);
    }

    public IniFile Parse(string iniContent)
    {
        using var reader = new StringReader(iniContent);
        return Parse(reader);
    }

    public IniFile Parse(TextReader reader)
    {
        var state = new ParseState();
        string? line;
        IniFile result = new(_scheme);

        while ((line = reader.ReadLine()) != null)
        {
            if (IsBlankLine(line))
            {
                state.BlankLines++;
                continue;
            }

            ProcessLine(line.Trim(), result, state);
        }

        return result;
    }

    private void ProcessLine(string line, IniFile iniFile, ParseState state)
    {
        if (ProcessCommentLine(line, state))
        {
            return;
        }

        // A line that opens a section header is never a property, even when the header is
        // malformed — falling through would add a property literally named "[Section".
        if (line.TrimStart().StartsWith(_scheme.SectionBegin, StringComparison.Ordinal))
        {
            ProcessSectionHeaderLine(line, iniFile, state);
            return;
        }

        ProcessPropertyLine(line, iniFile, state);
    }

    private bool ProcessPropertyLine(string line, IniFile iniFile, ParseState state)
    {
        var (key, separator, value) = line.Partition(_scheme.PropertyAssignment);

        // Partition hands back the whole line when the separator is absent. Without this
        // guard any stray text becomes a property whose name is the entire line.
        if (separator.Length == 0 || string.IsNullOrEmpty(key))
        {
            return false;
        }

        string? comment = null;
        if (value is not null && _scheme.Comment.Length > 0)
        {
            var commentIndex = -1;
            for (var i = 1; i < value.Length; i++)
            {
                if (
                    value[i] == _scheme.Comment[0]
                    && value.AsSpan(i).StartsWith(_scheme.Comment.AsSpan())
                    && char.IsWhiteSpace(value[i - 1])
                )
                {
                    commentIndex = i;
                    break;
                }
            }
            if (commentIndex >= 0)
            {
                comment = value[(commentIndex + _scheme.Comment.Length)..].Trim();
                value = value[..commentIndex].TrimEnd();
            }
        }

        var property = new IniProperty(key.Trim(), value?.Trim())
        {
            Comments = new List<IniComment>(state.Comments),
            InlineComment = comment,
            NumberOfBlankLines = state.BlankLines,
        };

        if (string.IsNullOrEmpty(state.SectionName))
        {
            iniFile.Properties.Add(property);
        }
        else
        {
            // ProcessSectionHeaderLine adds the section before it sets state.SectionName.
            iniFile.Sections[state.SectionName, state.SectionValue]!.Properties.Add(property);
        }

        state.Comments = [];
        state.BlankLines = 0;

        return true;
    }

    private bool ProcessSectionHeaderLine(string line, IniFile iniFile, ParseState state)
    {
        if (!line.TrimStart().StartsWith(_scheme.SectionBegin, StringComparison.Ordinal))
        {
            return false;
        }

        var header = line.GetStringBetween(_scheme.SectionBegin, _scheme.SectionEnd, false, false)?.Trim();
        if (string.IsNullOrEmpty(header))
        {
            return false;
        }

        var sectionValue = header.GetStringBetween(_scheme.SectionValueBegin, _scheme.SectionValueEnd, false, false)?.Trim();
        var sectionName = string.IsNullOrEmpty(sectionValue) ? header : header.LeftOf(_scheme.SectionValueBegin)?.Trim();
        if (string.IsNullOrEmpty(sectionName))
        {
            return false;
        }

        var comment = line.RightOf(_scheme.Comment)?.Trim();
        iniFile.Sections.Add(
            new IniSection(sectionName, sectionValue)
            {
                Comments = new List<IniComment>(state.Comments),
                InlineComment = comment,
                NumberOfBlankLines = state.BlankLines,
            }
        );

        state.SectionName = sectionName;
        state.SectionValue = sectionValue;
        state.Comments = [];
        state.BlankLines = 0;

        return true;
    }

    private bool ProcessCommentLine(string line, ParseState state)
    {
        if (!line.TrimStart().StartsWith(_scheme.Comment, StringComparison.Ordinal))
        {
            return false;
        }

        var comment = line.RightOf(_scheme.Comment)?.Trim();
        if (string.IsNullOrEmpty(comment))
        {
            return false;
        }

        state.Comments.Add(new IniComment(comment) { NumberOfBlankLines = state.BlankLines });
        state.BlankLines = 0;
        return true;
    }

    private static bool IsBlankLine(string line)
    {
        return line == null ? throw new ArgumentNullException(nameof(line)) : string.IsNullOrEmpty(line.Trim());
    }
}
