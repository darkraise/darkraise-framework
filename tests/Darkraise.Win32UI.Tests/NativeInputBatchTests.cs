namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Core;

public sealed class NativeInputBatchTests
{
    private static NativeKeyEvent Key => new(1, 65, 30, 0, false, false, false, 'a', 'A', null, "");

    [Fact]
    public void AKeyWithoutCharactersCompletesImmediately()
    {
        var batch = new NativeInputBatch(Key, 1);
        Assert.True(batch.TryComplete(out var key, out int repetitions));
        Assert.Equal(Key, key);
        Assert.Equal(1, repetitions);
    }

    [Fact]
    public void SurrogatePairsAndLigaturesProduceOneCompleteKey()
    {
        var batch = new NativeInputBatch(Key, 3);
        foreach (char value in "😀æ")
            batch.Append(value, false);
        Assert.True(batch.TryComplete(out var key, out int repetitions));
        Assert.Equal("😀æ", key.AssociatedText);
        Assert.Equal(3, repetitions);
    }

    [Fact]
    public void DeadKeyIsMarkedWithoutCommittingItsSpacingCharacter()
    {
        var batch = new NativeInputBatch(Key, 1);
        batch.Append('´', true);
        Assert.True(batch.TryComplete(out var key, out _));
        Assert.True(key.IsDeadKey);
        Assert.Empty(key.AssociatedText);
    }

    [Fact]
    public void PartialSurrogatesRejectTheEntireBatch()
    {
        var batch = new NativeInputBatch(Key, 1);
        batch.Append('\ud83d', false);
        Assert.False(batch.TryComplete(out _, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    [InlineData(65535)]
    public void ExcessiveOrInvalidRepetitionsAreRejected(int repetitions)
    {
        var batch = new NativeInputBatch(Key, repetitions);
        Assert.False(batch.TryComplete(out _, out _));
    }

    [Fact]
    public void NativeMessageCountIsBounded()
    {
        var batch = new NativeInputBatch(Key, 1);
        for (int index = 0; index < 65; index++)
            batch.Append('a', false);
        Assert.False(batch.TryComplete(out _, out _));
    }

    [Fact]
    public void ReusedBatchDoesNotRetainTextOrDeadKeyState()
    {
        var batch = new NativeInputBatch(Key, 1);
        batch.Append('´', true);
        Assert.True(batch.TryComplete(out _, out _));
        Assert.False(batch.TryComplete(out _, out _));
    }
}
