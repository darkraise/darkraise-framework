namespace Darkraise.Testing;

/// <summary>Collects the lines a test writes, kept with that test's result.</summary>
public interface ITestOutputHelper
{
    /// <summary>Writes one line to the running test's output.</summary>
    /// <param name="message">The line, without its line end.</param>
    void WriteLine(string message);
}
