using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Darkraise.Extensions;

namespace Darkraise.Text.IniBased;

public class IniParser(IniScheme scheme)
{
    private readonly IniScheme _scheme = scheme;

    #region Temps

    List<IniComment> tempComments = [];
    string _tempSectionName,
        _tempSectionValue;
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
        string line;
        long lineNumber = 0;
        IniFile result = new(_scheme);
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

        return result;
    }

    private void ProcessLine(string line, IniFile iniFile)
    {
        if (ProcessCommentLine(line))
        {
            return;
        }

        if (ProcessPropertyLine(line, iniFile))
        {
            return;
        }

        if (ProcessSectionHeaderLine(line, iniFile))
        {
            return;
        }
    }

    private bool ProcessPropertyLine(string line, IniFile iniFile)
    {
        try
        {
            var key = line.LeftOf(_scheme.PropertyAssignment)?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            var comment = line.RightOf(_scheme.Comment)?.Trim();
            if (!string.IsNullOrEmpty(comment))
            {
                line = line.LeftOf(_scheme.Comment);
            }
            var value = line.RightOf(_scheme.PropertyAssignment)?.Trim();

            var property = new IniProperty(key, value)
            {
                Comments = new List<IniComment>(tempComments),
                InlineComment = comment,
                NumberOfBlankLines = _tempBlankLines
            };

            if (string.IsNullOrEmpty(_tempSectionName))
            {
                iniFile.GlobalProperties.Add(property);
            }
            else
            {
                iniFile.Sections[_tempSectionName, _tempSectionValue].Add(property);
            }

            tempComments = [];
            _tempBlankLines = 0;

            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool ProcessSectionHeaderLine(string line, IniFile iniFile)
    {
        try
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
            iniFile
                .Sections
                .Add(
                    new IniSection(sectionName, sectionValue)
                    {
                        Comments = new List<IniComment>(tempComments),
                        InlineComment = comment,
                        NumberOfBlankLines = _tempBlankLines
                    }
                );

            _tempSectionName = sectionName;
            _tempSectionValue = sectionValue;
            tempComments = [];
            _tempBlankLines = 0;

            return true;
        }
        catch
        {
            return false;
        }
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
