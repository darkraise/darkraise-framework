using Darkraise.Logging;

namespace Darkraise.Tests.Logging;

public class SimpleTextFormatterCultureTests
{
    [Fact]
    public void Format_UnderGermanCulture_WritesInvariantTimestamp()
    {
        var logEvent = new LogEvent
        {
            Timestamp = new DateTimeOffset(2026, 10, 10, 12, 34, 56, 789, TimeSpan.Zero),
            Level = LogLevel.Information,
            RenderedMessage = "hello",
        };
        string text = "";

        TestCulture.RunUnderGerman(() => text = new SimpleTextFormatter().Format(logEvent));

        Assert.StartsWith("2026-10-10 12:34:56.789 ", text);
    }
}
