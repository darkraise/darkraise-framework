using Darkraise.Imaging.Editor.Ports;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class SaveOutcomeTests
{
    [Fact]
    public void SavedCarriesBytesAndNoRefusal()
    {
        var outcome = SaveOutcome.Saved(2048);

        Assert.True(outcome.IsSaved);
        Assert.False(outcome.WasCancelled);
        Assert.Equal(2048, outcome.BytesWritten);
        Assert.Null(outcome.RefusalReason);
    }

    [Fact]
    public void RefusedCarriesAReasonAndIsNotSaved()
    {
        var outcome = SaveOutcome.Refused("The disk is full.");

        Assert.False(outcome.IsSaved);
        Assert.False(outcome.WasCancelled);
        Assert.Equal("The disk is full.", outcome.RefusalReason);
    }

    /// <summary>
    /// The distinction the close flow depends on: a cancelled save must not report success (the
    /// document would close unsaved) and must not report failure (a person who pressed Escape has not
    /// hit an error).
    /// </summary>
    [Fact]
    public void CancelledIsNeitherSavedNorRefused()
    {
        var outcome = SaveOutcome.Cancelled();

        Assert.False(outcome.IsSaved);
        Assert.True(outcome.WasCancelled);
        Assert.Null(outcome.RefusalReason);
    }

    [Fact]
    public void RefusedRejectsAnEmptyReason()
    {
        Assert.Throws<ArgumentException>(() => SaveOutcome.Refused("  "));
    }
}
