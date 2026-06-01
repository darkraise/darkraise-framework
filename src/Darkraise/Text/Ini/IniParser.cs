using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Darkraise.Extensions;

namespace Darkraise.Text.Ini;

public class IniParser(IniScheme scheme)
{
    private readonly IniScheme _scheme = scheme;

    #region Temps

    List<IniComment> tempComments = [];
    string? _tempSectionName;
    string? _tempSectionValue;
    int _tempBlankLines;
    #endregion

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
        tempComments = [];
        _tempSectionName = null;
        _tempSectionValue = null;
        _tempBlankLines = 0;

        string line;
        long lineNumber = 0;
        IniFile result = new(_scheme);
        try
        {
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (IsBlankLine(line))
                {
                    _tempBlankLines++;
                    continue;
                }

                ProcessLine(line.Trim(), result);
            }
        }
        finally
        {
            tempComments = [];
            _tempSectionName = null;
            _tempSectionValue = null;
            _tempBlankLines = 0;
        }

        return result;
    }

    private void ProcessLine(string line, IniFile iniFile)
    {
        if (ProcessCommentLine(line))
        {
            return;
        }

        if (ProcessSectionHeaderLine(line, iniFile))
        {
            return;
        }

        if (ProcessPropertyLine(line, iniFile))
        {
            return;
        }
    }

    private bool ProcessPropertyLine(string line, IniFile iniFile)
    {
        var (key, _, value) = line.Partition(_scheme.PropertyAssignment);
        if (string.IsNullOrEmpty(key))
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
            Comments = new List<IniComment>(tempComments),
            InlineComment = comment,
            NumberOfBlankLines = _tempBlankLines,
        };

        if (string.IsNullOrEmpty(_tempSectionName))
        {
            iniFile.Properties.Add(property);
        }
        else
        {
            iniFile.Sections[_tempSectionName, _tempSectionValue].Properties.Add(property);
        }

        tempComments = [];
        _tempBlankLines = 0;

        return true;
    }

    private bool ProcessSectionHeaderLine(string line, IniFile iniFile)
    {
        if (!line.TrimStart().StartsWith(_scheme.SectionBegin))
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
                Comments = new List<IniComment>(tempComments),
                InlineComment = comment,
                NumberOfBlankLines = _tempBlankLines,
            }
        );

        _tempSectionName = sectionName;
        _tempSectionValue = sectionValue;
        tempComments = [];
        _tempBlankLines = 0;

        return true;
    }

    private bool ProcessCommentLine(string line)
    {
        if (!line.TrimStart().StartsWith(_scheme.Comment))
        {
            return false;
        }

        var comment = line.RightOf(_scheme.Comment)?.Trim();
        if (string.IsNullOrEmpty(comment))
        {
            return false;
        }

        tempComments.Add(new IniComment(comment) { NumberOfBlankLines = _tempBlankLines });
        _tempBlankLines = 0;
        return true;
    }

    private static bool IsBlankLine(string line)
    {
        return line == null ? throw new ArgumentNullException(nameof(line)) : string.IsNullOrEmpty(line.Trim());
    }
}
