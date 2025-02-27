using System;
using System.Text;

namespace Darkraise.Text.Structured.Builders;

public interface IStructuredTextReaderBuilder
{
    IStructuredTextReader Build();
    IStructuredTextReaderBuilder Encode(Encoding encoding);
    IStructuredTextReaderBuilder HasBlock(Action<IBlockBuilder> action);
    IStructuredTextReaderBuilder HasContent(Action<IContentBuilder> action);
}
