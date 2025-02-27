namespace Darkraise.Text.Structured.Builders;

public interface IBlockBuilder
{
    IBlockBuilder StartsWith(params string[] startBrackets);
    IBlockBuilder EndsWith(params string[] endBrackets);
    void AsDefault();
}
