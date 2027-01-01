using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.Templates;

namespace Darkraise.Tests.Inference.Templates;

internal static class TemplateRendering
{
    internal static readonly TimeProvider LastDayOf2026 = CreateClock();

    internal static ChatTemplate Parse(string template) =>
        ChatTemplate.Parse(template, InferenceLimits.Default, TestContext.Current.CancellationToken);

    internal static TemplatePrompt Render(string template, params IReadOnlyList<TemplateMessage> messages) =>
        Parse(template)
            .Render(new TemplateInput(messages) { TimeProvider = LastDayOf2026 }, TestContext.Current.CancellationToken);

    /// <summary>The prompt with <c>«</c> and <c>»</c> around everything that is trusted.</summary>
    internal static string Mark(TemplatePrompt prompt)
    {
        Assert.Null(prompt.Error);
        StringBuilder marked = new();
        int done = 0;
        foreach (Range range in prompt.Trusted)
        {
            // In order, not empty, and with something between them.
            Assert.True(range.Start.Value > done || (range.Start.Value == 0 && done == 0), $"{range} follows {done}");
            Assert.True(range.End.Value > range.Start.Value, $"{range} is empty");
            marked.Append(prompt.Text.AsSpan(done, range.Start.Value - done));
            marked.Append('«').Append(prompt.Text.AsSpan()[range]).Append('»');
            done = range.End.Value;
        }

        return marked.Append(prompt.Text.AsSpan(done)).ToString();
    }

    private static ManualClock CreateClock()
    {
        ManualClock clock = new() { Zone = TimeZoneInfo.CreateCustomTimeZone("ahead", TimeSpan.FromHours(7), "ahead", "ahead") };
        // 09:05:07 there.
        clock.Advance(new DateTimeOffset(2026, 12, 31, 2, 5, 7, TimeSpan.Zero) - clock.GetUtcNow());
        return clock;
    }
}
