public sealed class ExampleTests
{
    [Theory]
    [InlineData("hello", 5)]
    [InlineData("", 0)]
    public void LengthCountsCharacters(string input, int expected)
    {
        Assert.Equal(expected, input.Length);
    }

    [Fact]
    public async Task FaultedTaskExposesExpectedException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.FromException(new InvalidOperationException()));
    }
}
