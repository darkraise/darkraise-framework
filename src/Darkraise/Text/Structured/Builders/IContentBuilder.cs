namespace Darkraise.Text.Structured.Builders;

public interface IContentBuilder
{
    IContentBuilder IndentWith(char indentation);
    IContentBuilder IndentMultiplyBy(int multiplier);
    void AsDefault();
}
