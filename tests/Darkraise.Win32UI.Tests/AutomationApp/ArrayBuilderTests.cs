using Darkraise.Win32UI.AutomationApp.Internals;

namespace Darkraise.Win32UI.Tests.AutomationApp;

public class ArrayBuilderTests
{
    [Fact]
    public void Indexer_PastTheEnd_ThrowsArgumentOutOfRange()
    {
        var builder = new ArrayBuilder_<int>();
        try
        {
            builder.Add(7);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = builder[1];
            });
        }
        finally
        {
            builder.Dispose();
        }
    }
}
