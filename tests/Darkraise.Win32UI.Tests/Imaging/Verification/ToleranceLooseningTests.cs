using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

public sealed class ToleranceLooseningTests
{
    private const string Base = """
        { "schemaVersion":1, "rows":[ { "id":"blend/normal","depth":8,"basis":"photoshop","maxPerChannelDelta":2,"meanDelta":0.5 } ] }
        """;

    [Fact]
    public void LooseningWithoutDecisionRef_IsFlagged()
    {
        const string head = """
            { "schemaVersion":1, "rows":[ { "id":"blend/normal","depth":8,"basis":"photoshop","maxPerChannelDelta":4,"meanDelta":0.5 } ] }
            """;
        Assert.Contains("blend/normal@8", ToleranceLoosening.Compare(Base, head));
    }

    [Fact]
    public void LooseningWithNewDecisionRef_IsAllowed()
    {
        const string head = """
            { "schemaVersion":1, "rows":[ { "id":"blend/normal","depth":8,"basis":"photoshop","maxPerChannelDelta":4,"meanDelta":0.5,"decisionRef":"D31" } ] }
            """;
        Assert.Empty(ToleranceLoosening.Compare(Base, head));
    }

    [Fact]
    public void Tightening_IsFree()
    {
        const string head = """
            { "schemaVersion":1, "rows":[ { "id":"blend/normal","depth":8,"basis":"photoshop","maxPerChannelDelta":1,"meanDelta":0.5 } ] }
            """;
        Assert.Empty(ToleranceLoosening.Compare(Base, head));
    }
}
