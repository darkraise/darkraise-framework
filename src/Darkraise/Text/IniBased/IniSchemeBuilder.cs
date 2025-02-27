namespace Darkraise.Text.IniBased;

public class IniSchemeBuilder : IBuilder<IniScheme>
{
    private readonly IniScheme _scheme; // = new IniScheme();

    public IniSchemeBuilder()
    {
        _scheme = new IniScheme();
    }

    public IniSchemeBuilder SectionStartBy(string delimiter)
    {
        _scheme.SectionBegin = delimiter;

        return this;
    }

    public IniSchemeBuilder SectionEndBy(string delimiter)
    {
        _scheme.SectionEnd = delimiter;
        return this;
    }

    public IniSchemeBuilder SectionValueStartBy(string delimiter)
    {
        _scheme.SectionValueBegin = delimiter;
        return this;
    }

    public IniSchemeBuilder SectionValueEndBy(string delimiter)
    {
        _scheme.SectionValueEnd = delimiter;
        return this;
    }

    public IniSchemeBuilder CommentStartBy(string delimiter)
    {
        _scheme.Comment = delimiter;
        return this;
    }

    public IniSchemeBuilder HasPropertyAssignment(string sign)
    {
        _scheme.PropertyAssignment = sign;
        return this;
    }

    public IniSchemeBuilder AllowBlankLines(bool allow = true)
    {
        _scheme.AllowBlankLines = allow;
        return this;
    }

    public IniSchemeBuilder WriteIndentation(bool allow = false)
    {
        _scheme.WriteIndentation = allow;
        return this;
    }

    public IniSchemeBuilder IndentBy(char character)
    {
        _scheme.IndentationCharacter = character;
        return this;
    }

    public IniSchemeBuilder IndentMultiplyBy(int time)
    {
        _scheme.IndentationMultiply = time;
        return this;
    }

    public IniScheme Build()
    {
        return _scheme;
    }
}
