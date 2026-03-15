using System;
using System.Collections.Generic;
using System.Text;
using Darkraise.Text.Structured.Models;

namespace Darkraise.Text.Structured.Builders;

internal class StructuredTextReaderBuilder : IBlockBuilder, IContentBuilder, IStructuredTextReaderBuilder
{
    private readonly StructuredTextOptions _config;

    public IStructuredTextReader Build()
    {
        return new StructuredTextReader(_config);
    }

    public StructuredTextReaderBuilder()
    {
        _config = new StructuredTextOptions();
    }

    public IStructuredTextReaderBuilder Encode(Encoding encoding)
    {
        _config.Encoding = encoding;
        return this;
    }

    public IStructuredTextReaderBuilder HasBlock(Action<IBlockBuilder> action)
    {
        action?.Invoke(this);
        return this;
    }

    public IStructuredTextReaderBuilder HasContent(Action<IContentBuilder> action)
    {
        action?.Invoke(this);
        return this;
    }

    public IBlockBuilder StartsWith(params string[] startBrackets)
    {
        _config.StartBrackets = new List<string>(startBrackets);
        return this;
    }

    public IBlockBuilder EndsWith(params string[] endBrackets)
    {
        _config.EndBrackets = new List<string>(endBrackets);
        return this;
    }

    public IContentBuilder IndentWith(char indentation)
    {
        _config.Indentation = indentation;
        return this;
    }

    public IContentBuilder IndentMultiplyBy(int multiplier)
    {
        _config.IndentCount = multiplier;
        return this;
    }

    void IBlockBuilder.AsDefault()
    {
        _config.StartBrackets = [Constants.DEFAULT_START_BRACKET];
        _config.EndBrackets = [Constants.DEFAULT_END_BRACKET];
    }

    void IContentBuilder.AsDefault()
    {
        _config.Indentation = Constants.DEFAULT_INDENTATION;
        _config.IndentCount = Constants.DEFAULT_INDENT_COUNT;
    }
}
