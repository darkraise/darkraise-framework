using Darkraise.Text.Structured.Builders;

namespace Darkraise.Text;

public class TextServiceFactory
{
    public static IStructuredTextReaderBuilder GetBuilder()
    {
        return new StructuredTextReaderBuilder();
    }
}
